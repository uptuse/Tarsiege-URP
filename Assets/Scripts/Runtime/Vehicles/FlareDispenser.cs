using UnityEngine;

using Tarsiege.Simulation;
namespace Tarsiege
{
    /// <summary>
    /// Drops countermeasure flares behind the vehicle (H key while seated).
    /// Flare count/cooldown come from the VehicleDefinition on the VehicleRoot.
    /// The Flare prefab (Weapons scope) self-manages its lifetime.
    /// </summary>
    public class FlareDispenser : MonoBehaviour
    {        [SimField(SimFieldClass.SimConfig)] public int flares = 6;
        [SimField(SimFieldClass.SimConfig)] public float cooldown = 2f;
        [SimField(SimFieldClass.SimConfig)] public Transform dropPoint; // forge-set; fallback below the hull

        public int Remaining => flares;

        Rigidbody _rb;
        GameObject _flarePrefab;
        float _nextPopTime;

        void Awake()
        {
            _rb = GetComponentInParent<Rigidbody>();
            var root = GetComponentInParent<VehicleRoot>();
            if (root != null && root.def != null)
            {
                flares = root.def.flares;
                cooldown = root.def.flareCooldown;
            }
            _flarePrefab = Resources.Load<GameObject>(TarsiegePaths.FxPrefabDir + "Flare");
            if (_flarePrefab == null)
                Debug.LogWarning("[FlareDispenser] Missing flare prefab at Resources/"
                    + TarsiegePaths.FxPrefabDir + "Flare", this);
        }

        /// <summary>Attempts to drop one flare. Returns true if a flare was released.</summary>
        public bool Pop()
        {
            if (flares <= 0 || Time.time < _nextPopTime) return false;
            if (_flarePrefab == null) return false;

            Vector3 pos = dropPoint != null
                ? dropPoint.position
                : transform.position - Vector3.up * 1.5f;
            var go = ObjectPool.Rent(_flarePrefab, pos, Quaternion.identity);
            if (go == null) return false;

            // Inherit vehicle velocity so the flare trails the aircraft; the Flare
            // component handles its own fall/lifetime if it has no Rigidbody.
            var flareRb = go.GetComponent<Rigidbody>();
            if (flareRb != null)
            {
                flareRb.linearVelocity = (_rb != null ? _rb.linearVelocity : Vector3.zero)
                    + Vector3.down * 3f;
            }

            flares--;
            _nextPopTime = Time.time + cooldown;
            return true;
        }
    }
}
