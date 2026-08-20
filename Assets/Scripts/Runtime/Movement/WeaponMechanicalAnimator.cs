using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Shared procedural mechanical motion for the locked weapon family. Every gun
    /// has a readable idle cycle and a much larger firing silhouette change, without
    /// depending on the inconsistent clips bundled with the donor models.
    /// </summary>
    public sealed class WeaponMechanicalAnimator : MonoBehaviour
    {
        public enum MotionProfile
        {
            DiscLauncher,
            GrenadeLauncher,
            Blaster,
            Plasma,
            Chaingun,
            TargetingLaser,
            Mortar,
            LaserRifle,
            RepairGun,
        }

        [Header("Authored moving assembly")]
        public string weaponId;
        public MotionProfile profile;
        public Transform primaryPart;
        public Transform secondaryPart;

        [Header("Readability contract")]
        [Min(.05f)] public float shotDuration = .35f;
        [Min(.01f)] public float idlePeriod = 1.8f;
        [Min(0f)] public float idleTranslation = .008f;
        [Min(0f)] public float idleRotation = 6f;
        [Min(0f)] public float recoilDistance = .08f;
        [Min(0f)] public float idleSpinDegrees = 35f;
        [Min(0f)] public float firingSpinDegrees = 900f;
        [Tooltip("Seconds for the firing spin to wind back down to the idle rate.")]
        [Min(.05f)] public float spinDownSeconds = .55f;

        struct Baseline
        {
            public Transform target;
            public Vector3 nodePosition;
            public Quaternion nodeRotation;
            public Vector3 localScale;
        }

        struct EmissionSlot
        {
            public Renderer renderer;
            public int slot;
            public float strength;
        }

        readonly List<EmissionSlot> _emissionSlots = new();
        MaterialPropertyBlock _block;
        Baseline _primary;
        Baseline _secondary;
        bool _captured;
        float _shotAge = 999f;
        float _fireEnergy;
        float _spinAngle;
        int _cycleIndex;

        static readonly int EmissionStrengthId = Shader.PropertyToID("_EmissionStrength");

        public bool IsFiring => _shotAge < shotDuration;
        public bool HasReadableContract => primaryPart != null && secondaryPart != null &&
            (profile == MotionProfile.Blaster || idleTranslation >= .005f ||
             idleRotation >= 4f || idleSpinDegrees >= 25f) && recoilDistance >= .04f;

        public void Configure(string id, MotionProfile motion, Transform primary,
                              Transform secondary, float duration, float idleSeconds,
                              float idleMove, float idleTurn, float recoil,
                              float idleSpin, float firingSpin)
        {
            weaponId = id;
            profile = motion;
            primaryPart = primary;
            secondaryPart = secondary;
            shotDuration = duration;
            idlePeriod = idleSeconds;
            idleTranslation = idleMove;
            idleRotation = idleTurn;
            recoilDistance = recoil;
            idleSpinDegrees = idleSpin;
            firingSpinDegrees = firingSpin;
            _captured = false;
            EnsureBaselines();
        }

        void OnEnable()
        {
            EnsureBaselines();
            _shotAge = 999f;
            _fireEnergy = 0f;
            _spinAngle = 0f;
            _cycleIndex = 0;
        }

        void OnDisable() => ResetPose();

        public void NotifyFired()
        {
            EnsureBaselines();
            _shotAge = 0f;
            _fireEnergy = 1f;
            _cycleIndex++;
        }

        void Update()
        {
            EnsureBaselines();
            float dt = Time.unscaledDeltaTime;
            _shotAge += dt;
            // Spin-down, not spin-off. At .24s the chaingun dropped 1560 -> 42 deg/s in
            // under a quarter second, which reads as the rotor stopping dead rather than
            // coasting. .55 lets it visibly wind down to idle after the last shot.
            _fireEnergy = Mathf.MoveTowards(_fireEnergy, 0f, dt / spinDownSeconds);
            _spinAngle = Mathf.Repeat(_spinAngle +
                Mathf.Lerp(idleSpinDegrees, firingSpinDegrees, _fireEnergy) * dt, 360f);
            float shot = _shotAge < shotDuration
                ? Mathf.Clamp01(_shotAge / Mathf.Max(.05f, shotDuration)) : -1f;
            ApplyPose(Time.unscaledTime, shot, _spinAngle);
        }

        /// <summary>Editor capture hook; negative shotNormalized previews idle.</summary>
        public void PreviewPose(float idleTime, float shotNormalized)
        {
            EnsureBaselines();
            float spin = idleTime * idleSpinDegrees;
            if (shotNormalized >= 0f)
                spin += shotNormalized * firingSpinDegrees * shotDuration;
            ApplyPose(idleTime, shotNormalized, spin);
        }

        public void ResetPose()
        {
            if (!_captured) return;
            ApplyPart(_primary, Vector3.zero, Quaternion.identity, Vector3.one);
            ApplyPart(_secondary, Vector3.zero, Quaternion.identity, Vector3.one);
            ApplyEmission(1f);
        }

        void EnsureBaselines()
        {
            if (_captured || primaryPart == null || secondaryPart == null) return;
            _block ??= new MaterialPropertyBlock();
            _primary = Capture(primaryPart);
            _secondary = Capture(secondaryPart);
            _emissionSlots.Clear();
            foreach (Renderer renderer in GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                for (int slot = 0; slot < materials.Length; slot++)
                {
                    Material material = materials[slot];
                    if (material == null || !material.name.StartsWith("M_WF_Glow",
                        StringComparison.Ordinal)) continue;
                    _emissionSlots.Add(new EmissionSlot
                    {
                        renderer = renderer,
                        slot = slot,
                        strength = material.GetFloat(EmissionStrengthId),
                    });
                }
            }
            _captured = true;
        }

        Baseline Capture(Transform target) => new Baseline
        {
            target = target,
            nodePosition = transform.InverseTransformPoint(target.position),
            nodeRotation = Quaternion.Inverse(transform.rotation) * target.rotation,
            localScale = target.localScale,
        };

        void ApplyPose(float idleTime, float shotNormalized, float spin)
        {
            if (!_captured) return;
            float phase = idleTime / Mathf.Max(.05f, idlePeriod) * Mathf.PI * 2f;
            float wave = Mathf.Sin(phase);
            float waveQuarter = Mathf.Sin(phase + Mathf.PI * .5f);
            float shot = shotNormalized < 0f ? 0f : Mathf.Clamp01(shotNormalized);
            float kick = Kick(shot);
            float settle = shotNormalized < 0f ? 0f :
                Mathf.Sin(shot * Mathf.PI * 5f) * (1f - shot) * .16f;

            Vector3 p1 = Vector3.zero;
            Vector3 p2 = Vector3.zero;
            Quaternion r1 = Quaternion.identity;
            Quaternion r2 = Quaternion.identity;
            Vector3 s1 = Vector3.one;
            Vector3 s2 = Vector3.one;
            float emission = .82f + waveQuarter * .18f;

            switch (profile)
            {
                case MotionProfile.DiscLauncher:
                    r1 = Quaternion.AngleAxis(spin, Vector3.up);
                    p2.z = -recoilDistance * kick;
                    r2 = Quaternion.AngleAxis(4f * kick + settle * 8f, Vector3.right);
                    s1 = Vector3.one * (DiscSeat(shotNormalized) *
                        (1f + wave * .025f));
                    emission += kick * 1.8f;
                    break;

                case MotionProfile.GrenadeLauncher:
                    int activeIndex = Mathf.Max(1, _cycleIndex);
                    float indexed = shotNormalized < 0f
                        ? _cycleIndex * 60f
                        : (activeIndex - 1) * 60f +
                          Smooth(Mathf.Clamp01(shot / .58f)) * 60f;
                    r1 = Quaternion.AngleAxis(indexed + wave * idleRotation,
                        Vector3.forward);
                    p1.z = -recoilDistance * kick * .28f;
                    p2.z = -recoilDistance * kick;
                    r2 = Quaternion.AngleAxis(-kick * 24f + settle * 9f,
                        Vector3.right);
                    emission += kick * .55f;
                    break;

                case MotionProfile.Blaster:
                    // Several imported guns are intentionally kept as one authored mesh.
                    // Give each of those silhouettes its own restrained personality rather
                    // than bolting generated rotors, sleeves or vents on top of it.
                    if (weaponId == "gun_chaingun")
                    {
                        float vibration = Mathf.Sin(idleTime *
                            Mathf.Lerp(34f, 118f, _fireEnergy));
                        float amplitude = idleTranslation + _fireEnergy * .0024f;
                        p1.x = vibration * amplitude;
                        p1.y = Mathf.Cos(idleTime * 91f) * amplitude * .52f;
                        p1.z = -recoilDistance * kick * .78f;
                        r1 = Quaternion.Euler(
                            vibration * (.16f + _fireEnergy * .72f),
                            0f,
                            vibration * (.10f + _fireEnergy * .46f));
                        emission = .58f + (waveQuarter + 1f) * .08f +
                            _fireEnergy * 1.35f + kick * .65f;
                    }
                    else if (weaponId == "gun_grenade")
                    {
                        p1.y = -Mathf.Abs(waveQuarter) * idleTranslation * .42f;
                        p1.z = wave * idleTranslation * .22f - recoilDistance * kick;
                        r1 = Quaternion.Euler(kick * 7.5f + waveQuarter * .22f,
                            0f, wave * idleRotation * .32f);
                        emission = .68f + kick * 1.15f;
                    }
                    else if (weaponId == "gun_mortar")
                    {
                        p1.y = -Mathf.Abs(wave) * idleTranslation * .55f;
                        p1.z = waveQuarter * idleTranslation * .20f -
                            recoilDistance * kick;
                        r1 = Quaternion.Euler(kick * 9.5f + settle * 3f,
                            0f, wave * idleRotation * .18f);
                        emission = .64f + kick * 1.45f;
                    }
                    else if (weaponId == "gun_laser")
                    {
                        p1.z = wave * idleTranslation - recoilDistance * kick * .52f;
                        r1 = Quaternion.Euler(kick * 3.5f,
                            wave * idleRotation * .12f,
                            waveQuarter * idleRotation * .18f);
                        s1 = Vector3.one * (1f + waveQuarter * .0035f);
                        emission = .72f + (waveQuarter + 1f) * .22f + kick * 2.2f;
                    }
                    else if (weaponId == "gun_blaster")
                    {
                        p1.y = wave * idleTranslation * .25f;
                        p1.z = waveQuarter * idleTranslation * .55f -
                            recoilDistance * kick;
                        r1 = Quaternion.Euler(kick * 6f,
                            wave * idleRotation * .18f, 0f);
                        s1 = Vector3.one * (1f + waveQuarter * .0045f + kick * .018f);
                        emission = .72f + (waveQuarter + 1f) * .14f + kick * 1.9f;
                    }
                    else
                    {
                        p1.z = -recoilDistance * kick;
                        r1 = Quaternion.AngleAxis(kick * 7f, Vector3.right);
                        p2.x = idleTranslation * kick * 1.4f;
                        p2.z = -recoilDistance * kick * .38f;
                        r2 = Quaternion.AngleAxis(-kick * 28f + settle * 8f,
                            Vector3.up);
                        emission = .72f + kick * 1.9f;
                    }
                    break;

                case MotionProfile.Plasma:
                    r1 = Quaternion.AngleAxis(kick * 11f, Vector3.up);
                    r2 = Quaternion.AngleAxis(-kick * 11f, Vector3.up);
                    float plasmaStroke = recoilDistance * 1.8f;
                    p1.z = -plasmaStroke * kick;
                    p2.z = -plasmaStroke * (1f - kick) *
                        (shotNormalized < 0f ? 0f : 1f);
                    s1 = Vector3.one * (1f + kick * .22f);
                    s2 = Vector3.one * (1f + (1f - kick) * .22f *
                        (shotNormalized < 0f ? 0f : 1f));
                    emission = .68f + kick * 2.25f;
                    break;

                case MotionProfile.Chaingun:
                    r1 = Quaternion.AngleAxis(spin, Vector3.forward);
                    r2 = Quaternion.AngleAxis(-spin * .42f, Vector3.forward);
                    p1.z = -recoilDistance * kick * .58f;
                    p2.z = -recoilDistance * kick * .24f;
                    s1 = Vector3.one * (1f + kick * .055f);
                    emission = .66f + _fireEnergy * 1.15f + kick * .7f;
                    break;

                case MotionProfile.TargetingLaser:
                case MotionProfile.RepairGun:
                    r1 = Quaternion.AngleAxis(spin, Vector3.forward);
                    r2 = Quaternion.AngleAxis(-spin * 1.15f, Vector3.forward);
                    float fireSpread = profile == MotionProfile.RepairGun ? .025f : .032f;
                    float separation = wave * idleTranslation * 1.65f +
                        kick * fireSpread;
                    p1.x = separation;
                    p2.x = -separation;
                    p1.y = waveQuarter * idleTranslation * 1.15f + kick * .012f;
                    p2.y = -waveQuarter * idleTranslation * 1.15f - kick * .012f;
                    p1.z = -recoilDistance * kick;
                    p2.z = -recoilDistance * kick * .65f;
                    s1 = Vector3.one * (1f + waveQuarter * .14f + kick * .25f);
                    s2 = Vector3.one * (1f - waveQuarter * .10f + kick * .18f);
                    emission += kick * 1.6f;
                    break;

                case MotionProfile.Mortar:
                    r1 = Quaternion.AngleAxis(spin + kick * 18f, Vector3.forward);
                    p1.z = -recoilDistance * kick;
                    p2.z = -recoilDistance * kick * .30f;
                    p2.y = idleTranslation * kick * 1.8f;
                    r2 = Quaternion.AngleAxis(wave * idleRotation * .55f +
                        kick * 58f + settle * 12f, Vector3.right);
                    emission = .70f + kick * 1.35f;
                    break;

                case MotionProfile.LaserRifle:
                    p1.z = wave * idleTranslation - recoilDistance * kick * .52f;
                    r1 = Quaternion.AngleAxis(spin * .28f, Vector3.forward);
                    s1 = Vector3.one * (1f + waveQuarter * .08f + kick * .32f);
                    r2 = Quaternion.AngleAxis(-wave * idleRotation * .55f -
                        kick * 44f + settle * 8f, Vector3.right);
                    p2.y = kick * idleTranslation * 2.2f;
                    p2.z = -recoilDistance * kick * .22f;
                    emission = .72f + (waveQuarter + 1f) * .20f + kick * 2.4f;
                    break;
            }

            ApplyPart(_primary, p1, r1, s1);
            ApplyPart(_secondary, p2, r2, s2);
            ApplyEmission(emission);
        }

        void ApplyPart(Baseline baseline, Vector3 offset, Quaternion rotation,
                       Vector3 scale)
        {
            if (baseline.target == null) return;
            baseline.target.position = transform.TransformPoint(baseline.nodePosition + offset);
            baseline.target.rotation = transform.rotation * rotation * baseline.nodeRotation;
            baseline.target.localScale = Vector3.Scale(baseline.localScale, scale);
        }

        void ApplyEmission(float factor)
        {
            _block ??= new MaterialPropertyBlock();
            if (profile == MotionProfile.RepairGun) factor = Mathf.Min(factor, 1.35f);
            foreach (EmissionSlot slot in _emissionSlots)
            {
                if (slot.renderer == null) continue;
                slot.renderer.GetPropertyBlock(_block, slot.slot);
                _block.SetFloat(EmissionStrengthId, slot.strength * Mathf.Max(.1f, factor));
                slot.renderer.SetPropertyBlock(_block, slot.slot);
                _block.Clear();
            }
        }

        static float Kick(float normalized)
        {
            if (normalized <= 0f || normalized >= 1f) return 0f;
            if (normalized < .16f) return Smooth(normalized / .16f);
            return 1f - Smooth((normalized - .16f) / .84f);
        }

        static float DiscSeat(float normalized)
        {
            if (normalized < 0f) return 1f;
            if (normalized < .12f) return 1f - Smooth(normalized / .12f);
            if (normalized < .48f) return .015f;
            return Mathf.Lerp(.015f, 1f, Smooth((normalized - .48f) / .52f));
        }

        static float Smooth(float value)
        {
            float t = Mathf.Clamp01(value);
            return t * t * (3f - 2f * t);
        }
    }
}
