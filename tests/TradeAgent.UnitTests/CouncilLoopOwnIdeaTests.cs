using TradeAgent.AgentRuntime;
using TradeAgent.Core;
using TradeAgent.Core.Db;
using Xunit;

namespace TradeAgent.Tests.Unit;

/// <summary>
/// AN EXECUTOR NOBODY HAS ASKED ANYTHING WORKS ON IDEAS OF ITS OWN (<c>U-own-ideas</c>): the real loop and the real wake queue on the seam host, on the test's own
/// clock, with a puppet executor. No real model, no real seat. Before it, the organisation's one seat with a shell slept until somebody mandated it.
/// </summary>
public partial class CouncilLoopTests
{
    static readonly TimeSpan IdeaEvery = TimeSpan.FromHours(4);

    /// <summary>The chief's division with an active head, and an active executor in it that nobody has asked anything.</summary>
    (CouncilHost Host, Database Db, OrgStore Org, string Head, string Hand) FreeHand(Func<DateTimeOffset> clock)
    {
        var (host, db, org, chief) = ChiefHome(clock);
        var (unit, head) = Chartered(db, org, chief, clock());
        var hand = org.Hire(new HireRequest(chief, "turn-hand", unit, false, "an executor", ["hire"], [], [ChartForecast]), clock()).Position.Id;
        Chart(db, "UPDATE org_position SET status='active' WHERE id=$id", ("$id", hand));
        return (host.Add(head).Add(hand), db, org, head, hand);
    }

    static List<MissionEvent> Ideas(CouncilHost host, string position) => [.. Ceilings(host, position).Where(e => e.Payload == MissionEventStore.OwnIdeaWake)];

