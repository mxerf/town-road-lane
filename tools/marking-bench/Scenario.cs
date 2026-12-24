using System.Globalization;
using System.Text.Json;
using Colossal.Mathematics;
using Game.Net;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.Auto;
using Unity.Entities;
using Unity.Mathematics;

namespace MarkingBench;

/// <summary>A node to mark: its dots and lanes, made up from a line of text or exported from the
/// game.</summary>
internal sealed class Scenario
{
    public required string Name;
    public required string Group;
    public string Note = "";
    public List<MarkingEndpoint> Dots = [];
    public List<AutoMarkingRules.GameLane> Lanes = [];
    // Asphalt to draw underneath, only known for made-up roads.
    public List<float2[]> Surface = [];

    /// <summary>Reads scenarios.txt; the format is described there.</summary>
    public static List<Scenario> ReadFile(string path)
    {
        var result = new List<Scenario>();
        string group = "";
        int number = 0;
        foreach (string raw in File.ReadLines(path))
        {
            number++;
            string line = raw.Split('#')[0].Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('[')) { group = line.Trim('[', ']'); continue; }
            try { result.Add(Parse(line, group)); }
            catch (Exception e) { throw new FormatException($"{path}:{number}: {e.Message}", e); }
        }
        return result;
    }

    public static Scenario Parse(string line, string group)
    {
        string[] parts = line.Split('|', StringSplitOptions.TrimEntries);
        var roads = new List<Road>();
        var links = new List<(int road, int lane, int toRoad, int toLane)>();
        bool leftHand = false;
        foreach (string part in parts.Skip(1))
        {
            if (part == "left-hand") leftHand = true;
            else if (part.StartsWith("only ")) links.AddRange(part[5..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(ParseLink));
            else roads.Add(Road.Parse(part, roads.Count));
        }
        var scenario = new Scenario { Name = parts[0], Group = group, Note = string.Join(" | ", parts.Skip(1)) };
        RoadNode.Build(scenario, roads, links, leftHand);
        return scenario;
    }

    /// <summary>"A1>B2": lane 1 of the first road to lane 2 of the second. Lanes count from the
    /// middle of the road.</summary>
    private static (int, int, int, int) ParseLink(string text)
    {
        string[] ends = text.Split('>');
        return (ends[0][0] - 'A', int.Parse(ends[0][1..]) - 1, ends[1][0] - 'A', int.Parse(ends[1][1..]) - 1);
    }

    /// <summary>Reads a node exported from the game. Everything is moved close to the origin.
    /// </summary>
    public static Scenario ReadNode(string path)
    {
        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(path));
        JsonElement root = json.RootElement;
        var scenario = new Scenario { Name = Path.GetFileNameWithoutExtension(path), Group = "from the game" };
        float[] centre = Floats(root.GetProperty("centre"));
        var origin = new float3(centre[0], centre[1], centre[2]);
        foreach (JsonElement dot in root.GetProperty("dots").EnumerateArray())
        {
            float[] p = Floats(dot.GetProperty("at"));
            scenario.Dots.Add(new MarkingEndpoint
            {
                edge = new Entity { Index = dot.GetProperty("road").GetInt32(), Version = 1 },
                gapIndex = dot.GetProperty("gap").GetInt32(),
                position = new float3(p[0], p[1], p[2]) - origin,
                tangent = new float2(p[3], p[4]),
            });
        }
        foreach (JsonElement lane in root.GetProperty("lanes").EnumerateArray())
        {
            float[] c = Floats(lane.GetProperty("curve"));
            scenario.Lanes.Add(new AutoMarkingRules.GameLane
            {
                flags = (CarLaneFlags)lane.GetProperty("flags").GetUInt32(),
                curve = new Bezier4x3(new float3(c[0], c[1], c[2]) - origin, new float3(c[3], c[4], c[5]) - origin,
                    new float3(c[6], c[7], c[8]) - origin, new float3(c[9], c[10], c[11]) - origin),
            });
        }
        scenario.Surface.Add(RoadNode.Hull(scenario.Dots.ConvertAll(dot => dot.position.xz)));
        return scenario;
    }

    private static float[] Floats(JsonElement array) => array.EnumerateArray().Select(v => v.GetSingle()).ToArray();
}

/// <summary>One road at the node, e.g. "90: 2+1 median 2 parking 2 yield". The first number is
/// lanes towards the node, the second lanes away from it.</summary>
internal sealed class Road
{
    public int Index;
    public float AngleDeg;
    public int In, Out;
    public float Median, Parking, LaneWidth = 3f;
    // How far from the centre the road ends; worked out from the other roads unless given.
    public float? Reach;
    public CarLaneFlags Priority;

    // Sidewalk on each side.
    private const float kSidewalkM = 3f;

    public float2 Direction => new(math.cos(math.radians(AngleDeg)), math.sin(math.radians(AngleDeg)));
    public float HalfAsphalt => (In + Out) * LaneWidth * 0.5f + Median * 0.5f + Parking;
    public float HalfWidth => HalfAsphalt + kSidewalkM;

    public static Road Parse(string text, int index)
    {
        string[] halves = text.Split(':', StringSplitOptions.TrimEntries);
        if (halves.Length != 2) throw new FormatException($"\"{text}\" is not \"angle: in+out\"");
        string[] words = halves[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string[] lanes = words[0].Split('+');
        var road = new Road { Index = index, AngleDeg = Number(halves[0]), In = int.Parse(lanes[0]), Out = int.Parse(lanes[1]) };
        for (int i = 1; i < words.Length; i++)
        {
            switch (words[i])
            {
                case "median": road.Median = Number(words[++i]); break;
                case "parking": road.Parking = Number(words[++i]); break;
                case "width": road.LaneWidth = Number(words[++i]); break;
                case "reach": road.Reach = Number(words[++i]); break;
                case "main": road.Priority = CarLaneFlags.RightOfWay; break;
                case "yield": road.Priority = CarLaneFlags.Yield; break;
                case "stop": road.Priority = CarLaneFlags.Stop; break;
                default: throw new FormatException($"unknown word \"{words[i]}\"");
            }
        }
        return road;
    }

    private static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);

    /// <summary>Middle of a lane, across the road from its axis; lane 0 is next to the middle of
    /// the road. Lanes towards the node are on the positive side.</summary>
    public float LaneAt(bool towardsNode, int lane)
    {
        // The whole block of lanes is centred on the axis, as in the game's roads.
        float middle = (Out - In) * LaneWidth * 0.5f;
        float across = Median * 0.5f + (lane + 0.5f) * LaneWidth;
        return middle + (towardsNode ? across : -across);
    }
}
