using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Re-applies layer tiling, relief and colour remap to the existing TerrainLayer
    /// assets in place, so scene and TerrainData references keep their GUIDs.
    ///
    /// This class used to carry its OWN copy of those numbers, and the copy had drifted:
    /// the worn-ground layer read 96 m against TerrainForge's 6 m — the value TerrainForge
    /// documents as the bug it fixed — and every normalScale and smoothness differed too.
    /// Running this step, or RepaintTerrainSurfaces which calls it, therefore reverted
    /// TerrainForge's tuning while reporting success. The table now lives in exactly one
    /// place (TerrainForge.LayerDefs) and this applies it. Do not reintroduce a local one.
    /// </summary>
    internal static class TerrainSurfaceUpgrade
    {
        [MenuItem("Let Gravity Wait/Pipeline/Upgrade Terrain Surfaces")]
        public static void Run()
        {
            int upgraded = 0, missing = 0;
            for (int i = 0; i < TerrainForge.LayerCount; i++)
            {
                string path = "Assets/Settings/" + TerrainForge.LayerAssetName(i) + ".asset";
                TerrainLayer layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
                if (layer == null)
                {
                    // Expected before the first ForgeTerrain of a new layer set: the asset
                    // is created there, not here. Warn rather than throw — this step must
                    // never be the thing that blocks a chain.
                    Debug.LogWarning("[TerrainSurfaces] Missing layer: " + path +
                                     " — run ForgeTerrain to create it.");
                    missing++;
                    continue;
                }

                TerrainForge.ApplyLayerSettings(layer, i);
                EditorUtility.SetDirty(layer);
                upgraded++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[TerrainSurfaces] Upgraded {upgraded}/{TerrainForge.LayerCount} " +
                      $"terrain layers in place ({missing} missing).");
        }
    }
}
