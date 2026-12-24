using Colossal.Mathematics;
using TownRoadLane.Components;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.Auto;
using Unity.Mathematics;

namespace MarkingBench;

/// <summary>Looks for marking that is wrong on any junction. They cannot tell whether the result
/// looks good; that is what the page is for.</summary>
internal static class Checks
{
    private const float kStepM = 0.25f;
    // Paint this far inside a lane is driven over, not just touched.
    private const float kInsideM = 0.6f;
    private const float kPaintReachM = 0.6f;
    private const float kFillInsideM = 0.4f;
    private const float kLoosePieceM = 4f;

    public static void Run(Marking marking, AutoMarkingRules.Junction junction, AutoMarkingLevel level)
    {
        var lanes = junction.lanes.ConvertAll(lane => (path: Marking.Sample(lane.curve).ToArray(), lane.halfWidth, lane.isMerging));
        SolidInTraffic(marking, lanes);
        FillsInTraffic(marking, lanes);
        BrokenFills(marking);
        if (level >= AutoMarkingLevel.Detailed) OpenEdges(marking, lanes);
    }

    /// <summary>Solid lines that cars drive across.</summary>
    private static void SolidInTraffic(Marking marking, List<(float2[] path, float halfWidth, bool isMerging)> lanes)
    {
        float length = 0f;
        float2? where = null;
        foreach (var (style, path) in marking.Strokes)
        {
            if (style != MarkingStyle.Solid && style != MarkingStyle.DoubleSolid) continue;
            foreach (float2 point in Resample(path, kStepM))
            {
                if (!lanes.Exists(lane => !lane.isMerging && Distance(lane.path, point) < lane.halfWidth - kInsideM)) continue;
                length += kStepM;
                where ??= point;
            }
        }
        if (length >= 1f) marking.Findings.Add(new Finding("solid line in traffic, m", length, where));
    }

    private static void FillsInTraffic(Marking marking, List<(float2[] path, float halfWidth, bool isMerging)> lanes)
    {
        float area = 0f;
        float2? where = null;
        foreach (List<float3> ring in marking.Fills)
        {
            float2 min = float.MaxValue, max = float.MinValue;
            foreach (float3 point in ring) { min = math.min(min, point.xz); max = math.max(max, point.xz); }
            for (float x = min.x; x < max.x; x += kStepM)
            {
                for (float y = min.y; y < max.y; y += kStepM)
                {
                    var point = new float2(x, y);
                    if (!PolygonUtils.ContainsXZ(ring, new float3(x, 0f, y))) continue;
                    if (!lanes.Exists(lane => Distance(lane.path, point) < lane.halfWidth - kFillInsideM)) continue;
                    area += kStepM * kStepM;
                    where ??= point;
                }
            }
        }
        if (area >= 1f) marking.Findings.Add(new Finding("fill in traffic, m2", area, where));
    }

    /// <summary>Outlines the mod could not fill completely.</summary>
    private static void BrokenFills(Marking marking)
    {
        List<List<float3>> crossed = marking.Fills.FindAll(ring => !PolygonUtils.IsSimpleXZ(ring));
        if (crossed.Count > 0) marking.Findings.Add(new Finding("fill crosses itself", crossed.Count, crossed[0][0].xz));
        List<List<float3>> broken = marking.Bars.FindAll(bar => !EarClipping.TryTriangulate(bar, []));
        if (broken.Count > 0) marking.Findings.Add(new Finding("stripe not triangulated", broken.Count, broken[0][0].xz));
    }

    /// <summary>Edges of the driven ground with no line along them.</summary>
    private static void OpenEdges(Marking marking, List<(float2[] path, float halfWidth, bool isMerging)> lanes)
    {
        float length = 0f;
        float2? where = null;
        foreach (var lane in lanes)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float free = 0f, open = 0f;
                float2? first = null;
                int start = 0;
                for (int i = 0; i < lane.path.Length; i++)
                {
                    if (i + 1 < lane.path.Length)
                    {
                        float2 along = lane.path[i + 1] - lane.path[i];
                        float2 edge = (lane.path[i] + lane.path[i + 1]) * 0.5f + math.normalizesafe(new float2(along.y, -along.x)) * lane.halfWidth * side;
                        if (!lanes.Exists(other => Distance(other.path, edge) < other.halfWidth - 0.15f))
                        {
                            if (free == 0f) start = i;
                            free += math.length(along);
                            if (marking.Strokes.Exists(stroke => Distance(stroke.path, edge) < kPaintReachM + (stroke.style == MarkingStyle.DashedShort ? 0.4f : 0f))) continue;
                            open += math.length(along);
                            first ??= edge;
                            continue;
                        }
                    }
                    // The rules leave out a short piece with traffic at both ends.
                    bool isLoose = start > 0 && i + 1 < lane.path.Length && free < kLoosePieceM;
                    if (!isLoose)
                    {
                        length += open;
                        where ??= first;
                    }
                    free = open = 0f;
                    first = null;
                }
            }
        }
        if (length >= 2f) marking.Findings.Add(new Finding("edge without a line, m", length, where));
    }

    private static IEnumerable<float2> Resample(List<float2> path, float step)
    {
        float left = step * 0.5f;
        for (int i = 0; i + 1 < path.Count; i++)
        {
            float length = math.distance(path[i], path[i + 1]);
            for (; left < length; left += step) yield return math.lerp(path[i], path[i + 1], left / length);
            left -= length;
        }
    }

    private static float Distance(IReadOnlyList<float2> path, float2 point)
    {
        float best = float.MaxValue;
        for (int i = 0; i + 1 < path.Count; i++)
        {
            float2 a = path[i], b = path[i + 1];
            float along = math.saturate(math.dot(point - a, b - a) / math.max(1e-6f, math.lengthsq(b - a)));
            best = math.min(best, math.distancesq(point, math.lerp(a, b, along)));
        }
        return math.sqrt(best);
    }
}
