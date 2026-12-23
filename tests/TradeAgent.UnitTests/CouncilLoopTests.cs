using TradeAgent.AgentRuntime;
using TradeAgent.App;
using TradeAgent.Core;
using TradeAgent.Core.Data;
using TradeAgent.Core.Db;
using Xunit;

namespace TradeAgent.Tests.Unit;

/// <summary>
/// ONE SCHEDULER, ONE ROLE PER TURN, AND AT MOST ONE TURN PER ROLE (<c>docs/COUNCIL.md</c>, the
/// <c>U-council-thin</c> line: "two role workspaces run SERIALLY by one app instance", and
/// <c>U-council-concurrent</c>, which makes every slot that sentence allowed a slot per role).
///
/// <para>Before this the loop asked <c>MissionEventStore.Due</c> for every due event, handed the
/// whole batch to the ONE conversation the app had, and charged the ONE cap. Two roles could not
/// exist under that: a fact that woke Research was consumed by the chair's turn, Research never ran,
/// and there was no reading of the day's spending that could say which of them had spent it.</para>
///
/// <para><b>What is no longer claimed, and what still is.</b> One process at a time was the whole of
/// the safety argument and it is not any more: a role's turn may overlap the other role's, each under
/// its own lease, and the tests below measure that rather than assume it. What has NOT changed is
/// what a role may DO — only the Operations Director places orders, the gateway's dispatch gate is
/// still a mutex, and two agent processes against one trading account is a race with real money in
/// it precisely because the account is reached through that one gate and not through the loop.</para>
/// </summary>
public partial class CouncilLoopTests
{
    // ---- the world ---------------------------------------------------------------------------

    /// <summary>
    /// How many agent processes are alive at once, across every role. The council's whole claim is
    /// that this never goes above one, so it is measured rather than assumed: each conversation
    /// increments it for the length of its turn and the test reads the high-water mark.
    /// </summary>
    sealed class Concurrency
    {
        readonly Lock _gate = new();
        int _live;
        public int Peak { get; private set; }

        public IDisposable Enter()
        {
            lock (_gate) { _live++; Peak = Math.Max(Peak, _live); }
            return new Exit(this);
        }

        sealed class Exit(Concurrency owner) : IDisposable
        {
            public void Dispose() { lock (owner._gate) owner._live--; }
        }
    }

    /// <summary>
    /// One role's conversation: what it was told, and while it was the only one running.
    ///
    /// <para>It reports itself to an <see cref="AgentPresence"/> for the length of its turn, exactly
    /// as <c>AgentSession</c> does, because the inbox attestation is worth nothing unless the
    /// scanner and every agent process are looking at one register.</para>
    /// </summary>
    sealed class RoleConversation(string role, Concurrency concurrency, AgentPresence? presence = null)
        : IAgentConversation
    {
        readonly List<ChatTurn> _history = [];

        public string Role => role;
        public List<string> Sent { get; } = [];
        public bool Busy { get; private set; }

        /// <summary>How the turn ends. Non-zero is a failed turn, which is what the backoff counts.</summary>
        public int Exit { get; set; }

        /// <summary>How many times this conversation has been told to start a fresh CLI session.</summary>
        public int Stops { get; private set; }

        /// <summary>What the agent does during its turn — writing a file into its own <c>out/</c>.</summary>
        public Action? OnTurn { get; set; }
        public IReadOnlyList<ChatTurn> History
        {
            get { lock (_history) return _history.ToArray(); }
        }

        public event Action<ChatTurn>? TurnAdded;
        public event Action<string>? Delta;
        public event Action? StateChanged;
        public event Action<AgentTurnEnded>? TurnEnded;

        public Task StartAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task SendAsync(string message, CancellationToken ct = default) => Run(message, ct);
        public Task SendMissionAsync(string message, CancellationToken ct = default) => Run(message, ct);

        async Task Run(string message, CancellationToken ct)
        {
            lock (Sent) { Sent.Add(message); Timeline.Add("send"); }
            Busy = true;
            StateChanged?.Invoke();
            using (concurrency.Enter())
            using (presence?.Enter() ?? Nothing)
            {
                OnTurn?.Invoke();
                if (Hang is { } hang)
                {
                    Hanging.TrySetResult();
                    await hang.Task;
                    Exit = -1;
                }
                else await Task.Delay(2, ct);
            }

            var turn = new ChatTurn(ChatRole.Ai, $"{role} did its turn.", DateTimeOffset.UtcNow);
            lock (_history) _history.Add(turn);
            TurnAdded?.Invoke(turn);
            Busy = false;
            StateChanged?.Invoke();
            Delta?.Invoke("");
            TurnEnded?.Invoke(new AgentTurnEnded(Exit, TimeSpan.FromMilliseconds(3), turn.Text,
                DateTimeOffset.UtcNow) { Usage = Usage, GateRefused = GateRefused, Session = Session, TimedOut = TimedOut });
        }

        /// <summary>A handle that closes nothing, for a conversation with no register behind it.</summary>
        static IDisposable Nothing { get; } = new NoWindow();

        sealed class NoWindow : IDisposable
        {
            public void Dispose() { }
        }

        public IReadOnlyList<string> TakeTyped() => [];

        public Task StopAsync()
        {
            Stops++;
            lock (Sent) Timeline.Add("stop");
            return Task.CompletedTask;
        }

        /// <summary>The loop's rotation, with why (<c>U-org-packets-a</c>): recorded in order with the sends, then the plain stop.</summary>
        public Task StopAsync(string why)
        {
            Stops++;
            lock (Sent) Timeline.Add($"stop:{why}");
            return Task.CompletedTask;
        }

        /// <summary>Every send and every stop, in order: <c>send</c>, <c>stop</c> or <c>stop:why</c>.</summary>
        public List<string> Timeline { get; } = [];

        /// <summary>
        /// While set, each turn ends as the activation gate's refusal at its last check (<c>U-org-packets-b</c>): the ending the loop
        /// reads, as a real conversation reports one.
        /// </summary>
        public LateRefusal? GateRefused { get; set; }

        /// <summary>While set, each turn ends as one cut at its wall-clock limit (<c>U-turn-bounds</c>), in these words.</summary>
        public string? TimedOut { get; set; }

        /// <summary>The session each turn reports it ran in (<c>U-org-packets-a</c>); null, as before, is a turn that launched none.</summary>
        public TurnSession? Session { get; set; }

        /// <summary>What the next turn reports it used, or null for a turn that reports none (<c>U-org-packets-a</c>).</summary>
        public TurnUsage? Usage { get; set; }

        /// <summary>While set, a turn hangs until it is cancelled and then ends as a cancelled turn does: exit -1 (<c>U-wake-fairness</c>).</summary>
        public TaskCompletionSource? Hang { get; set; }

        /// <summary>Completes when a turn has reached <see cref="Hang"/>.</summary>
        public TaskCompletionSource Hanging { get; } = new();

        public Task CancelAsync()
        {
            Hang?.TrySetResult();
            return Task.CompletedTask;
        }

        public void Queue(string message) { }
    }

    /// <summary>
    /// The app, with a conversation, a folder and a spending reading per role, and the REAL launch
    /// ledger behind <see cref="BeginTurn"/> — so the one-transaction consumption in
    /// <see cref="AiAttemptStore.Begin"/> is the thing under test rather than a stand-in for it.
    /// </summary>
    sealed class CouncilHost : IMissionHost
    {
        readonly Database _db;
        readonly string _tag = Guid.NewGuid().ToString("n")[..8];
        int _attempts;

        /// <summary>
        /// THE INSTANT A TURN THIS HOST LAUNCHES STARTS AT. The real host stamps it from the meter's injected <c>now</c> seam,
        /// the same clock the loop reads; a test that drives the loop on its own clock hands that clock here, so a turn the
        /// loop takes is ordered against the turns it seeded by the loop's time and never by the hour the suite runs at
        /// (<c>U-ceiling-clock-red</c>). The default is the wall clock, for the tests that seed nothing.
        /// </summary>
        public Func<DateTimeOffset> Clock { get; init; } = () => DateTimeOffset.UtcNow;

        readonly CouncilRelay _relay;

        public CouncilHost(Database db, string root, Concurrency concurrency,
            AgentPresence? presence = null)
        {
            _db = db;
            Root = root;
            Presence = presence;
            Events = new MissionEventStore(db);
            Boundaries = new CouncilBoundaries(db, () => BoundaryWindow);
            _relay = new CouncilRelay(db, HomeFor, boundaries: Boundaries);
            _concurrency = concurrency;
            foreach (var role in CouncilRoles.All) Add(role);
        }

        readonly Concurrency _concurrency;

        /// <summary>
        /// A CONVERSATION AND A HOME FOR <paramref name="position"/> — a test double, never a model (<c>U-org-wakes</c>, RULING
        /// R3) — so a position after the legacy pair can turn on this seam host. Answers the host, for chaining.
        /// </summary>
        public CouncilHost Add(string position)
        {
            Conversations[position] = new RoleConversation(position, _concurrency, Presence);
            Directory.CreateDirectory(Path.Combine(WorkspaceBuilder.HomeOf(Root, position), ".tradeagent"));
            Directory.CreateDirectory(Path.Combine(WorkspaceBuilder.HomeOf(Root, position), WorkspaceBuilder.OutDir));
            return this;
        }

        public string Root { get; }
        public Dictionary<string, RoleConversation> Conversations { get; } = [];
        public Dictionary<string, AiSpendToday> Spending { get; } = [];

