using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Gives the shared explosion prefabs a short, exposure-safe light pulse and
    /// reshapes their three particle layers into a fireball, ballistic embers and
    /// rolling smoke. The component is added by FxUtil so old prefab instances and
    /// newly forged prefabs use the same look.
    /// </summary>
    public sealed class ExplosionVfxController : MonoBehaviour
    {
        public enum Scale
        {
            Small,
            Medium,
            Large
        }

        Scale _scale = Scale.Medium;
        Light _flashLight;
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
        }

        void Update()
        {
            if (_flashLight == null)
                return;

            _age += Time.deltaTime;
            float t = Mathf.Clamp01(_age / Mathf.Max(0.01f, _lightDuration));

            // A detonation is nearly instantaneous: hard ignition, then a rapid
            // inverse-square-like falloff. Keeping this short prevents auto exposure
            // and bloom from washing the whole frame white.
            float pulse = Mathf.Pow(1f - t, 3.5f);
            _flashLight.intensity = _peakLumens * pulse;
            _flashLight.color = Color.Lerp(
                new Color(1f, 0.96f, 0.92f),
                new Color(0.7f, 0.75f, 0.82f),
                Mathf.SmoothStep(0f, 1f, t));
            _flashLight.enabled = t < 1f;
        }

        void ApplyProfile(bool restart)
        {
            float scale = _scale == Scale.Small ? 0.62f :
                          _scale == Scale.Large ? 1.55f : 1f;

            // Retuned once the flash actually reached the screen: VfxSwapForge used to
            // delete the Light child, so 650/1400/2500 had never been seen. At those
            // values the pulse floods the frame now that no fireball masks it.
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

            ParticleSystem[] systems = GetComponentsInChildren<ParticleSystem>(true);
            foreach (ParticleSystem ps in systems)
            {
                bool shouldPlay = restart || ps.isPlaying || ps.isEmitting;
                ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);

                string layer = ps.gameObject.name;
                if (layer == "Flash")
                    ConfigureFireball(ps, scale);
                else if (layer == "Sparks")
                    ConfigureEmbers(ps, scale);
                else if (layer == "Smoke")
                    ConfigureSmoke(ps, scale);

                if (shouldPlay)
                    ps.Play(false);
            }
        }

        void ConfigureFireball(ParticleSystem ps, float scale)
        {
            var main = ps.main;
            main.duration = 0.5f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.34f, 0.58f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.35f * scale, 1.8f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(0.8f * scale, 1.65f * scale);
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1f, 0.82f, 0.42f, 0.92f),
                new Color(1f, 0.26f, 0.035f, 0.78f));

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0f, (short)Mathf.RoundToInt(10f * scale),
                    (short)Mathf.RoundToInt(15f * scale))
            });

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.16f * scale;

            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = new ParticleSystem.MinMaxGradient(FireGradient());

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.35f),
                new Keyframe(0.16f, 1f),
                new Keyframe(0.68f, 0.82f),
                new Keyframe(1f, 0.18f)));

            var noise = ps.noise;
            noise.enabled = true;
            noise.quality = ParticleSystemNoiseQuality.High;
            noise.strength = new ParticleSystem.MinMaxCurve(0.28f * scale, 0.72f * scale);
            noise.frequency = 0.48f;
            noise.scrollSpeed = 0.7f;
            noise.damping = true;

            ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sortMode = ParticleSystemSortMode.YoungestInFront;
            renderer.sortingFudge = -0.05f;
            renderer.enableGPUInstancing = false;
        }

        void ConfigureEmbers(ParticleSystem ps, float scale)
        {
            var main = ps.main;
            main.duration = 0.35f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(7f * scale, 18f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(0.025f * scale, 0.085f * scale);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1f, 0.91f, 0.55f, 1f),
                new Color(1f, 0.31f, 0.04f, 0.9f));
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

        void ConfigureSmoke(ParticleSystem ps, float scale)
        {
            var main = ps.main;
            main.duration = 1.1f;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.5f, 2.7f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.7f * scale, 2.8f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(1.15f * scale, 2.25f * scale);
            main.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.34f, 0.29f, 0.25f, 0.68f),
                new Color(0.095f, 0.105f, 0.12f, 0.52f));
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

        static Gradient FireGradient()
        {
            var gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1f, 0.93f, 0.72f), 0f),
                    new GradientColorKey(new Color(1f, 0.44f, 0.065f), 0.28f),
                    new GradientColorKey(new Color(0.22f, 0.045f, 0.012f), 0.72f),
                    new GradientColorKey(new Color(0.055f, 0.055f, 0.06f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(1f, 0.035f),
                    new GradientAlphaKey(0.82f, 0.48f),
                    new GradientAlphaKey(0f, 1f)
                });
            return gradient;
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
                    new GradientColorKey(new Color(0.34f, 0.235f, 0.16f), 0f),
                    new GradientColorKey(new Color(0.15f, 0.145f, 0.145f), 0.28f),
                    new GradientColorKey(new Color(0.07f, 0.08f, 0.095f), 1f)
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
