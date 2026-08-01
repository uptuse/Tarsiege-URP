using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>Simple prefab pool. Rent activates, Return deactivates and stores.</summary>
    public static class ObjectPool
    {
        class PooledTag : MonoBehaviour
        {
            public GameObject sourcePrefab;
        }

        static readonly Dictionary<GameObject, Stack<GameObject>> Pools =
            new Dictionary<GameObject, Stack<GameObject>>();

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

    public class PoolRunner : MonoBehaviour
    {
        static PoolRunner _instance;
        public static PoolRunner Instance
        {
            get
            {
                if (_instance == null)
                {
                    var go = new GameObject("~PoolRunner");
                    DontDestroyOnLoad(go);
                    _instance = go.AddComponent<PoolRunner>();
                }
                return _instance;
            }
        }

        public static System.Collections.IEnumerator ReturnLater(GameObject go, float seconds)
        {
            yield return new WaitForSeconds(seconds);
            ObjectPool.Return(go);
        }
    }
}
