using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TownRoadLane.Components;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.Topology;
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
    /// What happens where other traffic drives across a line depends on <see cref="AutoLevel"/>.
    /// Pressing the button again on the same node replaces the lines with the next level.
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
        // Detailed level: how finely a line is checked for traffic, and how far inside a lane it
        // has to be. Lines and lanes are different curves, so one along the other's edge can dip
        // into it a little.
        private const int kAutoStretchSteps = 48;
        private const float kAutoInsideLaneM = 0.4f;

        private enum AutoLevel
        {
            // Lines no traffic crosses, and dashed lines between lanes that turn together.
            Simple = 1,
            // Also one dashed line along the inside of every turn that crosses other traffic.
            Guided = 2,
            // Every lane border. Where traffic crosses it, the inside of a turn and the lines
            // between lanes turning together are dashed; any other line has a gap.
            Detailed = 3,
        }

        // What the button added last, so that the next press can replace it. Not saved.
        private Entity _autoNode;
        private AutoLevel _autoLevel;
        private readonly List<AutoLine> _autoLines = new List<AutoLine>();

        /// <summary>A lane across the node, by the dots on its borders. Left and right are as the
        /// driver sees them.</summary>
        private struct AutoLane
        {
            public MarkingEndpoint fromLeft, fromRight, toLeft, toRight;
            public Bezier4x3 curve;
            public float halfWidth;
            public bool isTurn, turnsRight;
        }

        private struct AutoLine
        {
            public MarkingEndpoint from, to;
            public MarkingStyle style;
            public bool splitByTraffic;
            // Drawn dashed where traffic crosses it, instead of leaving a gap.
            public bool dashedInTraffic;
        }

        /// <summary>Marks the selected node, or moves its automatic marking on to the next level.
        /// Returns the number of lines added.</summary>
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
            if (lanes.Count == 0)
            {
                log.Info($"auto: node #{node.Index}: {traffic.Count} car lane(s), none matched to dots");
                return 0;
            }

            MarkingHistory.Record(em, node, MarkingEditKind.AutoMark);
            if (!em.HasBuffer<MarkingLine>(node)) em.AddBuffer<MarkingLine>(node);
            if (!em.HasBuffer<MarkingSegment>(node)) em.AddBuffer<MarkingSegment>(node);

            // Nothing left to replace (undone, reset, another node): start from the first level.
            int removed = RemoveAutoLines(em, node);
            int level = removed > 0 ? (int)_autoLevel % (int)AutoLevel.Detailed + 1 : (int)AutoLevel.Simple;

            var lines = em.GetBuffer<MarkingLine>(node);
            List<AutoLine> wanted = CollectAutoLines(dots, lanes, traffic, lines, (AutoLevel)level);
            while (wanted.Count == 0 && level < (int)AutoLevel.Detailed)
            {
                level++;
                wanted = CollectAutoLines(dots, lanes, traffic, lines, (AutoLevel)level);
            }

            var segments = em.GetBuffer<MarkingSegment>(node);
            foreach (AutoLine line in wanted)
            {
                float curvature = MarkingCurveBuilder.DefaultPullFactor(line.from, line.to);
                lines.Add(new MarkingLine
                {
                    sourceEdge = line.from.edge,
                    sourceGapIndex = line.from.gapIndex,
                    targetEdge = line.to.edge,
                    targetGapIndex = line.to.gapIndex,
                    style = (int)line.style,
                    curvature = curvature,
                });
                if (line.splitByTraffic)
                    AddStretches(segments, lines.Length - 1, line, MarkingCurveBuilder.Build(dots, line.from, line.to, curvature), lanes);
            }
            _autoNode = node;
            _autoLevel = (AutoLevel)level;
            _autoLines.Clear();
            _autoLines.AddRange(wanted);
            em.MarkUpdated(node);

            // Info: in-game tests are read from this line.
            log.Info($"auto: node #{node.Index}: level {_autoLevel}, {traffic.Count} car lane(s), {lanes.Count} matched to dots, {removed} line(s) replaced, {wanted.Count} added");
            return wanted.Count;
        }

        /// <summary>Removes the lines the last press added to this node, as far as they are still
        /// there.</summary>
        private int RemoveAutoLines(EntityManager em, Entity node)
        {
            if (_autoNode != node) return 0;
            int removed = 0;
            var lines = em.GetBuffer<MarkingLine>(node);
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                bool ours = false;
                foreach (AutoLine line in _autoLines) ours |= LineStartsAt(lines[i], line.from) && LineEndsAt(lines[i], line.to);
                if (!ours) continue;
                lines.RemoveAt(i);
                MarkingTopologySystem.OnLineRemoved(em, node, i);
                removed++;
            }
            return removed;
        }

        private static List<AutoLine> CollectAutoLines(List<MarkingEndpoint> dots, List<AutoLane> lanes, List<Bezier4x3> traffic,
            DynamicBuffer<MarkingLine> existing, AutoLevel level)
        {
            var wanted = new List<AutoLine>();
            foreach (AutoLane lane in lanes)
            {
                AddBorder(wanted, lanes, traffic, dots, lane, rightBorder: false, level);
                AddBorder(wanted, lanes, traffic, dots, lane, rightBorder: true, level);
            }
            for (int i = wanted.Count - 1; i >= 0; i--)
                if (LineExists(existing, wanted[i].from, wanted[i].to)) wanted.RemoveAt(i);
            int room = math.max(0, kMaxLinesPerNode - existing.Length);
            if (wanted.Count > room) wanted.RemoveRange(room, wanted.Count - room);
            return wanted;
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
                float2 heading = -fromLeft.tangent;
                float straightness = math.dot(heading, toLeft.tangent);
                result.Add(new AutoLane
                {
                    fromLeft = fromLeft, fromRight = fromRight, toLeft = toLeft, toRight = toRight,
                    curve = curve,
                    halfWidth = math.distance(fromLeft.position.xz, fromRight.position.xz) * 0.5f,
                    isTurn = straightness < math.cos(kAutoTurnRad),
                    turnsRight = math.dot(toLeft.tangent, new float2(heading.y, -heading.x)) > 0f,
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

        /// <summary>Adds the line along one border of a lane, unless it is already there or the
        /// level leaves it out because traffic crosses it.</summary>
        private static void AddBorder(List<AutoLine> wanted, List<AutoLane> lanes, List<Bezier4x3> traffic, List<MarkingEndpoint> dots,
            AutoLane lane, bool rightBorder, AutoLevel level)
        {
            MarkingEndpoint from = rightBorder ? lane.fromRight : lane.fromLeft;
            MarkingEndpoint to = rightBorder ? lane.toRight : lane.toLeft;
            if (ContainsPair(wanted, from, to)) return;
            bool laneOnRight = false, laneOnLeft = false, opposite = false;
            foreach (AutoLane other in lanes)
            {
                // The lane itself is one of the two sides. Sides are tracked rather than counted:
                // two lanes on top of each other (bus and car) are not neighbours.
                laneOnRight |= SameDot(other.fromLeft, from) && SameDot(other.toLeft, to);
                laneOnLeft |= SameDot(other.fromRight, from) && SameDot(other.toRight, to);
                opposite |= (SameDot(other.fromLeft, to) && SameDot(other.toLeft, from)) || (SameDot(other.fromRight, to) && SameDot(other.toRight, from));
            }
            bool divider = laneOnRight && laneOnLeft && !opposite;
            // One dashed edge is enough to lead through a turn; with both, the left turns of a
            // junction fill its middle with crosses.
            bool insideOfTurn = lane.isTurn && rightBorder == lane.turnsRight;
            var line = new AutoLine
            {
                from = from,
                to = to,
                style = opposite ? MarkingStyle.DoubleSolid : divider ? MarkingStyle.Dashed : MarkingStyle.Solid,
                dashedInTraffic = insideOfTurn || (divider && lane.isTurn),
                splitByTraffic = level == AutoLevel.Detailed,
            };
            if (level != AutoLevel.Detailed && !(divider && lane.isTurn)
                && IsCrossed(MarkingCurveBuilder.Build(dots, from, to, MarkingCurveBuilder.DefaultPullFactor(from, to)), traffic))
            {
                if (level != AutoLevel.Guided || !insideOfTurn) return;
                line.style = MarkingStyle.DashedDense;
            }
            wanted.Add(line);
        }

        /// <summary>Splits a new line into stretches with and without traffic across it.
        /// MarkingTopologySystem then cuts the line where other lines cross it, and each piece
        /// takes over the look of the stretch its middle falls in.</summary>
        private static void AddStretches(DynamicBuffer<MarkingSegment> segments, int lineIndex, AutoLine line, Bezier4x3 curve, List<AutoLane> lanes)
        {
            float start = 0f;
            bool current = IsInsideLane(curve, 0.5f / kAutoStretchSteps, line, lanes);
            for (int i = 1; i <= kAutoStretchSteps; i++)
            {
                bool last = i == kAutoStretchSteps;
                bool next = !last && IsInsideLane(curve, (i + 0.5f) / kAutoStretchSteps, line, lanes);
                if (!last && next == current) continue;
                float end = i / (float)kAutoStretchSteps;
                segments.Add(new MarkingSegment
                {
                    lineIndex = lineIndex,
                    tStart = start,
                    tEnd = end,
                    visible = !current || line.dashedInTraffic,
                    // Short dashes: other lines cut the crossed part into pieces of a few metres.
                    style = (int)(current ? MarkingStyle.DashedDense : line.style),
                });
                start = end;
                current = next;
            }
        }

        /// <summary>True when the point of the line is on the roadway of a lane the line is not a
        /// border of.</summary>
        private static bool IsInsideLane(Bezier4x3 curve, float t, AutoLine line, List<AutoLane> lanes)
        {
            float2 point = MathUtils.Position(curve, t).xz;
            foreach (AutoLane lane in lanes)
            {
                if (IsBorder(lane.fromLeft, lane.toLeft, line) || IsBorder(lane.fromRight, lane.toRight, line)) continue;
                float reach = lane.halfWidth - kAutoInsideLaneM;
                for (int j = 0; j < kAutoCrossingSteps; j++)
                {
                    float2 a = PointAt(lane.curve, j), b = PointAt(lane.curve, j + 1);
                    float along = math.saturate(math.dot(point - a, b - a) / math.max(1e-6f, math.lengthsq(b - a)));
                    if (math.distancesq(point, math.lerp(a, b, along)) < reach * reach) return true;
                }
            }
            return false;
        }

        private static bool IsBorder(MarkingEndpoint from, MarkingEndpoint to, AutoLine line)
            => (SameDot(from, line.from) && SameDot(to, line.to)) || (SameDot(from, line.to) && SameDot(to, line.from));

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
