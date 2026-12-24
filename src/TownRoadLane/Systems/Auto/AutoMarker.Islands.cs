using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Entities;
using Unity.Mathematics;
using TownRoadLane.Components;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.Emission;
using TownRoadLane.Systems.Tool;
using TownRoadLane.Systems.Topology;

namespace TownRoadLane.Systems.Auto
{
    // Automatic marking: striped fills between the lines. They are ordinary areas whose corners
    // are dots and line crossings, so they can be edited and removed by hand like any other.
    internal static partial class AutoMarker
    {
        // For traffic that matches no pair of dots, so its width is unknown.
        private const float kAutoOtherLaneHalfWidthM = 1.4f;
        // Follows the rounded nose of a median; 85% in the panel.
        private const float kAutoNoseCurvature = 0.85f * MarkingCurveBuilder.kMaxPullFactor;

        /// <summary>Fills the islands between all lines of the node and adds their fingerprints to
        /// <paramref name="added"/>. The lines that close them off go to
        /// <paramref name="addedLines"/>.</summary>
        private static void AddIslands(EntityManager em, Entity node, List<MarkingEndpoint> dots, List<AutoLane> lanes, List<Bezier4x3> traffic,
            List<AutoLine> addedLines, List<int> added)
        {
            List<MarkingIntersectionAnchor> crossings = MarkingIntersectionExtractor.ExtractAll(em, node);
            var finder = new IslandFinder(dots.ConvertAll(dot => dot.position), crossings);
            foreach (AutoLane lane in lanes) finder.AddLane(lane.curve, lane.halfWidth);
            foreach (Bezier4x3 lane in traffic) finder.AddLane(lane, kAutoOtherLaneHalfWidthM);
            for (int i = 0; i + 1 < dots.Count; i++)
                if (AreNeighbours(dots[i], dots[i + 1])) finder.AddMouth(i, i + 1);
            var lines = em.GetBuffer<MarkingLine>(node, isReadOnly: true);
            for (int i = 0; i < lines.Length; i++)
            {
                MarkingLine line = lines[i];
                int source = dots.FindIndex(dot => dot.edge == line.sourceEdge && dot.gapIndex == line.sourceGapIndex);
                int target = dots.FindIndex(dot => dot.edge == line.targetEdge && dot.gapIndex == line.targetGapIndex);
                if (source >= 0 && target >= 0 && MarkingCurveBuilder.TryBuild(dots, line, out Bezier4x3 curve)) finder.AddLine(i, source, target, curve);
            }

            List<List<IslandFinder.Corner>> islands = finder.Find();
            if (islands.Count == 0) return;

            if (!em.HasBuffer<MarkingArea>(node)) em.AddBuffer<MarkingArea>(node);
            if (!em.HasBuffer<MarkingAreaVertex>(node)) em.AddBuffer<MarkingAreaVertex>(node);
            var areas = em.GetBuffer<MarkingArea>(node);
            var vertices = em.GetBuffer<MarkingAreaVertex>(node);
            foreach (List<IslandFinder.Corner> island in islands)
            {
                CloseOff(em, node, island, dots, lanes, addedLines);
                MarkingAreaVertex[] outline = island.ConvertAll(corner => IslandVertex(corner, dots, crossings)).ToArray();
                areas.Add(new MarkingArea
                {
                    styleId = MarkingAreaEmissionSystem.kStyleWhiteStripesPattern,
                    visible = true,
                    firstVertex = vertices.Length,
                    vertexCount = outline.Length,
                });
                foreach (MarkingAreaVertex vertex in outline) vertices.Add(vertex);
                if (!TryHashCorners(em, node, areas.Length - 1, out int hash)) continue;
                // The user has filled this one already.
                if (HasSameCorners(areas, vertices, areas.Length - 1)) MarkingAreaTopologySystem.RemoveArea(em, node, areas.Length - 1);
                else added.Add(hash);
            }
        }

        /// <summary>True when an earlier area has the corners of this one, starting anywhere and in
        /// either direction.</summary>
        private static bool HasSameCorners(DynamicBuffer<MarkingArea> areas, DynamicBuffer<MarkingAreaVertex> vertices, int index)
        {
            MarkingArea area = areas[index];
            for (int i = 0; i < index; i++)
            {
                MarkingArea other = areas[i];
                if (other.vertexCount != area.vertexCount || other.firstVertex < 0 || other.firstVertex + other.vertexCount > vertices.Length) continue;
                int found = 0;
                for (int a = 0; a < area.vertexCount; a++)
                {
                    for (int b = 0; b < other.vertexCount; b++)
                    {
                        if (PolygonUtils.DistSqXZ(vertices[area.firstVertex + a].refPos, vertices[other.firstVertex + b].refPos) > 0.01f) continue;
                        found++;
                        break;
                    }
                }
                if (found == area.vertexCount) return true;
            }
            return false;
        }

        /// <summary>Draws a solid line where the island ends at a road, and makes the outline
        /// follow it: at the nose of a median the stripes would otherwise stop at nothing.</summary>
        private static void CloseOff(EntityManager em, Entity node, List<IslandFinder.Corner> island, List<MarkingEndpoint> dots, List<AutoLane> lanes, List<AutoLine> addedLines)
        {
            var lines = em.GetBuffer<MarkingLine>(node);
            var segments = em.GetBuffer<MarkingSegment>(node);
            for (int i = 0; i < island.Count; i++)
            {
                IslandFinder.Corner corner = island[i], next = island[(i + 1) % island.Count];
                if (corner.followsLine || corner.dot < 0 || next.dot < 0) continue;
                var line = new AutoLine { from = dots[corner.dot], to = dots[next.dot], style = MarkingStyle.Solid };
                if (IsMedian(line.from, line.to, lanes)) line.curvature = kAutoNoseCurvature;
                bool exists = MarkingNodeToolSystem.LineExists(lines, line.from, line.to);
                if (!exists && lines.Length >= MarkingNodeToolSystem.kMaxLinesPerNode) continue;
                corner.followsLine = true;
                island[i] = corner;
                if (exists) continue;
                lines.Add(ToMarkingLine(line));
                segments.Add(new MarkingSegment { lineIndex = lines.Length - 1, tStart = 0f, tEnd = 1f, visible = true, style = (int)line.style });
                addedLines.Add(line);
            }
        }

        /// <summary>True when traffic enters the node on one side of the gap between two dots and
        /// leaves it on the other.</summary>
        private static bool IsMedian(MarkingEndpoint a, MarkingEndpoint b, List<AutoLane> lanes)
        {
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
