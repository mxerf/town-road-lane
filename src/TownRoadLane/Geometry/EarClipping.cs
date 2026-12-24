using System.Collections.Generic;
using Unity.Mathematics;
using static TownRoadLane.Geometry.PolygonUtils;

namespace TownRoadLane.Geometry
{
    /// <summary>Splits an area's outline into triangles.</summary>
    public static class EarClipping
    {
        /// <summary>O(n²) ear-clipping in the XZ plane, without vanilla's shrink step or attempt
        /// limit, so any simple polygon yields n - 2 triangles. Zero-area ears are clipped as
        /// a fallback, as vanilla tolerates collinear points. Returns false only when no ear
        /// exists (self-intersecting ring).</summary>
        public static bool TryTriangulate(List<float3> positions, List<int3> outTris)
        {
            // The winding tells convex corners from reflex ones, whichever direction the area was
            // drawn in.
            bool ccw = SignedAreaXZ(positions) > 0f;
            int n = positions.Count;
            var index = new List<int>(n);
            for (int i = 0; i < n; i++) index.Add(i);

            while (index.Count > 3)
            {
                int m = index.Count;
                int earAt = -1;
                // First pass: strictly convex ears. Second pass: also zero-area (collinear) ears,
                // which unblocks rings with duplicate or collinear points. Both passes require
                // the ear to contain no other vertex: such an ear puts triangles outside the
                // polygon, and falling back to vanilla is better than a fill spilling past
                // its contour.
                for (int pass = 0; pass < 2 && earAt < 0; pass++)
                {
                    float minCross = pass == 0 ? 1e-6f : -1e-6f;
                    for (int i = 0; i < m; i++)
                    {
                        int i0 = index[(i + m - 1) % m], i1 = index[i], i2 = index[(i + 1) % m];
                        float2 a = positions[i0].xz, b = positions[i1].xz, c = positions[i2].xz;
                        float cross = (b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y);
                        if (!ccw) cross = -cross;
                        if (cross < minCross) continue; // reflex corner
                        if (ContainsOtherVertex(positions, index, i, a, b, c)) continue;
                        earAt = i;
                        break;
                    }
                }
                if (earAt < 0) return false;
                int p0 = index[(earAt + index.Count - 1) % index.Count];
                int p1 = index[earAt];
                int p2 = index[(earAt + 1) % index.Count];
                // Zero-area ears are emitted too, to keep vanilla's invariant of exactly n - 2
                // triangles per ring. They draw nothing and never hit-test.
                outTris.Add(ccw ? new int3(p0, p1, p2) : new int3(p2, p1, p0));
                index.RemoveAt(earAt);
            }
            outTris.Add(ccw
                ? new int3(index[0], index[1], index[2])
                : new int3(index[2], index[1], index[0]));
            return true;
        }

        private static bool ContainsOtherVertex(List<float3> positions, List<int> index, int earIdx,
                                                float2 a, float2 b, float2 c)
        {
            int m = index.Count;
            int i0 = index[(earIdx + m - 1) % m], i1 = index[earIdx], i2 = index[(earIdx + 1) % m];
            for (int j = 0; j < m; j++)
            {
                int pj = index[j];
                if (pj == i0 || pj == i1 || pj == i2) continue;
                if (PointInTriangle(positions[pj].xz, a, b, c)) return true;
            }
            return false;
        }

        private static bool PointInTriangle(float2 p, float2 a, float2 b, float2 c)
        {
            float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
            float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
            float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
            bool hasNeg = d1 < -1e-9f || d2 < -1e-9f || d3 < -1e-9f;
            bool hasPos = d1 > 1e-9f || d2 > 1e-9f || d3 > 1e-9f;
            return !(hasNeg && hasPos);
        }
    }
}
