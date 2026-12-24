using System.Collections.Generic;
using Unity.Mathematics;

namespace TownRoadLane.Geometry
{
    public enum FillPatternKind : byte
    {
        None = 0,     // one plain surface covering the whole area
        Stripes = 1,  // parallel bars
        Cross = 2,    // two sets of bars at right angles (junction box)
        Chevrons = 3, // V-shaped bars with the apex on the area's centre line
    }

    /// <summary>What to paint inside a fill area. Lengths in metres, angle in degrees.</summary>
    public struct FillPatternSpec
    {
        public FillPatternKind kind;
        /// <summary>Width of one painted bar, measured across the bar.</summary>
        public float thickness;
        /// <summary>Unpainted gap between two bars.</summary>
        public float spacing;
        /// <summary>Stripes and Cross: angle between the bars and the area's longest edge.
        /// Chevrons: how far each arm sweeps back from a straight crossbar (0 = straight bars,
        /// larger = sharper V).</summary>
        public float angle;
        /// <summary>Chevrons: turns the pointing direction away from the automatic one (towards
        /// the area's far tip), in degrees.</summary>
        public float rotation;
    }

    /// <summary>
    /// Turns a fill area and a <see cref="FillPatternSpec"/> into the painted bars themselves:
    /// each bar is its own polygon, cut to the area's outline. Emission spawns one plain paint
    /// surface per bar.
    ///
    /// Bars are real geometry rather than a texture because the game textures an area by world
    /// position: a texture cannot be turned to follow one particular area, cannot be centred on
    /// it, and cannot have a different bar width per area. Geometry can do all three.
    /// </summary>
    public static class FillPatternGeometry
    {
        public const float kMinThickness = 0.05f;
        public const float kMinSpacing = 0.05f;
        // A very fine pattern over a large area would spawn hundreds of surfaces.
        public const int kMaxBars = 160;

        // The two arms of a chevron overlap by this much across the centre line, so no hairline
        // of road shows at the apex.
        private const float kArmOverlapM = 0.03f;
        private const float kMinBarAreaM2 = 0.005f;

        // At 90° both chevron arms run parallel to the centre line and the V disappears.
        public static int MaxAngleDeg(FillPatternKind kind) => kind == FillPatternKind.Chevrons ? 80 : 90;

        public static void Build(FillPatternSpec spec, List<float3> outline, List<List<float3>> bars)
        {
            if (spec.kind == FillPatternKind.None || outline == null || outline.Count < 3) return;
            float thickness = math.max(spec.thickness, kMinThickness);
            float period = thickness + math.max(spec.spacing, kMinSpacing);
            float2 origin = PolygonUtils.CentroidXZ(outline).xz;
            float angle = math.radians(math.clamp(spec.angle, 0f, MaxAngleDeg(spec.kind)));

            StripeSet first, second = default;
            switch (spec.kind)
            {
                case FillPatternKind.Stripes:
                case FillPatternKind.Cross:
                    {
                        float2 along = Rotate(LongestEdgeDirection(outline), angle + math.radians(spec.rotation));
                        first = new StripeSet(outline, origin, new float2(-along.y, along.x), thickness);
                        if (spec.kind == FillPatternKind.Cross)
                            second = new StripeSet(outline, origin, -along, thickness);
                        break;
                    }
                case FillPatternKind.Chevrons:
                    {
                        float2 axis = Rotate(TipDirection(outline, origin), math.radians(spec.rotation));
                        float2 side = new float2(-axis.y, axis.x);
                        // Mirror the normals about the centre line. Both arms share the same
                        // origin and period so their tips meet even when the gap grows.
                        math.sincos(angle, out float sin, out float cos);
                        var left = ClipAbove(outline, origin, -side, -kArmOverlapM);
                        var right = ClipAbove(outline, origin, side, -kArmOverlapM);
                        first = new StripeSet(left, origin, axis * cos - side * sin, thickness);
                        second = new StripeSet(right, origin, axis * cos + side * sin, thickness);
                        break;
                    }
                default:
                    return;
            }

            // At most span / period + 1 starts fit in each interval. Reserve the extra
            // slot per set before drawing either one, so both cover the whole piece.
            if (first.Count(period) + second.Count(period) > kMaxBars)
            {
                int setCount = spec.kind == FillPatternKind.Stripes ? 1 : 2;
                period = (first.StartSpan + second.StartSpan) / (kMaxBars - setCount);
            }

            first.AddBars(period, bars);
            second.AddBars(period, bars);
        }

