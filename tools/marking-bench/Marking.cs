using Colossal.Mathematics;
using TownRoadLane.Components;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.Auto;
using Unity.Mathematics;

namespace MarkingBench;

/// <summary>What the rules draw on a node at one level, as paint on the road, and what the checks
/// say about it.</summary>
internal sealed class Marking
{
    public readonly List<(MarkingStyle style, List<float2> path)> Strokes = [];
    public readonly List<List<float3>> Fills = [];
    public readonly List<List<float3>> Bars = [];
    public readonly List<Finding> Findings = [];
    public int Lines;

    // Limits of the mod: MarkingNodeToolSystem.kMaxLinesPerNode, and the pattern of
    // MarkingAreaEmissionSystem.kStyleWhiteStripesPattern.
    private const int kMaxLines = 64;
    private static readonly FillPatternSpec kStripes = new() { kind = FillPatternKind.Stripes, thickness = 0.3f, spacing = 0.3f, angle = 45f };
    private const int kMaxDashes = 128;
    private const float kPathStepM = 0.5f;

    public static Marking Draw(Scenario scenario, AutoMarkingLevel level)
    {
        var marking = new Marking();
        AutoMarkingRules.Junction junction = AutoMarkingRules.Read(scenario.Dots, scenario.Lanes);
        AutoMarkingRules.Drawing drawing = AutoMarkingRules.Draw(junction, [], level, kMaxLines);
        marking.Lines = drawing.lines.Count;
        if (drawing.leftOut > 0) marking.Findings.Add(new Finding("no room for lines", drawing.leftOut));

        for (int i = 0; i < drawing.lines.Count; i++)
        {
            MarkingLine line = drawing.lines[i];
            if (!MarkingCurveBuilder.TryBuild(scenario.Dots, line, out Bezier4x3 curve)) continue;
            var pieces = drawing.segments.FindAll(segment => segment.lineIndex == i);
            if (pieces.Count == 0) marking.AddStroke((MarkingStyle)line.style, curve);
            foreach (MarkingSegment piece in pieces)
                if (piece.visible) marking.AddStroke((MarkingStyle)piece.style, MathUtils.Cut(curve, new float2(piece.tStart, piece.tEnd)));
        }

        MarkingLine[] lines = [.. drawing.lines];
        foreach (MarkingAreaVertex[] island in drawing.islands)
        {
            List<float3> ring = AreaOutline.Build([.. island.Select(corner => corner.refPos)], island, scenario.Dots, lines, float3.zero, detectCurves: true, out _);
            marking.Fills.Add(ring);
            FillPatternGeometry.Build(kStripes, ring, marking.Bars);
        }
        Checks.Run(marking, junction, level);
        return marking;
    }

    private void AddStroke(MarkingStyle style, Bezier4x3 curve)
    {
        if (!style.IsShortDashed()) { Strokes.Add((style, Sample(curve))); return; }
        int count = ShortDashes.Count(MathUtils.Length(curve), kMaxDashes);
        for (int i = 0; i < count; i++) Strokes.Add((MarkingStyle.DashedShort, Sample(MathUtils.Cut(curve, ShortDashes.Range(i, count)))));
    }

    public static List<float2> Sample(Bezier4x3 curve)
    {
        int steps = math.clamp((int)math.ceil(MathUtils.Length(curve) / kPathStepM), 1, 200);
        var path = new List<float2>(steps + 1);
        for (int i = 0; i <= steps; i++) path.Add(MathUtils.Position(curve, i / (float)steps).xz);
        return path;
    }
}

/// <summary>Something a check found, with its size: metres, square metres or a count.</summary>
internal sealed record Finding(string What, float Size, float2? Where = null);
