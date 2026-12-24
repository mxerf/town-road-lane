using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;
using TownRoadLane.Components;
using static TownRoadLane.Geometry.PolygonUtils;

namespace TownRoadLane.Geometry
{
    /// <summary>Turns the corners of a fill area into its outline: edges along a marking line or a
    /// roundabout ring follow the curve.</summary>
    public static class AreaOutline
    {
        /// <summary>The outline through these corners. With <paramref name="detectCurves"/>
        /// off only the edges saved as <see cref="AreaEdgeKind.LineBezier"/> are curved, as before
        /// curves were detected. <paramref name="addedCurves"/> reports whether detection put
        /// points on an edge that the saved kind alone would have left straight.</summary>
        public static List<float3> Build(float3[] anchors, MarkingAreaVertex[] avs, List<MarkingEndpoint> endpoints,
                                         MarkingLine[] lines, float3 nodeCentre, bool detectCurves, out bool addedCurves)
        {
            addedCurves = false;
            int n = anchors.Length;
            // Each anchor, followed by the interior points of a curved edge.
            var ring = new List<float3>(n * 4);
            for (int v = 0; v < n; v++)
            {
                ring.Add(anchors[v]);
                var from = avs[v];
                var to = avs[(v + 1) % n];
                bool savedAsLine = from.edgeToNext == AreaEdgeKind.LineBezier;
                if (!detectCurves && !savedAsLine) continue;

                int before = ring.Count;
                // A line joining the two anchors wins over the ring arc, also when it is
                // straight: the fill then ends exactly on the painted line.
                if (TryFindSharedLine(from, to, endpoints, lines, out _, out var bez, out float tFrom, out float tTo))
                {
                    SampleCurvedEdge(bez, tFrom, tTo, ring);
                    if (!savedAsLine && ring.Count > before) addedCurves = true;
                }
                else if (detectCurves
                         && from.kind == AreaAnchorKind.LaneEndpoint && to.kind == AreaAnchorKind.LaneEndpoint)
                {
                    int a = MarkingEndpointExtractor.ResolveEndpointIndex(endpoints, from);
                    int b = MarkingEndpointExtractor.ResolveEndpointIndex(endpoints, to);
                    if (a >= 0 && b >= 0 && SampleRingArc(nodeCentre, endpoints[a], endpoints[b], ring) && ring.Count > before)
                        addedCurves = true;
                }
            }

            // Merge consecutive points closer than 5 cm (coincident anchors, tiny edges).
            for (int i = ring.Count - 1; i > 0; i--)
                if (DistSqXZ(ring[i], ring[i - 1]) < 0.0025f) ring.RemoveAt(i);
            if (ring.Count > 1 && DistSqXZ(ring[0], ring[ring.Count - 1]) < 0.0025f)
                ring.RemoveAt(ring.Count - 1);
            return ring;
        }

        // An arc gets a point at least every 10 degrees, and more often on a wide ring so the
        // straight pieces never stray more than kArcSagittaM from the circle. The lower bound
        // keeps a very wide ring from flooding the outline with points.
        private const float kArcMaxStepRad = 10f * math.PI / 180f;
        private const float kArcMinStepRad = 4f * math.PI / 180f;
        private const float kArcSagittaM = 0.04f;

        /// <summary>Appends the interior points of the arc between two roundabout ring dots,
        /// without the dots themselves, going the shorter way round. Returns false, appending
        /// nothing, unless both are ring dots on the same ring boundary; the edge is then a
        /// straight chord. <paramref name="centre"/> is the node position, which is the centre
        /// of the ring (see <see cref="RingGeometry"/>). Shared by the tool's preview and
        /// <see cref="Build"/>.
        ///
        /// Only the two dot positions and the centre are used, not the ring itself, so nothing
        /// has to be read from the node's lanes here and the arc always ends exactly on the
        /// anchors.</summary>
        public static bool SampleRingArc(float3 centre, MarkingEndpoint from, MarkingEndpoint to, List<float3> into)
        {
            if (!from.isRing || !to.isRing) return false;
            if (RingGeometry.BoundaryOfGap(from.gapIndex) != RingGeometry.BoundaryOfGap(to.gapIndex)) return false;

            float2 a = from.position.xz - centre.xz;
            float2 b = to.position.xz - centre.xz;
            float ra = math.length(a), rb = math.length(b);
            if (ra < 0.5f || rb < 0.5f) return false;

            float angleA = math.atan2(a.y, a.x);
            // Signed sweep in (-pi, pi]: the shorter way round. Two dots exactly opposite each
            // other go ascending, which is as good as the other way.
            float sweep = math.atan2(b.y, b.x) - angleA;
            if (sweep > math.PI) sweep -= 2f * math.PI;
            else if (sweep <= -math.PI) sweep += 2f * math.PI;

            float r = math.max(ra, rb);
            float step = math.clamp(2f * math.acos(math.saturate(1f - kArcSagittaM / r)), kArcMinStepRad, kArcMaxStepRad);
            int pieces = (int)math.ceil(math.abs(sweep) / step - 1e-3f);
            for (int s = 1; s < pieces; s++)
            {
                float f = s / (float)pieces;
                float angle = angleA + sweep * f;
                // Both dots sit on the same circle, so the radius is constant up to rounding;
                // blending it and the height keeps the arc exact at both ends on a sloped ring.
                float radius = math.lerp(ra, rb, f);
                into.Add(new float3(centre.x + math.cos(angle) * radius,
                                    math.lerp(from.position.y, to.position.y, f),
                                    centre.z + math.sin(angle) * radius));
            }
            return true;
        }

