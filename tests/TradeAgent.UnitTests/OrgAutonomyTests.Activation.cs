using System.Text.Json;
using TradeAgent.Core;
using TradeAgent.Core.Db;
using TradeAgent.Gateway;
using Xunit;

namespace TradeAgent.Tests.Unit;

/// <summary>
/// ITEM 2 (R25 D3, gap 5): A HIRE ACTIVATES ITSELF INSIDE THE GATE, AND ACTIVATION WAKES THE HIRE AND ITS HIRER. The host's facts are the
/// test's: a declared seat class per position and a proven cell or none — never a real model.
/// </summary>
public partial class OrgAutonomyTests
{
    /// <summary>
    /// A unit under <see cref="Team"/> with a vacant head, so <see cref="Head"/> — its parent's head — hires into it. <paramref name="experiment"/>:
    /// chartered as a bounded experiment collapsing 60 days on, so it hires inside its life on nothing cited, its first hire or not.
    /// </summary>
    static string SubUnit(Database db, string id, bool experiment = false)
    {
        Exec(db, "INSERT INTO org_unit(id, parent_id, kind, head_position_id, status, created_at) VALUES($t,$p,'team',NULL,'active',$at)",
            ("$t", id), ("$p", Team), ("$at", Stamp));
        if (experiment)
            Exec(db, "INSERT INTO org_event(at, unit_id, kind, decider, detail) VALUES($at, $t, 'chartered', $h, $d)",
                ("$at", Stamp), ("$t", id), ("$h", Head), ("$d", $"unit={id} kind=team parent={Team} experiment collapse_by={Sql.T(DateTimeOffset.UtcNow.AddDays(60))}"));
        return id;
    }

    static IpcRequest HireFrame(string unit, bool head = true) => Frame(Ops.OrgHire, ("unit", unit), ("rationale", "an executor for the skew"),
        ("forecasts", System.Text.Json.JsonSerializer.Serialize(new[]
        {
            new { predicate = ForecastVocabulary.UnitAdmissible, target = ForecastVocabulary.Admitted, by = DateTimeOffset.UtcNow.AddDays(45).ToString("O"), probability = 0.4m }
        })), ("head", head ? "true" : "false"));

    /// <summary>The host's facts for any position: its standing on the chart, the class <paramref name="seat"/> declares, a proven cell or not.</summary>
    static void Host(TradingGateway gw, Database db, Func<string, string?> seat, bool provenCell = true, decimal? turn = 0.10m)
    {
        gw.SeatFactsOf = id => new SeatFacts
        {
            Standing = new OrgStore(db).Standing(id),
            DeclaredClass = seat(id),
            ProvenCell = provenCell,
            ActiveBeyondLegacy = new OrgStore(db).ActivePositionsBeyondLegacy()
        };
        gw.AiReservation = _ => turn;
    }

    static long Activations(Database db, string position) => db.Read(_ =>
    {
        using var c = db.Cmd("SELECT COUNT(*) FROM org_event WHERE kind = $k AND position_id = $p", ("$k", OrgEventKind.Activated), ("$p", position));
        return (long)c.ExecuteScalar()!;
    });

    static List<MissionEvent> ActivatedWakes(Database db) => new MissionEventStore(db).OfKind(MissionEventKind.Activated);

