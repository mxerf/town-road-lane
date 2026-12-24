using System.Collections.Generic;
using Colossal.Logging;
using Colossal.Mathematics;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TownRoadLane.Components;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.Tool;
using TownRoadLane.Utilities;

namespace TownRoadLane.Systems.Auto
{
    /// <summary>
    /// Automatic marking of an ordinary junction. Reads the lanes the game has already built on
    /// the node and marks the borders of each lane:
    ///  - dashed between neighbouring lanes that make the same movement: they leave one road side
    ///    by side and arrive at another side by side, like a double left turn;
    ///  - double solid between opposite directions;
    ///  - solid along the outer edge of a movement.
    /// What happens where other traffic drives across a line depends on the
    /// <see cref="AutoMarkingLevel"/>.
    ///
    /// Lane connections edited with the Traffic mod need no special case: it replaces the node's
    /// lanes with its own of the same kind, so the lanes read here already follow its settings.
    ///
    /// The result is ordinary <see cref="MarkingLine"/>s and areas between ordinary dots. What
    /// was drawn is remembered on the node (<see cref="AutoMarking"/>), so that it can be replaced
    /// later; lines and areas of the user are kept.
    /// </summary>
    internal static partial class AutoMarker
    {
        private static readonly ILog log = Mod.log;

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
        private const int kAutoStretchSteps = 120;
        private const float kAutoInsideLaneM = 0.2f;
        // Stretches shorter than this are not drawn separately.
        private const float kAutoMinStretchM = 0.8f;
        // AutoMarking.lanesHash of a node whose marking was taken off for want of lanes.
        private const int kNothingDrawn = 0;
        // Positions are compared in steps of 10 cm.
        private const float kAutoHashStepsPerM = 10f;

        /// <summary>A lane across the node, by the dots on its borders. Left and right are as the
        /// driver sees them.</summary>
        private struct AutoLane
        {
            public MarkingEndpoint fromLeft, fromRight, toLeft, toRight;
            public Bezier4x3 curve;
            public float halfWidth;
            public bool isTurn, turnsRight;
            // The spare lane where one side has more lanes than the other: cars squeeze into their
            // neighbour's lane there. It gets no borders of its own.
            public bool isMerging;
            // Right of way the game gives the lane: 1 main road, 0 equal roads, -1 yield, -2 stop.
            // The Traffic mod's priority signs set the same lane flags.
            public int priority;
        }

        private struct AutoLine
        {
            public MarkingEndpoint from, to;
            public MarkingStyle style;
            public bool splitByTraffic;
            // Drawn dashed where traffic crosses it, instead of leaving a gap.
            public bool dashedInTraffic;
            public bool isTurn;
            public int priority;
            // Between lanes going straight on: turning traffic does not interrupt it.
            public bool isStraightDivider;
            // Set where the usual shape of a new line does not fit.
            public float? curvature;
        }

        /// <summary>Marks the node at the given level, replacing its earlier automatic marking
        /// together with what the user changed in it.</summary>
        public static void Draw(EntityManager em, Entity node, AutoMarkingLevel level)
        {
            if (TryReadNode(em, node, out List<MarkingEndpoint> dots, out List<AutoLane> lanes, out List<Bezier4x3> traffic))
                Draw(em, node, level, dots, lanes, traffic);
        }

        /// <summary>Takes the automatic marking off the node.</summary>
        public static void Remove(EntityManager em, Entity node)
        {
            if (!em.HasComponent<AutoMarking>(node)) return;
            Erase(em, node);
            Forget(em, node);
        }

        private static void Erase(EntityManager em, Entity node)
        {
            RemoveOwnAreas(em, node);
            List<HeldCorner> held = HoldCorners(em, node);
            RemoveOwnLines(em, node);
            RestoreCorners(em, node, held);
            EmptyBuffer<AutoMarkingLine>(em, node);
            EmptyBuffer<AutoMarkingCut>(em, node);
            EmptyBuffer<AutoMarkingArea>(em, node);
            em.MarkUpdated(node);
        }

