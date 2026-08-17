using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Tarsiege
{
    /// <summary>
    /// Runtime look-authority for the layered Broadside explosions
    /// (reference: Artifacts/reference/broadside-pat6/ANALYSIS.md). The forge
    /// (ExplosionFxForge) owns structure, materials and textures; THIS component
    /// owns timings, curves and colors — it rewrites the particle modules on
    /// every Configure/OnEnable, keyed by child GameObject name:
    /// "Flash" (starburst core), "Filaments" (eroding tendril shell),
    /// "Tendrils" (stretched ropes), "Shockwave*" (warm Vefects disc),
    /// "Sparks" (embers), "Smoke" (scene-lit neutral), "GlowDecal"
    /// (DecalProjector fade). It also drives the short exposure-safe light pulse.
    ///
    /// Palette rule (owner-tweakable, grouped below): energy is COOL
    /// (blue-white), only the shockwave disc and residual glow are WARM, smoke
    /// is neutral and inherits scene light. Everything is fast — the whole
    /// spectacle is ~0.4 s plus a 1–3 s smoke tail.
    /// </summary>
    public sealed class ExplosionVfxController : MonoBehaviour
    {
        public enum Scale
        {
            Small,
            Medium,
            Large
        }

        // ------------------------------------------------------------------ styles
        // THE TEMPLATE: one layered rig, many styles. Each style re-skins the
        // five layers (flash / filaments+tendrils / ring / sparks / smoke) with
        // its own palette AND its own layer emphasis, so variants differentiate
        // by behavior, not just hue. RGB may exceed 1 (HDR) — the additive
        // shaders push these into bloom range. Style 0 is the Broadside-blue
        // default that ships on FX_Explosion_S/M/L; the forge bakes styleIndex
        // onto the review/variant prefabs (FX_Explosion_M_<Style>).
        [Serializable]
        public struct ExplosionStyle
        {
            public string name;
            public Color flashCore;
            public Color filamentHot, filamentCool;
            public Color tendril;
            public Color ring;
            public Color sparkHot, sparkCool;
            public Color smokeLight, smokeDark;
            public float filamentCountMul;   // shell sprite density
            public float tendrilCountMul;    // rope count
            public float tendrilSpeedMul;    // rope reach
            public float smokeCountMul;      // tail heaviness
            public float flashSizeMul;
        }

        public static readonly ExplosionStyle[] Styles =
        {
            new ExplosionStyle { name = "Ion", // the Broadside-reference default
                flashCore = new Color(2.6f, 2.8f, 3.3f),
                filamentHot = new Color(0.35f, 0.9f, 3.0f),
                filamentCool = new Color(0.15f, 0.45f, 2.2f),
                tendril = new Color(0.5f, 1.1f, 3.0f),
                ring = new Color(1.8f, 2.2f, 3.4f),
                sparkHot = new Color(0.9f, 1.0f, 1.3f),
                sparkCool = new Color(0.35f, 0.55f, 1.1f),
                smokeLight = new Color(0.78f, 0.78f, 0.78f, 0.8f),
                smokeDark = new Color(0.5f, 0.5f, 0.52f, 0.5f),
                filamentCountMul = 1f, tendrilCountMul = 1f, tendrilSpeedMul = 1f,
                smokeCountMul = 1f, flashSizeMul = 1f },
            new ExplosionStyle { name = "Solar", // classic ordnance: fire + black smoke
                flashCore = new Color(3.4f, 2.6f, 1.6f),
                filamentHot = new Color(3.2f, 1.1f, 0.18f),
                filamentCool = new Color(2.2f, 0.45f, 0.06f),
                tendril = new Color(3.0f, 0.9f, 0.15f),
                ring = new Color(3.0f, 2.4f, 1.6f),
                sparkHot = new Color(1f, 0.95f, 0.6f),
                sparkCool = new Color(1f, 0.35f, 0.05f),
                smokeLight = new Color(0.22f, 0.2f, 0.19f, 0.9f),
                smokeDark = new Color(0.08f, 0.08f, 0.08f, 0.7f),
                filamentCountMul = 1.2f, tendrilCountMul = 0.8f, tendrilSpeedMul = 0.85f,
                smokeCountMul = 1.8f, flashSizeMul = 1.1f },
            new ExplosionStyle { name = "Volt", // energy weapon: spiky, fast, clean
                flashCore = new Color(2.2f, 3.2f, 2.2f),
                filamentHot = new Color(0.5f, 3.0f, 0.9f),
                filamentCool = new Color(0.2f, 2.0f, 0.5f),
                tendril = new Color(0.7f, 3.2f, 0.9f),
                ring = new Color(1.4f, 2.8f, 0.5f),
                sparkHot = new Color(0.9f, 1f, 0.7f),
                sparkCool = new Color(0.4f, 1f, 0.3f),
                smokeLight = new Color(0.7f, 0.75f, 0.7f, 0.35f),
                smokeDark = new Color(0.5f, 0.55f, 0.5f, 0.25f),
                filamentCountMul = 0.7f, tendrilCountMul = 1.8f, tendrilSpeedMul = 1.5f,
                smokeCountMul = 0.4f, flashSizeMul = 0.9f },
            new ExplosionStyle { name = "Void", // exotic: violet, rim-heavy, ominous
                flashCore = new Color(2.4f, 1.6f, 3.4f),
                filamentHot = new Color(1.8f, 0.4f, 3.2f),
                filamentCool = new Color(0.8f, 0.15f, 2.4f),
                tendril = new Color(2.2f, 0.5f, 3.2f),
                ring = new Color(2.0f, 0.5f, 2.8f),
                sparkHot = new Color(1f, 0.7f, 1f),
                sparkCool = new Color(0.7f, 0.25f, 1f),
                smokeLight = new Color(0.45f, 0.38f, 0.52f, 0.7f),
                smokeDark = new Color(0.25f, 0.2f, 0.32f, 0.5f),
                filamentCountMul = 1.1f, tendrilCountMul = 0.9f, tendrilSpeedMul = 0.75f,
                smokeCountMul = 1.1f, flashSizeMul = 1.05f },
            new ExplosionStyle { name = "Cryo", // no warmth anywhere: ice burst
                flashCore = new Color(2.8f, 3.1f, 3.4f),
                filamentHot = new Color(1.4f, 2.2f, 3.2f),
                filamentCool = new Color(0.9f, 1.6f, 2.8f),
                tendril = new Color(1.6f, 2.4f, 3.2f),
                ring = new Color(1.2f, 2.0f, 3.0f),
                sparkHot = new Color(0.95f, 1f, 1f),
                sparkCool = new Color(0.6f, 0.85f, 1f),
                smokeLight = new Color(0.92f, 0.95f, 1f, 0.65f),
                smokeDark = new Color(0.75f, 0.82f, 0.95f, 0.45f),
                filamentCountMul = 1f, tendrilCountMul = 1.3f, tendrilSpeedMul = 1.1f,
                smokeCountMul = 0.9f, flashSizeMul = 1f },
        };

        /// <summary>Baked by ExplosionFxForge per prefab; 0 = Ion default.</summary>
        public int styleIndex;

        const float DecalFadeSeconds = 1.5f;

        Scale _scale = Scale.Medium;
        Light _flashLight;
        DecalProjector _glowDecal;
        float _age;
        float _peakLumens;
        float _lightDuration;

        public void Configure(Scale scale)
        {
            _scale = scale;
            ApplyProfile(restart: true);
        }

        void OnEnable()
        {
            ApplyProfile(restart: false);
        }

        void OnDisable()
        {
            if (_flashLight != null)
                _flashLight.intensity = 0f;
            // Pool contract: the next rent must start with a fresh decal.
            if (_glowDecal != null)
                _glowDecal.fadeFactor = 1f;
        }

        void Update()
        {
            Step(Time.deltaTime);
        }

        /// <summary>
        /// The per-frame pulse/fade body, factored out of Update so FxGauntlet
        /// (Tarsiege.Editor — no internals access) can drive it in edit mode,
        /// where Update never runs, with the same clock it feeds
        /// ParticleSystem.Simulate.
        /// </summary>
        public void Step(float deltaTime)
        {
            _age += deltaTime;

            if (_flashLight != null)
            {
                float t = Mathf.Clamp01(_age / Mathf.Max(0.01f, _lightDuration));

                // A detonation is nearly instantaneous: hard ignition, then a rapid
                // inverse-square-like falloff. Keeping this short prevents auto
                // exposure and bloom from washing the whole frame white.
                float pulse = Mathf.Pow(1f - t, 3.5f);
                _flashLight.intensity = _peakLumens * pulse;
                _flashLight.color = Color.Lerp(
                    new Color(1f, 0.96f, 0.92f),
                    new Color(0.7f, 0.75f, 0.82f),
                    Mathf.SmoothStep(0f, 1f, t));
                _flashLight.enabled = t < 1f;
            }

            if (_glowDecal != null)
            {
                float dt2 = Mathf.Clamp01(_age / DecalFadeSeconds);
                _glowDecal.fadeFactor = Mathf.Pow(1f - dt2, 1.6f);
                _glowDecal.enabled = dt2 < 1f;
            }
        }

        void ApplyProfile(bool restart)
        {
            float scale = _scale == Scale.Small ? 0.62f :
                          _scale == Scale.Large ? 1.55f : 1f;

            // Retuned once the flash actually reached the screen: VfxSwapForge used to
            // delete the Light child, so 650/1400/2500 had never been seen. At those
            // values the pulse floods the frame now that no fireball masks it.
            // Two-place invariant: PrefabForge.ExplosionFx bakes the same numbers.
            _peakLumens = _scale == Scale.Small ? 250f :
                          _scale == Scale.Large ? 900f : 500f;
            _lightDuration = _scale == Scale.Large ? 0.34f : 0.26f;
            _age = 0f;

            _flashLight = GetComponentInChildren<Light>(true);
            if (_flashLight != null)
            {
                _flashLight.type = LightType.Point;
                _flashLight.shadows = LightShadows.None;
                _flashLight.range = _scale == Scale.Small ? 7f :
                                    _scale == Scale.Large ? 20f : 12f;
                _flashLight.intensity = _peakLumens;
                _flashLight.color = new Color(1f, 0.96f, 0.92f);
                _flashLight.enabled = true;
            }

            _glowDecal = GetComponentInChildren<DecalProjector>(true);
            if (_glowDecal != null)
            {
                _glowDecal.fadeFactor = 1f;
                _glowDecal.enabled = true;
            }

            ExplosionStyle style =
                Styles[Mathf.Clamp(styleIndex, 0, Styles.Length - 1)];

            ParticleSystem[] systems = GetComponentsInChildren<ParticleSystem>(true);
            foreach (ParticleSystem ps in systems)
            {
                bool shouldPlay = restart || ps.isPlaying || ps.isEmitting;
                ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);

                string layer = ps.gameObject.name;
                if (layer == "Flash")
                    ConfigureFlash(ps, scale, style);
                else if (layer == "Filaments")
                    ConfigureFilaments(ps, scale, style);
                else if (layer == "Tendrils")
                    ConfigureTendrils(ps, scale, style);
                else if (layer == "Sparks")
                    ConfigureEmbers(ps, scale, style);
                else if (layer == "Smoke")
                    ConfigureSmoke(ps, scale, style);
                else if (layer == "SonicRing")
                    ConfigureSonicRing(ps, scale, style);
                else if (layer.StartsWith("Shockwave"))
                    TintShockwave(ps, style);

                if (shouldPlay)
                    ps.Play(false);
            }
        }

        /// <summary>① Core flash: 2–5 frame blue-white starburst punch.</summary>
        void ConfigureFlash(ParticleSystem ps, float scale, in ExplosionStyle style)
        {
            var main = ps.main;
            main.duration = 0.5f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.05f, 0.09f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(
                4.5f * scale * style.flashSizeMul, 7f * scale * style.flashSizeMul);
            main.startRotation = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
            main.startColor = style.flashCore;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)3) });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.05f * scale;

            // Punch IN within one frame, hold, die — no slow swell.
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.7f),
                new Keyframe(0.15f, 1f),
                new Keyframe(1f, 0.85f)));

            var color = ps.colorOverLifetime;
            color.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(new Color(0.75f, 0.85f, 1f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(0.9f, 0.6f),
                    new GradientAlphaKey(0f, 1f)
                });
            color.color = new ParticleSystem.MinMaxGradient(g);

            var noise = ps.noise;
            noise.enabled = false;

            ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sortMode = ParticleSystemSortMode.YoungestInFront;
            renderer.sortingFudge = -0.2f;
            renderer.enableGPUInstancing = false;
        }

        /// <summary>
        /// ② Filament shell: the electric cauliflower. Vertex-color ALPHA is the
        /// erosion clock consumed by Tarsiege/FilamentErode — alpha 1 -> 0 over
        /// life erodes the texture rim-inward; RGB is the HDR tint.
        /// </summary>
        void ConfigureFilaments(ParticleSystem ps, float scale, in ExplosionStyle style)
        {
            var main = ps.main;
            main.duration = 0.5f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.26f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f * scale, 6f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(3.2f * scale, 5.2f * scale);
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
            main.startColor = new ParticleSystem.MinMaxGradient(style.filamentHot, style.filamentCool);

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                // One big central ball...
                new ParticleSystem.Burst(0f, (short)1),
                // ...plus a shell of overlapping sprites.
                new ParticleSystem.Burst(0.008f,
                    (short)Mathf.RoundToInt(7f * scale * style.filamentCountMul),
                    (short)Mathf.RoundToInt(11f * scale * style.filamentCountMul))
            });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.9f * scale;
            shape.radiusThickness = 0.25f;

            // Swell fast then hang: the shell expands in the first third.
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.45f),
                new Keyframe(0.3f, 1f),
                new Keyframe(1f, 1.15f)));

            // THE erosion clock: alpha 1 -> 0. The shader maps (1 - alpha) to its
            // rim-biased luminance threshold. RGB holds so the surviving core
            // stays hot to the end.
            var color = ps.colorOverLifetime;
            color.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(Color.white, 1f)
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(0.55f, 0.45f),
                    new GradientAlphaKey(0f, 1f)
                });
            color.color = new ParticleSystem.MinMaxGradient(g);

            var noise = ps.noise;
            noise.enabled = true;
            noise.quality = ParticleSystemNoiseQuality.Medium;
            noise.strength = new ParticleSystem.MinMaxCurve(0.25f * scale, 0.6f * scale);
            noise.frequency = 0.6f;
            noise.scrollSpeed = 1.2f;
            noise.damping = true;

            ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sortMode = ParticleSystemSortMode.YoungestInFront;
            renderer.sortingFudge = -0.1f;
            renderer.enableGPUInstancing = false;
        }

        /// <summary>③ Tendrils: fast stretched ropes giving the spiky silhouette.</summary>
        void ConfigureTendrils(ParticleSystem ps, float scale, in ExplosionStyle style)
        {
            var main = ps.main;
            main.duration = 0.35f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.1f, 0.18f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(
                14f * scale * style.tendrilSpeedMul, 30f * scale * style.tendrilSpeedMul);
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f * scale, 0.7f * scale);
            main.startColor = style.tendril;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0f,
                    (short)Mathf.RoundToInt(16f * scale * style.tendrilCountMul),
                    (short)Mathf.RoundToInt(26f * scale * style.tendrilCountMul))
            });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.1f * scale;

            // High drag: ropes shoot out then die in place — no long travel.
            var limit = ps.limitVelocityOverLifetime;
            limit.enabled = true;
            limit.limit = 0.5f;
            limit.dampen = 0.55f;

            var color = ps.colorOverLifetime;
            color.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(new Color(0.6f, 0.75f, 1f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(0f, 1f)
                });
            color.color = new ParticleSystem.MinMaxGradient(g);

            ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = 0.06f;
            renderer.lengthScale = 3.5f;
            renderer.sortingFudge = -0.05f;
            renderer.enableGPUInstancing = false;
        }

        /// <summary>④ Warm tint over the (forge-owned) Vefects disc systems.</summary>
        void TintShockwave(ParticleSystem ps, in ExplosionStyle style)
        {
            var main = ps.main;
            var start = main.startColor;
            // Preserve the pack's alpha envelope; replace hue with the warm ring.
            Color c = style.ring;
            switch (start.mode)
            {
                case ParticleSystemGradientMode.Color:
                    c.a = start.color.a;
                    break;
                case ParticleSystemGradientMode.TwoColors:
                    c.a = start.colorMax.a;
                    break;
            }
            main.startColor = c;
        }

        /// <summary>
        /// ④b The clear sonic boom: one camera-facing crisp ring that expands
        /// hard and dies — reads as the pressure wave from every angle. Pale
        /// desaturated take on the style ring color so it stays in-family.
        /// </summary>
        void ConfigureSonicRing(ParticleSystem ps, float scale, in ExplosionStyle style)
        {
            var main = ps.main;
            main.duration = 0.5f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = 0.35f;
            main.startSpeed = 0f;
            main.startSize = 1f; // sized purely by the growth curve below
            Color pale = Color.Lerp(style.ring, Color.white, 0.55f);
            pale.a = 0.85f;
            main.startColor = pale;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0.01f, (short)1) });

            var shape = ps.shape;
            shape.enabled = false;

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            // 0 -> full span in 0.35 s with a fast-out ease: the boom.
            size.size = new ParticleSystem.MinMaxCurve(14f * scale, new AnimationCurve(
                new Keyframe(0f, 0.05f, 0f, 6f),
                new Keyframe(0.45f, 0.75f),
                new Keyframe(1f, 1f, 0.6f, 0f)));

            var color = ps.colorOverLifetime;
            color.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(Color.white, 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0.9f, 0f),
                    new GradientAlphaKey(0.5f, 0.4f),
                    new GradientAlphaKey(0f, 1f)
                });
            color.color = new ParticleSystem.MinMaxGradient(g);

            ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sortMode = ParticleSystemSortMode.YoungestInFront;
            renderer.sortingFudge = -0.15f;
            renderer.enableGPUInstancing = false;
        }

        /// <summary>⑤ Sparks: warm ballistic embers (unchanged Broadside accent).</summary>
        void ConfigureEmbers(ParticleSystem ps, float scale, in ExplosionStyle style)
        {
            var main = ps.main;
            main.duration = 0.35f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.3f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(7f * scale, 18f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(0.025f * scale, 0.085f * scale);
            main.startColor = new ParticleSystem.MinMaxGradient(style.sparkHot, style.sparkCool);
            main.gravityModifier = 0.8f;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0.025f, (short)Mathf.RoundToInt(9f * scale),
                    (short)Mathf.RoundToInt(18f * scale))
            });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.12f * scale;

            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = new ParticleSystem.MinMaxGradient(EmberGradient());

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0f));

            ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = 0.075f;
            renderer.lengthScale = 2.8f;
            renderer.sortingFudge = -0.1f;
            renderer.enableGPUInstancing = false;
        }

        /// <summary>⑥ Smoke: neutral grey, scene-lit, late and slow.</summary>
        void ConfigureSmoke(ParticleSystem ps, float scale, in ExplosionStyle style)
        {
            var main = ps.main;
            main.duration = 1.1f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 2.0f);
            // Fast initial expansion that the damp below arrests: the cloud
            // BILLOWS out of the blast rather than drifting in late.
            main.startSpeed = new ParticleSystem.MinMaxCurve(4f * scale, 9f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(2.4f * scale, 4.4f * scale);
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
            main.startColor = new ParticleSystem.MinMaxGradient(style.smokeLight, style.smokeDark);
            main.gravityModifier = -0.045f;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                // WITH the blast, not after it (reference: smoke is fully
                // present 8 frames past detonation).
                new ParticleSystem.Burst(0.02f,
                    (short)Mathf.RoundToInt(14f * scale * style.smokeCountMul),
                    (short)Mathf.RoundToInt(20f * scale * style.smokeCountMul)),
                new ParticleSystem.Burst(0.15f,
                    (short)Mathf.RoundToInt(5f * scale * style.smokeCountMul),
                    (short)Mathf.RoundToInt(8f * scale * style.smokeCountMul))
            });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.6f * scale;

            // Arrest the burst speed fast: shoot out, then hang and churn.
            var limit = ps.limitVelocityOverLifetime;
            limit.enabled = true;
            limit.limit = 1.2f * scale;
            limit.dampen = 0.35f;

            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = new ParticleSystem.MinMaxGradient(SmokeGradient());

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.45f),
                new Keyframe(0.3f, 1.1f),
                new Keyframe(1f, 1.9f)));

            var noise = ps.noise;
            noise.enabled = true;
            noise.quality = ParticleSystemNoiseQuality.High;
            noise.strength = new ParticleSystem.MinMaxCurve(1.2f * scale, 2.4f * scale);
            noise.frequency = 0.35f;
            noise.scrollSpeed = 0.5f;
            noise.damping = true;

            var velocity = ps.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;
            velocity.y = new ParticleSystem.MinMaxCurve(0.35f * scale, 1.15f * scale);

            ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sortMode = ParticleSystemSortMode.OldestInFront;
            renderer.sortingFudge = 0.15f;
            renderer.enableGPUInstancing = false;
        }

        static Gradient EmberGradient()
        {
            var gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1f, 0.94f, 0.68f), 0f),
                    new GradientColorKey(new Color(1f, 0.33f, 0.035f), 0.48f),
                    new GradientColorKey(new Color(0.18f, 0.025f, 0.005f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(0.9f, 0.65f),
                    new GradientAlphaKey(0f, 1f)
                });
            return gradient;
        }

        static Gradient SmokeGradient()
        {
            var gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    // Neutral ramp — the Simple Lit material picks up scene color,
                    // so the gradient only darkens with age, never tints. Floor
                    // stays mid-grey: the reference cloud never goes near-black.
                    new GradientColorKey(new Color(0.95f, 0.95f, 0.95f), 0f),
                    new GradientColorKey(new Color(0.75f, 0.75f, 0.77f), 0.4f),
                    new GradientColorKey(new Color(0.58f, 0.58f, 0.61f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.62f, 0.12f),
                    new GradientAlphaKey(0.46f, 0.62f),
                    new GradientAlphaKey(0f, 1f)
                });
            return gradient;
        }
    }
}