        // One direction of a grid, one side of a chevron, or the entire striped fill.
        private readonly struct StripeSet
        {
            private readonly List<float3> _outline;
            private readonly float2 _origin;
            private readonly float2 _normal;
            private readonly float _thickness;
            private readonly float _minStart;
            private readonly float _maxStart;

            public StripeSet(List<float3> outline, float2 origin, float2 normal, float thickness)
            {
                if (outline.Count < 3)
                {
                    this = default;
                    return;
                }
                _outline = outline;
                _origin = origin;
                _normal = normal;
                _thickness = thickness;
                Range(outline, origin, normal, out float min, out float max);
                // A stripe starting at k * period overlaps the outline exactly when
                // min - thickness < k * period < max. Touching an edge paints no area.
                _minStart = min - thickness;
                _maxStart = max;
            }

            public float StartSpan => _maxStart - _minStart;
            private int First(float period) => (int)math.floor(_minStart / period) + 1;
            private int End(float period) => (int)math.ceil(_maxStart / period);
            public int Count(float period) => math.max(0, End(period) - First(period));

            public void AddBars(float period, List<List<float3>> bars)
            {
                int end = End(period);
                for (int k = First(period); k < end && bars.Count < kMaxBars; k++)
                {
                    float lo = k * period;
                    foreach (List<float3> above in SplitAbove(_outline, _origin, _normal, lo))
                        foreach (List<float3> bar in SplitAbove(above, _origin, -_normal, -(lo + _thickness)))
                            AddIfVisible(bar, bars);
                }
            }
        }

        /// <summary>Direction from the centroid to the outline's farthest vertex: the nose of a
        /// gore or island, where chevrons point.</summary>
        private static float2 TipDirection(List<float3> outline, float2 origin)
        {
            float2 best = new float2(1f, 0f);
            float bestSq = 0f;
            for (int i = 0; i < outline.Count; i++)
            {
                float2 d = outline[i].xz - origin;
                float sq = math.lengthsq(d);
                if (sq > bestSq) { bestSq = sq; best = d; }
            }
            return bestSq > 1e-6f ? math.normalize(best) : new float2(1f, 0f);
        }

        private static float2 LongestEdgeDirection(List<float3> outline)
        {
            float2 best = new float2(1f, 0f);
            float bestSq = 0f;
            for (int i = 0; i < outline.Count; i++)
            {
                float2 d = outline[(i + 1) % outline.Count].xz - outline[i].xz;
                float sq = math.lengthsq(d);
                if (sq > bestSq) { bestSq = sq; best = d; }
            }
            return bestSq > 1e-6f ? math.normalize(best) : new float2(1f, 0f);
        }

        private static float2 Rotate(float2 v, float radians)
        {
            math.sincos(radians, out float sin, out float cos);
            return new float2(v.x * cos - v.y * sin, v.x * sin + v.y * cos);
        }

        private static void Range(List<float3> ring, float2 origin, float2 direction, out float min, out float max)
        {
            min = float.MaxValue;
            max = float.MinValue;
            for (int i = 0; i < ring.Count; i++)
            {
                float d = math.dot(ring[i].xz - origin, direction);
                min = math.min(min, d);
                max = math.max(max, d);
            }
        }

