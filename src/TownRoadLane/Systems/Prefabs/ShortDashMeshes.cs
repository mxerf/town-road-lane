using System.Collections.Generic;
using Colossal.Logging;
using Colossal.Mathematics;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;

namespace TownRoadLane.Systems.Prefabs
{
    /// <summary>
    /// Copies of the game's dashed line meshes with a shorter pattern, for lines that run along
    /// whole streets. The game stretches a line mesh over <c>CurveProperties.m_OverrideLength</c>
    /// metres (or the mesh's own length), which hold <c>m_TilingCount</c> dashes, so a smaller
    /// value squeezes dash and gap together. It costs no extra lanes, unlike
    /// <see cref="Geometry.ShortDashes"/>, which suits junctions.
    /// </summary>
    internal static class ShortDashMeshes
    {
        private static readonly ILog log = Mod.log;

        public const string kWhite = "TownRoadLane White Dashed Line Mesh - Short";
        public const string kYellow = "TownRoadLane Yellow Dashed Line Mesh - Short";

        // One dash with its gap. The game takes no mesh length below 1 m.
        private const float kDashAndGapM = 1.5f;

        private static readonly (string source, string copy)[] kRecipes =
        {
            ("White Dashed Line Mesh - Dense", kWhite),
            ("Yellow Dashed Line Mesh - Long", kYellow),
        };

        /// <summary>Creates the copies that do not exist yet. Call before resolving meshes by
        /// name.</summary>
        public static void Ensure(PrefabSystem prefabSystem, EntityQuery meshPrefabQuery)
        {
            var names = new List<string>();
            foreach (var recipe in kRecipes) { names.Add(recipe.source); names.Add(recipe.copy); }
            var byName = LaneCloning.ResolveMeshes(prefabSystem, meshPrefabQuery, names);
            if (byName.ContainsKey(kWhite) && byName.ContainsKey(kYellow)) return;

            foreach (var (source, copy) in kRecipes)
            {
                if (byName.ContainsKey(copy)) continue;
                if (!byName.TryGetValue(source, out var mesh)) { log.Warn($"short dashes: '{source}' not found, no '{copy}'"); continue; }
                if (!(prefabSystem.DuplicatePrefab(mesh, copy) is RenderPrefab clone) || !clone.TryGet<CurveProperties>(out var curve))
                {
                    log.Warn($"short dashes: '{source}' has no curve settings, '{copy}' keeps its pattern");
                    continue;
                }
                curve.m_OverrideLength = kDashAndGapM * System.Math.Max(1, curve.m_TilingCount);
                // MeshSystem has already run in this pass and only looks at prefabs created in the
                // same frame: without the update the copy stays without mesh data and draws nothing.
                prefabSystem.UpdatePrefab(clone);
            }
        }
    }
}