        /// <summary>Whether the node can be marked automatically at all.</summary>
        public static bool Supports(EntityManager em, Entity node)
            => node != Entity.Null && em.HasBuffer<Game.Net.SubLane>(node) && !em.HasComponent<Game.Net.Roundabout>(node);

        /// <summary>Draws the marking again if the lanes are no longer the ones it was drawn for.
        /// Leaves it alone when the user has changed it or has turned the redraw off. Returns
        /// whether the lines of the node were replaced.</summary>
        public static bool Redraw(EntityManager em, Entity node)
        {
            var marking = em.GetComponentData<AutoMarking>(node);
            if (!marking.keepUpdated || marking.edited) return false;
            if (!TryReadNode(em, node, out List<MarkingEndpoint> dots, out List<AutoLane> lanes, out List<Bezier4x3> traffic))
            {
                // A roundabout now, or no lanes left. The choice stays with the node, so the
                // marking comes back when there are lanes again.
                if (marking.lanesHash == kNothingDrawn) return false;
                Erase(em, node);
                marking.lanesHash = kNothingDrawn;
                em.SetComponentData(node, marking);
                log.Info($"auto: node #{node.Index}: nothing to mark any more");
                return true;
            }
            if (HashLanes(dots, lanes, traffic) == marking.lanesHash && OwnLinesHaveDots(em, node, dots)) return false;
            log.Info($"auto: node #{node.Index}: lanes changed, redrawing");
            Draw(em, node, marking.level, dots, lanes, traffic);
            return true;
        }

        /// <summary>False when a line starts or ends at a road that has been replaced: the new one
        /// can have exactly the same lanes in the same place.</summary>
        private static bool OwnLinesHaveDots(EntityManager em, Entity node, List<MarkingEndpoint> dots)
        {
            if (!em.HasBuffer<AutoMarkingLine>(node)) return true;
            var own = em.GetBuffer<AutoMarkingLine>(node, isReadOnly: true);
            for (int i = 0; i < own.Length; i++)
            {
                AutoMarkingLine line = own[i];
                if (line.sourceEdge == Entity.Null) continue;
                if (!dots.Exists(dot => dot.edge == line.sourceEdge && dot.gapIndex == line.sourceGapIndex)
                    || !dots.Exists(dot => dot.edge == line.targetEdge && dot.gapIndex == line.targetGapIndex)) return false;
            }
            return true;
        }

        private static bool TryReadNode(EntityManager em, Entity node, out List<MarkingEndpoint> dots, out List<AutoLane> lanes, out List<Bezier4x3> traffic)
        {
            dots = null;
            lanes = null;
            traffic = null;
            if (!Supports(em, node)) return false;
            dots = MarkingEndpointExtractor.Extract(em, node, log: false);
            lanes = ReadAutoLanes(em, node, dots, out traffic);
            if (lanes.Count > 0) return true;
            log.Info($"auto: node #{node.Index}: {traffic.Count} car lane(s), none matched to dots");
            return false;
        }

        private static void Draw(EntityManager em, Entity node, AutoMarkingLevel level,
            List<MarkingEndpoint> dots, List<AutoLane> lanes, List<Bezier4x3> traffic)
        {
            if (!em.HasBuffer<MarkingLine>(node)) em.AddBuffer<MarkingLine>(node);
            if (!em.HasBuffer<MarkingSegment>(node)) em.AddBuffer<MarkingSegment>(node);
            RemoveOwnAreas(em, node);
            List<HeldCorner> held = HoldCorners(em, node);
            int removed = RemoveOwnLines(em, node);

            var lines = em.GetBuffer<MarkingLine>(node);
            int firstLine = lines.Length;
            List<AutoLine> wanted = CollectAutoLines(dots, lanes.FindAll(lane => !lane.isMerging), traffic, lines, level);
            var segments = em.GetBuffer<MarkingSegment>(node);
            foreach (AutoLine line in wanted)
            {
                MarkingLine added = ToMarkingLine(line);
                lines.Add(added);
                if (line.splitByTraffic)
                    AddStretches(segments, lines.Length - 1, line, MarkingCurveBuilder.Build(dots, line.from, line.to, added.curvature), lanes);
            }
            var islands = new List<int>();
            if (level == AutoMarkingLevel.Islands) AddIslands(em, node, dots, lanes, traffic, wanted, islands);
            RestoreCorners(em, node, held);
            Remember(em, node, level, firstLine, wanted, islands, HashLanes(dots, lanes, traffic));
            em.MarkUpdated(node);

            int main = 0, yielding = 0;
            foreach (AutoLane lane in lanes)
            {
                if (lane.priority > 0) main++;
                if (lane.priority < 0) yielding++;
            }
            // Info: in-game tests are read from this line.
            log.Info($"auto: node #{node.Index}: level {level}, {traffic.Count} car lane(s), {lanes.Count} matched to dots ({main} main, {yielding} yielding), {removed} line(s) replaced, {wanted.Count} added, {islands.Count} island(s)");
        }

