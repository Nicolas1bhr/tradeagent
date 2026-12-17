using System.Text.Json;
using TradeAgent.Core;

namespace TradeAgent.Tests.Unit;

/// <summary>
/// A MADE-UP KIT OF A FEW HUNDRED TOOLS (<c>U-kit-reach</c>), past what any canon can name: one tool that computes something, in the middle of its index,
/// among others that share one or two of its words each. Test data, installed by the product's own <see cref="Kit.Install"/>; the product ships no kit.
/// </summary>
static class LargeFixtureKit
{
    public const int Tools = 300, Skills = 12;

    /// <summary>What no answer may carry: a word of every tool's program and of every skill's file, which the index does not hold.</summary>
    public const string Inside = "inside-the-file-alone";

    /// <summary>The tool's file name, as the index and a cell name it: a shell script, or on Windows a batch file.</summary>
    public static string Tool => OperatingSystem.IsWindows() ? "fixture-power-total.cmd" : "fixture-power-total";

    public const string ToolDescription = "the sum of the squares of two whole numbers, as one line";

    /// <summary>The kit installed into <paramref name="home"/> — null for the app's own, which the caller takes out again.</summary>
    public static Kit.View Installed(string? home)
    {
        var src = Directory.CreateTempSubdirectory("ta-large-kit-").FullName;
        Directory.CreateDirectory(Path.Combine(src, Kit.ToolsDir));
        string[] what = ["the sum of a list", "the square root", "the squares of a list", "the difference between two whole numbers", "the rank of a value",
            "the middle of a list", "the spread of a list", "the largest of two whole numbers", "the count of the rows", "the order of the dates"];
        string[] where = ["of one file", "as a table", "before and after a date", "with the empty rows left out", "for each group of a file", "to four places"];
        var ext = OperatingSystem.IsWindows() ? ".cmd" : "";
        var tools = Enumerable.Range(0, Tools).Select(i => i == 211
            ? (Name: Tool, What: ToolDescription)
            : (Name: $"fixture-{i:000}-{new[] { "table", "series", "column", "figure" }[i % 4]}{ext}", What: $"{what[i % what.Length]} {where[i % where.Length]}, kind {i}")).ToList();
        var skills = Enumerable.Range(0, Skills).Select(i => (Name: $"fixture-skill-{i:00}", What: $"how to read a figure of kind {i}")).ToList();
        File.WriteAllText(Path.Combine(src, Kit.IndexFile), JsonSerializer.Serialize(new
        {
            kit = 1, name = "Large fixture kit",
            skills = skills.Select(s => new { name = s.Name, description = s.What }), tools = tools.Select(t => new { name = t.Name, description = t.What })
        }));
        foreach (var (name, _) in tools)
            File.WriteAllText(Path.Combine(src, Kit.ToolsDir, name), OperatingSystem.IsWindows()
                ? $"@echo off\r\nrem {Inside}\r\n" + (name == Tool ? "set /a r=%1*%1+%2*%2\r\necho sum of squares: %r%\r\n" : "echo another tool ran\r\n")
                : $"#!/bin/sh\n# {Inside}\n" + (name == Tool ? "echo \"sum of squares: $(( $1 * $1 + $2 * $2 ))\"\n" : "echo another tool ran\n"));
        foreach (var (name, _) in skills)
        {
            Directory.CreateDirectory(Path.Combine(src, Kit.SkillsDir, name));
            File.WriteAllText(Path.Combine(src, Kit.SkillsDir, name, Kit.SkillFile), $"---\nname: {name}\ndescription: a fixture\n---\n{Inside}\n");
        }
        var (view, refusal) = Kit.Install(src, home, recordedSource: src);
        Directory.Delete(src, recursive: true);
        return view ?? throw new InvalidOperationException("the large fixture kit did not install: " + refusal);
    }
}
