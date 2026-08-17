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

        // ----------------------------------------------------------------- palette
        // The owner's color knobs. RGB may exceed 1 (HDR) — the additive particle
        // shaders push these into bloom range.
        static readonly Color FlashCore = new Color(1.6f, 1.7f, 1.9f);      // blue-white
        static readonly Color FilamentHot = new Color(1.3f, 1.6f, 2.4f);    // electric blue
        static readonly Color FilamentCool = new Color(0.55f, 0.8f, 1.6f);
        static readonly Color TendrilColor = new Color(1.1f, 1.4f, 2.0f);
        static readonly Color ShockwaveWarm = new Color(1.9f, 1.05f, 0.28f); // warm ring
        static readonly Color SparkHot = new Color(1f, 0.91f, 0.55f);
        static readonly Color SparkCool = new Color(1f, 0.31f, 0.04f);
        static readonly Color SmokeLight = new Color(0.78f, 0.78f, 0.78f, 0.6f);  // neutral —
        static readonly Color SmokeDark = new Color(0.5f, 0.5f, 0.52f, 0.5f);     // lit by scene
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

            ParticleSystem[] systems = GetComponentsInChildren<ParticleSystem>(true);
            foreach (ParticleSystem ps in systems)
            {
                bool shouldPlay = restart || ps.isPlaying || ps.isEmitting;
                ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);

                string layer = ps.gameObject.name;
                if (layer == "Flash")
                    ConfigureFlash(ps, scale);
                else if (layer == "Filaments")
                    ConfigureFilaments(ps, scale);
                else if (layer == "Tendrils")
                    ConfigureTendrils(ps, scale);
                else if (layer == "Sparks")
                    ConfigureEmbers(ps, scale);
                else if (layer == "Smoke")
                    ConfigureSmoke(ps, scale);
                else if (layer.StartsWith("Shockwave"))
                    TintShockwave(ps);

                if (shouldPlay)
                    ps.Play(false);
            }
        }

        /// <summary>① Core flash: 2–5 frame blue-white starburst punch.</summary>
        void ConfigureFlash(ParticleSystem ps, float scale)
        {
            var main = ps.main;
            main.duration = 0.5f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.05f, 0.09f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(2.6f * scale, 4.2f * scale);
            main.startRotation = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
            main.startColor = FlashCore;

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
        void ConfigureFilaments(ParticleSystem ps, float scale)
        {
            var main = ps.main;
            main.duration = 0.5f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.26f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f * scale, 3.5f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(1.6f * scale, 2.6f * scale);
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
            main.startColor = new ParticleSystem.MinMaxGradient(FilamentHot, FilamentCool);

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                // One big central ball...
                new ParticleSystem.Burst(0f, (short)1),
                // ...plus a shell of overlapping sprites.
                new ParticleSystem.Burst(0.008f, (short)Mathf.RoundToInt(10f * scale),
                    (short)Mathf.RoundToInt(16f * scale))
            });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.4f * scale;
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
        void ConfigureTendrils(ParticleSystem ps, float scale)
        {
            var main = ps.main;
            main.duration = 0.35f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.1f, 0.18f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(9f * scale, 20f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(0.2f * scale, 0.45f * scale);
            main.startColor = TendrilColor;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0f, (short)Mathf.RoundToInt(16f * scale),
                    (short)Mathf.RoundToInt(26f * scale))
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
        void TintShockwave(ParticleSystem ps)
        {
            var main = ps.main;
            var start = main.startColor;
            // Preserve the pack's alpha envelope; replace hue with the warm ring.
            Color c = ShockwaveWarm;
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

        /// <summary>⑤ Sparks: warm ballistic embers (unchanged Broadside accent).</summary>
        void ConfigureEmbers(ParticleSystem ps, float scale)
        {
            var main = ps.main;
            main.duration = 0.35f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(7f * scale, 18f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(0.025f * scale, 0.085f * scale);
            main.startColor = new ParticleSystem.MinMaxGradient(SparkHot, SparkCool);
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
        void ConfigureSmoke(ParticleSystem ps, float scale)
        {
            var main = ps.main;
            main.duration = 1.1f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.7f * scale, 2.8f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(1.15f * scale, 2.25f * scale);
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
            main.startColor = new ParticleSystem.MinMaxGradient(SmokeLight, SmokeDark);
            main.gravityModifier = -0.045f;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0.08f, (short)Mathf.RoundToInt(8f * scale),
                    (short)Mathf.RoundToInt(14f * scale)),
                new ParticleSystem.Burst(0.28f, (short)Mathf.RoundToInt(3f * scale),
                    (short)Mathf.RoundToInt(6f * scale))
            });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.35f * scale;

            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = new ParticleSystem.MinMaxGradient(SmokeGradient());

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.28f),
                new Keyframe(0.24f, 0.8f),
                new Keyframe(1f, 1.45f)));

            var noise = ps.noise;
            noise.enabled = true;
            noise.quality = ParticleSystemNoiseQuality.High;
            noise.strength = new ParticleSystem.MinMaxCurve(0.65f * scale, 1.5f * scale);
            noise.frequency = 0.23f;
            noise.scrollSpeed = 0.22f;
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
                    // so the gradient only darkens with age, never tints.
                    new GradientColorKey(new Color(0.85f, 0.85f, 0.85f), 0f),
                    new GradientColorKey(new Color(0.55f, 0.55f, 0.57f), 0.4f),
                    new GradientColorKey(new Color(0.3f, 0.3f, 0.33f), 1f)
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
