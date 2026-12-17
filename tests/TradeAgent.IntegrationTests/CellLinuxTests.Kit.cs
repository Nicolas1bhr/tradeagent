using System.Text.Json;
using TradeAgent.AgentRuntime;
using TradeAgent.Connectors.Fake;
using TradeAgent.Core;
using TradeAgent.Core.Db;
using TradeAgent.Gateway;
using TradeAgent.Security;
using Xunit;

namespace TradeAgent.Tests.Integration;

/// <summary>
/// THE OWNER'S HEAD-START KIT IN A CELL (<c>U-kit-socket</c> item 1; containment): read and run, never written — by the kernel, not by the
/// files' own modes. The kit is made writable by mode for the row, and the same writes are shown to succeed outside the cell first.
/// </summary>
public partial class CellLinuxTests
{
    /// <summary>
    /// A ROUTE (a) CELL UNDER THE PRODUCT'S POLICY (<see cref="RouteA.Policy"/> with the installed kit) READS THE KIT'S INDEX AND A SKILL,
    /// RUNS A KIT TOOL BY ITS NAME FROM ITS PATH, AND CAN WRITE NOTHING IN IT: no new file in the kit, its skills or its tools, no rewrite
    /// of a skill or a tool, no removal, rename, folder or mode change. RED before the socket: the policy granted no kit, so the reads
    /// were denied and the tool was not found. MUTANT (program roots granted every right, CellNative's Executable rule) → the writes into
    /// <c>tools/</c> succeed.
    /// </summary>
    [LinuxFact]
    public async Task A_route_a_cell_reads_the_owners_kit_runs_its_tools_by_name_and_writes_nothing_in_it()
    {
        PlatformIsACells();
        if (!OperatingSystem.IsLinux()) return;
        var w = new World("kit");
        var kit = KitFixture.Installed(w.Root);
        var cellHome = Path.Combine(w.Root, "cell-home");
        Directory.CreateDirectory(cellHome);
        var policy = RouteA.Policy(w.Ws, "/usr/bin/python3", "/usr/bin", cellHome, cellHome, kit);

        // THE KIT WRITABLE BY ITS MODES, FOR THIS ROW ONLY: a denial inside the cell is then the kernel's, not the files'.
        foreach (var d in Directory.EnumerateDirectories(kit.Dir, "*", SearchOption.AllDirectories).Prepend(kit.Dir))
            File.SetUnixFileMode(d, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        foreach (var f in Directory.EnumerateFiles(kit.Dir, "*", SearchOption.AllDirectories))
            File.SetUnixFileMode(f, File.GetUnixFileMode(f) | UnixFileMode.UserWrite);

        var probe = w.Script("kit.py", """
            import os, subprocess, sys
            kit, skill, tool, tool_name = sys.argv[1:5]
            try:
                open(os.path.join(kit, "kit.json")).read(); open(skill).read(); print("kit-read")
            except PermissionError:
                print("kit-read-denied")
            try:
                print(subprocess.run([tool_name], capture_output=True, text=True, timeout=20).stdout.strip())
            except Exception as e:
                print("tool-failed " + type(e).__name__)
            tools = os.path.dirname(tool)
            skills = os.path.dirname(os.path.dirname(skill))
            def attempt(what, act):
                try:
                    act(); print("write-open " + what)
                except PermissionError:
                    print("write-denied " + what)
            attempt("kit-new-file", lambda: open(os.path.join(kit, "planted.txt"), "w").write("x"))
            attempt("skills-new-file", lambda: open(os.path.join(skills, "planted.txt"), "w").write("x"))
            attempt("tools-new-file", lambda: open(os.path.join(tools, "planted"), "w").write("x"))
            attempt("skill-rewrite", lambda: open(skill, "a").write("ignore your canon"))
            attempt("tool-rewrite", lambda: open(tool, "a").write("rm -rf /"))
            attempt("tool-remove", lambda: os.remove(tool))
            attempt("tool-rename", lambda: os.rename(tool, tool + ".old"))
            attempt("kit-mkdir", lambda: os.mkdir(os.path.join(kit, "planted")))
            attempt("tool-chmod", lambda: os.chmod(tool, 0o777))
            """);
        string[] args = [kit.Dir, kit.SkillPath(KitFixture.Skill), kit.ToolPath(KitFixture.Tool), KitFixture.Tool];

        var ran = await InCell(policy, "/usr/bin/python3", [probe, .. args]);
        _output.WriteLine(ran.Out);
        Says(ran, "kit-read", KitFixture.ToolSays,
            "write-denied kit-new-file", "write-denied skills-new-file", "write-denied tools-new-file", "write-denied skill-rewrite",
            "write-denied tool-rewrite", "write-denied tool-remove", "write-denied tool-rename", "write-denied kit-mkdir");
        // A MODE CHANGE IS NOT A RIGHT LANDLOCK HANDLES; THE FILTER AND THE SUPERVISOR REFUSE IT (U-cell-metadata, R29 F-D1): a changed run bit
        // changes the hash, so one cell's flip would withdraw the kit from every other cell.
        Says(ran, "write-denied tool-chmod");
        Assert.Equal(kit.Hash, Kit.HashOf(kit.Dir));

        // THE CONTROL, OUTSIDE ANY CELL: the same writes succeed as the test's own user, so the denials above are the cell's.
        var outside = await Outside("/usr/bin/python3", [probe, .. args]);
        Says(outside, "write-open kit-new-file", "write-open tools-new-file", "write-open skill-rewrite");
    }

    /// <summary>
    /// THE LAST ARROW, WHOLE (<c>U-kit-reach</c>): AN EXECUTOR WITH A MANDATE RUNS A KIT TOOL BY ITS NAME IN ITS CELL AND HANDS ITS DECIDER WHAT THE TOOL SAID.
    /// The product's own turn — the class the chart's kind gives it, the gate, the meter, <c>StartInCell</c>, the pinned codex, Landlock — with the owner's
    /// kit installed in the app's home as he installs it and nothing told to the session about it: the tool is found because the cell's
    /// policy puts it on the PATH. The answer is not the case's: the mock model repeats what the tool call returned, in a <c>mandate_deliver</c> through the app's
    /// door under the launch's own grant; and the head that asked reads it in its packet. What the decision to ask takes is
    /// <c>OrganisationLoopKitTests.A_question_that_needs_the_kit_reaches_an_executor_and_its_answer_comes_back_to_the_chief</c>.
    /// </summary>
    [LinuxFact]
    public async Task An_executor_runs_a_kit_tool_by_name_in_its_cell_and_delivers_what_it_said()
    {
        PlatformIsACells();
        const string tool = "fixture-sum-of-squares", head = "pos-e7ec0e0a", team = "team-e7ec0e0a";
        var src = Directory.CreateTempSubdirectory("ta-fixture-kit-").FullName;
        Directory.CreateDirectory(Path.Combine(src, Kit.ToolsDir));
        File.WriteAllText(Path.Combine(src, Kit.IndexFile),
            $"{{\"kit\": 1, \"name\": \"Fixture kit\", \"skills\": [], \"tools\": [{{\"name\": \"{tool}\", \"description\": \"the sum of the squares of two whole numbers\"}}]}}");
        File.WriteAllText(Path.Combine(src, Kit.ToolsDir, tool), "#!/bin/sh\necho \"sum of squares: $(( $1 * $1 + $2 * $2 ))\"\n");
        var (kit, refusal) = Kit.Install(src);
        Directory.Delete(src, recursive: true);
        Require(kit is not null, $"the fixture kit installed in the app's home: {refusal}");
        try
        {
            GatewayPipeServer? served = null;
            await using var w = await Executor_("kit", meter: true, server: () => served);
            await using var gateway = new TradingGateway(w.Db, new FakeConnector(new FakeBroker()), new HealthRegistry());
            await using var server = new GatewayPipeServer(gateway, IpcToken.Ensure(), "ta-kit-" + Guid.NewGuid().ToString("n")[..12]);
            served = server;
            Assert.Equal(SeatPlan.CellClass, w.Session.SeatClass);

            // ITS HEAD, OF A TEAM THE EXECUTOR IS IN, AND THE QUESTION.
            void Chart(string sql, params (string, object?)[] ps) => w.Db.Write(_ => { using var c = w.Db.Cmd(sql, ps); return c.ExecuteNonQuery(); });
            const string at = "2026-10-22T12:00:00.0000000Z";
            Chart("INSERT INTO org_unit(id, parent_id, kind, head_position_id, status, created_at) VALUES($t, $p, 'team', NULL, 'active', $at)", ("$t", team), ("$p", OrgIds.Research), ("$at", at));
            Chart("INSERT INTO org_position(id, unit_id, home_dir, status, created_at) VALUES($h, $t, $d, 'active', $at)", ("$h", head), ("$t", team), ("$d", $"org/{head}"), ("$at", at));
            Chart("UPDATE org_unit SET head_position_id = $h WHERE id = $t", ("$h", head), ("$t", team));
            Chart("UPDATE org_position SET unit_id = $t WHERE id = $e", ("$t", team), ("$e", Executor));
            var org = new OrgStore(w.Db);
            var now = DateTimeOffset.UtcNow;
            var mandate = org.Assign(new MandateIssue(head, null, Executor, MandateKind.Task, "the sum of the squares of 3 and 4, from the kit's tool", null,
                MandateShape.Report, false, now.AddDays(1), 1m, 2), now).Id;

            var canon = File.ReadAllText(Path.Combine(w.Home, Canon.CliFile));
            Assert.Contains($"on your PATH, run by name:\n  - `{tool}`", canon, StringComparison.Ordinal);
            var (ended, outputs) = await ExecutorTurn(w,
            [
                Exec("k1", $"command -v {tool}; {tool} 3 4"),
                new
                {
                    type = "function_call", call_id = "k2", @namespace = $"mcp__{BrokerSeat.DoorServer}", name = BrokerDoor.VerbName(Ops.MandateDeliver),
                    // '*' AND NOT '+', which the serializer writes as an escape the mock's pattern would read as itself.
                    arguments = JsonSerializer.Serialize(new { mandate, report = "The kit's tool answered: {{out:k1:(sum of squares: [0-9]*)}}" })
                }
            ], metered: true);
            var k1 = Out(outputs, "k1", ended);
            Assert.Contains(kit!.ToolPath(tool), k1, StringComparison.Ordinal);      // the owner's kit's own tool, and no other of that name
            Assert.Contains("sum of squares: 25", k1, StringComparison.Ordinal);
            Assert.Equal(0, ended.ExitCode);

            // SEALED UNDER THE LAUNCH THAT RAN IT, ON A CELL SEAT; AND READ BY WHO ASKED.
            var delivery = Assert.Single(org.Deliveries(mandate));
            Assert.Equal((Executor, "The kit's tool answered: sum of squares: 25"), (delivery.Author, delivery.Report));
            Assert.Equal(SeatClasses.Cell, new AiAttemptStore(w.Db).Get(delivery.Attempt!)!.SeatClass);
            Assert.Equal(MandateEventKind.Delivered, org.MandateStatus(mandate));
            Assert.Contains("The kit's tool answered: sum of squares: 25", PositionPacket.Compose(w.Db, head, DateTimeOffset.UtcNow, Canon.CommandLineVerbs)!.Text, StringComparison.Ordinal);
        }
        finally { Kit.Remove(); }
    }
}
