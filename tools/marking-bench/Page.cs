using System.Text.Json.Nodes;

namespace MarkingBench;

/// <summary>Puts two sets of results into one page and lists what changed.</summary>
internal static class Page
{
    public static void Write(string template, string beforePath, string afterPath, string pagePath)
    {
        var after = JsonNode.Parse(File.ReadAllText(afterPath))!.AsArray();
        // There may be nothing to compare with.
        var before = File.Exists(beforePath) ? JsonNode.Parse(File.ReadAllText(beforePath))!.AsArray() : [];
        var earlier = before.ToDictionary(s => (string)s!["name"]!, s => s!);
        int changed = 0, worse = 0, better = 0;
        foreach (JsonNode? scenario in after)
        {
            string name = (string)scenario!["name"]!;
            if (!earlier.TryGetValue(name, out JsonNode? old)) continue;
            var changes = new JsonObject();
            foreach (var (level, drawn) in scenario["levels"]!.AsObject())
            {
                // The earlier revision may not have the level yet.
                if (old["levels"]![level] is not JsonNode was || was.ToJsonString() == drawn!.ToJsonString()) continue;
                changes[level] = was.DeepClone();
                changed++;
                float difference = Total(drawn) - Total(was);
                if (difference > 0.5f) { worse++; Console.WriteLine($"  worse  {name}, level {level}: {Describe(was)} -> {Describe(drawn)}"); }
                if (difference < -0.5f) { better++; Console.WriteLine($"  better {name}, level {level}: {Describe(was)} -> {Describe(drawn)}"); }
            }
            scenario["before"] = changes;
        }
        Console.WriteLine($"changed {changed} drawings: {better} better, {worse} worse by the checks");
        foreach (var group in after.SelectMany(s => s!["levels"]!.AsObject().SelectMany(level => Findings(level.Value!).Select(f => (what: (string)f!["what"]!, size: (float)f["size"]!, name: (string)s["name"]!))))
                     .GroupBy(f => f.what))
            Console.WriteLine($"  {group.Key}: {group.Count()} drawings, {group.Sum(f => f.size):F0} in all, most in {group.MaxBy(f => f.size).name}");
        foreach (var (name, level, error) in after.SelectMany(s => s!["levels"]!.AsObject().Where(level => level.Value!["error"] != null).Select(level => ((string)s["name"]!, level.Key, (string)level.Value!["error"]!))))
            Console.WriteLine($"  FAILED {name}, level {level}: {error}");

        File.WriteAllText(pagePath, File.ReadAllText(template).Replace("/*DATA*/[]", after.ToJsonString()));
    }

    private static IEnumerable<JsonNode?> Findings(JsonNode drawn) => drawn["findings"]?.AsArray() ?? [];

    private static float Total(JsonNode drawn) => drawn["error"] != null ? 1e6f : Findings(drawn).Sum(f => (float)f!["size"]!);

    private static string Describe(JsonNode drawn)
        => drawn["error"] != null ? "failed" : Findings(drawn).Any() ? string.Join(", ", Findings(drawn).Select(f => $"{f!["what"]} {f["size"]}")) : "clean";
}
