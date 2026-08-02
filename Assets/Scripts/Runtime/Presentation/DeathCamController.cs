using Unity.Cinemachine;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// The death beat's camera: a scene-root vcam (priority 40, above vehicle 30 /
    /// chase 25 / fps 20) that cranes up from the death point looking toward the
    /// killer while the corpse freeze runs, then yields the moment the fresh avatar
    /// spawns. A scene root on purpose — the rig's own cameras are destroyed with the
    /// corpse mid-beat, which is exactly why this cannot live there. Subscribes to
    /// GameEvents rather than RespawnManager so it adds zero coupling to the spawn
    /// path.
    /// </summary>
    public class DeathCamController : MonoBehaviour
    {
        public float height = 6f;
        public float back = 7f;
        public float riseSpeed = 0.8f;

        CinemachineCamera _cam;
        Transform _killer;
        Vector3 _focusFallback;
        bool _active;

        void Awake()
        {
            _cam = GetComponent<CinemachineCamera>();
            if (_cam == null) _cam = gameObject.AddComponent<CinemachineCamera>();
            _cam.Priority = 0;
        }

        void OnEnable()
        {
            GameEvents.ObjectDestroyed += OnObjectDestroyed;
            GameEvents.PlayerSpawned += OnPlayerSpawned;
        }

        void OnDisable()
        {
            GameEvents.ObjectDestroyed -= OnObjectDestroyed;
            GameEvents.PlayerSpawned -= OnPlayerSpawned;
            Deactivate();
        }

        void OnObjectDestroyed(Health victim, DamageInfo info)
        {
            var local = LocalPlayerContext.Avatar;
            if (local == null || victim == null) return;
            if (victim.GetComponentInParent<PlayerAvatar>() != local) return;

            Vector3 deathPos = victim.transform.position;
            _killer = !info.selfInflicted && info.source != null
                ? info.source.transform : null;
            Vector3 killerDir = _killer != null
                ? MathsUtil.Horizontal(_killer.position - deathPos).normalized
                : MathsUtil.Horizontal(victim.transform.forward).normalized;
            if (killerDir.sqrMagnitude < 0.01f) killerDir = Vector3.forward;

            _focusFallback = deathPos + killerDir * 20f + Vector3.up * 2f;
            transform.position = deathPos + Vector3.up * height - killerDir * back;
            transform.rotation = Quaternion.LookRotation(
                (CurrentFocus() - transform.position).normalized);

            _cam.Priority = 40;
            _active = true;
        }

        void OnPlayerSpawned(GameObject player) => Deactivate();

        void Deactivate()
        {
            _active = false;
            _killer = null;
            if (_cam != null) _cam.Priority = 0;
        }

        Vector3 CurrentFocus() => _killer != null ? _killer.position : _focusFallback;

        void LateUpdate()
        {
            if (!_active) return;
            transform.position += Vector3.up * (riseSpeed * Time.unscaledDeltaTime);
            var look = Quaternion.LookRotation(
                (CurrentFocus() - transform.position).normalized);
            transform.rotation = Quaternion.Slerp(transform.rotation, look,
                1f - Mathf.Exp(-4f * Time.unscaledDeltaTime));
        }
    }
}
