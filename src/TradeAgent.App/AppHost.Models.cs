using TradeAgent.AgentRuntime;
using TradeAgent.Core;
using TradeAgent.Core.Db;
using TradeAgent.Gateway;

namespace TradeAgent.App;

/// <summary>
/// WHICH MODELS THE ORGANISATION'S SEATS RUN ON (<c>U-model-roster</c>): the account's own list, read by the vendor's program after each start and
/// every <see cref="RosterEvery"/>, checked model by model (<see cref="ModelRosterReader"/>) and put in force; and, for a position nobody chose a
/// model for, the first of the vendor's order its unit's day can carry. No name of a model is written here.
///
/// <para><b>What it does not move.</b> A model chosen for a position stays chosen while the account offers it. No limit, envelope or ceiling is
/// raised: the default is picked to FIT the unit's envelope, and every launch is still admitted by the meter. A model no price is known for is
/// offered only to a plan sign-in, where a turn moves no money; a key, or a payer nobody established, runs on priced models alone, so a real-money
/// ceiling is never held against a guessed rate.</para>
/// </summary>
public sealed partial class AppHost
{
    /// <summary>How often the account's list is read again: a vendor adds or retires a model over days, never over minutes.</summary>
    internal static readonly TimeSpan RosterEvery = TimeSpan.FromHours(6);

    /// <summary>How soon a reading that failed is tried again.</summary>
    internal static readonly TimeSpan RosterRetry = TimeSpan.FromMinutes(15);

    /// <summary>
    /// HOW MANY TURNS OF A MODEL A UNIT'S DAY MUST HOLD for the app to pick that model by default. A unit that can pay for one strong turn a day does
    /// one thing and waits until midnight; with four it can write, measure, read the answer and try again on the same day.
    /// </summary>
    internal const int TurnsADay = 4;

    /// <summary>The reader, replaced by a test with its own list and dry runs. The product's runs the pinned program.</summary>
    internal ModelRosterReader RosterReader { get; set; } = ModelRosterReader.Instance;

    readonly object _rosterGate = new();
    Task _rosterPass = Task.CompletedTask;
    DateTimeOffset _rosterDue = DateTimeOffset.MinValue;
    string? _rosterSaid;

