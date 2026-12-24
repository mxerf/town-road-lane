using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TownRoadLane.Components;
using TownRoadLane.Geometry;
using TownRoadLane.Utilities;

namespace TownRoadLane.Systems.Tool
{
    /// <summary>
    /// Automatic guide lines for an ordinary junction (proof of concept). Reads the lanes the
    /// game has already built on the node and marks the borders of each lane:
    ///  - dashed between neighbouring lanes that make the same movement: they leave one road side
    ///    by side and arrive at another side by side, like a double left turn;
    ///  - double solid between opposite directions;
    ///  - solid along the outer edge of a movement.
    /// Only the dashed line of a turn may be crossed by other traffic; any other line that a lane
    /// drives across is left out.
    ///
    /// Lane connections edited with the Traffic mod need no special case: it replaces the node's
    /// lanes with its own of the same kind, so the lanes read here already follow its settings.
    ///
    /// The result is ordinary <see cref="MarkingLine"/>s between ordinary dots, added as one undo
    /// step. Existing lines are kept.
    /// </summary>
    public partial class MarkingNodeToolSystem
    {
        // Gap numbers below this are the main row of dots at the node (see
        // MarkingEndpointExtractor): the borders of the driving lanes.
        private const int kAutoMainGapEnd = 1000;
        // A lane belongs to the pair of dots whose middle is this close to the lane's end.
        private const float kAutoSlotToleranceM = 1.5f;
        // Movements that bend less than this count as going straight on.
        private const float kAutoTurnRad = 30f * math.PI / 180f;
        private const int kAutoCrossingSteps = 12;

        /// <summary>A lane across the node, by the dots on its borders. Left and right are as the
        /// driver sees them.</summary>
        private struct AutoLane
        {
            public MarkingEndpoint fromLeft, fromRight, toLeft, toRight;
            public bool isTurn;
        }

        private struct AutoLine
        {
            public MarkingEndpoint from, to;
            public MarkingStyle style;
        }

        /// <summary>Adds the guide lines to the selected node. Returns the number added.</summary>
        public int AutoMark()
        {
            Entity node = _selectedNode;
            EntityManager em = EntityManager;
            if (node == Entity.Null || !em.Exists(node) || !em.HasBuffer<Game.Net.SubLane>(node)) return 0;
            if (em.HasComponent<Game.Net.Roundabout>(node))
            {
                log.Info($"auto: node #{node.Index} is a roundabout, not supported yet");
                return 0;
            }

            List<MarkingEndpoint> dots = MarkingEndpointExtractor.Extract(em, node, log: false);
            List<AutoLane> lanes = ReadAutoLanes(em, node, dots, out List<Bezier4x3> traffic);
            var wanted = new List<AutoLine>();
            int crossed = 0;
            foreach (AutoLane lane in lanes)
            {
                crossed += AddBorder(wanted, lanes, traffic, dots, lane, lane.fromLeft, lane.toLeft);
                crossed += AddBorder(wanted, lanes, traffic, dots, lane, lane.fromRight, lane.toRight);
            }

            if (em.HasBuffer<MarkingLine>(node))
            {
                var existing = em.GetBuffer<MarkingLine>(node, isReadOnly: true);
                for (int i = wanted.Count - 1; i >= 0; i--)
                    if (LineExists(existing, wanted[i].from, wanted[i].to)) wanted.RemoveAt(i);
                int room = math.max(0, kMaxLinesPerNode - existing.Length);
                if (wanted.Count > room) wanted.RemoveRange(room, wanted.Count - room);
            }
            else if (wanted.Count > kMaxLinesPerNode)
            {
                wanted.RemoveRange(kMaxLinesPerNode, wanted.Count - kMaxLinesPerNode);
            }

            // Info: the first in-game tests are read from this line.
            log.Info($"auto: node #{node.Index}: {traffic.Count} car lane(s), {lanes.Count} matched to dots, {wanted.Count} line(s) to add, {crossed} lane border(s) skipped because traffic crosses them");
            if (wanted.Count == 0) return 0;

            MarkingHistory.Record(em, node, MarkingEditKind.AutoMark);
            if (!em.HasBuffer<MarkingLine>(node)) em.AddBuffer<MarkingLine>(node);
            var lines = em.GetBuffer<MarkingLine>(node);
            foreach (AutoLine line in wanted)
            {
                MarkingEndpoint from = line.from, to = line.to;
                lines.Add(new MarkingLine
                {
                    sourceEdge = from.edge,
                    sourceGapIndex = from.gapIndex,
                    targetEdge = to.edge,
                    targetGapIndex = to.gapIndex,
                    style = (int)line.style,
                    curvature = MarkingCurveBuilder.DefaultPullFactor(from, to),
                });
            }
            em.MarkUpdated(node);
            return wanted.Count;
        }

