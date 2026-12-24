using System.Collections.Generic;
using Colossal.Logging;
using Colossal.Mathematics;
using Game;
using Game.City;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TownRoadLane.Components;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.Prefabs;
using TownRoadLane.Systems.Topology;
using TownRoadLane.Utilities;
using SubLane = Game.Net.SubLane;

namespace TownRoadLane.Systems.Emission
{
    /// <summary>
    /// Keeps one vanilla SecondaryLane sublane (tagged <see cref="TRLSegmentLink"/>) per visible
    /// <see cref="MarkingSegment"/> and draw pass: creates the missing ones and deletes those whose
    /// segment is gone or hidden. Each segment's curve is the full line from
    /// <see cref="MarkingCurveBuilder"/> cut to the segment's range, so it matches the topology
    /// math exactly.
    ///
    /// The diff compares keys only. A line whose style or road changed gets new sublanes because
    /// <see cref="CustomSecondaryLaneSystem"/> deletes all lanes of an updated node that has user
    /// lines, including ours, and this system respawns them on the next frame.
    ///
    /// The diff only runs on frames where something could have changed it: a segment or line
    /// buffer was written, the number of our sublanes changed behind our back (the case above),
    /// or the last pass had to wait for a prefab or for road geometry. Right after a load the
    /// edges have no geometry for a few frames, so no line curve can be built yet; nothing in
    /// the marking buffers changes when it arrives, so the pass retries on its own while any
    /// such edge exists. A line whose road is gone for good does not keep it retrying.
    /// </summary>
    [UpdateAfter(typeof(MarkingTopologySystem))]
    public partial class MarkingSegmentEmissionSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        // Line curves of nodes with short dashes, with the key they were built for. Every pass
        // needs them to count the dashes, and reading the dots of all nodes each time adds up.
        private readonly Dictionary<Entity, (ulong key, Bezier4x3?[] curves)> _curveCache = new Dictionary<Entity, (ulong, Bezier4x3?[])>();

        private EntityQuery _nodesWithLines;
        private EntityQuery _ourSubLanes;
        private EntityQuery _changedSegments;
        private EntityQuery _changedLines;
        // Our live sublanes right after the last pass. A different count on a later frame means
        // someone else created or deleted some.
        private int _subLaneCountAfterPass = -1;
        private bool _passPending = true;
        private int _lastWaitingForCurve;
        // Right after a load any unbuildable line is retried for a while, whatever the reason;
        // after that only lines whose roads exist but aren't ready yet.
        private float _retryAnyUntil;
        private const float kPostLoadRetrySeconds = 30f;
        // The unresolved-solid branch sets _passPending, so it runs again next frame. Warn once
        // per streak, after the prefab has had time to appear, instead of once a frame.
        private int _solidUnresolvedTicks;
        private const int kSolidWarnTicks = 600;
        private readonly System.Text.StringBuilder _churnDetail = new System.Text.StringBuilder();
        // One warning per (node, line) over the PathNode slot capacity: the check fails every
        // tick for such a line, so unthrottled logging would flood.
        private readonly HashSet<(Entity, int)> _slotOverflowWarned = new HashSet<(Entity, int)>();
        private PrefabSystem _prefabSystem;
        private EdgeLineCloneSystem _edgeLineSys;
        private CityConfigurationSystem _cityConfig;

        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            _edgeLineSys = World.GetOrCreateSystemManaged<EdgeLineCloneSystem>();
            _cityConfig = World.GetOrCreateSystemManaged<CityConfigurationSystem>();

