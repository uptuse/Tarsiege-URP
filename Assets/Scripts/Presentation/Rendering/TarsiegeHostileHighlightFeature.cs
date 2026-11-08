using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Tarsiege
{
    /// <summary>
    /// Hostile silhouette rim: every renderer tagged with
    /// <see cref="HostileHighlight.RenderingLayer"/> (by <c>HostileHighlighter</c>, which
    /// decides "hostile to the local viewer" from team state each frame) is drawn a second
    /// time with the additive Tarsiege/HostileRim override material, after opaques and
    /// against the camera depth — so the glow never shows through terrain or walls.
    ///
    /// Why this exists: the 2026-09 playtest could not pick enemies out of the world. The
    /// faction armour colours are deliberately dark, dynamic characters get almost no
    /// ambient fill (APV off, black ambient probe), and a shadow-side enemy at 150 m is a
    /// dark smear on a dark palette. The rim reads independently of lighting.
    ///
    /// Cost: only the armour skins (SkinnedMeshRenderers, ~55–72K verts per body across
    /// LODs, LOD-selected) are tagged, never the 1.5M-vert greeble set — see
    /// HostileHighlighter. The pass is not enqueued while nothing is tagged.
    ///
    /// Material tuning lives on the feature (forged by UrpSetup.AddHostileHighlight) so
    /// the look is one place per tier renderer, not a scene component.
    /// </summary>
    public sealed class TarsiegeHostileHighlightFeature : ScriptableRendererFeature
    {
        [SerializeField] Shader shader;
        [Tooltip("HDR rim colour; bloom picks up anything above the volume's threshold.")]
        [SerializeField] Color rimColor = new Color(3.4f, 0.38f, 0.16f, 1f);
        [SerializeField] float rimPower = 1.6f;
        [SerializeField] float rimIntensity = 2.8f;
        [Tooltip("Whole-body tint so a face-on surface still reads hostile.")]
        [SerializeField] float fill = 0.32f;
        [Tooltip("Rim gain ramps from 1 at farStart to farGain at farEnd (metres).")]
        [SerializeField] float farStart = 60f;
        [SerializeField] float farEnd = 320f;
        [SerializeField] float farGain = 3.6f;
        [Tooltip("Breathing depth (0 = steady). The glow never drops below 1 - depth.")]
        [SerializeField] float pulse = 0.3f;
        [SerializeField] float pulseHz = 1.4f;

        Material _material;
        HostileRimPass _pass;

        static readonly int RimColorId = Shader.PropertyToID("_RimColor");
        static readonly int RimPowerId = Shader.PropertyToID("_RimPower");
        static readonly int RimIntensityId = Shader.PropertyToID("_RimIntensity");
        static readonly int FillId = Shader.PropertyToID("_Fill");
        static readonly int FarStartId = Shader.PropertyToID("_FarStart");
        static readonly int FarEndId = Shader.PropertyToID("_FarEnd");
        static readonly int FarGainId = Shader.PropertyToID("_FarGain");
        static readonly int PulseId = Shader.PropertyToID("_Pulse");
        static readonly int PulseHzId = Shader.PropertyToID("_PulseHz");

        public override void Create()
        {
#if UNITY_SERVER
            // Dedicated-server builds intentionally contain no shaders. URP still creates its
            // renderer features during startup, so leave this presentation feature inert.
            return;
#else
            // Shader.Find only resolves shaders that shipped in the build, so the forge
            // (UrpSetup.AddHostileHighlight) serialises a hard reference; this is the editor
            // fallback.
            if (shader == null) shader = Shader.Find("Tarsiege/HostileRim");
            if (shader == null)
            {
                Debug.LogError("[HostileRim] Tarsiege/HostileRim shader not found — hostile " +
                               "silhouettes disabled.");
                return;
            }

            if (_material == null) _material = CoreUtils.CreateEngineMaterial(shader);
            ApplyMaterialSettings();

            _pass = new HostileRimPass(_material)
            {
                renderPassEvent = RenderPassEvent.AfterRenderingOpaques
            };
#endif
        }

        void ApplyMaterialSettings()
        {
            if (_material == null) return;
            _material.SetColor(RimColorId, rimColor);
            _material.SetFloat(RimPowerId, Mathf.Max(0.1f, rimPower));
            _material.SetFloat(RimIntensityId, Mathf.Max(0f, rimIntensity));
            _material.SetFloat(FillId, Mathf.Max(0f, fill));
            _material.SetFloat(FarStartId, farStart);
            _material.SetFloat(FarEndId, Mathf.Max(farStart + 1f, farEnd));
            _material.SetFloat(FarGainId, Mathf.Max(1f, farGain));
            _material.SetFloat(PulseId, Mathf.Clamp01(pulse));
            _material.SetFloat(PulseHzId, Mathf.Max(0f, pulseHz));
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
        {
            // Game cameras only, and only while something is tagged: an empty renderer list
            // still costs a cull-result filter per camera.
            if (_pass == null || _material == null) return;
            if (data.cameraData.cameraType != CameraType.Game) return;
            if (HostileHighlight.TaggedCount <= 0) return;
            renderer.EnqueuePass(_pass);
        }

        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(_material);
            _material = null;
        }

        /// <summary>
        /// One renderer-list draw of the tagged set with the rim as override material.
        /// Filters on the rendering-layer bit, not a GameObject layer: hostiles share the
        /// Player layer with the local player and every friendly, and a physics layer must
        /// not change because of who is looking.
        /// </summary>
        sealed class HostileRimPass : ScriptableRenderPass
        {
            readonly Material _material;
            readonly List<ShaderTagId> _shaderTags = new List<ShaderTagId>
            {
                new ShaderTagId("UniversalForward"),
                new ShaderTagId("UniversalForwardOnly"),
                new ShaderTagId("SRPDefaultUnlit"),
            };
            FilteringSettings _filtering;

            class PassData
            {
                internal RendererListHandle rendererList;
            }

            public HostileRimPass(Material material)
            {
                _material = material;
                profilingSampler = new ProfilingSampler("Tarsiege Hostile Rim");
                _filtering = new FilteringSettings(RenderQueueRange.opaque, ~0)
                {
                    renderingLayerMask = HostileHighlight.RenderingLayer
                };
            }

            public override void RecordRenderGraph(RenderGraph renderGraph,
                ContextContainer frameData)
            {
                if (_material == null) return;

                var cameraData = frameData.Get<UniversalCameraData>();
                var renderingData = frameData.Get<UniversalRenderingData>();
                var lightData = frameData.Get<UniversalLightData>();
                var resources = frameData.Get<UniversalResourceData>();
                if (!resources.activeColorTexture.IsValid() ||
                    !resources.activeDepthTexture.IsValid()) return;

                using (var builder = renderGraph.AddRasterRenderPass<PassData>(
                           "Tarsiege Hostile Rim", out PassData passData, profilingSampler))
                {
                    DrawingSettings drawing = RenderingUtils.CreateDrawingSettings(
                        _shaderTags, renderingData, cameraData, lightData,
                        cameraData.defaultOpaqueSortFlags);
                    drawing.overrideMaterial = _material;
                    drawing.overrideMaterialPassIndex = 0;

                    passData.rendererList = renderGraph.CreateRendererList(
                        new RendererListParams(renderingData.cullResults, drawing, _filtering));
                    builder.UseRendererList(passData.rendererList);
                    builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.Write);
                    builder.SetRenderAttachmentDepth(resources.activeDepthTexture,
                        AccessFlags.ReadWrite);
                    builder.SetRenderFunc(static (PassData data, RasterGraphContext context) =>
                        context.cmd.DrawRendererList(data.rendererList));
                }
            }
        }
    }
}
