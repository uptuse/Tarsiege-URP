using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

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
    /// removes what is unambiguously transient. The one carve-out from "no resurrection
    /// of <c>destroyOnDeath</c> objects" is scene-authored vehicles, which are snapshotted
    /// at scene load and re-instantiated from their prefab (they cannot be healed in place
    /// and a match without vehicles is a poorer match). Anything else destroyed outright
    /// stays destroyed — stated in <see cref="Report"/>, see <see cref="Report.Missing"/>.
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
            /// Participants the reset actually put back on a spawn point. Offline, the single
            /// local avatar plus every LIVING offline bot; in a session, however many the
            /// authority repositioned through <see cref="IAuthoritativeMatchRespawn"/>.
            ///
            /// <para>A count rather than a second bool, because in a session the interesting
            /// failure is a PARTIAL one — sixteen players in the roster and three moved says
            /// something a "true" cannot. Offline it says the same thing about the bot roster:
            /// "1" where seven bots are on the field is the defect this count exists to make
            /// visible, not a success.</para>
            /// </summary>
            public readonly int ParticipantsRepositioned;

            /// <summary>
            /// Objects that were destroyed outright by a previous match and therefore could
            /// not be restored. Non-zero means the map is genuinely poorer than it was at
            /// match one's start, and fixing that needs the §C6 entity lifecycle service.
            /// </summary>
            public readonly int Missing;

            public Report(int baseObjects, int deployables, int vehicles, int dummies,
                bool playerRespawned, int participantsRepositioned, int missing)
            {
                BaseObjectsRestored = baseObjects;
                DeployablesCleared = deployables;
                VehiclesRestored = vehicles;
                DummiesRestored = dummies;
                PlayerRespawned = playerRespawned;
                ParticipantsRepositioned = participantsRepositioned;
                Missing = missing;
            }

            public override string ToString() =>
                $"bases:{BaseObjectsRestored} deployables:-{DeployablesCleared} " +
                $"vehicles:{VehiclesRestored} dummies:{DummiesRestored} " +
                $"player:{(PlayerRespawned ? "respawned" : "unchanged")} " +
                $"repositioned:{ParticipantsRepositioned} missing:{Missing}";
        }

        // Snapshot buffer. Iterating the live registry would be a mutation-during-iteration
        // bug the moment a deployable is destroyed: Health.OnDisable unregisters itself.
        static readonly List<Health> Buffer = new List<Health>(64);

        /// <summary>
        /// The same snapshot discipline, one type up, for the offline bot reposition. Cleared
        /// on both sides of its walk and in <see cref="ResetStatics"/>, because a static
        /// holding scene references across a session is what StaticResetTests forbids.
        /// </summary>
        static readonly List<PlayerAvatar> AvatarBuffer = new List<PlayerAvatar>(64);

        /// <summary>
        /// Scene-authored vehicles, snapshotted at scene load — BEFORE stations, patrol
        /// events or supply drops instantiate anything. Vehicles die with
        /// <c>destroyOnDeath = true</c>, so unlike base objects they cannot be healed in
        /// place; the reset re-instantiates any snapshot whose instance is gone
        /// (playtest: "vehicles never respawn — world reset misses them").
        /// </summary>
        sealed class SceneVehicle
        {
            public GameObject Live;
            public string PrefabName;
            public Vector3 Position;
            public Quaternion Rotation;
            public Team Team;
            public string DisplayName;
        }

        static readonly List<SceneVehicle> SceneVehicles = new List<SceneVehicle>(8);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void HookSceneCapture()
        {
            // Idempotent across sessions (domain reload may be disabled).
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            CaptureSceneVehicles();
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single) CaptureSceneVehicles();
        }

        /// <summary>
        /// Re-snapshots the scene-authored vehicles. Driven by scene load in a real
        /// session; public for the same reason <see cref="Despawn"/> is settable — a test
        /// stages its vehicles *after* the scene is already up, so without a way to
        /// re-capture, the snapshot the reset restores from would always be empty.
        /// </summary>
        public static void CaptureSceneVehicles()
        {
            SceneVehicles.Clear();
            foreach (var root in Object.FindObjectsByType<VehicleRoot>())
            {
                if (root == null || root.def == null ||
                    string.IsNullOrEmpty(root.def.prefabName)) continue;
                var health = root.GetComponent<Health>();
                SceneVehicles.Add(new SceneVehicle
                {
                    Live = root.gameObject,
                    PrefabName = root.def.prefabName,
                    Position = root.transform.position,
                    Rotation = root.transform.rotation,
                    Team = health != null ? health.team : Team.Neutral,
                    DisplayName = health != null ? health.displayName : null,
                });
            }
        }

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
            AvatarBuffer.Clear();
            SceneVehicles.Clear(); // repopulated by HookSceneCapture after scene load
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

                RestoreDestroyedSceneVehicles(ref vehicles, ref missing);
                ClearStationVehicles();
                ResetAlarm();
            }

            // A fresh spawn epoch, so request ordinals restart with the match (§C7).
            SpawnAllocator.Reset(matchSeed);

            // LAST, and AFTER the epoch reset above: every placement below draws from the new
            // spawn epoch, so a restart's spawn sequence is the one `matchSeed` names.
            bool respawned = RespawnParticipants(matchSeed, out int repositioned);
            return new Report(
                bases, deployables, vehicles, dummies, respawned, repositioned, missing);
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
        /// Re-instantiates scene-authored vehicles that a previous match destroyed
        /// outright (<c>destroyOnDeath = true</c> means they cannot be Repair()ed like
        /// base objects). Station-summoned and event-spawned vehicles are deliberately
        /// NOT in the snapshot — stations own their own respawn timers, and patrol
        /// Shrikes are transient by design.
        /// </summary>
        static void RestoreDestroyedSceneVehicles(ref int vehicles, ref int missing)
        {
            // A station may have respawned its default vehicle onto the same pad mid-match;
            // re-instantiating the scene vehicle inside it would detonate both on contact.
            var live = Object.FindObjectsByType<VehicleRoot>();

            for (int i = 0; i < SceneVehicles.Count; i++)
            {
                SceneVehicle sv = SceneVehicles[i];
                if (sv.Live != null) continue; // still alive: healed by the sweep above
                if (AnyVehicleNear(live, sv.Position, 6f)) continue; // pad already occupied

                var prefab = Resources.Load<GameObject>(
                    TarsiegePaths.VehiclePrefabDir + sv.PrefabName);
                if (prefab == null)
                {
                    missing++;
                    Debug.LogWarning("[MatchWorldReset] Cannot restore scene vehicle: " +
                        $"missing prefab '{sv.PrefabName}'.");
                    continue;
                }

                // ObjectPool.Rent rather than a bare Instantiate: §C9 SIM003 keeps direct
                // lifetime calls out of simulation code, and the pool is the closest thing
                // to a spawn service until §C6 lands. Vehicles are never Returned, so this
                // is a plain instantiation with a pool tag.
                GameObject go = ObjectPool.Rent(prefab, sv.Position, sv.Rotation);
                if (go == null) { missing++; continue; }
                foreach (var h in go.GetComponentsInChildren<Health>())
                    h.team = sv.Team;
                foreach (var t in go.GetComponentsInChildren<TargetableEntity>())
                    t.team = sv.Team;
                var rootHealth = go.GetComponent<Health>();
                if (rootHealth != null && !string.IsNullOrEmpty(sv.DisplayName))
                    rootHealth.displayName = sv.DisplayName;

                // D-3 M4 `[C-D3-3]`: the same registration door VehicleStation uses. This
                // site had the identical unregistered-object problem — a restored scene
                // vehicle held no entity id and no collider identity — and routing both
                // through one door is what keeps "runtime-spawned bodies are governed" a
                // property of the session rather than of whoever remembered to call it.
                // A restoration is a NEW spawn, not a revive, so it takes a fresh
                // simulation-spawned id rather than re-deriving the dead one's.
                if (SimulationHostBootstrap.Instance != null)
                    SimulationHostBootstrap.Instance.RegisterRuntimeSpawnedEntity(go, null);

                sv.Live = go;
                vehicles++;
            }
        }

        static bool AnyVehicleNear(VehicleRoot[] live, Vector3 position, float radius)
        {
            float sqr = radius * radius;
            for (int i = 0; i < live.Length; i++)
                if (live[i] != null &&
                    (live[i].transform.position - position).sqrMagnitude < sqr)
                    return true;
            return false;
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

        /// <summary>
        /// Puts the bodies back. THE HALF THAT USED TO BE MISSING IN A SESSION.
        ///
        /// <para>This method used to be <c>RespawnPlayer</c> and its whole networked branch
        /// was <c>if (MatchAuthority.IsNetworked) return false; // the server owns spawning</c>.
        /// That refusal was §C11-correct and it was also the end of the story: nothing on the
        /// server side was listening, so a restarted session healed the map, cleared the
        /// deployables, reseeded the epoch — and left every player standing exactly where the
        /// horn caught them. Match two started with a defender in the enemy flag room.</para>
        ///
        /// <para><b>The refusal stays; what changes is that there is now somebody to ask.</b>
        /// This still does not move a networked body. It states the request and the authority
        /// performs it (<see cref="IAuthoritativeMatchRespawn"/>), which is the same shape
        /// <c>MatchDirector</c> uses for every other authoritative act: flags and stands ask,
        /// the authority decides.</para>
        ///
        /// <para><b>The two arms are exclusive, so nothing can be repositioned twice.</b>
        /// Offline, no seam is installed and the local spawn handler owns the one avatar. In a
        /// session — including a listen host, whose own avatar is a networked object like
        /// everyone else's — <c>RespawnManager</c> refuses outright
        /// (<c>RespawnLocalPlayer</c> returns on <c>IsNetworked</c>), so the seam is the only
        /// path that can run.</para>
        ///
        /// <para><b>THE OFFLINE ARM HAS A SECOND HALF, and it used to be missing.</b> The local
        /// spawn handler owns exactly ONE avatar — the human's. Offline bots are owned by
        /// <see cref="OfflineBotDirector"/>, which learns nothing about a match restart: a bot
        /// that died before the horn comes back on its own respawn timer, but a bot still
        /// STANDING when the horn blew simply keeps standing, mid-field, wherever match one
        /// left it. So the offline defect was the exact one the networked seam was built to
        /// fix, one assembly lower down and with nobody to ask. Nobody is asked here either:
        /// offline there is no authority boundary to cross, both types live in
        /// <c>Tarsiege.Runtime</c>, and inventing a seam that only one composition would ever
        /// install would be ceremony rather than a boundary.</para>
        /// </summary>
        static bool RespawnParticipants(ulong matchSeed, out int repositioned)
        {
            repositioned = 0;

            if (MatchAuthority.IsNetworked)
            {
                // A refusal — no session, not the server, no implementation installed —
                // leaves the count at zero rather than falling back to the local handler.
                // Falling back would instantiate an unowned local avatar on a dedicated
                // server, which is worse than not moving anybody.
                if (!AuthoritativeMatchRespawn.TryRespawnAll(
                        matchSeed,
                        AuthoritativeMatchRespawn.MatchStartReason,
                        out MatchRespawnReceipt receipt))
                    return false;

                repositioned = receipt.Repositioned;
                return receipt.Repositioned > 0;
            }

            // The human FIRST, and the order is load-bearing: SpawnAllocator hands out
            // markers without replacement and reserves what it hands out, so whoever asks
            // first gets the better pick. The person at the keyboard is that whoever, and
            // this is also the pre-existing behaviour — a bot must not be able to push the
            // player onto a worse spawn than they had before this method grew a second half.
            var handler = GameBootstrap.Instance != null ? GameBootstrap.Instance.SpawnHandler : null;
            if (handler != null)
            {
                handler.RespawnLocalPlayer();
                repositioned = 1;
            }

            // …and NOT gated on that handler. A composition with no spawn handler at all (a
            // tool, a fixture, a headless bot soak) still has bots on the field, and refusing
            // to move them because nobody was there to move the human would be the same
            // silent skip in a new place.
            repositioned += RepositionLivingOfflineBots();

            // Symmetric with the networked arm above, which reports "somebody was put back"
            // rather than "the local player specifically was" — the field is read as a
            // did-anything-happen flag by §C13 diagnostics, and the count carries the detail.
            return repositioned > 0;
        }

        /// <summary>
        /// Puts every LIVING offline bot back on a spawn point, drawing from the epoch
        /// <see cref="Run"/> has just seeded.
        ///
        /// <para><b>Living only.</b> A dead bot is mid-timer inside
        /// <see cref="OfflineBotDirector"/> — its motor and <c>CharacterController</c> are
        /// switched off to freeze the corpse for the kill to read, and the director re-enables
        /// them when the timer fires. Moving that corpse here would put a frozen body on a
        /// spawn point and then let the director move it again seconds later; leaving it alone
        /// costs nothing, because the timer's own respawn already draws from this same epoch.</para>
        ///
        /// <para><b>Identified by <see cref="AiControlled"/>, not by asking the director.</b>
        /// That marker is added by the same pass that strips the human organs off a bot rig, it
        /// is exactly the "this avatar is not a person" question being asked, and reading it off
        /// the avatar keeps this free of the director's private roster — which does not exist in
        /// every offline composition that has bots in it (the gun-feel harness, a fixture). The
        /// local avatar is skipped explicitly as well as implicitly: the human's rig carries no
        /// marker, and a belt-and-braces check is cheaper than the bug where it one day does.</para>
        ///
        /// <para><b>Deliberately NOT healed or re-armed.</b> A restart tops up every damaged
        /// base object, vehicle and dummy in the sweep above, so a living bot arriving at match
        /// two on five hit points is a real inconsistency — and fixing it HERE would be a second,
        /// partial copy of <c>OfflineBotDirector.Respawn</c>, which re-applies the loadout for
        /// the bot's ROLE and owns that contract. Two copies drift on the first tuning change.
        /// Named here so the omission is a decision on the record rather than an oversight to
        /// rediscover.</para>
        /// </summary>
        static int RepositionLivingOfflineBots()
        {
            // NO CLOCK, and that is a property rather than a convenience. §C4 keeps Time out
            // of this layer (SIM001), and the allocator's `now` argument does exactly one job:
            // expiring reservations. A constant therefore makes every reservation taken in
            // this pass PERMANENT for the pass — which is precisely what a mass reposition
            // wants, because it is the reservation that stops two bots landing on one marker.
            // Zero specifically, so the reservation the local respawn above took against the
            // real clock (`Time.time + 1.5`) does NOT prune here: the human's marker stays
            // taken and the bots route around it, which is the whole reason they go second.
            const float NoClock = 0f;
            PlayerAvatar local = LocalPlayerContext.Avatar;

            // Snapshot for the same reason the Health sweep takes one: nothing below
            // unregisters an avatar today, and a placement path that one day does would
            // otherwise mutate the list mid-walk.
            AvatarBuffer.Clear();
            AvatarBuffer.AddRange(RegistryOf<PlayerAvatar>.Items);

            int moved = 0;
            for (int i = 0; i < AvatarBuffer.Count; i++)
            {
                PlayerAvatar avatar = AvatarBuffer[i];
                if (avatar == null || avatar == local) continue;
                if (avatar.GetComponent<AiControlled>() == null) continue;
                if (avatar.health != null && !avatar.health.IsAlive) continue;

                SpawnAllocator.TryAllocate(avatar.team, NoClock, out SpawnPlacement placement);
                avatar.transform.SetPositionAndRotation(
                    placement.Position, placement.Rotation);

                // Teleport rather than the transform write alone: the motor carries its own
                // integration position and velocity, and a body moved behind its back arrives
                // at match two still carrying match one's momentum — which, in a game whose
                // whole subject is momentum, is a bot sliding off its spawn point at 90 m/s.
                // Null only in a fixture; the shipped bot rig always has one.
                if (avatar.motor != null)
                    avatar.motor.Teleport(placement.Position, Vector3.zero);

                moved++;
            }

            AvatarBuffer.Clear();
            return moved;
        }
    }
}
