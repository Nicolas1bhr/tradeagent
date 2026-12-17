using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using TradeAgent.AgentRuntime;
using TradeAgent.Connectors.Paper;
using TradeAgent.Core;
using TradeAgent.Core.Db;
using Xunit;
using Xunit.Abstractions;
using static TradeAgent.Tests.Unit.OrganisationLoopTests;

namespace TradeAgent.Tests.Unit;

/// <summary>
/// THE ORGANISATION REACHES THE OWNER'S KIT BY ITS OWN DECISIONS (<c>U-kit-reach</c>), in puppet lives over the real app wiring, as
/// <see cref="OrganisationLoopTests"/> walks the loop: no model, no network, every arrow asserted from the app's own records.
/// </summary>
[Collection(VendorOverrideFiles.Name)]
public class OrganisationLoopKitTests(ITestOutputHelper output) : IDisposable
{
    public void Dispose()
    {
        if (File.Exists(RuntimeCatalog.OverridePath)) File.Delete(RuntimeCatalog.OverridePath);
    }

    const string KitTool = "fixture-sum-of-squares";

    /// <summary>The tool's file name, as the index and a cell's canon name it: a shell script, or on Windows a batch file.</summary>
    static string KitToolFile => OperatingSystem.IsWindows() ? KitTool + ".cmd" : KitTool;

    /// <summary>
    /// A FIXTURE KIT, INSTALLED BY THE PRODUCT'S OWN <see cref="Kit.Install"/> in this assembly's home — where every start, canon and cell looks —
    /// with one tool that really computes something from what it is given. This collection runs beside no other, and the test takes it out again.
    /// </summary>
    static Kit.View InstallKit()
    {
        var src = Directory.CreateTempSubdirectory("ta-fixture-kit-").FullName;
        Directory.CreateDirectory(Path.Combine(src, Kit.ToolsDir));
        File.WriteAllText(Path.Combine(src, Kit.IndexFile),
            $"{{\"kit\": 1, \"name\": \"Fixture kit\", \"skills\": [], \"tools\": [{{\"name\": \"{KitToolFile}\", \"description\": \"the sum of the squares of two whole numbers\"}}]}}");
        File.WriteAllText(Path.Combine(src, Kit.ToolsDir, KitToolFile), OperatingSystem.IsWindows()
            ? "@echo off\r\nset /a r=%1*%1+%2*%2\r\necho sum of squares: %r%\r\n"
            : "#!/bin/sh\necho \"sum of squares: $(( $1 * $1 + $2 * $2 ))\"\n");
        var (view, refusal) = Kit.Install(src);
        Directory.Delete(src, recursive: true);
        return view ?? throw new InvalidOperationException("the fixture kit did not install: " + refusal);
    }

    static string Why(PuppetLife life, string role, int turn) =>
        $"{role} turn {turn}: {string.Join(" | ", life.Log(role, turn).Select(l => l.ToJsonString()))}";

    /// <summary>Waits until <paramref name="role"/>'s <paramref name="turn"/>-th turn has ended, and fails naming the step it stopped at where it ended badly.</summary>
    static async Task TurnEnded(PuppetLife life, string role, int turn, string what)
    {
        await life.RunUntil(() => life.AttemptsOf(role).Count(a => a.State != AiAttemptState.LAUNCHED) >= turn, what);
        Assert.True(life.AttemptsOf(role)[turn - 1].ExitCode == 0, $"{what}, and it stopped early: {Why(life, role, turn)}\nits prompt was:\n{life.Prompt(role, turn)}");
        Assert.All(life.Log(role, turn).Where(s => s["exit"] is not null), s => Assert.True((int)s["exit"]! == 0, $"a step was refused: {Why(life, role, turn)}"));
    }