        /// <summary><paramref name="lines"/> are the node's lines from <paramref name="firstLine"/>
        /// on.</summary>
        private static void Remember(EntityManager em, Entity node, AutoMarkingLevel level, int firstLine, List<AutoLine> lines, List<int> islands, int lanesHash)
        {
            bool known = em.HasComponent<AutoMarking>(node);
            AutoMarking marking = known ? em.GetComponentData<AutoMarking>(node) : new AutoMarking { keepUpdated = true };
            marking.level = level;
            marking.edited = false;
            marking.lanesHash = lanesHash;
            if (known) em.SetComponentData(node, marking);
            else em.AddComponentData(node, marking);

            EmptyBuffer<AutoMarkingCut>(em, node);
            var ownLines = EmptyBuffer<AutoMarkingLine>(em, node);
            foreach (AutoLine line in lines) ownLines.Add(new AutoMarkingLine(ToMarkingLine(line), isCut: false));
            // A line has segments at this point only if the marking has cut it.
            var cuts = em.GetBuffer<AutoMarkingCut>(node);
            var segments = em.GetBuffer<MarkingSegment>(node, isReadOnly: true);
            for (int i = 0; i < segments.Length; i++)
            {
                int index = segments[i].lineIndex - firstLine;
                if (index < 0 || index >= ownLines.Length) continue;
                ownLines.ElementAt(index).isCut = true;
                if (segments[i].tStart > 0f) cuts.Add(new AutoMarkingCut { line = index, t = segments[i].tStart });
            }
            var ownAreas = EmptyBuffer<AutoMarkingArea>(em, node);
            foreach (int hash in islands) ownAreas.Add(new AutoMarkingArea { cornersHash = hash });
        }

        private static DynamicBuffer<T> EmptyBuffer<T>(EntityManager em, Entity node) where T : unmanaged, IBufferElementData
        {
            var buffer = em.HasBuffer<T>(node) ? em.GetBuffer<T>(node) : em.AddBuffer<T>(node);
            buffer.Clear();
            return buffer;
        }

        /// <summary>Fingerprint of everything the marking depends on, including the numbers of the
        /// dots: turning a road around changes nothing else. The order of the lanes and the
        /// entities behind them do not count, and positions are rounded: a rebuild that
        /// changes nothing, or a load, must give the same value.</summary>
        private static int HashLanes(List<MarkingEndpoint> dots, List<AutoLane> lanes, List<Bezier4x3> traffic)
        {
            ulong sum = 0;
            foreach (MarkingEndpoint dot in dots) sum += HashOf(1, dot.gapIndex, dot.position);
            foreach (AutoLane lane in lanes)
                sum += HashOf(2, lane.priority, lane.fromLeft.position, lane.fromRight.position, lane.toLeft.position, lane.toRight.position);
            foreach (Bezier4x3 lane in traffic) sum += HashOf(3, 0, lane.a, lane.d);
            return (int)(sum ^ (sum >> 32));
        }

