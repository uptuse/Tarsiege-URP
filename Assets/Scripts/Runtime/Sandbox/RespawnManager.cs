using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Sandbox spawn/respawn loop: spawns the single player rig at a random Alpha SpawnPoint,
    /// applies the persisted loadout, and respawns after death (the player's Health has
    /// destroyOnDeath = false, so the corpse is disabled here and destroyed on respawn).
    /// K (relay.RespawnRequested) is a self-kill.
    /// </summary>
    public class RespawnManager : MonoBehaviour, ISpawnHandler
    {
        public float respawnDelay = 3f;

        PlayerAvatar _avatar;
        bool _respawnPending;

        public void SpawnInitialPlayer() => Spawn();

        void OnDestroy() => Unsubscribe(_avatar);

        void Spawn()
        {
            var prefab = Resources.Load<GameObject>(TarsiegePaths.PlayerPrefabDir + "Player");
            if (prefab == null)
            {
                Debug.LogError("[RespawnManager] Missing player prefab at Resources/"
                               + TarsiegePaths.PlayerPrefabDir + "Player");
                return;
            }

            Vector3 pos = new Vector3(0f, 2f, 0f);
            Quaternion rot = Quaternion.identity;
            var candidates = new List<SpawnPoint>();
            foreach (var p in FindObjectsByType<SpawnPoint>())
                if (p != null && p.team == Team.Alpha) candidates.Add(p);
            if (candidates.Count > 0)
            {
                var pick = candidates[Random.Range(0, candidates.Count)];
                pos = pick.transform.position + Vector3.up * 0.5f;
                rot = Quaternion.Euler(0f, pick.transform.eulerAngles.y, 0f);
            }

            var go = Instantiate(prefab, pos, rot);
            _avatar = go.GetComponent<PlayerAvatar>();
            if (_avatar != null)
            {
                _avatar.ApplyLoadout(LoadoutStore.Load());
                if (_avatar.motor != null) _avatar.motor.Teleport(pos, Vector3.zero);
                if (_avatar.health != null) _avatar.health.Died += OnPlayerDied;
                if (_avatar.relay != null) _avatar.relay.RespawnRequested += OnRespawnRequested;
                LocalPlayerContext.Set(_avatar);
            }
            GameEvents.RaisePlayerSpawned(go);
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
                // Corpse mode: freeze + hide, keep the object for the death-camera beat.
                if (dead.weapons != null) dead.weapons.SetFireHeld(false);
                if (dead.motor != null) dead.motor.enabled = false;
                var controller = dead.GetComponent<CharacterController>();
                if (controller != null) controller.enabled = false;
                foreach (var r in dead.GetComponentsInChildren<Renderer>()) r.enabled = false;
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
