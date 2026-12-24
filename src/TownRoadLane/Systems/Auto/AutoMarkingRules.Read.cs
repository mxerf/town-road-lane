using System.Collections.Generic;
using System.Linq;
using Colossal.Mathematics;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TownRoadLane.Geometry;

namespace TownRoadLane.Systems.Auto
{
    // Rules of the automatic marking: what the lanes of the game mean for a junction.
    internal static partial class AutoMarkingRules
    {
        public static Junction Read(List<MarkingEndpoint> dots, List<GameLane> gameLanes)
        {
            const CarLaneFlags kSkipped = CarLaneFlags.Forbidden | CarLaneFlags.UTurnLeft | CarLaneFlags.UTurnRight;
            var junction = new Junction { dots = dots };
            foreach (GameLane gameLane in gameLanes)
            {
                CarLaneFlags flags = gameLane.flags;
                if ((flags & kSkipped) != 0) continue;

                Bezier4x3 curve = gameLane.curve;
                junction.traffic.Add(curve);
                if (!TryFindSlot(dots, curve.a.xz, intoNode: true, out MarkingEndpoint fromLeft, out MarkingEndpoint fromRight)) continue;
                if (!TryFindSlot(dots, curve.d.xz, intoNode: false, out MarkingEndpoint toLeft, out MarkingEndpoint toRight)) continue;
                if (fromLeft.edge == toLeft.edge) continue;
                float2 heading = -fromLeft.tangent;
                float straightness = math.dot(heading, toLeft.tangent);
                float2[] path = PathOf(curve);
                junction.lanes.Add(new AutoLane
                {
                    fromLeft = fromLeft,
                    fromRight = fromRight,
                    toLeft = toLeft,
                    toRight = toRight,
                    curve = curve,
                    halfWidth = math.distance(fromLeft.position.xz, fromRight.position.xz) * 0.5f,
                    isTurn = straightness < math.cos(kAutoTurnRad),
                    priority = (flags & CarLaneFlags.Stop) != 0 ? -2 : (flags & CarLaneFlags.Yield) != 0 ? -1 : (flags & CarLaneFlags.RightOfWay) != 0 ? 1 : 0,
                    isMerging = (flags & CarLaneFlags.Unsafe) != 0,
                    turnsRight = math.dot(toLeft.tangent, new float2(heading.y, -heading.x)) > 0f,
                    path = path,
                    min = path.Aggregate((a, b) => math.min(a, b)),
                    max = path.Aggregate((a, b) => math.max(a, b)),
                });
            }
            StraightenBend(junction);
            MarkMerging(junction.lanes);
            return junction;
        }

        /// <summary>Where only two roads meet there is no junction: it is one road, and however
        /// sharply it bends, nobody turns off it.</summary>
        private static void StraightenBend(Junction junction)
        {
            if (!IsOneRoad(junction)) return;
            foreach (AutoLane lane in junction.lanes) lane.isTurn = false;
        }

        private static bool IsOneRoad(Junction junction)
        {
            var roads = new HashSet<Entity>();
            foreach (MarkingEndpoint dot in junction.dots) roads.Add(dot.edge);
            return roads.Count == 2;
        }

        /// <summary>The game says itself which lanes are spare, but connections made in Traffic
        /// are all equal. Of the lanes that go straight on from one lane into several, or from
        /// several into one, the one that shifts least goes on and the others are spare.</summary>
        private static void MarkMerging(List<AutoLane> lanes)
        {
            foreach (AutoLane lane in lanes)
            {
                if (lane.isTurn || lane.isMerging) continue;
                float shift = ShiftOf(lane);
                lane.isMerging = lanes.Exists(other => ForksWith(lane, other) && !other.isMerging
                    && (ShiftOf(other) < shift - kAutoSameShiftM || (ShiftOf(other) < shift + kAutoSameShiftM && IsRightOf(lane, other))));
            }
        }

        /// <summary>True when two lanes join the same roads and share a lane on one of them only.
        /// </summary>
        private static bool ForksWith(AutoLane a, AutoLane b)
            => !b.isTurn && a.fromLeft.edge == b.fromLeft.edge && a.toLeft.edge == b.toLeft.edge
                && SameDot(a.fromLeft, b.fromLeft) != SameDot(a.toLeft, b.toLeft);

        /// <summary>How far cars move sideways on the lane.</summary>
        private static float ShiftOf(AutoLane lane)
        {
            float2 from = lane.curve.a.xz, to = lane.curve.d.xz, heading = -lane.fromLeft.tangent;
            float ahead = math.max(0f, math.dot(heading, lane.toLeft.tangent)) * 0.5f * math.distance(from, to);
            return math.distance(from + heading * ahead, to - lane.toLeft.tangent * ahead);
        }

        /// <summary>Measured at both ends, each across its own road: seen from one end of a sharp
        /// bend, the lanes at the other are not beside each other.</summary>
        private static bool IsRightOf(AutoLane lane, AutoLane other)
        {
            float2 inward = -lane.fromLeft.tangent, outward = lane.toLeft.tangent;
            return math.dot(lane.curve.a.xz - other.curve.a.xz, new float2(inward.y, -inward.x))
                + math.dot(lane.curve.d.xz - other.curve.d.xz, new float2(outward.y, -outward.x)) > 0f;
        }

        /// <summary>The two neighbouring dots a lane end lies between. Dot tangents point away
        /// from the node, so traffic entering the node runs against them.</summary>
        private static bool TryFindSlot(List<MarkingEndpoint> dots, float2 laneEnd, bool intoNode, out MarkingEndpoint left, out MarkingEndpoint right)
        {
            left = right = default;
            float best = kAutoSlotToleranceM;
            for (int i = 0; i + 1 < dots.Count; i++)
            {
                MarkingEndpoint a = dots[i], b = dots[i + 1];
                if (a.isRing || b.isRing || a.edge != b.edge) continue;
                if (!IsMainRow(b) || b.gapIndex != a.gapIndex + 1) continue;
                float2 middle = (a.position.xz + b.position.xz) * 0.5f;
                float distance = math.distance(middle, laneEnd);
                if (distance >= best) continue;
                best = distance;
                float2 travel = intoNode ? -a.tangent : a.tangent;
                bool bIsRight = math.dot(b.position.xz - a.position.xz, new float2(travel.y, -travel.x)) > 0f;
                left = bIsRight ? a : b;
                right = bIsRight ? b : a;
            }
            return best < kAutoSlotToleranceM;
        }
    }
}
