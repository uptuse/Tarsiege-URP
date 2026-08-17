using UnityEngine;
using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// Where a replicated fire cue's DIRECTION comes from, and therefore what it may draw.
    /// NEW AT v13.
    /// </summary>
    public enum FireCueAimSource : byte
    {
        /// <summary>
        /// Yaw only. Pre-v13 behaviour and the v13 fallback: the avatar's elevation is unknown,
        /// so the flash and the sound play and nothing directional does.
        /// </summary>
        YawOnly = 0,

        /// <summary>
        /// THIS peer authors the aim — the shooting owner watching its own unpredicted gun. Its
        /// camera rig is the real one, so the tracer is exact bar the server's spread.
        /// </summary>
        LocalAim = 1,

        /// <summary>
        /// Another peer authors the aim and its PITCH arrived on the wire (v13
        /// <c>AvatarBaselineFull.PitchUnits</c> / <c>AvatarStateDelta.PitchUnits</c>), so the
        /// proxy's camera rig — and the muzzle hanging off it — is posed at the shooter's real
        /// elevation.
        /// </summary>
        ReplicatedAim = 2
    }

    /// <summary>
    /// Presentation-only fire cue for an avatar whose weapon is stepped on ANOTHER peer.
    ///
    /// <para><b>Why this exists.</b> Only the server registers <c>AvatarGameplaySystem</c>, so
    /// <c>WeaponController.StepWeaponsAndActions</c> — and therefore <c>PostFire</c>'s muzzle flash
    /// and fire audio — runs on the server alone. In a real client/server match every client, the
    /// shooting owner included, saw and heard nothing when a hitscan weapon fired. This component
    /// restores the cue on the client without putting one new byte on the wire.</para>
    ///
    /// <para><b>The signal is already replicated.</b> <c>WeaponControllerState</c> is component 4 of
    /// the D-6 avatar baseline/delta (31 bytes), and <c>BaselineApplySystem</c> restores it onto
    /// every client-side avatar — owner and remote proxy alike. A shot is the only thing that
    /// advances <c>NextFireTick</c> (<c>WeaponController</c> sets it to
    /// <c>Deadline(executingTick, cooldownTicks)</c> immediately after a successful
    /// <c>TryFire</c>), so a strict increase in the restored value IS an authoritative shot. No new
    /// message, no new field, no new event type.</para>
    ///
    /// <para><b>One cue per observed advance, deliberately.</b> Snapshots go out every other tick
    /// (30 Hz) and the Chaingun's authored 0.083333 s interval is 5 ticks at 60 Hz, so at most one
    /// shot can fall between two consecutive snapshots and the count is exact for the reference
    /// hitscan weapon. A faster weapon, or a dropped delta — <c>StateDeltaRpc</c> is Unreliable —
    /// collapses several shots into one advance and this UNDERCOUNTS. That is chosen over
    /// reconstructing the count from the advance size: an advance larger than one cooldown is
    /// indistinguishable between "three shots in a row" and "one shot after a pause", and guessing
    /// wrong spawns muzzle flashes that never happened. <see cref="LastObservedAdvanceTicks"/>
    /// exposes the raw advance so a successor can do better with evidence.</para>
    ///
    /// <para><b>THE TRACER, AND WHY IT NOW DRAWS (v13).</b> A tracer needs a direction, and until
    /// v13 the aim direction was not on the wire — the baseline carried yaw
    /// (<c>HeadingDegrees</c>) only and no pitch at all, so a remote proxy's aim frame was
    /// <c>Euler(0, heading, 0)</c>. A tracer drawn along that vector was flat-wrong for every shot
    /// taken up or down a hill, which in a momentum shooter is most of them, and a wrong tracer
    /// reads worse than no tracer. This class named that as the next version bump's work and
    /// refused to guess.</para>
    ///
    /// <para>The bump landed. <c>PitchUnits</c> rides both the full baseline and the delta,
    /// <c>RemoteSnapshotPresenter</c> poses the proxy's camera rig from it, and
    /// <c>PrefabForge</c> parents the weapon <c>Muzzle</c> under that rig — so the muzzle's
    /// forward vector on a proxy IS the shooter's aim vector. The tracer resolves along it through
    /// <c>TracerPresentation</c>, the same visual the authoritative peer draws.
    /// <see cref="ResolveAimSource"/> is the gate, and it fails closed to
    /// <see cref="FireCueAimSource.YawOnly"/> — the exact pre-v13 flash-and-sound cue — whenever
    /// pitch has not arrived.</para>
    ///
    /// <para><b>What is still refused: an impact on a PLAYER.</b> The endpoint comes from a
    /// cosmetic client-side raycast (see <c>TracerPresentation.ResolveVisualEndPoint</c>), and it
    /// is not the authoritative hit: the server's ray carried a spread offset from the seeded RNG
    /// stream, which is not replicated, and it was resolved a few ticks earlier against
    /// uninterpolated colliders. On terrain and structures that disagreement is a few centimetres
    /// of dust and nobody can tell. On a PLAYER it would be a hit spark on a body that may not
    /// have been hit — a cue that answers the one question a duel actually turns on, and answers
    /// it from a guess. So the spark is drawn for everything except a
    /// <c>SurfaceKind.Character</c>, and damage numbers keep arriving the only honest way they
    /// can: as replicated health.</para>
    ///
    /// <para><b>Presentation only.</b> This component reads restored gameplay state and authored
    /// config; it writes none. It does not call <c>PlayerAvatar.MarkFired</c>, because that sets the
    /// <c>FiredRecently</c> targeting flag, which is gameplay. It never throws — a cue fault must
    /// not surface inside <c>BaselineApplySystem.Apply</c>'s rollback scope.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ReplicatedWeaponFireCue : MonoBehaviour
    {
        [SimField(SimFieldClass.Presentation)]
        WeaponController _weapons;
        [SimField(SimFieldClass.Presentation)]
        ViewmodelController _viewmodel;
        [SimField(SimFieldClass.Presentation)]
        PlayerAvatar _avatar;
        [SimField(SimFieldClass.Presentation)]
        PlayerInputRelay _relay;
        [SimField(SimFieldClass.Presentation)]
        bool _seeded;
        [SimField(SimFieldClass.Presentation)]
        ulong _lastNextFireTick;

        /// <summary>True once a first observation has latched. The seeding observation never cues.</summary>
        public bool IsSeeded => _seeded;

        /// <summary>Cues played since this component was added. Test/telemetry surface.</summary>
        public int PlayedCueCount { get; private set; }

        /// <summary>
        /// Observations that latched a value without cueing: the first one, and any that moved the
        /// deadline backwards (a respawn, or a full baseline that resets the weapon).
        /// </summary>
        public int LatchedWithoutCueCount { get; private set; }

        /// <summary>Ticks the deadline advanced on the most recent cueing observation.</summary>
        public ulong LastObservedAdvanceTicks { get; private set; }

        /// <summary>NEW AT v13. Cues that drew a tracer along a known aim vector.</summary>
        public int TracerCueCount { get; private set; }

        /// <summary>
        /// NEW AT v13. Cues that played flash and sound only because the aim direction was
        /// unavailable. In a healthy v13 session this is the count of shots fired by things that
        /// are not <c>PlayerAvatar</c>s, or by avatars still waiting on a first baseline — not the
        /// ordinary remote case, which is what it counted before the bump.
        /// </summary>
        public int DirectionlessCueCount { get; private set; }

        /// <summary>The aim source the most recent cue resolved. Test/telemetry surface.</summary>
        public FireCueAimSource LastAimSource { get; private set; }

        /// <summary>
        /// WHERE THE DIRECTION COMES FROM, as a pure function of two booleans. Locally-authored
        /// aim wins because a peer that produces the look input has the real rig and needs
        /// nothing from the wire; the replicated pitch is the answer for everyone else; and
        /// absent both, this returns <see cref="FireCueAimSource.YawOnly"/> — which is not a
        /// degraded tracer but NO tracer, because a yaw-only direction is a wrong one.
        /// </summary>
        /// <param name="aimIsLocallyAuthored">
        /// This peer drives this avatar's look (its <c>PlayerInputRelay</c> is enabled — the same
        /// question <c>ReplicatedBeamCue</c> asks, and the same one
        /// <c>NetworkPlayerOwnership</c> answers by disabling the relay on a proxy).
        /// </param>
        /// <param name="aimIsReplicated"><c>PlayerAvatar.HasReplicatedAimPitch</c>.</param>
        public static FireCueAimSource ResolveAimSource(
            bool aimIsLocallyAuthored, bool aimIsReplicated)
        {
            if (aimIsLocallyAuthored) return FireCueAimSource.LocalAim;
            return aimIsReplicated ? FireCueAimSource.ReplicatedAim : FireCueAimSource.YawOnly;
        }

        /// <summary>
        /// May this cue draw a tracer? Two independent refusals, kept separate so a failure names
        /// itself: an unknown direction (<see cref="FireCueAimSource.YawOnly"/>), and a weapon
        /// that has no tracer to draw. Only hitscan weapons do — a projectile is its own visible
        /// object and already replicates as a spawned entity, so drawing a streak to it would be
        /// a second, faster ghost of the same shot.
        /// </summary>
        public static bool TracerIsDrawable(FireCueAimSource aim, bool weaponIsHitscan) =>
            weaponIsHitscan && aim != FireCueAimSource.YawOnly;

        /// <summary>
        /// May this cue draw an impact spark at the tracer's endpoint? Everything
        /// <see cref="TracerIsDrawable"/> allows, EXCEPT against a character: the endpoint is a
        /// client-side approximation of a ray the server resolved with unreplicated spread, and a
        /// spark on a player body is a claim about the one thing this cue is not entitled to
        /// claim. See the class remarks.
        /// </summary>
        public static bool ImpactIsDrawable(
            FireCueAimSource aim, bool weaponIsHitscan, bool hitSomething, SurfaceKind surface) =>
            TracerIsDrawable(aim, weaponIsHitscan) &&
            hitSomething &&
            surface != SurfaceKind.Character;

        /// <summary>
        /// Feed one restored <see cref="WeaponControllerState"/>. Returns true when this
        /// observation was an authoritative shot and a cue was played.
        /// </summary>
        public bool Observe(in WeaponControllerState state)
        {
            ulong next = state.NextFireTick;

            if (!_seeded)
            {
                _seeded = true;
                _lastNextFireTick = next;
                LatchedWithoutCueCount++;
                return false;
            }

            if (next <= _lastNextFireTick)
            {
                // Equal: no shot since the last snapshot. Lower: the deadline was reset behind us
                // by a respawn or a full baseline. Re-latch either way and stay silent.
                if (next < _lastNextFireTick) LatchedWithoutCueCount++;
                _lastNextFireTick = next;
                return false;
            }

            LastObservedAdvanceTicks = next - _lastNextFireTick;
            _lastNextFireTick = next;
            PlayCue();
            PlayedCueCount++;
            return true;
        }

        void PlayCue()
        {
            if (_weapons == null) _weapons = GetComponent<WeaponController>();
            if (_weapons == null) return;

            WeaponDefinition def = _weapons.Current;
            if (def == null) return;

            if (_viewmodel == null) _viewmodel = GetComponent<ViewmodelController>();

            // Same muzzle selection PostFire uses, so the replicated cue and the locally stepped
            // one come out of the same barrel rather than drifting apart.
            Transform flashAt = _viewmodel != null && _viewmodel.MuzzleVisual != null
                ? _viewmodel.MuzzleVisual
                : _weapons.muzzle;

            if (def.muzzleFlashPrefab != null && flashAt != null)
            {
                GameObject fx = ObjectPool.Rent(
                    def.muzzleFlashPrefab, flashAt.position, flashAt.rotation);
                if (fx != null) ObjectPool.ReturnAfter(fx, 0.5f);
            }

            // Spatialized on the shooter's own AudioSource by the presentation installer, which is
            // exactly what a third party needs to locate the gun by ear.
            RuntimePresentationHooks.WeaponAudio?.Invoke(_weapons, def);

            PlayDirectionalCue(def);
        }

        /// <summary>
        /// The v13 half: the streak, and the dust where it lands. Every dereference is guarded and
        /// every refusal is counted, so a proxy missing an avatar, a rig or a muzzle degrades to
        /// the pre-v13 flash-and-sound rather than to an exception inside a cue.
        /// </summary>
        void PlayDirectionalCue(WeaponDefinition def)
        {
            if (_avatar == null) _avatar = GetComponent<PlayerAvatar>();
            if (_relay == null) _relay = GetComponent<PlayerInputRelay>();

            FireCueAimSource aim = ResolveAimSource(
                _relay != null && _relay.isActiveAndEnabled,
                _avatar != null && _avatar.HasReplicatedAimPitch);
            LastAimSource = aim;

            var hitscan = def as HitscanWeaponDef;
            Transform muzzle = _weapons.muzzle;
            if (!TracerIsDrawable(aim, hitscan != null) || muzzle == null)
            {
                DirectionlessCueCount++;
                return;
            }

            DrawTracer(hitscan, muzzle, aim);
            TracerCueCount++;
        }

        /// <summary>
        /// Separated so the whole render-touching body sits behind one gate. A dedicated server
        /// never reaches <see cref="Observe"/> at all (<c>NetworkPlayerOwnership</c> returns early
        /// for the server), but this class is compiled unconditionally — it must be, or a prefab
        /// the server spawns would carry a missing script — so the FX path is excluded explicitly
        /// rather than by reachability.
        /// </summary>
        void DrawTracer(HitscanWeaponDef hitscan, Transform muzzle, FireCueAimSource aim)
        {
#if !UNITY_SERVER
            // The cosmetic origin, the same split FireContext.VisualOrigin makes — except that the
            // first-person barrel is only the right object for the peer looking down its sights.
            // An observer sees this shooter's third-person body, so a proxy's streak leaves the
            // muzzle node on the (now pitched) camera rig instead of a hidden viewmodel.
            if (_viewmodel == null) _viewmodel = GetComponent<ViewmodelController>();
            Vector3 from =
                aim == FireCueAimSource.LocalAim &&
                _viewmodel != null && _viewmodel.MuzzleVisual != null
                    ? _viewmodel.MuzzleVisual.position
                    : muzzle.position;

            Vector3 to = TracerPresentation.ResolveVisualEndPoint(
                muzzle.position,
                muzzle.forward,
                hitscan.range,
                transform.root,
                out Collider hit,
                out Vector3 normal);

            TracerPresentation.Spawn(from, to, hitscan.tracerFxName);

            SurfaceKind surface = ImpactPresentation.Classify(hit);
            if (!ImpactIsDrawable(aim, weaponIsHitscan: true, hitSomething: hit != null, surface))
                return;

            ImpactPresentation.Spawn(
                new ImpactContext(
                    to, normal, muzzle.forward * Mathf.Max(1f, hitscan.damage),
                    hitscan.damage, _avatar != null ? _avatar.team : Team.Alpha, surface, hit),
                hitscan.impactFxName);
#endif
        }
    }
}
