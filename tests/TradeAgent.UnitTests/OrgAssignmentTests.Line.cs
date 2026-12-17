using TradeAgent.Core;
using TradeAgent.Core.Db;
using TradeAgent.Gateway;
using Xunit;

namespace TradeAgent.Tests.Unit;

/// <summary>
/// A MANDATE'S LINE (<c>U-org-stalls</c> item 1): a head works through the positions below it, so what they produced for the mandate it holds is what it
/// may cite when it delivers that mandate — and nothing they produced for another one, or before it.
/// </summary>
public partial class OrgAssignmentTests
{
    /// <summary>The head above <see cref="Head"/>, and the unit it heads.</summary>
    const string Upper = "pos-c3c0ffee0001", Over = "team-c3c0ffee";

    /// <summary><see cref="Chart"/> with one more level: <see cref="Upper"/> heads the unit <see cref="Team"/> hangs from.</summary>
    static void UnderUpper(Database db)
    {
        HeadATeam(db, Upper, Over);
        Exec(db, "UPDATE org_unit SET parent_id=$o WHERE id=$t", ("$o", Over), ("$t", Team));
    }

    /// <summary>A mandate <paramref name="decider"/> issues to <paramref name="holder"/> through the pipe, from <paramref name="launch"/>; what it answered.</summary>
    static async Task<System.Text.Json.JsonElement> Given(GatewayPipeServer server, string decider, string holder, string launch, string? under = null)
    {
        var reply = await server.CallAsync(Frame(Ops.MandateAssign, [
            ("holder", holder), ("goal", "a candidate and its run"), ("kind", MandateKind.Task), ("shape", MandateShape.Report), ("due", Due.ToString("O")),
            ("allocation", 5m), ("retries", MandateLimits.MaxRetryLimit), .. under is null ? Array.Empty<(string, object)>() : [("under", under)]
        ]), decider, launch);
        Assert.True(reply.Ok, Json.Write(reply.Error));
        return Body(reply);
    }

    static string Id(System.Text.Json.JsonElement assigned) => assigned.GetProperty("mandate").GetString()!;

    static string? Under(System.Text.Json.JsonElement assigned) => assigned.TryGetProperty("under", out var u) ? u.GetString() : null;

    /// <summary>A completed run of <paramref name="version"/> the ledger recorded under <paramref name="attempt"/>, as only a test may write it (its references off).</summary>
    static void RunOf(Database db, string id, string version, string attempt)
    {
        db.Exec("PRAGMA foreign_keys=OFF");
        Exec(db, """
            INSERT INTO strategy_run(id, version_id, dataset_id, dataset_sha256, execution_model, outcome, bars, trades, wins, intents, fills,
                                     exposure_bars, missing_minutes, faults, trace_sha256, created_at, role, attempt)
            VALUES($id, $v, 1, 's', 'm', 'completed', 1, 0, 0, 0, 0, 0, 0, 0, 't', $at, $role, $attempt)
            """, ("$id", id), ("$v", version), ("$at", Stamp), ("$role", Member), ("$attempt", attempt));
        db.Exec("PRAGMA foreign_keys=ON");
    }

    /// <summary>
    /// A HEAD DELIVERS WHAT ITS SUBTREE PRODUCED FOR THAT MANDATE, AND NOTHING ELSE. An executor's version and run, made under the mandate its head issued
    /// under its own, pass <c>refs-of-this-mandate</c> on the head's delivery, and on the delivery of the head above it, which did nothing of it itself.
    /// What the same executor made before that mandate, what it made for the head's other mandate, and what another line made each fail it, by name —
    /// and the executor, one level down, cannot cite the head's own record upward as its work.
    ///
    /// <para>RED at base: "pos-a1c0ffee0001 could not cite it" — a head could hand up words and no record, so code retried the delivery until it escalated.
    /// Mutants, each watched red: the line not walked; walked one step only; the link read from who decided a mandate and not from its issue.</para>
    /// </summary>
    [Fact]
    public async Task A_head_delivers_what_its_subtree_produced_for_that_mandate_and_nothing_else()
    {
        var (gw, db, server) = await Pipe();
        await using var _gw = gw;
        using var _db = db;
        await using var _server = server;
        UnderUpper(db);
        async Task<CheckRow> Cited(string mandate, string holder, params (string Kind, string Id)[] refs)
        {
            var reply = await server.CallAsync(DeliverFrame(mandate, "what was asked", refs: refs.Select(r => new { kind = r.Kind, id = r.Id }).ToArray()), holder, Launch(db, holder));
            Assert.True(reply.Ok, Json.Write(reply.Error));
            return gw.Org.Checks(Body(reply).GetProperty("delivery").GetString()!).Single(c => c.Check == MandateCheck.RefsOfThisMandate);
        }

        // BEFORE THE MANDATE: the head's own initiative, while it held nothing.
        var before = Id(await Given(server, Head, Member, Launch(db, Head)));
        Version(db, "ver-before", Launch(db, Member, mandate: before));

        var top = gw.Org.Assign(new MandateIssue(CouncilRoles.Research, null, Upper, MandateKind.Task, "a candidate", null, MandateShape.Report, false, Due, 5m, 10), DateTimeOffset.UtcNow).Id;
        var asked = Id(await Given(server, Upper, Head, Launch(db, Upper, mandate: top)));
        var other = Id(await Given(server, Upper, Head, Launch(db, Upper, mandate: top)));
        var below = Id(await Given(server, Head, Member, Launch(db, Head, mandate: asked)));
        var aside = Id(await Given(server, Head, Member, Launch(db, Head, mandate: other)));
        var made = Launch(db, Member, mandate: below);
        Version(db, "ver-below", made);
        RunOf(db, "run-below", "ver-below", made);
        Version(db, "ver-aside", Launch(db, Member, mandate: aside));
        var elsewhere = gw.Org.Assign(new MandateIssue(CouncilRoles.Research, null, Outsider, MandateKind.Task, "another question", null, MandateShape.Report, false, Due, 5m, 10), DateTimeOffset.UtcNow).Id;
        Version(db, "ver-elsewhere", Launch(db, Outsider, mandate: elsewhere));
        Version(db, "ver-head", Launch(db, Head, mandate: asked));

        foreach (var (mandate, holder) in new[] { (below, Member), (asked, Head), (top, Upper) })
            Assert.True((await Cited(mandate, holder, ("version", "ver-below"), ("run", "run-below"))) is { Passed: true } ok, $"{holder} could not cite it");

        foreach (var (foreign, why) in new[] { ("ver-before", "made before it"), ("ver-aside", "made for the head's other mandate"), ("ver-elsewhere", "made by another line") })
        {
            var refused = await Cited(asked, Head, ("run", "run-below"), ("version", foreign));
            Assert.False(refused.Passed, $"{foreign}, {why}, was taken for work on the mandate");
            Assert.Contains($"nor to a mandate issued under it: version {foreign}", refused.Reason, StringComparison.Ordinal);
        }
        Assert.False((await Cited(below, Member, ("version", "ver-head"))).Passed);
        Assert.True((await Cited(top, Upper, ("version", "ver-aside"))).Passed);   // the head above asked for both
    }

