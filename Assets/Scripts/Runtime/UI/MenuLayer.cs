using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Esc precedence ladder. Higher value takes the key first. Values are spaced by
    /// ten so a surface can be inserted later without renumbering the rest.
    ///
    /// IMPORTANT: this is precedence, NOT draw order. UIDocument.sortingOrder is a
    /// separate number and the two deliberately disagree in places — MenuScreen draws
    /// at 70 but arbitrates at 50 (it is the root surface, so anything it opens must be
    /// able to take Esc off it), and TuningScreen draws at 60 but arbitrates at 90 (a
    /// dev overlay always wins). Conflating them looks like a tidy-up and breaks both.
    /// </summary>
    public enum MenuLayerId
    {
        None = 0,
        Pause = 10,
        RouterModal = 20,
        CommandMap = 30,
        Settings = 40,
        Controls = 45,
        Menu = 50,
        Multiplayer = 60,
        Credits = 70,
        PhotoMode = 80,
        Tuning = 90,
    }

    /// <summary>
    /// Which UI surfaces are currently up, and the single owner of cursor lock plus
    /// gameplay-input enablement.
    ///
    /// Esc is one broadcast (PlayerInputRelay.MenuToggled) with no consumer priority,
    /// so every screen guards on LAST FRAME's state and makes its own decision — that
    /// is what makes exactly one surface react per press regardless of handler order.
    /// This class does not change that model. It replaces only the right-hand side of
    /// each screen's `_blockedLastFrame` assignment, which used to name every peer by
    /// hand across PauseScreen, SettingsScreen, CommandMapScreen, TuningScreen and
    /// PhotoMode — five files that all had to be edited whenever a sixth surface
    /// appeared. Do not re-inline it.
    ///
    /// ApplyCapture() is the other half. Cursor lock used to be set from five
    /// independent places, so closing one surface could re-lock the cursor while
    /// another was still open. Deriving it from the whole stack removes that class of
    /// bug entirely.
    /// </summary>
    public static class MenuLayer
    {
        static int _mask;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            // Drop subscribers before clearing. With domain reload disabled the delegate
            // survives into the next play session and would fire into dead objects.
            // Same contract as LocalPlayerContext.Reset().
            TopChanged = null;
            Reset();
        }

        /// <summary>
        /// Re-derive capture whenever the local player is replaced.
        ///
        /// ApplyCapture only touches the avatar that exists when it runs, so a player
        /// spawning (or being re-spawned by a session) while a surface is already open
        /// would keep gameplay input live underneath an open menu.
        ///
        /// Deliberately a BeforeSceneLoad hook, not SubsystemRegistration: ordering between
        /// two SubsystemRegistration hooks is undefined, and LocalPlayerContext.Reset() nulls
        /// its own Changed delegate there — subscribing in that phase can be silently wiped.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void BindLocalPlayer()
        {
            LocalPlayerContext.Changed -= OnLocalPlayerChanged;
            LocalPlayerContext.Changed += OnLocalPlayerChanged;
        }

        static void OnLocalPlayerChanged(PlayerAvatar avatar)
        {
            if (AnyOpen) ApplyCapture();
        }

        /// <summary>Raised when the highest open surface changes. Never fired for a no-op Set.</summary>
        public static event Action<MenuLayerId> TopChanged;

        /// <summary>Highest open layer, or None when the world has the input.</summary>
        public static MenuLayerId Top { get; private set; } = MenuLayerId.None;

        public static bool AnyOpen => Top != MenuLayerId.None;

        /// <summary>True when a surface strictly above <paramref name="self"/> is up.</summary>
        public static bool Above(MenuLayerId self) => Top > self;

        public static bool IsOpen(MenuLayerId id) => (_mask & Bit(id)) != 0;

        /// <summary>Register or release a surface. Idempotent.</summary>
        public static void Set(MenuLayerId id, bool open)
        {
            if (id == MenuLayerId.None) return;

            int bit = Bit(id);
            int next = open ? (_mask | bit) : (_mask & ~bit);
            if (next == _mask) return;

            _mask = next;
            Recompute();
        }

        /// <summary>
        /// Derive cursor lock and gameplay input from the whole stack. Call this after
        /// any Set() that should change capture, and after handing the world back to the
        /// player — order matters, because a screen's own Close() path may have locked
        /// the cursor on the way out.
        /// </summary>
        public static void ApplyCapture()
        {
            bool anyOpen = AnyOpen;

            // Cursor policy is per-TOP-layer, not a single boolean. PhotoMode is the one
            // surface that wants the cursor LOCKED and hidden — it flies a camera with
            // mouse-look. Treating it like the others meant that whenever a screen above it
            // closed (Tuning outranks it) this method unlocked the cursor while photo mode
            // was still live, silently breaking its look control.
            //
            // Gameplay input stays disabled for every open surface including PhotoMode, so
            // that half is still derived from AnyOpen.
            bool wantsFreeCursor = anyOpen && Top != MenuLayerId.PhotoMode;

            Cursor.lockState = wantsFreeCursor ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = wantsFreeCursor;
            bool captured = anyOpen;

            // LocalPlayerContext, not RegistryOf<PlayerAvatar>: in a session the registry
            // can hand back a remote player, and Runtime systems must not infer the local
            // player from a registry (LocalPlayerContext.cs:9).
            var avatar = LocalPlayerContext.Avatar;
            if (avatar != null && avatar.relay != null)
                avatar.relay.SetGameplayEnabled(!captured);
        }

        public static void Reset()
        {
            _mask = 0;
            Top = MenuLayerId.None;
        }

        // ------------------------------------------------------------------ internals

        static readonly MenuLayerId[] All =
        {
            MenuLayerId.Pause,
            MenuLayerId.RouterModal,
            MenuLayerId.CommandMap,
            MenuLayerId.Settings,
            MenuLayerId.Menu,
            MenuLayerId.Multiplayer,
            MenuLayerId.Credits,
            MenuLayerId.PhotoMode,
            MenuLayerId.Tuning,
        };

        static int Bit(MenuLayerId id)
        {
            for (int i = 0; i < All.Length; i++)
                if (All[i] == id) return 1 << i;
            return 0;
        }

        static void Recompute()
        {
            var top = MenuLayerId.None;
            for (int i = 0; i < All.Length; i++)
                if ((_mask & (1 << i)) != 0 && All[i] > top) top = All[i];

            if (top == Top) return;
            Top = top;
            TopChanged?.Invoke(Top);
        }
    }
}
