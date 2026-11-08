using System.Collections;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Sandbox spawn/respawn loop: spawns the single player rig at one of its team's
    /// SpawnPoints, applies the persisted loadout, and respawns after death (the player's
    /// Health has destroyOnDeath = false, so the corpse is disabled here and destroyed on
    /// respawn). K (relay.RespawnRequested) is a self-kill.
    /// </summary>
    public class RespawnManager : MonoBehaviour, ISpawnHandler
    {
        public float respawnDelay = 3f;

        /// <summary>
        /// Which side the local player fights for. A field rather than a hard-coded
        /// <c>Team.Alpha</c> so the Beta half of the map is reachable and testable at all;
        /// the authority-owned roster that eventually decides this is BOT_PLAN.md T1.4,
        /// gated on A2, and deliberately not built here.
        /// </summary>
        public Team playerTeam = Team.Alpha;

        PlayerAvatar _avatar;
        bool _respawnPending;

        public void SpawnInitialPlayer()
        {
            // In a session NGO spawns player objects from NetworkConfig.PlayerPrefab.
            // Instantiating here as well would produce a second, unowned local avatar.
            if (MatchAuthority.IsNetworked) return;
            Spawn();
        }

        void OnEnable() => MatchAuthority.Changed += OnAuthorityChanged;

        void OnDisable() => MatchAuthority.Changed -= OnAuthorityChanged;

        void OnDestroy() => Unsubscribe(_avatar);

        /// <summary>
        /// Script execution order between GameBootstrap.Start and the session object's
        /// Start is undefined, and the player can also press HOST mid-session. Reacting to
        /// the transition covers every ordering instead of just one.
        /// </summary>
        void OnAuthorityChanged(IMatchAuthority authority)
        {
            if (authority.IsNetworked) RetireLocalAvatar();
            else if (_avatar == null && isActiveAndEnabled && GameBootstrapStarted) Spawn();
        }

        static bool GameBootstrapStarted =>
            GameBootstrap.Instance != null && GameBootstrap.Instance.PlayStarted;

        /// <summary>Drop the offline avatar the instant a session takes over.</summary>
        void RetireLocalAvatar()
        {
            StopAllCoroutines();
            _respawnPending = false;
            var retiring = _avatar;
            _avatar = null;
            Unsubscribe(retiring);
            if (retiring != null) Destroy(retiring.gameObject);
        }

        /// <summary>
        /// Front-end exit: retire the local avatar without scheduling a respawn.
        /// The next SpawnInitialPlayer starts a fresh life.
        /// </summary>
        public void DespawnLocalAvatar() => RetireLocalAvatar();

        void Spawn()
        {
            var prefab = Resources.Load<GameObject>(TarsiegePaths.PlayerPrefabDir + "Player");
            if (prefab == null)
            {
                Debug.LogError("[RespawnManager] Missing player prefab at Resources/"
                               + TarsiegePaths.PlayerPrefabDir + "Player");
                return;
            }

            if (!SpawnPoints.TryPick(playerTeam, out Vector3 spawnPosition,
                                     out Quaternion spawnRotation))
                Debug.LogWarning($"[RespawnManager] No {playerTeam} spawn points in the scene — "
                                 + "spawning at the fallback position. Run "
                                 + "Pipeline.ForgeScene (or Pipeline.PatchSpawnPoints) to author them.");

            var go = Instantiate(prefab, spawnPosition, spawnRotation);
            _avatar = go.GetComponent<PlayerAvatar>();
            if (_avatar != null)
            {
                // Offline sandbox play, the probe's ISimWorldQuery must be bound
                // BEFORE the first motor tick. OfflineBotDirector binds registry-wide
                // but only from its own Update — one frame too late for a freshly
                // spawned avatar (the race the play-mode suite exposed). This closes
                // that race at the spawn site.
                //
                // The only thing that may withhold the binding is a live session: a
                // bound SimulationHostBootstrap owns the world query and binds the
                // probes it registers, and rebinding throws by design. The condition
                // used to also require OfflineBotDirector.Instance, on the theory that
                // the director is what marks "live sandbox scene" — but the director
                // is destroyable (DemoLoopTests tears it down) and is never installed
                // in batch mode, so an avatar spawned after that point got NO binding
                // and threw from every motor tick for the rest of the process. That is
                // the ambient "GroundProbe has no ISimWorldQuery binding" exception the
                // PlayMode suite has been routing around fixture by fixture. A spawn
                // this manager performs is by definition an offline spawn; it owns the
                // binding unconditionally.
                var probe = go.GetComponent<GroundProbe>();
                if (probe != null &&
                    FindAnyObjectByType<SimulationHostBootstrap>(FindObjectsInactive.Include) == null)
                {
                    try { probe.BindWorldQuery(new OfflineWorldQuery()); }
                    catch (System.InvalidOperationException) { /* already bound */ }
                }
                // Team before loadout: the weapon controller caches its team, and the
                // loadout pass is what re-arms it.
                //
                // Through the roster (T1.4) rather than straight to SetTeam, so the offline
                // human occupies a seat like everyone else — that is what makes
                // TeamRoster.HasHuman and CountOf agree with the world offline as well as in
                // a session. AdmitAs, not Admit: the offline human's side is authored on this
                // component, not balanced, and admission is idempotent so a respawn cannot
                // move the player across the map.
                TeamRoster.AdmitAndApplyAs(
                    TeamRoster.LocalHumanParticipantId, ParticipantKind.Human,
                    playerTeam, _avatar);
                _avatar.ApplyLoadout(LoadoutStore.Load());
                if (_avatar.motor != null) _avatar.motor.Teleport(spawnPosition, Vector3.zero);
                if (_avatar.health != null) _avatar.health.Died += OnPlayerDied;
                if (_avatar.relay != null) _avatar.relay.RespawnRequested += OnRespawnRequested;
                LocalPlayerContext.Set(_avatar);
            }
            GameEvents.RaisePlayerSpawned(go);
        }

        /// <summary>
        /// Kills the current avatar without the death beat and puts a fresh one on a spawn
        /// point. Used by the match world reset, which needs the player back at their base
        /// with a full loadout and no three-second corpse camera.
        /// </summary>
        public void RespawnLocalPlayer()
        {
            if (MatchAuthority.IsNetworked) return;
            StopAllCoroutines();
            _respawnPending = false;

            var retiring = _avatar;
            _avatar = null;
            Unsubscribe(retiring);
            if (retiring != null) Destroy(retiring.gameObject);

            Spawn();
        }

        void OnPlayerDied(Health victim, DamageInfo info)
        {
            if (_respawnPending) return;
            _respawnPending = true;
            StartCoroutine(RespawnRoutine(_avatar));
        }

        IEnumerator RespawnRoutine(PlayerAvatar dead)
        {
            if (dead != null)
            {
                // Corpse mode: freeze simulation/collision, but keep a coherent 3P body
                // for DeathCam. The old blanket renderer disable produced the exact
                // "third person with no body" failure after a lethal ground impact.
                // The view-mode seam hides the 1P rig, shows the 3P body immediately,
                // and leaves the player's session preference untouched for respawn.
                dead.PrepareForDeathCamera();
                if (dead.weapons != null) dead.weapons.SetFireHeld(false);
                if (dead.motor != null) dead.motor.enabled = false;
                var controller = dead.GetComponent<CharacterController>();
                if (controller != null) controller.enabled = false;
                foreach (var c in dead.GetComponentsInChildren<Collider>()) c.enabled = false;
            }

            yield return new WaitForSeconds(respawnDelay);

            Unsubscribe(dead);
            if (dead != null) Destroy(dead.gameObject);
            _respawnPending = false;
            Spawn();
        }

        void OnRespawnRequested()
        {
            if (_avatar == null || _avatar.health == null || !_avatar.health.IsAlive) return;
            _avatar.health.ApplyDamage(new DamageInfo
            {
                amount = 9999f,
                type = DamageType.Kinetic,
                hitPoint = _avatar.transform.position,
                source = _avatar.gameObject,
                sourceTeam = _avatar.team,
                selfInflicted = true
            });
        }

        void Unsubscribe(PlayerAvatar avatar)
        {
            if (avatar == null) return;
            LocalPlayerContext.Clear(avatar);
            if (avatar.health != null) avatar.health.Died -= OnPlayerDied;
            if (avatar.relay != null) avatar.relay.RespawnRequested -= OnRespawnRequested;
        }
    }
}
