using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace Tarsiege
{
    /// <summary>
    /// Night vision goggles: one fullscreen image-intensifier blit (Tarsiege/NightVision).
    ///
    /// Sits at BeforeRenderingPostProcessing + 2 — after contact shadows (+0) and height fog
    /// (+1), so the tube amplifies the haze as well, and still before tonemapping so bloom and
    /// the lens flares see the amplified frame.
    ///
    /// Everything visual is driven at runtime by <see cref="NightVisionController"/> through
    /// <see cref="DriveAll"/>; the feature holds no serialised state beyond the shader.
    /// </summary>
    public sealed class TarsiegeNightVisionFeature : ScriptableRendererFeature
    {
        [SerializeField] Shader shader;

        Material _material;
        NightVisionPass _pass;
        // Mirrors the material's _NvgIntensity so AddRenderPasses can decide without a
        // material read: at zero the goggles cost nothing at all, not a no-op blit.
        float _intensity;

        static readonly int IntensityId = Shader.PropertyToID("_NvgIntensity");
        static readonly int GainId = Shader.PropertyToID("_NvgGain");
        static readonly int NoiseId = Shader.PropertyToID("_NvgNoise");
        static readonly int ScanlineId = Shader.PropertyToID("_NvgScanline");
        static readonly int MaskId = Shader.PropertyToID("_NvgMask");

        /// <summary>
        /// Every live instance — one per tier renderer asset (Performance/High/Showcase).
        /// Driving only the currently-rendering one leaves the other materials at their
        /// uninitialised uniforms, which is garbage rather than "off", and a quality-tier
        /// switch would then hand the player a broken tube.
        /// </summary>
        static readonly List<TarsiegeNightVisionFeature> Instances =
            new List<TarsiegeNightVisionFeature>();

        public static void DriveAll(float intensity, float gain, float noise, float scanline,
                                    float mask)
        {
            for (int i = Instances.Count - 1; i >= 0; i--)
            {
                TarsiegeNightVisionFeature f = Instances[i];
                if (f == null) { Instances.RemoveAt(i); continue; }
                f.Apply(intensity, gain, noise, scanline, mask);
            }
        }

        /// <summary>True once at least one renderer feature exists to drive.</summary>
        public static bool AnyActive => Instances.Count > 0;

        public void Apply(float intensity, float gain, float noise, float scanline, float mask)
        {
            _intensity = Mathf.Clamp01(intensity);
            if (_material == null) return;
            _material.SetFloat(IntensityId, _intensity);
            _material.SetFloat(GainId, Mathf.Max(0f, gain));
            _material.SetFloat(NoiseId, Mathf.Max(0f, noise));
            _material.SetFloat(ScanlineId, Mathf.Clamp01(scanline));
            _material.SetFloat(MaskId, Mathf.Clamp01(mask));
        }

        public override void Create()
        {
#if UNITY_SERVER
            // Dedicated-server builds intentionally contain no shaders. URP still creates its
            // renderer features during startup, so leave this presentation feature inert.
            return;
#else
            if (!Instances.Contains(this)) Instances.Add(this);

            // Shader.Find only resolves shaders that shipped in the build, so the forge
            // (UrpSetup.AddNightVision) serialises a hard reference; this is the editor fallback.
            if (shader == null) shader = Shader.Find("Tarsiege/NightVision");
            if (shader == null)
            {
                Debug.LogError("[NVG] Tarsiege/NightVision shader not found — goggles disabled.");
                return;
            }

            if (_material == null) _material = CoreUtils.CreateEngineMaterial(shader);
            // Off until the controller says otherwise; a renderer created mid-session must not
            // flash a full-gain green frame.
            Apply(0f, 1f, 0f, 0f, 0f);

            _pass = new NightVisionPass(_material)
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing + 2
            };
#endif
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
        {
            // Game cameras only: the scene view and reflection probes have no goggles on.
            if (_pass == null || _material == null) return;
            if (data.cameraData.cameraType != CameraType.Game) return;
            if (_intensity <= 0f) return;
            renderer.EnqueuePass(_pass);
        }

        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(_material);
            _material = null;
            Instances.Remove(this);
        }

        /// <summary>
        /// One fullscreen blit through the tube material. Render Graph forbids reading and
        /// writing the same texture, so this renders into a fresh handle and hands it back as
        /// the new camera colour.
        /// </summary>
        sealed class NightVisionPass : ScriptableRenderPass
        {
            readonly Material _material;

            public NightVisionPass(Material material)
            {
                _material = material;
                profilingSampler = new ProfilingSampler("Tarsiege Night Vision");

                // The fullscreen effect reads camera colour. Player builds may otherwise render
                // straight to the backbuffer, which cannot be used as this blit's source texture.
                requiresIntermediateTexture = true;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph,
                ContextContainer frameData)
            {
                if (_material == null) return;

                var resources = frameData.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer) return;   // needs an intermediate target

                TextureHandle source = resources.activeColorTexture;
                if (!source.IsValid()) return;

                TextureDesc desc = renderGraph.GetTextureDesc(source);
                desc.name = "Tarsiege Night Vision";
                desc.clearBuffer = false;
                desc.depthBufferBits = 0;
                TextureHandle destination = renderGraph.CreateTexture(desc);

                renderGraph.AddBlitPass(
                    new RenderGraphUtils.BlitMaterialParameters(
                        source, destination, _material, 0),
                    "Tarsiege Night Vision");

                resources.cameraColor = destination;
            }
        }
    }
}
