using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;
using TownRoadLane.Components;
using TownRoadLane.Geometry;

namespace TownRoadLane.Systems.Auto
{
    // Rules of the automatic marking: striped fills between the lines. They are ordinary areas
    // whose corners are dots and line crossings, so they can be edited and removed by hand like
    // any other.
    internal static partial class AutoMarkingRules
    {
        // For traffic that matches no pair of dots, so its width is unknown.
        private const float kAutoOtherLaneHalfWidthM = 1.4f;
        private const float kAutoSameWidthM = 0.2f;
        // Follows the rounded nose of a median; 85% in the panel.
        private const float kAutoNoseCurvature = 0.85f * MarkingCurveBuilder.kMaxPullFactor;

        /// <summary>Finds the islands between all lines of the node, and closes them off with
        /// more lines where needed.</summary>
        private static void AddIslands(Junction junction, List<MarkingLine> existing, Drawing drawing, int maxLines)
        {
            List<MarkingEndpoint> dots = junction.dots;
            var lines = new List<MarkingLine>(existing);
            lines.AddRange(drawing.lines);
            List<MarkingIntersectionAnchor> crossings = MarkingIntersectionExtractor.ExtractAll(dots, lines);
            var finder = new IslandFinder(dots.ConvertAll(dot => dot.position), crossings);
            foreach (AutoLane lane in junction.lanes) finder.AddLane(lane.curve, lane.halfWidth);
            foreach (Bezier4x3 lane in junction.traffic) finder.AddLane(lane, kAutoOtherLaneHalfWidthM);
            for (int i = 0; i + 1 < dots.Count; i++)
                if (AreNeighbours(dots[i], dots[i + 1])) finder.AddMouth(i, i + 1);
            for (int i = 0; i < lines.Count; i++)
            {
                MarkingLine line = lines[i];
                int source = dots.FindIndex(dot => StartsAt(line, dot));
                int target = dots.FindIndex(dot => EndsAt(line, dot));
                if (source >= 0 && target >= 0 && MarkingCurveBuilder.TryBuild(dots, line, out Bezier4x3 curve)) finder.AddLine(i, source, target, curve);
            }

            foreach (List<IslandFinder.Corner> island in finder.Find())
            {
                CloseOff(junction, island, lines, drawing, maxLines);
                drawing.islands.Add(island.ConvertAll(corner => IslandVertex(corner, dots, crossings)).ToArray());
            }
        }

        /// <summary>Draws a solid line where the island ends at a road, and makes the outline
        /// follow it: at the nose of a median the stripes would otherwise stop at nothing.
        /// </summary>
        private static void CloseOff(Junction junction, List<IslandFinder.Corner> island, List<MarkingLine> lines, Drawing drawing, int maxLines)
        {
            for (int i = 0; i < island.Count; i++)
            {
                IslandFinder.Corner corner = island[i], next = island[(i + 1) % island.Count];
                if (corner.followsLine || corner.dot < 0 || next.dot < 0) continue;
                var line = new AutoLine { from = junction.dots[corner.dot], to = junction.dots[next.dot], style = MarkingStyle.Solid };
                if (IsMedian(line.from, line.to, junction.lanes)) line.curvature = kAutoNoseCurvature;
                bool exists = IsDrawn(lines, line.from, line.to);
                if (!exists && lines.Count >= maxLines) continue;
                corner.followsLine = true;
                island[i] = corner;
                if (exists) continue;
                MarkingLine added = ToMarkingLine(line);
                lines.Add(added);
                drawing.lines.Add(added);
                drawing.segments.Add(new MarkingSegment { lineIndex = lines.Count - 1, tStart = 0f, tEnd = 1f, visible = true, style = (int)line.style });
            }
        }

        /// <summary>True when traffic enters the node on one side of the gap between two dots and
        /// leaves it on the other. A gap just as wide as the lane beside it is a lane that nobody
        /// uses, and has no nose.</summary>
        private static bool IsMedian(MarkingEndpoint a, MarkingEndpoint b, List<AutoLane> lanes)
        {
            float width = math.distance(a.position, b.position);
            bool IsLikeGap(MarkingEndpoint left, MarkingEndpoint right) => (SameDot(left, a) || SameDot(left, b) || SameDot(right, a) || SameDot(right, b))
                && math.abs(math.distance(left.position, right.position) - width) < kAutoSameWidthM;
            if (lanes.Exists(lane => IsLikeGap(lane.fromLeft, lane.fromRight) || IsLikeGap(lane.toLeft, lane.toRight))) return false;
            bool Enters(MarkingEndpoint dot) => lanes.Exists(lane => SameDot(lane.fromLeft, dot) || SameDot(lane.fromRight, dot));
            bool Leaves(MarkingEndpoint dot) => lanes.Exists(lane => SameDot(lane.toLeft, dot) || SameDot(lane.toRight, dot));
            return (Enters(a) && Leaves(b)) || (Enters(b) && Leaves(a));
        }

        /// <summary>Two dots next to each other on the same side of the node.</summary>
        private static bool AreNeighbours(MarkingEndpoint a, MarkingEndpoint b)
            => !a.isRing && !b.isRing && a.edge == b.edge && b.gapIndex < kAutoMainGapEnd && b.gapIndex == a.gapIndex + 1;

        private static MarkingAreaVertex IslandVertex(IslandFinder.Corner corner, List<MarkingEndpoint> dots, List<MarkingIntersectionAnchor> crossings)
        {
            var vertex = new MarkingAreaVertex { edgeToNext = corner.followsLine ? AreaEdgeKind.LineBezier : AreaEdgeKind.Straight };
            if (corner.dot >= 0)
            {
                MarkingEndpoint dot = dots[corner.dot];
                vertex.kind = AreaAnchorKind.LaneEndpoint;
                vertex.refIndex = corner.dot;
                vertex.refEdgeA = dot.edge;
                vertex.refGap = dot.gapIndex;
                vertex.refPos = dot.position;
            }
            else
            {
                MarkingIntersectionAnchor crossing = crossings[corner.crossing];
                vertex.kind = AreaAnchorKind.LineIntersection;
                vertex.refIndex = crossing.PackedRef;
                vertex.refPos = crossing.position;
            }
            return vertex;
        }
    }
}