        /// <summary>The owner's lane policy on this host (<c>U-org-lanes</c>); one lane by default, as the app's.</summary>
        public LaneSettings Lanes { get; set; } = LaneSettings.Default;

        /// <summary>This host's own lane profiles by position — a test host's, never settings; Unconfined where unnamed.</summary>
        public Dictionary<string, LaneProfile> Profiles { get; } = [];

        public LaneProfile LaneOf(string role) => Profiles.GetValueOrDefault(role) ?? LaneProfile.Unconfined;

        /// <summary>
        /// RUN AT THE LAST MOMENT BEFORE A TURN IS ADMITTED, so a test can hold two callers there
        /// and let them go together. It is called from <see cref="SituationAsync(string,
        /// CancellationToken)"/> — the last thing the loop does before it takes the role's lease —
        /// which is what makes the race below a race rather than a sequence.
        /// </summary>
        public Action<string>? BeforeLaunch { get; set; }

        /// <summary>Every launch this host recorded, in order, as (role, prompt).</summary>
        public List<(string Role, string Prompt)> Opened { get; } = [];

        public MissionEventStore? Events { get; }

        /// <summary>
        /// The REAL boundary ledger, so the loop's deadline sweep is the thing under test rather than a
        /// stand-in for it. Its window is a minute, which is a day the test can run in milliseconds.
        /// </summary>
        public CouncilBoundaries? Boundaries { get; }

        public IAgentConversation? Conversation => Conversations[CouncilRoles.Operations];
        public IAgentConversation? ConversationFor(string role) =>
            Harnessed.TryGetValue(role, out var harness) ? harness : Conversations.GetValueOrDefault(role);

        /// <summary>
        /// A position's REAL harness conversation, where a test hands one in place of its double (<c>U-org-packets-b</c> fix pass 1):
        /// pointed at the loopback fake, with no key that is real — and, in the tests that use it, no request that ever leaves.
        /// </summary>
        public Dictionary<string, IAgentConversation> Harnessed { get; } = [];

        /// <summary>
        /// The activation seam's refusals, by position: empty is today's legacy pair, refused by nobody — and every other id
        /// runnable, which is what makes this a SEAM HOST (<c>U-org-wakes</c>, RULING R3): a test position runs here on a
        /// conversation that is a test double, never a real model.
        /// </summary>
        public Dictionary<string, TurnRefusal> Refusals { get; } = [];

        /// <summary>The chart's active positions, read as the app reads them (<see cref="OrgStore.Roster"/>).</summary>
        public bool ChartThrows { get; set; }

        public IReadOnlyList<ChartPosition> Positions() => ChartThrows
            ? throw new IOException("the organisation chart could not be read")
            : new OrgStore(_db).Roster();

        /// <summary>One mandate as its holder's launch sees it, from the organisation's records (<c>U-org-packets-a</c>).</summary>
        public MandateView? MandateFor(string mandateId)
        {
            var org = new OrgStore(_db);
            if (org.Mandate(mandateId) is not { } m) return null;
            var latest = org.Deliveries(m.Id).LastOrDefault();
            return new MandateView(m, org.MandateEvents(m.Id), org.SpendOf(m.Id), latest, latest is null ? null : org.Checks(latest.Id));
        }

        /// <summary>
        /// THE ORGANISATION'S SWEEP, WITH THESE FLOORS (<c>U-rewake-floor</c>): the real <see cref="OrgStore.Sweep"/> on this host's
        /// clock, as the app's host runs it. Null — the default — sweeps nothing, so every test written before it keeps its host.
        /// </summary>
        public RewakeFloors? Floors { get; set; }

        public void SweepMandates(DateTimeOffset now)
        {
            if (Floors is { } floors) new OrgStore(_db).Sweep(now, floors);
        }

        /// <summary>A position this host cannot start, and one that ran: told to the deciders of its mandates, as the app's host tells them (<c>U-org-stalls</c>).</summary>
        public void PositionHeld(string role, string why, DateTimeOffset now) => new OrgStore(_db).HolderHeld(role, why, now);
        public void PositionRan(string role, DateTimeOffset now) => new OrgStore(_db).HolderRuns(role, now);

        /// <summary>The chief's backstop under <see cref="Floors"/>, as the app's host reads it; with none, the ceiling stands.</summary>
        public TimeSpan? ChiefFloor(string position, DateTimeOffset now, Func<string, bool> mayTurn) =>
            Floors is { } floors ? new OrgStore(_db).ChiefFloor(position, floors, now, mayTurn) : null;

        /// <summary>A free executor's own-idea clock under <see cref="Floors"/>, as the app's host reads it; with none, it has none (<c>U-own-ideas</c>).</summary>
        public TimeSpan? OwnIdeaEvery(string position) => Floors is { } floors ? new OrgStore(_db).OwnIdeaEvery(position, floors) : null;

        /// <summary>A position's own wake file under <see cref="Floors"/>, as the app's host reads it; with none, the time asked.</summary>
        public DateTimeOffset? OwnWakeDue(string role, TimeSpan asked, DateTimeOffset now) =>
            Floors is { } floors ? new OrgStore(_db).OwnWakeDue(role, asked, floors, now) : now + asked;

        /// <summary>
        /// WHETHER A TURN THIS HOST LAUNCHED IS ENDED IN THE LEDGER WHEN IT COMMITS, at this host's clock, as the meter ends one that
        /// reported its usage (<c>U-rewake-floor</c>). Off by default: the tests written before it read their rows LAUNCHED.
        /// </summary>
        public bool EndsTurns { get; set; }

        /// <summary>A position's organisation block, composed from the real records (<c>U-org-packets-b</c>).</summary>
        public PositionPacket? PacketFor(string role, DateTimeOffset now) =>
            PositionPacket.Compose(_db, role, now, Canon.PacketVerbs(AgentReach.For(role, RuntimeClass.Broker)));

        /// <summary>While set, the turn's committed transition fails before anything of it is written — a launch the next start loses.</summary>
        public bool CommitThrows { get; set; }

        /// <summary>Every lineage write this host was handed outside the turn's committed transition — none, while the loop is right.</summary>
        public List<string> InputsOutsideCommit { get; } = [];

        bool _committing;

        /// <summary>The turn's committed transition, as the default runs it — and the moment it runs, so a write outside it is seen.</summary>
        public void CommitTurn(string role, string? attempt, Action dispositions)
        {
            if (CommitThrows) throw new IOException("the turn's transition could not be committed");
            _committing = true;
            try
            {
                Relay(role, attempt);
                dispositions();
                if (EndsTurns && attempt is not null)
                    new AiAttemptStore(_db).End(attempt, 0, Clock(), 10, null, null, 10, null, "model-x", 0.01m, null, null);
            }
            finally { _committing = false; }
        }

        /// <summary>What the launch's packet gave it, into the real lineage table.</summary>
        public void RecordInputs(string attempt, IReadOnlyList<PacketInput> inputs)
        {
            if (!_committing) InputsOutsideCommit.Add(attempt);
            new AiAttemptStore(_db).RecordInputs(attempt, inputs);
        }

        /// <summary>The position's last woken turn, from the real launch ledger.</summary>
        public DateTimeOffset? LastWokenAt(string position) => new AiAttemptStore(_db).LastWoken(position)?.StartedAt;

        /// <summary>While set, the seam throws for these positions — a chart that could not be read.</summary>
        public HashSet<string> SeamThrows { get; } = [];

        public TurnRefusal? ActivationRefusal(string role) => SeamThrows.Contains(role)
            ? throw new IOException("the organisation chart could not be read")
            : Refusals.GetValueOrDefault(role);

        public string AgentHome => WorkspaceBuilder.HomeOf(Root, CouncilRoles.Operations);
        public string HomeFor(string role) => WorkspaceBuilder.HomeOf(Root, role);

        /// <summary>
        /// The register every conversation here reports itself to, or null for the tests that are
        /// not about the attestation at all — and then nothing is scanned and nothing is claimed.
        /// </summary>
        public AgentPresence? Presence { get; }

        /// <summary>Run inside the material pass, so a test can hold one open across another turn.</summary>
        public Action? WhileScanning { get; set; }

        /// <summary>How many complete material passes this host has run.</summary>
        public int Passes;

        DateTimeOffset? _lastPassAt;

        public bool InboxChangedSinceLastPass =>
            Presence is not null && MissionInbox.HoldsUnrecorded(Root, _lastPassAt, _db);

        /// <summary>
        /// THE BOUNDARY, POSED RATHER THAN WAITED FOR: this host's record of when its last pass began,
        /// moved to the tick after a file's own time — the state a filesystem that stamps files a tick
        /// behind the pass's clock produces (see <c>MissionLoopTests.FakeHost</c>, run 37051859960). Nothing
        /// compares the value any more; a yield that compared clocks again would go red at once.
        /// </summary>
        public void LastPassBeganJustAfter(DateTimeOffset stamp) => _lastPassAt = stamp.AddTicks(1);

        public Task ScanAsync(CancellationToken ct)
        {
            if (Presence is null) return Task.CompletedTask;

            // As the app records it: the yield reads only that a pass has run (MissionInbox).
            _lastPassAt = DateTimeOffset.UtcNow;
            Interlocked.Increment(ref Passes);
            WhileScanning?.Invoke();
            new MaterialScanner(_db, Root, Presence.NoneSince).Scan(ct);
            return Task.CompletedTask;
        }

