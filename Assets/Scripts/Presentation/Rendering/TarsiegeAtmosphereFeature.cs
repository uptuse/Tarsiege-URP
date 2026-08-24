using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace Tarsiege
{
    /// <summary>
    /// The two HDRP atmosphere features URP has no counterpart for, as one renderer feature:
    /// height-limited fog and contact shadows.
    ///
    /// Both are fullscreen depth-driven passes that belong before post-processing, so the
    /// tonemapper sees a fogged, contact-shadowed image exactly as HDRP's did. Contact shadows run
    /// first: fog should haze the shadowing, not the other way round.
    ///
    /// Parameters are driven at runtime by <see cref="SkyDirector"/> through the static setters
    /// below, so the day/night curve and storm reach them the same way they reach the skybox. The
    /// feature deliberately holds no serialised state beyond the materials — everything visual is
    /// SkyDirector's to own, which keeps one writer for the whole atmosphere.
    /// </summary>
    [DisallowMultipleComponent]
    public class TarsiegeAtmosphereFeature : ScriptableRendererFeature
    {
        [SerializeField] Shader heightFogShader;
        [SerializeField] Shader contactShadowShader;

        [Tooltip("Height fog. Disable to fall back to no atmospheric perspective at all.")]
        [SerializeField] bool enableHeightFog = true;

        [Tooltip("Contact shadows. The more expensive of the two; first thing to drop on a tier.")]
        [SerializeField] bool enableContactShadows = true;

        Material _fogMaterial;
        Material _contactMaterial;
        AtmospherePass _fogPass;
        AtmospherePass _contactPass;

        // ---------------------------------------------------------------- driven state

        // Shader property IDs. Set once; SkyDirector writes through the setters each apply.
        static readonly int FogColorId = Shader.PropertyToID("_FogColor");
        static readonly int FogSunColorId = Shader.PropertyToID("_FogSunColor");
        static readonly int FogSunDirId = Shader.PropertyToID("_FogSunDir");
        static readonly int FogDensityId = Shader.PropertyToID("_FogDensity");
        static readonly int FogBaseHeightId = Shader.PropertyToID("_FogBaseHeight");
        static readonly int FogFalloffId = Shader.PropertyToID("_FogFalloff");
        static readonly int FogMaxOpacityId = Shader.PropertyToID("_FogMaxOpacity");
        static readonly int FogStartId = Shader.PropertyToID("_FogStartDistance");
        static readonly int FogSkyStrengthId = Shader.PropertyToID("_FogSkyStrength");

        static readonly int CsSunDirId = Shader.PropertyToID("_CsSunDir");
        static readonly int CsIntensityId = Shader.PropertyToID("_CsIntensity");
        static readonly int CsDistanceId = Shader.PropertyToID("_CsDistance");
        static readonly int CsThicknessId = Shader.PropertyToID("_CsThickness");
        static readonly int CsStepsId = Shader.PropertyToID("_CsSteps");
        static readonly int CsFadeId = Shader.PropertyToID("_CsFadeDistance");

        /// <summary>
        /// Every live instance. There is one per tier renderer asset, and which one renders
        /// depends on the active quality tier — so driving a single "current" instance leaves the
        /// other materials at their uninitialised uniforms, which is not "no effect" but garbage
        /// values. SkyDirector writes to all of them.
        /// </summary>
        static readonly List<TarsiegeAtmosphereFeature> Instances = new List<TarsiegeAtmosphereFeature>();

        public static void DriveAll(in FogSettings fog, in ContactSettings contact)
        {
            for (int i = Instances.Count - 1; i >= 0; i--)
            {
                TarsiegeAtmosphereFeature f = Instances[i];
                if (f == null) { Instances.RemoveAt(i); continue; }
                f.ApplyFog(fog);
                f.ApplyContactShadows(contact);
            }
        }

        /// <summary>True once at least one renderer feature exists to drive.</summary>
        public static bool AnyActive => Instances.Count > 0;

        public struct FogSettings
        {
            public Color color;
            public Color sunColor;
            public Vector3 sunDirection;
            public float density;       // 1 / mean free path at base height
            public float baseHeight;
            public float falloff;
            public float maxOpacity;
            public float startDistance;
            public float skyStrength;
        }

        public struct ContactSettings
        {
            public Vector3 sunDirection;   // toward the sun
            public float intensity;
            public float distance;
            public float thickness;
            public float steps;
            public float fadeDistance;
        }

        public void ApplyFog(in FogSettings s)
        {
            if (_fogMaterial == null) return;
            _fogMaterial.SetColor(FogColorId, s.color);
            _fogMaterial.SetColor(FogSunColorId, s.sunColor);
            _fogMaterial.SetVector(FogSunDirId, s.sunDirection);
            _fogMaterial.SetFloat(FogDensityId, s.density);
            _fogMaterial.SetFloat(FogBaseHeightId, s.baseHeight);
            _fogMaterial.SetFloat(FogFalloffId, s.falloff);
            _fogMaterial.SetFloat(FogMaxOpacityId, s.maxOpacity);
            _fogMaterial.SetFloat(FogStartId, s.startDistance);
            _fogMaterial.SetFloat(FogSkyStrengthId, s.skyStrength);
        }

        public void ApplyContactShadows(in ContactSettings s)
        {
            if (_contactMaterial == null) return;
            _contactMaterial.SetVector(CsSunDirId, s.sunDirection);
            _contactMaterial.SetFloat(CsIntensityId, s.intensity);
            _contactMaterial.SetFloat(CsDistanceId, s.distance);
            _contactMaterial.SetFloat(CsThicknessId, s.thickness);
            _contactMaterial.SetFloat(CsStepsId, s.steps);
            _contactMaterial.SetFloat(CsFadeId, s.fadeDistance);
        }

        // ---------------------------------------------------------------- feature plumbing

public override void Create()
        {
#if UNITY_SERVER
            // Dedicated-server builds intentionally contain no shaders. Renderer features are
            // still instantiated by URP during startup, so touching their shader references would
            // create noisy false-positive warnings in an otherwise presentation-free server.
            return;
#else
            if (!Instances.Contains(this)) Instances.Add(this);

            if (heightFogShader == null) heightFogShader = Shader.Find("Tarsiege/HeightFog");
            if (contactShadowShader == null) contactShadowShader = Shader.Find("Tarsiege/ContactShadows");

            _fogMaterial = MakeMaterial(heightFogShader, "Tarsiege/HeightFog", ref _fogMaterial);
            _contactMaterial = MakeMaterial(contactShadowShader, "Tarsiege/ContactShadows",
                                            ref _contactMaterial);

            // Contact shadows before fog: the fog should haze the shadowed result.
            _contactPass = new AtmospherePass(_contactMaterial, "Tarsiege Contact Shadows")
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing
            };
            _fogPass = new AtmospherePass(_fogMaterial, "Tarsiege Height Fog")
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing + 1
            };

            // Both read scene depth; without this the depth texture may not be generated.
            _contactPass.ConfigureInput(ScriptableRenderPassInput.Depth);
            _fogPass.ConfigureInput(ScriptableRenderPassInput.Depth);
#endif
        }

        static Material MakeMaterial(Shader shader, string name, ref Material existing)
        {
            if (shader == null)
            {
                Debug.LogError($"[Atmosphere] shader '{name}' not found — pass disabled. " +
                               "Check the shader compiled and is included in the build.");
                return null;
            }
            if (existing != null) return existing;
            return CoreUtils.CreateEngineMaterial(shader);
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
        {
            // Previews and reflection probes do not want a full atmosphere pass, and the depth
            // texture they carry is often not what these passes assume.
            CameraType type = data.cameraData.cameraType;
            if (type != CameraType.Game && type != CameraType.SceneView) return;

            if (enableContactShadows && _contactMaterial != null) renderer.EnqueuePass(_contactPass);
            if (enableHeightFog && _fogMaterial != null) renderer.EnqueuePass(_fogPass);
        }

        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(_fogMaterial);
            CoreUtils.Destroy(_contactMaterial);
            _fogMaterial = null;
            _contactMaterial = null;
            Instances.Remove(this);
        }

        /// <summary>
        /// One fullscreen blit through a material. Render Graph forbids reading and writing the
        /// same texture, so this renders into a fresh handle and hands it back as the new camera
        /// colour rather than blitting twice.
        /// </summary>
        class AtmospherePass : ScriptableRenderPass
        {
            readonly Material _material;
            readonly string _name;

            public AtmospherePass(Material material, string name)
            {
                _material = material;
                _name = name;
                profilingSampler = new ProfilingSampler(name);

                // Standalone players can render directly into the backbuffer. This pass samples
                // the current camera colour, so force URP to provide a sampleable intermediate
                // target just as its official BlitAndSwapColor Render Graph sample does.
                requiresIntermediateTexture = true;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                if (_material == null) return;

                var resources = frameData.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer) return;   // needs an intermediate target

                TextureHandle source = resources.activeColorTexture;
                if (!source.IsValid()) return;

                TextureDesc desc = renderGraph.GetTextureDesc(source);
                desc.name = _name;
                desc.clearBuffer = false;
                desc.depthBufferBits = 0;
                TextureHandle destination = renderGraph.CreateTexture(desc);

                var blit = new RenderGraphUtils.BlitMaterialParameters(
                    source, destination, _material, 0);
                renderGraph.AddBlitPass(blit, _name);

                resources.cameraColor = destination;
            }
        }
    }
}
