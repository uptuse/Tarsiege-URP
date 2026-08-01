using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Explicit local-player binding for cameras, HUD, menus, and presentation.
    /// Multiplayer code sets this from network ownership; offline spawning may set it
    /// directly. Runtime systems must not infer the local player from a registry.
    /// </summary>
    public static class LocalPlayerContext
    {
        public static PlayerAvatar Avatar { get; private set; }
        public static event Action<PlayerAvatar> Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetOnLoad() => Reset();

        public static void Set(PlayerAvatar avatar)
        {
            if (ReferenceEquals(Avatar, avatar)) return;
            Avatar = avatar;
            Changed?.Invoke(Avatar);
        }

        public static void Clear(PlayerAvatar avatar)
        {
            if (!ReferenceEquals(Avatar, avatar)) return;
            Avatar = null;
            Changed?.Invoke(null);
        }

        public static void Reset()
        {
            Avatar = null;
            Changed = null;
        }
    }
}