    /// <summary>
    /// The seat profile the roster is kept under: the prepared runtime's, or the chosen one's before one is prepared — null for a runtime whose
    /// seats this build does not verify.
    /// </summary>
    SeatPlan? VerifiedSeat()
    {
        try
        {
            var manifest = (Agent?.Current as CliAgentRuntime)?.Manifest
                           ?? (Gateway?.Settings.SelectedRuntimeId is { Length: > 0 } id ? RuntimeCatalog.Find(id) : null);
            return manifest is { Seat: { } seat } && BrokerSeat.Offers(manifest.Id) ? seat : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// THE ACCOUNT'S LIST, READ WHERE IT IS DUE: one at a time, off the background loop — a reading starts the vendor's program and two dry runs per
    /// model. Nothing is read before the AI is prepared and signed in, because the list is the sign-in's. Never throws.
    /// </summary>
    internal Task RosterPass(DateTimeOffset now, CancellationToken ct)
    {
        if (Agent?.Current is not CliAgentRuntime { Manifest: { IsTestHostPuppet: false, Seat.ModelListArgs.Length: > 0 } manifest } cli
            || !BrokerSeat.Offers(manifest.Id) || SeatSignIn.State().SignedInClass is not { } billing)
            return Task.CompletedTask;
        lock (_rosterGate)
        {
            if (!_rosterPass.IsCompleted || now < _rosterDue) return _rosterPass;
            _rosterDue = now + RosterRetry;
            return _rosterPass = Task.Run(async () =>
            {
                try
                {
                    if (cli.ResolveExecutable() is not { } exe) return;
                    var reading = await RosterReader.ReadAsync(manifest, exe, now, ModelRoster.For(manifest.Seat), ct);
                    // ANOTHER SIGN-IN SINCE: this list is the one before it's, and the class change has already asked for a fresh reading.
                    if (SeatSignIn.State().SignedInClass != billing) return;
                    Adopt(manifest, reading, billing, now);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { Gateway.Log.TryEngineering("Models", "roster_failed", "warn", ex: ex); }
            }, CancellationToken.None);
        }
    }

    /// <summary>
    /// PUTS ONE READING IN FORCE, and says what changed: the models on offer, in the vendor's order, and every position whose chosen model the account
    /// no longer offers — it runs on the default from its next turn, because a model nobody serves cannot run, and the owner reads so here. A
    /// reading that offers nothing changes nothing: whatever was in force stands.
    /// </summary>
    internal void Adopt(RuntimeManifest manifest, RosterReading reading, string billing, DateTimeOffset now)
    {
        var seat = manifest.Seat!;
        foreach (var (model, why) in reading.LeftOut)
            Gateway.Log.TryEngineering("Models", "model_left_out", "info", metadataJson: Json.Write(new { model, why }));
        var roster = Payable(reading.Roster, billing, m => CostCatalog.Choices(manifest.Id).Any(p => string.Equals(p.Model, m, StringComparison.OrdinalIgnoreCase)));
        if (roster is null)
        {
            Say($"TradeAgent could not take the AI's models from your account ({reading.Refusal ?? "none of them has a price TradeAgent knows, and your sign-in may bill real money"}), "
                + $"so its seats run on {string.Join(" or ", BrokerSeat.Offered(seat))}. It tries again in {RosterRetry.TotalMinutes:0} minutes.", "warn");
            return;
        }
        lock (_rosterGate) _rosterDue = now + RosterEvery;
        if (!ModelRoster.Use(seat, roster)) return;
        Say($"The organisation's seats can run on the models your account offers now, the vendor's own first: {string.Join(", ", roster.Models.Select(m => m.Slug))}. "
            + "Each was checked for the tools it would be given.", "info");
        // THE POSITIONS SEATED ON THIS RUNTIME WITH A MODEL OF THEIR OWN. One off the list runs on the default, said here. One ON it may have been refused in the
        // first minute after a start, when only the shipped catalog stood: what stood it aside was about that catalog, so it looks again now.
        foreach (var p in new OrgStore(_db!).Positions().Where(p => p.Status != OrgPositionStatus.Ended && p.SeatRuntime == manifest.Id && p.SeatModel is { Length: > 0 }))
        {
            if (!roster.Holds(p.SeatModel))
                Gateway.Log.Activity($"{p.Id} was set to run on {p.SeatModel}, which your account does not offer now, so its next turn runs on TradeAgent's "
                                     + "default for it. Choose another model for it on the Organisation page if you want one.", "warn");
            Mission?.SeatChanged(p.Id);
        }
        Mission?.Wake();
        Changed?.Invoke();

        void Say(string words, string level)
        {
            if (_rosterSaid == words) return;
            _rosterSaid = words;
            Gateway.Log.Activity(words, level);
        }
    }

    /// <summary>
    /// THE MODELS OF <paramref name="roster"/> THIS SIGN-IN MAY SPEND ON: all of them on a plan, where a turn moves no money; on a key, or where nobody
    /// established who pays, only those this build has a price for. Null for none.
    /// </summary>
    internal static ModelRoster? Payable(ModelRoster? roster, string billing, Func<string, bool> priced) =>
        roster is null || billing == BillingClasses.Plan ? roster : roster.Only(priced);

    /// <summary>
    /// ANOTHER WAY IN, ANOTHER LIST: the roster of the sign-in before it ends at once — a plan's list may hold models with no price, which a key may
    /// not spend on — and the next pass reads the new one's. The shipped catalog stands meanwhile.
    /// </summary>
    void ForgetTheRoster()
    {
        try { if (VerifiedSeat() is { } seat) ModelRoster.Forget(seat); }
        catch (Exception) { /* the next reading replaces it */ }
        lock (_rosterGate) _rosterDue = DateTimeOffset.MinValue;
    }

    /// <summary>The models a verified seat may be set to now, the vendor's own first (<see cref="BrokerSeat.Offered"/>).</summary>
    internal IReadOnlyList<string> OfferedModels() => BrokerSeat.Offered(VerifiedSeat());

    /// <summary>What a head may hire on (<see cref="TradingGateway.SeatOffer"/>): the runtime the seats start on and its models, or null while none is chosen.</summary>
    internal SeatOffer? SeatOfferNow()
    {
        if (Gateway.Settings.SelectedRuntimeId is not { Length: > 0 } runtime || !BrokerSeat.Offers(runtime)) return null;
        return ModelRoster.For(VerifiedSeat()) is { } roster
            ? new SeatOffer(runtime, [.. roster.Models.Select(m => new OfferedModel(m.Slug, m.Description))])
            : new SeatOffer(runtime, [.. BrokerSeat.Models.Select(m => new OfferedModel(m, null))]);
    }

    /// <summary>
    /// THE MODEL OF A VERIFIED SEAT NOBODY CHOSE ONE FOR: the first of the vendor's order that the vendor is not refusing and of which its unit's day
    /// holds <see cref="TurnsADay"/> turns. So the chief, whose envelope is the day itself, gets a strong model, a team on a small share gets one it can
    /// use more than once, and neither is stopped by its own default. While no list has been read, the shipped default.
    /// </summary>
    string? DefaultSeatModel(string role, string seatClass, string? runtime)
    {
        if (ModelRoster.For(VerifiedSeat()) is not { } roster || runtime is null) return BrokerSeat.ModelOf(seatClass);
        var offered = roster.Models.Select(m => m.Slug).Where(m => !SeatMarks.ModelRefused(runtime, m)).ToList();
        if (offered.Count == 0) offered = [.. roster.Models.Select(m => m.Slug)];
        return BestThatFits(offered, Meter?.SmallestEnvelopeOf(role),
            m => Meter?.ReservationIf(role, SeatResolver.Of(role, runtime, m, AppAllowance)));
    }

    /// <summary>
    /// The first of <paramref name="offered"/> of which <paramref name="day"/> holds <see cref="TurnsADay"/> turns at <paramref name="turn"/> each; where
    /// none does, the cheapest. An envelope nobody can read is no reason to pick a weaker model: the meter still admits or refuses the turn.
    /// </summary>
    internal static string BestThatFits(IReadOnlyList<string> offered, decimal? day, Func<string, decimal?> turn) =>
        day is not { } whole ? offered[0]
        : offered.FirstOrDefault(m => turn(m) is { } one && one * TurnsADay <= whole)
          ?? offered.MinBy(m => turn(m) ?? decimal.MaxValue)!;
}
