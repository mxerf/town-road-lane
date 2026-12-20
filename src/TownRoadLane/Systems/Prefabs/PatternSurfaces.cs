using System;
using Colossal.Logging;
using Game.Prefabs;
using Game.Rendering;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace TownRoadLane.Systems.Prefabs
{
    /// <summary>
    /// The mod's own fill surfaces: road paint (white, yellow) for the striped, crossed and
    /// chevron fills, plus the bike-lane green, bus-lane red and asphalt patch. Nothing is loaded
    /// from disk and no other mod is involved: each texture is drawn in code and put on a
    /// material the game copies as-is.
    ///
    /// The patterns themselves are not textures. A striped fill is many thin paint surfaces, one
    /// per bar, cut to the area outline by <see cref="TownRoadLane.Geometry.FillPatternGeometry"/>;
    /// the surfaces here only supply the flat colour.
    ///
    /// How the game uses a surface (Game.Rendering.AreaBatchSystem, 1.7.0f1): when a
    /// RenderedArea has m_Material set and m_Version == Original, the batch material is
    /// new Material(m_Material) and only colossal_AreaParameters and colossal_DecalLayerMask are
    /// written on top. Every other property, including the texture, comes from our material.
    /// </summary>
    public static class PatternSurfaces
    {
        private static readonly ILog log = Mod.log;

        // Prefab names are saved with the fill areas that use them, so they must never change.
        public const string kPavement = "TRL Pavement Concrete Surface";
        // Every paint surface name starts with this (emission finds the faded variants by it).
        public const string kPaintPrefix = "TRL Paint ";
        // Paint exists once per opacity level: level 0 is opaque, each level is kOpacityStep
        // more see-through. The level is part of the saved prefab name.
        public const int kOpacityLevels = 5;
        public const float kOpacityStep = 0.2f;
        public static string OpacityName(string paintName, int level) => level <= 0 ? paintName : paintName + " O" + level;

        public const string kPaintWhite = "TRL Paint White Surface";
        public const string kPaintYellow = "TRL Paint Yellow Surface";
        // Same yellow at the highest priority, so a junction box draws over lane markings.
        public const string kPaintYellowTop = "TRL Paint Yellow Top Surface";
        public const string kBikeGreen = "TRL Bike Green Surface";
        public const string kBusRed = "TRL Bus Red Surface";
        public const string kAsphalt = "TRL Asphalt Patch Surface";

        // Colours, sRGB.
        private static readonly Color32 kWhite = new Color32(222, 222, 216, 255);
        private static readonly Color32 kYellow = new Color32(236, 184, 28, 255);
        private static readonly Color32 kGreen = new Color32(54, 128, 66, 255);
        private static readonly Color32 kRed = new Color32(150, 44, 38, 255);
        private static readonly Color32 kAsphaltGrey = new Color32(34, 34, 37, 255);
        private static readonly Color32 kPavementGrey = new Color32(118, 119, 119, 255);

        private const string kSourceSurface = "Concrete Surface 01";
        private const string kAreaShader = "Shader Graphs/AreaDecalShader";

        private struct Recipe
        {
            public string name;
            public Color32 color;
            public float tileM;       // world size of one texture tile, metres
            public int size;          // texture size, pixels
            public int priority;      // renderer priority, must be within [-199, -1]
            public DecalLayers layers;
            public float smoothness;
            public float noise;       // brightness variation, 0 = flat colour
            public float edgeNoise;   // 0 = crisp outline, needed for thin paint bars
            public bool concrete;     // pavement concrete texture instead of a flat colour
            public int fadeLevels;    // also register this many faded variants (OpacityName)
            public float alpha;       // set by Create for the faded variants; 0 = opaque
        }

        public static void Create(PrefabSystem prefabSystem, World world)
        {
            if (!VanillaSurfaceLateClone.TryGetSource(prefabSystem, kSourceSurface, out var src, out var srcRa))
            {
                log.Error($"[pattern-surfaces] '{kSourceSurface}' not found: no own fills can be created");
                return;
            }
            Material template = FindTemplateMaterial(world, prefabSystem, srcRa);
            if (template == null)
            {
                log.Error("[pattern-surfaces] no area material template found: no own fills can be created");
                return;
            }

            // FindSidewalkTextures (borrowing the game's sidewalk textures) is deliberately not
            // called: the generated concrete was approved as it is. Call it here to try the real
            // textures; the concrete recipe picks them up when they are found.

            const DecalLayers onRoad = DecalLayers.Roads;
            const DecalLayers onGroundAndRoad = DecalLayers.Terrain | DecalLayers.Roads;

            var recipes = new[]
            {
                new Recipe { name = kPavement,       color = kPavementGrey, size = 512, tileM = 4f, priority = -20, layers = onGroundAndRoad, smoothness = 0.04f, concrete = true },
                new Recipe { name = kPaintWhite,     color = kWhite,  size = 64, tileM = 2f, priority = -10, layers = onRoad,          smoothness = 0.05f, noise = 0.03f, fadeLevels = kOpacityLevels - 1 },
                new Recipe { name = kPaintYellow,    color = kYellow, size = 64, tileM = 2f, priority = -10, layers = onRoad,          smoothness = 0.05f, noise = 0.03f, fadeLevels = kOpacityLevels - 1 },
                new Recipe { name = kPaintYellowTop, color = kYellow, size = 64, tileM = 2f, priority = -1,  layers = onGroundAndRoad, smoothness = 0.05f, noise = 0.03f, fadeLevels = kOpacityLevels - 1 },
                new Recipe { name = kBikeGreen,      color = kGreen,  size = 64, tileM = 4f, priority = -12, layers = onRoad,          smoothness = 0.15f, noise = 0.05f, edgeNoise = 0.5f },
                new Recipe { name = kBusRed,         color = kRed,    size = 64, tileM = 4f, priority = -12, layers = onRoad,          smoothness = 0.15f, noise = 0.05f, edgeNoise = 0.5f },
                new Recipe { name = kAsphalt,        color = kAsphaltGrey, size = 128, tileM = 3f, priority = -14, layers = onGroundAndRoad, smoothness = 0.2f, noise = 0.12f, edgeNoise = 0.5f },
            };
            int created = 0;
            foreach (var recipe in recipes)
            {
                created += Add(prefabSystem, src, srcRa, template, recipe);
                for (int level = 1; level <= recipe.fadeLevels; level++)
                {
                    var faded = recipe;
                    faded.name = OpacityName(recipe.name, level);
                    faded.alpha = 1f - level * kOpacityStep;
                    created += Add(prefabSystem, src, srcRa, template, faded);
                }
            }
            log.Info($"[pattern-surfaces] registered {created} own fill surface(s) (template material '{template.name}', shader '{template.shader.name}')");
        }

        /// <summary>The material the game itself uses for surfaces that bring only textures
        /// (AreasConfigurationPrefab.m_RenderedAreaMaterial); it is the alpha-blended area decal.
        /// Falls back to the concrete surface's own material, then to the shader by name.</summary>
        private static Material FindTemplateMaterial(World world, PrefabSystem prefabSystem, RenderedArea srcRa)
        {
            try
            {
                using var query = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<AreasConfigurationData>());
                if (!query.IsEmptyIgnoreFilter
                    && prefabSystem.TryGetPrefab<AreasConfigurationPrefab>(query.GetSingletonEntity(), out var config)
                    && config != null && config.m_RenderedAreaMaterial != null)
                    return config.m_RenderedAreaMaterial;
            }
            catch (Exception e)
            {
                log.Warn($"[pattern-surfaces] areas configuration lookup failed ({e.Message}), trying fallbacks");
            }
            if (srcRa.m_Material != null) return srcRa.m_Material;
            var shader = Shader.Find(kAreaShader);
            return shader != null ? new Material(shader) { name = "TRL area template" } : null;
        }

        // The game's own sidewalk textures, when they can be found (see FindSidewalkTextures).
        private static Texture _sidewalkBase, _sidewalkNormal, _sidewalkMask;
        private static float _sidewalkTileM = 4f;

        /// <summary>
        /// Looks for the road sidewalk's mesh among the loaded mesh prefabs and borrows its
        /// textures, so the concrete fill is the same concrete the pavements use. The mesh
        /// prefab's own material is asked for without virtual texturing, which gives ordinary
        /// textures that our area material can sample. Every candidate is logged, so a wrong
        /// pick can be corrected by name.
        /// </summary>
        private static void FindSidewalkTextures(PrefabSystem prefabSystem, World world)
        {
            if (_sidewalkBase != null) return;
            try
            {
                using var query = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<MeshData>(), ComponentType.ReadOnly<PrefabData>());
                using var entities = query.ToEntityArray(Unity.Collections.Allocator.Temp);
                RenderPrefab best = null;
                int bestScore = int.MinValue;
                var seen = new System.Text.StringBuilder();
                for (int i = 0; i < entities.Length; i++)
                {
                    if (!prefabSystem.TryGetPrefab<RenderPrefab>(entities[i], out var mesh) || mesh == null) continue;
                    string lower = (mesh.name ?? "").ToLowerInvariant();
                    if (!lower.Contains("sidewalk") && !lower.Contains("pavement")) continue;
                    if (mesh.TryGet<DecalProperties>(out _)) continue;   // decals are not the slab itself
                    // Prefer the plain, full-detail sidewalk piece over corners, ramps and LODs.
                    int score = (lower.Contains("sidewalk") ? 10 : 0)
                        - (lower.Contains("lod") ? 20 : 0)
                        - (lower.Contains("corner") || lower.Contains("ramp") || lower.Contains("crossing") || lower.Contains("stop") ? 5 : 0)
                        - (lower.Contains("gravel") || lower.Contains("tram") || lower.Contains("train") || lower.Contains("bridge") || lower.Contains("tunnel") ? 8 : 0)
                        - lower.Length / 16;
                    if (seen.Length < 1800) seen.Append(" '").Append(mesh.name).Append("'(").Append(score).Append(')');
                    if (score > bestScore) { bestScore = score; best = mesh; }
                }
                log.Info($"[pattern-surfaces] sidewalk mesh candidates:{(seen.Length == 0 ? " none" : seen.ToString())}");
                if (best == null) return;

                for (int m = 0; m < best.materialCount && _sidewalkBase == null; m++)
                {
                    Material source = best.ObtainMaterial(m, useVT: false);
                    if (source == null) continue;
                    Texture baseMap = source.HasProperty("_BaseColorMap") ? source.GetTexture("_BaseColorMap") : null;
                    if (baseMap == null) continue;
                    _sidewalkBase = baseMap;
                    _sidewalkNormal = source.HasProperty("_NormalMap") ? source.GetTexture("_NormalMap") : null;
                    _sidewalkMask = source.HasProperty("_MaskMap") ? source.GetTexture("_MaskMap") : null;
                    log.Info($"[pattern-surfaces] concrete fill uses the game's sidewalk textures from '{best.name}' material {m} "
                        + $"(base '{baseMap.name}' {baseMap.width}x{baseMap.height}, normal {(_sidewalkNormal != null ? "yes" : "no")}, mask {(_sidewalkMask != null ? "yes" : "no")}), tiled every {_sidewalkTileM} m");
                }
                if (_sidewalkBase == null)
                    log.Warn($"[pattern-surfaces] sidewalk mesh '{best.name}' gave no readable base texture; concrete fill keeps the generated texture");
            }
            catch (Exception e)
            {
                log.Warn($"[pattern-surfaces] sidewalk texture lookup failed ({e.GetType().Name}: {e.Message}); concrete fill keeps the generated texture");
            }
        }

        private static int Add(PrefabSystem prefabSystem, SurfacePrefab src, RenderedArea srcRa, Material template, Recipe r)
        {
            if (prefabSystem.TryGetPrefab(new PrefabID(nameof(SurfacePrefab), r.name), out _)) return 0; // already registered

            byte alpha = r.alpha > 0f ? (byte)math.round(r.alpha * 255f) : (byte)255;
            var texture = r.concrete
                ? RenderConcrete(r.name + " BaseColor", r.size, r.color)
                : RenderFlat(r.name + " BaseColor", r.size, r.color, r.noise, alpha);
            var material = new Material(template) { name = r.name + " Material" };
            // The same properties the game writes for a texture-only surface, so the result does
            // not depend on whatever the template happened to carry.
            material.SetTexture("_BaseColorMap", texture);
            material.SetTexture("_NormalMap", null);
            material.SetTexture("_MaskMap", null);
            bool vanillaConcrete = r.concrete && _sidewalkBase != null;
            if (vanillaConcrete)
            {
                r.tileM = _sidewalkTileM;
                material.SetTexture("_BaseColorMap", _sidewalkBase);
                material.SetTexture("_NormalMap", _sidewalkNormal);
                material.SetTexture("_MaskMap", _sidewalkMask);
            }
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", r.smoothness);
            material.SetFloat("_NormalOpacity", vanillaConcrete && _sidewalkNormal != null ? 1f : 0f);
            material.SetFloat("_MetallicOpacity", 1f);
            material.SetFloat("_NormalAlphaSource", 0f);
            material.SetFloat("_MetallicAlphaSource", 0f);
            material.SetFloat("colossal_UVScale", 1f / r.tileM);
            material.SetFloat("colossal_EdgeNormal", 0f);
            material.SetVector("colossal_EdgeFadeRange", new Vector4(1f, 0f, 0f, 0f));
            material.SetVector("colossal_EdgeNormalRange", new Vector4(0.7f, 0.5f, 0f, 0f));
            material.SetVector("colossal_EdgeNoise", new Vector4(r.edgeNoise, 0.5f, 0f, 0f));

            var prefab = VanillaSurfaceLateClone.MakeClone(src, srcRa, r.name);
            prefab.TryGet<RenderedArea>(out var ra);
            ra.m_Version = RenderedArea.Version.Original;
            ra.m_Material = material;
            ra.m_BaseColorMap = null;
            ra.m_NormalMap = null;
            ra.m_MaskMap = null;
            ra.m_Roundness = 0f;
            ra.m_RendererPriority = math.clamp(r.priority, -199, -1);
            ra.m_DecalLayerMask = r.layers;
            ra.m_UVScale = 1f / r.tileM;
            material.SetFloat("colossal_DecalLayerMask", (float)(uint)ra.m_DecalLayerMask);
            prefabSystem.AddPrefab(prefab);
            return 1;
        }

        /// <summary>One flat colour with a little per-pixel brightness variation, so large
        /// painted areas do not look like plastic.</summary>
        private static Texture2D RenderFlat(string name, int size, Color32 color, float noise, byte alpha)
        {
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float shade = noise > 0f ? 1f + (Hash(x, y) - 0.5f) * 2f * noise : 1f;
                    pixels[y * size + x] = new Color32(
                        (byte)math.clamp(color.r * shade, 0f, 255f),
                        (byte)math.clamp(color.g * shade, 0f, 255f),
                        (byte)math.clamp(color.b * shade, 0f, 255f),
                        alpha);
                }
            }
            return MakeTexture(name, size, pixels);
        }

        /// <summary>
        /// Pavement concrete: a light grey with soft large-scale mottling, fine grain and sparse
        /// darker pores. Every noise layer repeats exactly across the texture, so it tiles
        /// without a seam.
        /// </summary>
        private static Texture2D RenderConcrete(string name, int size, Color32 color)
        {
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / size, v = (float)y / size;
                    float mottling = TileNoise(u, v, 3) * 0.5f + TileNoise(u, v, 7) * 0.5f;      // patches of 1.3 m and 0.6 m
                    // Tuned against the 1.7 sidewalk: a mid grey with a clearly visible, slightly
                    // coarse grain, and only faint large-scale patches.
                    float coarse = TileNoise(u, v, 64) * 0.5f + TileNoise(u, v, 128) * 0.5f;     // grains of 3 to 6 cm
                    float fine = Hash(x, y);                                                     // per-texel sand
                    float shade = 1f + (mottling - 0.5f) * 0.08f + (coarse - 0.5f) * 0.30f + (fine - 0.5f) * 0.16f;
                    float pore = Hash(x * 7 + 3, y * 13 + 5);
                    if (pore > 0.985f) shade *= 0.72f;        // dark pores
                    else if (pore < 0.012f) shade *= 1.14f;   // light aggregate specks
                    pixels[y * size + x] = new Color32(
                        (byte)math.clamp(color.r * shade, 0f, 255f),
                        (byte)math.clamp(color.g * shade, 0f, 255f),
                        (byte)math.clamp(color.b * shade, 0f, 255f),
                        255);
                }
            }
            return MakeTexture(name, size, pixels);
        }

        /// <summary>Smooth value noise with <paramref name="cells"/> cells across the texture;
        /// the lattice wraps, so the result tiles.</summary>
        private static float TileNoise(float u, float v, int cells)
        {
            float fx = u * cells, fy = v * cells;
            int x0 = (int)math.floor(fx), y0 = (int)math.floor(fy);
            float tx = math.smoothstep(0f, 1f, fx - x0), ty = math.smoothstep(0f, 1f, fy - y0);
            int x1 = (x0 + 1) % cells, y1 = (y0 + 1) % cells;
            x0 %= cells; y0 %= cells;
            int salt = cells * 131;
            float a = Hash(x0 + salt, y0), b = Hash(x1 + salt, y0), c = Hash(x0 + salt, y1), d = Hash(x1 + salt, y1);
            return math.lerp(math.lerp(a, b, tx), math.lerp(c, d, tx), ty);
        }

        private static Texture2D MakeTexture(string name, int size, Color32[] pixels)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true, linear: false)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
                hideFlags = HideFlags.DontSave,
            };
            texture.SetPixels32(pixels);
            texture.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return texture;
        }

        private static float Hash(int x, int y)
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
        }
    }
}
