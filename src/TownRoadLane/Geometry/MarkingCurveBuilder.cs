using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Entities;
using Unity.Mathematics;
using TownRoadLane.Components;

namespace TownRoadLane.Geometry
{
    /// <summary>
    /// Builds the smooth Bezier between two marking endpoints. The drag preview, the emitted
    /// lane and the topology recompute all go through here, so the line the user sees while
    /// dragging is exactly the line that gets painted.
    /// </summary>
    public static class MarkingCurveBuilder
    {
        // Control-point offset = chord * pull factor along each endpoint's travel tangent.
        // 0.4 gives a softer arc than a true quarter circle, close to vanilla dividers. Each line
        // stores its own factor in MarkingLine.curvature (0 = straight chord).
        public const float kPullFactor = 0.4f;

        // Beyond ~0.8 the curve starts looping back on itself for short chords. The UI maps its
        // 0..100% stepper onto [0, kMaxPullFactor].
        public const float kMaxPullFactor = 0.8f;

        private const float kStraightPull = 1e-4f;

        private static Bezier4x3 Straight(float3 a, float3 b)
            => new Bezier4x3(a, math.lerp(a, b, 1f / 3f), math.lerp(a, b, 2f / 3f), b);

        public static Bezier4x3 Build(float3 a, float2 ta, float3 b, float2 tb)
            => Build(a, ta, b, tb, kPullFactor);

        /// <summary><paramref name="ringA"/> / <paramref name="ringB"/>: that end is a dot on a
        /// roundabout ring (<see cref="MarkingEndpoint.isRing"/>), see ResolveTravelTangents.</summary>
        public static Bezier4x3 Build(float3 a, float2 ta, float3 b, float2 tb, float pullFactor, bool ringA = false, bool ringB = false)
        {
            // Zero curvature is a straight line. Its control points go at thirds of the chord:
            // putting them on the end points instead leaves the curve without a direction at
            // its ends, and such a line does not draw.
            if (pullFactor <= kStraightPull) return Straight(a, b);
            float chord = math.distance(a, b);
            float pull = chord * math.clamp(pullFactor, 0f, kMaxPullFactor);
            ResolveTravelTangents(a, ta, b, tb, chord, ringA, ringB, out float3 ta3, out float3 tb3);
            return new Bezier4x3(a, a + ta3 * pull, b + tb3 * pull, b);
        }

        /// <summary>Starting pull factor for a new line: the control offset that best approximates
        /// a circular arc matching the endpoint tangents. <see cref="kPullFactor"/> is this
        /// formula's value at a 90° turn; sharper connections (diverging ramp lanes, gores) need a
        /// larger pull or the curve runs visibly flatter than the carriageway edge.</summary>
        public static float AdaptivePullFactor(float3 a, float2 ta, float3 b, float2 tb, bool ringA = false, bool ringB = false)
        {
            float chord = math.distance(a, b);
            if (chord <= 1e-4f) return kPullFactor;
            ResolveTravelTangents(a, ta, b, tb, chord, ringA, ringB, out float3 ta3, out float3 tb3);
            float3 dirA = math.normalizesafe(ta3);
            float3 dirB = math.normalizesafe(-tb3); // travel direction at b (tb3 points backward)
            float cos = math.clamp(math.dot(dirA, dirB), -1f, 1f);
            float theta = math.acos(cos); // turn angle of the approximated arc
            if (theta < 1e-3f) return 1f / 3f; // straight-line limit of the formula below
            // Circular-arc approximation: control offset (4/3)·tan(θ/4)·R over chord 2·R·sin(θ/2).
            float f = (4f / 3f) * math.tan(theta * 0.25f) / (2f * math.sin(theta * 0.5f));
            return math.clamp(f, 0f, kMaxPullFactor);
        }

        public static float AdaptivePullFactor(MarkingEndpoint src, MarkingEndpoint dst)
            => AdaptivePullFactor(src.position, src.tangent, dst.position, dst.tangent, src.isRing, dst.isRing);

        // A line straight across the lanes: both dots face the same way (within this angle) and
        // the line between them runs square to that direction (within the same angle).
        private const float kAcrossLanesToleranceRad = 0.35f; // 20 degrees

