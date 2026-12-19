using System.Collections.Generic;
using Colossal.Logging;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TownRoadLane.Components;
using TownRoadLane.Geometry;
using TownRoadLane.Systems.Prefabs;
using GameAreas = Game.Areas;

namespace TownRoadLane.Systems.Emission
{
    /// <summary>
    /// Keeps one vanilla Game.Areas.Area surface entity (tagged <see cref="TRLAreaLink"/>) per
    /// visible piece of every <see cref="MarkingArea"/>, the same way
    /// <see cref="MarkingSegmentEmissionSystem"/> handles lines: missing ones are spawned, stale
    /// ones or ones whose style changed are deleted. The Owner is the host node, so deleting the
    /// node deletes its fills.
    ///
    /// The spawned entities are found through their tag rather than stored on the node:
    /// ECB.CreateEntity returns a placeholder that is only valid until Playback, so a stored
    /// reference would never exist on the next tick and the fill would respawn every frame.
    ///
    /// The diff only runs when it could change something: an area or piece buffer was written,
    /// the number of our fills changed behind our back, a style prefab was newly resolved, or
    /// it is the first pass after a load.
    /// </summary>
    public partial class MarkingAreaEmissionSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        private EntityQuery _nodesWithAreas;
        private EntityQuery _ourAreas;
        private EntityQuery _surfacePrefabs;
        private EntityQuery _changedAreas;
        private EntityQuery _changedPieces;
        // Our live fills right after the last pass; a different count later means someone else
        // created or deleted some.
        private int _fillCountAfterPass = -1;
        private bool _passPending = true;
        // Surface prefab count at the last style scan; prefabs only need matching when it changes.
        private int _scannedSurfaceCount = -1;
        private PrefabSystem _prefabSystem;
        private TerrainSystem _terrainSystem;

        // styleId to SurfacePrefab name. styleId is saved with each area, so slots are never
        // renumbered: a retired slot keeps an empty name (never resolves, spawns concrete, hidden
        // from the UI). G87 slots fall back to concrete when the pack is not installed.
        //
        // Render order: the G87 junction box (priority 4, all layers) draws over road markings,
        // G87 stripes (Roads layer, priority -10) draw on roads but under markings.
        private static readonly string[] kStyleSurfaceNames = new[]
        {
            PatternSurfaces.kPavement,                                                                           // 0 Solid: own pavement concrete
            "G87 UK Road Markings Misc G87 UK Junction Box Surface",                                             // 1 Junction Box (over markings)
            "G87 Road Markings SC Misc G87 Stripes 1to1 30cm Surface",                                           // 2 White Stripes dense
            "G87 Road Markings SC Misc G87 Stripes 2to1 60cm Surface",                                           // 3 White Stripes sparse
            "G87 Road Markings SC Misc G87 Stripes 1to1 30cm Yellow Surface",                                    // 4 Yellow Stripes dense
            "G87 UK Road Markings Misc G87 CS2 Green Bike Lane UM Surface",                                      // 5 Green bike
            "G87 UK Road Markings Misc G87 CS2 Red Bus Lane UM Surface",                                         // 6 Red bus
            "",                                                                                                  // 7 (reserved: Grass)
            "",                                                                                                  // 8 (reserved: Grass, dark)
            "",                                                                                                  // 9 (reserved: Sand)
            "",                                                                                                  // 10 (reserved: Pavement)
            "",                                                                                                  // 11 (reserved: Tiles 1)
            "",                                                                                                  // 12 (reserved: Tiles 2)
            "",                                                                                                  // 13 (reserved: Tiles 3)
            "G87 Vanilla Asphalt Pavement G87 VA Surface URM Surface",                                           // 14 Asphalt patch (layer=Terrain,Roads)
            // Registered at runtime by VanillaSurfaceLateClone.
            VanillaSurfaceLateClone.kCloneGrass,                                                                 // 15 Grass
            "",                                                                                                  // 16 (reserved: Grass variant B)
            VanillaSurfaceLateClone.kCloneGrassDark,                                                             // 17 Grass, dark
            VanillaSurfaceLateClone.kCloneSand,                                                                  // 18 Sand
            VanillaSurfaceLateClone.kClonePavement,                                                              // 19 Pavement
            VanillaSurfaceLateClone.kCloneTiles1,                                                                // 20 Tiles 1
            VanillaSurfaceLateClone.kCloneTiles2,                                                                // 21 Tiles 2
            VanillaSurfaceLateClone.kCloneTiles3,                                                                // 22 Tiles 3
            PatternSurfaces.kPaintWhite,                                                                         // 23 Chevrons, white
            PatternSurfaces.kPaintYellow,                                                                        // 24 Chevrons, yellow
            // Geometry versions of the G87 hatchings (slots 1-4), with adjustable pattern.
            PatternSurfaces.kPaintYellowTop,                                                                     // 25 Junction Box, adjustable: crossed yellow bars, over markings
            PatternSurfaces.kPaintWhite,                                                                         // 26 White Stripes dense, adjustable
            PatternSurfaces.kPaintWhite,                                                                         // 27 White Stripes sparse, adjustable
            PatternSurfaces.kPaintYellow,                                                                        // 28 Yellow Stripes dense, adjustable
        };
        public static readonly int kStyleCount = kStyleSurfaceNames.Length;
        public const int kStyleSolidConcrete = 0;
        public const int kStyleChevronWhite = 23;
        public const int kStyleChevronYellow = 24;
        public const int kStyleJunctionBoxPattern = 25;
        public const int kStyleWhiteStripesPattern = 26;
        public const int kStyleWhiteStripesSparsePattern = 27;
        public const int kStyleYellowStripesPattern = 28;

