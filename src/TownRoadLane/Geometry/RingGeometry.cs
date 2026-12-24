using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using TownRoadLane.Components;
// Game.Prefabs has authoring classes with the same names as these Game.Net components.
using SubLane = Game.Net.SubLane;
using CarLane = Game.Net.CarLane;
using SecondaryLane = Game.Net.SecondaryLane;

namespace TownRoadLane.Geometry
{
    /// <summary>One road joining the roundabout.</summary>
    public struct RingArm
    {
        public Entity edge;
        public float angle;   // direction of the arm's mouth seen from the centre, radians
        public float3 left;   // the two ends of the arm's cap, where it meets the node
        public float3 right;
        // Where the game's lanes from this road reach the ring lanes, and where its lanes to
        // this road leave them, read from the lanes themselves (RingGeometry.ReadJoins). The
        // sweeps are the lengths of the ring sections those lanes belong to, which is what the
        // game shapes them by. A sweep of 0: the road has no such lanes (one-way), or they
        // could not be read.
        public float entryJoinAngle;
        public float entrySweep;
        public float exitJoinAngle;
        public float exitSweep;
    }

    /// <summary>A dot's place on one of the game's painted lines.</summary>
    public struct RingGuideRef
    {
        public int guide;
        public float t;
    }

    /// <summary>One anchor dot on the ring.</summary>
    public struct RingDot
    {
        public MarkingEndpoint endpoint;
        // Guide dots only: where this dot is on the game's own lines (index into the ring's
        // guide curves, and the position t along that curve). Empty for the old circle dots.
        public List<RingGuideRef> onGuides;
        public int boundary;  // index into RingGeometry.radii
        public float angle;   // radians, same frame as RingArm.angle
    }

    /// <summary>
    /// The circulating part of a roundabout node, read from the game's own lanes.
    ///
    /// In the game a roundabout is a single node. The node owns the whole ring: the circulating
    /// lanes are its sub-lanes. LaneSystem places them on circles around Node.m_Position, in
    /// pieces of at most 90° between neighbouring roads. A ring lane is recognised by shape
    /// rather than by flags: its start, middle and end are all at the same distance from the
    /// node centre. Entry and exit lanes carry the same Roundabout flag but change radius, so
    /// they drop out. The ring lanes give the ring boundaries, from the island edge line (index
    /// 0) to the outer edge line (last index); a two-lane ring has 3. Each boundary is where the
    /// game paints its own line (see the notes in the class).
    ///
    /// Angles are atan2(z, x) around the node centre. "Ascending" means increasing angle.
    ///
    /// Ring dots are ordinary <see cref="MarkingEndpoint"/>s with <c>isRing</c> set. Their
    /// identity is (the edge of the arm they follow, <see cref="kRingGapBase"/> + boundary * 16
    /// + step), which is stable across save and load as long as the roads around the ring do
    /// not change.
    /// </summary>
    public sealed class RingGeometry
    {
        // First gapIndex used for ring dots. 0.. are lane gaps, 1000.. parking edges and 2000..
        // the setback row (see MarkingEndpointExtractor).
        public const int kRingGapBase = 3000;
        // gapIndex = kRingGapBase + boundary * kStepsPerBoundary + step.
        public const int kStepsPerBoundary = 16;

        // Dots are spaced so that neighbours are never further apart than this. A single cubic
        // curve follows a circle well up to about 90°, so two steps still make a clean arc.
        private const float kMaxStepRad = 50f * math.PI / 180f;

        // A lane counts as part of the ring when its radius varies by less than this.
        private const float kConcentricToleranceM = 0.75f;
        private const float kConcentricToleranceFraction = 0.04f;

        // Where the boundaries are, taken from the game's own code rather than measured:
        //
        // Lanes. LaneSystem.CreateRoundaboutCarLanes puts ring lane i on the circle
        // middleRadius + (i + 0.5) * spaceForLanes / totalLaneCount. The pitch is 4/3 of the lane
        // prefab width on an ordinary ring (GetRoundaboutLane adds m_Width * 1.3333334 per lane),
        // but spaceForLanes is the smallest value over all roads, so it can differ where roads of
        // different sizes meet. The lane circles are therefore read from the lane curves, and
        // nothing below assumes a pitch.
        //
        // Markings. SecondaryLaneSystem.CreateSecondaryLane draws
        //  - a line between two lanes on the Lerp of the two lane curves at
        //    leftWidth / (leftWidth + rightWidth): midway for equal lanes, and
        //  - a line along a lane with no neighbour (island edge, outer edge) on the lane curve
        //    offset by half the lane width, plus SecondaryLaneData.m_PositionOffset.x, which is 0
        //    on the game's marking prefabs.
        // "Width" is NetLaneData.m_Width + NodeLane.m_WidthOffset; the offset is 0 on a ring piece
        // (both of its ends use the ring's own lane prefab). So the edge lines are half a prefab
        // width from the lane centre, which is inside the lane's 2/3 share of the carriageway: on
        // a ring of 3 m lanes the island line is 0.5 m outside the island kerb.