        public AiSpendToday Spend => AiSpendToday.NotMetered;

        public AiSpendToday SpendFor(string role) =>
            Spending.TryGetValue(role, out var s) ? s : AiSpendToday.NotMetered;

        public Task<MissionSituation> SituationAsync(CancellationToken ct) =>
            Task.FromResult(new MissionSituation());

        public Task<MissionSituation> SituationAsync(string role, CancellationToken ct)
        {
            BeforeLaunch?.Invoke(role);
            return Task.FromResult(new MissionSituation { Role = role, Spend = SpendFor(role) });
        }

        public AiAdmission BeginTurn(string prompt, IReadOnlyList<string> wakes) =>
            BeginTurn(prompt, wakes, CouncilRoles.Default);

        /// <summary>While set, the launch gate refuses with this admission — a gate that refused for the position or the host.</summary>
        public AiAdmission? GateRefuses { get; set; }

        public AiAdmission BeginTurn(string prompt, IReadOnlyList<string> wakes, string role)
        {
            lock (Opened) Opened.Add((role, prompt));
            if (GateRefuses is { } refused) return refused;

            // THE MINTED ID IS TAKEN, exactly as <see cref="TurnMeter.Begin"/> takes it: an id that
            // stayed here would be used by two launches the moment two callers mint before either
            // records, and the second INSERT would fail on the primary key rather than on the thing
            // a test is asking about.
            string id;
            lock (_mint) { id = _pending ?? NewId(); _pending = null; }

            return new AiAttemptStore(_db).Begin(
                new AiAttempt { Id = id, StartedAt = Clock(), Role = role }, wakes);
        }

        /// <summary>
        /// UNDER THE ID THE TURN MINTED, as the meter launches it (<c>U-mint-per-launch</c>): the row carries the id the
        /// prompt named, and the pending slot above is for this host's callers that name none.
        /// </summary>
        public AiAdmission BeginTurn(string prompt, IReadOnlyList<string> wakes, string role, string? attemptId)
        {
            if (attemptId is null) return BeginTurn(prompt, wakes, role);
            lock (Opened) Opened.Add((role, prompt));
            if (GateRefuses is { } refused) return refused;
            lock (_mint) if (_pending == attemptId) _pending = null;
            return new AiAttemptStore(_db).Begin(
                new AiAttempt { Id = attemptId, StartedAt = Clock(), Role = role }, wakes);
        }

        /// <summary>
        /// The id the turn about to run will carry. Minted before the prompt, exactly as the meter
        /// does it, so a conversation writing into <c>out/</c> can name the file after it.
        /// </summary>
        public string? NextAttemptId(string role)
        {
            lock (_mint) return Minted = _pending = NewId();
        }

        readonly Lock _mint = new();
        string? _pending;

        string NewId() => $"turn-{_tag}-{++_attempts}";

        /// <summary>The id minted for the turn in flight, for a conversation that has to name it.</summary>
        public string? Minted { get; private set; }

        /// <summary>The REAL relay, so what the chair is handed is what the app actually publishes.</summary>
        public void Relay(string role, string? attempt) => _relay.Run(role, attempt);

        public MissionDelivery? Delivered(string publicationId)
        {
            var p = new PublicationStore(_db).Get(publicationId);
            return p is null ? null : new MissionDelivery(p.Id, p.Kind, p.Role, p.Content);
        }

        /// <summary>
        /// WHETHER THIS HOST SAYS WHAT EACH ROLE OWNS (<c>U-reconcile-wakes</c>). Off by default, so every test
        /// written before it keeps the host it was written against — one that cannot say, and keeps the clock.
        /// </summary>
        public bool Owns { get; set; }

        /// <summary>The chair's book as this host last read it, or null for a book it has not read.</summary>
        public IReadOnlyList<string>? Book { get; set; } = [];

        public IReadOnlyList<RoleObjective>? Objectives(string role) =>
            Owns ? RoleObjectives.Open(_db, role, Book) : null;

        /// <summary>The role's own open ledger entries, as the app reads them — only where this host says what each role owns.</summary>
        public IReadOnlyList<LedgerListed>? Beliefs(string role) =>
            Owns ? MissionSituation.OpenBeliefs(_db, role) : null;

        /// <summary>
        /// While set, every ask for the holdout windows throws — a ledger that cannot be read for a while
        /// (<c>U-reconcile-packet</c>, review 2).
        /// </summary>
        public bool HoldoutsUnreadable { get; set; }

        /// <summary>The role's holdout windows as the dataset ledger holds them now, exactly as the app reads them.</summary>
        public IReadOnlyList<TapeHoldoutWindow>? Holdouts(string role) => HoldoutsUnreadable
            ? throw new IOException("the dataset ledger could not be read")
            : TapeHoldout.Pipe(role, new DatasetStore(_db)).Windows();
    }

    /// <summary>How long a boundary in these tests stays open. A day compressed to a minute.</summary>
    static readonly TimeSpan BoundaryWindow = TimeSpan.FromMinutes(1);

    static (Database Db, string Root) Workspace()
    {
        var root = Path.Combine(TestEnv.Home, $"council-loop-{Guid.NewGuid():n}");
        Directory.CreateDirectory(Path.Combine(root, MaterialScanner.InboxDir));
        return (TestEnv.NewDb(), root);
    }

    /// <summary>The heartbeat off, so every turn below has a named cause the test put there.</summary>
    static readonly MissionOptions NoHeartbeat = new() { ReviewEvery = TimeSpan.Zero };

    /// <summary>A metered reading with a share, so the two admission gates can be posed separately.</summary>
    static AiSpendToday Reading(string role, decimal spent, decimal cap, decimal share) => new()
    {
        Metered = true,
        Role = role,
        Spent = spent,
        RoleSpent = spent,
        Cap = cap,
        RoleCap = cap * share,
        NextTurnReservation = 0.10m,
        Currency = "USD",
        Turns = 1,
        CanPrice = true,
        ResumesAt = DateTimeOffset.Now.AddHours(1)
    };

    /// <summary>
    /// MIDDAY, ON A FIXED CLOCK. Every wait below is the QUEUE'S MINIMUM, and the day's renewal is
    /// due at local midnight — so a suite run at 23:55 would measure the renewal rather than the
    /// thing under test. Pinning the hour is not loosening the assertion; it is asking it of a clock
    /// the test controls.
    /// </summary>
    static DateTimeOffset Noon() => new(DateTime.Today.AddHours(12), DateTimeOffset.Now.Offset);

    /// <summary>How many launches this ledger holds for one role, whatever state they are in.</summary>
    static int Launches(Database db, string role)
    {
        using var c = db.Cmd("SELECT COUNT(*) FROM ai_attempt WHERE role=$r", ("$r", role));
        return Convert.ToInt32(c.ExecuteScalar());
    }

    /// <summary>
    /// Runs both callers on REAL THREADS and waits for them, because "both were admitted" is a fact
    /// about two callers and one ledger, and a stand-in for either would exercise neither. The idiom
    /// is <c>BudgetReservationTests</c>'s.
    /// </summary>
    static void Together(Action a, Action b)
    {
        Exception? first = null;
        void Run(Action work)
        {
            try { work(); }
            catch (Exception ex) { Interlocked.CompareExchange(ref first, ex, null); }
        }

        var one = new Thread(() => Run(a));
        var two = new Thread(() => Run(b));
        one.Start();
        two.Start();
        Assert.True(one.Join(TimeSpan.FromSeconds(60)), "the first turn never finished");
        Assert.True(two.Join(TimeSpan.FromSeconds(60)), "the second turn never finished");
        if (first is not null) throw first;
    }

    // ---- the property ------------------------------------------------------------------------

    /// <summary>
    /// ITEM 1, RED FIRST: ONE TURN PER ROLE AT A TIME, and the second caller is REFUSED rather than
    /// queued behind the first.
    ///
    /// <para>Nothing prevented a second <see cref="MissionLoop.TurnAsync"/> for a role already
    /// turning. Everything before the launch is a look — the queue, the share, the conversation's
    /// own busy flag — and two callers that take those looks together both pass them: the wake is
    /// still unconsumed, the share still has room, and the conversation is not busy until one of
    /// them actually sends. Both then launched. Two launch records for one reason to work, two agent
    /// processes in one role's folder, and the second one charged to a day that had room for one.</para>
    ///
    /// <para>The barrier is what makes this a race rather than a sequence, exactly as in
    /// <c>BudgetReservationTests</c>: neither caller reaches the lease until both have been past
    /// every look the loop takes before it.</para>
    /// </summary>
    [Fact]
    public void A_second_turn_for_a_role_already_turning_is_refused_and_never_launched()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var concurrency = new Concurrency();
        var host = new CouncilHost(db, root, concurrency);
        var loop = new MissionLoop(host, NoHeartbeat);

        var earlier = DateTimeOffset.UtcNow.AddMinutes(-2);
        host.Events!.Raise(MissionEventIds.Fill("EXEC-1"), MissionEventKind.Fill, earlier,
            role: CouncilRoles.Operations);

        using var both = new Barrier(2);
        host.BeforeLaunch = _ => Assert.True(both.SignalAndWait(TimeSpan.FromSeconds(30)),
            "the two callers never met: one of them was refused before the lease, not at it");