    /// <summary>
    /// WHICH MANDATE AN ISSUE IS PART OF, AS THE APP RECORDS IT AND SAYS IT: the one the head names, above all; else the one its launch is charged to; else the
    /// one whose line its turn was woken about — here a delivery from below; else the only one it holds. Where it holds several and nothing
    /// tells them apart, none is recorded, and the answer says so while the mandate can still be issued again. One that is not the head's,
    /// or is closed, is refused with nothing written. A successor is part of what its predecessor was.
    /// <para>RED at base: "Expected: man-…, Actual: null" — nothing was recorded, and no answer said which. Mutants, each watched red: the first of several held
    /// taken; a closed mandate, or another's, accepted; the wake's line not read; the successor issued under nothing.</para>
    /// </summary>
    [Fact]
    public async Task An_issue_is_recorded_under_the_mandate_it_is_part_of_and_says_when_it_is_under_none()
    {
        var (gw, db, server) = await Pipe();
        await using var _gw = gw;
        using var _db = db;
        await using var _server = server;
        UnderUpper(db);
        var org = gw.Org;

        var none = await Given(server, Head, Member, Launch(db, Head));
        Assert.Null(Under(none));
        Assert.DoesNotContain("under", none.GetProperty("note").GetString(), StringComparison.Ordinal);   // it holds none: there is nothing to say

        var first = Id(await Given(server, Upper, Head, Launch(db, Upper)));
        var only = await Given(server, Head, Member, Launch(db, Head));
        Assert.Equal(first, Under(only));
        Assert.Contains($"recorded as part of your mandate {first}", only.GetProperty("note").GetString(), StringComparison.Ordinal);

        var second = Id(await Given(server, Upper, Head, Launch(db, Upper)));
        var unsaid = await Given(server, Head, Member, Launch(db, Head));
        Assert.Null(Under(unsaid));
        Assert.Contains($"You hold 2 open mandates ({first}, {second}) and nothing says which", unsaid.GetProperty("note").GetString(), StringComparison.Ordinal);

        Assert.Equal(second, Under(await Given(server, Head, Member, Launch(db, Head, mandate: second))));
        Assert.Equal(first, Under(await Given(server, Head, Member, Launch(db, Head, mandate: second), under: first)));

        // WOKEN BY A DELIVERY FROM BELOW: the launch is charged to no mandate, and the delivery's own line says which this is.
        var below = Id(await Given(server, Head, Member, Launch(db, Head), under: first));
        Assert.True((await server.CallAsync(DeliverFrame(below, "done"), Member, Launch(db, Member, mandate: below))).Ok);
        var wake = new MissionEventStore(db).OfKind(MissionEventKind.Delivery).Single(w => w.Payload == below);
        Assert.Equal(first, Under(await Given(server, Head, Other, Launch(db, Head, consuming: [wake.Id]))));

        var successor = await server.CallAsync(RescopeFrame(below), Head, Launch(db, Head));
        Assert.True(successor.Ok, Json.Write(successor.Error));
        Assert.Equal(first, Under(Body(successor)));

        var before = Count(db, "org_mandate");
        async Task<string> Refused(string under) =>
            (await server.CallAsync(Frame(Ops.MandateAssign, ("holder", Member), ("goal", "g"), ("kind", "exploration"), ("due", Due.ToString("O")),
                ("allocation", 1m), ("under", under)), Head, Launch(db, Head))).Error!.Message;
        Assert.Contains("is held by", await Refused(Id(only)), StringComparison.Ordinal);
        Assert.Contains("is no mandate", await Refused("man-nowhere"), StringComparison.Ordinal);
        org.Cancel(second, Upper, null, "answered elsewhere", DateTimeOffset.UtcNow);
        Assert.Contains("is cancelled", await Refused(second), StringComparison.Ordinal);
        Assert.Equal(before, Count(db, "org_mandate"));
    }
}
