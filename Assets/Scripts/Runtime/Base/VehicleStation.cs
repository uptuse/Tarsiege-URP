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

        [Tooltip("Vehicle auto-respawned after this station's live vehicle dies. " +
                 "Empty = auto-respawn disabled.")]
        public string defaultVehicleId = "Shrike";
        [Tooltip("Delay between the live vehicle dying and the replacement spawning.")]
        public float respawnSeconds = 30f;
        [Tooltip("At start the station adopts the nearest same-team scene vehicle within " +
                 "this radius, so scene-baked pads get respawns too. 0 = no adoption.")]
        public float adoptRadius = 60f;

        // Timer counts fixed-step ticks rather than reading wall-clock time (§C9 SIM001:
        // take dt from the tick). The project sim runs a 60 Hz fixed step.
        const float TickRate = 60f;

        Health _health;
        PoweredObject _powered;
        RepairableSwitch _switch;
        GameObject _liveVehicle;
        bool _hadLiveVehicle;      // arms the respawn timer on the live→dead transition
        int _respawnTicksLeft = -1; // -1 idle; >0 counting down to a respawn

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

        void Start()
        {
            AdoptNearestSceneVehicle();
        }

        /// <summary>
        /// Playtest F-series: destroyed vehicles never returned because nothing owned
        /// their lifecycle offline. The station adopts the nearest parked same-team
        /// vehicle so a scene-baked Shrike dying arms the same respawn timer as a
        /// station-summoned one.
        /// </summary>
        void AdoptNearestSceneVehicle()
        {
            if (_liveVehicle != null || adoptRadius <= 0f) return;
            VehicleRoot best = null;
            float bestSqr = adoptRadius * adoptRadius;
            foreach (var root in FindObjectsByType<VehicleRoot>())
            {
                var h = root.GetComponent<Health>();
                if (h == null || !h.IsAlive || h.team != team) continue;
                float sqr = (root.transform.position - transform.position).sqrMagnitude;
                if (sqr < bestSqr) { bestSqr = sqr; best = root; }
            }
            if (best != null)
            {
                _liveVehicle = best.gameObject;
                _hadLiveVehicle = true;
            }
        }

        void FixedUpdate()
        {
            // Live→dead transition: arm the respawn timer.
            if (_hadLiveVehicle && _liveVehicle == null)
            {
                _hadLiveVehicle = false;
                if (!string.IsNullOrEmpty(defaultVehicleId))
                    _respawnTicksLeft = Mathf.Max(1, Mathf.RoundToInt(respawnSeconds * TickRate));
            }

            if (_respawnTicksLeft <= 0) return;
            _respawnTicksLeft--;
            if (_respawnTicksLeft != 0) return;

            // Respawn fires only while the station is powered + functional; an unusable
            // station re-queues a short retry until it is repaired.
            if (Usable) SpawnVehicle(defaultVehicleId);
            else _respawnTicksLeft = Mathf.RoundToInt(TickRate); // retry in ~1 s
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
        public void ForgetLiveVehicle()
        {
            _liveVehicle = null;
            _hadLiveVehicle = false;
            _respawnTicksLeft = -1;
            // The reset restores scene vehicles before stations are told to forget, so
            // re-adopting here keeps the respawn watch alive across match restarts.
            AdoptNearestSceneVehicle();
        }

        /// <summary>
        /// Spawns the requested vehicle by id, replacing this station's previous one.
        /// The id is matched against the def asset name AND VehicleDefinition.vehicleId,
        /// case-insensitively: ShipVisualForge historically emitted lowercase vehicleIds
        /// ("r35", "sparrow") for assets named "R35"/"Sparrow", and the exact
        /// Resources.Load path lookup silently failed for them (playtest: station could
        /// not spawn R35/Sparrow while Shrike/Havoc worked).
        /// </summary>
        public void SpawnVehicle(string vehicleId)
        {
            if (string.IsNullOrEmpty(vehicleId))
            {
                Debug.LogWarning("[VehicleStation] SpawnVehicle called with an empty vehicle id.");
                return;
            }

            var def = Resources.Load<VehicleDefinition>(TarsiegePaths.VehicleDir + vehicleId);
            if (def == null)
            {
                // Fallback: scan every definition for a case-insensitive id/name match.
                foreach (var candidate in Resources.LoadAll<VehicleDefinition>(
                             TarsiegePaths.VehicleDir.TrimEnd('/')))
                {
                    if (string.Equals(candidate.vehicleId, vehicleId, System.StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(candidate.name, vehicleId, System.StringComparison.OrdinalIgnoreCase))
                    {
                        def = candidate;
                        break;
                    }
                }
            }
            if (def == null)
            {
                Debug.LogWarning($"[VehicleStation] Unknown vehicle id '{vehicleId}'.");
                return;
            }

            SpawnVehicle(def);
        }

        /// <summary>Spawns the given vehicle, replacing this station's previous one.</summary>
        public void SpawnVehicle(VehicleDefinition def)
        {
            if (def == null)
            {
                Debug.LogWarning("[VehicleStation] SpawnVehicle called with a null definition.");
                return;
            }
            if (!Usable)
            {
                Debug.LogWarning($"[VehicleStation] '{name}' cannot spawn '{def.name}': station unusable " +
                                 $"(powered:{IsPoweredNow} functional:{IsFunctional} " +
                                 $"alive:{_health == null || _health.IsAlive}).");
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
            _hadLiveVehicle = true;
            _respawnTicksLeft = -1;

            foreach (var h in _liveVehicle.GetComponentsInChildren<Health>())
                h.team = team;
            foreach (var t in _liveVehicle.GetComponentsInChildren<TargetableEntity>())
                t.team = team;

            GameEvents.Notify($"{def.displayName} ready");
        }
    }
}
