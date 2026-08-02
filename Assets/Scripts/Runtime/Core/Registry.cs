using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Clears every <see cref="RegistryOf{T}"/> when play starts.
    ///
    /// This indirection exists because <c>RuntimeInitializeOnLoadMethod</c> cannot be put
    /// on an open generic type: there is no single <c>RegistryOf&lt;T&gt;</c> to hook, only
    /// one closed type per <c>T</c>, created on demand. So each closed registry registers
    /// its own clear action from its static constructor, and this non-generic type drives
    /// them all.
    ///
    /// It matters because the project runs with domain reload disabled
    /// (<c>m_EnterPlayModeOptions: 1</c> in EditorSettings). Without this, <c>Items</c>
    /// carried every avatar, health, flag and turret from the previous play session into
    /// the next one as destroyed-but-non-null Unity references — and every consumer that
    /// walks a registry (turret targeting, hostile proximity, flag return, the alarm's
    /// watch list) walked them too.
    /// </summary>
    public static class Registries
    {
        static readonly List<Action> Clears = new List<Action>(16);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            // Deliberately clears the registries, NOT this list. The actions close over
            // the same static Items lists, which also survive a disabled domain reload —
            // dropping the actions would orphan every already-created registry, because a
            // closed generic's static constructor does not run a second time.
            for (int i = 0; i < Clears.Count; i++) Clears[i]();
        }

        internal static void Register(Action clear)
        {
            if (clear != null) Clears.Add(clear);
        }

        /// <summary>How many closed registries are participating. Diagnostics and tests.</summary>
        public static int TrackedRegistryCount => Clears.Count;
    }

    /// <summary>Static per-type registries to avoid FindObjectsOfType at runtime.</summary>
    public static class RegistryOf<T> where T : class
    {
        public static readonly List<T> Items = new List<T>(64);

        /// <summary>
        /// Explicit rather than implicit so initialization is ordered: <see cref="Items"/>
        /// must exist before the clear delegate that closes over it is handed to
        /// <see cref="Registries"/>. An implicit (beforefieldinit) class initializer gives
        /// the runtime latitude here that this does not.
        /// </summary>
        static RegistryOf()
        {
            Registries.Register(Items.Clear);
        }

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
