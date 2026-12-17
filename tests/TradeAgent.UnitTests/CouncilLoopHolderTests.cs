using TradeAgent.AgentRuntime;
using TradeAgent.Core;
using TradeAgent.Core.Db;
using Xunit;

namespace TradeAgent.Tests.Unit;

/// <summary>
/// A HOLDER THE HOST CANNOT START IS SAID TO WHOEVER DECIDES ITS MANDATE (<c>U-org-stalls</c> item 2), over the real loop, the real records and the real packet:
/// once, in words, and once more when it is over.
/// </summary>
public partial class CouncilLoopTests
{
    const string NoProof = "this computer has no proven sealed workspace for the AI recorded, so nothing is started; its wakes are kept.";

    /// <summary>One loop on its own clock, over a head and the executor that holds a mandate of it.</summary>
    sealed class HeldRig : IDisposable
    {
        readonly MissionLoop _loop;

        public HeldRig()
        {
            (Db, var root) = Workspace();
            Host = SessionChart(Db, root, () => Now);
            Host.EndsTurns = true;
            foreach (var c in Host.Conversations.Values) c.Session = TurnSession.Resumed;
            _loop = new MissionLoop(Host, NoHeartbeat, now: () => Now);
            Org = new OrgStore(Db);
        }

        public Database Db { get; }
        public CouncilHost Host { get; }
        public OrgStore Org { get; }
        public DateTimeOffset Now { get; private set; } = DateTimeOffset.UtcNow;

        /// <summary><paramref name="looks"/> times: the rest of whoever stands aside passes, and every position that can turn does.</summary>
        public async Task Look(int looks = 1)
        {
            for (var i = 0; i < looks; i++)
            {
                for (var pass = 0; pass < 6; pass++) await _loop.TurnAsync();
                Now += TimeSpan.FromMinutes(20);
            }
        }

        public List<string> Sent(string position) => Host.Conversations[position].Sent;

        public List<string> Events(string mandate) => [.. Org.MandateEvents(mandate).Select(e => e.Kind)];

        public void Dispose() => Db.Dispose();
    }

    /// <summary>
    /// ITS DECIDER LEARNS IT ONCE, WITH THE HOST'S REASON, AND ONCE THAT IT RUNS AGAIN. The executor's host refuses it; the head that asked for the work is woken
    /// once, and its packet names the executor, the mandate and why; ten more refusals, in other words too, wake nobody and write nothing; when the
    /// host starts it the head is woken once more and told so, and the packet after that says neither. Through all of it the mandate is the holder's to
    /// do: issued, its wake kept, no code escalation, and its turn is charged to it.
    ///
    /// <para>RED at base: "Assert.Single() Failure: The collection was empty" — the head was never woken, and read nothing of it before the deadline. Mutants,
    /// each watched red: a second notice while the first stands; the end said to nobody; the events read as a status, which admits no launch.</para>
    /// </summary>
    [Fact]
    public async Task A_decider_learns_once_that_its_holder_cannot_be_started_and_why_and_once_that_it_runs_again()
    {
        using var rig = new HeldRig();
        var m = rig.Org.Assign(new MandateIssue(TeamHead, null, Executor, MandateKind.Task, "measure the skew", null, MandateShape.Report,
            false, rig.Now.AddDays(30), 5m, 3), rig.Now);
        rig.Host.Refusals[Executor] = new TurnRefusal(RefusalKind.HostOrLaunch, NoProof);

        await rig.Look(2);
        var told = Assert.Single(rig.Sent(TeamHead));
        Assert.Contains("TradeAgent cannot start the holder of a mandate you decide, and keeps its work for when it can", told, StringComparison.Ordinal);
        Assert.Contains($"`{Executor}`, on mandate `{m.Id}`: it cannot be started now", told, StringComparison.Ordinal);
        Assert.Contains(NoProof, told, StringComparison.Ordinal);

        rig.Host.Refusals[Executor] = new TurnRefusal(RefusalKind.HostOrLaunch, "and now for another reason of this computer's");
        await rig.Look(10);
        Assert.Single(rig.Sent(TeamHead));
        Assert.Equal([MandateEventKind.Issued, MandateEventKind.HolderHeld], rig.Events(m.Id));
        Assert.Equal(MandateEventKind.Issued, rig.Org.MandateStatus(m.Id));
        Assert.Equal([m.Id], rig.Org.MandatesOwedBy(Executor));

        rig.Host.Refusals.Clear();
        await rig.Look(5);
        Assert.Single(rig.Sent(Executor));
        Assert.Equal([m.Id], Served(rig.Db, Executor));
        Assert.Equal(2, rig.Sent(TeamHead).Count);
        Assert.Contains("the holder of a mandate you decide, which TradeAgent could not start, runs again", rig.Sent(TeamHead)[1], StringComparison.Ordinal);
        Assert.Contains($"`{Executor}`, on mandate `{m.Id}`: it ran again at", rig.Sent(TeamHead)[1], StringComparison.Ordinal);
        Assert.DoesNotContain("cannot be started", rig.Sent(TeamHead)[1], StringComparison.Ordinal);
        Assert.Equal([MandateEventKind.Issued, MandateEventKind.HolderHeld, MandateEventKind.HolderRuns], rig.Events(m.Id));

        rig.Host.Events!.Raise(MissionEventIds.ForRole(MissionEventIds.Self("after"), TeamHead), MissionEventKind.Self, rig.Now, role: TeamHead);
        await rig.Look();
        Assert.Equal(3, rig.Sent(TeamHead).Count);
        Assert.DoesNotContain("could not start", rig.Sent(TeamHead)[2], StringComparison.Ordinal);
    }

