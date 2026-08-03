using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// A laser designation standing in the world: the point a targeting laser painted,
    /// owned by the team that painted it. Consumed by the HUD (through-wall spot marker
    /// + mortar firing cue) via RegistryOf&lt;SpotMarker&gt;.
    ///
    /// Lifetime is "while lased, plus a linger": Refresh() is called every frame the
    /// laser holds the point, and once the painter lets go the marker fades out over
    /// <see cref="lingerSeconds"/>. Ticked by SpotSystem so EditMode tests can drive the
    /// whole lifecycle without Update.
    /// </summary>
    public class SpotMarker : MonoBehaviour
    {
        public Team team = Team.Alpha;
        public string label = "SPOT";

        [Tooltip("Seconds the spot survives after the laser leaves it.")]
        public float lingerSeconds = 12f;

        /// <summary>The painter, so one wielder can only hold one spot at a time.</summary>
        [HideInInspector] public GameObject painter;

        /// <summary>HudScreen compass-pip handle owned by SpotSystem (-1 = none).</summary>
        [HideInInspector] public int hudPipHandle = -1;

        /// <summary>True while the laser is still on the point (as of the last Tick).</summary>
        public bool Held { get; private set; }

        bool _refreshed;

        /// <summary>Seconds since the laser left; always 0 while held.</summary>
        public float SinceReleased { get; private set; }

        public float Remaining => Held ? lingerSeconds
            : Mathf.Max(0f, lingerSeconds - SinceReleased);

        /// <summary>1 while held, falling to 0 across the linger — drives the HUD fade/ring.</summary>
        public float Remaining01 => lingerSeconds <= 0f ? 0f
            : Mathf.Clamp01(Remaining / lingerSeconds);

        public bool Expired => !Held && SinceReleased >= lingerSeconds;

        /// <summary>Amber — deliberately neither the waypoint accent nor the ping yellow.</summary>
        public static readonly Color SpotColor = new Color(1f, 0.55f, 0.1f);

        void OnEnable() => RegistryOf<SpotMarker>.Register(this);
        void OnDisable() => RegistryOf<SpotMarker>.Unregister(this);

        /// <summary>Called by SpotSystem for every frame the laser holds this point.</summary>
        public void Refresh(Vector3 point)
        {
            transform.position = point;
            _refreshed = true;
            SinceReleased = 0f;
        }

        /// <summary>
        /// Resolves this frame's hold and advances the linger; called by SpotSystem
        /// (or tests) once per frame, after any Refresh.
        ///
        /// The refresh flag is consumed here rather than latched, so a painter who dies,
        /// holsters or looks away simply stops refreshing and the spot decays on its own —
        /// there is no release call that could be missed and pin a spot forever.
        /// </summary>
        public void Tick(float dt)
        {
            Held = _refreshed;
            _refreshed = false;
            if (!Held) SinceReleased += dt;
        }
    }
}
