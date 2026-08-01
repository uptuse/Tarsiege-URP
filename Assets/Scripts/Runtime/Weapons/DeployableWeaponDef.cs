using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Places a deployable prefab (mine, etc.) on validated ground. Not pooled —
    /// deployables are real scene objects. Enforces maxLive per (owner, def) by
    /// destroying the oldest.
    /// </summary>
    [CreateAssetMenu(menuName = "Tarsiege/Weapons/Deployable Weapon")]
    public class DeployableWeaponDef : WeaponDefinition
    {
        [Header("Deployable")]
        [Tooltip("Prefab name under Resources deployable dir.")]
        public string deployPrefabName = "";
        public float placeRange = 3f;
        public float maxSlopeAngle = 40f;
        public int maxLive = 3;
        public float clearanceRadius = 0.5f;

        [NonSerialized] readonly Dictionary<GameObject, List<GameObject>> _liveByOwner =
            new Dictionary<GameObject, List<GameObject>>();
        [NonSerialized] GameObject _prefab;
        [NonSerialized] bool _prefabLoaded;
        [NonSerialized] bool _warnedMissing;

        public override void Fire(in FireContext ctx)
        {
            TryPlace(ctx);
        }

        /// <summary>Validated placement; returns false (nothing spent) when invalid.</summary>
        public bool TryPlace(in FireContext ctx)
        {
            if (string.IsNullOrEmpty(deployPrefabName)) return false;

            Vector3 dir = ctx.direction.sqrMagnitude > 1e-6f ? ctx.direction.normalized : Vector3.down;
            if (!Physics.Raycast(ctx.origin, dir, out RaycastHit hit, placeRange,
                    GameLayers.GroundMask, QueryTriggerInteraction.Ignore))
                return false;
            if (Vector3.Angle(hit.normal, Vector3.up) > maxSlopeAngle) return false;

            Vector3 pos = hit.point + hit.normal * 0.02f;

            // Clearance: nothing damageable in the way except the owner itself.
            Transform ownerRoot = ctx.owner != null ? ctx.owner.transform.root : null;
            Collider[] blockers = Physics.OverlapSphere(pos + hit.normal * clearanceRadius,
                clearanceRadius, GameLayers.DamageableMask, QueryTriggerInteraction.Ignore);
            foreach (var col in blockers)
            {
                if (col == null) continue;
                if (ownerRoot != null && col.transform.root == ownerRoot) continue;
                return false;
            }

            if (!_prefabLoaded)
            {
                _prefab = Resources.Load<GameObject>(TarsiegePaths.DeployablePrefabDir + deployPrefabName);
                _prefabLoaded = true;
            }
            if (_prefab == null)
            {
                if (!_warnedMissing)
                {
                    _warnedMissing = true;
                    Debug.LogWarning($"[{name}] Missing deployable prefab " +
                        $"'{TarsiegePaths.DeployablePrefabDir}{deployPrefabName}'");
                }
                return false;
            }

            Vector3 fwd = Vector3.ProjectOnPlane(dir, hit.normal);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(Vector3.forward, hit.normal);
            GameObject go = UnityEngine.Object.Instantiate(_prefab, pos,
                Quaternion.LookRotation(fwd.normalized, hit.normal));

            foreach (var h in go.GetComponentsInChildren<Health>(true)) h.team = ctx.team;
            foreach (var t in go.GetComponentsInChildren<TargetableEntity>(true)) t.team = ctx.team;

            RegisterLive(ctx.owner, go);
            return true;
        }

        void RegisterLive(GameObject owner, GameObject deployed)
        {
            GameObject key = owner != null ? owner : deployed;
            if (!_liveByOwner.TryGetValue(key, out List<GameObject> list))
            {
                list = new List<GameObject>();
                _liveByOwner[key] = list;
            }
            list.RemoveAll(g => g == null);
            list.Add(deployed);
            int cap = Mathf.Max(1, maxLive);
            while (list.Count > cap)
            {
                GameObject oldest = list[0];
                list.RemoveAt(0);
                if (oldest != null) UnityEngine.Object.Destroy(oldest);
            }
        }
    }
}