        private static ulong HashOf(int kind, int value, params float3[] points)
        {
            var h = Fnv1a.Create();
            h.Add(kind);
            h.Add(value);
            foreach (float3 point in points)
            {
                var rounded = (int2)math.round(point.xz * kAutoHashStepsPerM);
                h.Add(rounded.x);
                h.Add(rounded.y);
            }
            return h.Value;
        }

        private static MarkingLine ToMarkingLine(AutoLine line)
            => new MarkingLine
            {
                sourceEdge = line.from.edge,
                sourceGapIndex = line.from.gapIndex,
                targetEdge = line.to.edge,
                targetGapIndex = line.to.gapIndex,
                style = (int)line.style,
                curvature = line.curvature ?? MarkingCurveBuilder.DefaultPullFactor(line.from, line.to),
            };

        private static List<AutoLine> CollectAutoLines(List<MarkingEndpoint> dots, List<AutoLane> lanes, List<Bezier4x3> traffic,
            DynamicBuffer<MarkingLine> existing, AutoMarkingLevel level)
        {
            var wanted = new List<AutoLine>();
            foreach (AutoLane lane in lanes)
            {
                AddBorder(wanted, lanes, traffic, dots, lane, rightBorder: false, level);
                AddBorder(wanted, lanes, traffic, dots, lane, rightBorder: true, level);
            }
            for (int i = wanted.Count - 1; i >= 0; i--)
                if (MarkingNodeToolSystem.LineExists(existing, wanted[i].from, wanted[i].to)) wanted.RemoveAt(i);
            int room = math.max(0, MarkingNodeToolSystem.kMaxLinesPerNode - existing.Length);
            if (wanted.Count > room)
            {
                log.Warn($"auto: {wanted.Count} lines needed, room for {room}: some are left out");
                wanted.RemoveRange(room, wanted.Count - room);
            }
            return wanted;
        }

