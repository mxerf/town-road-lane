using System;
using System.Collections.Generic;
using System.Linq;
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
        private const float kAutoOrderStepsPerM = 10f;

        /// <summary>A car lane as the game has built it on the node.</summary>
        public struct GameLane
        {
            public Bezier4x3 curve;
            public CarLaneFlags flags;
        }

        /// <summary>A lane across the node, by the dots on its borders. Left and right are as the
        /// driver sees them.</summary>
        public sealed class AutoLane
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
            // The curve in kAutoCrossingSteps straight pieces, and the box around them.
            public float2[] path;
            public float2 min, max;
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

        /// <summary>Decides what to draw, next to the <paramref name="existing"/> lines of the
        /// user.</summary>
        public static Drawing Draw(Junction junction, List<MarkingLine> existing, AutoMarkingLevel level, int maxLines)
        {
            List<AutoLine> wanted = CollectLines(junction, existing, level);
            if (level == AutoMarkingLevel.Auto) Lighten(wanted, junction, existing);
            // Many borders come out as one gap from end to end, so count what is left.
            Drawing drawing = DrawVisible(int.MaxValue);
            return existing.Count + drawing.lines.Count <= maxLines ? drawing : DrawVisible(maxLines);

            Drawing DrawVisible(int limit)
            {
                Drawing result = Draw(wanted, junction, existing, withIslands: level >= AutoMarkingLevel.Islands, limit);
                HideLoosePieces(junction, existing, result, level == AutoMarkingLevel.Auto ? kAutoMinLoosePieceCalmM : kAutoMinLoosePieceM);
                DropUnseenLines(result, existing.Count);
                return result;
            }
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
                List<AutoLane> beside = lanes.FindAll(other => ForksWith(lane, other));
                bool isRightmost = beside.TrueForAll(other => IsRightOf(lane, other));
                // With lanes on both sides it has no edge of the road.
                if (beside.Count == 0 || (!isRightmost && beside.Exists(other => IsRightOf(lane, other)))) continue;
                AddBorder(wanted, junction.lanes, traffic, junction.dots, lane, rightBorder: isRightmost, level);
            }
            wanted.RemoveAll(line => IsDrawn(existing, line.from, line.to));
            // The order of lanes and roads is up to the game and must not show: where many lines
            // cross, the order of the lines decides which crossings count as one.
            return wanted.OrderBy(line => math.round(math.distance(line.from.position.xz, line.to.position.xz) * kAutoOrderStepsPerM))
                .ThenBy(line => PlaceOf(line.from)).ThenBy(line => PlaceOf(line.to)).ToList();
        }

        /// <summary>Something to sort dots by that only depends on where they are.</summary>
        private static (float x, float z) PlaceOf(MarkingEndpoint dot)
            => (math.round(dot.position.x * kAutoOrderStepsPerM), math.round(dot.position.z * kAutoOrderStepsPerM));

        /// <summary>True when one of the lines joins these two dots.</summary>
        private static bool IsDrawn(List<MarkingLine> lines, MarkingEndpoint a, MarkingEndpoint b)
        {
            foreach (MarkingLine line in lines)
                if ((StartsAt(line, a) && EndsAt(line, b)) || (StartsAt(line, b) && EndsAt(line, a))) return true;
            return false;
        }

        private static bool StartsAt(MarkingLine line, MarkingEndpoint dot) => line.sourceEdge == dot.edge && line.sourceGapIndex == dot.gapIndex;

        private static bool EndsAt(MarkingLine line, MarkingEndpoint dot) => line.targetEdge == dot.edge && line.targetGapIndex == dot.gapIndex;

        /// <summary>True for the main row of dots at the node: the borders of the driving lanes.
        /// </summary>
        private static bool IsMainRow(MarkingEndpoint dot) => dot.gapIndex < MarkingEndpointExtractor.kExtendedGapBase;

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
                bool isBeside = leftAlong || rightAlong || leftBack || rightBack;
                // The game can mark the lanes differently; the line goes with the highest one. A
                // spare lane has a say only at the edge of the road that goes round it.
                if (isBeside && (!other.isMerging || lane.isMerging)) priority = math.max(priority, other.priority);
                if (!isBeside || other.isMerging) continue;
                laneOnRight |= leftAlong;
                laneOnLeft |= rightAlong;
                // One dashed edge is enough to lead through a turn; with both, the left turns of
                // a junction fill its middle with crosses.
                insideOfTurn |= other.isTurn && (rightAlong || rightBack) == other.turnsRight;
            }
            bool divider = laneOnRight && laneOnLeft && !opposite;
            // A line runs the way its lanes do; with lanes both ways, any fixed choice will do.
            if (opposite && PlaceOf(from).CompareTo(PlaceOf(to)) > 0) (from, to) = (to, from);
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

        private static bool IsBorder(MarkingEndpoint from, MarkingEndpoint to, AutoLine line)
            => (SameDot(from, line.from) && SameDot(to, line.to)) || (SameDot(from, line.to) && SameDot(to, line.from));

        /// <summary>True when the middle of any lane crosses the line.</summary>
        private static bool IsCrossed(Bezier4x3 line, List<Bezier4x3> traffic)
        {
            float2[] path = PathOf(line);
            foreach (Bezier4x3 lane in traffic)
                if (DoCross(path, PathOf(lane))) return true;
            return false;
        }

        private static bool DoCross(float2[] a, float2[] b)
        {
            for (int i = 0; i + 1 < a.Length; i++)
                for (int j = 0; j + 1 < b.Length; j++)
                    if (MathUtils.Intersect(new Line2.Segment(a[i], a[i + 1]), new Line2.Segment(b[j], b[j + 1]), out float2 _)) return true;
            return false;
        }

        private static float2[] PathOf(Bezier4x3 curve)
        {
            var path = new float2[kAutoCrossingSteps + 1];
            for (int i = 0; i < path.Length; i++) path[i] = MathUtils.Position(curve, i / (float)kAutoCrossingSteps).xz;
            return path;
        }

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
