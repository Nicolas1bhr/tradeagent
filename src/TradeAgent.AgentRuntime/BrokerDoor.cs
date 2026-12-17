using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using TradeAgent.Core;
using TradeAgent.Core.Board;
using TradeAgent.Security;

namespace TradeAgent.AgentRuntime;

/// <summary>
/// THE BROKER'S SHELL-FREE DOOR (<c>U-thinking-seats-b</c>, <c>docs/ORCHESTRATION.md</c> § 2.7): the app's own MCP server, on
/// loopback, through which a broker-only seat reaches the app without a shell.
///
/// <para><b>One door, one port, chosen at start:</b> a listener on <c>127.0.0.1:0</c> speaking the smallest subset of MCP's
/// streamable HTTP that codex 0.160.1 needs — HTTP/1.1 with keep-alive, a JSON-RPC body per POST answered with a JSON body,
/// <c>initialize</c>, <c>notifications/initialized</c>, <c>ping</c>, <c>tools/list</c> and <c>tools/call</c>. No server-sent
/// events: a GET is answered 405, which the transport reads as "this server opens no stream". codex speaks MCP over stdio or
/// streamable HTTP only, and with <c>CODEX_EXEC_SERVER_URL=none</c> over HTTP only (the thinking-seats survey, § 4), so this is
/// the one transport a broker-only codex seat can use.</para>
///
/// <para><b>It adds no authority.</b> What it serves is the harness's own surface — <see cref="GrantedWorkerTools"/>, the same
/// object, so the same default deny, the same <c>tool_call</c> rows, the same write roots — and every operation still goes
/// through the gateway's own handler under the identity the app assigned. There is no operator op behind it (AUTH-001) and no
/// op the pipe lacks.</para>
/// </summary>
public sealed class BrokerDoor : IAsyncDisposable
{
    /// <summary>The path the door answers on. Anything else is a 404.</summary>
    public const string Route = "/mcp";

    /// <summary>The largest request body the door reads. A tool call's arguments are a page of text, not a dataset.</summary>
    public const int MaxRequestBytes = 1 << 20;

    /// <summary>The largest header block the door reads before it gives up on a request.</summary>
    public const int MaxHeaderBytes = 16 * 1024;

    /// <summary>The MCP revision this door speaks when the client names none it knows.</summary>
    public const string ProtocolVersion = "2025-06-18";

    static readonly string[] KnownProtocols = ["2025-06-18", "2025-03-26"];

    readonly ConcurrentDictionary<Connection, byte> _live = new();

    /// <summary>
    /// EVERY CONNECTION'S HANDLER STILL RUNNING (fix pass 1, R1) — the pipe's <c>_handlers</c>, for the door. A handler inside
    /// a call is doing no I/O the door can close: it is waiting on the gateway, perhaps on a placement at the broker, and
    /// disposal that walked past it left that placement to settle after AppHost closed the gateway and the database.
    /// </summary>
    readonly ConcurrentDictionary<Task, byte> _serving = new();

    /// <summary>Stops the accept loop and every read of a NEW request. Cancelled first at disposal.</summary>
    readonly CancellationTokenSource _stop = new();

    /// <summary>
    /// What a call in flight and its reply run under: cancelled only AFTER disposal's drain, as the pipe cancels its handlers'
    /// token only after its own. The gateway call itself never takes it (<see cref="Gateway.GatewayPipeServer.CallAsGrantAsync"/>
    /// runs under the pipe's handler token), so not even this cancels an order already dispatched.
    /// </summary>
    readonly CancellationTokenSource _calls = new();
    TcpListener? _listener;
    Task? _loop;
    int _disposed;

    /// <summary>
    /// THE PIPE SERVER THE DOOR'S CALLS GO THROUGH, read at disposal for how long a call in flight may take to finish and
    /// settle: that server's own <see cref="Gateway.GatewayPipeServer.HandlerDrainTimeout"/> — derived from the connector's
    /// worst case, never picked — and its write-back margin. Null (no gateway) leaves <see cref="ReplyMargin"/> alone, enough
    /// for a verb's answer and a reply. The product reads the app's current server; the door holds no gateway of its own.
    /// </summary>
    public Func<Gateway.GatewayPipeServer?> Pipe { get; init; } = () => null;

    /// <summary>What disposal waits beyond the gateway's own drain: a reply's write, or a verb with no gateway call.</summary>
    public static readonly TimeSpan ReplyMargin = TimeSpan.FromSeconds(5);

    TimeSpan DrainTimeout() =>
        Pipe() is { } pipe ? pipe.HandlerDrainTimeout + pipe.SettleAfterCancelTimeout + ReplyMargin : ReplyMargin;

    /// <summary>
    /// Where the door is listening, once <see cref="Start"/> has run — <c>http://127.0.0.1:&lt;port&gt;/mcp</c>, the URL a seat's
    /// MCP configuration names (part c). Null before the start and after the stop.
    /// </summary>
    public Uri? Url { get; private set; }

    /// <summary>The launch grants the door recognises: the process-wide register, as the pipe's.</summary>
    public AgentGrants Grants { get; init; } = AgentGrants.Shared;

    /// <summary>What the door's pinned program is called in a refusal: the peer-image rule's <see cref="PeerRule.Program"/>.</summary>
    public const string RuntimeWord = "pinned AI runtime";

    /// <summary>
    /// WHAT THE PROCESS ON THE OTHER END MUST BE: the pinned codex program, by path and digest (<see cref="PeerRule"/>, the pipe's
    /// own rule with the runtime's pin), read per connection. Null — no pin this build recognises — refuses every grant: the
    /// door's only legitimate client is that one program, with no shell and no children, so the image conjunct is exact.
    /// </summary>
    public Func<PeerRule?> Image { get; init; } = () => null;

    /// <summary>
    /// THE PRODUCT'S IMAGE RULE: the codex program this build pins, where this computer has it. The pin is the BUILT-IN
    /// manifest's — code, never <c>runtimes.json</c>, which replaces a manifest whole and which any same-user process can rewrite
    /// (<c>docs/ORCHESTRATION.md</c> § 2.7, "Seat classes live in code"). The managed-runtime folder is NOT forbidden here, as it
    /// is to the pipe's peer: it is where the pinned codex is installed. The agent's workspace is. Null when this build pins no
    /// codex for this computer, which refuses every grant at the door.
    /// </summary>
    public static PeerRule? PinnedCodex()
    {
        var codex = RuntimeCatalog.BuiltIn().FirstOrDefault(m => m.Id == CodexId);
        if (codex?.Install.ExecutableSha256 is not { Length: > 0 } pin) return null;
        return new PeerRule(Program(new CliAgentRuntime(codex).ResolveExecutable()), pin.Trim(), ToolsDir: null,
            WorkspaceDir: Paths.Workspace, RuntimeWord);
    }

