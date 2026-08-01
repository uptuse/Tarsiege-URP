using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Breaks up terrain repetition without adding a fifth splat layer/render pass.
    /// Updates the existing TerrainLayer assets in place so scene and TerrainData
    /// references remain stable.
    /// </summary>
    internal static class TerrainSurfaceUpgrade
    {
        readonly struct Settings
        {
            internal readonly string slug;
            internal readonly float tile;
            internal readonly Vector2 offset;
            internal readonly float normalScale;
            internal readonly float smoothness;
            internal readonly Vector4 remapMax;

            internal Settings(string slug, float tile, Vector2 offset,
                float normalScale, float smoothness, Vector4 remapMax)
            {
                this.slug = slug;
                this.tile = tile;
                this.offset = offset;
                this.normalScale = normalScale;
                this.smoothness = smoothness;
                this.remapMax = remapMax;
            }
        }

        // Prime-ish, unrelated offsets stop landmarks in different sources from
        // lining up. Larger world-space tile sizes lower the number of recognizable
        // repetitions while retaining ample texel density from the 2K sources.
        static readonly Settings[] LayerSettings =
        {
            new("forrest_ground_01",   18f, new Vector2(7.3f, 13.7f), 0.72f, 0.12f,
                new Vector4(0.55f, 0.78f, 0.52f, 1f)),
            new("aerial_grass_rock",  512f, new Vector2(173f, 289f), 0.45f, 0.10f,
                new Vector4(0.60f, 0.78f, 0.55f, 1f)),
            // The rock scan contains recognizable slabs. At 31 m it wallpapered
            // entire mountain sides; 112 m makes those slabs geological-scale.
            new("rock_face_03",       112f, new Vector2(41.9f, 17.1f), 0.62f, 0.20f,
                new Vector4(0.48f, 0.60f, 0.44f, 1f)),
            // This layer covers scree, paths and aprons. It needs a macro period too,
            // and a cooler remap so its edge can actually merge into meadow green.
            new("brown_mud_leaves_01", 96f, new Vector2(29.7f, 53.2f), 0.42f, 0.06f,
                new Vector4(0.47f, 0.61f, 0.43f, 1f)),
        };

        [MenuItem("Tarsiege/Pipeline/Upgrade Terrain Surfaces")]
        public static void Run()
        {
            int upgraded = 0;
            foreach (Settings settings in LayerSettings)
            {
                string path = "Assets/Settings/Layer_" + settings.slug + ".asset";
                TerrainLayer layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
                if (layer == null)
                {
                    Debug.LogWarning("[TerrainSurfaces] Missing layer: " + path);
                    continue;
                }

                layer.tileSize = new Vector2(settings.tile, settings.tile);
                layer.tileOffset = settings.offset;
                layer.normalScale = settings.normalScale;
                layer.smoothness = settings.smoothness;
                layer.diffuseRemapMin = Vector4.zero;
                layer.diffuseRemapMax = settings.remapMax;
                EditorUtility.SetDirty(layer);
                upgraded++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[TerrainSurfaces] Upgraded {upgraded} terrain layers in place.");
        }
    }
}
