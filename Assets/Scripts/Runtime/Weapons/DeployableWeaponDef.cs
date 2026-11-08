using System;
using System.Collections.Generic;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Places a deployable prefab (mine, etc.) on validated ground. Not pooled —
    /// deployables are real scene objects. Enforces maxLive per (owner, def) by
    /// destroying the oldest.
    /// </summary>
    [CreateAssetMenu(menuName = "Let Gravity Wait/Weapons/Deployable Weapon")]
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

            Vector3 fwd = Vector3.ProjectOnPlane(dir, hit.normal);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(Vector3.forward, hit.normal);
            Quaternion rotation = Quaternion.LookRotation(fwd.normalized, hit.normal);

            GameObject go;
            if (!TrySpawn(ctx, pos, rotation, out go)) return false;

            foreach (var h in go.GetComponentsInChildren<Health>(true)) h.team = ctx.team;
            foreach (var t in go.GetComponentsInChildren<TargetableEntity>(true)) t.team = ctx.team;

            RegisterLive(ctx.owner, go);
            return true;
        }

        /// <summary>
        /// R14 — the one decision about WHERE a weapon-placed deployable comes from.
        ///
        /// <para>Under a bound simulation session it comes from the owner's
        /// <see cref="PackController"/> seam, so it carries durable entity identity and
        /// its collider is registered. Skiing over an unregistered collider is a
        /// <c>SimWorldQueryException</c> and a latched fatal — that is the bug this
        /// closes (<c>Artifacts/deployable-collider-fatal</c>), and it is why a bound
        /// session NEVER falls back to <c>Instantiate</c>: an anonymous collider in a
        /// live world is worse than a mine that refuses to exist and says so.</para>
        ///
        /// <para>Without a bound session there is no identity to carry and nothing that
        /// could query it, so the legacy path stands unchanged.</para>
        /// </summary>
        bool TrySpawn(in FireContext ctx, Vector3 pos, Quaternion rotation, out GameObject go)
        {
            go = null;
            SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
            bool sessionBound = host != null && host.IsSessionBound;

            if (sessionBound)
            {
                PackController owner = ctx.owner != null
                    ? ctx.owner.GetComponentInParent<PackController>()
                    : null;
                if (owner == null || !owner.HasBoundDeployLifecycle)
                {
                    Debug.LogWarning(
                        $"[{name}] Refused: a bound simulation session places deployables " +
                        "through the owner's PackController lifecycle seam, and this owner " +
                        (owner == null
                            ? "has no PackController."
                            : "has no bound entity lifecycle (it was never registered with " +
                              "the simulation host)."));
                    return false;
                }

                if (!WeaponTypeIds.TryFromLegacyWeaponId(weaponId, out StableContentId content))
                    throw new InvalidOperationException(
                        $"Deployable weapon '{name}' has no registered protocol id.");

                return owner.TryDeployBoundContent(content.Value, pos, rotation, out go);
            }

            if (!_prefabLoaded)
            {
                _prefab = Resources.Load<GameObject>(
                    TarsiegePaths.DeployablePrefabDir + deployPrefabName);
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

            go = UnityEngine.Object.Instantiate(_prefab, pos, rotation);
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