            _nodesWithLines = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<MarkingLine>(), ComponentType.ReadOnly<MarkingSegment>(), ComponentType.ReadOnly<Node>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            _ourSubLanes = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<TRLSegmentLink>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() },
            });
            // GetEntityQuery returns the cached query for an identical component set, so a
            // change-filtered query must differ from the unfiltered ones or the filter lands on both.
            _changedSegments = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<MarkingSegment>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            _changedSegments.SetChangedVersionFilter(ComponentType.ReadOnly<MarkingSegment>());
            _changedLines = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<MarkingLine>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            _changedLines.SetChangedVersionFilter(ComponentType.ReadOnly<MarkingLine>());
        }

        protected override void OnGameLoaded(Colossal.Serialization.Entities.Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            _curveCache.Clear();
            _passPending = true;
            _solidUnresolvedTicks = 0;
            _retryAnyUntil = UnityEngine.Time.realtimeSinceStartup + kPostLoadRetrySeconds;
        }

        private bool PassNeeded()
        {
            return _passPending
                || !_changedSegments.IsEmpty
                || !_changedLines.IsEmpty
                || _ourSubLanes.CalculateEntityCount() != _subLaneCountAfterPass;
        }

        protected override void OnUpdate()
        {
            if (!PassNeeded()) return;
            _passPending = false;

            var ecb = new EntityCommandBuffer(Allocator.Temp);

            // Wanted sublanes, keyed like TRLSegmentLink, mapped to the segment's buffer index.
            var wanted = new Dictionary<(Entity, int, int, int), WantedPiece>();
            using (var nodes = _nodesWithLines.ToEntityArray(Allocator.Temp))
            {
                for (int n = 0; n < nodes.Length; n++)
                    CollectWanted(nodes[n], wanted);
            }

            // Keep one sublane per wanted key; delete the rest, duplicates included.
            int deleted = 0;
            using (var existing = _ourSubLanes.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < existing.Length; i++)
                {
                    var link = EntityManager.GetComponentData<TRLSegmentLink>(existing[i]);
                    if (wanted.Remove((link.node, link.lineIndex, link.segmentIndex, link.passIndex))) continue;
                    ecb.AddComponent<Deleted>(existing[i]);
                    deleted++;
                }
            }

            // Spawn the rest.
            int created = 0;
            if (wanted.Count > 0)
            {
                // Solid is required: it is the fallback for any style whose clone is not ready.
                bool isNA = IsNATheme();
                if (!TryResolveStylePrefab(MarkingStyle.Solid, isNA, out var solidPair))
                {
                    _passPending = true;
                    if (++_solidUnresolvedTicks == kSolidWarnTicks)
                        log.Warn($"segment-emission: solid prefab still unresolved after {kSolidWarnTicks} ticks — the pass keeps retrying quietly until it loads");
                }
                else
                {
                    _solidUnresolvedTicks = 0;
                    var prefabByStyle = new Dictionary<MarkingStyle, (Entity prefab, EntityArchetype arch)>
                    {
                        [MarkingStyle.Solid] = solidPair,
                    };
                    var curvesByNode = new Dictionary<Entity, Bezier4x3?[]>();
                    int waitingForCurve = 0;
                    foreach (var entry in wanted)
                    {
                        var (node, lineIndex, segIdx, pass) = entry.Key;
                        if (!curvesByNode.TryGetValue(node, out var curves))
                            curvesByNode[node] = curves = BuildLineCurves(node);
                        if (!(curves[lineIndex] is Bezier4x3 curve))
                        {
                            if (UnityEngine.Time.realtimeSinceStartup < _retryAnyUntil || IsWaitingForRoad(node, lineIndex))
                                waitingForCurve++;
                            continue;
                        }

                        var seg = EntityManager.GetBuffer<MarkingSegment>(node, isReadOnly: true)[entry.Value.segment];
                        // Style belongs to the segment, so pieces of one line can differ.
                        var style = (MarkingStyle)seg.style;
                        if (!prefabByStyle.TryGetValue(style, out var pair))
                        {
                            if (!TryResolveStylePrefab(style.MeshStyle(), isNA, out pair))
                                pair = solidPair;
                            prefabByStyle[style] = pair;
                        }

                        float2 range = new float2(seg.tStart, seg.tEnd);
                        if (entry.Value.dashCount > 0)
                        {
                            float2 dash = ShortDashes.Range(entry.Value.dash, entry.Value.dashCount);
                            range = math.lerp(new float2(seg.tStart), new float2(seg.tEnd), dash);
                        }
                        var spawned = SpawnSegmentSublane(ecb, node, lineIndex, segIdx, pass,
                            curve, range.x, range.y, pair.prefab, pair.arch);
                        if (spawned == Entity.Null) continue;
                        created++;
                        // Churn diagnostics: a small steady trickle of re-creations means
                        // something keeps deleting these exact sublanes.
                        if (created <= 12 && log.isDebugEnabled)
                            _churnDetail.Append(created > 1 ? ", " : "").Append($"node#{node.Index} L{lineIndex} S{segIdx} P{pass} {style}");
                    }
                    if (waitingForCurve > 0) _passPending = true;
                    if (waitingForCurve != _lastWaitingForCurve && log.isDebugEnabled)
                        log.Debug($"segment-emission: {waitingForCurve} sublane(s) waiting for a buildable curve");
                    _lastWaitingForCurve = waitingForCurve;
                }
            }

            if ((created > 0 || deleted > 0) && log.isDebugEnabled)
            {
                log.Debug($"segment-emission: +{created} created, -{deleted} deleted (wanted={wanted.Count - created} unmet, existing={_ourSubLanes.CalculateEntityCount()})");
                if (_churnDetail.Length > 0 && created <= 12)
                    log.Debug($"segment-emission detail: {_churnDetail}");
            }
            _churnDetail.Clear();

            ecb.Playback(EntityManager);
            ecb.Dispose();
            _subLaneCountAfterPass = _ourSubLanes.CalculateEntityCount();
        }

        /// <summary>What to draw for one key: a segment of the node's buffer, or one dash of it.</summary>
        private struct WantedPiece
        {
            public int segment;
            public int dash;
            public int dashCount;   // 0 = the whole segment
        }

        // Keys of one line, and with them PathNode slots, allow this many drawn segments with this
        // many passes each (see SpawnSegmentSublane).
        private const int kMaxDrawnSegments = 32;
        private const int kPassSlots = 4;

        /// <summary>Adds a key per visible segment and draw pass. A sublane's segment index counts
        /// only the visible segments of its line. Dashes of a short-dashed segment take the pass
        /// numbers, and as many further segment numbers as they need.</summary>
        private void CollectWanted(Entity node, Dictionary<(Entity, int, int, int), WantedPiece> wanted)
        {
            if (!EntityManager.HasBuffer<MarkingSegment>(node) || !EntityManager.HasBuffer<MarkingLine>(node)) return;
            var segs = EntityManager.GetBuffer<MarkingSegment>(node, isReadOnly: true);
            int lineCount = EntityManager.GetBuffer<MarkingLine>(node, isReadOnly: true).Length;
            var visibleInLine = new int[lineCount];
            Bezier4x3?[] curves = null;
            for (int s = 0; s < segs.Length; s++)
            {
                var seg = segs[s];
                if (!seg.visible) continue;
                if (seg.lineIndex < 0 || seg.lineIndex >= lineCount) continue;
                if (((MarkingStyle)seg.style).IsShortDashed())
                {
                    curves ??= GetLineCurves(node);
                    // Without a curve nothing is drawn yet; one key keeps the pass waiting for it.
                    int room = math.max(1, (kMaxDrawnSegments - visibleInLine[seg.lineIndex]) * kPassSlots);
                    int dashes = curves[seg.lineIndex] is Bezier4x3 curve
                        ? ShortDashes.Count(MathUtils.Length(MathUtils.Cut(curve, new float2(seg.tStart, seg.tEnd))), room)
                        : 1;
                    for (int d = 0; d < dashes; d++)
                        wanted[(node, seg.lineIndex, visibleInLine[seg.lineIndex] + d / kPassSlots, d % kPassSlots)] = new WantedPiece { segment = s, dash = d, dashCount = dashes };
                    visibleInLine[seg.lineIndex] += (dashes + kPassSlots - 1) / kPassSlots;
                    continue;
                }
                int segIdx = visibleInLine[seg.lineIndex]++;
                // Multi-pass styles stack copies on the same curve to boost alpha.
                int passes = ((MarkingStyle)seg.style).DrawPasses();
                for (int p = 0; p < passes; p++)
                    wanted[(node, seg.lineIndex, segIdx, p)] = new WantedPiece { segment = s };
            }
        }

        /// <summary>The line's roads exist but have no geometry yet (the first frames after a
        /// load), so its curve will become buildable without any marking change.</summary>
        private bool IsWaitingForRoad(Entity node, int lineIndex)
        {
            var line = EntityManager.GetBuffer<MarkingLine>(node, isReadOnly: true)[lineIndex];
            return MarkingEndpointExtractor.IsEdgeAliveButUnready(EntityManager, line.sourceEdge)
                || MarkingEndpointExtractor.IsEdgeAliveButUnready(EntityManager, line.targetEdge);
        }

        /// <summary><see cref="BuildLineCurves"/>, unless neither the lines nor the roads have
        /// changed since the last call.</summary>
        private Bezier4x3?[] GetLineCurves(Entity node)
        {
            // Dots on a ring also depend on the lanes of the roundabout.
            if (EntityManager.HasComponent<Roundabout>(node) || !EntityManager.HasBuffer<ConnectedEdge>(node)) return BuildLineCurves(node);

            var h = Fnv1a.Create();
            MarkingTopologySystem.AddLines(ref h, EntityManager.GetBuffer<MarkingLine>(node, isReadOnly: true));
            var edges = EntityManager.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                h.Add(edge);
                h.Add(edge.Version);
                if (!MarkingEndpointExtractor.IsEdgeExtractionReady(EntityManager, edge)) return BuildLineCurves(node);
                h.Add(EntityManager.GetComponentData<Composition>(edge).m_Edge);
                bool startsHere = EntityManager.GetComponentData<Game.Net.Edge>(edge).m_Start == node;
                h.Add(startsHere);
                var geometry = EntityManager.GetComponentData<EdgeGeometry>(edge);
                AddCurve(ref h, geometry.m_Start.m_Left);
                AddCurve(ref h, geometry.m_Start.m_Right);
                AddCurve(ref h, geometry.m_End.m_Left);
                AddCurve(ref h, geometry.m_End.m_Right);
            }
            if (_curveCache.TryGetValue(node, out var cached) && cached.key == h.Value) return cached.curves;
            Bezier4x3?[] curves = BuildLineCurves(node);
            _curveCache[node] = (h.Value, curves);
            return curves;
        }

        private static void AddCurve(ref Fnv1a h, Bezier4x3 curve)
        {
            AddPoint(ref h, curve.a);
            AddPoint(ref h, curve.b);
            AddPoint(ref h, curve.c);
            AddPoint(ref h, curve.d);
        }

        private static void AddPoint(ref Fnv1a h, float3 point)
        {
            h.Add(point.x);
            h.Add(point.y);
            h.Add(point.z);
        }

        /// <summary>Full curve of every line on the node, null where the line can't be built.</summary>
        private Bezier4x3?[] BuildLineCurves(Entity node)
        {
            var lines = EntityManager.GetBuffer<MarkingLine>(node, isReadOnly: true);
            var endpoints = MarkingEndpointExtractor.Extract(EntityManager, node);
            var curves = new Bezier4x3?[lines.Length];
            for (int i = 0; i < lines.Length; i++)
                if (MarkingCurveBuilder.TryBuild(endpoints, lines[i], out var bez)) curves[i] = bez;
            return curves;
        }

        private Entity SpawnSegmentSublane(EntityCommandBuffer ecb, Entity node, int lineIndex, int segmentIndex,
            int passIndex, Bezier4x3 fullBezier, float tStart, float tEnd, Entity prefab, EntityArchetype archetype)
        {
            Bezier4x3 segBez = MathUtils.Cut(fullBezier, new float2(tStart, tEnd));

            // PathNode slots start at 32768, clear of the vanilla lanes' 0..N-1: 512 per line,
            // 16 per segment, 4 per pass. Past 32 segments a line runs into the next line's range,
            // and past 64 lines the ushort wraps into vanilla slots, where a collision crashes the
            // pathfinder. Such a sublane is skipped, so that piece is simply not drawn.
            int slotBase = 32768 + lineIndex * 512 + segmentIndex * 16 + passIndex * 4;
            if (segmentIndex >= 32 || lineIndex >= 64 || slotBase + 2 > ushort.MaxValue)
            {
                if (_slotOverflowWarned.Add((node, lineIndex)))
                    log.Warn($"segment-emission node#{node.Index}: line {lineIndex} segment {segmentIndex} exceeds PathNode slot capacity (max 64 lines × 32 segments per node) — sublane skipped");
                return Entity.Null;
            }
            ushort idxBase = (ushort)slotBase;
            var lane = new Lane
            {
                m_StartNode = new PathNode(new PathNode(node, idxBase), secondaryNode: true),
                m_MiddleNode = new PathNode(new PathNode(node, (ushort)(idxBase + 1)), secondaryNode: true),
                m_EndNode = new PathNode(new PathNode(node, (ushort)(idxBase + 2)), secondaryNode: true),
            };

            Entity e = ecb.CreateEntity(archetype);
            ecb.SetComponent(e, new PrefabRef(prefab));
            ecb.SetComponent(e, lane);
            ecb.SetComponent(e, new Curve { m_Bezier = segBez, m_Length = MathUtils.Length(segBez) });
            ecb.AddComponent(e, new Owner { m_Owner = node });
            ecb.AddComponent(e, default(Elevation));
            ecb.AddComponent(e, new TRLSegmentLink { node = node, lineIndex = lineIndex, segmentIndex = segmentIndex, passIndex = passIndex });
            ecb.AddComponent(e, default(Created));
            ecb.AddComponent(e, default(Updated));
            // The owner node is deliberately not marked Updated: that cascades through
            // LaneReferencesSystem into a runaway spawn loop.

            return e;
        }

        /// <summary>Whether the city's default theme is North American. Both EU and NA edge-line
        /// prefab clones exist; this picks which one to use for every emission this tick.</summary>
        private bool IsNATheme()
        {
            var theme = _cityConfig.defaultTheme;
            if (theme == Entity.Null) return false;
            if (_prefabSystem.TryGetPrefab<PrefabBase>(theme, out var themePrefab) && themePrefab != null)
            {
                var n = themePrefab.name;
                if (!string.IsNullOrEmpty(n) && (n.Contains("North American") || n.StartsWith("NA "))) return true;
            }
            return false;
        }

        /// <summary>Returns false while the clone for (style, theme) is not registered or its
        /// NetLaneArchetypeData is not baked yet.</summary>
        private bool TryResolveStylePrefab(MarkingStyle style, bool isNA, out (Entity prefab, EntityArchetype arch) pair)
        {
            pair = default;
            if (_edgeLineSys == null) return false;
            Entity prefab = _edgeLineSys.GetCloneEntity(style, isNA);
            if (prefab == Entity.Null) return false;
            if (!EntityManager.HasComponent<NetLaneArchetypeData>(prefab)) return false;
            pair = (prefab, EntityManager.GetComponentData<NetLaneArchetypeData>(prefab).m_LaneArchetype);
            return true;
        }
    }
}