    /// <summary>
    /// (F-A1) HIRE AND RETIRE IN A CYCLE BUY A HEAD NO WAKE PAST ITS FLOOR (<c>U-wake-fairness</c>; R29 F-A1's reproduction). Under one head launch, whose own
    /// <c>org-wake</c> the floor refuses at a minute, five cycles of hire and retire each still activate the hire and wake it and its hirer (R25 D3 stands) —
    /// and each wake to the head is due no sooner than the 60 minutes it could have asked for.
    ///
    /// <para>RED at base: <c>ACTIVATED WAKES TO THE HEAD: 5</c>, every one due the moment of its hire: a head woken back-to-back past the board's floor.</para>
    /// </summary>
    [Fact]
    public async Task Hire_and_retire_in_a_cycle_buy_a_head_no_wake_before_its_floor()
    {
        var (gw, db, server) = await Pipe();
        await using var _gw = gw;
        using var _db = db;
        await using var _server = server;
        Host(gw, db, _ => SeatClasses.Broker);
        var events = new MissionEventStore(db);

        var began = DateTimeOffset.UtcNow;
        var launch = Launch(db, Head);
        Assert.True(events.Raise(MissionEventIds.Self("took-the-head"), MissionEventKind.Self, began, role: Head));
        Assert.Equal(1, events.Consume([MissionEventIds.Self("took-the-head")], launch, began));
        var anchor = new AiAttemptStore(db).LastWoken(Head)!.StartedAt;

        var asked = await server.CallAsync(WakeFrame(1), Head, launch);
        Assert.False(asked.Ok);
        Assert.Contains("the security board's floor", asked.Error!.Message, StringComparison.Ordinal);

        // AN EXPERIMENT'S UNIT (U-org-cards-3 item 1, changed in the open): it hires inside its life on nothing cited, so the cycle still
        // runs five times. An emptied unit chartered on cited work no longer hires on the "first" route after its first retirement.
        var unit = SubUnit(db, "team-a7a7c0d1", experiment: true);
        var forecasts = JsonSerializer.Serialize(new[]
        {
            new { predicate = ForecastVocabulary.UnitAdmissible, target = ForecastVocabulary.Admitted, by = DateTimeOffset.UtcNow.AddDays(45).ToString("O"), probability = 0.4m }
        });
        var hires = new List<string>();
        for (var cycle = 0; cycle < 5; cycle++)
        {
            var hired = await server.CallAsync(HireFrame(unit), Head, launch);
            Assert.True(hired.Ok, hired.Error?.Message);
            var id = Body(hired).GetProperty("position").GetString()!;
            Assert.Equal(OrgPositionStatus.Active, Body(hired).GetProperty("status").GetString());
            hires.Add(id);
            var retired = await server.CallAsync(Frame(Ops.OrgRetire, ("position", id), ("rationale", "the cycle"), ("forecasts", forecasts)), Head, launch);
            Assert.True(retired.Ok, retired.Error?.Message);
        }

        var toHead = ActivatedWakes(db).Where(w => w.Role == Head).ToList();
        Assert.Equal(5, toHead.Count);
        Assert.All(toHead, w => Assert.True(w.DueAt >= anchor.AddMinutes(60), $"the head's wake {w.Id} was due {w.DueAt:O}, before its floor from {anchor:O}"));
        Assert.DoesNotContain(events.DueFor(Head, anchor.AddMinutes(59)), w => w.Kind == MissionEventKind.Activated);

        // A HIRE IS STILL WOKEN AT ONCE: it has had no turn, so it has no floor to pass.
        var hire = ActivatedWakes(db).Single(w => w.Role == hires[^1]);
        Assert.True(hire.DueAt <= DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// (2a) A HIRE ONTO A BROKER SEAT — OR A CELL SEAT — THE GATE ADMITS, WITH ROOM IN ITS DAY, ACTIVATES ITSELF IN THE SAME WRITE: it is
    /// active, one <c>activated</c> event decided by the hiring head, and ONE wake to the hire and ONE to its hirer. The owner's narrowing
    /// veto still ends it. RED at base: every hire is dormant and wakes nobody.
    /// </summary>
    [Fact]
    public async Task A_hire_onto_a_broker_or_cell_seat_the_gate_admits_activates_itself_and_wakes_hire_and_hirer()
    {
        var (gw, db, server) = await Pipe();
        await using var _gw = gw;
        using var _db = db;
        await using var _server = server;
        Host(gw, db, id => new OrgStore(db).Standing(id)?.Kind == OrgPositionKind.Member ? SeatClasses.Cell : SeatClasses.Broker);

        var unit = SubUnit(db, "team-a7a7c0df");
        var hired = await server.CallAsync(HireFrame(unit), Head, Launch(db, Head));
        Assert.True(hired.Ok, hired.Error?.Message);
        var body = Body(hired);
        var id = body.GetProperty("position").GetString()!;
        Assert.Equal(OrgPositionStatus.Active, body.GetProperty("status").GetString());
        Assert.True(Absent(body, "dormant_because"));
        Assert.Equal(OrgPositionStatus.Active, new OrgStore(db).Position(id)!.Status);
        Assert.Equal(1L, Activations(db, id));
        Assert.Equal(Head, db.Read(_ =>
        {
            using var c = db.Cmd("SELECT decider FROM org_event WHERE kind = $k AND position_id = $p", ("$k", OrgEventKind.Activated), ("$p", id));
            return (string)c.ExecuteScalar()!;
        }));
        var wakes = ActivatedWakes(db);
        Assert.Equal(new[] { Head, id }.Order(StringComparer.Ordinal), wakes.Select(w => w.Role!).Order(StringComparer.Ordinal));
        Assert.All(wakes, w => Assert.Equal(id, w.Payload));

        // A MEMBER ONTO A CELL SEAT activates itself the same way.
        var member = await server.CallAsync(HireFrame(SubUnit(db, "team-a7a7c0e0"), head: false), Head, Launch(db, Head));
        Assert.True(member.Ok, member.Error?.Message);
        Assert.Equal(OrgPositionStatus.Active, Body(member).GetProperty("status").GetString());

        // THE OWNER'S NARROWING VETO ENDS THE SELF-ACTIVATED HIRE (two presses on his page call this one writer).
        var hiredEvent = new OrgStore(db).Vetoable().Rows.Single(v => v.PositionId == id && v.Kind == OrgEventKind.Hired);
        new OrgStore(db).Veto(hiredEvent.EventId, DateTimeOffset.UtcNow);
        Assert.Equal(OrgPositionStatus.Ended, new OrgStore(db).Position(id)!.Status);
    }

    /// <summary>
    /// (2b) OUTSIDE THE GATE THE HIRE STAYS DORMANT, SAYS WHY, AND WAKES NOBODY: no proven cell on this host; an unconfined (CLI) seat;
    /// a host that read no facts; no room for one turn in the day; a seat nobody priced, or priced at nothing. RED at base: no reason is given (the hire answers
    /// no 'dormant_because').
    /// </summary>
    [Fact]
    public async Task A_hire_outside_the_gate_stays_dormant_says_why_and_wakes_nobody()
    {
        var (gw, db, server) = await Pipe();
        await using var _gw = gw;
        using var _db = db;
        await using var _server = server;

        var cases = new (string Unit, Action Arrange, string Words)[]
        {
            ("team-a7a7c0e1", () => Host(gw, db, _ => SeatClasses.Broker, provenCell: false), "no proven sealed workspace for the AI recorded"),
            ("team-a7a7c0e2", () => Host(gw, db, _ => SeatClasses.Cli), "only onto a broker or a sealed-workspace seat"),
            ("team-a7a7c0e3", () => gw.SeatFactsOf = null, "nothing has told this host which seat"),
            ("team-a7a7c0e4", () => { Host(gw, db, _ => SeatClasses.Broker); gw.AiEnvelopes = Metered(db, spent: 9.95m); }, "committed today"),
            ("team-a7a7c0e5", () => { Host(gw, db, _ => SeatClasses.Broker, turn: null); gw.AiEnvelopes = Metered(db); }, "could not price one turn"),
            // AN UNPRICED SEAT THE HOST READS AS ZERO is no turn shown to fit (Codex review).
            ("team-a7a7c0e7", () => Host(gw, db, _ => SeatClasses.Broker, turn: 0m), "could not price one turn")
        };
        foreach (var (unit, arrange, words) in cases)
        {
            arrange();
            var hired = await server.CallAsync(HireFrame(SubUnit(db, unit)), Head, Launch(db, Head));
            Assert.True(hired.Ok, hired.Error?.Message);
            var body = Body(hired);
            Assert.Equal(OrgPositionStatus.Dormant, body.GetProperty("status").GetString());
            Assert.Contains(words, body.GetProperty("dormant_because").GetString(), StringComparison.Ordinal);
            Assert.Equal(0L, Activations(db, body.GetProperty("position").GetString()!));
        }
        Assert.Empty(ActivatedWakes(db));
    }

    /// <summary>
    /// (2d) AN ACTIVATION WAKES TWO, SO IT IS PRICED AT TWO TURNS (<c>U-org-cards-3</c> item 2; R29 F-A1): the hire's turn and its hirer's,
    /// summed on the units their chains share. With 9.85 of 10 spent, one turn of 0.10 fits and two do not: the hire stays dormant, says
    /// why, and wakes nobody. With 9.75 spent both fit, and it activates and wakes both.
    /// <para>RED at base: the hire at 9.85 activates (<c>status</c> active), committing two turns to a day with room for one.</para>
    /// </summary>
    [Fact]
    public async Task A_self_activation_is_priced_at_the_two_turns_it_wakes()
    {
        var (gw, db, server) = await Pipe();
        await using var _gw = gw;
        using var _db = db;
        await using var _server = server;
        Host(gw, db, _ => SeatClasses.Broker, turn: 0.10m);

        gw.AiEnvelopes = Metered(db, spent: 9.85m);
        var tight = await server.CallAsync(HireFrame(SubUnit(db, "team-a7a7c0e9")), Head, Launch(db, Head, reserved: 0.10m));
        Assert.True(tight.Ok, tight.Error?.Message);
        Assert.Equal(OrgPositionStatus.Dormant, Body(tight).GetProperty("status").GetString());
        var why = Body(tight).GetProperty("dormant_because").GetString()!;
        Assert.Contains("committed today", why, StringComparison.Ordinal);
        Assert.Contains($"and {Head}'s) reserve 0.20", why, StringComparison.Ordinal);
        Assert.Empty(ActivatedWakes(db));

        gw.AiEnvelopes = Metered(db, spent: 9.75m);
        var room = await server.CallAsync(HireFrame(SubUnit(db, "team-a7a7c0ea")), Head, Launch(db, Head, reserved: 0.10m));
        Assert.True(room.Ok, room.Error?.Message);
        Assert.Equal(OrgPositionStatus.Active, Body(room).GetProperty("status").GetString());
        Assert.Equal(2, ActivatedWakes(db).Count);
    }

    /// <summary>
    /// (2c) THE OWNER'S ACTIVATION WAKES THE POSITION AND ITS HIRER TOO (gap 5): a hire left dormant, activated by his in-process press,
    /// raises one wake to it and one to the head that hired it. RED at base: activation wakes nobody.
    /// </summary>
    [Fact]
    public async Task The_owners_activation_wakes_the_position_and_its_hirer()
    {
        var (gw, db, server) = await Pipe();
        await using var _gw = gw;
        using var _db = db;
        await using var _server = server;
        gw.SeatFactsOf = null;

        var hired = await server.CallAsync(HireFrame(SubUnit(db, "team-a7a7c0e6")), Head, Launch(db, Head));
        var id = Body(hired).GetProperty("position").GetString()!;
        Assert.Empty(ActivatedWakes(db));

        new OrgStore(db).Activate(id, _ => SeatClasses.Broker, 3, DateTimeOffset.UtcNow, () => true);
        Assert.Equal(new[] { Head, id }.Order(StringComparer.Ordinal), ActivatedWakes(db).Select(w => w.Role!).Order(StringComparer.Ordinal));

        // ACTIVATED AGAIN after being made dormant (as a veto of its retirement restores it): woken again, never folded into the first wakes.
        Exec(db, "UPDATE org_position SET status = 'dormant' WHERE id = $p", ("$p", id));
        new OrgStore(db).Activate(id, _ => SeatClasses.Broker, 3, DateTimeOffset.UtcNow, () => true);
        Assert.Equal(4, ActivatedWakes(db).Count);
    }

    /// <summary>
    /// (2e) A REFUSAL THAT PASSES IS NOT FOR EVER (<c>U-kit-reach</c>): a hire the day had no room for, and one made before this host had recorded a
    /// proven cell, stand dormant; the app's sweep puts the same question again — to the same gate, at the same price — and where the answer is now
    /// yes the hire is activated by the decision its head made, and both are woken as at a hire, once. While the answer is still no, nothing is written.
    ///
    /// <para>RED at base: nothing asked again — no verb activates a position, so a unit stood headed by a seat that never turns, and its executor never
    /// ran, until the owner pressed. Mutant watched red: the second question skips the price (the first case then activates on a full day).</para>
    /// </summary>
    [Fact]
    public async Task A_hire_the_gate_did_not_admit_is_asked_again_and_activates_once_the_reason_has_passed()
    {
        var (gw, db, server) = await Pipe();
        await using var _gw = gw;
        using var _db = db;
        await using var _server = server;
        var org = new OrgStore(db);
        async Task<string> Dormant(string unit, string because)
        {
            var hired = await server.CallAsync(HireFrame(SubUnit(db, unit), head: false), Head, Launch(db, Head));
            Assert.True(hired.Ok, hired.Error?.Message);
            Assert.Contains(because, Body(hired).GetProperty("dormant_because").GetString(), StringComparison.Ordinal);
            return Body(hired).GetProperty("position").GetString()!;
        }

        Host(gw, db, _ => SeatClasses.Cell);
        gw.AiEnvelopes = Metered(db, spent: 9.95m);
        var full = await Dormant("team-a7a7c0f1", "committed today");
        Assert.Empty(gw.ActivateWaitingHires(DateTimeOffset.UtcNow));           // the day is still full
        Assert.Equal((OrgPositionStatus.Dormant, 0L), (org.Position(full)!.Status, Activations(db, full)));
        Assert.Empty(ActivatedWakes(db));

        gw.AiEnvelopes = Metered(db);                                           // a new day
        Assert.Equal([full], gw.ActivateWaitingHires(DateTimeOffset.UtcNow));
        Assert.Equal((OrgPositionStatus.Active, 1L), (org.Position(full)!.Status, Activations(db, full)));
        Assert.Equal(new[] { Head, full }.Order(StringComparer.Ordinal), ActivatedWakes(db).Select(w => w.Role!).Order(StringComparer.Ordinal));
        Assert.Equal(Head, db.Read(_ =>
        {
            using var c = db.Cmd("SELECT decider FROM org_event WHERE kind = $k AND position_id = $p", ("$k", OrgEventKind.Activated), ("$p", full));
            return (string)c.ExecuteScalar()!;
        }));
        Assert.Empty(gw.ActivateWaitingHires(DateTimeOffset.UtcNow));           // asked and answered: nothing waits, nobody is woken twice
        Assert.Equal(2, ActivatedWakes(db).Count);

        Host(gw, db, _ => SeatClasses.Cell, provenCell: false);
        var unproven = await Dormant("team-a7a7c0f2", "no proven sealed workspace");
        Assert.Empty(gw.ActivateWaitingHires(DateTimeOffset.UtcNow));
        Host(gw, db, _ => SeatClasses.Cell);
        Assert.Equal([unproven], gw.ActivateWaitingHires(DateTimeOffset.UtcNow));
    }

    /// <summary>
    /// (2f) ONLY THE HIRE ITS HEAD DECIDED, AND ONLY AS IT STANDS (<c>U-kit-reach</c>): what the owner's veto restored stays dormant, as he left it; so does
    /// a hire whose head no longer heads the unit's parent or is no longer active, and one whose unit is closed or not active; and a position nobody
    /// hired by the verb. None of these was ever the gate's to admit later.
    /// </summary>
    [Fact]
    public async Task What_the_owner_left_dormant_or_the_chart_has_moved_on_from_is_never_activated_by_the_sweep()
    {
        var (gw, db, server) = await Pipe();
        await using var _gw = gw;
        using var _db = db;
        await using var _server = server;
        var org = new OrgStore(db);
        string Hired(string unit)
        {
            Host(gw, db, _ => SeatClasses.Cell, provenCell: false);
            var hired = server.CallAsync(HireFrame(SubUnit(db, unit), head: false), Head, Launch(db, Head)).GetAwaiter().GetResult();
            Assert.True(hired.Ok, hired.Error?.Message);
            return Body(hired).GetProperty("position").GetString()!;
        }
        void Quiet(string why) { Host(gw, db, _ => SeatClasses.Cell); Assert.True(gw.ActivateWaitingHires(DateTimeOffset.UtcNow).Count == 0, why); }
        var forecasts = JsonSerializer.Serialize(new[]
        {
            new { predicate = ForecastVocabulary.UnitAdmissible, target = ForecastVocabulary.Admitted, by = DateTimeOffset.UtcNow.AddDays(45).ToString("O"), probability = 0.4m }
        });

        var retired = Hired("team-a7a7c0f3");
        Assert.True((await server.CallAsync(Frame(Ops.OrgRetire, ("position", retired), ("rationale", "not needed"), ("forecasts", forecasts)), Head, Launch(db, Head))).Ok);
        Quiet("a retired hire was activated");
        org.Veto(org.Vetoable().Rows.Single(v => v.PositionId == retired && v.Kind == OrgEventKind.Retired).EventId, DateTimeOffset.UtcNow);
        Assert.Equal(OrgPositionStatus.Dormant, org.Position(retired)!.Status);
        Quiet("a position the owner's veto restored was activated");

        var moved = Hired("team-a7a7c0f4");
        Exec(db, "UPDATE org_unit SET head_position_id = $m WHERE id = $t", ("$m", Member), ("$t", Team));
        Quiet("a hire whose head no longer heads the parent was activated");
        Exec(db, "UPDATE org_unit SET head_position_id = $h WHERE id = $t", ("$h", Head), ("$t", Team));
        Exec(db, "UPDATE org_unit SET status = 'dormant' WHERE id = 'team-a7a7c0f4'");
        Quiet("a hire into a unit that is not active was activated");
        Exec(db, "UPDATE org_unit SET status = 'closed' WHERE id = 'team-a7a7c0f4'");
        Quiet("a hire into a closed unit was activated");

        Seat(db, "pos-a7a7c0de00ff", Team, OrgPositionStatus.Dormant);
        Quiet("a position nobody hired was activated");
        Assert.Empty(ActivatedWakes(db));
        Assert.Equal(OrgPositionStatus.Dormant, org.Position(moved)!.Status);
    }

    /// <summary>
    /// (2g) THE SAME HIRE, HOWEVER A CALLER FILLS ITS OPTIONAL FIELDS (<c>U-kit-reach</c>): an optional argument sent as null, and a list sent as an empty
    /// text, are one left out — a model that fills a tool's every field writes exactly these. What is really wrong is still refused, in words that name
    /// the one word to use: a forecast's target is said with the predicate it belongs to, and a required argument sent as null is said to be missing.
    ///
    /// <para>RED at base: <c>"head": null</c> → "'head' must be true or false — '' is neither"; <c>"refs": ""</c> → "'refs' is not JSON"; and a
    /// forecast with no target was answered with the bare word "target".</para>
    /// </summary>
    [Fact]
    public async Task A_hire_is_read_the_same_whether_its_optional_fields_are_left_out_null_or_empty()
    {
        var (gw, db, server) = await Pipe();
        await using var _gw = gw;
        using var _db = db;
        await using var _server = server;
        Host(gw, db, id => new OrgStore(db).Standing(id)?.Kind == OrgPositionKind.Member ? SeatClasses.Cell : SeatClasses.Broker);
        var launch = Launch(db, Head);
        var n = 0;
        IpcRequest Ask(params (string Key, object? Value)[] more)
        {
            var frame = HireFrame(SubUnit(db, $"team-a7a7c1{n++:x2}"));
            frame.Args!.Remove("head");
            foreach (var (key, value) in more) frame.Args[key] = JsonSerializer.SerializeToElement(value);
            return frame;
        }

        var refusedFor = new List<string>();
        var answers = new List<JsonElement>();
        foreach (var fields in new (string Key, object? Value)[][]
                 {
                     [], [("head", null)], [("refs", "")], [("options", "")], [("refs", null), ("options", null), ("head", null)],
                     [("refs", "[]"), ("options", "[]"), ("head", "false")], [("head", false)]
                 })
        {
            var hired = await server.CallAsync(Ask(fields), Head, launch);
            if (!hired.Ok) { refusedFor.Add($"{string.Join(", ", fields.Select(f => $"{f.Key}={JsonSerializer.Serialize(f.Value)}"))}: {hired.Error?.Message}"); continue; }
            answers.Add(Body(hired));
            Exec(db, "UPDATE org_position SET status = 'ended' WHERE id = $p", ("$p", Body(hired).GetProperty("position").GetString()));
        }
        Assert.True(refusedFor.Count == 0, "the same hire was refused for how its optional fields were filled:\n" + string.Join("\n", refusedFor));
        // AND THE ANSWER SAYS WHICH PLACE IT IS, AND WHETHER ITS SEAT RUNS CODE.
        Assert.All(answers, a => Assert.Equal((OrgPlace.Executor, true), (a.GetProperty("place").GetString(), a.GetProperty("runs_code").GetBoolean())));
        var lead = await server.CallAsync(Ask(("head", "true")), Head, launch);
        Assert.Equal((OrgPlace.Head, false), (Body(lead).GetProperty("place").GetString(), Body(lead).GetProperty("runs_code").GetBoolean()));

        async Task<string> Refused(IpcRequest frame)
        {
            var refused = await server.CallAsync(frame, Head, launch);
            Assert.False(refused.Ok);
            return refused.Error!.Message;
        }
        Assert.Contains("'unit' is required", await Refused(Ask(("unit", null))), StringComparison.Ordinal);
        Assert.Contains("must be true or false", await Refused(Ask(("head", "maybe"))), StringComparison.Ordinal);
        Assert.Contains("'refs' is not JSON", await Refused(Ask(("refs", "none"))), StringComparison.Ordinal);
        Assert.Contains("is not an argument", await Refused(Ask(("seat", null))), StringComparison.Ordinal);
        var untargeted = await Refused(Ask(("forecasts", "[{\"predicate\": \"unit-admissible\", \"by\": \"2030-01-01T00:00:00Z\", \"probability\": 0.4}]")));
        Assert.Contains("unit-admissible: admitted | none", untargeted, StringComparison.Ordinal);
    }

    static bool Absent(System.Text.Json.JsonElement e, string name) =>
        !e.TryGetProperty(name, out var v) || v.ValueKind == System.Text.Json.JsonValueKind.Null;
}
