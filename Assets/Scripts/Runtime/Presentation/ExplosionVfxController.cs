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
            Large,
            Mortar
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
                // Broadside separates the cool shell from a warm pressure front.
                ring = new Color(2.0f, 1.62f, 1.18f),
                sparkHot = new Color(0.95f, 1.0f, 1.15f),
                sparkCool = new Color(0.5f, 0.65f, 0.95f),
                smokeLight = new Color(0.78f, 0.78f, 0.78f, 0.8f),
                smokeDark = new Color(0.5f, 0.5f, 0.52f, 0.5f),
                filamentCountMul = 1f, tendrilCountMul = 1f, tendrilSpeedMul = 1f,
                smokeCountMul = 1f, flashSizeMul = 1f,
                chunkCountMul = 0.6f, sparkCountMul = 1f },
            new ExplosionStyle { name = "Solar", // T1 mortar chemistry: green flame through soot
                flashCore = new Color(3.2f, 3.25f, 2.65f),
                filamentHot = new Color(1.85f, 2.65f, 0.72f),
                filamentCool = new Color(0.24f, 0.72f, 0.16f),
                tendril = new Color(0.48f, 1.55f, 0.20f),
                ring = new Color(1.55f, 1.95f, 0.82f),
                sparkHot = new Color(1f, 0.95f, 0.6f),
                sparkCool = new Color(1f, 0.35f, 0.05f),
                smokeLight = new Color(0.17f, 0.185f, 0.145f, 0.92f),
                smokeDark = new Color(0.032f, 0.038f, 0.027f, 0.88f),
                filamentCountMul = 1.15f, tendrilCountMul = 0.38f, tendrilSpeedMul = 0.68f,
                smokeCountMul = 2.5f, flashSizeMul = 1.1f,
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

        [Min(1f), Tooltip("Extends smoke/debris without slowing the ignition beat.")]
        public float aftermathDurationMultiplier = 1f;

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
        bool _surfaceBound;

        public void Configure(Scale scale)
        {
            _scale = scale;
            // A pooled effect may previously have been a wall/ground impact.
            // Direct explosions (vehicle deaths, meteors) must return to the
            // full-sphere default until ImpactPresentation supplies a surface.
            _surfaceBound = false;
            ApplyProfile(restart: true);
        }

        /// <summary>
        /// Supplies the impact frame after the pooled FX is rented. The normal
        /// becomes local +Z, while the projected approach vector stabilizes the
        /// roll of every surface-aligned layer. Surface explosions then emit into
        /// the visible hemisphere instead of burying half their smoke in geometry.
        /// </summary>
        public void ConfigureImpact(Vector3 normal, Vector3 incomingVelocity,
            bool surfaceBound)
        {
            Vector3 n = normal.sqrMagnitude > 0.01f ? normal.normalized : Vector3.up;
            Vector3 up = Vector3.ProjectOnPlane(-incomingVelocity, n);
            if (up.sqrMagnitude < 0.01f)
                up = Vector3.ProjectOnPlane(Vector3.up, n);
            if (up.sqrMagnitude < 0.01f)
                up = Vector3.ProjectOnPlane(Vector3.right, n);

            transform.rotation = Quaternion.LookRotation(n, up.normalized);
            _surfaceBound = surfaceBound;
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
            _surfaceBound = false;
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
                          _scale == Scale.Large ? 1.55f :
                          _scale == Scale.Mortar ? 6.8f : 1f;

            // Retuned once the flash actually reached the screen: VfxSwapForge used to
            // delete the Light child, so 650/1400/2500 had never been seen. At those
            // values the pulse floods the frame now that no fireball masks it.
            // Two-place invariant: PrefabForge.ExplosionFx bakes the same numbers.
            _peakLumens = _scale == Scale.Small ? 250f :
                          _scale == Scale.Large ? 900f :
                          _scale == Scale.Mortar ? 1850f : 500f;
            _lightDuration = _scale == Scale.Mortar ? 0.48f :
                _scale == Scale.Large ? 0.34f : 0.26f;
            _age = 0f;

            _flashLight = GetComponentInChildren<Light>(true);
            if (_flashLight != null)
            {
                _flashLight.type = LightType.Point;
                _flashLight.shadows = LightShadows.None;
                _flashLight.range = _scale == Scale.Small ? 7f :
                                    _scale == Scale.Large ? 20f :
                                    _scale == Scale.Mortar ? 52f : 12f;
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
                else if (layer.StartsWith("Filaments", StringComparison.Ordinal))
                    ConfigureFilaments(ps, scale, style);
                else if (layer == "Arcs")
                    ConfigureArcs(ps, scale, style);
                else if (layer == "Tendrils")
                    ConfigureTendrils(ps, scale, style);
                else if (layer == "Sparks")
                    ConfigureEmbers(ps, scale, style);
                else if (layer.StartsWith("Chunks", StringComparison.Ordinal))
                    ConfigureChunks(ps, scale, style);
                else if (layer == "SmokeWash")
                    ConfigureSmokeWash(ps, scale, style);
                else if (layer.StartsWith("Smoke", StringComparison.Ordinal))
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
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.38f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2f * scale, 5.2f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(3.1f * scale, 5.4f * scale);
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
            // Highlight and shade tones of the SAME family (owner: use palette
            // variations for the 3D read; the billow texture multiplies these
            // with its baked top-light shading).
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1f, 1f, 1f, 1f), new Color(0.76f, 0.82f, 0.72f, 0.84f));

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0f, (short)1),
                new ParticleSystem.Burst(0.008f,
                    (short)0,
                    (short)Mathf.Max(1, Mathf.RoundToInt(1.2f * scale * style.filamentCountMul)))
            });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = _surfaceBound
                ? ParticleSystemShapeType.Cone : ParticleSystemShapeType.Sphere;
            shape.angle = 68f;
            shape.radius = 0.75f * scale;
            shape.radiusThickness = 0.2f;

            // Billow swell: fast out, keeps growing gently, never snaps away.
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.55f),
                new Keyframe(0.22f, 1f),
                new Keyframe(1f, 1.12f)));

            var color = ps.colorOverLifetime;
            color.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    // Hold the blue-white energy family through the readable
                    // shell beat; neutral smoke is a separate later layer.
                    new GradientColorKey(Color.Lerp(Color.white, style.filamentHot, 0.22f), 0f),
                    new GradientColorKey(style.filamentHot, 0.12f),
                    new GradientColorKey(style.filamentCool, 0.38f),
                    new GradientColorKey(style.smokeDark, 1f)
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(0.82f, 0.42f),
                    new GradientAlphaKey(0.48f, 0.78f),
                    new GradientAlphaKey(0f, 1f)
                });
            color.color = new ParticleSystem.MinMaxGradient(g);

            var limit = ps.limitVelocityOverLifetime;
            limit.enabled = true;
            limit.limit = 2.1f * scale;
            limit.dampen = 0.5f;

            var noise = ps.noise;
            noise.enabled = true;
            noise.quality = ParticleSystemNoiseQuality.Medium;
            noise.strength = new ParticleSystem.MinMaxCurve(0.8f * scale, 1.8f * scale);
            noise.frequency = 0.68f;
            noise.scrollSpeed = 0.55f;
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
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.12f, 0.24f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(
                5f * scale * style.tendrilSpeedMul, 12f * scale * style.tendrilSpeedMul);
            main.startSize = new ParticleSystem.MinMaxCurve(0.18f * scale, 0.42f * scale);
            main.startColor = style.tendril;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0f,
                    (short)Mathf.RoundToInt(2f * scale * style.tendrilCountMul),
                    (short)Mathf.RoundToInt(6f * scale * style.tendrilCountMul))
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
            renderer.velocityScale = 0.035f;
            renderer.lengthScale = 0.9f;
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
            main.startLifetime = 0.20f;
            main.startSpeed = 0f;
            main.startSize = 1f; // sized purely by the growth curve below
            // Owner notes: half the opacity, grayer, family-tinted, softer.
            Color pale = Color.Lerp(style.ring, new Color(0.72f, 0.72f, 0.74f), 0.5f);
            pale.a = 0.22f;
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
            size.size = new ParticleSystem.MinMaxCurve(7.5f * scale, new AnimationCurve(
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
                    new GradientAlphaKey(0.24f, 0f),
                    new GradientAlphaKey(0.14f, 0.4f),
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
            float aftermath = Mathf.Max(1f, aftermathDurationMultiplier);
            main.startLifetime = new ParticleSystem.MinMaxCurve(
                0.6f * aftermath, 1.3f * aftermath);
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

        /// <summary>Irregular, rotating physical fragments for ordnance weight.</summary>
        void ConfigureChunks(ParticleSystem ps, float scale, in ExplosionStyle style)
        {
            var main = ps.main;
            main.duration = 0.5f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            float aftermath = Mathf.Max(1f, aftermathDurationMultiplier);
            main.startLifetime = new ParticleSystem.MinMaxCurve(
                0.45f * aftermath, 1.15f * aftermath);
            main.startSpeed = new ParticleSystem.MinMaxCurve(5f * scale, 14f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(0.14f * scale, 0.42f * scale);
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
            main.startColor = new ParticleSystem.MinMaxGradient(
                Color.Lerp(style.sparkHot, Color.white, 0.35f),
                Color.Lerp(style.sparkCool, new Color(0.16f, 0.15f, 0.14f), 0.65f));
            main.gravityModifier = 0.9f;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            short maxCount = (short)Mathf.Max(1,
                Mathf.RoundToInt(1.5f * scale * style.chunkCountMul));
            emission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0.025f, (short)0, maxCount)
            });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = _surfaceBound
                ? ParticleSystemShapeType.Cone : ParticleSystemShapeType.Sphere;
            shape.angle = 72f;
            shape.radius = 0.18f * scale;

            var rotation = ps.rotationOverLifetime;
            rotation.enabled = true;
            rotation.z = new ParticleSystem.MinMaxCurve(-7f, 7f);

            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = new ParticleSystem.MinMaxGradient(EmberGradient());

            ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sortingFudge = -0.08f;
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
            float aftermath = Mathf.Max(1f, aftermathDurationMultiplier);
            main.startLifetime = new ParticleSystem.MinMaxCurve(
                0.18f * Mathf.Lerp(1f, aftermath, 0.35f),
                0.32f * Mathf.Lerp(1f, aftermath, 0.35f));
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f * scale, 5f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(3.5f * scale, 5.5f * scale);
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
            Color tint = Color.Lerp(style.filamentCool, Color.white, 0.35f);
            tint.a = 0.11f;
            Color tint2 = tint; tint2.a = 0.045f;
            main.startColor = new ParticleSystem.MinMaxGradient(tint, tint2);

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)2) });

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
            bool heavyOrdnance = style.smokeCountMul >= 2f;
            float heavySize = heavyOrdnance ? 1.25f : 1f;
            float heavyLife = heavyOrdnance ? 1.3f : 1f;
            var main = ps.main;
            main.duration = 1.1f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            float aftermath = Mathf.Max(1f, aftermathDurationMultiplier);
            main.startLifetime = new ParticleSystem.MinMaxCurve(
                1.0f * heavyLife * aftermath, 2.1f * heavyLife * aftermath);
            // Fast initial expansion that the damp below arrests: the cloud
            // BILLOWS out of the blast rather than drifting in late.
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.0f * scale, 5.0f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(
                1.8f * scale * heavySize, 4.5f * scale * heavySize);
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1f, 1f, 1f, 1f), new Color(0.78f, 0.82f, 0.74f, 0.88f));
            main.gravityModifier = -0.045f;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                // WITH the blast, not after it (reference: smoke is fully
                // present 8 frames past detonation).
                new ParticleSystem.Burst(0.07f,
                    (short)Mathf.Max(1, Mathf.RoundToInt(1f * scale * style.smokeCountMul)),
                    (short)Mathf.Max(2, Mathf.RoundToInt(2.2f * scale * style.smokeCountMul))),
                new ParticleSystem.Burst(0.20f,
                    (short)Mathf.Max(1, Mathf.RoundToInt(1f * scale * style.smokeCountMul)),
                    (short)Mathf.Max(1, Mathf.RoundToInt(2f * scale * style.smokeCountMul)))
            });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = _surfaceBound
                ? ParticleSystemShapeType.Cone : ParticleSystemShapeType.Sphere;
            shape.angle = 72f;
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
            color.color = new ParticleSystem.MinMaxGradient(SmokeGradient(style));

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            // Real smoke continues to expand as pressure falls; opacity erosion,
            // not sprite shrinkage, makes the plume disappear.
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.34f),
                new Keyframe(0.34f, 1f),
                new Keyframe(1f, 1.24f)));

            var noise = ps.noise;
            noise.enabled = true;
            noise.quality = ParticleSystemNoiseQuality.High;
            noise.strength = new ParticleSystem.MinMaxCurve(1.2f * scale, 2.4f * scale);
            noise.frequency = 0.35f;
            noise.scrollSpeed = 0.5f;
            noise.damping = true;

            var velocity = ps.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = _surfaceBound
                ? ParticleSystemSimulationSpace.Local
                : ParticleSystemSimulationSpace.World;
            // ALL THREE axes in the same MinMaxCurve mode (TwoConstants): Unity
            // errors "Particle Velocity curves must all be in the same mode" on a
            // mixed module and the unhandled log failed every test that happened
            // to play an explosion.
            velocity.x = new ParticleSystem.MinMaxCurve(0f, 0f);
            velocity.y = _surfaceBound
                ? new ParticleSystem.MinMaxCurve(0f, 0f)
                : new ParticleSystem.MinMaxCurve(0.7f * scale, 1.7f * scale);
            velocity.z = _surfaceBound
                ? new ParticleSystem.MinMaxCurve(0.8f * scale, 2.1f * scale)
                : new ParticleSystem.MinMaxCurve(0f, 0f);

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

        static Gradient SmokeGradient(in ExplosionStyle style)
        {
            var gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.Lerp(Color.white, style.filamentHot, 0.28f), 0f),
                    new GradientColorKey(style.filamentCool, 0.16f),
                    new GradientColorKey(style.smokeLight, 0.42f),
                    new GradientColorKey(style.smokeDark, 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.88f, 0.10f),
                    new GradientAlphaKey(0.72f, 0.56f),
                    new GradientAlphaKey(0f, 1f)
                });
            return gradient;
        }
    }
}
