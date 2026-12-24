using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Entities;
using Unity.Mathematics;
using TownRoadLane.Components;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.Emission;
using TownRoadLane.Systems.Topology;

namespace TownRoadLane.Systems.Tool
{
    // Automatic marking: striped fills between the lines. They are ordinary areas whose corners
    // are dots and line crossings, so they can be edited and removed by hand like any other.
    public partial class MarkingNodeToolSystem
    {
        // For traffic that matches no pair of dots, so its width is unknown.
        private const float kAutoOtherLaneHalfWidthM = 1.4f;
        // Follows the rounded nose of a median; 85% in the panel.
        private const float kAutoNoseCurvature = 0.85f * MarkingCurveBuilder.kMaxPullFactor;

        /// <summary>Fills the islands between all lines of the node; returns how many were
        /// added. The lines that close them off go to <paramref name="addedLines"/> as well.</summary>
        private int AddIslands(EntityManager em, Entity node, List<MarkingEndpoint> dots, List<AutoLane> lanes, List<Bezier4x3> traffic, List<AutoLine> addedLines)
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
            if (islands.Count == 0) return 0;

            if (!em.HasBuffer<MarkingArea>(node)) em.AddBuffer<MarkingArea>(node);
            if (!em.HasBuffer<MarkingAreaVertex>(node)) em.AddBuffer<MarkingAreaVertex>(node);
            var areas = em.GetBuffer<MarkingArea>(node);
            var vertices = em.GetBuffer<MarkingAreaVertex>(node);
            int added = 0;
            foreach (List<IslandFinder.Corner> island in islands)
            {
                CloseOff(em, node, island, dots, lanes, addedLines);
                MarkingAreaVertex[] outline = island.ConvertAll(corner => IslandVertex(corner, dots, crossings)).ToArray();
                float3[] corners = System.Array.ConvertAll(outline, vertex => vertex.refPos);
                if (FindArea(areas, vertices, corners) >= 0) continue;

                areas.Add(new MarkingArea
                {
                    styleId = MarkingAreaEmissionSystem.kStyleWhiteStripesPattern,
                    visible = true,
                    firstVertex = vertices.Length,
                    vertexCount = corners.Length,
                });
                foreach (MarkingAreaVertex vertex in outline) vertices.Add(vertex);
                _autoIslands.Add(corners);
                added++;
            }
            return added;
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
                bool exists = LineExists(lines, line.from, line.to);
                if (!exists && lines.Length >= kMaxLinesPerNode) continue;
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

        /// <summary>Removes the fills the last press added to this node, as far as they are still
        /// there.</summary>
        private void RemoveAutoIslands(EntityManager em, Entity node)
        {
            if (_autoNode == node && em.HasBuffer<MarkingArea>(node) && em.HasBuffer<MarkingAreaVertex>(node))
            {
                foreach (float3[] corners in _autoIslands)
                {
                    int index = FindArea(em.GetBuffer<MarkingArea>(node), em.GetBuffer<MarkingAreaVertex>(node), corners);
                    if (index >= 0) MarkingAreaTopologySystem.RemoveArea(em, node, index);
                }
            }
            _autoIslands.Clear();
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

        /// <summary>Index of the area with exactly these corners, or -1. Corners are compared by
        /// the position they were placed at, which later edits do not change.</summary>
        private static int FindArea(DynamicBuffer<MarkingArea> areas, DynamicBuffer<MarkingAreaVertex> vertices, float3[] corners)
        {
            for (int a = 0; a < areas.Length; a++)
            {
                MarkingArea area = areas[a];
                if (area.vertexCount != corners.Length || area.firstVertex < 0 || area.firstVertex + area.vertexCount > vertices.Length) continue;
                bool same = true;
                for (int i = 0; i < corners.Length && same; i++)
                    same = PolygonUtils.DistSqXZ(vertices[area.firstVertex + i].refPos, corners[i]) < 0.01f;
                if (same) return a;
            }
            return -1;
        }
    }
}