        /// <summary>Starting curvature for a newly drawn line. A line straight across the lanes
        /// (stop line, crosswalk edge, a bar between two lane lines) starts straight: bending it
        /// along the road at both ends would only make it bulge. A line between two roads that
        /// leave the node side by side is the exception and starts curved. Every other line starts with
        /// <see cref="AdaptivePullFactor(MarkingEndpoint, MarkingEndpoint)"/>. The panel's
        /// curvature stepper can still bend or straighten either kind afterwards.</summary>
        public static float DefaultPullFactor(MarkingEndpoint src, MarkingEndpoint dst)
        {
            float2 chord = dst.position.xz - src.position.xz;
            float2 ta = math.normalizesafe(src.tangent), tb = math.normalizesafe(dst.tangent);
            float len = math.length(chord);
            if (len > 1e-4f && math.lengthsq(ta) > 0f && math.lengthsq(tb) > 0f)
            {
                chord /= len;
                float square = math.sin(kAcrossLanesToleranceRad);
                float heading = math.dot(ta, tb);
                bool sameHeading = math.abs(heading) >= math.cos(kAcrossLanesToleranceRad);
                // Two roads that leave the node side by side (a ramp splitting off) also have
                // dots that face the same way with the line square across them, but that line
                // is the nose of the gore between the roads and has to bend round it.
                bool goreNose = src.edge != dst.edge && heading > 0f;
                if (sameHeading && !goreNose && math.abs(math.dot(ta, chord)) <= square && math.abs(math.dot(tb, chord)) <= square)
                    return 0f;
            }
            return AdaptivePullFactor(src, dst);
        }

        // MarkingEndpoint.tangent points into the edge, away from the intersection. A curve across
        // the junction has to leave each dot the other way, so the tangent is normally negated.
        // A longitudinal pair on the same lane (a setback dot and its node-cap dot) is different:
        // one tangent already points at the partner, and negating it would loop the curve through
        // the intersection and back. So a tangent within 60° of the direction to the partner
        // (cos > 0.5) is kept as is. Lateral pairs (cos ≈ 0) and cross-junction pairs (cos < 0)
        // are still negated.
        //
        // A dot on a roundabout ring has no road to aim along. Its tangent runs along the circle,
        // and the curve leaves it along the circle on whichever side faces the other end. With
        // both ends of a ring-to-ring line aimed like that, AdaptivePullFactor's arc formula gives
        // the handle (4/3) * tan(arc / 4) * r, the best cubic for a circular arc: at the 90
        // degrees a routed piece covers at most it is off the circle by 0.00027 * r, which is
        // 4 mm at r = 16 m and 8 mm at 30 m. A road-to-ring line bends from the road onto the
        // ring; with the node's dot list at hand it gets the entry/exit shape of
        // TryBuildRingJoin instead of equal handles.
        private static void ResolveTravelTangents(float3 a, float2 ta, float3 b, float2 tb, float chord, bool ringA, bool ringB, out float3 ta3, out float3 tb3)
        {
            float3 abDir = chord > 1e-4f ? (b - a) / chord : float3.zero;
            ta3 = ResolveTravelTangent(ta, abDir, ringA);
            tb3 = ResolveTravelTangent(tb, -abDir, ringB);
        }

        private static float3 ResolveTravelTangent(float2 tangent, float3 towardPartner, bool isRing)
        {
            float3 t = new float3(tangent.x, 0f, tangent.y);
            if (isRing) return math.dot(t, towardPartner) >= 0f ? t : -t;
            return math.dot(t, towardPartner) <= 0.5f ? -t : t;
        }

        public static Bezier4x3 Build(MarkingEndpoint src, MarkingEndpoint dst)
            => Build(src, dst, kPullFactor);

        public static Bezier4x3 Build(MarkingEndpoint src, MarkingEndpoint dst, float pullFactor)
            => Build(src.position, src.tangent, dst.position, dst.tangent, pullFactor, src.isRing, dst.isRing);

