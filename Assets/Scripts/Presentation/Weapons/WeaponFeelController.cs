using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Reads the authored (and previously orphaned) WeaponPresentationProfile assets
    /// and turns them into feel: a Cinemachine impulse per shot, a spring-damped
    /// viewmodel-style camera pushback, and a small directional kick when the local
    /// player takes damage. Lives on the CameraRig (PrefabForge) so it dies with the
    /// avatar and never needs scene wiring.
    ///
    /// LateUpdate, pinned after CameraDirector (-90) and before CinemachineBrain (0):
    /// the recoil pushback moves the FPS vcam's local position, and an unpinned
    /// LateUpdate is unordered against the brain, so the kick could land a frame late.
    /// </summary>
    [DefaultExecutionOrder(-80)]
    public class WeaponFeelController : MonoBehaviour
    {
        public CinemachineCamera fpsCamera;
        public float defaultImpulse = 0.10f;
        public float defaultRecoil = 0.05f;

        WeaponController _weapons;
        Health _health;
        CinemachineImpulseSource _impulse;
        readonly Dictionary<string, WeaponPresentationProfile> _profiles =
            new Dictionary<string, WeaponPresentationProfile>(8);
        float _recoil;
        float _recoilVel;

        void Awake()
        {
            _impulse = GetComponent<CinemachineImpulseSource>();
            if (_impulse == null)
                _impulse = gameObject.AddComponent<CinemachineImpulseSource>();
            _weapons = GetComponentInParent<WeaponController>();
            _health = GetComponentInParent<Health>();
            if (fpsCamera == null) fpsCamera = GetComponentInChildren<CinemachineCamera>();
        }

        void OnEnable()
        {
            if (_weapons != null) _weapons.Fired += OnFired;
            if (_health != null) _health.Damaged += OnDamaged;
        }

        void OnDisable()
        {
            if (_weapons != null) _weapons.Fired -= OnFired;
            if (_health != null) _health.Damaged -= OnDamaged;
        }

        WeaponPresentationProfile ProfileFor(WeaponDefinition def)
        {
            if (def == null) return null;
            if (_profiles.TryGetValue(def.name, out var cached)) return cached;
            var p = Resources.Load<WeaponPresentationProfile>(
                "Data/Presentation/WeaponPresentation_" + def.name);
            _profiles[def.name] = p;   // cache misses too — Resources.Load is not free
            return p;
        }

        void OnFired(WeaponDefinition def)
        {
            var p = ProfileFor(def);
            float impulse = p != null ? p.cameraImpulse : defaultImpulse;
            float recoil = p != null ? p.viewmodelRecoil : defaultRecoil;

            // Fixed pattern rather than random jitter: back along the aim with a
            // touch of lift. Impulse listeners add their own decorrelation.
            Vector3 dir = -transform.forward + Vector3.up * 0.35f;
            _impulse.GenerateImpulseWithVelocity(dir * impulse);
            _recoilVel += recoil * 6f;
        }

        void OnDamaged(DamageInfo info)
        {
            Vector3 dir = transform.position - info.hitPoint;
            dir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.up;
            float mag = Mathf.Clamp(info.amount * 0.004f, 0.04f, 0.28f);
            _impulse.GenerateImpulseWithVelocity(dir * mag);
        }

        void LateUpdate()
        {
            _recoil = MathsUtil.SpringDamp(_recoil, 0f, ref _recoilVel, 6f, 0.55f,
                Time.deltaTime);
            if (fpsCamera != null)
                fpsCamera.transform.localPosition = new Vector3(0f, 0f, -_recoil);
        }
    }
}