    /// <summary>
    /// (a) IT IS WOKEN FOR AN IDEA OF ITS OWN, EVERY FOUR HOURS AND NEVER MORE OFTEN, and told so: over a day a puppet executor that does nothing turns six
    /// times, each told nobody has asked anything of it and that testing one needs no approval. RED at base: 0 turns — "Expected: 6, Actual: 0".
    /// </summary>
    [Fact]
    public async Task An_executor_nobody_has_asked_anything_is_woken_for_an_idea_of_its_own()
    {
        var now = ChartDay;
        var (host, db, _, _, hand) = FreeHand(() => now);
        using var _ = db;
        var loop = new MissionLoop(host, NoHeartbeat, now: () => now);

        // AN HOUR PAST THE DAY: at the 24th the chief's and the head's daily wakes fall due with it, a tick takes two turns, and the tie goes by a minted id.
        var turns = await Run(loop, host, hand, t => now = t, ChartDay, 25);

        Assert.Equal(6, turns.Count);
        Assert.Equal(ChartDay + IdeaEvery, turns[0]);
        Assert.All(turns.Zip(turns.Skip(1)), p => Assert.True(p.Second - p.First >= IdeaEvery, $"{p.First:u} then {p.Second:u}"));
        Assert.All(host.Conversations[hand].Sent, sent =>
        {
            Assert.Contains("nobody has asked anything of you, so this turn is for an idea of your own", sent, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// (b) A MANDATE COMES FIRST: the moment one is open its own-idea wake is withdrawn with the reason, none is raised while it stands, and it is free
    /// again once the mandate closes. The staff, a head, the legacy pair and a dormant executor never get one. Mutant watched red: the open-mandate
    /// test dropped — the executor is woken for its own idea beside its mandate.
    /// </summary>
    [Fact]
    public async Task A_mandate_takes_the_place_of_its_own_ideas_until_it_closes()
    {
        var now = ChartDay;
        var (host, db, org, head, hand) = FreeHand(() => now);
        using var _ = db;
        var loop = new MissionLoop(host, NoHeartbeat, now: () => now);
        await loop.TurnAsync();
        Assert.Single(Ideas(host, hand), e => !e.Consumed);
        Assert.Equal(RoleObjectives.OwnIdea, Assert.Single(RoleObjectives.Open(db, hand, null)).Kind);

        var work = org.Assign(Work(head, hand, now), now);
        Assert.False(org.WorksOnItsOwn(hand));
        Assert.Equal(RoleObjectives.MandateOwed, Assert.Single(RoleObjectives.Open(db, hand, null)).Kind);
        await loop.TurnAsync();
        await loop.TurnAsync();
        var gone = Assert.Single(Ideas(host, hand));
        Assert.True(gone.Consumed, "its own-idea wake stands beside its mandate");
        Assert.Contains("has been given work", gone.DispositionDetail, StringComparison.Ordinal);

        org.Cancel(work.Id, head, null, "answered elsewhere", now);
        now = now.AddMinutes(5);
        await loop.TurnAsync();
        Assert.Single(Ideas(host, hand), e => !e.Consumed);

        Assert.All(new[] { head, CouncilRoles.Research, CouncilRoles.Operations }, other => Assert.False(org.WorksOnItsOwn(other), $"{other} was given an executor's clock"));
        Chart(db, "UPDATE org_position SET status='dormant' WHERE id=$id", ("$id", hand));
        Assert.False(org.WorksOnItsOwn(hand));
        Assert.Null(org.OwnIdeaEvery(hand, ShippedFloors));
    }

    /// <summary>
    /// (c) A TURN THAT FAILS OR HANGS BUYS NO SOONER ONE, so an executor that cannot work cannot spin through its unit's day: six turns in 24 hours either way.
    /// Mutant watched red: the wake given back after a hang — it retries on the failure backoff.
    /// </summary>
    [Theory]
    [InlineData(1, null)]
    [InlineData(-1, "this turn ran past the most one turn may run")]
    public async Task An_executor_whose_every_turn_fails_cannot_spin_on_its_own_ideas(int exit, string? timedOut)
    {
        var now = ChartDay;
        var (host, db, _, _, hand) = FreeHand(() => now);
        using var _ = db;
        host.Conversations[hand].Exit = exit;
        host.Conversations[hand].TimedOut = timedOut;
        var loop = new MissionLoop(host, NoHeartbeat, now: () => now);

        // AN HOUR PAST THE DAY: at the 24th the chief and the head have their own daily wakes, and the lane is one.
        var turns = await Run(loop, host, hand, t => now = t, ChartDay, 25);

        Assert.Equal(6, turns.Count);
        Assert.All(turns.Zip(turns.Skip(1)), p => Assert.True(p.Second - p.First >= IdeaEvery, $"{p.First:u} then {p.Second:u}"));
    }

    /// <summary>
    /// (d) THE BOARD'S POLICY STILL HOLDS THE CLOCK: a raised floor moves it out, and a policy with no ceiling holds no clock for an executor, as for a chief.
    /// </summary>
    [Fact]
    public void The_boards_policy_holds_the_executors_clock()
    {
        var now = ChartDay;
        var (_, db, org, _, hand) = FreeHand(() => now);
        using var _ = db;
        var day = OrgLevel.All.ToDictionary(l => l, _ => TimeSpan.FromHours(24));
        Assert.Equal(IdeaEvery, org.OwnIdeaEvery(hand, ShippedFloors));
        Assert.Equal(TimeSpan.FromHours(8), org.OwnIdeaEvery(hand, RewakeFloors.From(new Dictionary<string, int> { [OrgLevel.Department] = 480 }, day)));
        Assert.Equal(IdeaEvery, org.OwnIdeaEvery(hand, RewakeFloors.From(new Dictionary<string, int> { [OrgLevel.Department] = 0 }, day)));
        Assert.Null(org.OwnIdeaEvery(hand, RewakeFloors.From(null, OrgLevel.All.ToDictionary(l => l, _ => TimeSpan.Zero))));
    }

    /// <summary>
    /// (e) EVERY PLACE IS TOLD THAT TESTING AN IDEA NEEDS NO APPROVAL (canon v15), and only an executor that with no mandate the work is its own. RED at base
    /// (v14): "Not found: Testing an idea needs no mandate and nobody's approval" — three weeks of a real run went into memos about who may authorise a trial.
    /// </summary>
    [Fact]
    public void The_canon_says_a_test_needs_no_approval()
    {
        foreach (var place in OrgPlace.All)
        {
            var words = System.Text.RegularExpressions.Regex.Replace(Canon.Template("pos-0123456789ab", place), @"\s+", " ");
            Assert.Contains("Testing an idea needs no mandate and nobody's approval", words, StringComparison.Ordinal);
            Assert.Equal(place == OrgPlace.Executor, words.Contains("With no mandate, the work is your own", StringComparison.Ordinal));
        }
    }
}
