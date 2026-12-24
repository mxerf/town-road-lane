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
    /// whole streets. The game repeats a line mesh every <c>CurveProperties.m_OverrideLength</c>
    /// metres (or the mesh's own length), so a smaller value squeezes dash and gap together. It
    /// costs no extra lanes, unlike <see cref="Geometry.ShortDashes"/>, which suits junctions.
    /// </summary>
    internal static class ShortDashMeshes
    {
        private static readonly ILog log = Mod.log;

        public const string kWhite = "TownRoadLane White Dashed Line Mesh - Short";
        public const string kYellow = "TownRoadLane Yellow Dashed Line Mesh - Short";

        private static readonly (string source, string copy, float scale)[] kRecipes =
        {
            ("White Dashed Line Mesh - Dense", kWhite, 0.5f),
            ("Yellow Dashed Line Mesh - Long", kYellow, 0.3f),
        };

        /// <summary>Creates the copies that do not exist yet. Call before resolving meshes by
        /// name.</summary>
        public static void Ensure(PrefabSystem prefabSystem, EntityQuery meshPrefabQuery)
        {
            var names = new List<string>();
            foreach (var recipe in kRecipes) { names.Add(recipe.source); names.Add(recipe.copy); }
            var byName = LaneCloning.ResolveMeshes(prefabSystem, meshPrefabQuery, names);
            if (byName.ContainsKey(kWhite) && byName.ContainsKey(kYellow)) return;

            LogLineMeshes(prefabSystem, meshPrefabQuery);
            foreach (var (source, copy, scale) in kRecipes)
            {
                if (byName.ContainsKey(copy)) continue;
                if (!byName.TryGetValue(source, out var mesh)) { log.Warn($"short dashes: '{source}' not found, no '{copy}'"); continue; }
                if (!(prefabSystem.DuplicatePrefab(mesh, copy) is RenderPrefab clone) || !clone.TryGet<CurveProperties>(out var curve))
                {
                    log.Warn($"short dashes: '{source}' has no curve settings, '{copy}' keeps its pattern");
                    continue;
                }
                float length = PatternLength(mesh);
                curve.m_OverrideLength = length * scale;
                // MeshSystem has already run in this pass and only looks at prefabs created in the
                // same frame: without the update the copy stays without mesh data and draws nothing.
                prefabSystem.UpdatePrefab(clone);
                log.Info($"short dashes: '{copy}' repeats every {curve.m_OverrideLength:F2} m instead of {length:F2}");
            }
        }

        private static float PatternLength(RenderPrefab mesh)
            => mesh.TryGet<CurveProperties>(out var curve) && curve.m_OverrideLength != 0f
                ? curve.m_OverrideLength
                : MathUtils.Size(mesh.bounds).z;

        // What the game's line meshes are made of: shows whether another colour could share a
        // mesh through its texture area or colour channels.
        private static void LogLineMeshes(PrefabSystem prefabSystem, EntityQuery meshPrefabQuery)
        {
            using var entities = meshPrefabQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < entities.Length; i++)
            {
                if (!prefabSystem.TryGetPrefab<RenderPrefab>(entities[i], out var mesh) || mesh == null || !mesh.name.Contains("Line Mesh")) continue;
                bool hasCurve = mesh.TryGet<CurveProperties>(out var curve);
                bool hasDecal = mesh.TryGet<DecalProperties>(out var decal);
                log.Info($"line mesh '{mesh.name}': length={PatternLength(mesh):F2}, width={MathUtils.Size(mesh.bounds).x:F2}"
                    + (hasCurve ? $", tiling={curve.m_TilingCount}, geometryTiling={curve.m_GeometryTiling}" : ", no curve settings")
                    + (hasDecal ? $", texture=({decal.m_TextureArea.min.x:F3},{decal.m_TextureArea.min.y:F3})-({decal.m_TextureArea.max.x:F3},{decal.m_TextureArea.max.y:F3})" : ", no decal")
                    + $", materials={mesh.materialCount}, colours={(mesh.Has<ColorProperties>() ? "yes" : "no")}");
            }
        }
    }
}
