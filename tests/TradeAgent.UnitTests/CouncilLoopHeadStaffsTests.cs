using TradeAgent.AgentRuntime;
using TradeAgent.Core;
using TradeAgent.Core.Db;
using Xunit;

namespace TradeAgent.Tests.Unit;

/// <summary>
/// A HEAD IS TOLD, EVERY TURN, THAT A UNIT UNDER IT STANDS EMPTY (<c>U-head-staffs</c>; D13-hire § 4.1). The 72-hour run's chief chartered a
/// division at its first turn and never hired into it: after the charter's own answer no surface it had named the vacant head. Each turn's
/// "what is wanted" now carries a unit under the position's own whose head is vacant (<c>unit-unstaffed</c>) and, one arrow later, a head under
/// it holding no mandate from it (<c>head-unmandated</c>) — the app's rows, rendered in the app's words, granting nothing and moving no clock.
/// </summary>
public partial class CouncilLoopTests
{
    /// <summary>
    /// The chief charters one division and hires nobody into it: what the run's first chief turn left. Its terms (a 0.15 share) differ from
    /// <see cref="Chartered"/>'s, which a later launch would otherwise read as a reworded repeat of this charter and hire into.
    /// </summary>
    static string CharterOnly(OrgStore org, string chief, DateTimeOffset at, string kind = OrgUnitKind.Division)
    {
        var funding = new CharterFunding(SeatClasses.Harness, 0.10m, [new(BillingClasses.Plan, 10m)],
            new Dictionary<string, decimal> { [OrgIds.Operations] = 0m, [OrgIds.Research] = 0m });
        return org.Charter(new CharterRequest(chief, "turn-charter-only", kind, 0.15m, "a division nobody has staffed yet",
            ["a division"], [], [ChartForecast], at.AddDays(30)), funding, at).Unit.Id;
    }

    static List<RoleObjective> OfKind(Database db, string position, string kind) =>
        [.. RoleObjectives.Open(db, position, null).Where(o => o.Kind == kind)];