        private static List<AutoLane> ReadAutoLanes(EntityManager em, Entity node, List<MarkingEndpoint> dots, out List<Bezier4x3> traffic)
        {
            const CarLaneFlags kSkipped = CarLaneFlags.Forbidden | CarLaneFlags.UTurnLeft | CarLaneFlags.UTurnRight;
            var result = new List<AutoLane>();
            traffic = new List<Bezier4x3>();
            var subLanes = em.GetBuffer<Game.Net.SubLane>(node, isReadOnly: true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                if (!em.HasComponent<Curve>(lane) || !em.HasComponent<CarLane>(lane)) continue;
                // A master lane is the container of a lane group; secondary lanes are markings.
                if (em.HasComponent<MasterLane>(lane) || em.HasComponent<SecondaryLane>(lane)) continue;
                CarLaneFlags flags = em.GetComponentData<CarLane>(lane).m_Flags;
                if ((flags & kSkipped) != 0) continue;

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
                    priority = (flags & CarLaneFlags.Stop) != 0 ? -2 : (flags & CarLaneFlags.Yield) != 0 ? -1 : (flags & CarLaneFlags.RightOfWay) != 0 ? 1 : 0,
                    isMerging = (flags & CarLaneFlags.Unsafe) != 0,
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
            AutoLane lane, bool rightBorder, AutoMarkingLevel level)
        {
            MarkingEndpoint from = rightBorder ? lane.fromRight : lane.fromLeft;
            MarkingEndpoint to = rightBorder ? lane.toRight : lane.toLeft;
            if (ContainsPair(wanted, from, to)) return;
            bool laneOnRight = false, laneOnLeft = false, opposite = false;
            int priority = lane.priority;
            foreach (AutoLane other in lanes)
            {
                // The lane itself is one of the two sides. Sides are tracked rather than counted:
                // two lanes on top of each other (bus and car) are not neighbours.
                bool onRight = SameDot(other.fromLeft, from) && SameDot(other.toLeft, to);
                bool onLeft = SameDot(other.fromRight, from) && SameDot(other.toRight, to);
                laneOnRight |= onRight;
                laneOnLeft |= onLeft;
                // The game can mark the two lanes differently; the line goes with the higher one.
                if (onRight || onLeft) priority = math.max(priority, other.priority);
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
                style = opposite ? CentreLineStyle(lanes, from.edge, to.edge) : divider ? MarkingStyle.Dashed : MarkingStyle.Solid,
                isTurn = lane.isTurn,
                priority = priority,
                dashedInTraffic = insideOfTurn || (divider && lane.isTurn),
                splitByTraffic = level >= AutoMarkingLevel.Detailed,
                isStraightDivider = divider && !lane.isTurn,
            };
            // Lanes that turn together are kept apart by a solid line; it becomes dashed only
            // where the turn leaves or joins other traffic.
            if (level >= AutoMarkingLevel.Detailed && divider && lane.isTurn) line.style = MarkingStyle.Solid;
            if (level < AutoMarkingLevel.Detailed && !(divider && lane.isTurn)
                && IsCrossed(MarkingCurveBuilder.Build(dots, from, to, MarkingCurveBuilder.DefaultPullFactor(from, to)), traffic))
            {
                if (level != AutoMarkingLevel.Guided || !insideOfTurn) return;
                line.style = MarkingStyle.DashedShort;
            }
            wanted.Add(line);
        }

        /// <summary>Splits a new line into stretches with and without traffic across it. Each
        /// stretch becomes one segment, so a dashed one keeps its rhythm from end to end.</summary>
        private static void AddStretches(DynamicBuffer<MarkingSegment> segments, int lineIndex, AutoLine line, Bezier4x3 curve, List<AutoLane> lanes)
        {
            if (line.isStraightDivider && !IsCutByStraightTraffic(curve, line, lanes))
            {
                segments.Add(new MarkingSegment { lineIndex = lineIndex, tStart = 0f, tEnd = 1f, visible = true, style = (int)line.style });
                return;
            }

            // Where the stretches start, and whether there is traffic on them; they alternate.
            var starts = new List<float> { 0f };
            bool[] crossedSteps = FindCrossedSteps(curve, line, lanes);
            bool firstCrossed = crossedSteps[0];
            bool current = firstCrossed;
            for (int i = 1; i < kAutoStretchSteps; i++)
            {
                bool next = crossedSteps[i];
                if (next == current) continue;
                starts.Add(i / (float)kAutoStretchSteps);
                current = next;
            }
            starts.Add(1f);

            // A scrap in the middle joins the stretches on both sides of it, which look the same.
            for (int i = 1; i + 2 < starts.Count; i++)
            {
                if (LengthBetween(curve, starts[i], starts[i + 1]) >= kAutoMinStretchM) continue;
                starts.RemoveRange(i, 2);
                i = 0;
            }
            // A scrap at an end takes the look of its only neighbour.
            if (starts.Count > 2 && LengthBetween(curve, starts[0], starts[1]) < kAutoMinStretchM)
            {
                starts.RemoveAt(1);
                firstCrossed = !firstCrossed;
            }
            if (starts.Count > 2 && LengthBetween(curve, starts[starts.Count - 2], 1f) < kAutoMinStretchM) starts.RemoveAt(starts.Count - 2);

            for (int i = 0; i + 1 < starts.Count; i++)
            {
                bool crossed = firstCrossed ^ (i % 2 == 1);
                float from = starts[i], to = starts[i + 1];
                segments.Add(new MarkingSegment
                {
                    lineIndex = lineIndex,
                    tStart = from,
                    tEnd = to,
                    visible = !crossed || line.dashedInTraffic || HasPriorityAt(curve, (from + to) * 0.5f, line, lanes),
                    style = (int)(crossed ? MarkingStyle.DashedShort : line.style),
                });
            }
        }

        /// <summary>True when a lane going straight on crosses the line without giving way.</summary>
        private static bool IsCutByStraightTraffic(Bezier4x3 curve, AutoLine line, List<AutoLane> lanes)
        {
            foreach (AutoLane lane in lanes)
            {
                if (lane.isTurn || lane.isMerging || lane.priority < line.priority) continue;
                for (int i = 0; i < kAutoStretchSteps; i++)
                    if (IsOnLane(curve, (i + 0.5f) / kAutoStretchSteps, line, lane, kAutoInsideLaneM)) return true;
            }
            return false;
        }

        /// <summary>True when every lane across this point has to give way to the line's lane. On
        /// a main road that includes traffic turning off it: the road's edge runs on past the
        /// side road. Equal roads give no answer, and the line then has a gap.</summary>
        private static bool HasPriorityAt(Bezier4x3 curve, float t, AutoLine line, List<AutoLane> lanes)
        {
            foreach (AutoLane lane in lanes)
            {
                bool givesWay = lane.isMerging || lane.priority < line.priority || (line.priority > 0 && !line.isTurn && lane.isTurn);
                if (!givesWay && IsOnLane(curve, t, line, lane, 0f)) return false;
            }
            return true;
        }

        /// <summary>Double solid, as the game paints wide roads, or dashed where both roads have a
        /// single lane towards the node.</summary>
        private static MarkingStyle CentreLineStyle(List<AutoLane> lanes, Entity edgeA, Entity edgeB)
            => HasOneLaneIn(lanes, edgeA) && HasOneLaneIn(lanes, edgeB) ? MarkingStyle.Dashed : MarkingStyle.DoubleSolid;

        private static bool HasOneLaneIn(List<AutoLane> lanes, Entity edge)
        {
            int gap = -1;
            foreach (AutoLane lane in lanes)
            {
                if (lane.fromLeft.edge != edge) continue;
                if (gap >= 0 && gap != lane.fromLeft.gapIndex) return false;
                gap = lane.fromLeft.gapIndex;
            }
            return true;
        }

        private static float LengthBetween(Bezier4x3 curve, float from, float to)
            => math.distance(MathUtils.Position(curve, from).xz, MathUtils.Position(curve, to).xz);

        /// <summary>Which steps of the line have traffic across them. A lane counts once the line
        /// runs clearly inside it, and then from its very edge: stopping only at the depth that
        /// proves the crossing leaves tails sticking out at the corners of the islands.</summary>
        private static bool[] FindCrossedSteps(Bezier4x3 curve, AutoLine line, List<AutoLane> lanes)
        {
            var crossed = new bool[kAutoStretchSteps];
            var touched = new bool[kAutoStretchSteps];
            for (int i = 0; i < kAutoStretchSteps; i++)
            {
                float t = (i + 0.5f) / kAutoStretchSteps;
                crossed[i] = IsInsideLane(curve, t, line, lanes, kAutoInsideLaneM);
                touched[i] = crossed[i] || IsInsideLane(curve, t, line, lanes, 0f);
            }
            for (int i = 1; i < kAutoStretchSteps; i++) crossed[i] |= touched[i] && crossed[i - 1];
            for (int i = kAutoStretchSteps - 2; i >= 0; i--) crossed[i] |= touched[i] && crossed[i + 1];
            return crossed;
        }

        /// <summary>True when the point of the line is at least <paramref name="depth"/> metres
        /// inside a lane the line is not a border of.</summary>
        private static bool IsInsideLane(Bezier4x3 curve, float t, AutoLine line, List<AutoLane> lanes, float depth)
        {
            foreach (AutoLane lane in lanes)
                if (IsOnLane(curve, t, line, lane, depth)) return true;
            return false;
        }

        private static bool IsOnLane(Bezier4x3 curve, float t, AutoLine line, AutoLane lane, float depth)
        {
            if (IsBorder(lane.fromLeft, lane.toLeft, line) || IsBorder(lane.fromRight, lane.toRight, line)) return false;
            float2 point = MathUtils.Position(curve, t).xz;
            float reach = lane.halfWidth - depth;
            for (int j = 0; j < kAutoCrossingSteps; j++)
            {
                float2 a = PointAt(lane.curve, j), b = PointAt(lane.curve, j + 1);
                float along = math.saturate(math.dot(point - a, b - a) / math.max(1e-6f, math.lengthsq(b - a)));
                if (math.distancesq(point, math.lerp(a, b, along)) < reach * reach) return true;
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