        // Lane circles closer than this are the same ring lane (its pieces between the roads).
        // Ring lanes are never this close together: the narrowest pitch is over 2 m.
        private const float kSameLaneM = 1.0f;
        // Vanilla marking circles closer than this are the same line (log only).
        private const float kSameMarkingM = 0.1f;

        public float3 centre;
        public float[] radii;          // ascending: island edge line first, outer edge line last
        public float[] laneRadii;      // centre line of each ring lane, ascending
        public float[] laneWidths;     // marking width of each ring lane (prefab width + node offset)
        public float islandRadius;     // the island kerb (EdgeNodeGeometry.m_MiddleRadius); 0 if unknown
        // Circles the game's own markings on this node lie on right now. Empty when they are
        // hidden. Only for the log: dots must not move when the vanilla markings come and go.
        public float[] vanillaMarkingRadii = new float[0];
        public int travelSign;         // +1 when traffic circulates with ascending angle, else -1
        public readonly List<RingArm> arms = new List<RingArm>(6);   // sorted by angle
        public readonly List<RingDot> dots = new List<RingDot>(32);
        public int ringLaneCount;
        public int roundaboutLaneCount;
        // Every piece of ring lane: x = start angle, y = end angle, in driving order.
        private readonly List<float2> _sections = new List<float2>(16);
        // Every other roundabout lane: start radius, start angle, end radius, end angle.
        private readonly List<float4> _joinLaneEnds = new List<float4>(32);
        private const float kSameJoinRad = 1.5f * math.PI / 180f;

        private readonly List<float3> _heightSamples = new List<float3>(64);

        // Guide dots. The game does not paint circles on a roundabout: wherever the roads carry
        // more lanes than the ring, the island is small or two roads are close, its dividers
        // and edge lines spiral in from a road or out to the next one. So the dots are not put
        // on computed circles; they are put on the lines the game paints, read from the node's
        // own marking lanes (SecondaryLane sub-lanes that are not the user's). Those lanes are
        // there whenever the node has been generated by CustomSecondaryLaneSystem, shown or
        // hidden (it keeps them as hidden lanes on a roundabout with MarkingOverride.HideAll).
        //
        // A dot goes at each end of every painted line, and in the middle of a long one. Ends
        // that meet become one dot. Its identity is geometric, so it does not depend on the
        // order of the lanes: gapIndex = kGuideGapBase + radiusBin * kGuideAngleBins + angleBin,
        // where the angle is measured from the arm the dot follows (the arm at the next lower
        // angle). A saved id that matches no dot exactly is taken to the nearest dot
        // (TryLocateSaved), which also carries lines saved with the old circle ids across.
        public const int kGuideGapBase = 10000;
        private const float kGuideRadiusBinM = 0.5f;
        private const int kGuideAngleBins = 720;                 // 0.5 degrees
        private const float kGuideMergeM = 0.75f;                // ends closer than this are one dot
        private const float kGuideMinLengthM = 0.3f;
        private const float kGuideMidMinLengthM = 12f;           // lines this long get a middle dot
        public const float kGuideSavedMatchM = 1.0f;             // a guide id to its dot
        public const float kCircleSavedMatchM = 4.0f;            // an old circle id to a guide dot
        public readonly List<Bezier4x3> guides = new List<Bezier4x3>(64);
        private readonly List<float> _guideLengths = new List<float>(64);
        public bool usesGuides;

        public static bool IsRingGap(int gapIndex) => gapIndex >= kRingGapBase;

        /// <summary>Ring boundary (index into <see cref="radii"/>) a ring dot's gapIndex stands
        /// for. Only meaningful when <see cref="IsRingGap"/> is true.</summary>
        public static int BoundaryOfGap(int gapIndex) => (gapIndex - kRingGapBase) / kStepsPerBoundary;

