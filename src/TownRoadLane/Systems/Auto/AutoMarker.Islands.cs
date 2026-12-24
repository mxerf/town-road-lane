using System.Collections.Generic;
using Unity.Entities;
using TownRoadLane.Components;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.Emission;

namespace TownRoadLane.Systems.Auto
{
    // Puts the striped fills of the automatic marking on the node.
    internal static partial class AutoMarker
    {
        /// <summary>Returns the fingerprints of the fills added.</summary>
        private static List<int> AddIslands(EntityManager em, Entity node, List<MarkingAreaVertex[]> islands)
        {
            var added = new List<int>();
            if (islands.Count == 0) return added;
            if (!em.HasBuffer<MarkingArea>(node)) em.AddBuffer<MarkingArea>(node);
            if (!em.HasBuffer<MarkingAreaVertex>(node)) em.AddBuffer<MarkingAreaVertex>(node);
            var areas = em.GetBuffer<MarkingArea>(node);
            var vertices = em.GetBuffer<MarkingAreaVertex>(node);
            foreach (MarkingAreaVertex[] outline in islands)
            {
                // The user has filled this one already.
                if (HasSameCorners(areas, vertices, outline)) continue;
                areas.Add(new MarkingArea
                {
                    styleId = MarkingAreaEmissionSystem.kStyleWhiteStripesPattern,
                    visible = true,
                    firstVertex = vertices.Length,
                    vertexCount = outline.Length,
                });
                foreach (MarkingAreaVertex vertex in outline) vertices.Add(vertex);
                if (TryHashCorners(em, node, areas.Length - 1, out int hash)) added.Add(hash);
            }
            return added;
        }

        /// <summary>True when an area has these corners, starting anywhere and in either
        /// direction.</summary>
        private static bool HasSameCorners(DynamicBuffer<MarkingArea> areas, DynamicBuffer<MarkingAreaVertex> vertices, MarkingAreaVertex[] outline)
        {
            for (int i = 0; i < areas.Length; i++)
            {
                MarkingArea area = areas[i];
                if (area.vertexCount != outline.Length || area.firstVertex < 0 || area.firstVertex + area.vertexCount > vertices.Length) continue;
                int found = 0;
                foreach (MarkingAreaVertex corner in outline)
                {
                    for (int v = 0; v < area.vertexCount; v++)
                    {
                        if (PolygonUtils.DistSqXZ(corner.refPos, vertices[area.firstVertex + v].refPos) > 0.01f) continue;
                        found++;
                        break;
                    }
                }
                if (found == outline.Length) return true;
            }
            return false;
        }
    }
}