    /// <summary>
    /// THE FILE THAT RUNS, not the name it was found by. A runtime found on PATH is often a link (the vendor's own installer puts
    /// <c>~/.local/bin/codex</c> → its release folder's <c>bin/codex</c>), and the kernel names a peer by the program it runs,
    /// resolved — so the rule records the link's final target, which is also the file the pin was hashed through. MEASURED on the
    /// dev Mac with codex 0.160.1: recording the link refused the pinned codex inside its own attempt. A path that cannot be
    /// resolved is kept as found, and then refuses as not the pin rather than passing.
    /// </summary>
    static string? Program(string? found)
    {
        if (found is null) return null;
        try { return File.ResolveLinkTarget(found, returnFinalTarget: true)?.FullName ?? found; }
        catch (Exception) { return found; }
    }

    /// <summary>The built-in manifest whose program the door's peer must be.</summary>
    public const string CodexId = "codex";

    /// <summary>
    /// WHICH PROCESS HOLDS THE OTHER END OF A CONNECTION THE DOOR ACCEPTED, from its two endpoints — the door's, the client's —
    /// asked once per accepted connection. Overridable so a test can hand the check an answer the kernel will not give on
    /// demand; the product never sets it.
    /// </summary>
    public Func<IPEndPoint, IPEndPoint, PeerFacts?> PeerOf { get; init; } = TcpPeer.OwnerOf;

    /// <summary>The program a pid runs, as the kernel names it. Overridable for the same reason; the product never sets it.</summary>
    public Func<int, string?> ImageOf { get; init; } = PeerImage.PathOf;

    /// <summary>
    /// THE SURFACE ONE GRANT IS SERVED, or null for none: the harness's own <see cref="GrantedWorkerTools"/> under the grant's role
    /// and attempt (<see cref="ToolsFor"/>). Asked per request, so a grant's surface is the one the app composes now.
    /// </summary>
    public Func<AgentGrant, IWorkerTools?> Tools { get; init; } = _ => null;

    /// <summary>
    /// The most one tool result carries over the door. A longer answer is cut at a character boundary, with words saying how
    /// big it was and that the rest is fetched by id — the harness's own retrieval bound per call.
    /// </summary>
    public const int MaxResultBytes = GrantedWorkerTools.MaxBytesPerCall;

    /// <summary>
    /// THE SURFACE THE APP SERVES A GRANT ON THE DOOR — the harness's, the same class with the same default deny, rows and write
    /// roots (<c>docs/ORCHESTRATION.md</c> § 2.9, one authority implementation) — under the grant's role, its attempt, and its
    /// ORDER permission as issued: an Operations launch issued beside a neighbour reaches the gateway as the pipe would serve it,
    /// withheld (<see cref="Gateway.GatewayPipeServer.CallAsGrantAsync"/>), never as its role alone.
    /// </summary>
    public static IWorkerTools ToolsFor(AgentGrant grant, Func<string, string> home, Func<Gateway.GatewayPipeServer?> server,
        Core.Db.ToolCallStore? ledger) =>
        new GrantedWorkerTools(grant.Role,
            home: () => home(grant.Role),
            attempt: () => grant.AttemptId,
            gateway: () => server() is { } s ? new GrantCalls(s, grant) : null,
            ledger: ledger,
            session: () => SessionOf(grant),
            deliver: Bounded);

    /// <summary>
    /// THE SESSION A GRANT'S DOOR CALLS CARRY: one per LAUNCH (fix pass 1, R2) — its attempt, minted per launch
    /// (<c>U-mint-per-launch</c>) — never per role. The gateway binds a reused request id to the session that made it
    /// (<c>CompositeBindingOrThrow</c>), and a session named by role alone made every launch of a role one session for ever, so
    /// a later launch reusing a finished sweep's id was answered from that sweep while its own orders stayed working. The door
    /// serves no grant that names no attempt (<see cref="Binding"/>), so this is never the bare prefix.
    /// </summary>
    public static string SessionOf(AgentGrant grant) => $"door-{grant.AttemptId}";

    /// <summary>The gateway seen through one grant: every call carries the grant itself, whatever role and attempt it is handed.</summary>
    sealed class GrantCalls(Gateway.GatewayPipeServer server, AgentGrant grant) : IGatewayCalls
    {
        public Task<IpcResponse> CallAsync(IpcRequest req, string? role, string? attemptId, CancellationToken ct = default) =>
            server.CallAsGrantAsync(req, grant, ct);
    }

    /// <summary>
    /// ONE OF THE ORGANISATION'S VERBS, SERVED ON THE DOOR BESIDE THE HARNESS'S TOOLS (<c>docs/ORCHESTRATION.md</c> § 2.9): O5a's
    /// mandate verbs (<see cref="OrganisationVerbs"/>); O5b's <c>decision-*</c>/<c>forecast-*</c>/<c>escalation-*</c>/<c>lateral-*</c>
    /// join here. Run under the grant; never reached unless <see cref="VerbGate"/> passes the attempt.
    /// </summary>
    public sealed record DoorVerb(ToolSpec Spec, Func<AgentGrant, string, CancellationToken, Task<ToolAnswer>> Run)
    {
        /// <summary>
        /// The pipe op this verb runs, or null for a verb that names none (a test's). A board op (<see cref="Ops.IsBoard"/>) is served to a
        /// board seat's grant alone, and every other verb never to one (<see cref="VerbsFor"/>).
        /// </summary>
        public string? Op { get; init; }
    }

    /// <summary>The organisation's verbs this door serves; a verb's name may be no harness tool's and no pipe op's.</summary>
    public IReadOnlyList<DoorVerb> Verbs { get; init; } = [];