    /// <summary>
    /// (a) A UNIT UNDER YOURS THAT STANDS EMPTY IS YOUR OPEN WORK, until you appoint its head. A chief that chartered a division holds exactly one
    /// <c>unit-unstaffed</c> naming it; after the hire with its head flag it holds none. The root, the legacy divisions (headed), a closed unit and an
    /// empty unit under ANOTHER head open none for the chief — the last is that head's. A unit holding a member and no head stays open, a team as much
    /// as a division (a member is never its unit's head), and counts the positions it holds.
    ///
    /// <para>RED at base: "Assert.Single() Failure: The collection was empty" — no kind for a vacant head (RoleObjectives v4). Mutants, each watched red:
    /// the kind left out of a head's kinds; the parent filter dropped (the chief then owns the team under the other head too); closed units not
    /// excluded; a team with a member exempted (the desktop's rule, Mac review 1); the positions never counted.</para>
    /// </summary>
    [Fact]
    public void A_unit_under_yours_with_no_head_is_your_open_work_until_you_appoint_one()
    {
        var now = ChartDay;
        var (_, db, org, chief) = ChiefHome(() => now);
        using var _ = db;
        Assert.Empty(OfKind(db, chief, "unit-unstaffed"));                     // the root and the legacy divisions open none

        var unit = CharterOnly(org, chief, now);
        var vacant = Assert.Single(OfKind(db, chief, "unit-unstaffed"));
        Assert.Equal(unit, vacant.Entity);

        // A VACANT UNIT UNDER ANOTHER HEAD IS THAT HEAD'S: a second division, headed, with a team under it whose head is vacant.
        var (other, otherHead) = Chartered(db, org, chief, now);
        const string team = "unit-7ea4c0ffee01";
        Chart(db, "INSERT INTO org_unit(id, parent_id, kind, head_position_id, status, created_at) VALUES($u,$p,'team',NULL,'active',$at)",
            ("$u", team), ("$p", other), ("$at", now.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal([unit], OfKind(db, chief, "unit-unstaffed").Select(o => o.Entity));
        Assert.Equal([team], OfKind(db, otherHead, "unit-unstaffed").Select(o => o.Entity));

        // A TEAM WITH NO HEAD BUT A MEMBER IS STILL UNSTAFFED (Mac review 1): its members are hired by the head above it and led by its own head
        // (docs/ORGANISATION.md § 2), so a member never fills the vacancy. The objective counts what the unit holds, which its line says.
        const string led = "unit-7ea4c0ffee02", member = "pos-7ea4c0ffee03";
        Chart(db, "INSERT INTO org_unit(id, parent_id, kind, head_position_id, status, created_at) VALUES($u,$p,'team',NULL,'active',$at)",
            ("$u", led), ("$p", other), ("$at", now.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture)));
        Chart(db, "INSERT INTO org_position(id, unit_id, home_dir, status, created_at) VALUES($id,$u,$h,'dormant',$at)",
            ("$id", member), ("$u", led), ("$h", $"org/{member}"), ("$at", now.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(new[] { (team, 0), (led, 1) },
            OfKind(db, otherHead, "unit-unstaffed").Select(o => (o.Entity, o.Unit!.Positions)).OrderBy(o => o.Entity, StringComparer.Ordinal));

        // A CLOSED UNIT OPENS NONE.
        Chart(db, "UPDATE org_unit SET status='closed', closed_at=$at WHERE id=$u", ("$u", team), ("$at", now.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal([led], OfKind(db, otherHead, "unit-unstaffed").Select(o => o.Entity));

        // A MEMBER HIRED WITHOUT THE HEAD FLAG DOES NOT STAFF A DIVISION (review 1): its head is still vacant, and it stays the chief's open work,
        // now holding one position.
        var hand = org.Hire(new HireRequest(chief, "turn-member", unit, false, "a member, not its head", ["hire"], [], [ChartForecast]), now).Position.Id;
        Assert.Equal(unit, org.Position(hand)!.UnitId);
        Assert.Equal(new[] { (unit, 1) }, OfKind(db, chief, "unit-unstaffed").Select(o => (o.Entity, o.Unit!.Positions)));

        // THE HIRE WITH ITS HEAD FLAG CLOSES IT.
        org.Hire(new HireRequest(chief, "turn-hire", unit, true, "its first head", ["appoint"], [], [ChartForecast]), now);
        Assert.Empty(OfKind(db, chief, "unit-unstaffed"));
        Assert.Equal(7, RoleObjectives.Version);
    }

    /// <summary>
    /// (d) THE SAME GAP ONE ARROW LATER: AN ACTIVE HEAD UNDER YOURS WITH NO MANDATE FROM YOU. The appointed head opens <c>head-unmandated</c> for the
    /// chief once it is active (dormant, it opens none); a mandate decided by someone else leaves it open; the chief's own mandate closes it, and
    /// cancelling that mandate opens it again. The legacy pair, who head the legacy divisions, never open one.
    ///
    /// <para>RED at base: "Assert.Single() Failure: The collection was empty". Mutant watched red: the decider filter dropped (any open mandate the head
    /// holds closes it).</para>
    /// </summary>
    [Fact]
    public void An_active_head_under_yours_with_no_mandate_from_you_is_your_open_work()
    {
        var now = ChartDay;
        var (_, db, org, chief) = ChiefHome(() => now);
        using var _ = db;
        Assert.Empty(OfKind(db, chief, "head-unmandated"));                    // operations and research head the legacy divisions: none

        var unit = CharterOnly(org, chief, now);
        var head = org.Hire(new HireRequest(chief, "turn-hire", unit, true, "its first head", ["appoint"], [], [ChartForecast]), now).Position.Id;
        Assert.Equal(OrgPositionStatus.Dormant, org.Position(head)!.Status);
        Assert.Empty(OfKind(db, chief, "head-unmandated"));                    // a dormant head is not yet anyone's to give work

        Chart(db, "UPDATE org_position SET status='active' WHERE id=$id", ("$id", head));
        Assert.Equal(head, Assert.Single(OfKind(db, chief, "head-unmandated")).Entity);

        // A MANDATE DECIDED BY SOMEONE ELSE does not close it: the chief's own, copied raw under another decider with its issued event (a mandate
        // row is never updated, so the copy is a new row), and the chief's then cancelled.
        var mine = org.Assign(Work(chief, head, now), now);
        const string elsewhere = "man-e15e0c0ffee1";
        const string cols = "unit_id, holder, kind, objective, scope, output_shape, checks, latitude, deadline, allocation_ai, retry_limit, attempt_id, created_at";
        Chart(db, $"INSERT INTO org_mandate(id, decider, {cols}) SELECT $e, $d, {cols} FROM org_mandate WHERE id=$m",
            ("$e", elsewhere), ("$d", CouncilRoles.Research), ("$m", mine.Id));
        Chart(db, "INSERT INTO org_mandate_event(mandate_id, at, kind, actor, attempt_id, reason, evidence) "
                  + "SELECT $e, at, kind, actor, attempt_id, reason, evidence FROM org_mandate_event WHERE mandate_id=$m AND kind='issued'",
            ("$e", elsewhere), ("$m", mine.Id));
        org.Cancel(mine.Id, chief, null, "superseded", now);
        Assert.Equal(MandateEventKind.Issued, org.MandateStatus(elsewhere));
        Assert.Equal(head, Assert.Single(OfKind(db, chief, "head-unmandated")).Entity);

        var work = org.Assign(Work(chief, head, now), now);
        Assert.Empty(OfKind(db, chief, "head-unmandated"));
        org.Cancel(work.Id, chief, null, "it was the wrong question", now);
        Assert.Equal(head, Assert.Single(OfKind(db, chief, "head-unmandated")).Entity);
    }

    /// <summary>
    /// (e) AN EXECUTOR NOBODY HAS ASKED ANYTHING IS THE OPEN WORK OF THE HEAD THAT ANSWERS FOR IT (<c>U-kit-reach</c>, objectives v6): its unit's own
    /// head where that one is active — who did not hire it: the head above did — and else the head above. Any open mandate closes it, the head
    /// above's included; a mandate that ends opens it again; a dormant executor opens none, and neither does a head.
    ///
    /// <para>RED at base: "Assert.Single() Failure: The collection was empty" — an executor with no mandate opened nothing for anyone, and an executor
    /// has no clock of its own. Mutants, each watched red: only the units below read (the team's head is then never told of its own executor); the
    /// active-head rule dropped (both heads are told of one).</para>
    /// </summary>
    [Fact]
    public void An_executor_with_no_mandate_is_the_open_work_of_the_head_that_answers_for_it()
    {
        var now = ChartDay;
        var (_, db, org, chief) = ChiefHome(() => now);
        using var _ = db;
        var (division, head) = Chartered(db, org, chief, now);
        const string team = "unit-7ea4c0ffee11";
        Chart(db, "INSERT INTO org_unit(id, parent_id, kind, head_position_id, status, created_at) VALUES($u,$p,'team',NULL,'active',$at)",
            ("$u", team), ("$p", division), ("$at", now.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture)));
        string Hired(string id, string status = "active")
        {
            Chart(db, "INSERT INTO org_position(id, unit_id, home_dir, status, created_at) VALUES($id,$u,$h,$s,$at)",
                ("$id", id), ("$u", team), ("$h", $"org/{id}"), ("$s", status), ("$at", now.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture)));
            return id;
        }
        List<RoleObjective> Idle(string of) => OfKind(db, of, "executor-unmandated");

        var hand = Hired("pos-7ea4c0ffee12", "dormant");
        Assert.Empty(Idle(head));                                              // dormant, it runs nothing anyone could ask of it
        Chart(db, "UPDATE org_position SET status='active' WHERE id=$id", ("$id", hand));

        // NO HEAD IN THE TEAM: the division's head answers for it, and the chief above is told nothing of it.
        var idle = Assert.Single(Idle(head));
        Assert.Equal((hand, team, OrgUnitKind.Team), (idle.Entity, idle.Unit!.Id, idle.Unit.Kind));
        Assert.Empty(Idle(chief));

        // THE TEAM'S HEAD, ONCE ACTIVE, ANSWERS FOR IT — and no longer the head above, who hired it.
        var lead = Hired("pos-7ea4c0ffee13", "dormant");
        Chart(db, "UPDATE org_unit SET head_position_id=$id WHERE id=$u", ("$id", lead), ("$u", team));
        Assert.Equal(hand, Assert.Single(Idle(head)).Entity);
        Chart(db, "UPDATE org_position SET status='active' WHERE id=$id", ("$id", lead));
        Assert.Empty(Idle(head));
        Assert.Equal(hand, Assert.Single(Idle(lead)).Entity);

        // ANY MANDATE IS WORK: the division's head gives it one, and the team's head has nothing left to ask.
        var work = org.Assign(Work(head, hand, now), now);
        Assert.Empty(Idle(lead));
        org.Cancel(work.Id, head, null, "it was the wrong question", now);
        Assert.Equal(hand, Assert.Single(Idle(lead)).Entity);
        Chart(db, "UPDATE org_position SET status='ended' WHERE id=$id", ("$id", hand));
        Assert.Empty(Idle(lead));
    }

    /// <summary>
    /// (b, c) THE CHIEF'S FLOOR WAKE SAYS WHAT IS WANTED, AND THE CLOCK IS UNTOUCHED. A chief that chartered a division and hired nobody: its next turn is
    /// still its four-hour floor, no scheduled look is raised for it, and that turn's Situation lists the vacant division under "What is wanted" in the
    /// app's words — its kind, when it was chartered, and the hire with its head flag as this seat calls it — never the bare kind and id.
    ///
    /// <para>RED at base: "Assert.Contains() Failure: Not found: - What is wanted" — the floor wake's packet carried no objective. Mutants watched red: Want's
    /// default branch for the new kind ("unit-unstaffed: `unit-…`"); the objective wired into the clock (a Review look raised for a head beyond the
    /// pair that holds open work).</para>
    /// </summary>
    [Fact]
    public async Task The_chiefs_floor_wake_names_the_unit_it_left_empty_and_its_clock_is_unchanged()
    {
        var start = ChartDay;
        var now = start;
        var (host, db, org, chief) = ChiefHome(() => now);
        using var _ = db;
        host.Owns = true;
        var unit = CharterOnly(org, chief, start);
        var loop = new MissionLoop(host, NoHeartbeat, now: () => now);

        var turns = await Run(loop, host, chief, t => now = t, start, 5);

        Assert.Equal([start.AddHours(4)], turns);
        Assert.DoesNotContain(host.Events!.OfKind(MissionEventKind.Review), e => e.Role == chief);
        var sent = Assert.Single(host.Conversations[chief].Sent);
        Assert.Contains("no work is moving in the organisation", sent, StringComparison.Ordinal);
        Assert.Contains("- What is wanted", sent, StringComparison.Ordinal);
        var line = Assert.Single(sent.Split('\n'), l => l.Contains(unit, StringComparison.Ordinal) && l.StartsWith("  - ", StringComparison.Ordinal));
        Assert.Contains($"the division `{unit}` under yours", line, StringComparison.Ordinal);
        Assert.Contains($"chartered {start:yyyy-MM-dd HH:mm} UTC", line, StringComparison.Ordinal);
        Assert.Contains("has no head", line, StringComparison.Ordinal);
        Assert.Contains($"`trade org hire {unit} <rationale> --forecasts JSON --head true`", line, StringComparison.Ordinal);
        Assert.DoesNotContain("unit-unstaffed:", sent, StringComparison.Ordinal);
    }

    /// <summary>
    /// (h) WHAT IS WANTED IS SAID AS THE SEAT CALLS ITS VERBS, AND A UNIT WITH MEMBERS IS NEVER CALLED EMPTY (Mac review 2 and 3). The 72-hour run's
    /// chief sat on a broker-only seat: its vacant division and its unmandated head are named with the door's own tool calls, as every other verb its
    /// packet names; a seat whose reach carries no such verb is told so in words, and only a command-line seat is ever handed `trade …`. A vacant unit
    /// that holds positions is said to hold them, never to stand empty.
    ///
    /// <para>Mutants watched red: the hire's op misnamed in the line (a broker seat is then never named `org_hire(…)`); every vacant unit said to stand
    /// empty.</para>
    /// </summary>
    [Theory]
    [InlineData(RuntimeClass.Broker)]
    [InlineData(RuntimeClass.Cell)]
    [InlineData(RuntimeClass.Harness)]
    [InlineData(RuntimeClass.Cli)]
    public void What_is_wanted_is_said_as_the_seat_calls_its_verbs_and_a_unit_with_members_is_never_called_empty(RuntimeClass runtime)
    {
        const string chief = "pos-c41ef0000001", empty = "unit-c41ef0000002", held = "unit-c41ef0000003", head = "pos-c41ef0000004",
            under = "unit-c41ef0000005", hand = "pos-c41ef0000006";
        var reach = AgentReach.For(chief, runtime);
        var text = new MissionSituation
        {
            Role = chief,
            Mode = "PAPER",
            Wanted =
            [
                new RoleObjective(RoleObjectives.UnitUnstaffed, empty, new RoleObjectiveUnit(empty, OrgUnitKind.Division, ChartDay)),
                new RoleObjective(RoleObjectives.UnitUnstaffed, held, new RoleObjectiveUnit(held, OrgUnitKind.Team, ChartDay, Positions: 2)),
                new RoleObjective(RoleObjectives.HeadUnmandated, head, new RoleObjectiveUnit(under, OrgUnitKind.Division, ChartDay)),
                new RoleObjective(RoleObjectives.ExecutorUnmandated, hand, new RoleObjectiveUnit(held, OrgUnitKind.Team, ChartDay))
            ],
            Spell = Canon.PacketVerbs(reach)
        }.Text();
        string Line(string id) =>
            Assert.Single(text.Split('\n'), l => l.StartsWith("  - ", StringComparison.Ordinal) && l.Contains($"`{id}`", StringComparison.Ordinal)
                                                 && (id == hand || !l.Contains($"`{hand}`", StringComparison.Ordinal)));

        Assert.Contains("has no head: it stands empty until you appoint one", Line(empty), StringComparison.Ordinal);
        Assert.Contains("has no head until you appoint one: none of the 2 positions it holds is its head", Line(held), StringComparison.Ordinal);
        Assert.DoesNotContain("empty", Line(held), StringComparison.Ordinal);
        Assert.Contains($"an executor in the team `{held}` since", Line(hand), StringComparison.Ordinal);
        Assert.Contains("holds no open mandate: until it has one it works on ideas of its own", Line(hand), StringComparison.Ordinal);

        // EACH LINE NAMES ITS VERB AS THIS SEAT CALLS IT: its tool call where the reach carries the op, words where it does not.
        foreach (var (line, op, none) in new[]
                 {
                     (Line(empty), Ops.OrgHire, "no tool of this seat appoints one"),
                     (Line(held), Ops.OrgHire, "no tool of this seat appoints one"),
                     (Line(head), Ops.MandateAssign, "no tool of this seat gives it one"),
                     (Line(hand), Ops.MandateAssign, "no tool of this seat asks anything of it")
                 })
        {
            if (runtime != RuntimeClass.Cli) Assert.DoesNotContain("`trade ", line, StringComparison.Ordinal);
            if (reach.Verb(op) is { } verb)
            {
                Assert.Contains(runtime == RuntimeClass.Cli ? "`trade " : $"`{verb.Invocation}(", line, StringComparison.Ordinal);
                Assert.DoesNotContain("no tool of this seat", line, StringComparison.Ordinal);
            }
            else Assert.Contains(none, line, StringComparison.Ordinal);
        }

        // THE RUN'S OWN SEAT CLASS CARRIES BOTH, so its lines can never fall back to words: the unit and the head flag, the holder, by name.
        if (runtime != RuntimeClass.Broker) return;
        Assert.Contains($"`org_hire(unit: {empty}, ", Line(empty), StringComparison.Ordinal);
        Assert.Contains("head: true)`", Line(empty), StringComparison.Ordinal);
        Assert.Contains($"`mandate_assign(holder: {head}, ", Line(head), StringComparison.Ordinal);
        Assert.Contains($"`mandate_assign(holder: {hand}, ", Line(hand), StringComparison.Ordinal);
    }
}