        /// <summary>
        /// The part of <paramref name="ring"/> where dot(p - origin, direction) is at least
        /// <paramref name="offset"/> (Sutherland-Hodgman against one half-plane). New points are
        /// interpolated in 3D, so a bar keeps the road's height and slope. A concave outline can
        /// come back with a zero-width bridge between two parts; that bridge has no area and
        /// does not show.
        /// </summary>
        private static List<float3> ClipAbove(List<float3> ring, float2 origin, float2 direction, float offset)
        {
            var result = new List<float3>(ring.Count + 4);
            if (ring.Count < 3) return result;
            float3 prev = ring[ring.Count - 1];
            float prevD = math.dot(prev.xz - origin, direction) - offset;
            for (int i = 0; i < ring.Count; i++)
            {
                float3 cur = ring[i];
                float curD = math.dot(cur.xz - origin, direction) - offset;
                if ((prevD >= 0f) != (curD >= 0f))
                    result.Add(math.lerp(prev, cur, prevD / (prevD - curD)));
                if (curD >= 0f) result.Add(cur);
                prev = cur;
                prevD = curD;
            }
            return result;
        }

        /// <summary>Like <see cref="ClipAbove"/>, but a concave ring that falls apart comes back as
        /// separate parts. A stripe with a zero-width bridge in it cannot be triangulated.
        /// </summary>
        private static List<List<float3>> SplitAbove(List<float3> ring, float2 origin, float2 direction, float offset)
        {
            var parts = new List<List<float3>>();
            var chains = new List<List<float3>>();
            int n = ring.Count;
            int first = -1;
            for (int i = 0; i < n && first < 0; i++)
                if (Depth(i) >= 0f && Depth(i + n - 1) < 0f) first = i;
            if (first < 0)
            {
                // Nothing to cut: all of it is on one side.
                if (n >= 3 && Depth(0) >= 0f) parts.Add(ring);
                return parts;
            }

            // Each chain runs along the outline from where it comes above the line to where it
            // goes below again.
            for (int i = first; i < first + n; i++)
            {
                if (Depth(i) < 0f) continue;
                if (Depth(i + n - 1) < 0f) chains.Add(new List<float3> { CutAt(i + n - 1, i) });
                chains[chains.Count - 1].Add(ring[i % n]);
                if (Depth(i + 1) < 0f) chains[chains.Count - 1].Add(CutAt(i, i + 1));
            }

            // Sorted along the line, the ends of the chains bound the pieces of the line inside
            // the ring two by two, and those pieces close the parts.
            var ends = new List<(float along, int chain, bool isStart)>();
            var side = new float2(-direction.y, direction.x);
            for (int c = 0; c < chains.Count; c++)
            {
                ends.Add((math.dot(chains[c][0].xz - origin, side), c, true));
                ends.Add((math.dot(chains[c][chains[c].Count - 1].xz - origin, side), c, false));
            }
            ends.Sort((a, b) => a.along.CompareTo(b.along));
            var next = new int[chains.Count];
            for (int e = 0; e < ends.Count; e += 2)
            {
                if (ends[e].isStart == ends[e + 1].isStart)
                {
                    // Two ends in one place came out in the wrong order.
                    parts.Add(ClipAbove(ring, origin, direction, offset));
                    return parts;
                }
                var (from, to) = ends[e].isStart ? (ends[e + 1], ends[e]) : (ends[e], ends[e + 1]);
                next[from.chain] = to.chain;
            }
            var used = new bool[chains.Count];
            for (int c = 0; c < chains.Count; c++)
            {
                if (used[c]) continue;
                var part = new List<float3>();
                for (int k = c; !used[k]; k = next[k])
                {
                    used[k] = true;
                    part.AddRange(chains[k]);
                }
                parts.Add(part);
            }
            return parts;

            float Depth(int i) => math.dot(ring[i % n].xz - origin, direction) - offset;
            float3 CutAt(int a, int b) => math.lerp(ring[a % n], ring[b % n], Depth(a) / (Depth(a) - Depth(b)));
        }

        private static void AddIfVisible(List<float3> bar, List<List<float3>> bars)
        {
            if (bar.Count < 3) return;
            if (math.abs(PolygonUtils.SignedAreaXZ(bar)) < kMinBarAreaM2) return;
            bars.Add(bar);
        }
    }
}
