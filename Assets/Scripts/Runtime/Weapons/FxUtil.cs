using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Central FX spawner: loads prefabs from Resources FX dir, rents from ObjectPool,
    /// auto-returns after a lifetime. Missing prefabs warn once, then no-op.
    /// </summary>
    public static class FxUtil
    {
        static readonly Dictionary<string, GameObject> Cache = new Dictionary<string, GameObject>();
        static readonly HashSet<string> Warned = new HashSet<string>();
        static readonly Queue<GameObject> Live = new Queue<GameObject>();

        public static int GlobalInstanceBudget { get; set; } = 192;

        /// <summary>
        /// Domain reload is disabled, so all four of these survive a play session. The
        /// <see cref="Live"/> queue is the one that bites: it holds FX GameObjects from the
        /// previous session, so the budget sweep spends its allowance retiring corpses
        /// while live effects pop. <see cref="Cache"/> keeps stale prefab references and
        /// <see cref="Warned"/> suppresses warnings the developer has not actually seen yet.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Cache.Clear();
            Warned.Clear();
            Live.Clear();
            GlobalInstanceBudget = 192;
        }

        public static GameObject Spawn(string fxName, Vector3 pos, Quaternion rot, float life)
        {
            // Outside play mode ReturnAfter's coroutine never advances, so a spawn
            // would strand a live FX clone in the open scene until the next save
            // bakes it in. Edit-mode callers (capture harnesses) get nothing.
            if (!Application.isPlaying) return null;
            if (string.IsNullOrEmpty(fxName)) return null;
            life = Mathf.Max(life, MinimumLifetime(fxName));

            if (!Cache.TryGetValue(fxName, out GameObject prefab))
            {
                prefab = Resources.Load<GameObject>(TarsiegePaths.FxPrefabDir + fxName);
                Cache[fxName] = prefab;
            }

            if (prefab == null)
            {
                if (Warned.Add(fxName))
                    Debug.LogWarning($"[FxUtil] Missing FX prefab '{TarsiegePaths.FxPrefabDir}{fxName}'");
                return null;
            }

            GameObject go = ObjectPool.Rent(prefab, pos, rot);
            if (go != null && life > 0f)
                ObjectPool.ReturnAfter(go, life);
            if (go != null)
            {
                ConfigureExplosion(fxName, go);

                while (Live.Count >= Mathf.Max(1, GlobalInstanceBudget))
                {
                    GameObject oldest = Live.Dequeue();
                    if (oldest != null && oldest.activeInHierarchy)
                        ObjectPool.Return(oldest);
                }
                Live.Enqueue(go);
            }
            return go;
        }

        static float MinimumLifetime(string fxName)
        {
            switch (fxName)
            {
                case "FX_Explosion_S": return 2.8f;
                case "FX_Explosion_M": return 3.2f;
                case "FX_Explosion_L": return 3.8f;
                case "FX_Explosion_Grenade": return 5.4f;
                case "FX_Explosion_Mortar": return 6.2f;
                case "FX_GroundPound": return 2f;
                case "FX_SonicBoom": return 1f;
                default: return 0f;
            }
        }

        static void ConfigureExplosion(string fxName, GameObject go)
        {
            ExplosionVfxController.Scale scale;
            switch (fxName)
            {
                case "FX_Explosion_S":
                    scale = ExplosionVfxController.Scale.Small;
                    break;
                case "FX_Explosion_M":
                    scale = ExplosionVfxController.Scale.Medium;
                    break;
                case "FX_Explosion_L":
                    scale = ExplosionVfxController.Scale.Large;
                    break;
                case "FX_Explosion_Grenade":
                    scale = ExplosionVfxController.Scale.Medium;
                    break;
                case "FX_Explosion_Mortar":
                    scale = ExplosionVfxController.Scale.Mortar;
                    break;
                default:
                    return;
            }

            var controller = go.GetComponent<ExplosionVfxController>();
            if (controller == null)
                controller = go.AddComponent<ExplosionVfxController>();
            controller.Configure(scale);
        }
    }
}