        /// <summary>The style's built-in pattern: for patterned styles the slot's surface is only
        /// the paint colour, and the fill is drawn as separate bars (FillPatternGeometry).
        /// kind == None for plain styles.</summary>
        public static FillPatternSpec DefaultPattern(int styleId)
        {
            switch (styleId)
            {
                case kStyleJunctionBoxPattern: return new FillPatternSpec { kind = FillPatternKind.Cross, thickness = 0.15f, spacing = 0.85f, angle = 45f };
                case kStyleWhiteStripesPattern: return new FillPatternSpec { kind = FillPatternKind.Stripes, thickness = 0.3f, spacing = 0.3f, angle = 45f };
                case kStyleWhiteStripesSparsePattern: return new FillPatternSpec { kind = FillPatternKind.Stripes, thickness = 0.6f, spacing = 1.2f, angle = 45f };
                case kStyleYellowStripesPattern: return new FillPatternSpec { kind = FillPatternKind.Stripes, thickness = 0.3f, spacing = 0.3f, angle = 45f };
                case kStyleChevronWhite:
                case kStyleChevronYellow: return new FillPatternSpec { kind = FillPatternKind.Chevrons, thickness = 0.5f, spacing = 1.0f, angle = 45f };
                default: return default;
            }
        }

        /// <summary>The pattern an area is drawn with: the style's default, with the area's own
        /// thickness, spacing and angle where it has them (zero means not set).</summary>
        public static FillPatternSpec PatternFor(in MarkingArea area)
        {
            var spec = DefaultPattern(area.styleId);
            if (spec.kind == FillPatternKind.None) return spec;
            if (area.thickness > 0f) spec.thickness = area.thickness;
            if (area.spacing > 0f) spec.spacing = area.spacing;
            if (area.angle > 0f) spec.angle = area.angle;
            spec.rotation = area.rotation;
            return spec;
        }

        // A patterned fill spawns one entity per bar. Bar b of piece p is keyed with
        // pieceIndex = p + kBarIndexBase * (b + 1), which keeps TRLAreaLink's saved layout.
        private const int kBarIndexBase = 1000;

        // Opacity travels with the style id as (level << 16): level 0 is opaque, each further
        // level is one PatternSurfaces opacity step more see-through.
        private static int OpacityLevel(in MarkingArea area)
            => area.opacity <= 0f ? 0 : math.clamp((int)math.round((1f - area.opacity) / PatternSurfaces.kOpacityStep), 0, PatternSurfaces.kOpacityLevels - 1);

        // Faded variants of the paint surfaces, by prefab name.
        private readonly Dictionary<string, Entity> _paintVariants = new Dictionary<string, Entity>();
        private int _orphanCheckCountdown;

        /// <summary>False for retired slots: they never resolve, are hidden from the UI and are
        /// skipped by the U-hotkey cycle.</summary>
        public static bool IsStyleEnabled(int id)
            => id >= 0 && id < kStyleCount && !string.IsNullOrEmpty(kStyleSurfaceNames[id]);

        /// <summary>Next enabled style after <paramref name="current"/>, wrapping around; used by
        /// the U-hotkey cycle.</summary>
        public static int NextEnabledStyle(int current)
        {
            for (int step = 1; step <= kStyleCount; step++)
            {
                int candidate = (current + step) % kStyleCount;
                if (IsStyleEnabled(candidate)) return candidate;
            }
            return kStyleSolidConcrete;
        }