        private static bool TryFindSharedLine(MarkingAreaVertex from, MarkingAreaVertex to,
                                              List<MarkingEndpoint> endpoints, MarkingLine[] lines,
                                              out int lineIndex, out Bezier4x3 bez, out float tFrom, out float tTo)
        {
            lineIndex = -1;
            bez = default;
            tFrom = 0f;
            tTo = 0f;
            for (int i = 0; i < lines.Length; i++)
            {
                if (!TryAnchorParamOnLine(from, i, lines, endpoints, out tFrom)) continue;
                if (!TryAnchorParamOnLine(to, i, lines, endpoints, out tTo)) continue;
                if (math.abs(tTo - tFrom) < 1e-4f) continue; // zero-length span
                if (!MarkingCurveBuilder.TryBuild(endpoints, lines[i], out bez)) continue;
                lineIndex = i;
                return true;
            }
            return false;
        }

        // Curved edges are sampled finely, then simplified with Douglas-Peucker so points remain
        // only where the curve actually bends. Extra points on straight stretches only add
        // near-degenerate triangles.
        private const float kFineSampleSpacingM = 0.75f;
        private const int kFineSampleMax = 48;
        private const float kSimplifyTolM = 0.06f;

        /// <summary>Appends the interior points of a curved edge from tFrom to tTo, without the
        /// endpoints. Shared by the tool's preview and <see cref="Build"/>, so the
        /// preview shows exactly what gets filled.</summary>
        public static void SampleCurvedEdge(Bezier4x3 bez, float tFrom, float tTo, List<float3> into)
        {
            var pFrom = MathUtils.Position(bez, tFrom);
            var pTo = MathUtils.Position(bez, tTo);
            float chord = math.sqrt(DistSqXZ(pFrom, pTo));
            int fine = math.clamp((int)math.ceil(chord / kFineSampleSpacingM), 1, kFineSampleMax);
            if (fine < 2) return;

            var pts = new List<float3>(fine + 1) { pFrom };
            for (int s = 1; s < fine; s++)
                pts.Add(MathUtils.Position(bez, math.lerp(tFrom, tTo, s / (float)fine)));
            pts.Add(pTo);

            var keep = new bool[pts.Count];
            SimplifyDP(pts, 0, pts.Count - 1, kSimplifyTolM, keep);
            for (int i = 1; i < pts.Count - 1; i++)
                if (keep[i]) into.Add(pts[i]);
        }

        /// <summary>Douglas-Peucker over pts[first..last] in XZ: marks interior points that
        /// deviate from the chord by more than tol. The endpoints are the caller's.</summary>
        private static void SimplifyDP(List<float3> pts, int first, int last, float tol, bool[] keep)
        {
            if (last - first < 2) return;
            float ax = pts[first].x, az = pts[first].z;
            float dx = pts[last].x - ax, dz = pts[last].z - az;
            float len = math.max(math.sqrt(dx * dx + dz * dz), 1e-6f);
            int worst = -1;
            float worstDist = tol;
            for (int i = first + 1; i < last; i++)
            {
                float dev = math.abs((pts[i].x - ax) * dz - (pts[i].z - az) * dx) / len;
                if (dev > worstDist) { worstDist = dev; worst = i; }
            }
            if (worst < 0) return;
            keep[worst] = true;
            SimplifyDP(pts, first, worst, tol, keep);
            SimplifyDP(pts, worst, last, tol, keep);
        }

        /// <summary>t parameter of an anchor on the given line's Bezier: a lane endpoint is the
        /// line's source (0) or target (1); a crossing contributes the parameter of whichever
        /// pair member matches. Corners never lie on a line.</summary>
        private static bool TryAnchorParamOnLine(MarkingAreaVertex av, int lineIndex, MarkingLine[] lines,
                                                 List<MarkingEndpoint> endpoints, out float t)
        {
            t = 0f;
            if (av.kind == AreaAnchorKind.LaneEndpoint)
            {
                int epIdx = MarkingEndpointExtractor.ResolveEndpointIndex(endpoints, av);
                if (epIdx < 0) return false;
                var ep = endpoints[epIdx];
                var ln = lines[lineIndex];
                if (ln.sourceEdge == ep.edge && ln.sourceGapIndex == ep.gapIndex) { t = 0f; return true; }
                if (ln.targetEdge == ep.edge && ln.targetGapIndex == ep.gapIndex) { t = 1f; return true; }
                return false;
            }
            if (av.kind == AreaAnchorKind.LineIntersection)
            {
                MarkingIntersectionExtractor.Unpack(av.refIndex, out int a, out int b, out _);
                if (lineIndex != a && lineIndex != b) return false;
                if (!MarkingIntersectionExtractor.TryResolveAnchor(endpoints, lines, av.refIndex, out var anchor)) return false;
                t = lineIndex == a ? anchor.tA : anchor.tB;
                return true;
            }
            return false;
        }
    }
}
