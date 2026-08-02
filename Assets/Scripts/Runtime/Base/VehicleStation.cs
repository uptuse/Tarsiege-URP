using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Vehicle spawn terminal. Interaction opens the vehicle menu; SpawnVehicle is
    /// called back by the UI with a VehicleDefinition asset name.
    /// </summary>
    public class VehicleStation : MonoBehaviour, IInteractable
    {
        public Team team = Team.Alpha;
        [Tooltip("Where vehicles appear (forge-wired). Falls back to in front of the station.")]
        public Transform spawnAnchor;

        Health _health;
        PoweredObject _powered;
        RepairableSwitch _switch;
        GameObject _liveVehicle;

        public bool IsPoweredNow => _powered == null || _powered.IsPowered;
        public bool IsFunctional => _switch == null || _switch.IsFunctional;
        bool Usable => IsPoweredNow && IsFunctional && (_health == null || _health.IsAlive);

        void Awake()
        {
            _health = GetComponent<Health>();
            _powered = GetComponent<PoweredObject>();
            _switch = GetComponent<RepairableSwitch>();
            if (_health != null && _health.team != Team.Neutral)
                team = _health.team;
        }

        // ---- IInteractable ----

        public string Prompt => "Vehicle Station (E)";

        public bool CanInteract(GameObject interactor)
        {
            if (!Usable || interactor == null) return false;
            var avatar = interactor.GetComponentInParent<PlayerAvatar>();
            return avatar != null && avatar.team == team;
        }

        public void Interact(GameObject interactor)
        {
            if (!Usable || interactor == null) return;
            var avatar = interactor.GetComponentInParent<PlayerAvatar>();
            if (avatar == null || avatar.team != team) return;
            if (UIRouter.Instance != null)
                UIRouter.Instance.OpenVehicleMenu(this, avatar);
        }

        /// <summary>
        /// Releases the station's claim on the vehicle it last summoned, without
        /// destroying it. Used by the match world reset: after a restart the station must
        /// be free to summon again, but the vehicle in the world is left for the reset to
        /// decide about — this component does not own that policy.
        /// </summary>
        public void ForgetLiveVehicle() => _liveVehicle = null;

        /// <summary>Spawns the requested vehicle, replacing this station's previous one.</summary>
        public void SpawnVehicle(string vehicleId)
        {
            if (string.IsNullOrEmpty(vehicleId) || !Usable) return;

            var def = Resources.Load<VehicleDefinition>(TarsiegePaths.VehicleDir + vehicleId);
            if (def == null)
            {
                Debug.LogWarning($"[VehicleStation] Unknown vehicle id '{vehicleId}'.");
                return;
            }

            var prefab = Resources.Load<GameObject>(TarsiegePaths.VehiclePrefabDir + def.prefabName);
            if (prefab == null)
            {
                Debug.LogWarning($"[VehicleStation] Missing vehicle prefab '{def.prefabName}'.");
                return;
            }

            if (_liveVehicle != null)
                Destroy(_liveVehicle);

            Vector3 pos;
            Quaternion rot;
            if (spawnAnchor != null)
            {
                pos = spawnAnchor.position;
                rot = spawnAnchor.rotation;
            }
            else
            {
                pos = transform.position + transform.up * 3f + transform.forward * 6f;
                rot = transform.rotation;
            }

            _liveVehicle = Instantiate(prefab, pos, rot);

            foreach (var h in _liveVehicle.GetComponentsInChildren<Health>())
                h.team = team;
            foreach (var t in _liveVehicle.GetComponentsInChildren<TargetableEntity>())
                t.team = team;

            GameEvents.Notify($"{def.displayName} ready");
        }
    }
}
