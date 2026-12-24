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
    /// game has already built on the node and draws a dashed line between every two neighbouring
    /// lanes that make the same movement: they leave one road side by side and arrive at another
    /// side by side, like a double left turn.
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
            public Bezier4x3 curve;
            public bool isTurn;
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
            List<AutoLane> lanes = ReadAutoLanes(em, node, dots, out int seen);
            var wanted = new List<(MarkingEndpoint from, MarkingEndpoint to)>();
            int crossed = 0;
            for (int a = 0; a < lanes.Count; a++)
            {
                for (int b = 0; b < lanes.Count; b++)
                {
                    // b is the lane directly to the right of a, at both ends.
                    if (a == b || !SameDot(lanes[a].fromRight, lanes[b].fromLeft) || !SameDot(lanes[a].toRight, lanes[b].toLeft)) continue;
                    // A line straight on is only useful where nothing drives across it.
                    if (!lanes[a].isTurn && IsCrossed(lanes, a, b)) { crossed++; continue; }
                    MarkingEndpoint from = lanes[a].fromRight, to = lanes[a].toRight;
                    if (!ContainsPair(wanted, from, to)) wanted.Add((from, to));
                }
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
            log.Info($"auto: node #{node.Index}: {seen} car lane(s), {lanes.Count} matched to dots, {wanted.Count} line(s) to add, {crossed} straight one(s) skipped because traffic crosses them");
            if (wanted.Count == 0) return 0;

            MarkingHistory.Record(em, node, MarkingEditKind.AutoMark);
            if (!em.HasBuffer<MarkingLine>(node)) em.AddBuffer<MarkingLine>(node);
            var lines = em.GetBuffer<MarkingLine>(node);
            foreach ((MarkingEndpoint from, MarkingEndpoint to) in wanted)
            {
                lines.Add(new MarkingLine
                {
                    sourceEdge = from.edge,
                    sourceGapIndex = from.gapIndex,
                    targetEdge = to.edge,
                    targetGapIndex = to.gapIndex,
                    style = (int)MarkingStyle.Dashed,
                    curvature = MarkingCurveBuilder.DefaultPullFactor(from, to),
                });
            }
            em.MarkUpdated(node);
            return wanted.Count;
        }

        private static List<AutoLane> ReadAutoLanes(EntityManager em, Entity node, List<MarkingEndpoint> dots, out int seen)
        {
            const CarLaneFlags kSkipped = CarLaneFlags.Unsafe | CarLaneFlags.Forbidden | CarLaneFlags.UTurnLeft | CarLaneFlags.UTurnRight;
            var result = new List<AutoLane>();
            seen = 0;
            var subLanes = em.GetBuffer<Game.Net.SubLane>(node, isReadOnly: true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                if (!em.HasComponent<Curve>(lane) || !em.HasComponent<CarLane>(lane)) continue;
                // A master lane is the container of a lane group; secondary lanes are markings.
                if (em.HasComponent<MasterLane>(lane) || em.HasComponent<SecondaryLane>(lane)) continue;
                if ((em.GetComponentData<CarLane>(lane).m_Flags & kSkipped) != 0) continue;
                seen++;

                Bezier4x3 curve = em.GetComponentData<Curve>(lane).m_Bezier;
                if (!TryFindSlot(dots, curve.a.xz, intoNode: true, out MarkingEndpoint fromLeft, out MarkingEndpoint fromRight)) continue;
                if (!TryFindSlot(dots, curve.d.xz, intoNode: false, out MarkingEndpoint toLeft, out MarkingEndpoint toRight)) continue;
                if (fromLeft.edge == toLeft.edge) continue;
                float straightness = math.dot(-fromLeft.tangent, toLeft.tangent);
                result.Add(new AutoLane
                {
                    fromLeft = fromLeft, fromRight = fromRight, toLeft = toLeft, toRight = toRight,
                    curve = curve,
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

        /// <summary>True when any other lane crosses the line between lanes a and b.</summary>
        private static bool IsCrossed(List<AutoLane> lanes, int a, int b)
        {
            for (int other = 0; other < lanes.Count; other++)
            {
                if (other == a || other == b) continue;
                for (int i = 0; i < kAutoCrossingSteps; i++)
                {
                    Line2.Segment line = new Line2.Segment(Between(lanes[a], lanes[b], i), Between(lanes[a], lanes[b], i + 1));
                    for (int j = 0; j < kAutoCrossingSteps; j++)
                    {
                        Line2.Segment lane = new Line2.Segment(OnLane(lanes[other], j), OnLane(lanes[other], j + 1));
                        if (MathUtils.Intersect(line, lane, out float2 _)) return true;
                    }
                }
            }
            return false;
        }

        private static float2 OnLane(AutoLane lane, int step)
            => MathUtils.Position(lane.curve, step / (float)kAutoCrossingSteps).xz;

        private static float2 Between(AutoLane a, AutoLane b, int step)
            => (OnLane(a, step) + OnLane(b, step)) * 0.5f;

        private static bool SameDot(MarkingEndpoint a, MarkingEndpoint b)
            => a.edge == b.edge && a.gapIndex == b.gapIndex;

        private static bool ContainsPair(List<(MarkingEndpoint from, MarkingEndpoint to)> pairs, MarkingEndpoint a, MarkingEndpoint b)
        {
            foreach ((MarkingEndpoint from, MarkingEndpoint to) in pairs)
                if ((SameDot(from, a) && SameDot(to, b)) || (SameDot(from, b) && SameDot(to, a))) return true;
            return false;
        }
    }
}
