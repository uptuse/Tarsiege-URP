using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Tarsiege
{
    /// <summary>
    /// Client-only, presentation-only response layered on the authored muzzle flash.
    /// It adds restrained weapon-family particles, pulses existing emissive surfaces,
    /// and provides a local gamepad impulse. It never changes the ballistic muzzle,
    /// projectile velocity, fire cadence, damage, or replicated state.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]
    public sealed class WeaponShotFeedback : MonoBehaviour
    {
        struct Preset
        {
            public string primaryFx;
            public string secondaryFx;
            public Color emission;
            public float emissionStrength;
            public float pulseSeconds;
            public Color heatColor;
            public float heatStrength;
            public float heatPerShot;
            public float heatHoldSeconds;
            public float heatCooldownSeconds;
            public bool ejectCasing;
            public float lowMotor;
            public float highMotor;
            public float rumbleSeconds;
        }

        struct EmissionBinding
        {
            public Renderer renderer;
            public int materialIndex;
            public Color baseColor;
            public float baseStrength;
        }

        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        static readonly int EmissionStrengthId = Shader.PropertyToID("_EmissionStrength");

        readonly List<EmissionBinding> _emissionBindings = new List<EmissionBinding>(16);
        MaterialPropertyBlock _propertyBlock;

        WeaponController _controller;
        Transform _lastEmissionRoot;
        Color _pulseColor;
        float _pulseStrength;
        float _pulseDuration;
        float _pulseEnd;
        Preset _activePreset;
        float _heat;
        float _heatHoldEnd;
        Gamepad _rumblePad;
        float _rumbleLow;
        float _rumbleHigh;
        float _rumbleDuration;
        float _rumbleEnd;

        public int ShotCount { get; private set; }
        public Transform LastVisualMuzzle { get; private set; }
        public string LastPrimaryFx { get; private set; } = "";
        public int EmissionBindingCount => _emissionBindings.Count;
        public bool RumbleActive => _rumblePad != null && Time.unscaledTime < _rumbleEnd;
        public float Heat => _heat;
        public int EjectedCasingCount { get; private set; }

        void Awake()
        {
            _controller = GetComponent<WeaponController>();
            _propertyBlock = new MaterialPropertyBlock();
        }

        public void Play(WeaponDefinition definition)
        {
            if (definition == null) return;
            if (_controller == null) _controller = GetComponent<WeaponController>();
            if (_controller == null) return;

            Transform muzzle = _controller.VisualMuzzle;
            if (muzzle == null) return;

            Preset preset = ResolvePreset(definition.weaponId);
            ShotCount++;
            LastVisualMuzzle = muzzle;
            LastPrimaryFx = preset.primaryFx ?? "";

            SpawnAuxiliaryFx(preset, muzzle, definition.weaponId);
            BeginEmissionPulse(muzzle, preset);
            if (preset.ejectCasing) EjectCasing(muzzle);
            BeginLocalRumble(preset);
        }

        void Update()
        {
            UpdateEmissionPulse();
            UpdateRumble();
        }

        void OnDisable()
        {
            RestoreEmission();
            StopRumble();
        }

        void SpawnAuxiliaryFx(Preset preset, Transform muzzle, string weaponId)
        {
            if (!string.IsNullOrEmpty(preset.primaryFx))
                FxUtil.Spawn(preset.primaryFx, muzzle.position, muzzle.rotation, 0.65f);

            // Automatic weapons receive the tiny smoke wisp every third shot. Sparks still
            // fire every round, which preserves cadence without building an opaque cloud.
            bool throttleSecondary = string.Equals(
                weaponId, "Chaingun", StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(preset.secondaryFx) &&
                (!throttleSecondary || ShotCount % 3 == 0))
                FxUtil.Spawn(preset.secondaryFx, muzzle.position, muzzle.rotation, 0.65f);
        }

        void BeginEmissionPulse(Transform muzzle, Preset preset)
        {
            WeaponPresentation presentation = muzzle.GetComponentInParent<WeaponPresentation>();
            Transform root = presentation != null ? presentation.transform : null;
            if (root != _lastEmissionRoot)
            {
                RestoreEmission();
                _lastEmissionRoot = root;
                CacheEmissionBindings(root);
                _heat = 0f;
            }

            _activePreset = preset;
            _heat = Mathf.Clamp01(_heat + preset.heatPerShot);
            _heatHoldEnd = Time.unscaledTime + preset.heatHoldSeconds;
            _pulseColor = preset.emission;
            _pulseStrength = preset.emissionStrength;
            _pulseDuration = Mathf.Max(0.01f, preset.pulseSeconds);
            _pulseEnd = Time.unscaledTime + _pulseDuration;
            ApplyEmission(1f);
        }

        void EjectCasing(Transform muzzle)
        {
            WeaponPresentation presentation = muzzle.GetComponentInParent<WeaponPresentation>();
            WeaponShellEjector ejector = presentation != null
                ? presentation.GetComponent<WeaponShellEjector>()
                : null;
            if (ejector != null && ejector.Eject()) EjectedCasingCount++;
        }

        void CacheEmissionBindings(Transform root)
        {
            _emissionBindings.Clear();
            if (root == null) return;

            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material material = materials[i];
                    if (material == null || !material.HasProperty(EmissionStrengthId) ||
                        !material.HasProperty(EmissionColorId) || !IsEmissionSurface(material.name))
                        continue;

                    _emissionBindings.Add(new EmissionBinding
                    {
                        renderer = renderer,
                        materialIndex = i,
                        baseColor = material.GetColor(EmissionColorId),
                        baseStrength = material.GetFloat(EmissionStrengthId),
                    });
                }
            }
        }

        static bool IsEmissionSurface(string materialName)
        {
            return materialName.IndexOf("Glow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   materialName.IndexOf("Emissive", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   materialName.IndexOf("Disc", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   materialName.IndexOf("HeatMetal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   materialName.IndexOf("Screen", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void UpdateEmissionPulse()
        {
            float now = Time.unscaledTime;
            if (_heat > 0f && now > _heatHoldEnd)
                _heat = Mathf.MoveTowards(_heat, 0f,
                    Time.unscaledDeltaTime /
                    Mathf.Max(.05f, _activePreset.heatCooldownSeconds));

            float pulseWeight = 0f;
            if (_pulseEnd > 0f)
            {
                float remaining = _pulseEnd - now;
                if (remaining > 0f)
                {
                    float t = Mathf.Clamp01(remaining / _pulseDuration);
                    pulseWeight = t * t;
                }
                else _pulseEnd = 0f;
            }

            if (_emissionBindings.Count == 0) return;
            if (pulseWeight <= 0f && _heat <= 0f)
            {
                RestoreEmission();
                return;
            }
            ApplyEmission(pulseWeight);
        }

        void ApplyEmission(float weight)
        {
            if (_propertyBlock == null) _propertyBlock = new MaterialPropertyBlock();
            float heatWeight = _heat * _heat * (3f - 2f * _heat);
            for (int i = 0; i < _emissionBindings.Count; i++)
            {
                EmissionBinding binding = _emissionBindings[i];
                if (binding.renderer == null) continue;
                binding.renderer.GetPropertyBlock(_propertyBlock, binding.materialIndex);
                Color heated = Color.Lerp(binding.baseColor,
                    _activePreset.heatColor, heatWeight);
                _propertyBlock.SetColor(EmissionColorId,
                    Color.Lerp(heated, _pulseColor, weight));
                _propertyBlock.SetFloat(EmissionStrengthId,
                    Mathf.Max(binding.baseStrength,
                        Mathf.Max(_activePreset.heatStrength * heatWeight,
                                  _pulseStrength * weight)));
                binding.renderer.SetPropertyBlock(_propertyBlock, binding.materialIndex);
            }
        }

        void RestoreEmission()
        {
            if (_propertyBlock == null) _propertyBlock = new MaterialPropertyBlock();
            for (int i = 0; i < _emissionBindings.Count; i++)
            {
                EmissionBinding binding = _emissionBindings[i];
                if (binding.renderer == null) continue;
                binding.renderer.GetPropertyBlock(_propertyBlock, binding.materialIndex);
                _propertyBlock.SetColor(EmissionColorId, binding.baseColor);
                _propertyBlock.SetFloat(EmissionStrengthId, binding.baseStrength);
                binding.renderer.SetPropertyBlock(_propertyBlock, binding.materialIndex);
            }
        }

        void BeginLocalRumble(Preset preset)
        {
            PlayerInputRelay relay = GetComponent<PlayerInputRelay>();
            if (relay == null || !relay.isActiveAndEnabled || Gamepad.current == null) return;

            _rumblePad = Gamepad.current;
            _rumbleLow = Mathf.Max(_rumbleLow, preset.lowMotor);
            _rumbleHigh = Mathf.Max(_rumbleHigh, preset.highMotor);
            _rumbleDuration = Mathf.Max(0.01f, preset.rumbleSeconds);
            _rumbleEnd = Mathf.Max(_rumbleEnd, Time.unscaledTime + _rumbleDuration);
            _rumblePad.SetMotorSpeeds(_rumbleLow, _rumbleHigh);
        }

        void UpdateRumble()
        {
            if (_rumblePad == null) return;
            float remaining = _rumbleEnd - Time.unscaledTime;
            if (remaining <= 0f)
            {
                StopRumble();
                return;
            }

            float t = Mathf.Clamp01(remaining / _rumbleDuration);
            _rumblePad.SetMotorSpeeds(_rumbleLow * t, _rumbleHigh * t);
        }

        void StopRumble()
        {
            if (_rumblePad != null) _rumblePad.SetMotorSpeeds(0f, 0f);
            _rumblePad = null;
            _rumbleLow = 0f;
            _rumbleHigh = 0f;
            _rumbleEnd = 0f;
        }

        static Preset ResolvePreset(string weaponId)
        {
            switch (weaponId)
            {
                case "Mortar":
                case "GrenadeLauncher":
                case "MissileLauncher":
                    return HeavyPreset();
                case "Chaingun":
                    return new Preset
                    {
                        primaryFx = "FX_MuzzleSparks",
                        secondaryFx = "FX_MuzzleSmoke",
                        emission = new Color(1f, 0.48f, 0.12f),
                        emissionStrength = 4.2f,
                        pulseSeconds = 0.055f,
                        heatColor = new Color(1f, .18f, .025f),
                        heatStrength = 4.8f,
                        heatPerShot = .11f,
                        heatHoldSeconds = .18f,
                        heatCooldownSeconds = 1.25f,
                        ejectCasing = true,
                        lowMotor = 0.12f,
                        highMotor = 0.20f,
                        rumbleSeconds = 0.045f,
                    };
                case "Plasma":
                case "LaserRifle":
                case "Shocklance":
                case "Elf":
                    return EnergyPreset();
                case "Blaster":
                    // The projectile is the readable cue. Extra ion cards at the
                    // muzzle doubled the visual and made the shot feel noisy.
                    return new Preset
                    {
                        emission = new Color(0.72f, 0.62f, 1f),
                        emissionStrength = 4.2f,
                        pulseSeconds = 0.055f,
                        heatColor = new Color(.60f, .30f, 1f),
                        heatStrength = 4.0f,
                        heatPerShot = .18f,
                        heatHoldSeconds = .16f,
                        heatCooldownSeconds = 1.35f,
                        lowMotor = 0.10f,
                        highMotor = 0.18f,
                        rumbleSeconds = 0.045f,
                    };
                case "Spinfusor":
                    Preset spinfusor = EnergyPreset();
                    spinfusor.emission = new Color(0.25f, 0.82f, 1f);
                    spinfusor.emissionStrength = 6.5f;
                    spinfusor.heatColor = new Color(.12f, .72f, 1f);
                    spinfusor.heatStrength = 5.5f;
                    spinfusor.heatPerShot = .24f;
                    spinfusor.lowMotor = 0.32f;
                    spinfusor.rumbleSeconds = 0.09f;
                    return spinfusor;
                default:
                    return new Preset
                    {
                        primaryFx = "FX_MuzzleSparks",
                        emission = new Color(1f, 0.62f, 0.18f),
                        emissionStrength = 3.5f,
                        pulseSeconds = 0.07f,
                        heatColor = new Color(1f, .24f, .035f),
                        heatStrength = 3.2f,
                        heatPerShot = .14f,
                        heatHoldSeconds = .12f,
                        heatCooldownSeconds = 1.2f,
                        lowMotor = 0.18f,
                        highMotor = 0.16f,
                        rumbleSeconds = 0.06f,
                    };
            }
        }

        static Preset HeavyPreset() => new Preset
        {
            primaryFx = "FX_MuzzleSmoke",
            secondaryFx = "FX_MuzzleSparks",
            emission = new Color(1f, 0.38f, 0.08f),
            emissionStrength = 5.5f,
            pulseSeconds = 0.13f,
            heatColor = new Color(1f, .16f, .025f),
            heatStrength = 3.5f,
            heatPerShot = .18f,
            heatHoldSeconds = .24f,
            heatCooldownSeconds = 1.7f,
            lowMotor = 0.55f,
            highMotor = 0.24f,
            rumbleSeconds = 0.14f,
        };

        static Preset EnergyPreset() => new Preset
        {
            primaryFx = "FX_MuzzleIon",
            emission = new Color(0.18f, 0.78f, 1f),
            emissionStrength = 7f,
            pulseSeconds = 0.10f,
            heatColor = new Color(.08f, .62f, 1f),
            heatStrength = 5.8f,
            heatPerShot = .21f,
            heatHoldSeconds = .22f,
            heatCooldownSeconds = 1.65f,
            lowMotor = 0.14f,
            highMotor = 0.30f,
            rumbleSeconds = 0.065f,
        };
    }
}
