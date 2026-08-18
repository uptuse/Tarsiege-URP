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
            public float chunkCountMul;      // polygonal debris weight (ordnance)
            public float sparkCountMul;      // shower density
            public float filamentCountMul;   // shell sprite density
            public float tendrilCountMul;    // rope count
            public float tendrilSpeedMul;    // rope reach
            public float smokeCountMul;      // tail heaviness
            public float flashSizeMul;
        }

        public static readonly ExplosionStyle[] Styles =
        {
            new ExplosionStyle { name = "Ion", // the Broadside-reference default
                flashCore = new Color(2.9f, 3.0f, 3.2f),
                filamentHot = new Color(1.7f, 1.85f, 2.15f),
                filamentCool = new Color(0.38f, 0.44f, 0.55f),
                tendril = new Color(0.9f, 1.3f, 2.2f),
                ring = new Color(1.5f, 1.7f, 2.0f),
                sparkHot = new Color(0.95f, 1.0f, 1.15f),
                sparkCool = new Color(0.5f, 0.65f, 0.95f),
                smokeLight = new Color(0.78f, 0.78f, 0.78f, 0.8f),
                smokeDark = new Color(0.5f, 0.5f, 0.52f, 0.5f),
                filamentCountMul = 1f, tendrilCountMul = 1f, tendrilSpeedMul = 1f,
                smokeCountMul = 1f, flashSizeMul = 1f,
                chunkCountMul = 0.6f, sparkCountMul = 1f },
            new ExplosionStyle { name = "Solar", // classic ordnance: fire + black smoke
                flashCore = new Color(3.2f, 2.9f, 2.4f),
                filamentHot = new Color(2.3f, 1.8f, 1.3f),
                filamentCool = new Color(0.52f, 0.42f, 0.33f),
                tendril = new Color(2.4f, 1.5f, 0.6f),
                ring = new Color(2.1f, 1.85f, 1.5f),
                sparkHot = new Color(1f, 0.95f, 0.6f),
                sparkCool = new Color(1f, 0.35f, 0.05f),
                smokeLight = new Color(0.22f, 0.2f, 0.19f, 0.9f),
                smokeDark = new Color(0.08f, 0.08f, 0.08f, 0.7f),
                filamentCountMul = 1.2f, tendrilCountMul = 0.8f, tendrilSpeedMul = 0.85f,
                smokeCountMul = 1.8f, flashSizeMul = 1.1f,
                chunkCountMul = 1.6f, sparkCountMul = 2.2f },
            new ExplosionStyle { name = "Volt", // energy weapon: spiky, fast, clean
                flashCore = new Color(2.8f, 3.1f, 2.8f),
                filamentHot = new Color(1.6f, 2.0f, 1.6f),
                filamentCool = new Color(0.37f, 0.48f, 0.39f),
                tendril = new Color(0.8f, 2.4f, 0.9f),
                ring = new Color(1.5f, 1.9f, 1.5f),
                sparkHot = new Color(0.9f, 1f, 0.7f),
                sparkCool = new Color(0.4f, 1f, 0.3f),
                smokeLight = new Color(0.7f, 0.75f, 0.7f, 0.35f),
                smokeDark = new Color(0.5f, 0.55f, 0.5f, 0.25f),
                filamentCountMul = 0.7f, tendrilCountMul = 1.8f, tendrilSpeedMul = 1.5f,
                smokeCountMul = 0.4f, flashSizeMul = 0.9f,
                chunkCountMul = 0.3f, sparkCountMul = 1.2f },
            new ExplosionStyle { name = "Void", // exotic: violet, rim-heavy, ominous
                flashCore = new Color(3.0f, 2.7f, 3.2f),
                filamentHot = new Color(1.95f, 1.65f, 2.2f),
                filamentCool = new Color(0.44f, 0.38f, 0.52f),
                tendril = new Color(1.6f, 0.9f, 2.4f),
                ring = new Color(1.8f, 1.55f, 2.0f),
                sparkHot = new Color(1f, 0.7f, 1f),
                sparkCool = new Color(0.7f, 0.25f, 1f),
                smokeLight = new Color(0.45f, 0.38f, 0.52f, 0.7f),
                smokeDark = new Color(0.25f, 0.2f, 0.32f, 0.5f),
                filamentCountMul = 1.1f, tendrilCountMul = 0.9f, tendrilSpeedMul = 0.75f,
                smokeCountMul = 1.1f, flashSizeMul = 1.05f,
                chunkCountMul = 0.9f, sparkCountMul = 1f },
            new ExplosionStyle { name = "Cryo", // no warmth anywhere: ice burst
                flashCore = new Color(3.0f, 3.15f, 3.3f),
                filamentHot = new Color(1.9f, 2.05f, 2.3f),
                filamentCool = new Color(0.5f, 0.56f, 0.66f),
                tendril = new Color(1.2f, 1.6f, 2.4f),
                ring = new Color(1.6f, 1.8f, 2.0f),
                sparkHot = new Color(0.95f, 1f, 1f),
                sparkCool = new Color(0.6f, 0.85f, 1f),
                smokeLight = new Color(0.92f, 0.95f, 1f, 0.65f),
                smokeDark = new Color(0.75f, 0.82f, 0.95f, 0.45f),
                filamentCountMul = 1f, tendrilCountMul = 1.3f, tendrilSpeedMul = 1.1f,
                smokeCountMul = 0.9f, flashSizeMul = 1f,
                chunkCountMul = 1.2f, sparkCountMul = 0.8f },
        };

        /// <summary>Baked by ExplosionFxForge per prefab; 0 = Ion default.</summary>
        public int styleIndex;

        const float DecalFadeSeconds = 1.5f;

        static int _seedSalt = 1;

        // Domain reload is disabled: statics survive play sessions. Reset per
        // session start (StaticResetTests contract).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { _seedSalt = 1; }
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
                float pulse = Mathf.Pow(1f - t, 4.5f);
                _flashLight.intensity = _peakLumens * pulse;
                // Family-colored room wash (reference 2784): start near-white,
                // resolve into the style hue as the pulse decays.
                ExplosionStyle style =
                    Styles[Mathf.Clamp(styleIndex, 0, Styles.Length - 1)];
                Color hue = style.filamentHot;
                float m = Mathf.Max(hue.r, Mathf.Max(hue.g, hue.b));
                if (m > 0.01f) hue = new Color(hue.r / m, hue.g / m, hue.b / m);
                _flashLight.color = Color.Lerp(
                    new Color(1f, 0.97f, 0.94f), hue, 0.25f + 0.55f * t);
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

                // Per-explosion variety: the forge bakes FIXED seeds (pool reuse
                // would otherwise replay the identical explosion every time, and
                // the reference never repeats a silhouette). Re-roll at play
                // time only — edit-mode FxGauntlet re-fixes seeds after
                // Configure so its regression captures stay deterministic.
                if (Application.isPlaying)
                {
                    ps.useAutoRandomSeed = false;
                    ps.randomSeed = unchecked((uint)(Environment.TickCount * 2654435761u)
                                              ^ (uint)_seedSalt++);
                }

                string layer = ps.gameObject.name;
                if (layer == "Flash")
                    ConfigureFlash(ps, scale, style);
                else if (layer == "Filaments")
                    ConfigureFilaments(ps, scale, style);
                else if (layer == "Arcs")
                    ConfigureArcs(ps, scale, style);
                else if (layer == "Tendrils")
                    ConfigureTendrils(ps, scale, style);
                else if (layer == "Sparks")
                    ConfigureEmbers(ps, scale, style);
                else if (layer == "SmokeWash")
                    ConfigureSmokeWash(ps, scale, style);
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
            main.duration = 0.6f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.65f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.8f * scale, 4.5f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(3.0f * scale, 5.4f * scale);
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
            // Highlight and shade tones of the SAME family (owner: use palette
            // variations for the 3D read; the billow texture multiplies these
            // with its baked top-light shading).
            Color highlight = Color.Lerp(style.filamentHot, Color.white, 0.5f);
            highlight.a = 0.95f;
            Color shadow = style.filamentCool * 0.5f;
            shadow.a = 0.9f;
            main.startColor = new ParticleSystem.MinMaxGradient(highlight, shadow);

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0f, (short)2),
                new ParticleSystem.Burst(0.008f,
                    (short)Mathf.RoundToInt(8f * scale * style.filamentCountMul),
                    (short)Mathf.RoundToInt(12f * scale * style.filamentCountMul))
            });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.9f * scale;
            shape.radiusThickness = 0.35f;

            // Billow swell: fast out, keeps growing gently, never snaps away.
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.4f),
                new Keyframe(0.35f, 1f),
                new Keyframe(1f, 1.25f)));

            var color = ps.colorOverLifetime;
            color.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    // Photoreal drift: hue only in the first ~40%, then the
                    // billow cools to neutral smoke values.
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(new Color(0.72f, 0.71f, 0.70f), 0.45f),
                    new GradientColorKey(new Color(0.45f, 0.45f, 0.46f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(0.85f, 0.5f),
                    new GradientAlphaKey(0f, 1f)
                });
            color.color = new ParticleSystem.MinMaxGradient(g);

            var limit = ps.limitVelocityOverLifetime;
            limit.enabled = true;
            limit.limit = 1.5f * scale;
            limit.dampen = 0.4f;

            var noise = ps.noise;
            noise.enabled = true;
            noise.quality = ParticleSystemNoiseQuality.Medium;
            noise.strength = new ParticleSystem.MinMaxCurve(0.5f * scale, 1.1f * scale);
            noise.frequency = 0.4f;
            noise.scrollSpeed = 0.8f;
            noise.damping = true;

            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-1.2f, 1.2f);

            ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sortMode = ParticleSystemSortMode.YoungestInFront;
            renderer.sortingFudge = -0.1f;
            renderer.enableGPUInstancing = false;
        }

        /// <summary>
        /// ②b Subtle electric crackle inside the billow: few, small, brief,
        /// saturated (the one layer where saturation is allowed — it reads as
        /// energy against the desaturated smoke). Vertex alpha is the erosion
        /// clock for the FilamentErode material.
        /// </summary>
        void ConfigureArcs(ParticleSystem ps, float scale, in ExplosionStyle style)
        {
            var main = ps.main;
            main.duration = 0.4f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.07f, 0.16f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f * scale, 4f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(1.0f * scale, 1.9f * scale);
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
            main.startColor = new ParticleSystem.MinMaxGradient(
                style.tendril, style.tendril * 0.7f);

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0f, (short)2),
                new ParticleSystem.Burst(0.03f, (short)2, (short)4),
                new ParticleSystem.Burst(0.09f, (short)1, (short)3)
            });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.7f * scale;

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
                    new GradientAlphaKey(0.4f, 0.5f),
                    new GradientAlphaKey(0f, 1f)
                });
            color.color = new ParticleSystem.MinMaxGradient(g);

            ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sortMode = ParticleSystemSortMode.YoungestInFront;
            renderer.sortingFudge = -0.12f;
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
            // Owner notes: half the opacity, grayer, family-tinted, softer.
            Color pale = Color.Lerp(style.ring, new Color(0.72f, 0.72f, 0.74f), 0.5f);
            pale.a = 0.42f;
            main.startColor = pale;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0.01f, (short)1) });

            var shape = ps.shape;
            shape.enabled = false;

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            // Born TINY at the core and radiating out (owner note) — starts
            // at 1% span with a smooth accelerating front.
            size.size = new ParticleSystem.MinMaxCurve(14f * scale, new AnimationCurve(
                new Keyframe(0f, 0.01f, 0f, 2.2f),
                new Keyframe(0.35f, 0.6f),
                new Keyframe(1f, 1f, 0.5f, 0f)));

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
                    new GradientAlphaKey(0.45f, 0f),
                    new GradientAlphaKey(0.28f, 0.4f),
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
                new ParticleSystem.Burst(0.025f,
                    (short)Mathf.RoundToInt(9f * scale * style.sparkCountMul),
                    (short)Mathf.RoundToInt(18f * scale * style.sparkCountMul))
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

        /// <summary>
        /// ⑥a Colored wash: the instant family-tinted translucent mist
        /// (reference 5518 — screen-wide within 8 frames, gone by ~0.4 s).
        /// This is the "colorful billow" phase before the grey lobes.
        /// </summary>
        void ConfigureSmokeWash(ParticleSystem ps, float scale, in ExplosionStyle style)
        {
            var main = ps.main;
            main.duration = 0.5f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3f * scale, 6f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(5f * scale, 8f * scale);
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
            Color tint = Color.Lerp(style.filamentCool, Color.white, 0.35f);
            tint.a = 0.16f;
            Color tint2 = tint; tint2.a = 0.08f;
            main.startColor = new ParticleSystem.MinMaxGradient(tint, tint2);

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)3) });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.5f * scale;

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.5f),
                new Keyframe(0.4f, 1.1f),
                new Keyframe(1f, 1.5f)));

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
                    new GradientAlphaKey(0.6f, 0.4f),
                    new GradientAlphaKey(0f, 1f)
                });
            color.color = new ParticleSystem.MinMaxGradient(g);

            ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sortMode = ParticleSystemSortMode.OldestInFront;
            renderer.sortingFudge = 0.3f;
            renderer.enableGPUInstancing = false;
        }

        /// <summary>⑥ Smoke: neutral grey, scene-lit, late and slow.</summary>
        void ConfigureSmoke(ParticleSystem ps, float scale, in ExplosionStyle style)
        {
            var main = ps.main;
            main.duration = 1.1f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.3f, 2.4f);
            // Fast initial expansion that the damp below arrests: the cloud
            // BILLOWS out of the blast rather than drifting in late.
            main.startSpeed = new ParticleSystem.MinMaxCurve(4f * scale, 9f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(1.8f * scale, 4.8f * scale);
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
                    (short)Mathf.RoundToInt(22f * scale * style.smokeCountMul),
                    (short)Mathf.RoundToInt(32f * scale * style.smokeCountMul)),
                new ParticleSystem.Burst(0.15f,
                    (short)Mathf.RoundToInt(8f * scale * style.smokeCountMul),
                    (short)Mathf.RoundToInt(12f * scale * style.smokeCountMul))
            });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            // Surface shell, not volume: lobes spawn OFFSET from center so the
            // cloud reads as distinct billows, never one merged sphere.
            shape.radius = 1.1f * scale;
            shape.radiusThickness = 0.15f;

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
            // Grow out of the blast, then SHRINK as each puff climbs (owner:
            // radiate up and become smaller) — the plume tapers upward.
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.45f),
                new Keyframe(0.35f, 1.35f),
                new Keyframe(1f, 0.55f)));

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
            // ALL THREE axes in the same MinMaxCurve mode (TwoConstants): Unity
            // errors "Particle Velocity curves must all be in the same mode" on a
            // mixed module and the unhandled log failed every test that happened
            // to play an explosion.
            velocity.x = new ParticleSystem.MinMaxCurve(0f, 0f);
            velocity.y = new ParticleSystem.MinMaxCurve(1.2f * scale, 2.6f * scale);
            velocity.z = new ParticleSystem.MinMaxCurve(0f, 0f);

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
