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

        static readonly int EmissionStrengthId = Shader.PropertyToID("_EmissionStrength");

        public bool IsFiring => _shotAge < shotDuration;
        public bool HasReadableContract => primaryPart != null && secondaryPart != null &&
            (idleTranslation >= .005f || idleRotation >= 4f || idleSpinDegrees >= 25f) &&
            recoilDistance >= .04f;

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
        }

        void OnDisable() => ResetPose();

        public void NotifyFired()
        {
            EnsureBaselines();
            _shotAge = 0f;
            _fireEnergy = 1f;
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

            switch (profile)
            {
                case MotionProfile.DiscLauncher:
                    // Spin about the disc's OWN FACE NORMAL — a frisbee, not a wheel.
                    // Measured from the source mesh: DiscProjectile bounds are
                    // (1.5410, 0.4818, 1.5745), i.e. round in XZ and thin in Y, so the
                    // normal is local up. Spinning about Vector3.forward (the barrel
                    // axis) tumbled the disc end-over-end and drove it through the
                    // receiver — the reported "rotating the wrong way / clipping".
                    r1 = Quaternion.AngleAxis(spin, Vector3.up);
                    p2.z = -recoilDistance * kick;
                    r2 = Quaternion.AngleAxis((4f * kick + settle * 8f), Vector3.right);
                    float discSeat = DiscSeat(shotNormalized);
                    s1 = Vector3.one * (discSeat * (1f + wave * .025f));
                    break;

                case MotionProfile.GrenadeLauncher:
                    r1 = Quaternion.AngleAxis(wave * idleRotation * 2.6f + kick * 72f,
                        Vector3.forward);
                    p1.y = waveQuarter * idleTranslation * 1.35f;
                    p1.z = waveQuarter * idleTranslation * .75f;
                    p2.z = wave * idleTranslation * 1.7f - recoilDistance * kick;
                    r2 = Quaternion.AngleAxis(-kick * 7f + settle * 8f, Vector3.right);
                    s1 = Vector3.one * (1f + waveQuarter * .06f + kick * .08f);
                    break;

                case MotionProfile.Blaster:
                    // NO IDLE MOTION. Every `wave`/`waveQuarter` term is deliberately
                    // gone: they swung the whole weapon left/right about Vector3.up on a
                    // 1.25 s period, which read as the gun waving back and forth for no
                    // mechanical reason. The blaster has no moving assembly to sell, so
                    // it now holds still and only responds to the shot.
                    p1.z = -recoilDistance * kick;
                    r1 = Quaternion.AngleAxis(kick * 6f, Vector3.right);
                    break;

                case MotionProfile.Plasma:
                    // The two barrels counter-rotate about the barrel axis and take a
                    // SYMMETRICAL rearward stroke on the shot. `spin` already carries a
                    // slow idle (idleSpin 55) and a hard firing burst (firingSpin 980),
                    // so the shot reads without the barrels going dead when holstered.
                    //
                    // What is deliberately gone: the vertical breathing. The pair used to
                    // pulse APART on the idle wave (p1.y/p2.y from waveQuarter) and take
                    // UNEQUAL strokes (kick vs kick*.55), which is what made the two
                    // barrels look like they were not part of the same mechanism.
                    // TRAVEL, not spin. The barrels are smooth cylinders and `forward` is
                    // their own long axis, so rotating them about it is pixel-identical
                    // frame to frame — the reported "barrels don't move at all" was this,
                    // not a broken binding (NurbsPath / NurbsPath.001 resolve correctly).
                    //
                    // The two now PUMP IN OPPOSITION: one drives back on the shot while
                    // the other returns, which is visible from any angle and reads as a
                    // two-barrel mechanism cycling. Equal magnitude, opposite phase — the
                    // old build's fault was unequal strokes (kick vs kick*.55) plus an
                    // idle vertical breath, not the opposition itself.
                    // Splay PERPENDICULAR to the barrel axis on the shot. This is the
                    // half that is actually visible on a cylinder — the pair opens and
                    // closes like a mechanism cycling — and it is what the readability
                    // contract measures. Axial spin registered on that metric while
                    // being invisible on screen, which is how the old build passed the
                    // test and still looked static.
                    r1 = Quaternion.AngleAxis(kick * 11f, Vector3.up);
                    r2 = Quaternion.AngleAxis(-kick * 11f, Vector3.up);
                    float plasmaStroke = recoilDistance * 1.8f;
                    p1.z = -plasmaStroke * kick;
                    p2.z = -plasmaStroke * (1f - kick) * (shotNormalized < 0f ? 0f : 1f);
                    s1 = Vector3.one * (1f + kick * .22f);
                    s2 = Vector3.one * (1f + (1f - kick) * .22f *
                        (shotNormalized < 0f ? 0f : 1f));
                    break;

                case MotionProfile.Chaingun:
                    // Inner ring counter-rotates at the SAME rate as the outer rotor.
                    // It was geared to .19, so the interior barely moved and the two
                    // never read as one driven assembly. Both now share `spin`, which
                    // already tracks the firing rate and winds down with it.
                    r1 = Quaternion.AngleAxis(spin, Vector3.forward);
                    r2 = Quaternion.AngleAxis(-spin, Vector3.forward);
                    p1.z = -recoilDistance * kick * .45f;
                    p2.y = waveQuarter * idleTranslation * 1.5f;
                    p2.z = wave * idleTranslation * 1.8f;
                    s1 = Vector3.one * (1f + waveQuarter * .075f + kick * .16f);
                    s2 = Vector3.one * (1f - waveQuarter * .05f + kick * .10f);
                    break;

                case MotionProfile.TargetingLaser:
                case MotionProfile.RepairGun:
                    r1 = Quaternion.AngleAxis(spin, Vector3.forward);
                    r2 = Quaternion.AngleAxis(-spin * 1.15f, Vector3.forward);
                    float fireSpread = profile == MotionProfile.RepairGun ? .025f : .032f;
                    float separation = wave * idleTranslation * 1.65f + kick * fireSpread;
                    p1.x = separation;
                    p2.x = -separation;
                    p1.y = waveQuarter * idleTranslation * 1.15f + kick * .012f;
                    p2.y = -waveQuarter * idleTranslation * 1.15f - kick * .012f;
                    p1.z = -recoilDistance * kick;
                    p2.z = -recoilDistance * kick * .65f;
                    s1 = Vector3.one * (1f + waveQuarter * .14f + kick * .25f);
                    s2 = Vector3.one * (1f - waveQuarter * .10f + kick * .18f);
                    break;

                case MotionProfile.Mortar:
                    // Idle: the barrel ROTATES IN PLACE about its own long axis and does
                    // nothing else. It used to pitch about Vector3.right on the idle
                    // wave AND drift fore/aft, which read as a barrel not attached to
                    // the gun. Rotation about Vector3.forward is only legible because
                    // the barrel carries an asymmetric surface feature.
                    r1 = Quaternion.AngleAxis(spin, Vector3.forward);
                    // Firing: pure axial recoil, CENTRED — no lateral or vertical term,
                    // and no idle offset for it to be measured against. The reviewer
                    // kept the fore/aft motion and the firing rotation; only the offset
                    // and the idle pitch were the complaint.
                    p1.z = -recoilDistance * kick;
                    p2.z = -recoilDistance * kick * .38f;
                    r2 = Quaternion.AngleAxis(spin * .3f + kick * 95f,
                        Vector3.forward);
                    break;

                case MotionProfile.LaserRifle:
                    p1.z = wave * idleTranslation - recoilDistance * kick;
                    r1 = Quaternion.AngleAxis(wave * idleRotation + kick * 8f,
                        Vector3.forward);
                    r2 = Quaternion.AngleAxis(-waveQuarter * 5f - kick * 22f,
                        Vector3.right);
                    p2.y = -kick * .012f;
                    break;
            }

            ApplyPart(_primary, p1, r1, s1);
            ApplyPart(_secondary, p2, r2, s2);
            ApplyEmission(.55f + waveQuarter * .55f + kick * 1.8f);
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