        // Resolved lazily: G87 surfaces appear some seconds after load. Entity.Null means retry.
        private Entity[] _stylePrefabEntities = new Entity[kStyleCount];
        // Last drawn pattern of each patterned piece (style, settings and outline). A different
        // hash means its bars must be rebuilt; an unknown piece (first pass after a load) keeps
        // the bars the save brought.
        private readonly Dictionary<(Entity, int, int), uint> _patternHashes = new Dictionary<(Entity, int, int), uint>();

        // Unresolved-style report, see TryResolveAllStyles. Surface prefabs keep importing for
        // minutes after load, with pauses of several seconds, so the report waits until the count
        // has not changed for kSurfaceSettleSeconds. Real time, because the pauses do not scale
        // with frame rate.
        private float _surfaceCountChangedAt;
        private int _lastSurfaceDumpCount = -1;
        private const float kSurfaceSettleSeconds = 60f;
        // Warnings for the OnUpdate early-out and the concrete fallback; without them a user
        // whose fills never appear has nothing in the log.
        private int _blockedTicks;

        // Stand-ins for style 0 while its own surface (PatternSurfaces.kPavement, registered by
        // VanillaSurfaceLateClone) is missing, best first. Style 0 is also the fallback of every
        // unresolved style, so without it no fill spawns at all, G87 ones included. The grace
        // period keeps a normal load from spawning concrete fills only to replace them once the
        // late clones register; the swap to the real surface is the usual restyle pass.
        private static readonly string[] kSolidFallbackNames = { VanillaSurfaceLateClone.kCloneConcrete, "Concrete Surface 01" };
        private const float kSolidFallbackAfterSeconds = 20f;
        private Entity _solidFallback;
        private int _solidFallbackRank = int.MaxValue;
        private float _loadedAt;
        private bool _solidFallbackWarned;
        private const int kBlockedWarnTicks = 600; // matches kOrphanSweepMaxWaitTicks scale
        private readonly HashSet<int> _fallbackWarned = new HashSet<int>();

