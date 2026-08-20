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

        /// <summary>
        /// D-3 M4 `[C-D3-3]`: the tracked vehicle's <see cref="Health"/>, held so this
        /// station can be TOLD when its charge is removed instead of noticing afterwards.
        /// </summary>
        Health _liveVehicleHealth;

        /// <summary>
        /// F0051: what the tracked vehicle actually IS, captured from VehicleRoot.def
        /// when tracking starts. The respawn timer replaces like with like — a station
        /// that adopted a scene-baked Havoc respawns a Havoc, not defaultVehicleId.
        /// Null (unadopted/no VehicleRoot) falls back to defaultVehicleId as before.
        /// </summary>
        VehicleDefinition _liveVehicleDef;

        /// <summary>The definition the armed timer will respawn (latched at death).</summary>
        VehicleDefinition _respawnDef;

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
                if (ClaimedByAnotherStation(root.gameObject)) continue;
                float sqr = (root.transform.position - transform.position).sqrMagnitude;
                if (sqr < bestSqr) { bestSqr = sqr; best = root; }
            }
            if (best != null) TrackLiveVehicle(best.gameObject);
        }

        /// <summary>
        /// F0051 (the "adopts only one" half): two stations parked near the same vehicle
        /// used to BOTH adopt it and both arm respawn timers — duplicate spawns on one
        /// death. First claim wins; Start-order adoption sees earlier claims because
        /// TrackLiveVehicle sets _liveVehicle synchronously.
        /// </summary>
        bool ClaimedByAnotherStation(GameObject vehicle)
        {
            foreach (var station in FindObjectsByType<VehicleStation>())
                if (station != this && station._liveVehicle == vehicle) return true;
            return false;
        }

        /// <summary>
        /// D-3 M4 `[C-D3-3]` — THE STATION STOPS INFERRING DEATH FROM OBJECT DESTRUCTION.
        ///
        /// <para>Until M4 this component armed its timer on <c>_hadLiveVehicle &amp;&amp;
        /// _liveVehicle == null</c>: it depended on the Unity object ACTUALLY BEING DESTROYED
        /// inside <c>Health.ApplyDamage</c>, which is the line F17 deletes. It now subscribes
        /// to <see cref="Health.DespawnExecuted"/>, raised at the single removal site by the
        /// code that performs the removal — on the authority's committed-despawn path and on
        /// the ungoverned immediate path alike. That is what "no longer infers death from
        /// object destruction" costs; swapping one polled predicate for another would have
        /// been the same defect with a new predicate.</para>
        /// </summary>
        void TrackLiveVehicle(GameObject vehicle)
        {
            if (_liveVehicleHealth != null)
                _liveVehicleHealth.DespawnExecuted -= OnLiveVehicleDespawned;

            _liveVehicle = vehicle;
            _liveVehicleHealth = vehicle != null ? vehicle.GetComponent<Health>() : null;
            var root = vehicle != null ? vehicle.GetComponent<VehicleRoot>() : null;
            _liveVehicleDef = root != null ? root.def : null;

            if (_liveVehicleHealth != null)
                _liveVehicleHealth.DespawnExecuted += OnLiveVehicleDespawned;
        }

        void OnLiveVehicleDespawned(Health health)
        {
            // Ignore a notification for something this station no longer owns: SpawnVehicle
            // replaces its vehicle by destroying the old one, and that removal must not arm
            // a timer for a charge the station just replaced on purpose.
            if (health == null || !ReferenceEquals(health, _liveVehicleHealth)) return;

            health.DespawnExecuted -= OnLiveVehicleDespawned;
            _liveVehicle = null;
            _liveVehicleHealth = null;

            // F0051: latch WHAT died so the timer replaces like with like; a vehicle
            // with no def falls back to defaultVehicleId (the pre-fix behaviour).
            _respawnDef = _liveVehicleDef;
            _liveVehicleDef = null;

            if (_respawnDef != null || !string.IsNullOrEmpty(defaultVehicleId))
                _respawnTicksLeft = Mathf.Max(1, Mathf.RoundToInt(respawnSeconds * TickRate));
        }

        void OnDestroy()
        {
            if (_liveVehicleHealth != null)
                _liveVehicleHealth.DespawnExecuted -= OnLiveVehicleDespawned;
        }

        void FixedUpdate()
        {
            if (_respawnTicksLeft <= 0) return;
            _respawnTicksLeft--;
            if (_respawnTicksLeft != 0) return;

            // Respawn fires only while the station is powered + functional; an unusable
            // station re-queues a short retry until it is repaired.
            if (!Usable) { _respawnTicksLeft = Mathf.RoundToInt(TickRate); return; } // retry in ~1 s
            if (_respawnDef != null) SpawnVehicle(_respawnDef);
            else SpawnVehicle(defaultVehicleId);
            _respawnDef = null;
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
            TrackLiveVehicle(null);
            _respawnTicksLeft = -1;
            _respawnDef = null;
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
            {
                // Stop listening BEFORE the removal: this is the station replacing its own
                // charge on purpose, not the charge dying, and a notification from it must
                // not arm a respawn timer for the vehicle being replaced.
                GameObject previous = _liveVehicle;
                TrackLiveVehicle(null);
                Destroy(previous);
            }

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

            GameObject spawned = Instantiate(prefab, pos, rot);
            _respawnTicksLeft = -1;

            foreach (var h in spawned.GetComponentsInChildren<Health>())
                h.team = team;
            foreach (var t in spawned.GetComponentsInChildren<TargetableEntity>())
                t.team = team;

            // D-3 M4 `[C-D3-3]` — THE REGISTRATION DOOR, and the reason it is called before
            // the station starts tracking. An Instantiate'd vehicle used to enter no service
            // at all: no entity id, no collider identity, invisible to the death→commit→
            // despawn discipline, and one splash sweep away from a latched
            // SimWorldQueryException. The door gives it a simulation-spawned id (bit 50) and
            // registers its colliders, so the SIMULATION governs it. When there is no
            // session to register into the door returns default and the vehicle keeps the
            // pre-M4 ungoverned lifetime — the station's timer still arms, because
            // DespawnExecuted is raised on both removal branches.
            if (SimulationHostBootstrap.Instance != null)
                SimulationHostBootstrap.Instance.RegisterRuntimeSpawnedEntity(
                    spawned, gameObject);

            // Tracked LAST, after teams and identity are set: the subscription is what this
            // station's respawn depends on, and it must attach to a finished object.
            TrackLiveVehicle(spawned);

            GameEvents.Notify($"{def.displayName} ready");
        }
    }
}