    /// <summary>
    /// NOBODY IS TOLD OF WHAT PASSES, OR OF WHAT IS OVER BEFORE IT IS READ: a refusal that ends with the turn it names, one met at a single look, and a
    /// hold that ended, or whose mandate did, while its decider could not turn either — its wake is withdrawn, and the packet says nothing of it.
    /// <para>Mutants, each watched red: the passing refusal told; the first look told; the wake left to a decider of a cancelled mandate.</para>
    /// </summary>
    [Fact]
    public async Task Nobody_is_told_of_a_refusal_that_passes_or_of_one_that_is_over_before_it_is_read()
    {
        using var rig = new HeldRig();
        MandateRow Give() => rig.Org.Assign(new MandateIssue(TeamHead, null, Executor, MandateKind.Task, "measure the skew", null, MandateShape.Report, false,
            rig.Now.AddDays(30), 5m, 3), rig.Now);
        var m = Give();

        rig.Host.Refusals[Executor] = new TurnRefusal(RefusalKind.HostOrLaunch, "a turn outside a sealed workspace is open beside it") { Passing = true };
        await rig.Look(4);
        rig.Host.Refusals[Executor] = new TurnRefusal(RefusalKind.HostOrLaunch, NoProof);
        rig.Host.Refusals.Remove(Executor);
        await rig.Look(2);
        Assert.Single(rig.Sent(Executor));
        Assert.Equal([MandateEventKind.Issued], rig.Events(m.Id));
        Assert.Empty(rig.Sent(TeamHead));

        // BOTH HELD BY THE SAME CAUSE: the executor runs first, so there is nothing left to tell.
        var (both, over) = (Give(), Give());
        foreach (var p in new[] { Executor, TeamHead }) rig.Host.Refusals[p] = new TurnRefusal(RefusalKind.HostOrLaunch, NoProof);
        await rig.Look(4);
        Assert.Equal([MandateEventKind.Issued, MandateEventKind.HolderHeld], rig.Events(over.Id));
        rig.Org.Cancel(over.Id, TeamHead, null, "answered elsewhere", rig.Now);
        rig.Host.Refusals.Remove(Executor);
        await rig.Look(4);
        Assert.Equal([MandateEventKind.Issued, MandateEventKind.HolderHeld, MandateEventKind.HolderRuns], rig.Events(both.Id));
        rig.Host.Refusals.Clear();
        rig.Host.Events!.Raise(MissionEventIds.ForRole(MissionEventIds.Self("later"), TeamHead), MissionEventKind.Self, rig.Now, role: TeamHead);
        await rig.Look(2);
        var packet = Assert.Single(rig.Sent(TeamHead));
        Assert.DoesNotContain("could not start", packet, StringComparison.Ordinal);
        Assert.DoesNotContain("cannot start", packet, StringComparison.Ordinal);
        Assert.All(rig.Host.Events.OfKind(MissionEventKind.Escalation), w => Assert.Equal(MissionEventDisposition.Withdrawn, w.Disposition));
    }

    /// <summary>
    /// A REFUSAL ABOUT THE POSITION ITSELF SETTLES ITS WAKES, so no later look would say it: its decider is told at once, and when the position runs a turn
    /// again the mandate wakes it once more — its first wake was spent on the refusal, and nothing else would ever have asked for that work.
    /// <para>RED at base: nobody was told, and the mandate stood issued with no wake until its deadline. Mutant watched red: no wake given again.</para>
    /// </summary>
    [Fact]
    public async Task A_holder_refused_for_what_it_is_is_told_at_once_and_asked_for_the_work_again_when_it_runs()
    {
        using var rig = new HeldRig();
        rig.Host.Floors = RewakeFloors.From(null, null);
        var m = rig.Org.Assign(new MandateIssue(TeamHead, null, Executor, MandateKind.Task, "measure the skew", null, MandateShape.Report, false, rig.Now.AddDays(30), 5m, 3), rig.Now);
        rig.Host.Refusals[Executor] = new TurnRefusal(RefusalKind.Position, "its seat cannot carry what it must do. Nothing is started for it.");
        await rig.Look(3);
        Assert.Contains("its seat cannot carry what it must do", Assert.Single(rig.Sent(TeamHead)), StringComparison.Ordinal);

        rig.Host.Refusals.Clear();
        await rig.Look(3);
        Assert.Empty(rig.Sent(Executor));   // nothing asks for it: every wake of the mandate was settled by the refusal

        rig.Host.Events!.Raise(MissionEventIds.ForRole(MissionEventIds.Self("seated"), Executor), MissionEventKind.Self, rig.Now, role: Executor);
        await rig.Look(2);
        Assert.Equal([null, m.Id], Served(rig.Db, Executor).Take(2));   // and on, at its level's floor, until it delivers
        Assert.Contains("runs again", rig.Sent(TeamHead)[1], StringComparison.Ordinal);
    }

