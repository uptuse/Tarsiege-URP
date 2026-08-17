using UnityEngine;
using Tarsiege.Simulation;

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
        /// <summary>
        /// §C6 <b>Presentation</b>, and the classification is a claim about the CONSUMERS,
        /// not about how gameplay-flavoured the value sounds.
        ///
        /// <para>Every reader of this field is a display: <c>SpotHud</c> filters the spot
        /// list by <c>SpotIsVisibleTo(spot.team, avatar.team, …)</c> to decide what the
        /// local player's HUD draws, and <c>HudScreen</c> draws the compass pip and the
        /// mortar cue from it. Nothing in <c>Tarsiege.Simulation</c>, no bot brain, no
        /// turret and no weapon reads a <c>SpotMarker</c> at all — a designation changes
        /// what a human is TOLD and never what the world does. So it is not captured, not
        /// restored, not hashed and not replicated, which is exactly what Presentation
        /// means.</para>
        ///
        /// <para><b>The re-write is a refresh, not a decision.</b>
        /// <c>SpotSystem.Paint</c> writes it on the frame a spot is opened and again on
        /// every frame the painter holds it (<c>existing.team = team</c>), from
        /// <c>PlayerAvatar.team</c> — which the wave-1 fan-out keeps in step with the
        /// replicated <c>Health.team</c>. A spot therefore corrects itself within one frame
        /// of a team change without a listener, and a released spot lingering under a stale
        /// team can only mis-address a HUD icon for the rest of its linger.</para>
        ///
        /// <para><b>THE DAY A BOT READS A SPOT, THIS IS WRONG.</b> Presentation carries the
        /// promise that the simulation cannot see it; giving <c>BotWorldView</c> or a mortar
        /// AI a spot query makes this field an input to targeting, at which point it is
        /// SimConfig at minimum and needs its own replication story — the HUD is the only
        /// reason it costs nothing today.</para>
        /// </summary>
        [SimField(SimFieldClass.Presentation)]
        public Team team = Team.Alpha;

        [SimField(SimFieldClass.Presentation)]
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