        // Older saves contain our fills without the TRLAreaLink tag (it was not serialized), one
        // stacked copy per save/load cycle. Swept once per load, after styles resolve or after
        // the wait budget runs out.
        private bool _orphanSweepPending;
        private int _orphanSweepPatience;
        private const int kOrphanSweepMaxWaitTicks = 600; // ≈ tens of seconds of sim ticks

        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            _terrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            _nodesWithAreas = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<MarkingArea>(), ComponentType.ReadOnly<Game.Net.Node>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            _ourAreas = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<TRLAreaLink>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() },
            });
            _surfacePrefabs = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<SurfaceData>());
            // GetEntityQuery returns the cached query for an identical component set, so a
            // change-filtered query must differ from the unfiltered ones or the filter lands on both.
            _changedAreas = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<MarkingArea>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            _changedAreas.SetChangedVersionFilter(ComponentType.ReadOnly<MarkingArea>());
            _changedPieces = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<MarkingAreaPiece>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            _changedPieces.SetChangedVersionFilter(ComponentType.ReadOnly<MarkingAreaPiece>());
        }

        private bool PassNeeded(out string reason)
        {
            int fills = _ourAreas.CalculateEntityCount();
            // Fills are not owned by their node, so nothing deletes them with it. Look for
            // fills whose node is gone about twice a second.
            if (!_passPending && --_orphanCheckCountdown <= 0)
            {
                _orphanCheckCountdown = 30;
                using var links = _ourAreas.ToComponentDataArray<TRLAreaLink>(Allocator.Temp);
                for (int i = 0; i < links.Length; i++)
                {
                    if (EntityManager.Exists(links[i].node) && !EntityManager.HasComponent<Deleted>(links[i].node)) continue;
                    _passPending = true;
                    break;
                }
            }
            reason = _passPending ? "pending"
                : !_changedAreas.IsEmpty ? "areas changed"
                : !_changedPieces.IsEmpty ? "pieces changed"
                : fills != _fillCountAfterPass ? $"fill count {_fillCountAfterPass} -> {fills}"
                : null;
            return reason != null;
        }

        protected override void OnGameLoaded(Colossal.Serialization.Entities.Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            _loadedAt = UnityEngine.Time.realtimeSinceStartup;
            _solidFallbackWarned = false;
            _blockedTicks = 0;
            _orphanSweepPending = true;
            _orphanSweepPatience = kOrphanSweepMaxWaitTicks;
            _passPending = true;
        }

        // Decal meshes (lane markings, wear, dirt), read by FillDrawOrder.
        private EntityQuery _decalMeshes;
        private int _drawOrderCountdown;

        protected override void OnUpdate()
        {
            if (--_drawOrderCountdown <= 0)
            {
                _drawOrderCountdown = 60;
                if (_decalMeshes == default)
                    _decalMeshes = GetEntityQuery(ComponentType.ReadOnly<MeshData>(), ComponentType.ReadOnly<PrefabData>());
                FillDrawOrder.Apply(World, _prefabSystem, _decalMeshes);
            }
            TryResolveAllStyles();
            Entity solidEntity = _stylePrefabEntities[kStyleSolidConcrete];
            // Only in a loaded city: in the main menu there is nothing to fill, and the late clones
            // register only once the menu is up.
            if (solidEntity == Entity.Null && _solidFallback != Entity.Null && _loadedAt > 0f
                && (Game.SceneFlow.GameManager.instance?.gameMode & GameMode.GameOrEditor) != 0
                && UnityEngine.Time.realtimeSinceStartup - _loadedAt >= kSolidFallbackAfterSeconds)
            {
                solidEntity = _solidFallback;
                if (!_solidFallbackWarned)
                {
                    _solidFallbackWarned = true;
                    log.Warn($"[area-emission] style 0 '{kStyleSurfaceNames[kStyleSolidConcrete]}' not registered after {kSolidFallbackAfterSeconds:F0} s; using '{kSolidFallbackNames[_solidFallbackRank]}' for it until it appears");
                }
            }
            string blocked =
                solidEntity == Entity.Null ? "style 0 (concrete clone) not resolved" :
                !EntityManager.HasComponent<AreaData>(solidEntity) ? "style 0 prefab has no AreaData" :
                !EntityManager.GetComponentData<AreaData>(solidEntity).m_Archetype.Valid ? "style 0 archetype invalid" : null;
            if (blocked != null)
            {
                // A short block right after load is normal (assets are still importing), but a
                // persistent one disables every fill.
                if (++_blockedTicks == kBlockedWarnTicks)
                    log.Warn($"[area-emission] BLOCKED for {kBlockedWarnTicks} ticks: {blocked} — no fills of any style will spawn");
                _passPending = true;
                return;
            }
            _blockedTicks = 0;
            var solidAreaData = EntityManager.GetComponentData<AreaData>(solidEntity);

            if (_orphanSweepPending)
            {
                // Wait for the full style set so G87 orphans are recognised too, but not
                // forever: G87 may not be installed.
                if (!AnyStyleMissing() || --_orphanSweepPatience <= 0)
                {
                    _orphanSweepPending = false;
                    SweepOrphanFills();
                }
            }

            if (!PassNeeded(out string reason)) return;
            _passPending = false;

            // Wanted set: (node, areaIndex, pieceIndex) for every visible piece of every visible
            // area. Pieces and their vertices come precomputed from MarkingAreaTopologySystem.
            var wanted = new HashSet<(Entity, int, int)>();
            var wantedStyle = new Dictionary<(Entity, int, int), int>();
            // Outline of each wanted bar, and the pieces whose bars are out of date.
            var wantedBars = new Dictionary<(Entity, int, int), List<float3>>();
            var changedPieces = new HashSet<(Entity, int, int)>();
            using (var nodes = _nodesWithAreas.ToEntityArray(Allocator.Temp))
            {
                for (int n = 0; n < nodes.Length; n++)
                {
                    var node = nodes[n];
                    if (!EntityManager.HasBuffer<MarkingArea>(node)) continue;
                    if (!EntityManager.HasBuffer<MarkingAreaPiece>(node)) continue;
                    var areas = EntityManager.GetBuffer<MarkingArea>(node, isReadOnly: true);
                    var pieces = EntityManager.GetBuffer<MarkingAreaPiece>(node, isReadOnly: true);
                    for (int p = 0; p < pieces.Length; p++)
                    {
                        var pd = pieces[p];
                        if (!pd.visible) continue;
                        if (pd.vertexCount < 3) continue;
                        if (pd.areaIndex < 0 || pd.areaIndex >= areas.Length) continue;
                        var ad = areas[pd.areaIndex];
                        if (!ad.visible) continue;
                        var key = (node, pd.areaIndex, pd.pieceIndex);
                        var spec = PatternFor(ad);
                        if (spec.kind != FillPatternKind.None && TryReadOutline(node, pd, out var outline))
                        {
                            int paint = ad.styleId | (OpacityLevel(ad) << 16);
                            uint hash = HashPattern(paint, spec, outline);
                            if (_patternHashes.TryGetValue(key, out uint drawn) && drawn != hash) changedPieces.Add(key);
                            _patternHashes[key] = hash;
                            var bars = new List<List<float3>>();
                            FillPatternGeometry.Build(spec, outline, bars);
                            for (int b = 0; b < bars.Count; b++)
                            {
                                var barKey = (node, pd.areaIndex, pd.pieceIndex + kBarIndexBase * (b + 1));
                                wanted.Add(barKey);
                                wantedStyle[barKey] = paint;
                                wantedBars[barKey] = bars[b];
                            }
                            continue;
                        }
                        wanted.Add(key);
                        wantedStyle[key] = ad.styleId;
                    }
                }
            }

            if (log.isDebugEnabled)
                log.Debug($"[area-emission] pass ({reason}): wanted={wanted.Count} existing={_ourAreas.CalculateEntityCount()}");
            var ecb = new EntityCommandBuffer(Allocator.Temp);

            // Delete stale, duplicate and restyled fills.
            int deleted = 0;
            using (var existing = _ourAreas.ToEntityArray(Allocator.Temp))
            {
                var seen = new HashSet<(Entity, int, int)>();
                for (int i = 0; i < existing.Length; i++)
                {
                    var e = existing[i];
                    var link = EntityManager.GetComponentData<TRLAreaLink>(e);
                    var key = (link.node, link.areaIndex, link.pieceIndex);
                    bool keep = wanted.Contains(key) && !seen.Contains(key);
                    // Fills from before 1.7 carry an Owner, which now pushes them under road wear
                    // (see SpawnAreaEntity); respawn them without one.
                    if (keep && EntityManager.HasComponent<Owner>(e)) keep = false;
                    if (keep && link.pieceIndex >= kBarIndexBase
                        && changedPieces.Contains((link.node, link.areaIndex, link.pieceIndex % kBarIndexBase)))
                        keep = false;
                    if (keep && wantedStyle.TryGetValue(key, out var wantStyleId))
                    {
                        if (EntityManager.HasComponent<PrefabRef>(e))
                        {
                            var curPrefab = EntityManager.GetComponentData<PrefabRef>(e).m_Prefab;
                            var wantPrefab = ResolveStylePrefabEntity(wantStyleId, solidEntity);
                            if (curPrefab != wantPrefab) keep = false;
                        }
                    }
                    if (!keep)
                    {
                        ecb.AddComponent<Deleted>(e);
                        deleted++;
                        continue;
                    }
                    seen.Add(key);
                    wanted.Remove(key);
                }
            }

            // Spawn the rest.
            int spawned = 0;
            if (wanted.Count > 0)
            {
                var terrainHeights = _terrainSystem.GetHeightData(waitForPending: false);
                foreach (var (node, areaIdx, pieceIdx) in wanted)
                {
                    if (wantedBars.TryGetValue((node, areaIdx, pieceIdx), out var barOutline))
                    {
                        TryGetStyleForEmission(wantedStyle[(node, areaIdx, pieceIdx)], solidEntity, solidAreaData.m_Archetype, out var barPrefab, out var barArchetype);
                        SpawnAreaEntity(barArchetype, barPrefab, node, areaIdx, pieceIdx, barOutline, ref terrainHeights, ref ecb);
                        spawned++;
                        continue;
                    }
                    if (!EntityManager.HasBuffer<MarkingArea>(node)) continue;
                    if (!EntityManager.HasBuffer<MarkingAreaPiece>(node)) continue;
                    if (!EntityManager.HasBuffer<MarkingAreaPieceVertex>(node)) continue;
                    var areas = EntityManager.GetBuffer<MarkingArea>(node, isReadOnly: true);
                    var pieces = EntityManager.GetBuffer<MarkingAreaPiece>(node, isReadOnly: true);
                    var pieceVerts = EntityManager.GetBuffer<MarkingAreaPieceVertex>(node, isReadOnly: true);
                    if (areaIdx < 0 || areaIdx >= areas.Length) continue;

                    // pieceIndex counts pieces within one area; it is not a buffer index.
                    MarkingAreaPiece pd = default;
                    bool found = false;
                    for (int i = 0; i < pieces.Length; i++)
                    {
                        if (pieces[i].areaIndex == areaIdx && pieces[i].pieceIndex == pieceIdx)
                        {
                            pd = pieces[i];
                            found = true;
                            break;
                        }
                    }
                    if (!found) continue;

                    var positions = new List<float3>(pd.vertexCount);
                    for (int v = 0; v < pd.vertexCount; v++)
                    {
                        int idx = pd.firstVertex + v;
                        if (idx < 0 || idx >= pieceVerts.Length) { positions.Clear(); break; }
                        positions.Add(pieceVerts[idx].position);
                    }
                    if (positions.Count < 3) continue;

                    var ad = areas[areaIdx];
                    TryGetStyleForEmission(ad.styleId, solidEntity, solidAreaData.m_Archetype, out var prefabForArea, out var archetypeForArea);
                    SpawnAreaEntity(archetypeForArea, prefabForArea, node, areaIdx, pieceIdx, positions, ref terrainHeights, ref ecb);
                    spawned++;
                }
            }

            ecb.Playback(EntityManager);
            ecb.Dispose();
            _fillCountAfterPass = _ourAreas.CalculateEntityCount();

            if ((spawned > 0 || deleted > 0) && log.isDebugEnabled)
            {
                int resolved = 0;
                for (int i = 0; i < kStyleCount; i++) if (_stylePrefabEntities[i] != Entity.Null) resolved++;
                log.Debug($"[area-emission] nodesWithAreas={_nodesWithAreas.CalculateEntityCount()} stylesResolved={resolved}/{kStyleCount} spawned={spawned} deleted={deleted}");
            }
        }

        /// <summary>Deletes untagged copies of our fills left in older saves, where the game kept
        /// the area entity but dropped the unserialized TRLAreaLink tag, adding one more copy
        /// on every save/load.
        ///
        /// An untagged area counts as ours when its prefab is one of our style surfaces and at
        /// least 60% of its nodes lie within 0.7 m of our piece outlines (the tolerance covers
        /// outline changes at sharp tips). A player-placed surface of the same prefab does not
        /// follow our outlines.</summary>
        private void SweepOrphanFills()
        {
            var ringPoints = new List<float3>(256);
            using (var nodes = _nodesWithAreas.ToEntityArray(Allocator.Temp))
            {
                for (int n = 0; n < nodes.Length; n++)
                {
                    if (!EntityManager.HasBuffer<MarkingAreaPieceVertex>(nodes[n])) continue;
                    var verts = EntityManager.GetBuffer<MarkingAreaPieceVertex>(nodes[n], isReadOnly: true);
                    for (int v = 0; v < verts.Length; v++) ringPoints.Add(verts[v].position);
                }
            }
            if (ringPoints.Count == 0) return;

            var ourPrefabs = new HashSet<Entity>();
            for (int i = 0; i < kStyleCount; i++)
                if (_stylePrefabEntities[i] != Entity.Null) ourPrefabs.Add(_stylePrefabEntities[i]);

            var candidates = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Areas.Area>(),
                    ComponentType.ReadOnly<Game.Areas.Node>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<TRLAreaLink>(),
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });

            const float kOnContourSq = 0.7f * 0.7f;
            int removed = 0;
            var ecb = new EntityCommandBuffer(Allocator.Temp);
            using (var ents = candidates.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < ents.Length; i++)
                {
                    var e = ents[i];
                    if (!ourPrefabs.Contains(EntityManager.GetComponentData<PrefabRef>(e).m_Prefab)) continue;
                    var areaNodes = EntityManager.GetBuffer<Game.Areas.Node>(e, isReadOnly: true);
                    if (areaNodes.Length < 3) continue;
                    int onContour = 0;
                    for (int v = 0; v < areaNodes.Length; v++)
                    {
                        var p = areaNodes[v].m_Position;
                        for (int r = 0; r < ringPoints.Count; r++)
                        {
                            float dx = ringPoints[r].x - p.x, dz = ringPoints[r].z - p.z;
                            if (dx * dx + dz * dz < kOnContourSq) { onContour++; break; }
                        }
                    }
                    if (onContour * 10 < areaNodes.Length * 6) continue; // under 60%: not ours
                    ecb.AddComponent<Deleted>(e);
                    removed++;
                }
            }
            ecb.Playback(EntityManager);
            ecb.Dispose();
            if (removed > 0)
                log.Info($"[area-emission] post-load sweep: removed {removed} orphaned untagged fill(s) from a pre-2.2.0 save");
        }

        private bool AnyStyleMissing()
        {
            for (int i = 0; i < kStyleCount; i++)
                if (IsStyleEnabled(i) && _stylePrefabEntities[i] == Entity.Null) return true;
            return false;
        }

        private void TryResolveAllStyles()
        {
            if (!AnyStyleMissing()) return;

            // Surface prefabs keep arriving for minutes after a load; matching names only makes
            // sense when their number changed.
            int surfaceCount = _surfacePrefabs.CalculateEntityCount();
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (surfaceCount != _scannedSurfaceCount)
            {
                _scannedSurfaceCount = surfaceCount;
                _surfaceCountChangedAt = now;
                MatchStylePrefabs();
                return;
            }

            // G87 updates have renamed their surface prefabs before, which silently breaks the
            // exact-name match and turns every fill into concrete. Once the import has settled
            // with a style still missing, log the missing styles and the runtime names of all G87
            // surfaces, which is exactly what kStyleSurfaceNames needs. Only once per settled
            // count: logging on every change during the long import floods the log and gets the
            // mod flagged by Skyve.
            if (now - _surfaceCountChangedAt < kSurfaceSettleSeconds || surfaceCount == _lastSurfaceDumpCount) return;
            _lastSurfaceDumpCount = surfaceCount;
            LogMissingStyles();
        }

        private void MatchStylePrefabs()
        {
            using var ents = _surfacePrefabs.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < ents.Length; i++)
            {
                if (!_prefabSystem.TryGetPrefab<PrefabBase>(ents[i], out var pb) || pb == null) continue;
                if (pb is not SurfacePrefab sp) continue;
                int fallbackRank = System.Array.IndexOf(kSolidFallbackNames, sp.name);
                if (fallbackRank >= 0 && fallbackRank < _solidFallbackRank
                    && EntityManager.HasComponent<AreaData>(ents[i])
                    && EntityManager.GetComponentData<AreaData>(ents[i]).m_Archetype.Valid)
                {
                    _solidFallback = ents[i];
                    _solidFallbackRank = fallbackRank;
                }
                if (sp.name.StartsWith(PatternSurfaces.kPaintPrefix) && !_paintVariants.ContainsKey(sp.name))
                {
                    _paintVariants[sp.name] = ents[i];
                    _passPending = true;
                }
                for (int s = 0; s < kStyleCount; s++)
                {
                    if (_stylePrefabEntities[s] != Entity.Null) continue;
                    if (sp.name != kStyleSurfaceNames[s]) continue;
                    _stylePrefabEntities[s] = ents[i];
                    // Fills already spawned as concrete switch to the real style on the next pass.
                    _passPending = true;
                    if (log.isDebugEnabled)
                    {
                        // Priority and layer decide whether the fill can draw on the road at all:
                        // without the Roads layer it ends up under the road surface.
                        string renderInfo = sp.TryGet<RenderedArea>(out var ra) && ra != null
                            ? $" prio={ra.m_RendererPriority} layer={ra.m_DecalLayerMask}"
                            : " (no RenderedArea)";
                        log.Debug($"[area-emission] resolved style {s} = '{sp.name}' entity #{ents[i].Index}{renderInfo}");
                    }
                }
            }
        }

        private void LogMissingStyles()
        {
            using var ents = _surfacePrefabs.ToEntityArray(Allocator.Temp);
            var report = new System.Text.StringBuilder("[area-emission] style resolve incomplete after surface import settled — missing:");
            for (int i = 0; i < kStyleCount; i++)
                if (IsStyleEnabled(i) && _stylePrefabEntities[i] == Entity.Null)
                    report.Append(' ').Append(i).Append(" '").Append(kStyleSurfaceNames[i]).Append("';");
            int g87Count = 0;
            for (int i = 0; i < ents.Length; i++)
            {
                if (!_prefabSystem.TryGetPrefab<PrefabBase>(ents[i], out var pb) || pb == null) continue;
                if (!pb.name.Contains("G87")) continue;
                g87Count++;
                report.AppendLine().Append("  G87 surface present: '").Append(pb.name).Append('\'');
            }
            report.AppendLine().Append("  ").Append(ents.Length).Append(" surface prefab(s) total, ").Append(g87Count).Append(" G87 among them");
            log.Info(report.ToString());
        }

        private Entity ResolveStylePrefabEntity(int styleId, Entity solidFallback)
        {
            int level = styleId >> 16;
            styleId &= 0xFFFF;
            int s = (styleId >= 0 && styleId < kStyleCount) ? styleId : kStyleSolidConcrete;
            var e = _stylePrefabEntities[s];
            if (level > 0 && _paintVariants.TryGetValue(PatternSurfaces.OpacityName(kStyleSurfaceNames[s], level), out var faded)) e = faded;

            if (e == Entity.Null && s != kStyleSolidConcrete && IsStyleEnabled(s) && _fallbackWarned.Add(s))
                log.Warn($"[area-emission] style {s} '{kStyleSurfaceNames[s]}' unresolved — spawning as concrete (self-corrects once the prefab loads; stays concrete if its pack is missing)");
            return e != Entity.Null ? e : solidFallback;
        }

        /// <summary>World outline of one fill piece, from the node's piece vertex buffer.</summary>
        private bool TryReadOutline(Entity node, in MarkingAreaPiece piece, out List<float3> outline)
        {
            outline = null;
            if (!EntityManager.HasBuffer<MarkingAreaPieceVertex>(node)) return false;
            var verts = EntityManager.GetBuffer<MarkingAreaPieceVertex>(node, isReadOnly: true);
            if (piece.firstVertex < 0 || piece.firstVertex + piece.vertexCount > verts.Length) return false;
            outline = new List<float3>(piece.vertexCount);
            for (int v = 0; v < piece.vertexCount; v++) outline.Add(verts[piece.firstVertex + v].position);
            return outline.Count >= 3;
        }

        /// <summary>Everything a piece's bars depend on. Positions are rounded to the
        /// centimetre so float noise does not rebuild the bars.</summary>
        private static uint HashPattern(int styleId, FillPatternSpec spec, List<float3> outline)
        {
            var h = TownRoadLane.Utilities.Fnv1a.Create();
            h.Add(styleId);
            h.Add((int)spec.kind);
            h.Add((int)math.round(spec.thickness * 1000f));
            h.Add((int)math.round(spec.spacing * 1000f));
            h.Add((int)math.round(spec.angle * 10f));
            h.Add((int)math.round(spec.rotation * 10f));
            for (int i = 0; i < outline.Count; i++)
            {
                h.Add((int)math.round(outline[i].x * 100f));
                h.Add((int)math.round(outline[i].y * 100f));
                h.Add((int)math.round(outline[i].z * 100f));
            }
            return (uint)h.Value32;
        }

        private void TryGetStyleForEmission(int styleId, Entity solidEntity, EntityArchetype solidArchetype, out Entity prefabEntity, out EntityArchetype archetype)
        {
            prefabEntity = ResolveStylePrefabEntity(styleId, solidEntity);
            archetype = solidArchetype;
            if (EntityManager.HasComponent<AreaData>(prefabEntity))
            {
                var ad = EntityManager.GetComponentData<AreaData>(prefabEntity);
                if (ad.m_Archetype.Valid) archetype = ad.m_Archetype;
            }
        }

        private void SpawnAreaEntity(EntityArchetype archetype, Entity prefabEntity, Entity hostNode, int areaIndex, int pieceIndex,
                                      List<float3> positions, ref Game.Simulation.TerrainHeightData terrainHeights,
                                      ref EntityCommandBuffer ecb)
        {
            Entity e = ecb.CreateEntity(archetype);
            ecb.SetComponent(e, new PrefabRef(prefabEntity));
            // No Owner. Since 1.7 the game draws owned fills, and fills without a layer, 200
            // priority steps lower (AreaBatchSystem.GetRendererPriority), which puts them under
            // road wear and dirt. Only an unowned fill on the Above layer keeps the old order.
            // The node link lives in TRLAreaLink; fills of a deleted node are removed by the
            // next pass (see PassNeeded).
            ecb.AddComponent(e, new GameAreas.SurfaceLayerData(GameAreas.SurfaceLayer.Above));
            ecb.AddComponent(e, new GameAreas.Area(GameAreas.AreaFlags.Complete));
            ecb.AddComponent(e, new TRLAreaLink { node = hostNode, areaIndex = areaIndex, pieceIndex = pieceIndex });

            var nodeBuf = ecb.AddBuffer<GameAreas.Node>(e);
            for (int i = 0; i < positions.Count; i++)
            {
                // Positions carry the real road surface height. At ground level the vanilla
                // terrain-follow convention (elevation float.MinValue, snapped to terrain) keeps
                // the fill on the ground when it is terraformed. On bridges and ramps that snap
                // would drop the fill to the ground below, so the deck height is kept and the
                // offset goes into m_Elevation: GroundHeightSystem only re-snaps nodes whose
                // elevation is float.MinValue.
                float ground = Game.Simulation.TerrainUtils.SampleHeight(ref terrainHeights, positions[i]);
                float dy = positions[i].y - ground;
                if (dy > 0.75f)
                {
                    nodeBuf.Add(new GameAreas.Node(positions[i], dy));
                }
                else
                {
                    var node = new GameAreas.Node(positions[i], float.MinValue);
                    node = GameAreas.AreaUtils.AdjustPosition(node, ref terrainHeights);
                    nodeBuf.Add(node);
                }
            }
        }
    }
}