        /// <summary>The curve between two dots of one node, given all of the node's dots. This
        /// is the overload to use wherever the dot list is at hand: with it a line between a road
        /// dot and a roundabout ring dot is shaped the way the game shapes its own entry and exit
        /// lanes (<see cref="TryBuildRingJoin"/>). Every other line comes out exactly as from
        /// <see cref="Build(MarkingEndpoint, MarkingEndpoint, float)"/>.</summary>
        public static Bezier4x3 Build(IReadOnlyList<MarkingEndpoint> endpoints, MarkingEndpoint src, MarkingEndpoint dst, float pullFactor)
        {
            if (src.isRing != dst.isRing && TryBuildRingJoin(endpoints, src, dst, pullFactor, out Bezier4x3 join)) return join;
            return Build(src, dst, pullFactor);
        }

        // A line that joins a road to the ring gets the entry/exit shape up to this sweep around
        // the ring. The game's own pieces end at 90 degrees; the ring handle grows with
        // tan(sweep / 2), and past 100 degrees the line would swing out more than a metre. A
        // routed piece stays below this; a manual line that goes further round keeps the plain
        // two-handle curve.
        private const float kRingJoinMaxSweepRad = 100f * math.PI / 180f;
        // Shares of the radial gap between the road dot and the ring boundary, from
        // LaneSystem.PresetCurve (smoothness 2: 2 * 0.425 and 2 * 0.075).
        private const float kRingJoinRoadHandle = 0.85f;
        private const float kRingJoinRingRelief = 0.15f;

        /// <summary>
        /// The entry or exit piece of a roundabout: from a road dot onto a ring dot, or back.
        ///
        /// The plain curve gives both ends the same handle length, chord * pull. Where a road
        /// meets the ring its dot is close to the ring boundary and aimed at the centre, so a
        /// handle of several metres puts the control point inside the boundary circle and the
        /// line dips into the ring lane before it comes back out to the dot: 1 to 3 m inside for
        /// a 30 to 45 degree piece, right across the game's own ring markings.
        ///
        /// The game's entry and exit lanes (LaneSystem.CreateRoundaboutCarLanes, PresetCurve)
        /// avoid that with unequal handles, and the same rule is used here:
        ///  - at the road, 0.85 of the radial gap between the road dot and the ring boundary, so
        ///    the control point stops short of the boundary circle;
        ///  - at the ring, R * tan(sweep / 2) less 0.15 of that gap, which is where the tangent of
        ///    the boundary circle at the ring dot meets the radius through the road dot. The line
        ///    then runs along the outside of the circle and touches it at the ring dot.
        /// With these the piece stays within about 0.15 m of the outside of its boundary.
        ///
        /// The centre and radius of the ring are not in a dot; they are worked out from two ring
        /// dots of the list. <paramref name="pullFactor"/> scales both handles relative to the
        /// line's default (<see cref="AdaptivePullFactor(MarkingEndpoint, MarkingEndpoint)"/>): a
        /// line whose curvature was never changed gets exactly this shape, whenever it was drawn,
        /// and the curvature control still flattens (0 = straight) or rounds it.
        /// </summary>
        private static bool TryBuildRingJoin(IReadOnlyList<MarkingEndpoint> endpoints, MarkingEndpoint src, MarkingEndpoint dst, float pullFactor, out Bezier4x3 bez)
        {
            bez = default;
            MarkingEndpoint ring = src.isRing ? src : dst;
            MarkingEndpoint road = src.isRing ? dst : src;
            if (!TryFindRingCircle(endpoints, ring, out float2 centre, out float radius)) return false;

            float2 toRoad = road.position.xz - centre;
            float2 toRing = ring.position.xz - centre;
            float sweep = math.abs(math.atan2(toRoad.x * toRing.y - toRoad.y * toRing.x, math.dot(toRoad, toRing)));
            if (sweep < 1e-3f || sweep > kRingJoinMaxSweepRad) return false;

            float chord = math.distance(src.position, dst.position);
            if (chord <= 1e-4f) return false;
            if (pullFactor <= kStraightPull) { bez = Straight(src.position, dst.position); return true; }
            ResolveTravelTangents(src.position, src.tangent, dst.position, dst.tangent, chord, src.isRing, dst.isRing, out float3 ta3, out float3 tb3);

            float gap = math.max(0f, math.length(toRoad) - radius);
            float roadHandle = kRingJoinRoadHandle * gap;
            // Never shorter than the handle of a plain arc over the same sweep (the game has the
            // same kind of floor), which matters only when the gap is large.
            float ringHandle = math.max(radius * math.tan(sweep * 0.5f) - kRingJoinRingRelief * gap,
                                        (4f / 3f) * math.tan(sweep * 0.25f) * radius);

            float adaptive = AdaptivePullFactor(src, dst);
            float scale = adaptive > 1e-4f ? math.clamp(pullFactor, 0f, kMaxPullFactor) / adaptive : 1f;
            roadHandle *= scale;
            ringHandle *= scale;

            float handleA = src.isRing ? ringHandle : roadHandle;
            float handleB = dst.isRing ? ringHandle : roadHandle;
            bez = new Bezier4x3(src.position, src.position + ta3 * handleA, dst.position + tb3 * handleB, dst.position);
            return true;
        }

