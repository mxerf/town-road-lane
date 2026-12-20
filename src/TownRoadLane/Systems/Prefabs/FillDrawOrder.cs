using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Colossal.Logging;
using Game.Prefabs;
using Game.Rendering;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace TownRoadLane.Systems.Prefabs
{
    /// <summary>
    /// Puts the mod's fills above road wear and dirt, and below lane markings.
    ///
    /// Why this is needed: the game orders decals by material render queue. A lane decal (wear,
    /// dirt, a marking line) gets "shader queue + its prefab's renderer priority"
    /// (ManagedBatchSystem), but every fill surface is pinned to the bare shader queue
    /// (AreaBatchSystem), whatever its own priority says. So any lane decal with a priority above
    /// zero is drawn over every fill, and nothing a surface prefab can declare changes that.
    ///
    /// What this does: it reads the priorities the lane decals actually have, picks a queue
    /// offset between the highest wear decal and the lowest marking line, and writes it onto the
    /// batch materials of the mod's own surfaces. Vanilla prefabs and other mods' surfaces are
    /// not touched. The game rebuilds batch materials now and then, so this is re-applied.
    /// </summary>
    public static class FillDrawOrder
    {
        private static readonly ILog log = Mod.log;

        private const string kBatchPrefix = "Area batch (TRL ";
        // Decals that belong under a fill, and decals that belong over it, by prefab name.
        private static readonly string[] kUnderWords = { "wear", "dirt", "tire", "tyre", "skid", "stain", "crack", "patch", "leak", "oil" };
        private static readonly string[] kOverWords = { "line", "marking", "arrow", "crosswalk", "crossing", "stop", "yield", "symbol" };

        private static FieldInfo _batchListField;
        private static FieldInfo _materialField;
        private static bool _reflectionFailed;

        private static int _scannedMeshCount = -1;
        private static int _fillOffset;   // ordinary fills
        private static int _topOffset;    // junction box: over the markings too
        private static bool _offsetsKnown;
        // The scan repeats whenever the decal mesh count changes, which happens many times while
        // asset packs import. Log only when the result changes, and the overlap warning once per
        // session: repeated warnings get the mod flagged as noisy by Skyve.
        private static bool _overlapWarned;

        /// <summary>Call regularly from the main thread. Cheap when nothing changed.</summary>
        public static void Apply(World world, PrefabSystem prefabSystem, EntityQuery decalMeshes)
        {
            if (_reflectionFailed) return;
            try
            {
                int meshCount = decalMeshes.CalculateEntityCount();
                if (meshCount != _scannedMeshCount)
                {
                    _scannedMeshCount = meshCount;
                    ScanDecalPriorities(prefabSystem, decalMeshes);
                }
                if (!_offsetsKnown) return;

                var batchSystem = world.GetExistingSystemManaged<AreaBatchSystem>();
                if (batchSystem == null) return;
                if (_batchListField == null)
                {
                    _batchListField = typeof(AreaBatchSystem).GetField("m_ManagedBatchData", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (_batchListField == null) { Fail("AreaBatchSystem.m_ManagedBatchData not found"); return; }
                }
                if (!(_batchListField.GetValue(batchSystem) is IList batches)) return;

                int changed = 0;
                for (int i = 0; i < batches.Count; i++)
                {
                    object batch = batches[i];
                    if (batch == null) continue;
                    if (_materialField == null)
                    {
                        _materialField = batch.GetType().GetField("m_Material", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        if (_materialField == null) { Fail("ManagedBatchData.m_Material not found"); return; }
                    }
                    var material = _materialField.GetValue(batch) as Material;
                    if (material == null || material.shader == null) continue;
                    if (!material.name.StartsWith(kBatchPrefix, StringComparison.Ordinal)) continue;

                    bool top = material.name.Contains(PatternSurfaces.kPaintYellowTop);
                    int want = material.shader.renderQueue + (top ? _topOffset : _fillOffset);
                    if (material.renderQueue == want) continue;
                    material.renderQueue = want;
                    changed++;
                }
                if (changed > 0)
                    log.Info($"[fill-order] set draw order on {changed} fill material(s): fills +{_fillOffset}, junction box +{_topOffset}");
            }
            catch (Exception e)
            {
                Fail(e.GetType().Name + ": " + e.Message);
            }
        }

        private static void Fail(string why)
        {
            _reflectionFailed = true;
            log.Warn($"[fill-order] disabled ({why}); fills keep the game's default order and may show road wear on top");
        }

        /// <summary>Reads every decal mesh's renderer priority and derives the two offsets.</summary>
        private static void ScanDecalPriorities(PrefabSystem prefabSystem, EntityQuery decalMeshes)
        {
            int underMax = int.MinValue, overMin = int.MaxValue, overMax = int.MinValue;
            string underName = null, overMinName = null;
            var byPriority = new SortedDictionary<int, string>();
            using (var entities = decalMeshes.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    if (!prefabSystem.TryGetPrefab<PrefabBase>(entities[i], out var prefab) || prefab == null) continue;
                    if (!prefab.TryGet<DecalProperties>(out var decal) || decal == null) continue;
                    string name = prefab.name ?? "";
                    string lower = name.ToLowerInvariant();
                    int p = decal.m_RendererPriority;
                    if (!byPriority.TryGetValue(p, out var names)) byPriority[p] = name;
                    else if (names.Split('|').Length < 6) byPriority[p] = names + "|" + name;

                    if (ContainsAny(lower, kUnderWords))
                    {
                        if (p > underMax) { underMax = p; underName = name; }
                    }
                    else if (ContainsAny(lower, kOverWords))
                    {
                        if (p < overMin) { overMin = p; overMinName = name; }
                        if (p > overMax) overMax = p;
                    }
                }
            }

            if (byPriority.Count == 0) return;   // decal prefabs not loaded yet

            // Fills go just above the highest wear decal. At an equal queue the game's own
            // lane decals still win over a fill, so sharing the lowest marking's queue keeps
            // markings on top.
            int fill = underMax == int.MinValue ? 0 : underMax + 1;
            if (overMin != int.MaxValue && fill > overMin && !_overlapWarned)
            {
                _overlapWarned = true;
                log.Warn($"[fill-order] wear decal '{underName}' (priority {underMax}) ranks above marking '{overMinName}' (priority {overMin}); fills are placed above the wear and will also cover markings of priority below {fill}");
            }
            int fillOffset = Math.Max(fill, 0);
            int topOffset = Math.Max(fillOffset, overMax == int.MinValue ? fillOffset : overMax + 1);
            bool changed = !_offsetsKnown || fillOffset != _fillOffset || topOffset != _topOffset;
            _fillOffset = fillOffset;
            _topOffset = topOffset;
            _offsetsKnown = true;
            if (!changed) return;

            var table = new System.Text.StringBuilder();
            foreach (var pair in byPriority) table.Append(' ').Append(pair.Key).Append("='").Append(pair.Value).Append("';");
            log.Info($"[fill-order] decal priorities seen (up to 6 examples each):{table}");
            log.Info($"[fill-order] highest wear/dirt decal: {(underName == null ? "none found" : $"'{underName}' at {underMax}")}; lowest marking: {(overMinName == null ? "none found" : $"'{overMinName}' at {overMin}")}; fills use +{_fillOffset}, junction box +{_topOffset}");
        }

        private static bool ContainsAny(string text, string[] words)
        {
            for (int i = 0; i < words.Length; i++)
                if (text.Contains(words[i])) return true;
            return false;
        }
    }
}