        /// <summary>Angular distance from <paramref name="from"/> to <paramref name="to"/>
        /// going in direction <paramref name="sign"/> (+1 ascending, -1 descending), in
        /// [0, 2π).</summary>
        public static float Sweep(float from, float to, int sign)
        {
            float d = (to - from) * sign;
            d %= 2f * math.PI;
            if (d < 0f) d += 2f * math.PI;
            return d;
        }

        public bool TryGetArm(Entity edge, out RingArm arm)
        {
            for (int i = 0; i < arms.Count; i++)
                if (arms[i].edge == edge) { arm = arms[i]; return true; }
            arm = default;
            return false;
        }

        /// <summary>One line for the log: what was read from the node. The first in-game test of
        /// a roundabout is read from this. "boundaries" are where the dots are; "vanilla markings"
        /// are the circles the game's own lines are on, and each boundary should have one of
        /// them within a few centimetres.</summary>
        public string Describe(Entity node)
        {
            var sb = new StringBuilder(320);
            sb.Append("roundabout node #").Append(node.Index).Append(": ")
              .Append(ringLaneCount).Append(" ring lane(s) of ").Append(roundaboutLaneCount)
              .Append(" roundabout lane(s), lane centres [");
            for (int i = 0; i < laneRadii.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(F2(laneRadii[i])).Append(" (w ").Append(F2(laneWidths[i])).Append(')');
            }
            sb.Append("] m, island kerb ").Append(islandRadius > 0f ? F2(islandRadius) : "?")
              .Append(" m, boundaries at [");
            AppendList(sb, radii);
            sb.Append("] m, vanilla markings at [");
            if (vanillaMarkingRadii.Length == 0) sb.Append("none on the node");
            else AppendList(sb, vanillaMarkingRadii);
            sb.Append("] m, ").Append(arms.Count).Append(" arm(s), ")
              .Append(dots.Count).Append(" ring dot(s)")
              .Append(usesGuides ? " on " + guides.Count.ToString(CultureInfo.InvariantCulture) + " game line(s)" : " on circles (no marking lanes on the node)")
              .Append(", travel sign ").Append(travelSign);
            return sb.ToString();
        }

        private static string F2(float v) => v.ToString("F2", CultureInfo.InvariantCulture);

