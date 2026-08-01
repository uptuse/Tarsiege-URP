using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>Static per-type registries to avoid FindObjectsOfType at runtime.</summary>
    public static class RegistryOf<T> where T : class
    {
        public static readonly List<T> Items = new List<T>(64);

        public static void Register(T item)
        {
            if (!Items.Contains(item)) Items.Add(item);
        }

        public static void Unregister(T item)
        {
            Items.Remove(item);
        }
    }

}
