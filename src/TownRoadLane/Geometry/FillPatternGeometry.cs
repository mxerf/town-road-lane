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

            switch (spec.kind)
            {
                case FillPatternKind.Stripes:
                    AddStripes(outline, origin, Rotate(LongestEdgeDirection(outline), angle + math.radians(spec.rotation)), thickness, period, bars);
                    break;
                case FillPatternKind.Cross:
                    {
                        float2 along = Rotate(LongestEdgeDirection(outline), angle + math.radians(spec.rotation));
                        AddStripes(outline, origin, along, thickness, period, bars);
                        AddStripes(outline, origin, new float2(-along.y, along.x), thickness, period, bars);
                        break;
                    }
                case FillPatternKind.Chevrons:
                    AddChevrons(outline, origin, Rotate(TipDirection(outline, origin), math.radians(spec.rotation)), angle, thickness, period, bars);
                    break;
            }
        }

        /// <summary>Bars running along <paramref name="along"/>, repeating across it.</summary>
        private static void AddStripes(List<float3> outline, float2 origin, float2 along, float thickness, float period, List<List<float3>> bars)
        {
            float2 across = new float2(-along.y, along.x);
            Range(outline, origin, across, out float min, out float max);
            for (int k = (int)math.floor(min / period); k * period <= max && bars.Count < kMaxBars; k++)
            {
                float lo = k * period;
                var bar = ClipAbove(outline, origin, across, lo);
                bar = ClipAbove(bar, origin, -across, -(lo + thickness));
                AddIfVisible(bar, bars);
            }
        }

        /// <summary>
        /// V bars pointing along <paramref name="axis"/>. Each V is two arms, one on each side
        /// of the centre line through <paramref name="origin"/>; an arm is a slanted strip, so it
        /// is clipped like a stripe plus one more cut along the centre line.
        /// </summary>
        private static void AddChevrons(List<float3> outline, float2 origin, float2 axis, float sweep, float thickness, float period, List<List<float3>> bars)
        {
            float2 side = new float2(-axis.y, axis.x);
            for (int s = -1; s <= 1; s += 2)
            {
                // Unit normal of this side's arms. Moving out from the centre line the arm falls
                // back from the apex, which is what puts the apex in front.
                float2 normal = axis * math.cos(sweep) + side * (s * math.sin(sweep));
                var half = ClipAbove(outline, origin, side * s, -kArmOverlapM);
                if (half.Count < 3) continue;
                Range(half, origin, normal, out float min, out float max);
                for (int k = (int)math.floor(min / period); k * period <= max && bars.Count < kMaxBars; k++)
                {
                    float lo = k * period;
                    var bar = ClipAbove(half, origin, normal, lo);
                    bar = ClipAbove(bar, origin, -normal, -(lo + thickness));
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

        private static void AddIfVisible(List<float3> bar, List<List<float3>> bars)
        {
            if (bar.Count < 3) return;
            if (math.abs(PolygonUtils.SignedAreaXZ(bar)) < kMinBarAreaM2) return;
            bars.Add(bar);
        }
    }
}
