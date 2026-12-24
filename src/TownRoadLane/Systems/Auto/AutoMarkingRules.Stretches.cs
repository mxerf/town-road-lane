using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;
using TownRoadLane.Components;
using TownRoadLane.Geometry;

namespace TownRoadLane.Systems.Auto
{
    // Rules of the automatic marking: which parts of a line show, and how traffic across it
    // changes them.
    internal static partial class AutoMarkingRules
    {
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
            float2[] points = StepPoints(curve);
            foreach (AutoLane lane in LanesAcross(line, lanes))
            {
                if (lane.isTurn || lane.isMerging || lane.priority < line.priority) continue;
                if (Array.Exists(points, point => IsOnLane(point, lane, kAutoInsideLaneM))) return true;
            }
            return false;
        }

        /// <summary>True when every lane across this point has to give way to the line's lane. On
        /// a main road that includes traffic turning off it: the road's edge runs on past the
        /// side road. A turn has a guide line already, so its other edge gets a gap even where
        /// the turn goes first. So do equal roads.</summary>
        private static bool HasPriorityAt(float2 point, AutoLine line, List<AutoLane> across)
        {
            foreach (AutoLane lane in across)
            {
                bool givesWay = lane.isMerging || (!line.isTurn && (lane.priority < line.priority || (line.priority > 0 && lane.isTurn)));
                if (!givesWay && IsOnLane(point, lane, 0f)) return false;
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
            float2[] points = StepPoints(curve);
            List<AutoLane> across = LanesAcross(line, lanes);
            var crossed = new bool[kAutoStretchSteps];
            var touched = new bool[kAutoStretchSteps];
            for (int i = 0; i < kAutoStretchSteps; i++)
            {
                float2 point = points[i];
                crossed[i] = across.Exists(lane => IsOnLane(point, lane, kAutoInsideLaneM));
                touched[i] = crossed[i] || across.Exists(lane => IsOnLane(point, lane, 0f));
            }
            for (int i = 1; i < kAutoStretchSteps; i++) crossed[i] |= touched[i] && crossed[i - 1];
            for (int i = kAutoStretchSteps - 2; i >= 0; i--) crossed[i] |= touched[i] && crossed[i + 1];

            var paint = new Paint[kAutoStretchSteps];
            for (int i = 0; i < kAutoStretchSteps; i++)
            {
                if (!crossed[i]) continue;
                bool isDashed = line.dashedInTraffic || HasPriorityAt(points[i], line, across);
                paint[i] = isDashed ? Paint.Dashed : Paint.Gap;
            }
            return paint;
        }

        /// <summary>The middle of every step of a line.</summary>
        private static float2[] StepPoints(Bezier4x3 curve)
        {
            var points = new float2[kAutoStretchSteps];
            for (int i = 0; i < points.Length; i++) points[i] = MathUtils.Position(curve, (i + 0.5f) / kAutoStretchSteps).xz;
            return points;
        }

        /// <summary>The lanes the line is not a border of.</summary>
        private static List<AutoLane> LanesAcross(AutoLine line, List<AutoLane> lanes)
            => lanes.FindAll(lane => !IsBorder(lane.fromLeft, lane.toLeft, line) && !IsBorder(lane.fromRight, lane.toRight, line));

        /// <summary>True when the point is at least <paramref name="depth"/> metres inside the
        /// lane.</summary>
        private static bool IsOnLane(float2 point, AutoLane lane, float depth)
        {
            float reach = lane.halfWidth - depth;
            if (math.any(point < lane.min - reach) || math.any(point > lane.max + reach)) return false;
            for (int i = 0; i + 1 < lane.path.Length; i++)
                if (MathUtils.DistanceSquared(new Line2.Segment(lane.path[i], lane.path[i + 1]), point, out _) < reach * reach) return true;
            return false;
        }

        /// <summary>Takes out new lines with nothing to see, except those an island is made of.
        /// Left in, they fill up the node's list and get in the way of the user's own lines.
        /// </summary>
        private static void DropUnseenLines(Drawing drawing, int firstLine)
        {
            HashSet<int> kept = LinesAroundIslands(drawing, firstLine);
            var cut = new HashSet<int>();
            foreach (MarkingSegment segment in drawing.segments)
            {
                cut.Add(segment.lineIndex - firstLine);
                if (segment.visible) kept.Add(segment.lineIndex - firstLine);
            }
            var lines = new List<MarkingLine>();
            var newIndex = new Dictionary<int, int>();
            for (int i = 0; i < drawing.lines.Count; i++)
            {
                if (cut.Contains(i) && !kept.Contains(i)) continue;
                newIndex[firstLine + i] = firstLine + lines.Count;
                lines.Add(drawing.lines[i]);
            }
            if (lines.Count == drawing.lines.Count) return;

            drawing.lines.Clear();
            drawing.lines.AddRange(lines);
            drawing.segments.RemoveAll(segment => !newIndex.ContainsKey(segment.lineIndex));
            for (int i = 0; i < drawing.segments.Count; i++)
            {
                MarkingSegment segment = drawing.segments[i];
                segment.lineIndex = newIndex[segment.lineIndex];
                drawing.segments[i] = segment;
            }
            foreach (MarkingAreaVertex[] island in drawing.islands)
            {
                for (int i = 0; i < island.Length; i++)
                {
                    if (island[i].kind != AreaAnchorKind.LineIntersection) continue;
                    MarkingIntersectionExtractor.Unpack(island[i].refIndex, out int a, out int b, out int hit);
                    island[i].refIndex = MarkingIntersectionExtractor.Pack(NewIndex(a), NewIndex(b), hit);
                }
            }

            int NewIndex(int line) => line < firstLine ? line : newIndex[line];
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
    }
}
