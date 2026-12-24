using System.Collections.Generic;
using System.Globalization;
using Unity.Entities;
using Unity.Mathematics;
using TownRoadLane.Components;
using TownRoadLane.Geometry;
using TownRoadLane.Utilities;

namespace TownRoadLane.Systems.Tool
{
    /// <summary>
    /// Roundabout routing. Two clicks on road dots of different roads of a roundabout would give
    /// one curve straight across the island. Instead they lay a chain of lines that enters the
    /// ring, follows one ring boundary in the direction traffic circulates, and leaves at the
    /// second road. Click order therefore picks the side: first dot to second dot, the way
    /// traffic would drive it.
    ///
    /// Every piece is an ordinary <see cref="MarkingLine"/>, so each can be restyled or deleted
    /// in the panel. The chain is not remembered as one object: clicking the same two dots again
    /// does not remove it. The drag preview still shows the direct curve; only the committed
    /// result is routed. Lines to or from a ring dot are left to the normal toggle.
    /// </summary>
    public partial class MarkingNodeToolSystem
    {
        // The chain joins the ring no closer than this to the two roads, which leaves room for
        // the entry and exit bends. Measured from the middle of each road's mouth.
        private const float kRingBendRoomRad = 20f * math.PI / 180f;
        // ... and no closer than this to the two clicked dots themselves. On a wide road at a
        // small ring a kerb dot is more than 20° from the middle of the mouth; without this the
        // first ring dot could be level with it or behind it, and the entry piece would run
        // against the traffic.
        private const float kRingDotClearRad = 10f * math.PI / 180f;
        // Ring dots are skipped while the arc between kept ones stays within this. Up to 90° one
        // cubic curve follows the circle to 0.00027 of the radius (4 mm at 16 m, 8 mm at 30 m);
        // beyond it the error grows quickly (see MarkingCurveBuilder.ResolveTravelTangents).
        private const float kRingMaxArcRad = 90f * math.PI / 180f;
        // MarkingSegmentEmissionSystem cannot draw more lines than this on one node.
        internal const int kMaxLinesPerNode = 64;

        /// <summary>Routes the pair around the ring. Returns false when this is not a case for
        /// routing (not a roundabout, a ring dot involved, same road, roads too close together),
        /// and the caller then toggles a plain line as on any junction.</summary>
        private bool TryRouteAroundRing(MarkingEndpoint src, MarkingEndpoint dst)
        {
            if (src.isRing || dst.isRing) return false;
            if (src.edge == dst.edge) return false;

            EntityManager em = EntityManager;
            Entity node = _selectedNode;
            RingGeometry ring = RingGeometry.TryRead(em, node, out _);
            if (ring == null) return false;
            if (!ring.TryGetArm(src.edge, out RingArm armA) || !ring.TryGetArm(dst.edge, out RingArm armB)) return false;

            // A direct line between the two dots (drawn before routing existed, or on a ring
            // too small to route) is still removed by clicking the pair again.
            if (em.HasBuffer<MarkingLine>(node) && LineExists(em.GetBuffer<MarkingLine>(node, isReadOnly: true), src, dst))
                return false;

            int boundary = ChooseRingBoundary(ring.radii.Length, Centredness(armA, src), Centredness(armB, dst));

            // Ring dots on that boundary between the two roads, in driving order.
            float total = RingGeometry.Sweep(armA.angle, armB.angle, ring.travelSign);
            // The stretch of ring the chain may use, as offsets from road A in driving direction.
            float firstAllowed = math.max(kRingBendRoomRad, OffsetFromArm(ring, armA, src) + kRingDotClearRad);
            float lastAllowed = math.min(total - kRingBendRoomRad, total + OffsetFromArm(ring, armB, dst) - kRingDotClearRad);
            var along = new List<(float offset, MarkingEndpoint ep)>();
            for (int i = 0; i < ring.dots.Count; i++)
            {
                if (ring.dots[i].boundary != boundary) continue;
                float offset = RingGeometry.Sweep(armA.angle, ring.dots[i].angle, ring.travelSign);
                if (offset < firstAllowed || offset > lastAllowed) continue;
                along.Add((offset, ring.dots[i].endpoint));
            }
            if (along.Count == 0) return false;   // roads too close together for a ring section
            along.Sort((x, y) => x.offset.CompareTo(y.offset));

            // Thin the ring dots: keep the first and last, and in between only those needed to
            // keep every hop within kRingMaxArcRad.
            var chain = new List<MarkingEndpoint> { src, along[0].ep };
            float lastKept = along[0].offset;
            for (int i = 1; i < along.Count; i++)
            {
                bool isLast = i == along.Count - 1;
                if (!isLast && along[i + 1].offset - lastKept <= kRingMaxArcRad) continue;
                chain.Add(along[i].ep);
                lastKept = along[i].offset;
            }
            chain.Add(dst);

            if (!em.HasBuffer<MarkingLine>(node)) em.AddBuffer<MarkingLine>(node);
            var lines = em.GetBuffer<MarkingLine>(node);

            int missing = 0;
            for (int i = 0; i + 1 < chain.Count; i++)
                if (!LineExists(lines, chain[i], chain[i + 1])) missing++;
            if (lines.Length + missing > kMaxLinesPerNode)
            {
                log.Warn($"tool: node #{node.Index} has {lines.Length} line(s); a routed line needs {missing} more and the limit is {kMaxLinesPerNode}. Drawing a plain line instead.");
                return false;
            }

            // The whole chain is one undo step. Taken here, past every "not a case for
            // routing" exit, so a click that falls through to the plain toggle records once.
            MarkingHistory.Record(em, node, MarkingEditKind.RouteAroundRing);
            for (int i = 0; i + 1 < chain.Count; i++)
            {
                MarkingEndpoint from = chain[i], to = chain[i + 1];
                if (LineExists(lines, from, to)) continue;
                lines.Add(new MarkingLine
                {
                    sourceEdge = from.edge,
                    sourceGapIndex = from.gapIndex,
                    targetEdge = to.edge,
                    targetGapIndex = to.gapIndex,
                    style = (int)_currentStyle,
                    curvature = MarkingCurveBuilder.AdaptivePullFactor(from, to),
                });
            }
            em.MarkUpdated(node);
            log.Info($"tool: routed node #{node.Index} around the ring: {chain.Count - 1} piece(s) along boundary {boundary} of {ring.radii.Length}, "
                + $"{math.degrees(total).ToString("F0", CultureInfo.InvariantCulture)}° in travel direction (sign {ring.travelSign}), {missing} new line(s)");
            return true;
        }

