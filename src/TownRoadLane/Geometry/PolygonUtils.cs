using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;

namespace TownRoadLane.Geometry
{
    /// <summary>Polygon and point helpers in the XZ plane. Y is ignored.</summary>
    public static class PolygonUtils
    {
        public static float DistSqXZ(float3 p, float3 q)
        {
            float dx = p.x - q.x;
            float dz = p.z - q.z;
            return dx * dx + dz * dz;
        }

        // Multiply in double before subtracting. Far from the map origin the two
        // products can round to the same float even for a visible strip of paint.
        private static double ShoelaceTerm(float3 a, float3 b)
            => (double)a.x * b.z - (double)b.x * a.z;

        /// <summary>Shoelace area of the ring. Positive = counter-clockwise.</summary>
        public static float SignedAreaXZ(List<float3> ring)
        {
            double sum = 0;
            for (int i = 0; i < ring.Count; i++)
                sum += ShoelaceTerm(ring[i], ring[(i + 1) % ring.Count]);
            return (float)(sum * 0.5);
        }

        /// <inheritdoc cref="SignedAreaXZ(List{float3})"/>
        public static float SignedAreaXZ(NativeArray<float3> ring)
        {
            double sum = 0;
            for (int i = 0; i < ring.Length; i++)
                sum += ShoelaceTerm(ring[i], ring[(i + 1) % ring.Length]);
            return (float)(sum * 0.5);
        }

        /// <summary>Average of the ring's vertices. Used to match a recomputed fill piece to the
        /// old piece that contains this point.</summary>
        public static float3 CentroidXZ(List<float3> ring)
        {
            float3 sum = float3.zero;
            for (int i = 0; i < ring.Count; i++) sum += ring[i];
            return sum / ring.Count;
        }

        /// <summary>True when no two edges of the ring cross each other. Edges that only touch,
        /// or run along each other, do not count as crossing. Compares every pair of edges, which
        /// is fine for the outlines here (at most a couple of hundred points).</summary>
        public static bool IsSimpleXZ(List<float3> ring)
        {
            int n = ring.Count;
            if (n < 4) return true;
            for (int i = 0; i < n; i++)
            {
                float3 a = ring[i], b = ring[(i + 1) % n];
                // Start at i + 2: neighbouring edges share a point and cannot cross properly.
                for (int j = i + 2; j < n; j++)
                {
                    if (i == 0 && j == n - 1) continue; // also neighbours, around the end
                    float3 c = ring[j], d = ring[(j + 1) % n];
                    float d1 = CrossXZ(a, b, c), d2 = CrossXZ(a, b, d);
                    float d3 = CrossXZ(c, d, a), d4 = CrossXZ(c, d, b);
                    if (d1 * d2 < 0f && d3 * d4 < 0f) return false;
                }
            }
            return true;
        }

        /// <summary>Which side of the line a-b the point p is on: the sign of (b - a) x (p - a).</summary>
        private static float CrossXZ(float3 a, float3 b, float3 p)
            => (b.x - a.x) * (p.z - a.z) - (b.z - a.z) * (p.x - a.x);

        /// <summary>Point-in-polygon test (ray casting).</summary>
        public static bool ContainsXZ(List<float3> ring, float3 p)
        {
            bool inside = false;
            int n = ring.Count;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float xi = ring[i].x, zi = ring[i].z;
                float xj = ring[j].x, zj = ring[j].z;
                bool intersect = ((zi > p.z) != (zj > p.z)) &&
                                 (p.x < (xj - xi) * (p.z - zi) / (zj - zi + 1e-9f) + xi);
                if (intersect) inside = !inside;
            }
            return inside;
        }
    }
}
