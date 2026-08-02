using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Puts the world back to its match-start condition.
    ///
    /// <see cref="MatchDirector.StartMatch"/> used to reset the <see cref="MatchCore"/>,
    /// return the flags and re-sync power, and stop there. Everything the previous match
    /// had physically done to the map survived: gutted generators stayed gutted, dead
    /// turrets stayed dead, the base alarm stayed latched, deployables stayed planted, and
    /// the player stayed wherever they had died. Match two began in match one's rubble.
    ///
    /// <see cref="MatchCore.NotifyCaptured"/> already notes that "nothing here heals the
    /// raided base" — that is deliberate and correct: the core is pure rules and owns no
    /// scene. Healing the base is a world concern, so it lives here rather than there.
    ///
    /// <b>What this deliberately is not.</b> It is not an entity lifecycle service. §C6
    /// centralizes spawn/despawn and §C5 makes despawn a committed effect, but both are
    /// Phase A2/C work, and Phase C explicitly sequences the lifecycle path *before*
    /// migrating death behaviour. So this restores what can be restored in place and
    /// removes what is unambiguously transient, and does not attempt to resurrect anything
    /// that <c>Health.destroyOnDeath</c> already destroyed. That limitation is real and
    /// stated in <see cref="Report"/> rather than hidden — see <see cref="Report.Missing"/>.
    ///
    /// Restoration works because the permanent base objects are all authored with
    /// <c>destroyOnDeath = false</c> (the disabled-repairable pattern), so a full
    /// <see cref="Health.Repair"/> raises <c>Revived</c> and the existing
    /// <see cref="Generator"/> / <see cref="RepairableSwitch"/> handlers do the rest —
    /// power comes back, turrets re-enable, the darkening tint lifts. No new restore path
    /// is invented, which is why this cannot drift out of sync with ordinary repair.
    /// </summary>
    public static class MatchWorldReset
    {
        /// <summary>What the reset actually did. Returned rather than logged so tests can
        /// assert on it and §C13-style diagnostics have something machine-readable.</summary>
        public readonly struct Report
        {
            public readonly int BaseObjectsRestored;
            public readonly int DeployablesCleared;
            public readonly int VehiclesRestored;
            public readonly int DummiesRestored;
            public readonly bool PlayerRespawned;

            /// <summary>
            /// Objects that were destroyed outright by a previous match and therefore could
            /// not be restored. Non-zero means the map is genuinely poorer than it was at
            /// match one's start, and fixing that needs the §C6 entity lifecycle service.
            /// </summary>
            public readonly int Missing;

            public Report(int baseObjects, int deployables, int vehicles, int dummies,
                bool playerRespawned, int missing)
            {
                BaseObjectsRestored = baseObjects;
                DeployablesCleared = deployables;
                VehiclesRestored = vehicles;
                DummiesRestored = dummies;
                PlayerRespawned = playerRespawned;
                Missing = missing;
            }

            public override string ToString() =>
                $"bases:{BaseObjectsRestored} deployables:-{DeployablesCleared} " +
                $"vehicles:{VehiclesRestored} dummies:{DummiesRestored} " +
                $"player:{(PlayerRespawned ? "respawned" : "unchanged")} missing:{Missing}";
        }

        // Snapshot buffer. Iterating the live registry would be a mutation-during-iteration
        // bug the moment a deployable is destroyed: Health.OnDisable unregisters itself.
        static readonly List<Health> Buffer = new List<Health>(64);

        static System.Action<GameObject> _despawn;

        /// <summary>
        /// How this removes an object from the world.
        ///
        /// A seam rather than a bare <c>Object.Destroy</c> call for two reasons that point
        /// the same way. §C6 centralizes entity lifecycle and forbids gameplay from calling
        /// <c>Destroy</c> directly, and §C5 makes despawn a committed effect — so when the
        /// lifecycle service arrives, this is the single line that changes rather than a
        /// call site buried in a switch. Until then it also lets EditMode fixtures
        /// substitute <c>DestroyImmediate</c>, since <c>Destroy</c> is play-mode only.
        /// </summary>
        public static System.Action<GameObject> Despawn
        {
            get
            {
                if (_despawn == null) _despawn = DefaultDespawn;
                return _despawn;
            }
            set => _despawn = value;
        }

        static void DefaultDespawn(GameObject go) => Object.Destroy(go);

        /// <summary>
        /// Domain reload is disabled, so the buffer would hold the previous session's
        /// Health components until the next reset overwrote it. Harmless in practice — Run
        /// clears before filling — but leaving scene references parked in a static across
        /// sessions is the exact pattern StaticResetTests exists to forbid, and carving out
        /// an exception for "harmless" ones is how the rule stops being enforceable.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Buffer.Clear();
            _despawn = null; // back to the default; a fixture's override must not survive
        }

        /// <summary>
        /// Restores the world. Authority-gated by the caller —
        /// <see cref="MatchDirector"/> is the only thing permitted to run this, for the
        /// same reason it is the only thing permitted to change match state (§C11).
        /// </summary>
        /// <param name="matchSeed">
        /// Seeds the new spawn epoch (§C7). Two restarts with the same seed produce the
        /// same spawn sequence, which is what makes a restarted match replayable.
        /// </param>
        public static Report Run(ulong matchSeed)
        {
            int bases = 0, deployables = 0, vehicles = 0, dummies = 0, missing = 0;

            Buffer.Clear();
            Buffer.AddRange(RegistryOf<Health>.Items);

            // One mute for the whole sweep (§C5): every repair below would otherwise
            // announce itself, turning "restart" into a wall of "back online" lines.
            using (GameEvents.SuppressNotifications())
            {
                for (int i = 0; i < Buffer.Count; i++)
                {
                    Health h = Buffer[i];
                    if (h == null) { missing++; continue; }

                    switch (h.category)
                    {
                        case HealthCategory.Player:
                            // Owned by the spawn handler below — restoring health here would
                            // leave a live corpse standing where the player died.
                            break;

                        case HealthCategory.Deployable:
                            // Player-placed and unambiguously transient: mines, satchels,
                            // deployed turrets and stations. Clearing them is the whole point
                            // — a restart should not begin inside the last match's minefield.
                            Despawn(h.gameObject);
                            deployables++;
                            break;

                        case HealthCategory.BaseObject:
                            if (RestoreFull(h)) bases++;
                            break;

                        case HealthCategory.Vehicle:
                            if (RestoreFull(h)) vehicles++;
                            break;

                        case HealthCategory.Dummy:
                            if (RestoreFull(h)) dummies++;
                            break;
                    }
                }

                ClearStationVehicles();
                ResetAlarm();
            }

            // A fresh spawn epoch, so request ordinals restart with the match (§C7).
            SpawnAllocator.Reset(matchSeed);

            bool respawned = RespawnPlayer();
            return new Report(bases, deployables, vehicles, dummies, respawned, missing);
        }

        // ------------------------------------------------------------------ internals

        /// <summary>
        /// Heals to full through <see cref="Health.Repair"/> rather than
        /// <see cref="Health.SetHealth"/>, because only Repair raises <c>Revived</c> — and
        /// <c>Revived</c> is what re-enables a dead turret, re-powers the force field and
        /// lifts the destroyed tint. SetHealth would restore the number and leave the
        /// object visually and functionally dead.
        /// </summary>
        static bool RestoreFull(Health health)
        {
            if (health == null) return false;
            if (health.Current >= health.maxHealth) return true; // already whole
            health.Repair(health.maxHealth);
            return true;
        }

        /// <summary>
        /// Drops each station's reference to the vehicle it summoned. The vehicles
        /// themselves are healed rather than removed above: the scene ships with authored
        /// vehicles, and telling those apart from station-summoned ones needs the stable
        /// spawn provenance that §C6's lifecycle service will carry. Healing both is the
        /// non-destructive reading of that ambiguity.
        /// </summary>
        static void ClearStationVehicles()
        {
            var stations = Object.FindObjectsByType<VehicleStation>(FindObjectsInactive.Include);
            for (int i = 0; i < stations.Length; i++)
                if (stations[i] != null) stations[i].ForgetLiveVehicle();
        }

        static void ResetAlarm()
        {
            var alarm = BaseAlarmSystem.Instance;
            if (alarm == null) return;

            // Silence rather than SetLatched(false): unlatching only stops the alarm being
            // *held* up, and then extends its timer by a full duration. Escalation is
            // cleared separately because it is conceded captures, not alarm state — and
            // MatchDirector re-applies it from the restarted core immediately after.
            alarm.Silence();
            alarm.SetEscalation(0);
        }

        static bool RespawnPlayer()
        {
            if (MatchAuthority.IsNetworked) return false; // the server owns spawning (§C11)
            var handler = GameBootstrap.Instance != null ? GameBootstrap.Instance.SpawnHandler : null;
            if (handler == null) return false;
            handler.RespawnLocalPlayer();
            return true;
        }
    }
}