    /// <summary>
    /// A TURN THAT WAS LOST TOLD NOBODY: the decider's launch took the wake and never committed, and the sweep wakes it once more — and once only, whatever
    /// the number of passes. The packet that is then read says it, for the lost one recorded nothing shown.
    /// </summary>
    [Fact]
    public void A_decider_whose_turn_was_lost_is_told_again_once()
    {
        using var db = Workspace().Db;
        SessionChart(db, TestEnv.Home);
        var org = new OrgStore(db);
        var now = DateTimeOffset.UtcNow;
        var m = Give(db, "measure the skew");
        Assert.Equal(1, org.HolderHeld(Executor, NoProof, now));
        Assert.Equal(0, org.HolderHeld(Executor, NoProof, now));
        var events = new MissionEventStore(db);
        var wake = Assert.Single(events.OfKind(MissionEventKind.Escalation));
        Assert.Equal((TeamHead, m.Id), (wake.Role, wake.Payload));
        var attempts = new AiAttemptStore(db);
        Assert.True(attempts.Begin(new AiAttempt { Id = "turn-lost", StartedAt = now, Role = TeamHead }, [wake.Id]).Admitted);
        Assert.Equal(1, attempts.LoseOpen(now.AddMinutes(1)));
        var floors = RewakeFloors.From(null, null);
        for (var pass = 2; pass < 5; pass++) org.Sweep(now.AddMinutes(pass), floors);
        Assert.Single(events.Due(now.AddMinutes(5)), w => w.Role == TeamHead && MissionEventIds.IsHolderHeld(w.Id));
        Assert.Contains(NoProof, PositionPacket.Compose(db, TeamHead, now.AddMinutes(5), Canon.PacketVerbs(AgentReach.For(TeamHead, RuntimeClass.Broker)))!.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// EVERY PLACE THE HOST STOPS A LAUNCH SAYS SO, at the second look in a row, whether before the admission, at it or at the last check after it: the gate's
    /// own answer, a launch bar of this computer, a seat the meter refuses, a seat refused as it starts, and no program to run it on. An ordinary failed
    /// turn says nothing, and neither does a passing bar.
    /// </summary>
    [Theory]
    [InlineData("gate", true)]
    [InlineData("bar", true)]
    [InlineData("admission", true)]
    [InlineData("late", true)]
    [InlineData("passing-bar", false)]
    [InlineData("passing-gate", false)]
    [InlineData("failed", false)]
    public async Task Every_place_the_host_stops_a_launch_says_so_at_the_second_look(string at, bool tells)
    {
        const string why = "this computer cannot hold it";
        using var db = Workspace().Db;
        var events = new MissionEventStore(db);
        var now = DateTimeOffset.UtcNow;
        var host = new OrgLanesTests.LaneHost { Events = events };
        var refusal = new TurnRefusal(RefusalKind.HostOrLaunch, why);
        var research = host.Conv(CouncilRoles.Research);
        switch (at)
        {
            case "gate": host.Refusals[CouncilRoles.Research] = refusal; break;
            case "passing-gate": host.Refusals[CouncilRoles.Research] = refusal with { Passing = true }; break;
            case "bar": research.Bar = new LaunchBar(why, Lasting: true); break;
            case "passing-bar": research.Bar = new LaunchBar(why, Lasting: false); break;
            case "admission": host.Admit = (_, _) => new AiAdmission { Refusal = why, Kind = RefusalKind.HostOrLaunch }; break;
            case "late": research.Late = refusal; break;
            case "failed": research.FailWith = 3; break;
        }
        var loop = new MissionLoop(host, NoHeartbeat, now: () => now);
        events.Raise(MissionEventIds.ForRole(MissionEventIds.Review(now), CouncilRoles.Research), MissionEventKind.Review, now, role: CouncilRoles.Research);
        await loop.TurnAsync();
        Assert.Empty(host.Told);
        for (var look = 0; look < 3; look++)
        {
            now += TimeSpan.FromMinutes(20);
            events.Raise(MissionEventIds.ForRole(MissionEventIds.Review(now), CouncilRoles.Research), MissionEventKind.Review, now, role: CouncilRoles.Research);
            await loop.TurnAsync();
        }
        Assert.Equal(tells ? Enumerable.Repeat((CouncilRoles.Research, (string?)why), 3) : [], host.Told);

        (research.Bar, research.Late, research.FailWith, host.Admit) = (null, null, 0, null);
        host.Refusals.Clear();
        now += TimeSpan.FromMinutes(20);
        events.Raise(MissionEventIds.ForRole(MissionEventIds.Review(now), CouncilRoles.Research), MissionEventKind.Review, now, role: CouncilRoles.Research);
        await loop.TurnAsync();
        Assert.Equal((CouncilRoles.Research, null), host.Told[^1]);
    }
}
