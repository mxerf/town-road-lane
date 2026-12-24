using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TownRoadLane.Components;
using TownRoadLane.Geometry;

namespace TownRoadLane.Systems.Auto
{
    /// <summary>
    /// The rules of the automatic marking: which lines and fills a node gets for its lanes.
    ///  - dashed between neighbouring lanes that make the same movement: they leave one road side
    ///    by side and arrive at another side by side, like a double left turn;
    ///  - double solid between opposite directions;
    ///  - solid along the outer edge of a movement.
    /// What happens where other traffic drives across a line depends on the
    /// <see cref="AutoMarkingLevel"/>.
    ///
    /// Nothing here touches the game: dots and lanes go in, a <see cref="Drawing"/> comes out.
    /// The bench in tools/marking-bench runs this very code without the game, so keep it so.
    /// </summary>
    internal static partial class AutoMarkingRules
    {
        // Gap numbers below this are the main row of dots at the node (see
        // MarkingEndpointExtractor): the borders of the driving lanes.
        private const int kAutoMainGapEnd = 1000;
        // A lane belongs to the pair of dots whose middle is this close to the lane's end.
        private const float kAutoSlotToleranceM = 1.5f;
        // Movements that bend less than this count as going straight on.
        private const float kAutoTurnRad = 30f * math.PI / 180f;
        // Lanes whose sideways shift differs less than this shift the same.
        private const float kAutoSameShiftM = 0.1f;
        private const int kAutoCrossingSteps = 12;
        // Detailed level: how finely a line is checked for traffic, and how far inside a lane it
        // has to be. Lines and lanes are different curves, so one along the other's edge can dip
        // into it a little.
        private const int kAutoStretchSteps = 120;
        private const float kAutoInsideLaneM = 0.2f;
        // Stretches shorter than this are not drawn separately.
        private const float kAutoMinStretchM = 0.8f;
        // A piece between two gaps has to be longer than this to mean anything.
        private const float kAutoMinLoosePieceM = 4f;
        // At level Auto: enough to clear the opening of a wide median.
        private const float kAutoMinLoosePieceCalmM = 8f;
        private const float kAutoOnOutlineM = 0.3f;
        /// <summary>A car lane as the game has built it on the node.</summary>
        public struct GameLane
        {
            public Bezier4x3 curve;
            public CarLaneFlags flags;
        }

        /// <summary>A lane across the node, by the dots on its borders. Left and right are as the
        /// driver sees them.</summary>
        public struct AutoLane
        {
            public MarkingEndpoint fromLeft, fromRight, toLeft, toRight;
            public Bezier4x3 curve;
            public float halfWidth;
            public bool isTurn, turnsRight;
            // The spare lane where one side has more lanes than the other: a new lane starts, or
            // one ends and cars squeeze into their neighbour's.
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
            // Only leads cars through a turn; no lane needs it as a border.
            public bool isGuide;
            public bool isTurn;
            public int priority;
            // Between lanes going straight on: turning traffic does not interrupt it.
            public bool isStraightDivider;
            // Set where the usual shape of a new line does not fit.
            public float? curvature;
        }

        /// <summary>What the rules know about a node.</summary>
        public sealed class Junction
        {
            public List<MarkingEndpoint> dots;
            // Lanes that start and end between two dots.
            public readonly List<AutoLane> lanes = new List<AutoLane>();
            // All lanes, also those without dots.
            public readonly List<Bezier4x3> traffic = new List<Bezier4x3>();
        }

