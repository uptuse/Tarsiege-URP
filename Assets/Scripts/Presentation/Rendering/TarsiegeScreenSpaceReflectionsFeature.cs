using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace Tarsiege
{
    /// <summary>
    /// Conservative screen-space reflections for Showcase quality. The shader limits the
    /// contribution to upward-facing hard surfaces and grazing angles so terrain and characters
    /// do not acquire the mirror-like look of an unmasked fullscreen SSR implementation.
    /// </summary>
    public sealed class TarsiegeScreenSpaceReflectionsFeature : ScriptableRendererFeature
    {
        [SerializeField] Shader shader;
        [Range(8, 48)] [SerializeField] int steps = 28;
        [Range(0.05f, 1f)] [SerializeField] float intensity = 0.28f;
        [Range(10f, 250f)] [SerializeField] float maxDistance = 100f;
        [Range(0.02f, 1f)] [SerializeField] float thickness = 0.25f;

        Material _material;
        SsrPass _pass;

        static readonly int StepsId = Shader.PropertyToID("_SsrSteps");
        static readonly int IntensityId = Shader.PropertyToID("_SsrIntensity");
        static readonly int MaxDistanceId = Shader.PropertyToID("_SsrMaxDistance");
        static readonly int ThicknessId = Shader.PropertyToID("_SsrThickness");

public override void Create()
        {
#if UNITY_SERVER
            // Dedicated-server builds intentionally contain no shaders. URP still creates its
            // renderer features during startup, so leave this presentation feature inert.
            return;
#else
            if (shader == null) shader = Shader.Find("Tarsiege/ScreenSpaceReflections");
            if (shader == null)
            {
                Debug.LogError("[SSR] Tarsiege/ScreenSpaceReflections shader not found.");
                return;
            }

            if (_material == null) _material = CoreUtils.CreateEngineMaterial(shader);
            _material.SetFloat(StepsId, steps);
            _material.SetFloat(IntensityId, intensity);
            _material.SetFloat(MaxDistanceId, maxDistance);
            _material.SetFloat(ThicknessId, thickness);

            _pass = new SsrPass(_material)
            {
                // Reflections feed contact shadows, height fog, bloom and tonemapping.
                renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing - 1
            };
            _pass.ConfigureInput(ScriptableRenderPassInput.Depth |
                                 ScriptableRenderPassInput.Normal);
#endif
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
        {
            CameraType type = data.cameraData.cameraType;
            if (_pass != null && (type == CameraType.Game || type == CameraType.SceneView))
                renderer.EnqueuePass(_pass);
        }

        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(_material);
            _material = null;
        }

        sealed class SsrPass : ScriptableRenderPass
        {
            readonly Material _material;

            public SsrPass(Material material)
            {
                _material = material;
                profilingSampler = new ProfilingSampler("Tarsiege Screen Space Reflections");
            }

            public override void RecordRenderGraph(RenderGraph renderGraph,
                ContextContainer frameData)
            {
                if (_material == null) return;
                var resources = frameData.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer) return;

                TextureHandle source = resources.activeColorTexture;
                if (!source.IsValid()) return;

                TextureDesc desc = renderGraph.GetTextureDesc(source);
                desc.name = "Tarsiege SSR";
                desc.clearBuffer = false;
                desc.depthBufferBits = 0;
                TextureHandle destination = renderGraph.CreateTexture(desc);

                renderGraph.AddBlitPass(
                    new RenderGraphUtils.BlitMaterialParameters(
                        source, destination, _material, 0),
                    "Tarsiege Screen Space Reflections");
                resources.cameraColor = destination;
            }
        }
    }
}