        // AND THE WINNER'S LEASE IS STILL HELD WHEN THE LOSER ASKS FOR IT.
        //
        // The barrier above holds both callers inside SituationAsync, which the loop runs BEFORE it
        // takes the role's lease — so it makes them MEET, and that was all it did. Nothing kept the
        // winner turning while the loser walked the few instructions from the barrier to Lease():
        // the winner's whole turn is a 2 ms delay and two ledger writes, it drops the lease, and a
        // loser that arrives afterwards finds the role free and is admitted. That second turn is
        // legitimately admitted — it is not two turns at once, which is the property this test is
        // about — and it writes a second `ai_attempt` row for a wake already spent.
        //
        // MEASURED on draft PR #23 (run 35513092386, twice), 30 rounds per row: with 20 ms of
        // preemption on ONE of the two callers out of the barrier — nothing else changed, which is
        // all a starved runner does to a thread — the shipped body recorded TWO launches in 25 and
        // 30 of 30 rounds on ubuntu-latest, 29 and 30 of 30 on macos-latest and 30 of 30 twice on
        // this Mac: `Expected: 1 / Actual: 2`, which is macos-latest's red at `659eb5b` (run
        // 35503895941). With this hand-over and the same preemption: one launch in 30 of 30, on
        // every runner and in both runs, and one in 30 of 30 with no preemption at all.
        //
        // windows-latest recorded 0 of 30 both times and was GREEN at `659eb5b` for the same
        // reason: the longer of the two callers' whole TurnAsync — the winner's — was never under
        // 100.9 ms there in either run (medians 151-162 ms), against medians of 6.8-20.1 ms on
        // ubuntu-latest and macos-latest and 3.5-3.9 ms on this Mac, so 20 ms of preemption never
        // outlasts the lease there. A fixture that depends on the runner's disk being slow enough
        // is the defect, not the evidence.
        //
        // IT CANNOT HIDE THE DEFECT IT IS HERE FOR. If both callers were admitted, both would run a
        // turn, both would wait here for an answer that is not coming, and the wait fails by name.
        using var answered = new ManualResetEventSlim(false);
        var joined = true;
        host.Conversations[CouncilRoles.Operations].OnTurn =
            () => { if (!answered.Wait(TimeSpan.FromSeconds(30))) joined = false; };

        void Turn()
        {
            try { loop.TurnAsync().GetAwaiter().GetResult(); }
            finally { answered.Set(); }
        }

        Together(Turn, Turn);

        Assert.True(joined,
            "the admitted turn was never joined by the other caller's answer: either the other "
            + "caller is running a turn of its own for this role, or it never reached the lease");