    /// <summary>
    /// THE VERBS ONE GRANT IS SERVED (<c>U-board-alive</c> item 1; R24 § 4.2, ORCHESTRATION § 2.9): a seat of the security board — its
    /// grant's role a board id (<see cref="BoardSeats.IsBoardId"/>) — is served EXACTLY the board's verbs (<see cref="Ops.Board"/>) and
    /// nothing else of the door; every other grant — a position, the chief included — is served every verb BUT the board's. The pipe's own
    /// gates decide again behind this (<c>BoardVerbCaller</c>, <c>OrgVerbCaller</c>); this is what each is offered and what it may call.
    /// </summary>
    public IReadOnlyList<DoorVerb> VerbsFor(AgentGrant grant) =>
        BoardSeats.IsBoardId(grant.Role)
            ? [.. Verbs.Where(v => v.Op is { } op && Ops.IsBoard(op))]
            : [.. Verbs.Where(v => v.Op is not { } op || !Ops.IsBoard(op))];

    /// <summary>What a board seat's door says of any tool but the board's verbs: its door carries those alone.</summary>
    public static string BoardSeatOnlyVerbs(string name) =>
        $"'{name}' is not served to a seat of the security board: its door carries the board's verbs alone ("
        + string.Join(", ", Ops.Board.Select(VerbName)) + "). A board seat reads, writes and trades nothing else here, and places, changes or "
        + "times no order. Nothing was run.";

    /// <summary>
    /// THE ORGANISATION'S VERBS AS THE DOOR SERVES THEM (<c>U-org-assignments-a</c> fix pass 1, item 4): one per
    /// <see cref="Ops.Organisation"/> op, named <see cref="VerbName"/>, described and parameterised by the gateway's own schema,
    /// each running ITS op on the pipe under the grant (<see cref="Gateway.GatewayPipeServer.CallAsGrantAsync"/>) — so the pipe's
    /// own gate (<c>OrgVerbCaller</c>: the active position the grant proved, its launch's RECORDED assurance) decides again behind
    /// <see cref="VerbGate"/>, and the mandate row decides who may judge, deliver or cancel. The pipe server is read per call.
    /// </summary>
    public static IReadOnlyList<DoorVerb> OrganisationVerbs(Func<Gateway.GatewayPipeServer?> server) => PipeVerbs(Ops.Organisation, server);

    /// <summary>
    /// THE SECURITY BOARD'S VERBS AS THE DOOR SERVES THEM (<c>U-board-alive</c> item 1; R24 § 4.2): one per <see cref="Ops.Board"/> op —
    /// narrow, propose, decide (confirm or refuse), list, show, and a proposal of the board's own power — named <see cref="VerbName"/>,
    /// described by the gateway's own schema, each running ITS op on the pipe under the grant, whose <c>BoardVerbCaller</c> decides again:
    /// an active seat of the board, on a launch the ledger recorded under it, at its recorded assurance. Served to a board seat's grant
    /// alone (<see cref="VerbsFor"/>). None places, alters, times or sizes an order, and none reaches the owner's authority.
    /// </summary>
    public static IReadOnlyList<DoorVerb> BoardVerbs(Func<Gateway.GatewayPipeServer?> server) => PipeVerbs(Ops.Board, server);

    static IReadOnlyList<DoorVerb> PipeVerbs(IReadOnlyList<string> ops, Func<Gateway.GatewayPipeServer?> server)
    {
        ArgumentNullException.ThrowIfNull(server);
        var described = Gateway.GatewaySchema.Ops();
        return [.. ops.Select(op =>
        {
            var spec = AsTheDoorNames(described.Single(o => o.Op == op));
            var name = VerbName(op);
            return new DoorVerb(new ToolSpec(name, spec.Description, GrantedWorkerTools.OpArgsSchema(spec)),
                (grant, arguments, ct) => RunOrganisationVerb(op, name, server, grant, arguments, ct)) { Op = op };
        })];
    }

    /// <summary>
    /// A VERB'S DESCRIPTION WITH EVERY OTHER VERB IT NAMES AS THIS DOOR SERVES IT (<c>U-kit-reach</c>): the schema is written for the pipe, whose
    /// op is <c>'mandate-assign'</c>, and a seat with no command line has only <c>mandate_assign</c> — told to see the first, it is told
    /// of a tool it was never given. Quoted names alone, so no other word of the text is touched.
    /// </summary>
    static Gateway.GatewaySchema.OpSpec AsTheDoorNames(Gateway.GatewaySchema.OpSpec spec)
    {
        static string Said(string text) => Ops.Organisation.Concat(Ops.Board).Aggregate(text, (t, op) =>
            t.Replace($"'{op}'", $"'{VerbName(op)}'", StringComparison.Ordinal));
        return spec with { Description = Said(spec.Description), Args = [.. spec.Args.Select(a => a with { Description = Said(a.Description) })] };
    }

    /// <summary>
    /// THE DOOR'S NAME FOR AN ORGANISATION OP: its words joined by <c>_</c> (<c>mandate-list</c> is <c>mandate_list</c>) — a
    /// tool's name in MCP's style, and never a pipe op's or a harness tool's, which <see cref="Start"/> refuses (§ 2.9).
    /// </summary>
    public static string VerbName(string op) => op.Replace('-', '_');