        /// <summary>
        /// Which ring boundary a routed line runs along. Index 0 is the island edge, the last
        /// index is the outer kerb, the ones between are the dividers between ring lanes.
        /// Centredness is where a dot sits across its road: 0 = on a kerb, 1 = on the centre line.
        ///
        /// The rule: the closer the two dots are to the middle of their roads, the closer the
        /// line runs to the island. Kerb dots follow the outer kerb, centre-line dots follow the
        /// island edge, lane dividers land on the ring's lane dividers in between. This is the
        /// one real design choice in routing and the place to tune it.
        /// </summary>
        private static int ChooseRingBoundary(int boundaryCount, float sourceCentredness, float targetCentredness)
        {
            float centredness = (sourceCentredness + targetCentredness) * 0.5f;
            int index = (int)math.round((1f - centredness) * (boundaryCount - 1));
            return math.clamp(index, 0, boundaryCount - 1);
        }

        /// <summary>How far round the ring a road dot is from the middle of its road's mouth, in
        /// driving direction: positive on the side traffic leaves the mouth toward, negative on
        /// the other. In (-π, π].</summary>
        private static float OffsetFromArm(RingGeometry ring, RingArm arm, MarkingEndpoint dot)
        {
            float2 fromCentre = dot.position.xz - ring.centre.xz;
            float offset = RingGeometry.Sweep(arm.angle, math.atan2(fromCentre.y, fromCentre.x), ring.travelSign);
            return offset > math.PI ? offset - 2f * math.PI : offset;
        }

        /// <summary>0 when the dot is on a kerb of its road's carriageway, 1 on its centre line.
        /// Measured across the road's own row of lane dots rather than its full width, which
        /// includes the pavements: otherwise a kerb dot would never count as fully on the kerb.</summary>
        private float Centredness(RingArm arm, MarkingEndpoint dot)
        {
            float2 across = arm.right.xz - arm.left.xz;
            float lenSq = math.lengthsq(across);
            if (lenSq < 1e-6f) return 0f;

            float uMin = float.MaxValue, uMax = float.MinValue;
            for (int i = 0; i < _endpoints.Count; i++)
            {
                MarkingEndpoint ep = _endpoints[i];
                if (ep.edge != arm.edge || ep.isRing) continue;
                float u = math.dot(ep.position.xz - arm.left.xz, across) / lenSq;
                uMin = math.min(uMin, u);
                uMax = math.max(uMax, u);
            }
            if (uMax - uMin < 1e-4f) return 0f;

            float uDot = math.dot(dot.position.xz - arm.left.xz, across) / lenSq;
            float f = math.saturate((uDot - uMin) / (uMax - uMin));
            return 1f - math.abs(2f * f - 1f);
        }

        internal static bool LineExists(DynamicBuffer<MarkingLine> lines, MarkingEndpoint a, MarkingEndpoint b)
        {
            for (int i = 0; i < lines.Length; i++)
            {
                MarkingLine l = lines[i];
                if ((LineStartsAt(l, a) && LineEndsAt(l, b)) || (LineStartsAt(l, b) && LineEndsAt(l, a))) return true;
            }
            return false;
        }
    }
}