        // ONE LAUNCH FOR ONE REASON TO WORK. The other caller was answered, not parked.
        Assert.Equal(1, Launches(db, CouncilRoles.Operations));
        Assert.Single(host.Conversations[CouncilRoles.Operations].Sent);
        Assert.Equal(1, concurrency.Peak);
    }


    /// <summary>
    /// RED FIRST, AND THIS IS THE UNIT'S ITEM 2. Two due wakes, one for each role: two turns, in
    /// the order the queue was waiting in, on two different conversations, and never both at once.
    ///
    /// It was red for a reason with nothing subtle in it: <c>TurnAsync</c> asked
    /// <c>events.Due(now)</c> for EVERY due event and handed the batch to <c>_host.Conversation</c>.
    /// The chair's turn therefore consumed the Research Director's wake as well as its own, the
    /// research conversation was never sent anything at all, and the second role's only route to a
    /// turn was a fact that happened to arrive after the chair had gone quiet.
    ///
    /// The half of the assertion that is easy to miss is the one in the middle: after the FIRST
    /// turn, the other role's wake is still unconsumed. That is what "the first turn ends before the
    /// second starts" means where it matters — not two threads, but one wake per launch record.
    /// </summary>
    [Fact]
    public async Task Two_due_wakes_one_per_role_are_two_turns_and_never_two_at_once()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var concurrency = new Concurrency();
        var host = new CouncilHost(db, root, concurrency);
        var events = host.Events!;
        var loop = new MissionLoop(host, NoHeartbeat);

        var earlier = DateTimeOffset.UtcNow.AddMinutes(-2);
        events.Raise(MissionEventIds.Fill("EXEC-1"), MissionEventKind.Fill, earlier,
            role: CouncilRoles.Operations);
        var researchWake = MissionEventIds.ForRole(MissionEventIds.Review(earlier), CouncilRoles.Research);
        events.Raise(researchWake, MissionEventKind.Review, earlier.AddSeconds(1),
            role: CouncilRoles.Research);

        await loop.TurnAsync();

        // ONE ROLE'S WORK, AND THE OTHER'S WAKE UNTOUCHED.
        Assert.Single(host.Conversations[CouncilRoles.Operations].Sent);
        Assert.Empty(host.Conversations[CouncilRoles.Research].Sent);
        Assert.False(events.Get(researchWake)!.Consumed,
            "the chair's turn consumed the Research Director's wake");

        await loop.TurnAsync();

        Assert.Single(host.Conversations[CouncilRoles.Operations].Sent);
        Assert.Single(host.Conversations[CouncilRoles.Research].Sent);
        Assert.True(events.Get(researchWake)!.Consumed);

        // Two launch records, one per role, each charged to the role that ran.
        Assert.Equal([CouncilRoles.Operations, CouncilRoles.Research], host.Opened.Select(o => o.Role));

        // ONE AT A TIME HERE, measured rather than assumed: these two turns are taken one after the
        // other by one caller, and nothing in the loop starts a second turn behind the first. What
        // is NOT claimed by this number is that two turns can never overlap — they can, and
        // Two_roles_turns_overlap_under_their_own_leases_and_the_card_names_both measures two.
        Assert.Equal(1, concurrency.Peak);

        // And the turn was told which role it is, so it need not infer it from its own folder.
        Assert.Contains($"You are the {CouncilRoles.Title(CouncilRoles.Research)}",
            host.Opened[1].Prompt);
    }

    /// <summary>
    /// THE SHARE IS A SECOND GATE AND THIS IS THE MUTANT'S TEST. A role that has spent its slice of
    /// the day is STEPPED OVER, and the role behind it in the queue works.
    ///
    /// Drop <c>RoleAdmitsAnotherTurn</c> from <see cref="AiSpendToday.AdmitsAnotherTurn"/> — the
    /// mutant — and nothing is over-spent, because the owner's ceiling still holds. What is lost is
    /// the council: the chair, whose wake is older, takes this turn and every turn after it, and the
    /// Research Director is never scheduled at all until midnight. That is the failure a share
    /// exists to prevent, and it is invisible to any assertion about the day's total.
    /// </summary>
    [Fact]
    public async Task A_role_that_has_spent_its_share_is_stepped_over_and_the_other_one_works()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var concurrency = new Concurrency();
        var host = new CouncilHost(db, root, concurrency);
        var events = host.Events!;
        var loop = new MissionLoop(host, NoHeartbeat);

        // The chair has spent its whole half of a 5.00 day. The council has 2.50 left, all of it
        // Research's, so the owner's ceiling has plenty of room and only the share is in the way.
        host.Spending[CouncilRoles.Operations] = Reading(CouncilRoles.Operations, 2.50m, 5.00m, 0.5m);
        host.Spending[CouncilRoles.Research] = Reading(CouncilRoles.Research, 0m, 5.00m, 0.5m);

        Assert.True(host.SpendFor(CouncilRoles.Operations).AdmitsGlobally,
            "the day's ceiling must have room, or this is a test of the cap and not of the share");
        Assert.False(host.SpendFor(CouncilRoles.Operations).AdmitsAnotherTurn);

        var earlier = DateTimeOffset.UtcNow.AddMinutes(-2);
        events.Raise(MissionEventIds.Fill("EXEC-1"), MissionEventKind.Fill, earlier,
            role: CouncilRoles.Operations);
        events.Raise(MissionEventIds.ForRole(MissionEventIds.Review(earlier), CouncilRoles.Research),
            MissionEventKind.Review, earlier.AddSeconds(1), role: CouncilRoles.Research);

        await loop.TurnAsync();

        Assert.Empty(host.Conversations[CouncilRoles.Operations].Sent);
        Assert.Single(host.Conversations[CouncilRoles.Research].Sent);
        Assert.Equal([CouncilRoles.Research], host.Opened.Select(o => o.Role));
    }

    /// <summary>
    /// A POSITION THE ACTIVATION SEAM REFUSES IS NEVER CHOSEN, AND THE LEGACY PAIR WORKS (<c>U-org-principals</c>). A
    /// third position is representable and not runnable for this HOST; its wake, older than Research's, stays due and
    /// unconsumed (<c>U-org-wakes</c>: a host refusal keeps every wake), and Research takes the turn. The mutant — the loop's
    /// filter removed — chooses the third position on every pass, and the legacy pair never turns behind it.
    /// </summary>
    [Fact]
    public async Task A_position_the_activation_seam_refuses_is_stepped_over_and_the_legacy_pair_works()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var host = new CouncilHost(db, root, new Concurrency());
        var loop = new MissionLoop(host, NoHeartbeat);
        const string third = "pos-7f3a90c1";
        host.Refusals[third] = new TurnRefusal(RefusalKind.HostOrLaunch, "no activation gate in this build");

        var earlier = DateTimeOffset.UtcNow.AddMinutes(-2);
        var thirds = MissionEventIds.ForRole(MissionEventIds.Review(earlier), third);
        host.Events!.Raise(thirds, MissionEventKind.Review, earlier, role: third);
        host.Events.Raise(MissionEventIds.ForRole(MissionEventIds.Review(earlier), CouncilRoles.Research),
            MissionEventKind.Review, earlier.AddSeconds(1), role: CouncilRoles.Research);

        await loop.TurnAsync();

        Assert.Equal([CouncilRoles.Research], host.Opened.Select(o => o.Role));
        Assert.False(host.Events.Get(thirds)!.Consumed);
    }

    /// <summary>
    /// AN ASIDE THAT IS OVER IS FORGOTTEN WHILE OTHERS ARE STILL DUE (<c>U-chief-floor-held</c>, R31 A1-4). Research is held for the whole run (its wakes kept, so
    /// it is always due). A third position is refused for its host, then has nothing due; its rest ends. When it is refused again later, that is a new episode:
    /// it rests the FIRST backoff again, not a doubled one, and the refusal is told again in the log the watch reads.
    ///
    /// <para>RED at base: the clean-up ran only when nothing at all was due, so the second refusal rested 60 s and was not told ("Expected: 00:00:30, Actual:
    /// 00:01:00").</para>
    /// </summary>
    [Fact]
    public async Task An_aside_that_is_over_is_forgotten_while_another_position_is_still_due()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var now = new DateTimeOffset(2026, 11, 13, 2, 0, 0, TimeSpan.Zero);
        var host = new CouncilHost(db, root, new Concurrency()) { Clock = () => now };
        var loop = new MissionLoop(host, NoHeartbeat, now: () => now);
        var told = new List<string>();
        loop.Refused += why => { lock (told) told.Add(why); };
        const string third = "pos-7f3a90c1";
        const string words = "no proven executor cell on this host";
        host.Add(third);
        host.Refusals[CouncilRoles.Research] = new TurnRefusal(RefusalKind.HostOrLaunch, "research is held beside an active position");
        host.Refusals[third] = new TurnRefusal(RefusalKind.HostOrLaunch, words);
        void Wake(string role, int n) => host.Events!.Raise(MissionEventIds.ForRole($"{MissionEventKind.Review}:{n}", role),
            MissionEventKind.Review, now.AddSeconds(-1), role: role);
        int Told() { lock (told) return told.Count(t => t.Contains(words, StringComparison.Ordinal)); }

        Wake(CouncilRoles.Research, 1);
        Wake(third, 2);
        await loop.TurnAsync();
        Assert.Equal(TimeSpan.FromSeconds(30), loop.StandingAsideFor(third)!.Value.Until - now);
        Assert.Equal(1, Told());

        // ITS WAKE IS SETTLED ELSEWHERE, so it has nothing due; research still has. Its rest ends, and a pass looks.
        Assert.Equal(1, host.Events!.SettleRefused(third, now, "settled for the test"));
        now = now.AddMinutes(10);
        await loop.TurnAsync();
        Assert.Null(loop.StandingAsideFor(third));

        // A NEW WAKE, REFUSED AGAIN: a first refusal, told again.
        Wake(third, 3);
        await loop.TurnAsync();
        Assert.Equal(TimeSpan.FromSeconds(30), loop.StandingAsideFor(third)!.Value.Until - now);
        Assert.Equal(2, Told());
        Assert.Empty(host.Opened);
    }

    /// <summary>
    /// (d, <c>U-thinking-seats-a</c>, adopting O3's kinds) A REFUSED POSITION IS STEPPED OVER, WHICHEVER ITS KIND, AND THE LEGACY
    /// PAIR KEEP TURNING: a position refused for itself (<see cref="RefusalKind.Position"/>, a capability its seat cannot carry) has
    /// its review settled <see cref="MissionEventDisposition.Refused"/>; one refused for its host (<see cref="RefusalKind.HostOrLaunch"/>,
    /// no proven cell) keeps every wake; the owner's words to either are never settled — unconsumed, at most shown undelivered — and
    /// Research takes the turn.
    /// </summary>
    [Fact]
    public async Task A_refused_position_is_stepped_over_and_the_legacy_pair_keep_turning()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var host = new CouncilHost(db, root, new Concurrency());
        var loop = new MissionLoop(host, NoHeartbeat);
        const string itself = "pos-7f3a90c1", itsHost = "pos-2b8e41d0";
        host.Refusals[itself] = new TurnRefusal(RefusalKind.Position, $"'{itself}' cannot run on a cli seat.");
        host.Refusals[itsHost] = new TurnRefusal(RefusalKind.HostOrLaunch, $"'{itsHost}': no proven executor cell.");

        var earlier = DateTimeOffset.UtcNow.AddMinutes(-3);
        var kept = new List<string>();
        foreach (var (position, kind) in new[]
                 {
                     (itself, MissionEventKind.Review), (itself, MissionEventKind.Owner), (itsHost, MissionEventKind.Review),
                     (itsHost, MissionEventKind.Owner)
                 })
        {
            var id = $"{kind}:{position}:{kept.Count}";
            host.Events!.Raise(id, kind, earlier.AddSeconds(kept.Count), role: position);
            kept.Add(id);
        }
        host.Events!.Raise(MissionEventIds.ForRole(MissionEventIds.Review(earlier), CouncilRoles.Research),
            MissionEventKind.Review, earlier.AddMinutes(1), role: CouncilRoles.Research);

        await loop.TurnAsync();
        await loop.TurnAsync();

        Assert.Equal([CouncilRoles.Research], host.Opened.Select(o => o.Role));
        Assert.Equal(MissionEventDisposition.Refused, host.Events.Get(kept[0])!.Disposition);
        Assert.Null(host.Events.Get(kept[2])!.Disposition);
        Assert.False(host.Events.Get(kept[2])!.Consumed, $"{kept[2]} was consumed");
        foreach (var owner in new[] { kept[1], kept[3] })
        {
            var e = host.Events.Get(owner)!;
            Assert.False(e.Consumed, $"{owner} was consumed");
            Assert.True(e.Disposition is null or MissionEventDisposition.Blocked, $"{owner} was settled {e.Disposition}");
        }
    }

    /// <summary>
    /// EVERY ROLE OVER ITS SHARE IS A WAIT, NOT A SPIN, and the card says whose share ran out rather
    /// than sending the owner to the daily limit on the Safety page — which is not the number that
    /// needs changing.
    /// </summary>
    [Fact]
    public async Task With_every_share_spent_the_loop_waits_and_the_card_names_the_role()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var host = new CouncilHost(db, root, new Concurrency());
        var loop = new MissionLoop(host, NoHeartbeat, delay: (_, ct) => Task.Delay(1, ct));

        foreach (var role in CouncilRoles.All)
            host.Spending[role] = Reading(role, 2.50m, 5.00m, 0.5m);

        var now = DateTimeOffset.UtcNow;
        foreach (var role in CouncilRoles.All)
            host.Events!.Raise(MissionEventIds.ForRole(MissionEventIds.Review(now), role),
                MissionEventKind.Review, now, role: role);

        loop.Start();
        var deadline = DateTimeOffset.UtcNow.AddSeconds(20);
        while (loop.Status.WaitingFor is null && DateTimeOffset.UtcNow < deadline) await Task.Delay(10);
        var status = loop.Status;
        await loop.PauseAsync();

        foreach (var role in CouncilRoles.All) Assert.Empty(host.Conversations[role].Sent);
        Assert.Equal(MissionState.Waiting, status.State);
        Assert.Equal($"the {CouncilRoles.Title(CouncilRoles.Operations)}'s share of the day to reset",
            status.WaitingFor);
        Assert.StartsWith($"{CouncilRoles.Title(CouncilRoles.Operations)}: waiting",
            DashboardPage.MissionSentence(status));
    }

    /// <summary>
    /// THE WHOLE ROUND TRIP, AND ITEM 4's ORDERING: Research writes a report, the app publishes and
    /// delivers it, and the chair's next turn is handed the owner's words FIRST and the report
    /// second — with its id, so what the chair decides can be tied back to the artifact.
    ///
    /// RED FIRST. Before this item a report reached the chair as a file it had to notice and open:
    /// the Situation had no deliveries in it at all, so the turn that was CHARGED for reading the
    /// report was not told what it said.
    ///
    /// The order is the guard, and it is the mutant's target. <c>docs/COUNCIL.md</c> round 4: "Owner
    /// text enters Operations' agenda first, with receipt, disposition and deadline." Put another
    /// agent's report above the person waiting for an answer and the chair spends its turn on the
    /// report — which is the failure the sentence exists to prevent, and which no assertion about
    /// the presence of either block would catch.
    /// </summary>
    [Fact]
    public async Task Research_reports_and_the_chairs_next_turn_reads_the_owner_first_then_the_report()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var host = new CouncilHost(db, root, new Concurrency());
        var events = host.Events!;
        var loop = new MissionLoop(host, NoHeartbeat);

        foreach (var role in CouncilRoles.All) host.Spending[role] = Reading(role, 0.40m, 5.00m, 0.5m);

        const string report = "The 1-minute bars have a 40-minute gap on 2026-03-09.\nIt is in the archive, not the download.";
        // NAMED AFTER THE TURN THAT WRITES IT, which is what the app now requires: the relay
        // attributes a file by the attempt id in its name and quarantines one naming no launch.
        host.Conversations[CouncilRoles.Research].OnTurn = () => File.WriteAllText(
            Path.Combine(host.HomeFor(CouncilRoles.Research), WorkspaceBuilder.OutDir,
                $"report-{host.Minted}.md"),
            report);

        var earlier = DateTimeOffset.UtcNow.AddMinutes(-2);
        events.Raise(MissionEventIds.ForRole(MissionEventIds.Review(earlier), CouncilRoles.Research),
            MissionEventKind.Review, earlier, role: CouncilRoles.Research);

        await loop.TurnAsync();                      // Research works, and the app publishes what it left

        var published = Assert.Single(new PublicationStore(db).By(CouncilRoles.Research));
        Assert.Equal(report, published.Content);

        // The owner types while that is happening. Their words go to the chair, and they go first.
        events.RecordOwnerMessage("how is the data coming along?", DateTimeOffset.UtcNow);

        await loop.TurnAsync();                      // the chair

        var prompt = Assert.Single(host.Conversations[CouncilRoles.Operations].Sent);
        var owner = prompt.IndexOf("how is the data coming along?", StringComparison.Ordinal);
        var delivery = prompt.IndexOf("A report from the Research Director", StringComparison.Ordinal);
        var whoAmI = prompt.IndexOf($"You are the {CouncilRoles.Title(CouncilRoles.Operations)}",
            StringComparison.Ordinal);

        Assert.True(owner >= 0, "the chair was not told what the owner typed");
        Assert.True(delivery >= 0, "the chair was not told what the report said");
        Assert.True(owner < delivery, "another agent's report was put above the owner's words");
        Assert.True(delivery < whoAmI, "the delivery was rendered below the state lines");

        // The text, the id and the file, so a decision can be tied back to the artifact it was about.
        Assert.Contains(report.Split('\n')[0], prompt);
        Assert.Contains($"{WorkspaceBuilder.InDir}/{published.Id}.md", prompt);
        Assert.True(File.Exists(Path.Combine(host.HomeFor(CouncilRoles.Operations),
            WorkspaceBuilder.InDir, $"{published.Id}.md")));

        // And its own share of the day, which is not the day's total.
        Assert.Contains($"Your share of that limit, as the {CouncilRoles.Title(CouncilRoles.Operations)}",
            prompt);
    }

    /// <summary>
    /// THE MEASURED NUMBER THIS UNIT CHANGES: two roles' turns really do overlap, each under its own
    /// lease, and the card names both of them.
    ///
    /// <para>Every other test in this class takes its turns one after another, so its high-water mark
    /// is one; that is a fact about the caller, not a guarantee of the loop. Here both turns are in
    /// flight at the same instant — each conversation reports itself alive and waits for the other —
    /// and the peak is two. It is measured rather than assumed for the same reason it always was.</para>
    ///
    /// <para>And the line on the card is read at that instant. "Working" over two roles that are both
    /// working is not wrong so much as useless: the owner cannot tell it from one role working and
    /// the other stuck, which is the state the share on the Safety page exists to repair.</para>
    /// </summary>
    [Fact]
    public void Two_roles_turns_overlap_under_their_own_leases_and_the_card_names_both()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var concurrency = new Concurrency();
        var host = new CouncilHost(db, root, concurrency);
        var loop = new MissionLoop(host, NoHeartbeat);

        // TWO CONFINED LANES (U-org-lanes): since the orchestrator's ruling Q2 (2026-10-16) the loop never runs two turns on
        // seats nothing confines at once, whatever the settings say — so the two roles' turns overlap here on this host's own
        // confined profile and two lanes, which is the only way two loop turns may overlap at all. The overlap, the leases
        // and the card are what this test has always measured.
        host.Lanes = new LaneSettings(2, 2, 2);
        foreach (var role in CouncilRoles.All)
            host.Profiles[role] = new LaneProfile(LaneAssurance.Confined, "test-cell", InboxUnwritable: false);

        var earlier = DateTimeOffset.UtcNow.AddMinutes(-2);
        foreach (var role in CouncilRoles.All)
            host.Events!.Raise(MissionEventIds.ForRole(MissionEventIds.Review(earlier), role),
                MissionEventKind.Review, earlier, role: role);

        // BOTH INSIDE THEIR OWN TURN AT ONCE. The chair goes first because its wake is the oldest;
        // the second caller starts only once the first is really inside, which is the moment the
        // loop has to step over a role that is turning and give the other one its turn.
        using var release = new ManualResetEventSlim();
        var inside = CouncilRoles.All.ToDictionary(r => r, _ => new ManualResetEventSlim());
        foreach (var role in CouncilRoles.All)
        {
            var mine = inside[role];
            host.Conversations[role].OnTurn = () =>
            {
                mine.Set();
                Assert.True(release.Wait(TimeSpan.FromSeconds(30)), "the other role never started");
            };
        }

        MissionStatus? mid = null;
        var chair = new Thread(() => loop.TurnAsync().GetAwaiter().GetResult());
        chair.Start();
        Assert.True(inside[CouncilRoles.Operations].Wait(TimeSpan.FromSeconds(30)),
            "the chair never started its turn");

        var director = new Thread(() => loop.TurnAsync().GetAwaiter().GetResult());
        director.Start();
        Assert.True(inside[CouncilRoles.Research].Wait(TimeSpan.FromSeconds(30)),
            "the Research Director was not given a turn while the chair was in one");

        mid = loop.Status;
        release.Set();

        Assert.True(chair.Join(TimeSpan.FromSeconds(30)), "the chair's turn never finished");
        Assert.True(director.Join(TimeSpan.FromSeconds(30)), "the Research Director's turn never finished");
        foreach (var e in inside.Values) e.Dispose();

        Assert.Equal(2, concurrency.Peak);
        Assert.Single(host.Conversations[CouncilRoles.Operations].Sent);
        Assert.Single(host.Conversations[CouncilRoles.Research].Sent);

        Assert.NotNull(mid);
        Assert.Equal(MissionState.Working, mid!.State);
        Assert.Equal([CouncilRoles.Operations, CouncilRoles.Research], mid.Roles);
        Assert.Equal($"{CouncilRoles.Title(CouncilRoles.Operations)} and "
                     + $"{CouncilRoles.Title(CouncilRoles.Research)}: working",
            DashboardPage.MissionSentence(mid));
    }

    /// <summary>
    /// ITEM 5, RED FIRST: QUIESCENCE IS OF EVERY MANAGED AGENT, so a file the owner drops between
    /// turns is still recorded as THEIRS when two roles are turning.
    ///
    /// <para><c>docs/COUNCIL.md</c> rule 7. The pass before a turn can attest what it finds only
    /// across a window with no agent process alive in it, and a material row is written ONCE — so a
    /// pass that runs while the other role is mid-turn does not merely fail to attest, it spends the
    /// sighting on the weaker word for good. Serially there was no such moment; with two roles there
    /// is one every time a turn launches beside a pass.</para>
    ///
    /// <para>Both directions are pressed here: the pass is held open, and the other role tries to
    /// launch inside it. The turn is refused — the pass is the app's own, bounded, and the loop asks
    /// again in five seconds — and the owner keeps the one claim in the ledger that says the file is
    /// theirs.</para>
    /// </summary>
    [Fact]
    public async Task A_file_dropped_between_turns_is_still_the_owners_when_another_role_tries_to_launch()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var presence = new AgentPresence();
        var host = new CouncilHost(db, root, new Concurrency(), presence);
        var loop = new MissionLoop(host, NoHeartbeat);

        var earlier = DateTimeOffset.UtcNow.AddMinutes(-2);

        void Wake(string role, int n) => host.Events!.Raise(
            MissionEventIds.ForRole($"{MissionEventKind.Review}:{n}", role),
            MissionEventKind.Review, earlier.AddSeconds(n), role: role);

        // ---- a first turn, so a pass has run and the window is closed behind it ----------------
        Wake(CouncilRoles.Operations, 1);
        await loop.TurnAsync();

        // ---- the owner drops something, with nothing alive -------------------------------------
        File.WriteAllText(Path.Combine(root, MaterialScanner.InboxDir, "broker-statement.pdf"),
            "the owner's document");

        // ---- and the other role tries to launch INSIDE the pass that is recording it -----------
        Wake(CouncilRoles.Operations, 2);
        Wake(CouncilRoles.Research, 3);

        using var scanning = new ManualResetEventSlim();
        using var tried = new ManualResetEventSlim();
        host.WhileScanning = () =>
        {
            if (!scanning.IsSet) { scanning.Set(); Assert.True(tried.Wait(TimeSpan.FromSeconds(30))); }
        };

        Together(
            () => loop.TurnAsync().GetAwaiter().GetResult(),
            () =>
            {
                Assert.True(scanning.Wait(TimeSpan.FromSeconds(30)), "no pass ever started");
                loop.TurnAsync().GetAwaiter().GetResult();
                tried.Set();
            });

        var row = new MaterialStore(db).Present().Single(m => m.Name == "broker-statement.pdf");
        Assert.Equal(MaterialOrigin.Inbox, row.Origin);
    }

    /// <summary>
    /// THE SAME, AT THE BOUNDARY HOSTED UBUNTU KEPT HITTING — RED FIRST, AND DETERMINISTIC: the
    /// owner's file carries times earlier than the start of the pass behind the first turn, which
    /// never saw it. The yield read those times as "nothing new", launched the chair's second turn
    /// with no pass before it, and the file was recorded behind that turn, unattested — the test
    /// above red in 56 of 300 repeats on ubuntu-latest in run 37051859960, every one of them that way.
    /// </summary>
    [Fact]
    public async Task A_file_stamped_before_the_pass_that_missed_it_is_still_the_owners_when_another_role_tries_to_launch()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var presence = new AgentPresence();
        var host = new CouncilHost(db, root, new Concurrency(), presence);
        var loop = new MissionLoop(host, NoHeartbeat);

        var earlier = DateTimeOffset.UtcNow.AddMinutes(-2);
        void Wake(string role, int n) => host.Events!.Raise(
            MissionEventIds.ForRole($"{MissionEventKind.Review}:{n}", role),
            MissionEventKind.Review, earlier.AddSeconds(n), role: role);

        Wake(CouncilRoles.Operations, 1);
        await loop.TurnAsync();

        var file = Path.Combine(root, MaterialScanner.InboxDir, "broker-statement.pdf");
        File.WriteAllText(file, "the owner's document");
        host.LastPassBeganJustAfter(new DateTimeOffset(
            new[] { File.GetLastWriteTimeUtc(file), File.GetCreationTimeUtc(file) }.Max(), TimeSpan.Zero));

        Wake(CouncilRoles.Operations, 2);
        Wake(CouncilRoles.Research, 3);

        using var scanning = new ManualResetEventSlim();
        using var tried = new ManualResetEventSlim();
        host.WhileScanning = () =>
        {
            if (!scanning.IsSet) { scanning.Set(); Assert.True(tried.Wait(TimeSpan.FromSeconds(30))); }
        };

        Together(
            () => loop.TurnAsync().GetAwaiter().GetResult(),
            () =>
            {
                Assert.True(scanning.Wait(TimeSpan.FromSeconds(30)), "no pass ever started");
                loop.TurnAsync().GetAwaiter().GetResult();
                tried.Set();
            });

        var row = new MaterialStore(db).Present().Single(m => m.Name == "broker-statement.pdf");
        Assert.Equal(MaterialOrigin.Inbox, row.Origin);
    }

    /// <summary>
    /// U-INBOX-ORDER ITEM 2, THE OTHER DIRECTION: NO ROLE LAUNCHES WHILE A PASS THE APP TOOK ON ITS OWN
    /// ACCOUNT IS MEASURING. The thirty-second tick and the Inbox page reach the loop's exclusion
    /// through <see cref="MissionLoop.TryPass{T}"/> (<c>MaterialPassExclusionTests</c> holds the
    /// first direction, on the host). Held open here, a role whose wake is due tries to launch inside
    /// it: refused in words and never launched, and the owner's file that pass is recording stays
    /// theirs.
    /// </summary>
    [Fact]
    public async Task No_role_launches_while_a_pass_the_app_took_is_measuring()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var presence = new AgentPresence();
        var host = new CouncilHost(db, root, new Concurrency(), presence);
        var loop = new MissionLoop(host, NoHeartbeat);
        var refused = new List<string>();
        loop.Refused += why => { lock (refused) refused.Add(why); };

        var earlier = DateTimeOffset.UtcNow.AddMinutes(-2);
        void Wake(string role, int n) => host.Events!.Raise(
            MissionEventIds.ForRole($"{MissionEventKind.Review}:{n}", role),
            MissionEventKind.Review, earlier.AddSeconds(n), role: role);

        // ---- a first turn, so a pass has closed the window behind it ---------------------------
        Wake(CouncilRoles.Operations, 1);
        await loop.TurnAsync();

        // ---- the owner drops something, and the app takes a pass of its own --------------------
        File.WriteAllText(Path.Combine(root, MaterialScanner.InboxDir, "broker-statement.pdf"),
            "the owner's document");
        Wake(CouncilRoles.Research, 2);

        using var measuring = new ManualResetEventSlim();
        using var tried = new ManualResetEventSlim();
        ScanResult? recorded = null;
        Together(
            () => recorded = loop.TryPass(() =>
            {
                measuring.Set();
                Assert.True(tried.Wait(TimeSpan.FromSeconds(30)), "the role never tried to launch");
                return new MaterialScanner(db, root, presence.NoneSince).Scan();
            }),
            () =>
            {
                Assert.True(measuring.Wait(TimeSpan.FromSeconds(30)), "the app's pass never started");
                loop.TurnAsync().GetAwaiter().GetResult();
                tried.Set();
            });

        Assert.NotNull(recorded);
        Assert.Empty(host.Conversations[CouncilRoles.Research].Sent);
        Assert.Contains(refused, why => why.Contains("a material pass is measuring", StringComparison.Ordinal));
        var row = new MaterialStore(db).Present().Single(m => m.Name == "broker-statement.pdf");
        Assert.Equal(MaterialOrigin.Inbox, row.Origin);
    }

    /// <summary>
    /// ITEM 5, RED FIRST: ONE ROLE'S TURNS ARE NOT THE OTHER ROLE'S. The session count and the run
    /// of failures are per role, because both are facts about ONE conversation.
    ///
    /// <para>A single session counter rotated whichever conversation ran next: two chair turns threw
    /// away the Research Director's CLI session, which had taken one, and the context that was
    /// actually long went on growing. A single error count made one role's failures the other
    /// role's backoff — a Research Director that cannot start is a half-hour wait on a chair that is
    /// working perfectly well.</para>
    /// </summary>
    [Fact]
    public async Task One_roles_failures_and_session_do_not_rotate_or_back_off_the_other_roles()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var host = new CouncilHost(db, root, new Concurrency());
        var now = DateTimeOffset.UtcNow;
        var loop = new MissionLoop(host, new MissionOptions
        {
            ReviewEvery = TimeSpan.Zero,
            TurnsPerSession = 2
        }, now: () => now);

        // WHAT A FAILED TURN COSTS IS ITS OWN POSITION'S REST (U-turn-bounds-2, changed in the open): this test read the 30 s and 60 s the turn returned, which
        // the whole lane then slept. The turn now returns zero so the lane moves on, and the same doubling figures stand on the position.
        TimeSpan RestOfTheChair() => loop.StandingAsideFor(CouncilRoles.Operations)!.Value.Until - now;

        var chair = host.Conversations[CouncilRoles.Operations];
        var research = host.Conversations[CouncilRoles.Research];
        chair.Exit = 2;                                  // every chair turn fails

        var earlier = DateTimeOffset.UtcNow.AddMinutes(-2);
        void Wake(string role, int n) => host.Events!.Raise(
            MissionEventIds.ForRole($"{MissionEventKind.Review}:{n}", role),
            MissionEventKind.Review, earlier.AddSeconds(n), role: role);

        // TWO CHAIR TURNS, both failing, which is exactly its allowance of one CLI session.
        for (var i = 1; i <= 2; i++)
        {
            Wake(CouncilRoles.Operations, i);
            Assert.Equal(TimeSpan.Zero, await loop.TurnAsync());
            Assert.Equal(TimeSpan.FromSeconds(i == 1 ? 30 : 60), RestOfTheChair());
            now += RestOfTheChair();
        }

        Assert.Equal(2, chair.Sent.Count);
        Assert.Equal(0, chair.Stops);

        // THE RESEARCH DIRECTOR'S FIRST TURN, which ends cleanly. Its session has taken NO turns, so
        // nothing rotates it: one counter between them would throw away the session of the role that
        // had not used it, and leave the long context of the role that had.
        Wake(CouncilRoles.Research, 3);
        await loop.TurnAsync();

        Assert.Single(research.Sent);
        Assert.Equal(0, research.Stops);

        // AND THE CHAIR'S RUN OF FAILURES IS STILL ITS OWN: its third failed turn doubles to 120s.
        // One counter between them would have been reset by the clean turn above and this would be
        // thirty seconds — a role that cannot start, retried as though it were healthy, because a
        // different role is. Its own third turn is also where its session is rotated.
        Wake(CouncilRoles.Operations, 4);
        Assert.Equal(TimeSpan.Zero, await loop.TurnAsync());
        Assert.Equal(TimeSpan.FromSeconds(120), RestOfTheChair());
        Assert.Equal(1, chair.Stops);
    }

    /// <summary>
    /// EACH ROLE ASKS TO BE WOKEN IN ITS OWN <c>next.json</c>, and the wake that answers it is that
    /// role's. One shared file would let whichever role ran last decide when the other works, and a
    /// self-wake with no role on it would be answered by the chair — one role asking to be left
    /// alone and the other one waking up.
    /// </summary>
    [Fact]
    public async Task A_roles_request_to_be_left_alone_is_read_from_its_own_folder()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var host = new CouncilHost(db, root, new Concurrency());
        var now = Noon();
        var loop = new MissionLoop(host, NoHeartbeat, now: () => now);

        File.WriteAllText(
            Path.Combine(host.HomeFor(CouncilRoles.Research), ".tradeagent", "next.json"),
            """{"after_seconds": 600}""");

        host.Events!.Raise(MissionEventIds.ForRole(MissionEventIds.Review(now), CouncilRoles.Research),
            MissionEventKind.Review, now, role: CouncilRoles.Research);

        var wait = await loop.TurnAsync();

        Assert.InRange(wait, TimeSpan.FromSeconds(590), TimeSpan.FromSeconds(600));
        var self = host.Events.OfKind(MissionEventKind.Self).Single();
        Assert.Equal(CouncilRoles.Research, self.For);

        // Consumed, so the request does not become "every turn is ten minutes apart, for ever".
        Assert.False(File.Exists(
            Path.Combine(host.HomeFor(CouncilRoles.Research), ".tradeagent", "next.json")));
    }

    /// <summary>
    /// A ROLE'S WAKE FOLDER LINKED TO ANOTHER'S IS NEVER CONSUMED THROUGH (<c>U-execution-environment</c> fix pass 4, the second re-review's
    /// [P3] 6). An executor's cell writes its whole home, <c>.tradeagent</c> included, and the loop consumes <c>next.json</c> there in the
    /// unconfined app: with that folder a link to another position's, the other position's request to be left alone was deleted and lost.
    /// It remains, and the turning role asked for nothing.
    /// </summary>
    [UnixFact]
    public async Task A_wake_folder_linked_to_another_roles_is_never_consumed_through()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var host = new CouncilHost(db, root, new Concurrency());
        var now = Noon();
        var loop = new MissionLoop(host, NoHeartbeat, now: () => now);
        var theirs = Path.Combine(host.HomeFor(CouncilRoles.Operations), ".tradeagent");
        Directory.CreateDirectory(theirs);
        File.WriteAllText(Path.Combine(theirs, "next.json"), """{"after_seconds": 600}""");
        var mine = Path.Combine(host.HomeFor(CouncilRoles.Research), ".tradeagent");
        if (Directory.Exists(mine)) Directory.Delete(mine, recursive: true);
        Directory.CreateSymbolicLink(mine, theirs);

        host.Events!.Raise(MissionEventIds.ForRole(MissionEventIds.Review(now), CouncilRoles.Research),
            MissionEventKind.Review, now, role: CouncilRoles.Research);
        await loop.TurnAsync();

        Assert.True(File.Exists(Path.Combine(theirs, "next.json")), "the other position's request to be left alone was consumed through the link");
        Assert.DoesNotContain(host.Events.OfKind(MissionEventKind.Self), e => e.For == CouncilRoles.Research);
    }

    /// <summary>
    /// M0 ATTEMPT 3's QUIET HOURS, REPLAYED — RED FIRST (<c>U-quiet-review</c>).
    ///
    /// <para><c>BUILD-STATUS.md</c>, gap (b): after the last brief and report (15:54:58Z) nothing woke
    /// either director for four hours, and the scheduled look took 16 paid turns (16:10–20:15Z) for
    /// 2.0337 USD — 53 % of the run, while the chair's own plan read "No agenda or wake is pending".
    /// Two roles, each looked at every half hour whatever had woken the turn before: 16 here too on the
    /// base.</para>
    ///
    /// <para>With the look slowing while only looks wake a role, the same four hours buy each director a
    /// look at 30, 90 and 210 minutes — six in all, and each of them still looks: the look slows, it
    /// does not stop.</para>
    /// </summary>
    [Fact]
    public async Task Attempt_threes_quiet_hours_cost_at_most_six_turns()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var host = new CouncilHost(db, root, new Concurrency());
        var events = host.Events!;
        var now = Noon();
        var loop = new MissionLoop(host, new MissionOptions { ReviewEvery = TimeSpan.FromMinutes(30) },
            now: () => now);

        // THE LAST REAL EVENTS: the chair's brief reaches Research, and its report reaches the chair.
        events.Raise(MissionEventIds.Task("brief-1"), MissionEventKind.Brief, now, role: CouncilRoles.Research);
        await loop.TurnAsync();
        now = now.AddMinutes(5);
        events.Raise(MissionEventIds.Task("report-1"), MissionEventKind.Report, now, role: CouncilRoles.Operations);
        await loop.TurnAsync();
        Assert.Equal([CouncilRoles.Research, CouncilRoles.Operations], host.Opened.Select(o => o.Role));

        // FOUR HOURS IN WHICH NOTHING HAPPENS, slept through as the loop sleeps: to the earliest wake,
        // and every turn due there taken.
        var end = now.AddHours(4);
        for (var step = 0; step < 50 && events.NextDueAt() is { } next && next <= end; step++)
        {
            now = next;
            for (var i = 0; i < 10 && events.RolesDue(now).Count > 0; i++) await loop.TurnAsync();
        }

        var quiet = host.Opened.Skip(2).ToList();
        Assert.True(quiet.Count <= 6, $"{quiet.Count} paid looks in four quiet hours; attempt 3 paid for 16");
        // EVERY ONE OF THEM A LOOK AND NOTHING ELSE: the reason line ends where the look's reason does.
        Assert.All(quiet, o => Assert.Contains(
            "- Why you are awake: a scheduled look; nothing else has happened" + Environment.NewLine, o.Prompt));
        foreach (var role in CouncilRoles.All)
            Assert.True(quiet.Any(o => o.Role == role), $"the {role} director never looked in four quiet hours");
    }
    // ---- U-council-concurrent-2, item 4: the deadline's default is applied by CODE ---------------

    /// <summary>
    /// RED FIRST: the deadline passes and the boundary stays open for ever.
    ///
    /// <para><c>docs/COUNCIL.md</c>:62 — "code applies the promotion and allocation policy so neither
    /// director can veto an eligible deployment forever". This is the end-to-end half of that: the loop
    /// settles it ITSELF, with no agent running, no launch record written and nothing charged — and the
    /// clock it settles on is the app's, because the loop SLEEPS UNTIL the deadline rather than waiting
    /// for a wake that may never come on a quiet installation.</para>
    ///
    /// <para>The two turns before it are the two the boundary bought when it opened: two assessments are
    /// two turns (:63). Since <c>U-reconcile-packet</c> (canon v3) each director that has not assessed it is
    /// reminded ONCE, a quarter of the window before the deadline — two more turns, and the deadline itself is
    /// still not a turn.</para>
    /// </summary>
    [Fact]
    public async Task The_loop_settles_a_boundary_at_its_deadline_without_launching_anything()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var now = Noon();
        var host = new CouncilHost(db, root, new Concurrency());
        var loop = new MissionLoop(host, NoHeartbeat, now: () => now);

        var boundary = host.Boundaries!.Open(BoundaryKind.Promotion, "version-a", 1,
            BoundaryDisposition.Deploy, "holdout run 9f3c under campaign 1", now).Row;

        // THE TWO TURNS THE BOUNDARY BOUGHT, one per director, and nothing more.
        await loop.TurnAsync();
        await loop.TurnAsync();
        Assert.Equal(1, Launches(db, CouncilRoles.Operations));
        Assert.Equal(1, Launches(db, CouncilRoles.Research));

        // THE ONE REMINDER EACH (U-reconcile-packet): neither director has assessed it, so each is woken once a
        // quarter of the window before the deadline — the loop sleeps until then, and both are taken.
        now = boundary.DeadlineAt.AddSeconds(-20);
        var wait = await loop.TurnAsync();
        Assert.Equal(TimeSpan.FromSeconds(5), wait);
        now = boundary.DeadlineAt.AddSeconds(-15);
        await loop.TurnAsync();
        await loop.TurnAsync();
        Assert.Equal(2, Launches(db, CouncilRoles.Operations));
        Assert.Equal(2, Launches(db, CouncilRoles.Research));

        // NOTHING IS DUE, AND THE LOOP SLEEPS UNTIL THE DEADLINE — not until the queue's next tick,
        // which on an installation with the heartbeat off is nothing at all.
        now = boundary.DeadlineAt.AddSeconds(-10);
        wait = await loop.TurnAsync();
        Assert.Equal(TimeSpan.FromSeconds(10), wait);
        Assert.True(host.Boundaries.ById(boundary.Id)!.IsOpen);

        // AT THE DEADLINE: the policy's default, written by the app, with no third launch anywhere.
        now = boundary.DeadlineAt;
        await loop.TurnAsync();

        var settled = host.Boundaries.ById(boundary.Id)!;
        Assert.Equal(BoundaryDisposition.Deploy, settled.Disposition);
        Assert.Equal(BoundaryAuthor.Policy, settled.DisposedBy);
        Assert.Equal(2, Launches(db, CouncilRoles.Operations));
        Assert.Equal(2, Launches(db, CouncilRoles.Research));
        Assert.Equal(4, host.Opened.Count);
    }

    /// <summary>
    /// EACH DIRECTOR IS TOLD ITS OWN OPEN BOUNDARIES AND THEIR DEADLINES, and what the app will answer
    /// without them. A deadline whose consequence is not stated is a date.
    ///
    /// <para>The line is composed from the LEDGER — <c>CouncilBoundaries.OpenFor</c> — so what a
    /// director is told and what the sweep will do are the same two facts read from the same row.</para>
    /// </summary>
    [Fact]
    public void The_situation_shows_a_director_its_open_boundary_its_deadline_and_the_default()
    {
        var (db, root) = Workspace();
        using var _ = db;
        var now = Noon();
        var host = new CouncilHost(db, root, new Concurrency());

        var row = host.Boundaries!.Open(BoundaryKind.Promotion, "version-a", 1,
            BoundaryDisposition.Deploy, "holdout run 9f3c under campaign 1", now).Row;

        var standing = Assert.Single(host.Boundaries.OpenFor(CouncilRoles.Research));
        var text = new MissionSituation { Role = CouncilRoles.Research, Boundaries = [standing.Line()] }
            .Text();

        Assert.Contains(row.Id, text, StringComparison.Ordinal);
        Assert.Contains("write your assessment this turn", text, StringComparison.Ordinal);
        Assert.Contains("you cannot revise it", text, StringComparison.Ordinal);
        Assert.Contains($"{row.DeadlineAt.LocalDateTime:yyyy-MM-dd HH:mm}", text, StringComparison.Ordinal);
        Assert.Contains("`deploy`", text, StringComparison.Ordinal);
        Assert.Contains("holdout run 9f3c under campaign 1", text, StringComparison.Ordinal);
    }

}