        /// <summary>Centre and radius of the circle a ring dot is on. A ring dot's tangent runs
        /// along its circle, so the centre is on the line through the dot across its tangent;
        /// a second ring dot of the same node (any boundary: they share the centre) gives a
        /// second such line, and the two cross at the centre.</summary>
        private static bool TryFindRingCircle(IReadOnlyList<MarkingEndpoint> endpoints, MarkingEndpoint ring, out float2 centre, out float radius)
        {
            centre = default;
            radius = 0f;
            if (endpoints == null) return false;
            // Outward direction at the dot: RingGeometry sets tangent = (-dir.y, dir.x).
            float2 u = new float2(ring.tangent.y, -ring.tangent.x);
            float2 p = ring.position.xz;
            float bestCross = 0.2f;   // lines closer to parallel than about 12 degrees cross too vaguely
            bool found = false;
            for (int i = 0; i < endpoints.Count; i++)
            {
                MarkingEndpoint other = endpoints[i];
                if (!other.isRing) continue;
                float2 v = new float2(other.tangent.y, -other.tangent.x);
                float cross = u.x * v.y - u.y * v.x;
                if (math.abs(cross) <= bestCross) continue;
                // p - u * r = q - v * s; crossing both sides with v leaves r.
                float2 pq = p - other.position.xz;
                float r = (pq.x * v.y - pq.y * v.x) / cross;
                if (r < 1f) continue;
                bestCross = math.abs(cross);
                radius = r;
                centre = p - u * r;
                found = true;
            }
            return found;
        }

        /// <summary>Resolve the full Bezier for a MarkingLine on a given node. Returns false if
        /// either endpoint can't be matched against the node's current endpoint set (e.g. road
        /// was demolished after the line was saved).</summary>
        public static bool TryBuild(EntityManager em, Entity node, MarkingLine line, out Bezier4x3 bez)
        {
            bez = default;
            var endpoints = MarkingEndpointExtractor.Extract(em, node);
            if (!TryFind(endpoints, line.sourceEdge, line.sourceGapIndex, out var src)) return false;
            if (!TryFind(endpoints, line.targetEdge, line.targetGapIndex, out var dst)) return false;
            bez = Build(endpoints, src, dst, line.curvature);
            return true;
        }

        /// <summary>Same as the node overload, but reuses an already extracted endpoint list,
        /// which is cheaper when resolving many lines on one node.</summary>
        public static bool TryBuild(IReadOnlyList<MarkingEndpoint> endpoints, MarkingLine line, out Bezier4x3 bez)
        {
            bez = default;
            if (endpoints == null) return false;
            if (!TryFind(endpoints, line.sourceEdge, line.sourceGapIndex, out var src)) return false;
            if (!TryFind(endpoints, line.targetEdge, line.targetGapIndex, out var dst)) return false;
            bez = Build(endpoints, src, dst, line.curvature);
            return true;
        }

        private static bool TryFind(IReadOnlyList<MarkingEndpoint> endpoints, Entity edge, int gap, out MarkingEndpoint ep)
        {
            for (int i = 0; i < endpoints.Count; i++)
            {
                if (endpoints[i].edge == edge && endpoints[i].gapIndex == gap)
                {
                    ep = endpoints[i];
                    return true;
                }
            }
            ep = default;
            return false;
        }
    }
}