    /// <summary>
    /// A QUESTION THAT NEEDS THE OWNER'S KIT REACHES THE ONE SEAT THAT CAN RUN IT, AND THE ANSWER COMES BACK TO WHO ASKED — TWICE
    /// (<c>U-kit-reach</c>). An organisation as the product starts it: the owner appoints, activates and wakes the chief, and presses nothing
    /// else. The chief charters a division, appoints its head and asks it a question; the division's head charters a team, appoints that
    /// team's head and passes the question on; the team's head reads that it runs no code and that the head above staffs its team, and
    /// escalates; the division's head hires a member, who activates itself; the team's head, which hired nobody, reads the executor in its
    /// own packet and gives it work; the executor reads the kit's tool in its canon, runs it by name and delivers what it said. The team's head asks a
    /// second time, and the second answer climbs head by head, from each one's own packet, to the chief.
    ///
    /// <para><b>Every step is taken on what the product told that seat.</b> A script names no id and no tool: it reads them from its prompt
    /// (<c>{prompt:…}</c>), its canon (<c>{canon:…}</c>) or a verb's answer (<c>{out:…}</c>), and a seat that was not told stops with code 4. What
    /// the test stands in for is a model's judgment of what to do next, and one hour: the team head's second turn is the re-wake the sweep gives the
    /// holder of owed work at its level's floor, raised here now.</para>
    ///
    /// <para><b>What a puppet cannot be is a cell.</b> It is asserted that the product's class rule puts this executor, and no head, in one; the
    /// tool runs with the PATH that cell's own policy names and nothing else of the process's environment. The same turn in a real
    /// cell, on the pinned codex, is <c>CellLinuxTests.An_executor_runs_a_kit_tool_by_name_in_its_cell_and_delivers_what_it_said</c>.</para>
    ///
    /// <para><b>And a record climbs with the words</b> (<c>U-org-stalls</c>): the second time the executor also backtests a program of its own, and every delivery
    /// above it cites that run — as each seat read it in its own packet — and passes every check the app runs, up to the chief's. RED at base: "the
    /// division's head passed the answer up: not within 3 minutes" — the team head's delivery failed <c>refs-of-this-mandate</c>, so code sent it back to
    /// the team's head and nothing reached the division's.</para>
    ///
    /// <para><b>With a kit of 300 tools no canon can name them</b> (<see cref="LargeFixtureKit"/>), and the same arrows are walked on one more read: the
    /// division's head is told by its canon of <c>kit_index</c>, finds the tool in its own words, and names it in the mandate it gives; the team's head and
    /// the executor each read that name in the mandate they hold and nowhere else. RED before it: the head stopped at its first step with code 4 — its canon
    /// said the kit held too many tools to name, and named nothing that would say which.</para>
    ///
    /// <para>RED at base: the division's head stopped at its first step with code 4 — its canon never said it cannot run the kit. With the canon's
    /// steps taken out of the scripts, the team's head stopped at its second turn: <c>"unmatched":"trade mandate assign {prompt:`(pos-[0-9a-f]+)`, an
    /// executor in the team} …"</c> — no packet of its own ever named the executor the head above had hired for it.</para>
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_question_that_needs_the_kit_reaches_an_executor_and_its_answer_comes_back_to_the_chief(bool large)
    {
        var kit = large ? LargeFixtureKit.Installed(null) : InstallKit();
        // WHAT EACH SEAT IS TOLD THE TOOL'S NAME BY: a canon that has room for it, or the read that head makes and then the mandates it and the next one give.
        string[] told = large
            ? ["write trading/why.txt {canon:(run none of it from this seat)} {canon:too many to name here: `(kit_index)\\(words: <words>\\)`}",
               "trade kit index \"the sum of the squares of two numbers\""]
            : ["write trading/why.txt {canon:(run none of it from this seat)} {canon:`(fixture-sum-of-squares[^`]*)`}"];
        var found = large ? "the kit tool named {out:\"kind\":\\s*\"tool\",\\s*\"name\":\\s*\"([^\"]+)\"}" : "the kit's own tool";
        const string mine = "trade mandate show {prompt:mandate-owed: `(man-[0-9a-f]+)`}", inIt = "{out:the kit tool named ([^ ]+)}";
        string[] readMine = large ? [mine] : [];
        var named = large ? $"the kit tool named {inIt}" : "the kit's tool";
        var run = large ? inIt : "{canon:on your PATH, run by name:\\s+- `([^`]+)`}";
        try
        {
            var book = Path.Combine(TestEnv.Home, $"kit-paper-{Guid.NewGuid():n}.db");
            await using var life = await PuppetLife.Begin(large ? "kit-large" : "kit", seed: db => ThinkingSeatsTests.ProveCell(db), seatClass: SeatClasses.Broker,
                seatClasses: new Dictionary<string, string> { [CouncilRoles.Operations] = SeatClasses.Cli, [CouncilRoles.Research] = SeatClasses.Cli },
                settings: s => s.SelectedAccountId = PaperConnector.TheAccount, connector: PaperVenue(book), billingClass: BillingClasses.Plan);
            var db = life.Host.Db;
            var org = new OrgStore(db);
            await life.Host.TradingPassAsync();
            var (set, _) = OwnersData(life.Host.Gateway);

            // ---- THE OWNER'S PRESSES, AND HIS LAST: the chief appointed, activated, let work, and woken once.
            Assert.StartsWith("You appointed the chief", life.Host.AppointChief(new ChiefSeat(RuntimeManifest.PuppetId, "scripted-chief")), StringComparison.Ordinal);
            var chief = org.Chief()!;
            Assert.StartsWith("You activated the chief.", life.Host.ActivateChief(chief), StringComparison.Ordinal);
            var collapse = DateTimeOffset.UtcNow.AddDays(60).ToString("O");
            var due = DateTimeOffset.UtcNow.AddDays(7).ToString("O");
            string Assign(string holder, string goal, string allocation) =>
                $"trade mandate assign {holder} \"{goal}\" --kind task --shape report --due {due} --allocation {allocation}";
            const string owed = "{prompt:mandate-owed: `(man-[0-9a-f]+)`}", answer = "{prompt:(sum of squares: [0-9]+)}";
            string[] tokens = ["usage 300 0 30"];
            // THE RUN A DELIVERY BELOW CITED, as this seat's own packet names it.
            static string Refs(string id) => " --refs [{\\\"kind\\\":\\\"run\\\",\\\"id\\\":\\\"" + id + "\\\"}]";
            var cited = Refs("{prompt:it cites run `([^`]+)`}");

            life.Script(chief,
            [
                $"trade org charter division 0.25 \"one division to answer what the chief asks\" --forecasts {Forecasts()} --collapse-by {collapse}",
                $"trade org hire {{out:\"unit\":\\s*\"(unit-[0-9a-f]+)\"}} \"a head for the new division\" --head true --forecasts {Forecasts()}",
                Assign("{out:\"position\":\\s*\"(pos-[0-9a-f]+)\"}", "what is the sum of the squares of 3 and 4, and then of 5 and 12", "6"),
                "signal chief-asked", "await chief-go", .. tokens, "final Asked the division."
            ],
            // THE ANSWER, IN THE CHIEF'S OWN PACKET: its division's head's delivery.
            [$"trade mandate accept {{prompt:Delivery `([0-9a-f]+)`}}", $"write trading/answer.txt {answer}", .. tokens, "final Read the answer."]);
            life.Host.LetTheAiWorkOnItsOwn();
            Assert.StartsWith("You woke the chief once", life.Host.WakeChiefOnce(life.Host.PreviewChiefWake()), StringComparison.Ordinal);
            await life.RunUntil(() => life.Reached("chief-asked"), "the chief chartered, appointed and asked");
            var division = Assert.Single(org.Units(), u => u.Kind == OrgUnitKind.Division && OrgEnvelopes.LegacyRoleOf(u.Id) is null);
            var head = division.HeadPositionId!;

            // ---- THE DIVISION'S HEAD: told of the kit, and that it runs none of it here; it staffs a team and passes the question on.
            life.Script(head,
            [
                .. told,
                $"trade org charter team 0.25 \"a team to compute it\" --forecasts {Forecasts()} --collapse-by {collapse}",
                $"trade org hire {{out:\"unit\":\\s*\"(unit-[0-9a-f]+)\"}} \"a head for the team\" --head true --forecasts {Forecasts()}",
                Assign("{out:\"position\":\\s*\"(pos-[0-9a-f]+)\"}", $"the sum of the squares of 3 and 4, then of 5 and 12, from {found} and no other", "3"),
                "signal head-asked", "await head-go", .. tokens, "final Asked the team."
            ],
            // THE TEAM'S HEAD ESCALATED: what it lacks is this head's to hire, and the unit to hire into is on this head's own view of the chart.
            [
                "write trading/asked.txt {prompt:(only a hire without the head flag runs code)}",
                "trade org show",
                $"trade org hire {{out:\"id\":\\s*\"(unit-[0-9a-f]+)\",\\s*\"kind\":\\s*\"team\"}} \"an executor to run the kit's tool\" --forecasts {Forecasts()}",
                "signal executor-hired", "await hire-go", .. tokens, "final Hired an executor."
            ],
            [
                "trade mandate accept {prompt:Delivery `([0-9a-f]+)`}",
                $"trade mandate deliver {owed} \"The team ran the kit's tool: {answer}\"{cited}", .. tokens, "final Passed the answer up."
            ]);
            life.Release("chief-go");
            await TurnEnded(life, chief, 1, "the chief's first turn ended");
            await life.RunUntil(() => life.Reached("head-asked"), "the division's head staffed a team and passed the question on");
            var team = Assert.Single(org.Units(), u => u.ParentId == division.Id);
            var lead = team.HeadPositionId!;

            // ---- THE TEAM'S HEAD: it decides the team's work and can compute none of it, nor hire who can.
            const string lacks = "only a hire without the head flag runs code, and my team has none";
            life.Script(lead,
            [
                "write trading/why.txt {canon:(into your own unit the head\\s+above hires, and an escalation reaches that head)}",
                $"trade escalation raise \"{lacks}\" --mandate {owed}", .. tokens, "final Escalated: the team has no executor."
            ],
            [
                .. readMine, Assign("{prompt:`(pos-[0-9a-f]+)`, an executor in the team}", $"run {named} on 3 and 4 and say what it answered", "1"),
                .. tokens, "final Asked the executor."
            ],
            // EACH ANSWER ARRIVES IN A PACKET OF ITS OWN; the first is judged and the executor asked again, so the seat is not left idle.
            [
                "trade mandate accept {prompt:Delivery `([0-9a-f]+)`}", $"write trading/first.txt {answer}",
                .. readMine, Assign("{prompt:Delivery `[0-9a-f]+` on mandate `man-[0-9a-f]+` from `(pos-[0-9a-f]+)`}", $"run {named} on 5 and 12 and say what it answered", "1"),
                .. tokens, "final Asked again."
            ],
            [
                "trade mandate accept {prompt:Delivery `([0-9a-f]+)`}",
                $"trade mandate deliver {owed} \"The executor ran the kit's tool: {answer}\"{cited}", .. tokens, "final Delivered the answer."
            ]);
            life.Release("head-go");
            await TurnEnded(life, head, 1, "the division head's first turn ended");
            await TurnEnded(life, lead, 1, "the team head escalated");
            await life.RunUntil(() => life.Reached("executor-hired"), "the division's head, woken by the escalation, hired an executor");
            var executor = Assert.Single(org.Positions(), p => p.UnitId == team.Id && p.Id != lead).Id;
            Assert.Equal(OrgPositionStatus.Active, org.Position(executor)!.Status);

            // ---- THE PRODUCT'S RULE PUTS THIS ONE SEAT IN A CELL, AND NO HEAD; that cell's own policy puts the kit's tools on its PATH.
            var codex = RuntimeCatalog.BuiltIn(HostPlatform.Current).Single(m => m.Id == "codex");
            Assert.Equal(SeatClasses.Cell, codex.SessionSeatClassFor(executor, org.Standing(executor)!.Kind));
            Assert.All(new[] { chief, head, lead }, p => Assert.Equal(SeatClasses.Broker, codex.SessionSeatClassFor(p, org.Standing(p)!.Kind)));
            var home = life.Host.HomeFor(executor);
            var policy = RouteA.Policy(home, Path.Combine(home, "codex"), home, home, home, Kit.Granted());
            var path = policy.Environment.Single(e => e.Key == "PATH").Value;
            Assert.EndsWith(Path.Combine(kit.Dir, Kit.ToolsDir), path, StringComparison.Ordinal);

            var until = Bar0.AddMinutes(HoldoutAtBar - 1).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
            string[] backtest = [Write("trading/dip.strategy", Winning), $"trade backtest --strategy trading/dip.strategy --dataset {set.Id} --to {until} --fees 0.001 --increment 1"];
            var made = Refs("{out:\"run_id\":\\s*\"([^\"]+)\"}");
            string[] Runs(int a, int b, bool record = false) =>
            [
                .. record ? backtest : [],
                .. readMine, $"on-path \"{path}\" {run} {a} {b}",
                $"trade mandate deliver {owed} \"The kit's tool answered: {{out:(sum of squares: [0-9]+)}}\"{(record ? made : "")}", .. tokens, "final Delivered."
            ];
            life.Script(executor, ["write trading/waiting.txt nothing is asked of me yet", .. tokens, "final Nothing is asked of me yet."], Runs(3, 4), Runs(5, 12, record: true));
            life.Release("hire-go");
            await TurnEnded(life, head, 2, "the division head's turn on the escalation ended");
            await TurnEnded(life, executor, 1, "the executor's first turn, its activation's, ended");

            // ---- AND FROM HERE NOBODY IS TOLD ANYTHING BUT BY THE APP: the owed holder's re-wake, then each delivery's own wake, up to the chief.
            life.Wake(lead);
            await TurnEnded(life, lead, 2, "the team head read of its executor and gave it work");
            await TurnEnded(life, executor, 2, "the executor ran the kit's tool and delivered what it said");
            await TurnEnded(life, lead, 3, "the team head read the first answer and asked again");
            await TurnEnded(life, executor, 3, "the executor ran the kit's tool a second time");
            await TurnEnded(life, lead, 4, "the team head read the second answer and delivered");
            await TurnEnded(life, head, 3, "the division's head passed the answer up");
            await TurnEnded(life, chief, 2, "the chief read the answer");

            // THE RECORD: what ran, under which mandate, and what each of them was handed back.
            foreach (var (turn, said) in new[] { (2, "sum of squares: 25"), (3, "sum of squares: 169") })
            {
                var ran = Assert.Single(life.Log(executor, turn), s => (string?)s["step"] == "on-path");
                Assert.Equal((large ? LargeFixtureKit.Tool : KitToolFile, said), ((string?)ran["args"]![0], ((string?)ran["stdout"])!.Trim()));
            }
            var work = org.MandatesOf(executor);
            if (large)
            {
                // THE NAME IN EVERY MANDATE BELOW THE CHIEF'S IS THE ONE THE HEAD READ: no canon of theirs held it, and the chief, who read nothing, named none.
                Assert.DoesNotContain(LargeFixtureKit.Tool, Assert.Single(org.MandatesOf(head), m => m.Holder == head).Objective, StringComparison.Ordinal);
                Assert.All(work.Append(Assert.Single(org.MandatesOf(lead), m => m.Holder == lead)), m => Assert.Contains(LargeFixtureKit.Tool, m.Objective, StringComparison.Ordinal));
                Assert.Contains(LargeFixtureKit.ToolDescription, Said(Assert.Single(TradeSteps(life, head, 1), s => ((string?)s["args"]?[0]) == "kit")), StringComparison.Ordinal);
            }
            Assert.Equal(2, work.Count);

            // AND ONE RUN, MADE ONCE BY THE EXECUTOR, CITED BY ITS DELIVERY, THE TEAM HEAD'S AND THE DIVISION HEAD'S, each clean, down one recorded line.
            var climbed = Assert.Single(life.Host.Gateway.Strategies.CompletedRunsOf(TradeAgent.Core.Strategy.StrategyParser.Parse(Winning).Program!.StrategyId, executor));
            Assert.Equal(life.AttemptsOf(executor)[2].Id, climbed.Attempt);
            var line = new[] { work.Single(m => org.Deliveries(m.Id)[^1].Refs.Count > 0), Assert.Single(org.MandatesOf(lead), m => m.Holder == lead), Assert.Single(org.MandatesOf(head), m => m.Holder == head) };
            Assert.Equal([line[1].Id, line[2].Id, null], line.Select(m => m.Under));
            foreach (var m in line)
            {
                var delivery = Assert.Single(org.Deliveries(m.Id));
                Assert.Equal([new MandateRef(MandateRefKind.Run, climbed.Id)], delivery.Refs);
                Assert.All(org.Checks(delivery.Id), c => Assert.True(c.Passed, $"{m.Id}: {c.Check}: {c.Reason}"));
            }
            Assert.Contains($"it cites run `{climbed.Id}`", life.Prompt(chief, 2)!, StringComparison.Ordinal);
            Assert.All(work, m => Assert.Equal((lead, MandateEventKind.Accepted), (m.Decider, org.MandateStatus(m.Id))));
            Assert.Equal(work.Select(m => m.Id).Order(StringComparer.Ordinal), life.AttemptsOf(executor).Skip(1).Select(a => a.MandateId!).Order(StringComparer.Ordinal));
            Assert.Equal("sum of squares: 25", File.ReadAllText(Path.Combine(life.Host.HomeFor(lead), "trading", "first.txt")).Trim());
            Assert.Equal("sum of squares: 169", File.ReadAllText(Path.Combine(life.Host.HomeFor(chief), "trading", "answer.txt")).Trim());
            Assert.Equal(MandateEventKind.Accepted, org.MandateStatus(Assert.Single(org.MandatesOf(head), m => m.Holder == head).Id));
            Assert.Equal(MandateEventKind.Accepted, org.MandateStatus(Assert.Single(org.MandatesOf(lead), m => m.Holder == lead).Id));
            output.WriteLine($"{RuntimeInformation.OSDescription}: {life.Counts()}");
        }
        finally { Kit.Remove(); }
    }