        /// <summary>What the rules want on a node.</summary>
        public sealed class Drawing
        {
            // To be added after the lines that are already there.
            public readonly List<MarkingLine> lines = new List<MarkingLine>();
            // Pieces of the new lines that are cut by traffic, in order. A line without any is
            // drawn whole. lineIndex counts the lines that are already there too.
            public readonly List<MarkingSegment> segments = new List<MarkingSegment>();
            public readonly List<MarkingAreaVertex[]> islands = new List<MarkingAreaVertex[]>();
            // Lines there was no room for.
            public int leftOut;
        }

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
            for (int i = 0; i < junction.lanes.Count; i++)
            {
                AutoLane lane = junction.lanes[i];
                lane.isTurn = false;
                junction.lanes[i] = lane;
            }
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
            for (int i = 0; i < lanes.Count; i++)
            {
                AutoLane lane = lanes[i];
                if (lane.isTurn || lane.isMerging) continue;
                float shift = ShiftOf(lane);
                lane.isMerging = lanes.Exists(other => ForksWith(lane, other) && !other.isMerging
                    && (ShiftOf(other) < shift - kAutoSameShiftM || (ShiftOf(other) < shift + kAutoSameShiftM && IsRightOf(lane, other))));
                lanes[i] = lane;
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

        /// <summary>Decides what to draw, next to the <paramref name="existing"/> lines of the
        /// user.</summary>
        public static Drawing Draw(Junction junction, List<MarkingLine> existing, AutoMarkingLevel level, int maxLines)
        {
            List<AutoLine> wanted = CollectLines(junction, existing, level);
            if (level == AutoMarkingLevel.Auto) Lighten(wanted, junction, existing, maxLines);
            Drawing drawing = Draw(wanted, junction, existing, withIslands: level >= AutoMarkingLevel.Islands, maxLines);
            HideLoosePieces(junction, existing, drawing, level == AutoMarkingLevel.Auto ? kAutoMinLoosePieceCalmM : kAutoMinLoosePieceM);
            return drawing;
        }

        private static Drawing Draw(List<AutoLine> wanted, Junction junction, List<MarkingLine> existing, bool withIslands, int maxLines)
        {
            var drawing = new Drawing();
            foreach (AutoLine line in wanted)
            {
                if (existing.Count + drawing.lines.Count >= maxLines)
                {
                    drawing.leftOut++;
                    continue;
                }
                MarkingLine added = ToMarkingLine(line);
                drawing.lines.Add(added);
                if (line.splitByTraffic)
                    AddStretches(drawing.segments, existing.Count + drawing.lines.Count - 1, line,
                        MarkingCurveBuilder.Build(junction.dots, line.from, line.to, added.curvature), junction.lanes);
            }
            if (withIslands) AddIslands(junction, existing, drawing, maxLines);
            return drawing;
        }

        /// <summary>Hides short pieces of a line between two gaps: paint that starts and ends
        /// nowhere. The edge of an island stays.</summary>
        private static void HideLoosePieces(Junction junction, List<MarkingLine> existing, Drawing drawing, float shortestM)
        {
            var lines = new List<MarkingLine>(existing);
            lines.AddRange(drawing.lines);
            List<List<float3>> islands = drawing.islands.ConvertAll(island => AreaOutline.Build(
                Array.ConvertAll(island, corner => corner.refPos), island, junction.dots, lines.ToArray(), float3.zero, detectCurves: false, out _));
            List<MarkingSegment> segments = drawing.segments;
            for (int first = 0; first < segments.Count; first++)
            {
                if (!segments[first].visible || first == 0 || !IsGapOf(first - 1, segments[first].lineIndex)) continue;
                int last = first;
                while (last + 1 < segments.Count && segments[last + 1].visible && segments[last + 1].lineIndex == segments[first].lineIndex) last++;
                if (last + 1 >= segments.Count || !IsGapOf(last + 1, segments[first].lineIndex)) continue;
                if (!MarkingCurveBuilder.TryBuild(junction.dots, lines[segments[first].lineIndex], out Bezier4x3 curve)) continue;
                float from = segments[first].tStart, to = segments[last].tEnd;
                float3 middle = MathUtils.Position(curve, (from + to) * 0.5f);
                if (LengthBetween(curve, from, to) >= shortestM || islands.Exists(island => IsOnOutline(island, middle))) continue;
                for (int i = first; i <= last; i++)
                {
                    MarkingSegment segment = segments[i];
                    segment.visible = false;
                    segments[i] = segment;
                }
            }

            bool IsGapOf(int index, int line) => segments[index].lineIndex == line && !segments[index].visible;
        }

        private static bool IsOnOutline(List<float3> outline, float3 point)
        {
            for (int i = 0; i < outline.Count; i++)
                if (MathUtils.Distance(new Line2.Segment(outline[i].xz, outline[(i + 1) % outline.Count].xz), point.xz, out _) < kAutoOnOutlineM) return true;
            return false;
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

        private static List<AutoLine> CollectLines(Junction junction, List<MarkingLine> existing, AutoMarkingLevel level)
        {
            var wanted = new List<AutoLine>();
            List<AutoLane> lanes = junction.lanes.FindAll(lane => !lane.isMerging);
            List<Bezier4x3> traffic = junction.traffic.FindAll(curve => !junction.lanes.Exists(lane => lane.isMerging && lane.isTurn && lane.curve.Equals(curve)));
            foreach (AutoLane lane in lanes)
            {
                AddBorder(wanted, junction.lanes, traffic, junction.dots, lane, rightBorder: false, level);
                AddBorder(wanted, junction.lanes, traffic, junction.dots, lane, rightBorder: true, level);
            }
            // Where a lane starts or ends, the edge of the road goes round it. Its border with the
            // lane beside it is drawn above, and is dashed because cars cross it.
            foreach (AutoLane lane in junction.lanes)
            {
                if (!lane.isMerging || lane.isTurn) continue;
                int beside = lanes.FindIndex(other => ForksWith(lane, other));
                if (beside >= 0) AddBorder(wanted, junction.lanes, traffic, junction.dots, lane, IsRightOf(lane, lanes[beside]), level);
            }
            wanted.RemoveAll(line => IsDrawn(existing, line.from, line.to));
            return wanted;
        }

        /// <summary>True when one of the lines joins these two dots.</summary>
        private static bool IsDrawn(List<MarkingLine> lines, MarkingEndpoint a, MarkingEndpoint b)
        {
            foreach (MarkingLine line in lines)
                if ((StartsAt(line, a) && EndsAt(line, b)) || (StartsAt(line, b) && EndsAt(line, a))) return true;
            return false;
        }

        private static bool StartsAt(MarkingLine line, MarkingEndpoint dot) => line.sourceEdge == dot.edge && line.sourceGapIndex == dot.gapIndex;

        private static bool EndsAt(MarkingLine line, MarkingEndpoint dot) => line.targetEdge == dot.edge && line.targetGapIndex == dot.gapIndex;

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
        private static void AddBorder(List<AutoLine> wanted, List<AutoLane> allLanes, List<Bezier4x3> traffic, List<MarkingEndpoint> dots,
            AutoLane lane, bool rightBorder, AutoMarkingLevel level)
        {
            MarkingEndpoint from = rightBorder ? lane.fromRight : lane.fromLeft;
            MarkingEndpoint to = rightBorder ? lane.toRight : lane.toLeft;
            if (ContainsPair(wanted, from, to)) return;
            // Everything about the line comes from all the lanes it borders, not from the one
            // that is looked at first: their order is up to the game, and the same junction
            // would come out different after it is turned around.
            bool laneOnRight = false, laneOnLeft = false, opposite = false, insideOfTurn = false;
            int priority = lane.priority;
            foreach (AutoLane other in allLanes)
            {
                // Sides are tracked rather than counted: two lanes on top of each other (bus and
                // car) are not neighbours.
                bool leftAlong = SameDot(other.fromLeft, from) && SameDot(other.toLeft, to);
                bool rightAlong = SameDot(other.fromRight, from) && SameDot(other.toRight, to);
                bool leftBack = SameDot(other.fromLeft, to) && SameDot(other.toLeft, from);
                bool rightBack = SameDot(other.fromRight, to) && SameDot(other.toRight, from);
                opposite |= leftBack || rightBack;
                if (other.isMerging) continue;
                laneOnRight |= leftAlong;
                laneOnLeft |= rightAlong;
                if (!leftAlong && !rightAlong && !leftBack && !rightBack) continue;
                // The game can mark the lanes differently; the line goes with the highest one.
                priority = math.max(priority, other.priority);
                // One dashed edge is enough to lead through a turn; with both, the left turns of
                // a junction fill its middle with crosses.
                insideOfTurn |= other.isTurn && (rightAlong || rightBack) == other.turnsRight;
            }
            bool divider = laneOnRight && laneOnLeft && !opposite;
            var line = new AutoLine
            {
                from = from,
                to = to,
                style = opposite ? CentreLineStyle(allLanes, from.edge, to.edge) : divider ? MarkingStyle.Dashed : MarkingStyle.Solid,
                isTurn = lane.isTurn,
                priority = priority,
                dashedInTraffic = insideOfTurn || (divider && lane.isTurn),
                isGuide = insideOfTurn && !divider,
                splitByTraffic = level >= AutoMarkingLevel.Detailed,
                isStraightDivider = divider && !lane.isTurn,
            };
            // Lanes that turn together are kept apart by a solid line; it becomes dashed only
            // where the turn leaves or joins other traffic.
            if (level >= AutoMarkingLevel.Detailed && divider && lane.isTurn) line.style = MarkingStyle.Solid;
            if (level < AutoMarkingLevel.Detailed && !(divider && lane.isTurn))
            {
                Bezier4x3 curve = MarkingCurveBuilder.Build(dots, from, to, MarkingCurveBuilder.DefaultPullFactor(from, to));
                // Where a lane of the same road starts or ends, cars change over the line beside
                // it; that takes short dashes. The caller leaves spare turn lanes out of the
                // traffic: they are no reason to drop other lines.
                bool isChangedOver = allLanes.Exists(other => other.isMerging && !other.isTurn
                    && other.fromLeft.edge == lane.fromLeft.edge && other.toLeft.edge == lane.toLeft.edge && !IsBorder(other.fromLeft, other.toLeft, line)
                    && !IsBorder(other.fromRight, other.toRight, line) && IsCrossed(curve, new List<Bezier4x3> { other.curve }));
                if (isChangedOver || IsCrossed(curve, traffic))
                {
                    if (level != AutoMarkingLevel.Guided || (!insideOfTurn && !isChangedOver)) return;
                    line.style = MarkingStyle.DashedShort;
                }
            }
            wanted.Add(line);
        }

        /// <summary>Splits a new line into stretches with and without traffic across it. Each
        /// stretch becomes one segment, so a dashed one keeps its rhythm from end to end.</summary>
        private static void AddStretches(List<MarkingSegment> segments, int lineIndex, AutoLine line, Bezier4x3 curve, List<AutoLane> lanes)
        {
            if (line.isStraightDivider && !IsCutByStraightTraffic(curve, line, lanes))
            {
                segments.Add(new MarkingSegment { lineIndex = lineIndex, tStart = 0f, tEnd = 1f, visible = true, style = (int)line.style });
                return;
            }

            Paint[] steps = PaintSteps(curve, line, lanes);
            var stretches = new List<(int start, Paint paint)> { (0, steps[0]) };
            for (int i = 1; i < steps.Length; i++)
                if (steps[i] != steps[i - 1]) stretches.Add((i, steps[i]));
            JoinScraps(stretches, curve);
            for (int i = 0; i < stretches.Count; i++)
            {
                segments.Add(new MarkingSegment
                {
                    lineIndex = lineIndex,
                    tStart = StartOf(stretches, i),
                    tEnd = StartOf(stretches, i + 1),
                    visible = stretches[i].paint != Paint.Gap,
                    style = (int)(stretches[i].paint == Paint.Own ? line.style : MarkingStyle.DashedShort),
                });
            }
        }

        // What a piece of a line looks like: its own style, short dashes, or nothing.
        private enum Paint { Own, Dashed, Gap }

        private static float StartOf(List<(int start, Paint paint)> stretches, int index)
            => index < stretches.Count ? stretches[index].start / (float)kAutoStretchSteps : 1f;

        /// <summary>Gives stretches too short to draw the look of their longer neighbour, the
        /// shortest first.</summary>
        private static void JoinScraps(List<(int start, Paint paint)> stretches, Bezier4x3 curve)
        {
            float Length(int i) => i < 0 || i >= stretches.Count ? 0f : LengthBetween(curve, StartOf(stretches, i), StartOf(stretches, i + 1));
            while (stretches.Count > 1)
            {
                int shortest = 0;
                for (int i = 1; i < stretches.Count; i++) if (Length(i) < Length(shortest)) shortest = i;
                if (Length(shortest) >= kAutoMinStretchM) return;
                int neighbour = Length(shortest - 1) >= Length(shortest + 1) ? shortest - 1 : shortest + 1;
                stretches[shortest] = (stretches[shortest].start, stretches[neighbour].paint);
                for (int i = stretches.Count - 1; i > 0; i--)
                    if (stretches[i].paint == stretches[i - 1].paint) stretches.RemoveAt(i);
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
        /// side road. A turn has a guide line already, so its other edge gets a gap even where
        /// the turn goes first. So do equal roads.</summary>
        private static bool HasPriorityAt(Bezier4x3 curve, float t, AutoLine line, List<AutoLane> lanes)
        {
            foreach (AutoLane lane in lanes)
            {
                bool givesWay = lane.isMerging || (!line.isTurn && (lane.priority < line.priority || (line.priority > 0 && lane.isTurn)));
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

        /// <summary>What each step of the line looks like. A lane counts once the line runs
        /// clearly inside it, and then from its very edge: stopping only at the depth that proves
        /// the crossing leaves tails sticking out at the corners of the islands.</summary>
        private static Paint[] PaintSteps(Bezier4x3 curve, AutoLine line, List<AutoLane> lanes)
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

            var paint = new Paint[kAutoStretchSteps];
            for (int i = 0; i < kAutoStretchSteps; i++)
            {
                if (!crossed[i]) continue;
                bool isDashed = line.dashedInTraffic || HasPriorityAt(curve, (i + 0.5f) / kAutoStretchSteps, line, lanes);
                paint[i] = isDashed ? Paint.Dashed : Paint.Gap;
            }
            return paint;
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
