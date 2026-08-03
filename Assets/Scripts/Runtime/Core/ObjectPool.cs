using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Simple prefab pool. Rent activates, Return deactivates and stores.
    ///
    /// <para><b>C4 item 6 — the pool is a bridge, not a lifecycle.</b> Gameplay
    /// spawn/despawn goes through <c>IEntityLifecycle</c>; the production backend
    /// (`PooledEntityLifecycleBackend`) is the only gameplay-lifecycle caller of
    /// Rent/Return, which is why this type stays public across assemblies.
    /// Presentation-role FX callers (`FxUtil`, `FxAutoReturn`, weapon flash) remain
    /// legitimate direct users — §C5 layer 2b is not entity lifecycle. The remaining
    /// gameplay callers (`Projectile`, `HomingMissile`, `Flare`, `FlareDispenser`,
    /// `MatchWorldReset`) migrate with C5's caller wave; do not add new ones.</para>
    /// </summary>
    public static class ObjectPool
    {
        // PooledTag moved to PooledTag.cs — a nested MonoBehaviour never gets a MonoScript.

        static readonly Dictionary<GameObject, Stack<GameObject>> Pools =
            new Dictionary<GameObject, Stack<GameObject>>();

        /// <summary>
        /// Drops the pooled instances from the previous play session.
        ///
        /// <see cref="Rent"/> already tolerates a stack of destroyed objects — it pops
        /// until it finds a live one — so this is not a correctness fix for Rent. It is a
        /// leak fix: with domain reload disabled the dictionary is keyed by prefab
        /// references from the previous session and grows a dead stack per prefab per
        /// session, and nothing ever removes them.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Pools.Clear();

        public static GameObject Rent(GameObject prefab, Vector3 position, Quaternion rotation)
        {
            if (prefab == null) return null;
            GameObject go = null;
            if (Pools.TryGetValue(prefab, out var stack))
            {
                while (stack.Count > 0 && go == null)
                    go = stack.Pop(); // survived scene unloads?
            }
            if (go == null)
            {
                go = Object.Instantiate(prefab, position, rotation);
                go.AddComponent<PooledTag>().sourcePrefab = prefab;
            }
            else
            {
                go.transform.SetPositionAndRotation(position, rotation);
                go.SetActive(true);
            }
            return go;
        }

        public static void Return(GameObject go)
        {
            if (go == null) return;
            var tag = go.GetComponent<PooledTag>();
            if (tag == null || tag.sourcePrefab == null)
            {
                Object.Destroy(go);
                return;
            }
            go.SetActive(false);
            if (!Pools.TryGetValue(tag.sourcePrefab, out var stack))
            {
                stack = new Stack<GameObject>();
                Pools[tag.sourcePrefab] = stack;
            }
            stack.Push(go);
        }

        /// <summary>Return after a delay (e.g. finished VFX). Uses a helper runner.</summary>
        public static void ReturnAfter(GameObject go, float seconds)
        {
            PoolRunner.Instance.StartCoroutine(PoolRunner.ReturnLater(go, seconds));
        }
    }

    // PoolRunner moved to PoolRunner.cs — a MonoBehaviour needs a file of its own name
    // or it gets no MonoScript and cannot survive serialization.
}