        private static List<AutoLane> ReadAutoLanes(EntityManager em, Entity node, List<MarkingEndpoint> dots, out List<Bezier4x3> traffic)
        {
            const CarLaneFlags kSkipped = CarLaneFlags.Unsafe | CarLaneFlags.Forbidden | CarLaneFlags.UTurnLeft | CarLaneFlags.UTurnRight;
            var result = new List<AutoLane>();
            traffic = new List<Bezier4x3>();
            var subLanes = em.GetBuffer<Game.Net.SubLane>(node, isReadOnly: true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                if (!em.HasComponent<Curve>(lane) || !em.HasComponent<CarLane>(lane)) continue;
                // A master lane is the container of a lane group; secondary lanes are markings.
                if (em.HasComponent<MasterLane>(lane) || em.HasComponent<SecondaryLane>(lane)) continue;
                if ((em.GetComponentData<CarLane>(lane).m_Flags & kSkipped) != 0) continue;

                Bezier4x3 curve = em.GetComponentData<Curve>(lane).m_Bezier;
                traffic.Add(curve);
                if (!TryFindSlot(dots, curve.a.xz, intoNode: true, out MarkingEndpoint fromLeft, out MarkingEndpoint fromRight)) continue;
                if (!TryFindSlot(dots, curve.d.xz, intoNode: false, out MarkingEndpoint toLeft, out MarkingEndpoint toRight)) continue;
                if (fromLeft.edge == toLeft.edge) continue;
                float straightness = math.dot(-fromLeft.tangent, toLeft.tangent);
                result.Add(new AutoLane
                {
                    fromLeft = fromLeft, fromRight = fromRight, toLeft = toLeft, toRight = toRight,
                    isTurn = straightness < math.cos(kAutoTurnRad),
                });
            }
            return result;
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
                if (b.gapIndex >= kAutoMainGapEnd || b.gapIndex != a.gapIndex + 1) continue;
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

        /// <summary>Adds the line along one border of a lane, unless it is already there or
        /// traffic crosses it. Returns 1 when it was left out because of traffic.</summary>
        private static int AddBorder(List<AutoLine> wanted, List<AutoLane> lanes, List<Bezier4x3> traffic, List<MarkingEndpoint> dots,
            AutoLane lane, MarkingEndpoint from, MarkingEndpoint to)
        {
            if (ContainsPair(wanted, from, to)) return 0;
            bool laneOnRight = false, laneOnLeft = false, opposite = false;
            foreach (AutoLane other in lanes)
            {
                // The lane itself is one of the two sides. Sides are tracked rather than counted:
                // two lanes on top of each other (bus and car) are not neighbours.
                laneOnRight |= SameDot(other.fromLeft, from) && SameDot(other.toLeft, to);
                laneOnLeft |= SameDot(other.fromRight, from) && SameDot(other.toRight, to);
                if ((SameDot(other.fromLeft, to) && SameDot(other.toLeft, from)) || (SameDot(other.fromRight, to) && SameDot(other.toRight, from))) opposite = true;
            }
            bool divider = laneOnRight && laneOnLeft && !opposite;
            if (!(divider && lane.isTurn) && IsCrossed(MarkingCurveBuilder.Build(dots, from, to, MarkingCurveBuilder.DefaultPullFactor(from, to)), traffic)) return 1;
            wanted.Add(new AutoLine
            {
                from = from,
                to = to,
                style = opposite ? MarkingStyle.DoubleSolid : divider ? MarkingStyle.Dashed : MarkingStyle.Solid,
            });
            return 0;
        }

        /// <summary>True when the middle of any lane crosses the line.</summary>
        private static bool IsCrossed(Bezier4x3 line, List<Bezier4x3> traffic)
        {
            foreach (Bezier4x3 lane in traffic)
            {
                for (int i = 0; i < kAutoCrossingSteps; i++)
                {
                    var linePart = new Line2.Segment(PointAt(line, i), PointAt(line, i + 1));
                    for (int j = 0; j < kAutoCrossingSteps; j++)
                    {
                        var lanePart = new Line2.Segment(PointAt(lane, j), PointAt(lane, j + 1));
                        if (MathUtils.Intersect(linePart, lanePart, out float2 _)) return true;
                    }
                }
            }
            return false;
        }

        private static float2 PointAt(Bezier4x3 curve, int step)
            => MathUtils.Position(curve, step / (float)kAutoCrossingSteps).xz;

        private static bool SameDot(MarkingEndpoint a, MarkingEndpoint b)
            => a.edge == b.edge && a.gapIndex == b.gapIndex;

        private static bool ContainsPair(List<AutoLine> lines, MarkingEndpoint a, MarkingEndpoint b)
        {
            foreach (AutoLine line in lines)
                if ((SameDot(line.from, a) && SameDot(line.to, b)) || (SameDot(line.from, b) && SameDot(line.to, a))) return true;
            return false;
        }
    }
}