        private static void AppendList(StringBuilder sb, float[] values)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(F2(values[i]));
            }
        }

        /// <summary>Reads the ring of <paramref name="node"/>. Returns null when the node is not a
        /// roundabout, or when its roads are not ready yet (the first frames after a load).
        /// <paramref name="diagnostic"/> is set when the node is a roundabout but no ring could
        /// be read from its lanes.</summary>
        public static RingGeometry TryRead(EntityManager em, Entity node, out string diagnostic)
        {
            diagnostic = null;
            if (node == Entity.Null || !em.HasComponent<Node>(node)) return null;
            // The game keeps this component on every roundabout node (NetComponentsSystem adds
            // and removes it from the node compositions of the connected roads). Checking it
            // first keeps ordinary junctions, which are extracted far more often, cheap.
            if (!em.HasComponent<Game.Net.Roundabout>(node)) return null;
            if (!em.HasBuffer<SubLane>(node) || !em.HasBuffer<ConnectedEdge>(node)) return null;

            var ring = new RingGeometry { centre = em.GetComponentData<Node>(node).m_Position };
            var lanes = new List<float2>(8);      // x = radius of the lane's centre line, y = width
            var markings = new List<float>(8);
            float travel = 0f;
            float minSeen = float.MaxValue, maxSeen = 0f;

            var subLanes = em.GetBuffer<SubLane>(node, isReadOnly: true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                if (!em.HasComponent<Curve>(lane)) continue;
                if (em.HasComponent<SecondaryLane>(lane))
                {
                    // A marking. The game's own that run along the ring are noted for the log, to
                    // check the boundaries against; the user's lines (tagged TRLSegmentLink) are
                    // on the boundaries by construction and would prove nothing.
                    if (!em.HasComponent<TRLSegmentLink>(lane)
                        && TryGetRingRadius(em.GetComponentData<Curve>(lane).m_Bezier, ring.centre, out float markingRadius, out float markingMin, out float markingMax)
                        && markingMax - markingMin <= kSameMarkingM)
                        markings.Add(markingRadius);
                    if (!em.HasComponent<TRLSegmentLink>(lane))
                    {
                        Curve guide = em.GetComponentData<Curve>(lane);
                        if (guide.m_Length >= kGuideMinLengthM)
                        {
                            ring.guides.Add(guide.m_Bezier);
                            ring._guideLengths.Add(guide.m_Length);
                        }
                    }
                    continue;
                }
                if (!em.HasComponent<CarLane>(lane)) continue;
                if ((em.GetComponentData<CarLane>(lane).m_Flags & CarLaneFlags.Roundabout) == 0) continue;
                // A master lane is the invisible container of a lane group; its slaves are the
                // real lanes. Secondary lanes are markings.
                if (em.HasComponent<MasterLane>(lane)) continue;
                ring.roundaboutLaneCount++;

                Bezier4x3 curve = em.GetComponentData<Curve>(lane).m_Bezier;
                bool concentric = TryGetRingRadius(curve, ring.centre, out float r, out float rMin, out float rMax);
                minSeen = math.min(minSeen, rMin);
                maxSeen = math.max(maxSeen, rMax);
                if (!concentric)
                {
                    float2 ja = curve.a.xz - ring.centre.xz, jd = curve.d.xz - ring.centre.xz;
                    ring._joinLaneEnds.Add(new float4(math.length(ja), math.atan2(ja.y, ja.x), math.length(jd), math.atan2(jd.y, jd.x)));
                    continue;
                }

                // The width the game's marking code uses for this lane (see the notes above).
                float width = 0f;
                if (em.HasComponent<PrefabRef>(lane))
                {
                    Entity prefab = em.GetComponentData<PrefabRef>(lane).m_Prefab;
                    if (em.HasComponent<NetLaneData>(prefab)) width = em.GetComponentData<NetLaneData>(prefab).m_Width;
                }
                if (width <= 0f) continue;
                if (em.HasComponent<NodeLane>(lane))
                {
                    float2 offset = em.GetComponentData<NodeLane>(lane).m_WidthOffset;
                    width = math.max(0.1f, width + (offset.x + offset.y) * 0.5f);
                }

                ring.ringLaneCount++;
                lanes.Add(new float2(r, width));
                // Which way round the lane runs: the sign of (start - centre) x (end - centre).
                // Summed over the ring lanes, so left- and right-hand traffic need no special case.
                float2 a = curve.a.xz - ring.centre.xz, d = curve.d.xz - ring.centre.xz;
                travel += a.x * d.y - a.y * d.x;
                ring._sections.Add(new float2(math.atan2(a.y, a.x), math.atan2(d.y, d.x)));
                for (int s = 0; s <= 4; s++) ring._heightSamples.Add(MathUtils.Position(curve, s * 0.25f));
            }

            if (ring.ringLaneCount == 0)
            {
                // Right after a load the lanes are there but may not all be usable yet; only
                // report when there really were roundabout lanes and none passed the shape test.
                if (ring.roundaboutLaneCount > 0)
                    diagnostic = $"roundabout node #{node.Index} has {ring.roundaboutLaneCount} roundabout lane(s) but none is concentric with the node centre "
                        + $"(radii seen {minSeen.ToString("F1", CultureInfo.InvariantCulture)}..{maxSeen.ToString("F1", CultureInfo.InvariantCulture)} m); no ring dots";
                return null;
            }

            ring.travelSign = travel >= 0f ? 1 : -1;
            ring.ComputeBoundaries(lanes);
            ring.vanillaMarkingRadii = Distinct(markings, kSameMarkingM);

            // The arms. All of them must be ready, otherwise the sectors between them are wrong.
            // Returning nothing then makes every ring line fail to resolve, and the callers'
            // "edge alive but unready" check defers instead of rewriting saved data.
            var connected = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edgeEntity = connected[i].m_Edge;
                if (!em.HasComponent<Edge>(edgeEntity)) continue;
                var edge = em.GetComponentData<Edge>(edgeEntity);
                bool nodeIsStart = edge.m_Start == node;
                if (!nodeIsStart && edge.m_End != node) continue;   // attached mid-edge, not an arm
                if (!MarkingEndpointExtractor.IsEdgeExtractionReady(em, edgeEntity)) return null;

                // The island kerb, for the log. LaneSystem.GetNodeConnectPositions takes the
                // largest value over the roads as the ring's middleRadius.
                if (nodeIsStart && em.HasComponent<StartNodeGeometry>(edgeEntity))
                    ring.islandRadius = math.max(ring.islandRadius, em.GetComponentData<StartNodeGeometry>(edgeEntity).m_Geometry.m_MiddleRadius);
                else if (!nodeIsStart && em.HasComponent<EndNodeGeometry>(edgeEntity))
                    ring.islandRadius = math.max(ring.islandRadius, em.GetComponentData<EndNodeGeometry>(edgeEntity).m_Geometry.m_MiddleRadius);

                var geom = em.GetComponentData<EdgeGeometry>(edgeEntity);
                // m_Start begins at the start node (.a); m_End ends at the end node (.d).
                float3 left = nodeIsStart ? geom.m_Start.m_Left.a : geom.m_End.m_Left.d;
                float3 right = nodeIsStart ? geom.m_Start.m_Right.a : geom.m_End.m_Right.d;
                float2 mouth = (left.xz + right.xz) * 0.5f - ring.centre.xz;
                ring.arms.Add(new RingArm { edge = edgeEntity, angle = math.atan2(mouth.y, mouth.x), left = left, right = right });
            }
            if (ring.arms.Count == 0) return null;
            ring.arms.Sort((x, y) => x.angle.CompareTo(y.angle));

            ring.ReadJoins();
            if (ring.guides.Count > 0) ring.PlaceGuideDots();
            else ring.PlaceDots();
            return ring;
        }

        private bool OnRingLane(float radius)
        {
            for (int l = 0; l < laneRadii.Length; l++)
                if (math.abs(radius - laneRadii[l]) < kSameLaneM) return true;
            return false;
        }

        private static float AngleApart(float a, float b)
        {
            float d = Sweep(a, b, 1);
            return d > math.PI ? 2f * math.PI - d : d;
        }

        /// <summary>The ring section that ends (or starts) at an angle, and how far round it
        /// goes. The game cuts the ring between two roads into sections of at most 90 degrees
        /// and shapes each entry and exit lane by the length of its own section.</summary>
        private bool TryFindSection(float angle, bool atEnd, out float sweep)
        {
            for (int s = 0; s < _sections.Count; s++)
            {
                if (AngleApart(atEnd ? _sections[s].y : _sections[s].x, angle) > kSameJoinRad) continue;
                sweep = Sweep(_sections[s].x, _sections[s].y, travelSign);
                if (sweep > 1e-3f && sweep < math.PI) return true;
            }
            sweep = 0f;
            return false;
        }

        /// <summary>
        /// The road a lane end belongs to, given as (distance from the centre, angle). A lane
        /// starts or ends on its own road's cap, so the road is the one whose cap is nearest.
        /// The angle of the arm's mouth is not enough: it is taken at the middle of the cap,
        /// and an outer lane of a wide road can be closer in angle to a narrow road next to it.
        /// </summary>
        private int NearestArm(float radius, float angle)
        {
            float2 point = centre.xz + new float2(math.cos(angle), math.sin(angle)) * radius;
            int best = 0;
            float bestDistance = float.MaxValue;
            for (int a = 0; a < arms.Count; a++)
            {
                float2 capStart = arms[a].left.xz, cap = arms[a].right.xz - capStart;
                float capLengthSq = math.lengthsq(cap);
                float t = capLengthSq > 1e-6f ? math.saturate(math.dot(point - capStart, cap) / capLengthSq) : 0f;
                float distance = math.distancesq(point, capStart + cap * t);
                if (distance < bestDistance) { bestDistance = distance; best = a; }
            }
            return best;
        }

        /// <summary>
        /// Fills in each arm's entry and exit joins from the game's lanes. An entry lane starts
        /// on a road and ends on a ring lane, at the end of a ring section; an exit lane starts
        /// on a ring lane at the start of a section and ends on a road. Lanes that touch the
        /// ring anywhere else (the outer turning lane, which only brushes the ring halfway
        /// round) match no section and are left out.
        /// </summary>
        private void ReadJoins()
        {
            // Lane-change pieces run from one ring lane to the next over a whole section too.
            for (int j = 0; j < _joinLaneEnds.Count; j++)
            {
                float4 lane = _joinLaneEnds[j];
                if (OnRingLane(lane.x) && OnRingLane(lane.z)) _sections.Add(new float2(lane.y, lane.w));
            }
            for (int j = 0; j < _joinLaneEnds.Count; j++)
            {
                float4 lane = _joinLaneEnds[j];
                bool startOn = OnRingLane(lane.x), endOn = OnRingLane(lane.z);
                if (startOn == endOn) continue;
                if (endOn)
                {
                    if (!TryFindSection(lane.w, atEnd: true, out float sweep)) continue;
                    int a = NearestArm(lane.x, lane.y);
                    RingArm arm = arms[a];
                    if (arm.entrySweep > 0f) continue;
                    arm.entryJoinAngle = lane.w;
                    arm.entrySweep = sweep;
                    arms[a] = arm;
                }
                else
                {
                    if (!TryFindSection(lane.y, atEnd: false, out float sweep)) continue;
                    int a = NearestArm(lane.z, lane.w);
                    RingArm arm = arms[a];
                    if (arm.exitSweep > 0f) continue;
                    arm.exitJoinAngle = lane.y;
                    arm.exitSweep = sweep;
                    arms[a] = arm;
                }
            }
        }

        /// <summary>True when the curve runs along a circle around <paramref name="centre"/>: its
        /// start, middle and end are at the same distance from it.</summary>
        private static bool TryGetRingRadius(Bezier4x3 curve, float3 centre, out float radius, out float rMin, out float rMax)
        {
            float r0 = math.distance(curve.a.xz, centre.xz);
            float r1 = math.distance(MathUtils.Position(curve, 0.5f).xz, centre.xz);
            float r2 = math.distance(curve.d.xz, centre.xz);
            rMin = math.min(r0, math.min(r1, r2));
            rMax = math.max(r0, math.max(r1, r2));
            radius = (r0 + r1 + r2) / 3f;
            return rMax - rMin <= math.max(kConcentricToleranceM, radius * kConcentricToleranceFraction);
        }

        /// <summary>The boundaries, from the ring lanes (x = centre-line radius, y = width):
        /// one more than there are lanes. Index 0 is the island edge line, the last index the
        /// outer edge line, and those between are the dividers, each where the game paints its
        /// own (see the notes at the top of the class).</summary>
        private void ComputeBoundaries(List<float2> lanes)
        {
            // The pieces of one ring lane between the roads share a circle: merge them.
            lanes.Sort((x, y) => x.x.CompareTo(y.x));
            var radiusList = new List<float>(4);
            var widthList = new List<float>(4);
            int i = 0;
            while (i < lanes.Count)
            {
                float2 sum = lanes[i];
                int n = 1;
                while (i + n < lanes.Count && lanes[i + n].x - lanes[i].x < kSameLaneM) { sum += lanes[i + n]; n++; }
                radiusList.Add(sum.x / n);
                widthList.Add(sum.y / n);
                i += n;
            }
            laneRadii = radiusList.ToArray();
            laneWidths = widthList.ToArray();

            int count = laneRadii.Length;
            radii = new float[count + 1];
            radii[0] = laneRadii[0] - laneWidths[0] * 0.5f;
            for (int l = 0; l + 1 < count; l++)
            {
                float share = laneWidths[l] / (laneWidths[l] + laneWidths[l + 1]);
                radii[l + 1] = math.lerp(laneRadii[l], laneRadii[l + 1], share);
            }
            radii[count] = laneRadii[count - 1] + laneWidths[count - 1] * 0.5f;
        }

        private static float[] Distinct(List<float> values, float tolerance)
        {
            values.Sort();
            var distinct = new List<float>(values.Count);
            int i = 0;
            while (i < values.Count)
            {
                float sum = values[i];
                int n = 1;
                while (i + n < values.Count && values[i + n] - values[i] < tolerance) { sum += values[i + n]; n++; }
                distinct.Add(sum / n);
                i += n;
            }
            return distinct.ToArray();
        }

        /// <summary>Dots on every boundary: one in front of each arm, then evenly spaced steps
        /// toward the next arm (ascending angle). On the outer kerb the dot in front of an arm
        /// would sit in the arm's mouth, where there is no kerb, so it is left out.</summary>
        private void PlaceDots()
        {
            int last = radii.Length - 1;
            for (int a = 0; a < arms.Count; a++)
            {
                RingArm arm = arms[a];
                float sector = arms.Count == 1 ? 2f * math.PI : Sweep(arm.angle, arms[(a + 1) % arms.Count].angle, 1);
                if (sector < 1e-3f) sector = 2f * math.PI;
                int steps = math.clamp((int)math.ceil(sector / kMaxStepRad), 1, kStepsPerBoundary);
                float step = sector / steps;
                for (int b = 0; b <= last; b++)
                {
                    for (int k = 0; k < steps; k++)
                    {
                        if (k == 0 && b == last && last > 0) continue;
                        float angle = arm.angle + k * step;
                        float2 dir = new float2(math.cos(angle), math.sin(angle));
                        float3 pos = new float3(centre.x + dir.x * radii[b], 0f, centre.z + dir.y * radii[b]);
                        pos.y = HeightAt(pos);
                        dots.Add(new RingDot
                        {
                            boundary = b,
                            angle = angle,
                            endpoint = new MarkingEndpoint
                            {
                                edge = arm.edge,
                                gapIndex = kRingGapBase + b * kStepsPerBoundary + k,
                                position = pos,
                                // Along the circle, ascending. MarkingCurveBuilder picks the
                                // sign per line, toward the other end.
                                tangent = new float2(-dir.y, dir.x),
                                isRing = true,
                            },
                        });
                    }
                }
            }
        }

        private struct GuidePoint
        {
            public float3 position;
            public float2 tangent;
            public List<RingGuideRef> refs;
        }

        /// <summary>Dots on the game's own lines: see the notes at the guide fields.</summary>
        private void PlaceGuideDots()
        {
            usesGuides = true;
            // A fixed order, whatever order the node holds its lanes in, so that the dot an
            // end is merged into is the same on every read.
            var order = new List<int>(guides.Count);
            for (int g = 0; g < guides.Count; g++) order.Add(g);
            order.Sort((x, y) =>
            {
                Bezier4x3 p = guides[x], q = guides[y];
                int c = p.a.x.CompareTo(q.a.x);
                if (c == 0) c = p.a.z.CompareTo(q.a.z);
                if (c == 0) c = p.d.x.CompareTo(q.d.x);
                if (c == 0) c = p.d.z.CompareTo(q.d.z);
                return c;
            });

            var points = new List<GuidePoint>(guides.Count * 2);
            for (int pass = 0; pass < 2; pass++)       // ends first, so a middle joins an end
            {
                for (int o = 0; o < order.Count; o++)
                {
                    int g = order[o];
                    if (pass == 0)
                    {
                        AddGuidePoint(points, g, 0f);
                        AddGuidePoint(points, g, 1f);
                    }
                    else if (_guideLengths[g] >= kGuideMidMinLengthM)
                    {
                        AddGuidePoint(points, g, 0.5f);
                    }
                }
            }

            var used = new HashSet<long>();
            for (int p = 0; p < points.Count; p++)
            {
                float2 fromCentre = points[p].position.xz - centre.xz;
                float radius = math.length(fromCentre);
                float angle = math.atan2(fromCentre.y, fromCentre.x);
                int armIndex = 0;
                float offset = float.MaxValue;
                for (int a = 0; a < arms.Count; a++)
                {
                    float s = Sweep(arms[a].angle, angle, 1);
                    if (s < offset) { offset = s; armIndex = a; }
                }
                int radiusBin = (int)math.round(radius / kGuideRadiusBinM);
                int angleBin = math.clamp((int)math.floor(offset * kGuideAngleBins / (2f * math.PI)), 0, kGuideAngleBins - 1);
                int gap = kGuideGapBase + radiusBin * kGuideAngleBins + angleBin;
                if (!used.Add(((long)armIndex << 32) | (uint)gap)) continue;   // cannot happen below a 49 m radius
                dots.Add(new RingDot
                {
                    boundary = -1,
                    angle = angle,
                    onGuides = points[p].refs,
                    endpoint = new MarkingEndpoint
                    {
                        edge = arms[armIndex].edge,
                        gapIndex = gap,
                        position = points[p].position,
                        tangent = points[p].tangent,
                        isRing = true,
                        ring = this,
                        ringDot = dots.Count,
                    },
                });
            }
        }

        private void AddGuidePoint(List<GuidePoint> points, int guide, float t)
        {
            Bezier4x3 bez = guides[guide];
            float3 position = MathUtils.Position(bez, t);
            var reference = new RingGuideRef { guide = guide, t = t };
            for (int p = 0; p < points.Count; p++)
            {
                if (math.distancesq(points[p].position.xz, position.xz) > kGuideMergeM * kGuideMergeM) continue;
                points[p].refs.Add(reference);
                return;
            }
            float2 tangent = math.normalizesafe(MathUtils.Tangent(bez, t).xz);
            if (math.lengthsq(tangent) < 0.5f) tangent = math.normalizesafe(bez.d.xz - bez.a.xz, new float2(1f, 0f));
            points.Add(new GuidePoint { position = position, tangent = tangent, refs = new List<RingGuideRef>(2) { reference } });
        }

        /// <summary>The piece of the game's line between two guide dots, when both are on the
        /// same line. Its ends are moved onto the dots (a dot merged from several line ends is
        /// up to kGuideMergeM from each).</summary>
        public bool TryGuideCurve(int dotA, int dotB, out Bezier4x3 bez)
        {
            bez = default;
            if (!usesGuides || dotA < 0 || dotB < 0 || dotA >= dots.Count || dotB >= dots.Count || dotA == dotB) return false;
            List<RingGuideRef> ra = dots[dotA].onGuides, rb = dots[dotB].onGuides;
            if (ra == null || rb == null) return false;
            for (int i = 0; i < ra.Count; i++)
            {
                for (int j = 0; j < rb.Count; j++)
                {
                    if (ra[i].guide != rb[j].guide || math.abs(ra[i].t - rb[j].t) < 1e-3f) continue;
                    Bezier4x3 piece = MathUtils.Cut(guides[ra[i].guide], new float2(math.min(ra[i].t, rb[j].t), math.max(ra[i].t, rb[j].t)));
                    if (ra[i].t > rb[j].t) piece = MathUtils.Invert(piece);
                    float3 shiftA = dots[dotA].endpoint.position - piece.a;
                    float3 shiftB = dots[dotB].endpoint.position - piece.d;
                    bez = new Bezier4x3(piece.a + shiftA, piece.b + shiftA, piece.c + shiftB, piece.d + shiftB);
                    return true;
                }
            }
            return false;
        }

        /// <summary>The dot a saved (edge, gapIndex) stands for: the dot with exactly that id,
        /// or else the nearest dot to where the id says it was. The second covers a guide id
        /// whose dot moved by a rounding step, and the circle ids of lines drawn before guide
        /// dots. Saved data is never rewritten for this, so a save still opens in a version
        /// without guide dots.</summary>
        public bool TryLocateSaved(Entity edge, int gap, out int dot)
        {
            dot = -1;
            if (!IsRingGap(gap)) return false;
            for (int d = 0; d < dots.Count; d++)
            {
                if (dots[d].endpoint.edge != edge || dots[d].endpoint.gapIndex != gap) continue;
                dot = d;
                return true;
            }
            if (!usesGuides || !TryGetArm(edge, out RingArm arm)) return false;
            float radius, angle, reach;
            if (gap >= kGuideGapBase)
            {
                int code = gap - kGuideGapBase;
                radius = (code / kGuideAngleBins) * kGuideRadiusBinM;
                angle = arm.angle + (code % kGuideAngleBins + 0.5f) * (2f * math.PI / kGuideAngleBins);
                reach = kGuideSavedMatchM;
            }
            else
            {
                int boundary = BoundaryOfGap(gap), step = (gap - kRingGapBase) % kStepsPerBoundary;
                if (radii == null || boundary >= radii.Length) return false;
                int armIndex = arms.FindIndex(x => x.edge == edge);
                float sector = arms.Count == 1 ? 2f * math.PI : Sweep(arm.angle, arms[(armIndex + 1) % arms.Count].angle, 1);
                if (sector < 1e-3f) sector = 2f * math.PI;
                int steps = math.clamp((int)math.ceil(sector / kMaxStepRad), 1, kStepsPerBoundary);
                radius = radii[boundary];
                angle = arm.angle + step * (sector / steps);
                reach = kCircleSavedMatchM;
            }
            float2 was = centre.xz + new float2(math.cos(angle), math.sin(angle)) * radius;
            float best = reach * reach;
            for (int d = 0; d < dots.Count; d++)
            {
                float sq = math.distancesq(dots[d].endpoint.position.xz, was);
                if (sq < best) { best = sq; dot = d; }
            }
            return dot >= 0;
        }

        /// <summary>Road height under a ring point: the height of the nearest ring lane sample,
        /// so dots follow a sloped roundabout.</summary>
        private float HeightAt(float3 pos)
        {
            float best = float.MaxValue;
            float y = centre.y;
            for (int i = 0; i < _heightSamples.Count; i++)
            {
                float sq = math.distancesq(_heightSamples[i].xz, pos.xz);
                if (sq < best) { best = sq; y = _heightSamples[i].y; }
            }
            return y;
        }
    }
}
