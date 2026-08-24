using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Tarsiege
{
    [CreateAssetMenu(menuName = "Let Gravity Wait/Presentation/Visual Quality Profile")]
    public sealed class VisualQualityProfile : ScriptableObject
    {
        public VisualQualityTier tier;
        [Range(0, 5)] public int unityQualityLevel = 3;
        [Min(30)] public int targetFrameRate = 120;
        [Min(25f)] public float shadowDistance = 100f;
        [Min(1)] public int shadowCascades = 4;
        [Min(0.1f)] public float lodBias = 1.5f;
        [Min(0f)] public float grassDistance = 260f;
        [Min(0f)] public float detailDensity = 1f;
        [Min(0)] public int maxPooledFx = 192;
        [Min(0)] public int maxTransientLights = 24;
        [Min(0)] public int maxPersistentDecals = 128;

        [Header("Pipeline")]
        [Tooltip("URP asset carrying this tier's renderer features. Unlike HDRP, URP cannot " +
                 "toggle SSAO/SSR/decals per frame through Volume components: they are " +
                 "Renderer Features baked into a pipeline asset. A tier therefore swaps the " +
                 "whole asset. Built by UrpSetup.")]
        public UniversalRenderPipelineAsset pipelineAsset;

        [Header("Feature intent (drives UrpSetup, not runtime)")]
        [Tooltip("Recorded so UrpSetup can bake the matching Renderer Features into " +
                 "pipelineAsset. Setting these at runtime does nothing on URP.")]
        public bool ambientOcclusion = true;
        public bool highQualityReflections = true;
        [Tooltip("Height fog (TarsiegeAtmosphereFeature). Always on: the pass is nearly free " +
                 "and aerial perspective is a readability cue, not a luxury.")]
        public bool volumetrics;
        [Tooltip("Raymarched cloud layer on the SkyRig. The most expensive sky element by far " +
                 "(~3ms at 1080p), so the Performance tier does without it.")]
        public bool volumetricClouds;
        [Tooltip("Unsupported in URP 17 without a custom pass.")]
        public bool screenSpaceReflections;
        [Tooltip("Unsupported in URP (no screen-space GI).")]
        public bool screenSpaceGlobalIllumination;
        [Tooltip("Screen-space contact shadows (TarsiegeAtmosphereFeature). Baked into the " +
                 "tier's renderer asset by UrpSetup, so this is authoring intent, not a runtime " +
                 "switch.")]
        public bool contactShadows;

        [Tooltip("Applied to EVERY camera by Apply(), so this — not the value SceneForge " +
                 "authors on the camera — is the far clip that ships. It must clear the " +
                 "terrain, not the play corridor: the map spans 0..4096 and the sites sit " +
                 "~1500 m from centre, so the far corner is up to ~4400 m away. Below that " +
                 "the terrain's own far edge clips and the horizon reads as a hard cutoff.")]
        [Min(500f)] public float cameraFarClip = 6000f;
        [Tooltip("URP render scale for this tier. URP resolves at renderScale and upscales " +
                 "with the asset's upscaling filter, so unlike HDRP DRS this is a direct " +
                 "asset setting rather than a per-frame scaler.")]
        [Range(0.5f, 2f)] public float renderScale = 1f;

        /// <summary>
        /// Whether the active tier wants the cloud layer. The cloud dome is scene geometry, not a
        /// renderer feature, so it cannot ride the pipeline-asset swap the way SSAO and contact
        /// shadows do — SkyDirector reads this instead.
        /// </summary>
        public static bool CloudsEnabled { get; private set; } = true;

        public void Apply()
        {
            CloudsEnabled = volumetricClouds;
            int quality = Mathf.Clamp(unityQualityLevel, 0, QualitySettings.names.Length - 1);
            QualitySettings.SetQualityLevel(quality, true);
            // vsync and the cap belong to the player (DisplayApplier), not the tier —
            // a quality switch must not silently undo a display choice. The authored
            // targetFrameRate remains the fallback for headless/benchmark contexts
            // where DisplayApplier is deliberately inert.
            if (Application.isBatchMode)
            {
                Application.targetFrameRate = targetFrameRate;
                QualitySettings.vSyncCount = 0;
            }
            else
            {
                DisplayApplier.Apply(SettingsStore.Current);
            }
            QualitySettings.shadowDistance = shadowDistance;
            QualitySettings.shadowCascades = shadowCascades;
            QualitySettings.lodBias = lodBias;

            if (pipelineAsset != null)
            {
                pipelineAsset.renderScale = Mathf.Clamp(renderScale, 0.5f, 2f);
                pipelineAsset.shadowDistance = shadowDistance;
                pipelineAsset.shadowCascadeCount = Mathf.Clamp(shadowCascades, 1, 4);
                // Assigning per quality level is what actually swaps renderer features.
                QualitySettings.renderPipeline = pipelineAsset;
            }
            else
            {
                Debug.LogWarning($"[VisualQuality] {name} has no pipelineAsset; " +
                                 "tier renderer features and render scale will not apply. " +
                                 "Run UrpSetup.");
            }

            if (Terrain.activeTerrains != null)
                foreach (var terrain in Terrain.activeTerrains)
                {
                    terrain.detailObjectDistance = grassDistance;
                    terrain.detailObjectDensity = detailDensity;
                }

            foreach (var camera in FindObjectsByType<Camera>(
                         FindObjectsInactive.Include))
                camera.farClipPlane = cameraFarClip;

            foreach (var probe in FindObjectsByType<ReflectionProbe>(
                         FindObjectsInactive.Include))
                if (probe.mode == ReflectionProbeMode.Realtime)
                    probe.enabled = highQualityReflections;

            FxUtil.GlobalInstanceBudget = maxPooledFx;
        }
    }
}