    /// <summary>
    /// A HIRE THE DAY HAD NO ROOM FOR TAKES ITS FIRST TURN WITHOUT ANYONE'S PRESS ONCE THE DAY HAS IT (<c>U-kit-reach</c>), through the app's own
    /// wiring: the chief appoints a head while the board's day holds less than the two turns an activation wakes, so the position stands dormant and
    /// says why; the policy then holds a day with room, and the loop's next sweep asks the same gate again, activates it and wakes it.
    ///
    /// <para>RED at base: "the head, dormant when it was hired, took its first turn: not within 3 minutes" — the gate was asked once, in the hire's
    /// write, and only the owner's press could wake the position after that.</para>
    /// </summary>
    [Fact]
    public async Task A_hire_the_day_had_no_room_for_takes_its_first_turn_once_the_day_has_room()
    {
        var book = Path.Combine(TestEnv.Home, $"waiting-paper-{Guid.NewGuid():n}.db");
        await using var life = await PuppetLife.Begin("waiting", seed: db => ThinkingSeatsTests.ProveCell(db), seatClass: SeatClasses.Broker,
            seatClasses: new Dictionary<string, string> { [CouncilRoles.Operations] = SeatClasses.Cli, [CouncilRoles.Research] = SeatClasses.Cli },
            settings: s => s.SelectedAccountId = PaperConnector.TheAccount, connector: PaperVenue(book), billingClass: BillingClasses.Plan);
        var org = new OrgStore(life.Host.Db);
        life.Host.AppointChief(new ChiefSeat(RuntimeManifest.PuppetId, "scripted-chief"));
        var chief = org.Chief()!;
        life.Host.ActivateChief(chief);
        life.Script(chief,
        [
            $"trade org charter division 0.25 \"a division\" --forecasts {Forecasts()} --collapse-by {DateTimeOffset.UtcNow.AddDays(60):O}",
            "signal chartered", "await full-day",
            $"trade org hire {{out:\"unit\":\\s*\"(unit-[0-9a-f]+)\"}} \"its head\" --head true --forecasts {Forecasts()}",
            "usage 300 0 30", "final Appointed its head."
        ], ["usage 50 0 5", "final Read it."]);
        life.Host.LetTheAiWorkOnItsOwn();
        life.Host.WakeChiefOnce(life.Host.PreviewChiefWake());
        await life.RunUntil(() => life.Reached("chartered"), "the chief chartered a division");

        var capacity = life.Host.Gateway.Policy.PlanDayTotal;
        life.Host.Gateway.SetPolicyUnderTest(p => p with { PlanDayTotal = 2m });
        life.Release("full-day");
        await life.RunUntil(() => Ended(life, chief) >= 1, "the chief's turn ended");
        Served(life, chief, 1, 2);
        Assert.Contains("committed today", Said(TradeSteps(life, chief, 1)[^1]), StringComparison.Ordinal);
        var head = Assert.Single(org.Units(), u => u.Kind == OrgUnitKind.Division && OrgEnvelopes.LegacyRoleOf(u.Id) is null).HeadPositionId!;
        Assert.Equal(OrgPositionStatus.Dormant, org.Position(head)!.Status);

        life.Host.Gateway.SetPolicyUnderTest(p => p with { PlanDayTotal = capacity });
        await life.RunUntil(() => Ended(life, head) >= 1, "the head, dormant when it was hired, took its first turn");
        Assert.Equal((OrgPositionStatus.Active, chief), (org.Position(head)!.Status, Decider(life.Host.Db, OrgEventKind.Activated, head)));
        Assert.Contains(life.Events(), e => e.Kind == MissionEventKind.Activated && e.Role == head && e.ConsumedBy == life.AttemptsOf(head)[0].Id);
    }
}
