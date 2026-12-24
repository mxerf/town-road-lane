using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using TownRoadLane.Components;
using TownRoadLane.Systems.Auto;
using Unity.Mathematics;

namespace MarkingBench;

internal static class Program
{
    // Not spelled out: an earlier revision may know fewer.
    private static readonly AutoMarkingLevel[] kLevels = Enum.GetValues<AutoMarkingLevel>();

    // The game assemblies are not copied next to the program.
    [ModuleInitializer]
    internal static void ResolveGameAssemblies()
        => AppDomain.CurrentDomain.AssemblyResolve += (_, wanted) =>
        {
            string path = Path.Combine(Environment.GetEnvironmentVariable("MANAGED") ?? "", new AssemblyName(wanted.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };

    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        switch (args)
        {
            // draw <folder with scenarios> <result.json> [name filter]
            case ["draw", string folder, string output, .. string[] rest]: Draw(folder, output, rest.FirstOrDefault() ?? ""); return 0;
            // page <template.html> <before.json> <after.json> <page.html>
            case ["page", string template, string before, string after, string page]: Page.Write(template, before, after, page); return 0;
            default: Console.Error.WriteLine("usage: draw <folder> <result.json> [filter] | page <template> <before.json> <after.json> <page.html>"); return 2;
        }
    }

    private static void Draw(string folder, string output, string filter)
    {
        List<Scenario> scenarios = Scenario.ReadFile(Path.Combine(folder, "scenarios.txt"));
        string nodes = Path.Combine(folder, "nodes");
        if (Directory.Exists(nodes)) scenarios.AddRange(Directory.GetFiles(nodes, "*.json").Order().Select(Scenario.ReadNode));
        scenarios.RemoveAll(scenario => !scenario.Name.Contains(filter, StringComparison.OrdinalIgnoreCase));

        var results = new JsonNode[scenarios.Count];
        var watch = Stopwatch.StartNew();
        Parallel.For(0, scenarios.Count, i => results[i] = ToJson(scenarios[i]));
        File.WriteAllText(output, new JsonArray(results).ToJsonString());
        Console.WriteLine($"{scenarios.Count} scenarios, {watch.ElapsedMilliseconds} ms");
    }

    private static JsonObject ToJson(Scenario scenario)
    {
        var levels = new JsonObject();
        foreach (AutoMarkingLevel level in kLevels)
        {
            JsonObject drawn;
            try { drawn = ToJson(Marking.Draw(scenario, level)); }
            catch (Exception e) { drawn = new JsonObject { ["error"] = e.ToString() }; }
            levels[((int)level).ToString()] = drawn;
        }
        AutoMarkingRules.Junction junction = AutoMarkingRules.Read(scenario.Dots, scenario.Lanes);
        return new JsonObject
        {
            ["name"] = scenario.Name,
            ["group"] = scenario.Group,
            ["note"] = scenario.Note,
            ["surface"] = new JsonArray([.. scenario.Surface.Select(ring => Points(ring))]),
            // Only the main row: MarkingEndpointExtractor.kExtendedGapBase, private in earlier revisions.
            ["dots"] = Points(scenario.Dots.Where(dot => dot.gapIndex < 1000).Select(dot => dot.position.xz)),
            ["lanes"] = new JsonArray([.. junction.lanes.Select(lane => new JsonObject
            {
                ["path"] = Points(Marking.Sample(lane.curve)), ["half"] = lane.halfWidth, ["spare"] = lane.isMerging, ["priority"] = lane.priority,
            })]),
            ["levels"] = levels,
        };
    }

    private static JsonObject ToJson(Marking marking) => new()
    {
        ["lines"] = marking.Lines,
        ["strokes"] = new JsonArray([.. marking.Strokes.Select(stroke => new JsonObject { ["style"] = (int)stroke.style, ["path"] = Points(stroke.path) })]),
        ["fills"] = new JsonArray([.. marking.Fills.Select(ring => Points(ring.Select(p => p.xz)))]),
        ["bars"] = new JsonArray([.. marking.Bars.Select(ring => Points(ring.Select(p => p.xz)))]),
        ["findings"] = new JsonArray([.. marking.Findings.Select(finding => new JsonObject
        {
            ["what"] = finding.What, ["size"] = math.round(finding.Size * 10f) / 10f, ["at"] = finding.Where is float2 at ? Points([at]) : null,
        })]),
    };

    /// <summary>x, y, x, y… in centimetres, to keep the page small.</summary>
    private static JsonArray Points(IEnumerable<float2> points)
        => new([.. points.SelectMany(p => new[] { p.x, p.y }).Select(v => JsonValue.Create((int)math.round(v * 100f)))]);
}
