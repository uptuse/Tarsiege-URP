using Tarsiege.Simulation;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tarsiege.Networking
{
    /// <summary>Why a remote impact cue did or did not draw. One reason per despawn.</summary>
    public enum ImpactCueRefusal : byte
    {
        /// <summary>Draw it. The projectile was alive here and the server ended it.</summary>
        None = 0,

        /// <summary>
        /// A despawn callback with no matching spawn on this peer. Nothing was ever
        /// watched, so there is nothing to end.
        /// </summary>
        NeverSpawned = 1,

        /// <summary>
        /// The session itself is going away — <c>Shutdown()</c>, a dropped connection,
        /// application quit, or play-mode exit. NGO despawns EVERY spawned object on that
        /// path, so without this branch a disconnect is a full-map explosion volley.
        /// </summary>
        SessionEnding = 2,

        /// <summary>
        /// The scene holding the projectile is being unloaded, which destroys the
        /// instance and reaches <c>OnNetworkDespawn</c> through
        /// <c>NetworkObject.OnDestroy</c> while the NetworkManager is still fully live.
        /// The same volley, on a scene transition instead of a disconnect.
        /// </summary>
        SceneUnloading = 3,

        /// <summary>
        /// This peer IS the one that detonated it and already ran
        /// <c>Projectile.SpawnImpactCue</c> — a listen host would otherwise draw two
        /// explosions, and a dedicated server would load FX prefabs it never renders.
        /// </summary>
        LocalAuthority = 4,

        /// <summary>The prefab authored no explosion FX name. Nothing to draw.</summary>
        NoAuthoredEffect = 5
    }

    /// <summary>
    /// The remote half of a projectile's detonation: the explosion a peer that did NOT
    /// detonate it gets to see and hear.
    ///
    /// <para><b>The gap this closes.</b> <c>Projectile.Detonate</c> /
    /// <c>DetonateBound</c> call <c>SpawnImpactCue</c> inline, on the peer running the
    /// tick. With a listen host that peer is also a renderer, which is why the hole never
    /// showed in host-mode play; on a DEDICATED server it is the only peer that runs the
    /// tick and it renders nothing, so in a real match every explosion from every
    /// projectile happened where nobody could see it. Damage arrived, impulse arrived, the
    /// blast did not.</para>
    ///
    /// <para><b>Zero protocol bytes, on purpose.</b> The signal is the despawn NGO already
    /// sends: <c>PooledEntityLifecycleBackend.TryDespawn</c> ends a detonated projectile
    /// through <c>NetworkObject.Despawn</c>, and every client turns that into
    /// <see cref="OnNetworkDespawn"/> on its own copy. v12 is untouched, this class holds
    /// no NetworkVariable and declares no RPC, so it adds nothing to any message table and
    /// nothing to the wire. It is the same trade <c>NetworkTransform</c> makes on these
    /// prefabs — engine traffic, outside our protocol.</para>
    ///
    /// <para><b>Why a despawn is not automatically a detonation.</b> A despawn is the
    /// end of an object, and objects end for reasons that are not explosions. NGO despawns
    /// EVERYTHING on shutdown, on a dropped connection, on application quit, and on a
    /// scene unload — hundreds of objects in one frame. Firing a cue per despawn would
    /// turn every disconnect into a map-wide volley. <see cref="Evaluate"/> is that
    /// refusal, written as a pure function so each branch is provable without a session:
    /// <see cref="ImpactCueRefusal.SessionEnding"/> reads
    /// <c>NetworkManager.ShutdownInProgress</c> (NGO sets it before
    /// <c>DespawnAndDestroyNetworkObjects</c> and clears it only after, so it is true for
    /// the whole teardown sweep, including <c>OnApplicationQuit</c> which sets it by
    /// hand), and <see cref="ImpactCueRefusal.SceneUnloading"/> reads
    /// <c>gameObject.scene.isLoaded</c>, because a scene unload destroys the instance
    /// while the manager is still listening and <c>ShutdownInProgress</c> is false — the
    /// one teardown the shutdown flag does not cover.</para>
    ///
    /// <para><b>THE NAMED RESIDUAL: a server-side session reset.</b>
    /// <c>PooledEntityLifecycleBackend.TryResetSession</c> despawns every live instance in
    /// a loop. On the SERVER (and therefore on a listen host, via
    /// <see cref="ImpactCueRefusal.LocalAuthority"/>) that is refused. On a REMOTE client
    /// it is not, and cannot be: a server-initiated despawn is a server-initiated despawn,
    /// and no free signal distinguishes it from a detonation without spending protocol
    /// bytes. What holds it shut today is that the reset has exactly one production call
    /// site — the <c>SimulationSessionCapabilities</c> constructor, which runs while
    /// building the session, before a projectile can exist. A second call site added later
    /// would need a despawn REASON on the wire, which is a protocol change and a separate
    /// piece of work. Stated, not hidden.</para>
    ///
    /// <para><b>Where the explosion lands.</b> The last position the authority actually
    /// sent, via <c>NetworkTransform.GetSpaceRelativePosition(true)</c> — not
    /// <c>transform.position</c>, which with <c>Interpolate</c> on is a smoothed value
    /// still walking toward that state and would put the blast several metres short.
    /// Even the authoritative state lags the true impact point by the tick in which the
    /// detonation happened, because the despawn is issued inside that same tick and
    /// NetworkTransform's last send was the previous one: expect roughly one tick of
    /// travel, about 1.5 m for a spinfusor disc. Closing that costs an impact position on
    /// the wire, which this piece deliberately does not spend.</para>
    ///
    /// <para><b>What it draws.</b> <c>Projectile.explosionFxName</c> off the same prefab —
    /// the projectile's own authored effect, which is why a disc reads as a disc blast and
    /// a bomb as a bomb blast with no new content and no new data. Audio comes free and
    /// correct: the FX prefabs are forged with a fully spatialized <c>AudioSource</c> set
    /// to play on awake (<c>PrefabForge</c>), so <c>FxUtil.Spawn</c> gives the remote cue
    /// the same rolloff the local one has. No relevance system, no second audio path.
    /// The one honest difference from the detonating peer: that peer runs the cue through
    /// <c>ImpactPresentation</c>, which swaps the effect by SURFACE and energy, and a
    /// remote client knows neither — it has no hit collider. It draws the projectile's
    /// authored effect instead of the surface-specific one.</para>
    ///
    /// <para><b>Server builds compile it.</b> The class is unconditional and lives in
    /// <c>Tarsiege.Networking</c>, which carries no <c>UNITY_SERVER</c> define
    /// constraint — a class stripped from the server would leave a missing script on a
    /// prefab the server spawns, which is a player-fatal, not a saving. Only the body that
    /// touches FX prefabs is gated out of a server build; the decision and its counters
    /// are identical on every platform.</para>
    ///
    /// <para><b>Presentation only, and never fatal.</b> It reads replicated transform
    /// state and one authored string, writes nothing, decides no outcome and renders no
    /// number. Every dereference is guarded; a missing FX prefab degrades to
    /// <c>FxUtil</c>'s warn-once no-op.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ReplicatedImpactCue : NetworkBehaviour
    {
        /// <summary>
        /// Matches <c>ImpactPresentation.Spawn</c>'s default when no surface response
        /// profile resolves, and <c>HomingMissile</c>'s inline detonation cue. The FX
        /// prefabs also enforce their own floor through <c>FxUtil.MinimumLifetime</c>, so
        /// this is a lower bound rather than the final number.
        /// </summary>
        const float CueLifetimeSeconds = 3f;

        /// <summary>
        /// Lifts the effect off the surface by the same 3 cm
        /// <c>ImpactPresentation.Spawn</c> uses, so a remote blast does not z-fight
        /// terrain the way an exactly-coincident one would.
        /// </summary>
        const float SurfaceOffsetMetres = 0.03f;

        [SimField(SimFieldClass.Presentation)]
        bool _sawNetworkSpawn;

        /// <summary>Remote cues actually drawn since the last subsystem reset.</summary>
        public static int PlayedCount { get; private set; }

        /// <summary>Despawns that were refused, for any reason.</summary>
        public static int RefusedCount { get; private set; }

        /// <summary>
        /// Refusals attributable to a TEARDOWN — the volley this component exists to not
        /// produce. Separated from <see cref="RefusedCount"/> because "we suppressed 312
        /// explosions on disconnect" is the measurable claim, and the other refusals are
        /// ordinary bookkeeping.
        /// </summary>
        public static int TeardownRefusalCount { get; private set; }

        /// <summary>The most recent refusal. Test and §C13 telemetry surface.</summary>
        public static ImpactCueRefusal LastRefusal { get; private set; }

        /// <summary>
        /// Domain reload is disabled, so these counters would otherwise carry the previous
        /// play session's totals into the next one — the same trap <c>FxUtil</c> and
        /// <c>ImpactPresentation</c> document about their own statics.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void ResetCounters()
        {
            PlayedCount = 0;
            RefusedCount = 0;
            TeardownRefusalCount = 0;
            LastRefusal = ImpactCueRefusal.None;
        }

        /// <summary>
        /// THE WHOLE DECISION, as a pure function of six booleans — no component, no
        /// session, no render path. Every rule this class exists to enforce is provable
        /// here.
        ///
        /// <para>The teardown branches come FIRST, ahead of
        /// <see cref="ImpactCueRefusal.LocalAuthority"/>, so a server tearing down reports
        /// the teardown rather than its role: the counter that matters is "how many
        /// explosions did we suppress on the way out", and it has to mean the same thing
        /// on every peer.</para>
        /// </summary>
        /// <param name="sawNetworkSpawn">
        /// True when THIS peer saw the object spawn. A despawn without one is a callback
        /// for something this peer never watched.
        /// </param>
        /// <param name="sessionLive">A NetworkManager exists and is listening.</param>
        /// <param name="sessionShuttingDown">
        /// <c>NetworkManager.ShutdownInProgress</c>. True for the whole of NGO's teardown
        /// despawn sweep.
        /// </param>
        /// <param name="sceneLoaded">
        /// The scene holding the instance is valid and still loaded. False while it is
        /// being unloaded, which is the teardown the shutdown flag misses.
        /// </param>
        /// <param name="isServer">
        /// True when this peer runs the authoritative tick and therefore already spawned
        /// the cue inline.
        /// </param>
        /// <param name="hasAuthoredEffect">The prefab named an explosion FX.</param>
        public static ImpactCueRefusal Evaluate(
            bool sawNetworkSpawn,
            bool sessionLive,
            bool sessionShuttingDown,
            bool sceneLoaded,
            bool isServer,
            bool hasAuthoredEffect)
        {
            if (!sawNetworkSpawn) return ImpactCueRefusal.NeverSpawned;
            if (!sessionLive || sessionShuttingDown) return ImpactCueRefusal.SessionEnding;
            if (!sceneLoaded) return ImpactCueRefusal.SceneUnloading;
            if (isServer) return ImpactCueRefusal.LocalAuthority;
            if (!hasAuthoredEffect) return ImpactCueRefusal.NoAuthoredEffect;
            return ImpactCueRefusal.None;
        }

        /// <summary>
        /// Feed one decision, latch the counters, and report whether the caller should
        /// draw. Separated from <see cref="OnNetworkDespawn"/> so a test can drive the
        /// counters — including the volley case — without a live session.
        /// </summary>
        public static bool Accept(ImpactCueRefusal refusal)
        {
            if (refusal == ImpactCueRefusal.None)
            {
                PlayedCount++;
                return true;
            }

            RefusedCount++;
            LastRefusal = refusal;
            if (refusal == ImpactCueRefusal.SessionEnding ||
                refusal == ImpactCueRefusal.SceneUnloading)
                TeardownRefusalCount++;
            return false;
        }

        public override void OnNetworkSpawn()
        {
            // Pooled on the server: the same GameObject is rented, spawned, despawned and
            // rented again, so this flag is set per spawn rather than once per instance.
            _sawNetworkSpawn = true;
        }

        public override void OnNetworkDespawn()
        {
            bool sawSpawn = _sawNetworkSpawn;
            _sawNetworkSpawn = false;

            var manager = NetworkManager;
            Scene scene = gameObject.scene;
            string effect = AuthoredEffectName();

            ImpactCueRefusal refusal = Evaluate(
                sawSpawn,
                manager != null && manager.IsListening,
                manager == null || manager.ShutdownInProgress,
                scene.IsValid() && scene.isLoaded,
                manager != null && manager.IsServer,
                !string.IsNullOrEmpty(effect));

            if (!Accept(refusal)) return;
            Play(effect);
        }

        /// <summary>
        /// The projectile's own authored explosion, read off the same prefab. Two shapes
        /// carry it — <c>Projectile</c> and <c>HomingMissile</c> are separate components
        /// with the same field — and neither is required, so a prefab that grows this
        /// component without one degrades to <see cref="ImpactCueRefusal.NoAuthoredEffect"/>
        /// rather than to a null spawn.
        /// </summary>
        string AuthoredEffectName()
        {
            var projectile = GetComponent<Projectile>();
            if (projectile != null && !string.IsNullOrEmpty(projectile.explosionFxName))
                return projectile.explosionFxName;

            var missile = GetComponent<HomingMissile>();
            if (missile != null && !string.IsNullOrEmpty(missile.explosionFxName))
                return missile.explosionFxName;

            return null;
        }

        /// <summary>
        /// Draws and sounds the blast at the last pose the authority actually sent.
        ///
        /// <para>The rotation is the projectile's, reversed. <c>Projectile</c> aims the
        /// transform down its velocity vector every tick, and
        /// <c>ImpactPresentation.Spawn</c> orients an impact by <c>LookRotation(normal)</c>
        /// — for a projectile that ran into a surface, the surface normal is roughly the
        /// reverse of the direction it was travelling. It is an approximation and it is
        /// only ever cosmetic: the radial explosion prefabs barely read it, and the
        /// directional spark effect reads it the right way round. A projectile detonating
        /// on a fuse rather than an impact has no normal to approximate, and gets its last
        /// heading — which is exactly as meaningful as any other choice for an airburst.
        /// </para>
        /// </summary>
        void Play(string effect)
        {
#if !UNITY_SERVER
            Vector3 position = transform.position;
            Quaternion rotation = transform.rotation;

            var sync = GetComponent<NetworkTransform>();
            if (sync != null)
            {
                position = sync.GetSpaceRelativePosition(true);
                rotation = sync.GetSpaceRelativeRotation(true);
            }

            Vector3 normal = rotation * Vector3.back;
            FxUtil.Spawn(
                effect,
                position + normal * SurfaceOffsetMetres,
                Quaternion.LookRotation(normal),
                CueLifetimeSeconds);
#endif
        }
    }
}
