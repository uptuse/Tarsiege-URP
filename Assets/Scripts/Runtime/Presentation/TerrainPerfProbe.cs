using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege
{
    /// <summary>
    /// Command-line switches for isolating terrain frame cost, so one build can serve a
    /// whole A/B instead of one build per configuration.
    ///
    ///   -terrain-pixel-error N   raise Terrain.heightmapPixelError (default ~5).
    ///                            Cranking it collapses patch LOD. If frame time drops
    ///                            hard, GEOMETRY is the cost.
    ///   -terrain-stock-shader    swap the terrain to the pipeline's default material,
    ///                            dropping Tarsiege/TerrainTriplanar's world-projected
    ///                            rock and baked occlusion. If frame time drops hard,
    ///                            the SHADER is the cost.
    ///   -terrain-basemap N       override Terrain.basemapDistance. The scene ships
    ///                            4000 ("far hills keep splat texture"), which disables
    ///                            Unity's cheap distant-basemap path across the whole
    ///                            4 km map — every pixel pays full splat shading. If
    ///                            N=600 recovers real time, that authored value is the
    ///                            cost. Unlike pixelError (comment in SceneForge records
    ///                            8 was already tried and saved little on an M4), this
    ///                            one has never been measured.
    ///
    /// Self-installs after scene load rather than being forge-placed, so measuring
    /// needs no scene regeneration — the thing being measured must not change to
    /// measure it.
    ///
    /// Both switches are inert without their flag, so this is safe to ship.
    /// </summary>
    public static class TerrainPerfProbe
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Apply()
        {
            string[] args = System.Environment.GetCommandLineArgs();
            float pixelError = -1f;
            float basemap = -1f;
            bool stockShader = false;

            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].Equals("-terrain-stock-shader", System.StringComparison.OrdinalIgnoreCase))
                    stockShader = true;
                else if (args[i].Equals("-terrain-pixel-error", System.StringComparison.OrdinalIgnoreCase) &&
                         i + 1 < args.Length &&
                         float.TryParse(args[i + 1], out float v))
                    pixelError = v;
                else if (args[i].Equals("-terrain-basemap", System.StringComparison.OrdinalIgnoreCase) &&
                         i + 1 < args.Length &&
                         float.TryParse(args[i + 1], out float b))
                    basemap = b;
            }

            if (pixelError < 0f && basemap < 0f && !stockShader) return;

            var terrains = Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None);
            if (terrains == null || terrains.Length == 0)
            {
                Debug.LogWarning("[TerrainPerfProbe] No Terrain found; flags ignored.");
                return;
            }

            foreach (Terrain t in terrains)
            {
                if (t == null) continue;
                if (pixelError >= 0f) t.heightmapPixelError = pixelError;
                if (basemap >= 0f) t.basemapDistance = basemap;
                if (stockShader)
                {
                    RenderPipelineAsset rp = GraphicsSettings.currentRenderPipeline;
                    Material stock = rp != null ? rp.defaultTerrainMaterial : null;
                    if (stock != null) t.materialTemplate = stock;
                    else Debug.LogWarning("[TerrainPerfProbe] No default terrain material; " +
                                          "left on the custom shader.");
                }
            }

            Debug.Log(string.Format(
                "[TerrainPerfProbe] terrains={0} pixelError={1} basemap={2} stockShader={3}",
                terrains.Length,
                pixelError >= 0f ? pixelError.ToString("0.##") : "unchanged",
                basemap >= 0f ? basemap.ToString("0.#") : "unchanged",
                stockShader));
        }
    }
}
