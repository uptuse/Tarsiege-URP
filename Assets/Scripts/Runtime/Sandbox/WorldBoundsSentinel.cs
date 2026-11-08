using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tarsiege
{
    /// <summary>
    /// Void floor + soft world bounds for EVERY offline avatar, human included
    /// (playtest S1: OfflineBotDirector void-rescued its own bots below y = -40,
    /// but the player fell for ever, and nothing at all stopped anyone leaving
    /// the terrain rect). Self-installs on sandbox scene load exactly like the
    /// bot director — code only, so no scene or forge edits — and each frame:
    ///  - below <see cref="WorldBounds.VoidFloorY"/>, teleports the avatar home
    ///    to its team's flag stand (the same rescue the bots always got);
    ///  - beyond the terrain rect + margin, runs a warned kill timer for
    ///    infantry. Vehicles get a physical push-back in FlyerMotor instead, so
    ///    a seated avatar keeps the warning but its timer is held armed while
    ///    the vehicle turns itself around.
    /// Harness scaffolding by design: an authoritative session would own world
    /// bounds server-side and this component never installs there.
    /// </summary>
    public sealed class WorldBoundsSentinel : MonoBehaviour
    {
        /// <summary>Seconds of warned grace outside the bounds before the kill.</summary>
        public const float OutOfBoundsKillSeconds = 10f;

        public static WorldBoundsSentinel Instance { get; private set; }

        // Out-of-bounds kill deadlines, per live avatar.
        readonly Dictionary<PlayerAvatar, float> _oobDeadline =
            new Dictionary<PlayerAvatar, float>();
        readonly List<PlayerAvatar> _oobScratch = new List<PlayerAvatar>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Instance = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (Application.isBatchMode) return;
            if (!scene.name.Contains("TarsiegeSandbox")) return;
            if (Networking.LaunchConfigProvider.Current.Role != Networking.LaunchRole.None)
                return;
            if (Instance != null) return;

            var go = new GameObject("WorldBoundsSentinel");
            go.AddComponent<WorldBoundsSentinel>();
        }

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            float now = Time.time;
            var avatars = RegistryOf<PlayerAvatar>.Items;
            for (int i = 0; i < avatars.Count; i++)
            {
                PlayerAvatar avatar = avatars[i];
                if (avatar == null || !avatar.isActiveAndEnabled) continue;
                if (avatar.health == null || !avatar.health.IsAlive) continue;

                Vector3 pos = avatar.transform.position;

                // Seated avatars ride the vehicle; FlyerMotor's push-back and
                // void lift own that recovery.
                if (!avatar.InVehicle && pos.y < WorldBounds.VoidFloorY)
                {
                    RescueFromVoid(avatar, now);
                    _oobDeadline.Remove(avatar);
                    continue;
                }

                if (WorldBounds.Overshoot(pos) <= 0f)
                {
                    _oobDeadline.Remove(avatar);
                    continue;
                }

                if (!_oobDeadline.TryGetValue(avatar, out float deadline))
                {
                    _oobDeadline[avatar] = now + OutOfBoundsKillSeconds;
                    if (avatar == LocalPlayerContext.Avatar)
                        GameEvents.Notify("WARNING: leaving the battlefield — " +
                                          $"turn back ({(int)OutOfBoundsKillSeconds}s)");
                }
                else if (avatar.InVehicle)
                {
                    // Hold the timer armed but not counting: exiting mid-air out
                    // here starts the full on-foot grace, not a stale remainder.
                    _oobDeadline[avatar] = now + OutOfBoundsKillSeconds;
                }
                else if (now >= deadline)
                {
                    _oobDeadline.Remove(avatar);
                    avatar.health.ApplyDamage(new DamageInfo
                    {
                        amount = 9999f,
                        type = DamageType.Kinetic,
                        hitPoint = pos,
                        source = avatar.gameObject,
                        sourceTeam = avatar.team,
                        selfInflicted = true
                    });
                    if (avatar == LocalPlayerContext.Avatar)
                        GameEvents.Notify("Eliminated: out of bounds");
                }
            }

            // Destroyed avatars (respawn cycles) leave dead keys behind; purge.
            if (_oobDeadline.Count > 0)
            {
                _oobScratch.Clear();
                foreach (var kv in _oobDeadline)
                    if (kv.Key == null) _oobScratch.Add(kv.Key);
                for (int i = 0; i < _oobScratch.Count; i++)
                    _oobDeadline.Remove(_oobScratch[i]);
            }
        }

        void RescueFromVoid(PlayerAvatar avatar, float now)
        {
            if (avatar.motor == null) return;
            var home = FlagStand.For(avatar.team);
            Vector3 target;
            if (home != null)
            {
                target = home.RestPosition + Vector3.up * 2f;
            }
            else
            {
                // No stand in this scene: any spawn placement beats falling
                // for ever (TryAllocate outs a fallback even when it fails).
                SpawnAllocator.TryAllocate(avatar.team, now, out SpawnPlacement placement);
                target = placement.Position;
            }
            avatar.motor.Teleport(target, Vector3.zero);
            if (avatar == LocalPlayerContext.Avatar)
                GameEvents.Notify("Recovered from the void — returned to Station");
        }
    }
}