    static async Task<ToolAnswer> RunOrganisationVerb(string op, string name, Func<Gateway.GatewayPipeServer?> server,
        AgentGrant grant, string arguments, CancellationToken ct)
    {
        if (server() is not { } pipe)
            return ToolAnswer.Refused($"'{name}' cannot be answered: TradeAgent's gateway is not running.", name);
        Dictionary<string, JsonElement>? args = null;
        if (!string.IsNullOrWhiteSpace(arguments))
        {
            try
            {
                using var parsed = JsonDocument.Parse(arguments);
                if (parsed.RootElement.ValueKind != JsonValueKind.Object)
                    return ToolAnswer.Refused($"'{name}' takes a JSON object of its arguments, and nothing was run.", name);
                args = parsed.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.Ordinal);
            }
            catch (JsonException ex)
            {
                return ToolAnswer.Refused($"'{name}''s arguments were not JSON this build could read ({ex.Message}), and nothing was run.", name);
            }
        }
        var response = await pipe.CallAsGrantAsync(new IpcRequest
        {
            Op = op, Session = SessionOf(grant), RequestId = "door-" + Guid.NewGuid().ToString("n")[..16], Args = args
        }, grant, ct);
        if (response.Ok) return ToolAnswer.Ok(Json.Write(response.Data), name);
        var error = response.Error;
        return ToolAnswer.Refused($"{error?.Code}: {error?.UserMessage} ({error?.Message})", name);
    }

    /// <summary>
    /// WHETHER THIS ATTEMPT MAY USE AN ORGANISATION VERB: null when the seat assurance the activation gate RECORDED for the attempt
    /// carries decision verbs, the refusal in words otherwise — never headship, never a role name (ORCHESTRATION § 2.3, § 2.9).
    /// The answer is the activation gate's (<c>U-thinking-seats-a</c>: <c>CapabilityPolicy.Minimum(Capability.DecisionVerbs)</c>
    /// against the attempt's recorded <c>ai_attempt.assurance</c>): the app sets <see cref="RecordedAssurance"/>. A door composed
    /// without one refuses EVERY verb — refuse, never guess.
    /// </summary>
    public Func<AgentGrant, string?> VerbGate { get; init; } = NoRecordedAssurance;

    /// <summary>
    /// THE PRODUCT'S GATE (<c>U-thinking-seats-b</c> item 4, on part a's rung 39): the seat assurance the admission RECORDED on the
    /// attempt's <c>ai_attempt</c> row, against part a's one policy — <see cref="Core.Db.CapabilityPolicy.Minimum"/> of
    /// <see cref="Core.Db.Capability.DecisionVerbs"/>, MEDIATED (the orchestrator's ruling: a broker-only, brokered or confined seat
    /// passes, a puppet is mediated and passes, an unconfined seat never). Null to serve, the refusal in words otherwise. Read per
    /// call, from the row and from nothing else: an attempt with no row, no recorded word, a word this build does not name
    /// (<see cref="Core.Db.SeatClasses.Name"/>) or a read that fails is refused — refuse, never guess.
    /// </summary>
    public static Func<AgentGrant, string?> RecordedAssurance(Func<string, Core.Db.AiAttempt?> attemptOf)
    {
        ArgumentNullException.ThrowIfNull(attemptOf);
        return grant =>
        {
            var minimum = Core.Db.CapabilityPolicy.Minimum(Core.Db.Capability.DecisionVerbs);
            string? recorded;
            try { recorded = attemptOf(grant.AttemptId)?.Assurance; }
            catch (Exception ex)
            {
                return $"the seat assurance recorded for attempt {grant.AttemptId} could not be read ({ex.Message}), so it holds no " +
                       "organisational decision right";
            }
            var assurance = Enum.GetValues<Core.Db.SeatAssurance>()
                .Where(a => string.Equals(Core.Db.SeatClasses.Name(a), recorded, StringComparison.Ordinal))
                .Select(a => (Core.Db.SeatAssurance?)a).FirstOrDefault();
            if (assurance is not { } carried)
                return $"the seat assurance recorded for attempt {grant.AttemptId} could not be read " +
                       $"({(recorded is null ? "none is recorded" : $"'{recorded}' is not one this build names")}), so it holds no " +
                       "organisational decision right";
            return carried < minimum
                ? $"attempt {grant.AttemptId} is recorded {Core.Db.SeatClasses.Name(carried)}, and an organisation verb needs at least a " +
                  $"{Core.Db.SeatClasses.Name(minimum)} seat, so it holds no organisational decision right"
                : null;
        };
    }

    /// <summary>The gate of a door composed with no ledger to read: nothing recorded, so nothing carries a decision verb.</summary>
    public static string? NoRecordedAssurance(AgentGrant grant) =>
        $"TradeAgent has recorded no seat assurance for attempt {grant.AttemptId}, so it holds no organisational decision right: an " +
        "organisation verb is served only to an attempt whose recorded assurance carries it, never by role or headship";

    /// <summary>Where a verb's call is recorded, as the harness's calls are: one <c>tool_call</c> row each, served or refused.</summary>
    public Core.Db.ToolCallStore? Ledger { get; init; }

    /// <summary>
    /// The door's own record: a line per decision, never a token. The app writes it to its engineering log; a test reads it.
    /// </summary>
    public Action<string>? Log { get; init; }

    /// <summary>
    /// Opens the door on an ephemeral loopback port, and subscribes to the register's endings while it is open — here and not in
    /// a constructor, because <see cref="Grants"/> is an <c>init</c> property. Once; a second call does nothing.
    /// </summary>
    public void Start()
    {
        if (_listener is not null) return;
        // A VERB NAMED LIKE A HARNESS TOOL OR A PIPE OP IS REFUSED BEFORE THE DOOR OPENS (ORCHESTRATION § 2.9, the orchestrator's
        // 2026-10-16 ruling): `cancel` is already an order op that moves money, and a name meaning two things is a name a seat
        // can be tricked by.
        var taken = GrantedWorkerTools.Granted.Select(t => t.Name)
            .Concat(Gateway.GatewaySchema.Ops().Select(o => o.Op)).Append(Ops.Hello)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var verb in Verbs)
            if (!taken.Add(verb.Spec.Name))
                throw new InvalidOperationException(
                    $"the organisation verb '{verb.Spec.Name}' shares its name with a harness tool, a pipe op or another verb, so the door does not open");
        Grants.Ended += OnGrantEnded;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _listener = listener;
        Url = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture)}{Route}");
        _loop = Task.Run(() => AcceptLoop(_stop.Token));
    }

    async Task AcceptLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener!.AcceptTcpClientAsync(ct); }
            catch (Exception) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException)
            {
                if (ct.IsCancellationRequested) return;
                continue;
            }
            // TRACKED, as the pipe tracks its handlers: disposal waits for this task, not merely for the loop that started it.
            var serving = Task.Run(() => Serve(client, ct, _calls.Token), CancellationToken.None);
            _serving[serving] = 0;
            _ = serving.ContinueWith(t => _serving.TryRemove(t, out _), TaskScheduler.Default);
        }
    }

    /// <param name="ct">Stops the read of a new request: cancelled first at disposal.</param>
    /// <param name="calls">What a request already read is answered and replied under: cancelled only after disposal's drain.</param>
    async Task Serve(TcpClient client, CancellationToken ct, CancellationToken calls)
    {
        var connection = new Connection(client);
        _live[connection] = 0;
        try
        {
            // WHO IS ON THE OTHER END, ASKED ONCE, AT THE ACCEPT: the process the kernel names for this connection, when it
            // started and what program it runs. Nothing here is a verdict yet — the grant it presents names the container it
            // is checked against — and nothing that fails here is a pass: a null is refused when a grant is presented.
            connection.Accepted = Core.ProcessClock.Now();
            try
            {
                connection.Peer = PeerOf((IPEndPoint)client.Client.LocalEndPoint!, (IPEndPoint)client.Client.RemoteEndPoint!);
                connection.PeerProgram = connection.Peer is { } named ? ImageOf(named.Pid) : null;
            }
            catch (Exception) { connection.Peer = null; }
            client.NoDelay = true;
            var stream = client.GetStream();
            var reader = new HttpReader(stream);
            while (!ct.IsCancellationRequested)
            {
                var request = await reader.ReadAsync(ct);
                if (request is null) return;
                // INSIDE THE CALL from here to the reply: an ending that arrives now closes the connection after it, rather
                // than cutting a tool call in half. An ending that arrived before refuses the request at the token check.
                if (!connection.EnterCall()) return;
                HttpAnswer response;
                bool endedMidCall;
                try { response = await Answer(connection, request, calls); }
                finally { endedMidCall = connection.LeaveCall(); }
                var close = response.Close || request.WantsClose || endedMidCall;
                await response.WriteAsync(stream, close, calls);
                if (close) return;
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
        {
            // The client went away, or the door is closing. Normal.
        }
        finally
        {
            _live.TryRemove(connection, out _);
            connection.Close();
        }
    }

    /// <summary>
    /// A LAUNCH GRANT HAS ENDED, SO THE DOOR CONNECTIONS IT AUTHENTICATED CLOSE — as the pipe's do. A connection inside a call
    /// answers that call and closes on the way out; every other closes now. Idempotent: an ending may be raised twice.
    /// </summary>
    void OnGrantEnded(string token)
    {
        foreach (var connection in _live.Keys)
        {
            if (!AgentGrants.SameToken(connection.Token, token)) continue;
            if (connection.End()) connection.Close();
        }
    }

    async Task<HttpAnswer> Answer(Connection connection, HttpRequest request, CancellationToken ct)
    {
        if (request.Malformed is { } why) return HttpAnswer.Text(400, why, close: true);

        // A BROWSER PAGE IS NEVER A CALLER. Loopback is reachable from any page the owner opens, and a page's request carries an
        // Origin; the only legitimate client — the seat's own runtime — sends none (MCP, streamable HTTP: validate Origin).
        if (request.Header("Origin") is not null)
        {
            Log?.Invoke("door: refused a request that carried an Origin");
            return HttpAnswer.Text(403, "the door does not answer a request sent by a web page", close: true);
        }

        if (Authenticate(connection, request) is { } refused) return refused;

        if (request.Target != Route) return HttpAnswer.Text(404, $"the door answers on {Route} only");
        if (request.Method != "POST")
            return HttpAnswer.Text(405, "the door answers a POST of one JSON-RPC message and opens no stream") with
            {
                Headers = [("Allow", "POST")]
            };

        return await Rpc(connection, request.Body, ct);
    }

    async Task<HttpAnswer> Rpc(Connection connection, byte[] body, CancellationToken ct)
    {
        JsonElement message;
        try
        {
            using var doc = JsonDocument.Parse(body);
            message = doc.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            return HttpAnswer.Json(200, RpcError(null, -32700, $"the body is not JSON this door can read ({ex.Message})"));
        }

        if (message.ValueKind != JsonValueKind.Object)
            return HttpAnswer.Json(200, RpcError(null, -32600, "the door takes one JSON-RPC message per request, never a batch"));

        var id = message.TryGetProperty("id", out var i) && i.ValueKind is JsonValueKind.String or JsonValueKind.Number ? i.Clone() : (JsonElement?)null;
        var method = message.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
        if (method is null) return HttpAnswer.Json(200, RpcError(id, -32600, "a JSON-RPC request names its method"));

        // A NOTIFICATION IS ACCEPTED AND ANSWERED WITH NOTHING (MCP, streamable HTTP: 202, no body).
        if (id is null) return HttpAnswer.Empty(202);

        var parameters = message.TryGetProperty("params", out var p) && p.ValueKind == JsonValueKind.Object ? p : default;
        object result;
        switch (method)
        {
            case "initialize":
                result = Initialize(parameters);
                break;
            case "ping":
                result = new Dictionary<string, object>();
                break;
            case "tools/list":
                result = new Dictionary<string, object>
                {
                    // THE HARNESS'S TOOLS, AND THE VERBS ONLY FOR AN ATTEMPT THE GATE PASSES: a seat is not offered what it may not use.
                    // A BOARD SEAT IS OFFERED THE BOARD'S VERBS AND NOTHING ELSE (U-board-alive item 1): no harness tool at all.
                    ["tools"] = (BoardSeats.IsBoardId(connection.Grant!.Role) ? [] : Tools(connection.Grant!)?.Offered ?? [])
                        .Concat(VerbGate(connection.Grant!) is null ? VerbsFor(connection.Grant!).Select(v => v.Spec) : [])
                        .Select(t => new Dictionary<string, object>
                        {
                            ["name"] = t.Name, ["description"] = t.Description, ["inputSchema"] = t.Parameters
                        }).ToArray()
                };
                break;
            case "tools/call":
                result = await Call(connection.Grant!, id.Value, parameters, ct);
                break;
            default:
                return HttpAnswer.Json(200, RpcError(id, -32601, $"'{method}' is not a method this door answers"));
        }
        Log?.Invoke($"door: {method} accepted for the {CouncilRoles.Title(connection.Grant!.Role)}'s attempt {connection.Grant.AttemptId}");
        return HttpAnswer.Json(200, RpcResult(id.Value, result));
    }

    /// <summary>
    /// WHO IS CALLING, ON EVERY REQUEST: the bearer must be a launch grant the register calls live NOW — not absent, unknown,
    /// expired or pending, and not one whose turn is over (the pipe's grace is for a <c>trade</c> started late; the door's only
    /// client is the launch's own process, which has no call left to finish) — and a connection serves the one grant it first
    /// proved, never a token swapped in later. Null means carry on; a refusal is a 401 in words, and the connection closes:
    /// one chance per connection, as on the pipe.
    /// </summary>
    HttpAnswer? Authenticate(Connection connection, HttpRequest request)
    {
        var bearer = Bearer(request.Header("Authorization"));
        var verdict = Grants.Verify(bearer);
        string? why = verdict.State switch
        {
            GrantState.Valid when verdict.Grant!.TurnOver =>
                $"the turn the launch grant presented was issued for (attempt {verdict.Grant.AttemptId}) is over",
            GrantState.Valid when connection.Token is { } proved && !AgentGrants.SameToken(proved, bearer) =>
                "this connection proved a different launch grant, and a connection serves the one it proved",
            GrantState.Valid => null,
            _ => verdict.Reason
        };

        if (why is not null)
        {
            Log?.Invoke($"door: refused a request: {why}");
            return HttpAnswer.Text(401, why, close: true) with { Headers = [("WWW-Authenticate", "Bearer")] };
        }

        var grant = verdict.Grant!;
        if (connection.Token is null)
        {
            // THE FIRST GRANT THIS CONNECTION PRESENTS IS BOUND TO IT HERE, OR THE CONNECTION IS REFUSED. Once: the process on
            // the other end of an accepted connection cannot change, so the answer cannot either.
            if (Binding(connection, grant) is { } outside)
            {
                var refusal = $"this connection presented the launch grant of the {CouncilRoles.Title(grant.Role)}'s attempt " +
                              $"{grant.AttemptId}, and {outside} — it is served only to the {RuntimeWord} inside " +
                              $"{grant.Container?.Name ?? "the container TradeAgent made for that attempt"}";
                Log?.Invoke($"door: refused a connection: {refusal}");
                return HttpAnswer.Text(403, refusal, close: true);
            }
            connection.Token = grant.Token;
            Log?.Invoke($"door: bound a connection from process {connection.Peer!.Pid} to the {CouncilRoles.Title(grant.Role)}'s " +
                        $"attempt {grant.AttemptId}");
        }
        connection.Grant = grant;
        return null;
    }

    /// <summary>
    /// NULL WHEN THE PEER IS THE PINNED RUNTIME INSIDE THE GRANT'S CONTAINER, and the reason otherwise — the pipe's three
    /// conjuncts over a TCP peer (<c>docs/ORCHESTRATION.md</c> § 2.3): the kernel named the process and it started no later than
    /// the accept (a pid handed on since is not the process that connected); the program it runs is the pin (<see cref="Image"/>);
    /// and <see cref="AttemptContainer.Contains"/> answers Member — Outside and Unknown are both refusals. The membership is the
    /// container's own answer, as landed; the door adds nothing beside the image rule.
    /// </summary>
    string? Binding(Connection connection, AgentGrant grant)
    {
        if (grant.Container is not { } container) return "it is not yet bound to a container";
        // A GRANT WITH NO ATTEMPT HAS NO SESSION OF ITS OWN (SessionOf) and no attempt for its rows: refused, never pooled.
        if (string.IsNullOrWhiteSpace(grant.AttemptId)) return "it names no attempt for its launch";
        if (connection.Peer is not { } peer) return "the operating system would not say which process holds this connection";
        if (connection.Accepted == 0 || peer.Start > connection.Accepted)
            return $"process {peer.Pid}, which the kernel names as the peer, started after the connection was accepted, " +
                   "so it is not the process that connected";
        if (Image() is not { } rule)
            return $"TradeAgent has no {RuntimeWord} recorded to check process {peer.Pid} against";
        if (PeerImage.Verdict(connection.PeerProgram, PeerImage.HashOf(connection.PeerProgram), rule) is { } notThePin)
            return notThePin;
        var verdict = container.Contains(peer);
        return verdict.Is == Membership.Member ? null : verdict.Why;
    }

    /// <summary>The token of an <c>Authorization: Bearer</c> header, or null for any other header or none.</summary>
    static string? Bearer(string? header) =>
        header is { Length: > 7 } h && h.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? h[7..].Trim() : null;

    /// <summary>
    /// ONE TOOL CALL, THROUGH THE HARNESS'S OWN SURFACE under the grant: any name — the surface's default deny answers a name it
    /// does not grant, and records it — with the model's arguments as the harness receives them, the answer cut to
    /// <see cref="MaxResultBytes"/>. A refusal is a result with <c>isError</c>, in words, never a transport error.
    /// </summary>
    async Task<Dictionary<string, object>> Call(AgentGrant grant, JsonElement id, JsonElement parameters, CancellationToken ct)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var name = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("name", out var n)
                   && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        if (name is null) return ToolResult("a tools/call names its tool", served: false);
        var arguments = parameters.TryGetProperty("arguments", out var a) && a.ValueKind != JsonValueKind.Null ? a.GetRawText() : "";

        if (VerbsFor(grant).FirstOrDefault(v => string.Equals(v.Spec.Name, name, StringComparison.Ordinal)) is { } verb)
            return await Verb(grant, verb, arguments, ct);

        // A BOARD SEAT'S DOOR SERVES NOTHING BUT THE BOARD'S VERBS (U-board-alive item 1): any other name — a harness tool, an organisation
        // verb — is refused here, before any surface is asked, and recorded as every refusal is.
        if (BoardSeats.IsBoardId(grant.Role)) return Recorded(grant, name, ToolAnswer.Refused(BoardSeatOnlyVerbs(name), name), started);

        if (Tools(grant) is not { } tools) return ToolResult("the door serves no tool to this launch", served: false);
        var answer = await tools.InvokeAsync(new ToolRequest(id.ToString(), name, arguments), ct);
        return ToolResult(Bounded(answer.Content), answer.Served);
    }

    /// <summary>
    /// AN ORGANISATION VERB: asked of <see cref="VerbGate"/> on every call — the attempt's recorded assurance, never its role — and
    /// run only when it passes; recorded either way.
    /// </summary>
    async Task<Dictionary<string, object>> Verb(AgentGrant grant, DoorVerb verb, string arguments, CancellationToken ct)
    {
        // THE CALL'S OWN WALL TIME (U-door-bounds), the gate's question included, as the harness's surface times its tools.
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        ToolAnswer answer;
        if (VerbGate(grant) is { } refused)
            answer = ToolAnswer.Refused($"'{verb.Spec.Name}' is {(verb.Op is { } op && Ops.IsBoard(op) ? "a verb of the security board" : "an organisation verb")}, "
                                        + $"and {refused}.", verb.Spec.Name);
        else
        {
            try { answer = await verb.Run(grant, arguments, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { answer = ToolAnswer.Refused($"'{verb.Spec.Name}' could not be answered: {ex.Message}", verb.Spec.Name); }
        }
        return Recorded(grant, verb.Spec.Name, answer, started);
    }

    /// <summary>
    /// ONE ANSWER, CUT AND RECORDED: the row measures what the caller receives (fix pass 1, R3) — the cut first, then the record — and the
    /// call's own wall time since <paramref name="started"/> (U-door-bounds).
    /// </summary>
    Dictionary<string, object> Recorded(AgentGrant grant, string tool, ToolAnswer answer, long started)
    {
        var delivered = Bounded(answer.Content);
        try
        {
            Ledger?.Record(new Core.Db.ToolCallRow
            {
                At = DateTimeOffset.UtcNow, Attempt = grant.AttemptId, Role = grant.Role, Tool = tool,
                Argument = answer.Summary, Bytes = Encoding.UTF8.GetByteCount(delivered), Served = answer.Served,
                Refusal = answer.Served ? null : delivered,
                Duration = System.Diagnostics.Stopwatch.GetElapsedTime(started)
            });
        }
        catch (Exception) { /* a row that could not be written does not turn a refusal into a call */ }
        return ToolResult(delivered, answer.Served);
    }

    /// <summary>
    /// The text cut so that it, WITH the words saying so, is at most <see cref="MaxResultBytes"/> — at a character boundary —
    /// or the text whole. So it is idempotent: a result already cut is within the cap and passes unchanged, which lets the
    /// product surface cut before its record (<see cref="ToolsFor"/>) and the door cut any surface it is handed.
    /// </summary>
    public static string Bounded(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length <= MaxResultBytes) return text;
        var note = Encoding.UTF8.GetBytes(
            $"\n[truncated — fetch by id: the answer was {bytes.Length:N0} bytes and one door result carries at most {MaxResultBytes:N0}]");
        var cut = MaxResultBytes - note.Length;
        while (cut > 0 && (bytes[cut] & 0xC0) == 0x80) cut--;
        return Encoding.UTF8.GetString(bytes, 0, cut) + Encoding.UTF8.GetString(note);
    }

    static Dictionary<string, object> Initialize(JsonElement parameters)
    {
        var asked = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("protocolVersion", out var v)
                    && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        return new Dictionary<string, object>
        {
            ["protocolVersion"] = asked is not null && KnownProtocols.Contains(asked) ? asked : ProtocolVersion,
            ["capabilities"] = new Dictionary<string, object> { ["tools"] = new Dictionary<string, object> { ["listChanged"] = false } },
            ["serverInfo"] = new Dictionary<string, object> { ["name"] = "tradeagent", ["version"] = Versions.App }
        };
    }

    static Dictionary<string, object> ToolResult(string text, bool served) => new()
    {
        ["content"] = new object[] { new Dictionary<string, object> { ["type"] = "text", ["text"] = text } },
        ["isError"] = !served
    };

    static string RpcResult(JsonElement id, object result) =>
        JsonSerializer.Serialize(new Dictionary<string, object> { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result });

    static string RpcError(JsonElement? id, int code, string message) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["error"] = new Dictionary<string, object> { ["code"] = code, ["message"] = message }
        });

    /// <summary>
    /// CLOSES THE DOOR AND DRAINS IT, as the pipe server drains (fix pass 1, R1; UNKNOWN-001 and recovery): no new connection
    /// and no new request; every idle connection closed now; every call in flight left to FINISH — its order to settle, its
    /// reply to be written — within the gateway's own drain bound, and only then cancelled. AppHost disposes the door before
    /// the pipe server, the gateway and the database, so a settle that completes here completes while all three are open; one
    /// still running past the bound is the pipe's to drain next, because the gateway call is the pipe's tracked handler.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        Grants.Ended -= OnGrantEnded;

        // 1. Stop taking connections and stop reading requests. A call already read is untouched by this.
        await _stop.CancelAsync();
        try { _listener?.Stop(); } catch (Exception) { /* already closed */ }

        // 2. Every connection ends as an ended grant's does: an idle one closes now, one inside a call answers it and closes.
        foreach (var connection in _live.Keys)
            if (connection.End()) connection.Close();
        if (_loop is not null)
        {
            try { await _loop.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception) { /* the loop ends on the cancel; a stop is not held up by it */ }
        }

        // 3. THEN WAIT FOR THE CALLS, with their token still uncancelled: the step that lets an order already at the broker
        //    finish and settle, and its caller hear so. Bounded by the gateway's own derived drain.
        var serving = _serving.Keys.ToArray();
        if (serving.Length > 0)
        {
            try { await Task.WhenAll(serving).WaitAsync(DrainTimeout()); }
            catch (Exception) { /* faulted or over the bound: the pipe's drain still holds the gateway call */ }
        }

        // 4. Only now cancel what is left of the replies, close what is still open, and give the unwind a moment.
        await _calls.CancelAsync();
        foreach (var connection in _live.Keys) connection.Close();
        if (serving.Length > 0)
        {
            try { await Task.WhenAll(serving).WaitAsync(ReplyMargin); }
            catch (Exception) { /* over the bound: nothing of the gateway's is waiting on it */ }
        }
        Url = null;
        _stop.Dispose();
        _calls.Dispose();
    }

    // ---- one connection -------------------------------------------------------------------------------------------------

    sealed class Connection(TcpClient client)
    {
        readonly Lock _gate = new();
        bool _inCall, _ended;

        public TcpClient Client { get; } = client;

        /// <summary>When the door accepted the connection, in the kernel's own unit (<see cref="Core.ProcessClock"/>).</summary>
        public ulong Accepted { get; set; }

        /// <summary>The process the kernel named as the other end at the accept, or null when it would not say.</summary>
        public PeerFacts? Peer { get; set; }

        /// <summary>The program that process runs, as the kernel names it, or null.</summary>
        public string? PeerProgram { get; set; }

        /// <summary>The token this connection proved on its first served request; never replaced.</summary>
        public string? Token { get; set; }

        /// <summary>The grant the current request was verified under.</summary>
        public AgentGrant? Grant { get; set; }

        /// <summary>Marks the connection inside a call: an ending that arrives now waits for the reply.</summary>
        public bool EnterCall()
        {
            lock (_gate)
            {
                if (_ended) return false;
                _inCall = true;
                return true;
            }
        }

        /// <summary>Leaves the call; true when the grant ended while it ran, so the connection closes after this reply.</summary>
        public bool LeaveCall()
        {
            lock (_gate)
            {
                _inCall = false;
                return _ended;
            }
        }

        /// <summary>The grant ended: true when the connection may close NOW, false when a call is in flight.</summary>
        public bool End()
        {
            lock (_gate)
            {
                _ended = true;
                return !_inCall;
            }
        }

        public void Close()
        {
            try { Client.Client.Shutdown(SocketShutdown.Both); } catch (Exception) { /* already gone */ }
            try { Client.Dispose(); } catch (Exception) { /* already gone */ }
        }
    }

    // ---- HTTP/1.1, the part of it the door needs ------------------------------------------------------------------------

    sealed record HttpRequest(string Method, string Target, IReadOnlyDictionary<string, string> Headers, byte[] Body, bool WantsClose,
        string? Malformed = null)
    {
        public string? Header(string name) => Headers.TryGetValue(name, out var v) ? v : null;
    }

    sealed record HttpAnswer(int Status, string? ContentType, byte[] Body, bool Close = false)
    {
        public IReadOnlyList<(string Name, string Value)> Headers { get; init; } = [];

        public static HttpAnswer Json(int status, string json, bool close = false) =>
            new(status, "application/json", Encoding.UTF8.GetBytes(json), close);

        public static HttpAnswer Text(int status, string text, bool close = false) =>
            new(status, "application/json",
                Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Dictionary<string, string> { ["error"] = text })), close);

        public static HttpAnswer Empty(int status) => new(status, null, []);

        public async Task WriteAsync(Stream stream, bool close, CancellationToken ct)
        {
            var head = new StringBuilder();
            head.Append("HTTP/1.1 ").Append(Status.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(Reason(Status)).Append("\r\n");
            if (ContentType is not null) head.Append("Content-Type: ").Append(ContentType).Append("\r\n");
            head.Append("Content-Length: ").Append(Body.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            foreach (var (name, value) in Headers) head.Append(name).Append(": ").Append(value).Append("\r\n");
            head.Append(close ? "Connection: close\r\n" : "Connection: keep-alive\r\n");
            head.Append("\r\n");
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), ct);
            if (Body.Length > 0) await stream.WriteAsync(Body, ct);
            await stream.FlushAsync(ct);
        }

        static string Reason(int status) => status switch
        {
            200 => "OK",
            202 => "Accepted",
            400 => "Bad Request",
            401 => "Unauthorized",
            403 => "Forbidden",
            404 => "Not Found",
            405 => "Method Not Allowed",
            413 => "Payload Too Large",
            _ => "Status"
        };
    }

    /// <summary>
    /// Reads one request at a time off a connection: a request line, headers to the blank line, and a body of exactly its
    /// <c>Content-Length</c>. No chunked request bodies — codex sends a length — and every bound is a refusal that closes.
    /// </summary>
    sealed class HttpReader(Stream stream)
    {
        readonly byte[] _buffer = new byte[MaxHeaderBytes + 4096];
        int _start, _end;

        public async Task<HttpRequest?> ReadAsync(CancellationToken ct)
        {
            int headerEnd;
            while ((headerEnd = HeaderEnd()) < 0)
            {
                if (_end - _start >= MaxHeaderBytes) return Bad("the request's headers are longer than the door reads");
                if (_start > 0)
                {
                    Buffer.BlockCopy(_buffer, _start, _buffer, 0, _end - _start);
                    _end -= _start;
                    _start = 0;
                }
                var read = await stream.ReadAsync(_buffer.AsMemory(_end), ct);
                if (read == 0) return null;
                _end += read;
            }

            var head = Encoding.ASCII.GetString(_buffer, _start, headerEnd - _start);
            _start = headerEnd + 4;
            var lines = head.Split("\r\n");
            var first = lines[0].Split(' ');
            if (first.Length != 3 || !first[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
                return Bad("the request line is not HTTP/1.x");

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines.Skip(1))
            {
                var colon = line.IndexOf(':');
                if (colon <= 0) return Bad("a header line has no name");
                var name = line[..colon].Trim();
                var value = line[(colon + 1)..].Trim();
                // A HEADER SAID TWICE IS REFUSED, not merged: two lengths or two credentials on one request have no honest reading.
                if (!headers.TryAdd(name, value)) return Bad($"the header '{name}' is sent more than once");
            }

            if (headers.ContainsKey("Transfer-Encoding")) return Bad("the door reads a body by its Content-Length only");
            var length = 0;
            if (headers.TryGetValue("Content-Length", out var said)
                && (!int.TryParse(said, NumberStyles.None, CultureInfo.InvariantCulture, out length) || length > MaxRequestBytes))
                return Bad($"the body's length is not one the door reads (at most {MaxRequestBytes} bytes)");

            var body = new byte[length];
            var have = Math.Min(length, _end - _start);
            Buffer.BlockCopy(_buffer, _start, body, 0, have);
            _start += have;
            while (have < length)
            {
                var read = await stream.ReadAsync(body.AsMemory(have), ct);
                if (read == 0) return null;
                have += read;
            }

            var target = first[1];
            var query = target.IndexOf('?');
            if (query >= 0) target = target[..query];
            var close = first[2] == "HTTP/1.0"
                ? !string.Equals(headers.GetValueOrDefault("Connection"), "keep-alive", StringComparison.OrdinalIgnoreCase)
                : string.Equals(headers.GetValueOrDefault("Connection"), "close", StringComparison.OrdinalIgnoreCase);
            return new HttpRequest(first[0], target, headers, body, close);
        }

        int HeaderEnd()
        {
            for (var i = _start; i + 3 < _end; i++)
                if (_buffer[i] == '\r' && _buffer[i + 1] == '\n' && _buffer[i + 2] == '\r' && _buffer[i + 3] == '\n')
                    return i;
            return -1;
        }

        static HttpRequest Bad(string why) => new("", "", new Dictionary<string, string>(), [], true, why);
    }
}
