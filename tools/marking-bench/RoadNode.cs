using Colossal.Mathematics;
using Game.Net;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.Auto;
using Unity.Entities;
using Unity.Mathematics;

namespace MarkingBench;

/// <summary>Builds the dots and lanes of a made-up node the way the game would.</summary>
internal static class RoadNode
{
    // Free space the game leaves between crossing roads. An estimate: compare with exported nodes.
    private const float kCornerMarginM = 2f;
    private const float kLongestReachM = 45f;
    // Roads closer to a straight line than this have no corner between them.
    private const float kStraightRad = 0.1f;
    private const float kDrawnRoadM = 14f;

    public static void Build(Scenario scenario, List<Road> roads, List<(int road, int lane, int toRoad, int toLane)> links, bool leftHand)
    {
        float side = leftHand ? -1f : 1f;
        var inbound = new List<LaneEnd>();
        var outbound = new List<LaneEnd>();
        foreach (Road road in roads)
        {
            float2 direction = road.Direction;
            // To the right of a driver who comes to the node on this road.
            float2 across = new float2(-direction.y, direction.x) * side;
            float2 end = direction * ReachOf(road, roads);
            AddDots(scenario.Dots, road, end, across);
            for (int i = 0; i < road.In; i++) inbound.Add(new LaneEnd(road, i, end + across * road.LaneAt(true, i), -direction));
            for (int i = 0; i < road.Out; i++) outbound.Add(new LaneEnd(road, i, end + across * road.LaneAt(false, i), -direction));
            float2 far = end + direction * kDrawnRoadM;
            scenario.Surface.Add([end - across * road.HalfAsphalt, end + across * road.HalfAsphalt, far + across * road.HalfAsphalt, far - across * road.HalfAsphalt]);
        }

        foreach (Road road in roads)
        {
            List<LaneEnd> sources = inbound.FindAll(lane => lane.Road == road);
            if (sources.Count == 0) continue;
            var own = links.FindAll(link => link.road == road.Index);
            IEnumerable<(LaneEnd from, LaneEnd to, CarLaneFlags flags)> connections = own.Count > 0
                ? own.Select(link => (sources[link.lane], outbound.Find(to => to.Road.Index == link.toRoad && to.Lane == link.toLane)!, default(CarLaneFlags)))
                : LaneConnector.Connect(sources, outbound, inbound, leftHand);
            foreach (var (from, to, flags) in connections)
            {
                scenario.Lanes.Add(new AutoMarkingRules.GameLane
                {
                    curve = NetUtils.FitCurve(Flat(from.Position), Flat(from.Heading), Flat(-to.Heading), Flat(to.Position)),
                    flags = flags | road.Priority,
                });
            }
        }
        // Asphalt between the roads: everything the lanes and the road ends span.
        scenario.Surface.Add(Hull(scenario.Dots.ConvertAll(dot => dot.position.xz)));
    }

    private static float3 Flat(float2 v) => new(v.x, 0f, v.y);

    /// <summary>The borders of the lanes, numbered across the road like the mod does.</summary>
    private static void AddDots(List<MarkingEndpoint> dots, Road road, float2 end, float2 across)
    {
        var borders = new List<float>();
        for (int i = road.Out; i >= 1; i--) borders.Add(road.LaneAt(false, i - 1) - road.LaneWidth * 0.5f);
        float middle = (road.Out - road.In) * road.LaneWidth * 0.5f;
        if (road.Out > 0) borders.Add(middle - road.Median * 0.5f);
        if (road.In > 0 && (road.Median > 0f || road.Out == 0)) borders.Add(middle + road.Median * 0.5f);
        for (int i = 0; i < road.In; i++) borders.Add(road.LaneAt(true, i) + road.LaneWidth * 0.5f);
        for (int i = 0; i < borders.Count; i++)
        {
            dots.Add(new MarkingEndpoint
            {
                edge = new Entity { Index = road.Index + 1, Version = 1 },
                gapIndex = i,
                position = Flat(end + across * borders[i]),
                tangent = road.Direction,
            });
        }
    }

    /// <summary>Distance from the centre of the node to the end of the road. Follows
    /// GeometrySystem.CalculateCornerOffset: where the sides of two roads meet, and for a road
    /// that goes straight on, more the further its lanes have to shift.</summary>
    private static float ReachOf(Road road, List<Road> roads)
    {
        if (road.Reach is float given) return given;
        float reach = 0f;
        foreach (Road other in roads)
        {
            if (other == road) continue;
            float cos = math.dot(road.Direction, other.Direction), angle = math.acos(math.clamp(cos, -1f, 1f));
            if (math.PI - angle < kStraightRad)
            {
                reach = math.max(reach, 3f * math.sqrt(LargestShift(road, other)));
                continue;
            }
            float corner = (other.HalfWidth + road.HalfWidth * cos) / math.sin(angle);
            reach = math.max(reach, corner + kCornerMarginM);
        }
        return math.min(reach, kLongestReachM);
    }

    /// <summary>How far the outer lanes of one direction move across from one road to the
    /// other.</summary>
    private static float LargestShift(Road road, Road other)
    {
        float shift = 0f;
        foreach (bool towards in new[] { true, false })
        {
            int here = towards ? road.In : road.Out, there = towards ? other.Out : other.In;
            if (here == 0 || there == 0) continue;
            shift = math.max(shift, math.abs(road.LaneAt(towards, 0) + other.LaneAt(!towards, 0)));
            shift = math.max(shift, math.abs(road.LaneAt(towards, here - 1) + other.LaneAt(!towards, there - 1)));
            // Half a lane where a single lane meets a group of them.
            if (here == 1 != (there == 1)) shift = math.max(shift, road.LaneWidth * 0.5f);
        }
        return shift;
    }

    /// <summary>Convex outline of the points.</summary>
    public static float2[] Hull(List<float2> points)
    {
        points = [.. points.OrderBy(p => p.x).ThenBy(p => p.y)];
        var hull = new List<float2>();
        for (int pass = 0; pass < 2; pass++)
        {
            int start = hull.Count;
            foreach (float2 p in points)
            {
                while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], p) <= 0f) hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }
            hull.RemoveAt(hull.Count - 1);
            points.Reverse();
        }
        return [.. hull];
    }

    private static float Cross(float2 a, float2 b, float2 c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
}

/// <summary>End of a lane at the node. The heading points into the node also for lanes that leave
/// it, as in the game.</summary>
internal sealed record LaneEnd(Road Road, int Lane, float2 Position, float2 Heading);
