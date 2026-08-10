using Tarsiege.Networking;
using UnityEngine;


namespace Tarsiege
{
    public interface ISpawnHandler
    {
        void SpawnInitialPlayer();

        /// <summary>
        /// Puts a fresh avatar on a spawn point now, with no death beat. The match world
        /// reset needs this: restarting a match must return the player to their base, and
        /// going through the death path would charge them a corpse camera and a respawn
        /// delay for pressing "restart".
        /// </summary>
        void RespawnLocalPlayer();
    }

    /// <summary>
    /// Scene entry point: cursor lock + initial spawn kick-off.
    ///
    /// The world does not start until <see cref="BeginPlay"/> runs. By default that is
    /// still immediate, so behaviour is byte-for-byte identical to before the front end
    /// existed — which matters because SmokeRunner, ScreenshotTool and FlythroughRecorder
    /// all open this scene and expect a spawned player. MenuScreen sets
    /// <see cref="HoldForMenu"/> in its Awake to defer it instead.
    /// </summary>
    public class GameBootstrap : MonoBehaviour
    {
        public static GameBootstrap Instance { get; private set; }

        /// <summary>
        /// Set from a boot-time menu's Awake. Every Awake runs before any Start, so this
        /// is deterministic without touching script execution order.
        ///
        /// A plain static rather than a MatchAuthority-style interface holder: there is no
        /// second implementation to swap in, so an interface would be pure ceremony. If
        /// scripted boot flows ever arrive, promoting this is a one-line change.
        /// </summary>
        public static bool HoldForMenu { get; set; }

        /// <summary>True once the world has actually been handed to the player.</summary>
        public bool PlayStarted { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Instance = null;
            HoldForMenu = false;
        }

        void Awake() => Instance = this;

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Start()
        {
            if (HoldForMenu) return;   // MenuScreen calls BeginPlay() when it dismisses
#if UNITY_SERVER
            BeginPlay(false);
#else
            BeginPlay(LaunchConfigProvider.Current.Role == LaunchRole.None);
#endif
        }

        void Update()
        {
            if (PlayStarted || !HoldForMenu) return;

            // The menu owns HoldForMenu only while it is actually open. If its visual
            // layer is dismissed/disabled without the normal hand-off, the old code
            // leaves the world permanently gated: no local-player context, unlocked
            // cursor, and therefore no movement. Repair that impossible state here.
            // Network roles still start without an offline avatar; NGO remains the sole
            // owner of spawning for those sessions.
            var menu = MenuScreen.Instance;
            if (menu != null && menu.IsOpen) return;

#if UNITY_SERVER
            BeginPlay(false);
#else
            BeginPlay(LaunchConfigProvider.Current.Role == LaunchRole.None);
#endif
        }



        /// <summary>
        /// Lock the cursor and start the world. Pass <paramref name="spawnLocalPlayer"/>
        /// false for a network session: there the server owns spawning, and instantiating
        /// locally would leave a second, unowned avatar in the scene.
        /// </summary>
        public void BeginPlay(bool spawnLocalPlayer = true)
        {
            if (PlayStarted) return;
            PlayStarted = true;

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;

            if (!spawnLocalPlayer) return;

            SpawnHandler?.SpawnInitialPlayer();
        }

        ISpawnHandler _spawnHandler;

        /// <summary>
        /// Whoever owns local-player spawning in this scene. Cached on the instance rather
        /// than in a static so it dies with the scene — a stale spawn handler surviving a
        /// play session is exactly the class of bug StaticResetTests exists to prevent.
        /// </summary>
        /// <remarks>
        /// The staleness check is <c>as UnityEngine.Object</c> rather than <c>??=</c>: the
        /// field is interface-typed, so <c>??=</c> would compare against real null and
        /// happily keep serving a handler whose GameObject has been destroyed. Unity's
        /// null overload only applies once the reference is back in Object terms.
        /// </remarks>
        public ISpawnHandler SpawnHandler
        {
            get
            {
                if (_spawnHandler is UnityEngine.Object o && o == null) _spawnHandler = null;
                return _spawnHandler ??= FindSpawnHandler();
            }
        }

        ISpawnHandler FindSpawnHandler()
        {
            foreach (var mb in FindObjectsByType<MonoBehaviour>())
                if (mb is ISpawnHandler h) return h;
            return null;
        }
    }
}
