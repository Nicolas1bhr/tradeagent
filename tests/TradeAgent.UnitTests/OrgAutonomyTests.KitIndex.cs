using System.Text;
using System.Text.Json;
using TradeAgent.Core;
using TradeAgent.Core.Db;
using Xunit;

namespace TradeAgent.Tests.Unit;

/// <summary>
/// <c>kit-index</c> (<c>U-kit-reach</c>): the deciding seat's read of the owner's installed kit, by words. The kit is a made-up one of 300 tools
/// (<see cref="LargeFixtureKit"/>) in a throwaway home.
/// </summary>
public partial class OrgAutonomyTests
{
    static string KitHome()
    {
        var home = Path.Combine(TestEnv.Home, "kit-index-" + Guid.NewGuid().ToString("n")[..10]);
        Directory.CreateDirectory(Path.Combine(home, "state"));
        return home;
    }

    static (string Kind, string Name, string What)[] Rows(JsonElement answer) =>
        [.. answer.GetProperty("found").EnumerateArray().Select(e => (e.GetProperty("kind").GetString()!, e.GetProperty("name").GetString()!, e.GetProperty("description").GetString()!))];

    /// <summary>
    /// A HEAD FINDS, IN ITS OWN WORDS, THE ONE TOOL OF 300 THAT ANSWERS ITS QUESTION AND READS WHAT IT IS FOR, where a canon could name none of them. Its name
    /// shares no word with the question: the description found it. What no entry holds, and what most hold and so chose none, is said.
    /// A member reads it too; a seat whose recorded assurance carries no organisation verb, and an argument that is none, are refused.
    /// <para>RED at base: "unknown operation 'kit-index'".</para>
    /// </summary>
    [Fact]
    public async Task A_head_finds_the_tool_for_its_question_among_hundreds_and_reads_what_it_is_for()
    {
        var (gw, db, server) = await Pipe();
        await using var _gw = gw;
        using var _db = db;
        await using var _server = server;
        var home = KitHome();
        LargeFixtureKit.Installed(home);
        gw.InstalledKit = () => Kit.Current(home);

        var answer = await server.CallAsync(Frame(Ops.KitIndex, ("words", "sum of squares of two numbers, vectorised")), Head, Launch(db, Head));
        Assert.True(answer.Ok, answer.Error?.Message);
        var body = Body(answer);
        Assert.Equal((Kit.ToolKind, LargeFixtureKit.Tool, LargeFixtureKit.ToolDescription), Rows(body)[0]);
        Assert.Equal((300, 12), (body.GetProperty("holds").GetProperty("tools").GetInt32(), body.GetProperty("holds").GetProperty("skills").GetInt32()));
        Assert.Equal(["vectorised"], body.GetProperty("words_in_no_entry").EnumerateArray().Select(w => w.GetString()));
        Assert.Equal(["of"], body.GetProperty("words_in_most_entries").EnumerateArray().Select(w => w.GetString()));
        Assert.True((await server.CallAsync(Frame(Ops.KitIndex, ("words", "squares")), Member, Launch(db, Member))).Ok);

        var nothing = Body(await server.CallAsync(Frame(Ops.KitIndex, ("words", "vectorised")), Head, Launch(db, Head)));
        Assert.Equal(0, nothing.GetProperty("total").GetInt32());
        Assert.Contains("No entry holds any of these words", nothing.GetProperty("note").GetString(), StringComparison.Ordinal);

        Assert.Contains("the organisation's verbs need a seat", (await server.CallAsync(Frame(Ops.KitIndex), CouncilRoles.Research, Launch(db, CouncilRoles.Research, SeatClasses.Cli))).Error!.Message, StringComparison.Ordinal);
        Assert.Contains("takes no path", (await server.CallAsync(Frame(Ops.KitIndex, ("path", "tools/x")), Head, Launch(db, Head))).Error!.Message, StringComparison.Ordinal);
        Assert.Contains("at most 200", (await server.CallAsync(Frame(Ops.KitIndex, ("words", new string('w', 201))), Head, Launch(db, Head))).Error!.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// CUT AT ITS BOUND, COUNTED, AND CONTINUED EXACTLY. With no words the answer goes through the whole index — the tools and then the skills, in the
    /// index's order — in pages of at most 50 entries, each inside the byte bound, each saying how many are left, and the pages together hold every entry once. Where
    /// descriptions are as long as an index allows and cost the most on the wire, the byte bound cuts first. A continuation that is no entry of the
    /// list is refused, never read as the start.
    /// <para>Mutants, each watched red: the cut left unsaid; the byte bound dropped; an unknown continuation read as the start.</para>
    /// </summary>
    [Fact]
    public async Task The_whole_index_is_read_in_pages_each_inside_its_bound_and_the_rest_counted()
    {
        var (gw, db, server) = await Pipe();
        await using var _gw = gw;
        using var _db = db;
        await using var _server = server;
        var launch = Launch(db, Head);
        async Task<List<(string Kind, string Name, string What)>> Pages(string cappedBy, int most)
        {
            var all = new List<(string, string, string)>();
            string? after = null;
            for (var page = 0; page < 100; page++)
            {
                var reply = await server.CallAsync(after is null ? Frame(Ops.KitIndex) : Frame(Ops.KitIndex, ("after", after)), Head, launch);
                Assert.True(reply.Ok, reply.Error?.Message);
                Assert.True(Encoding.UTF8.GetByteCount(Json.Write(reply.Data)) <= ResearchLedger.MaxReadBytes, "an answer outgrew its bound");
                var body = Body(reply);
                var rows = Rows(body);
                Assert.InRange(rows.Length, 1, most);
                all.AddRange(rows);
                if (!body.GetProperty("more").GetBoolean()) { Assert.True(Absent(body, "cut")); return all; }
                Assert.Equal(cappedBy, body.GetProperty("capped_by").GetString());
                after = body.GetProperty("next_after").GetString();
                Assert.Contains($"after {rows.Length} entries and {body.GetProperty("total").GetInt32() - all.Count} are left", body.GetProperty("cut").GetString(), StringComparison.Ordinal);
            }
            throw new InvalidOperationException("the pages never ended");
        }

        var home = KitHome();
        var kit = LargeFixtureKit.Installed(home);
        gw.InstalledKit = () => Kit.Current(home);
        var whole = kit.Index.Tools.Select(t => (Kit.ToolKind, t.Name, t.Description)).Concat(kit.Index.Skills.Select(s => (Kit.SkillKind, s.Name, s.Description)));
        Assert.Equal(whole, await Pages("count", 50));

        var wide = new Kit.Index("Wide", [], [.. Enumerable.Range(0, 120).Select(i => new Kit.Entry($"wide-{i:000}", new string('\u4e16', Kit.MaxDescription)))]);
        gw.InstalledKit = () => new Kit.State(new Kit.View(home, kit.Hash, wide, "test", DateTimeOffset.UtcNow), null, null);
        Assert.Equal(wide.Tools.Select(t => (Kit.ToolKind, t.Name, t.Description)), await Pages("bytes", 49));

        Assert.Contains("is no entry of this list", (await server.CallAsync(Frame(Ops.KitIndex, ("after", "tool:wide-999")), Head, launch)).Error!.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// THE INDEX AND NOTHING ELSE OF THE KIT: no path — not the kit's, the app's home or where the owner installed it from — and no word of a tool's program
    /// or a skill's file, in any answer. With no kit it says so plainly; with one that changed since its install, or a folder the app never installed, it
    /// says no seat is given it — and not the folder, which the owner's own message names.
    /// <para>Mutant watched red: the reader's own problem handed to the seat.</para>
    /// </summary>
    [Fact]
    public async Task An_answer_names_no_path_and_nothing_of_a_file_and_says_plainly_when_there_is_no_kit()
    {
        var (gw, db, server) = await Pipe();
        await using var _gw = gw;
        using var _db = db;
        await using var _server = server;
        var launch = Launch(db, Head);
        async Task<string> Said(params (string, object)[] args)
        {
            var reply = await server.CallAsync(Frame(Ops.KitIndex, args), Head, launch);
            Assert.True(reply.Ok, reply.Error?.Message);
            return Json.Write(reply.Data);
        }

        var home = KitHome();
        gw.InstalledKit = () => Kit.Current(home);
        Assert.Contains("No kit is installed", await Said(), StringComparison.Ordinal);

        var kit = LargeFixtureKit.Installed(home);
        foreach (var text in new[] { await Said(), await Said(("words", "squares")), await Said(("words", LargeFixtureKit.Inside)), await Said(("words", "fixture skill 07")) })
        {
            foreach (var path in new[] { home, kit.Dir, kit.Source, TestEnv.Home, Kit.IndexFile, Kit.SkillFile, "ta-large-kit" })
                Assert.DoesNotContain(JsonEncodedText.Encode(path).ToString(), text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\"description\":\"" + LargeFixtureKit.Inside, text, StringComparison.Ordinal);
            Assert.DoesNotContain("#!/bin/sh", text, StringComparison.Ordinal);
            Assert.DoesNotContain("echo ", text, StringComparison.Ordinal);
        }

        // CHANGED AFTER ITS INSTALL: granted to nobody, so searched by nobody.
        var tool = kit.ToolPath(LargeFixtureKit.Tool);
        File.SetAttributes(tool, File.GetAttributes(tool) & ~FileAttributes.ReadOnly);
        File.AppendAllText(tool, "\n");
        var changed = await Said(("words", "squares"));
        Assert.Contains("no seat is given it now", changed, StringComparison.Ordinal);
        Assert.DoesNotContain("found", changed, StringComparison.Ordinal);

        // A FOLDER THE APP NEVER INSTALLED: the owner is told which, and a seat is not.
        var stray = KitHome();
        Directory.CreateDirectory(Kit.Dir(stray));
        gw.InstalledKit = () => Kit.Current(stray);
        Assert.Contains(stray, Kit.Current(stray).Problem, StringComparison.Ordinal);
        var refused = await Said();
        Assert.Contains("no seat is given it now", refused, StringComparison.Ordinal);
        foreach (var (text, of) in new[] { (changed, home), (refused, stray) })
            Assert.DoesNotContain(JsonEncodedText.Encode(of).ToString(), text, StringComparison.OrdinalIgnoreCase);
    }
}
