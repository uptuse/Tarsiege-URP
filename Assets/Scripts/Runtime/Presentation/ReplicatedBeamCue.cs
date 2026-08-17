// Excluded from dedicated-server builds wholesale: the class is runtime-installed
// (never serialized on a prefab, so no missing-script risk), its only installer sits
// inside WeaponController's own !UNITY_SERVER block, and its AudioSource/AudioClip
// members are the one thing that made Tarsiege.Runtime retain UnityEngine.AudioModule —
// which the server managed-closure prune correctly refuses (PlayerBuilder fail-closed).
#if !UNITY_SERVER
using UnityEngine;
using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>What a beam cue is permitted to show this frame, and why.</summary>
    public enum BeamCueReason : byte
    {
        /// <summary>No beam weapon selected, or the trigger is not held.</summary>
        Idle = 0,

        /// <summary>This peer steps the weapon itself and already draws the line; stand down.</summary>
        SteppedLocally = 1,

        /// <summary>This peer authors the aim, so the line it draws is the real one.</summary>
        LocalAim = 2,

        /// <summary>
        /// The beam is on, but its DIRECTION is not replicated. Sound only — see the class
        /// remarks for why a guessed line is worse than none.
        ///
        /// <para>NOT DEAD, and deliberately kept. Since v13 this is no longer the ordinary remote
        /// case — it is the DEGRADED one: a proxy whose avatar has not yet received a baseline
        /// carrying pitch, or a beam wielder that is not a <c>PlayerAvatar</c> at all (a turret,
        /// a vehicle gun). <see cref="ReplicatedBeamCue.DirectionlessActivationCount"/> should now
        /// read zero in a healthy v13 session, which makes it a live regression detector rather
        /// than the launch-gap meter it started as.</para>
        /// </summary>
        RemoteNoDirection = 3,

        /// <summary>
        /// NEW AT v13. Another peer authors this aim, and its PITCH arrived on the wire, so the
        /// line drawn along (heading, pitch) is the wielder's real one rather than a horizon-flat
        /// guess. Sound and line.
        /// </summary>
        RemoteReplicatedAim = 4
    }

    /// <summary>The decision, as data. Pure, so it is provable without a render path.</summary>
    public readonly struct BeamCueState
    {
        public readonly bool Active;
        public readonly bool LineVisible;
        public readonly bool AudioLooping;
        public readonly BeamCueReason Reason;

        public BeamCueState(bool active, bool lineVisible, bool audioLooping, BeamCueReason reason)
        {
            Active = active;
            LineVisible = lineVisible;
            AudioLooping = audioLooping;
            Reason = reason;
        }

        public static readonly BeamCueState Idle =
            new BeamCueState(false, false, false, BeamCueReason.Idle);
    }

    /// <summary>
    /// Presentation-only cue for a HELD BEAM — repair tool, ELF, targeting laser.
    ///
    /// <para><b>Why the shot cue cannot cover this.</b> <c>ReplicatedWeaponFireCue</c> derives a
    /// remote muzzle flash from a strict increase in <c>WeaponControllerState.NextFireTick</c>,
    /// because a shot is the only thing that advances it. A beam advances NOTHING:
    /// <c>WeaponController.StepWeaponsAndActions</c> takes the beam branch and returns before the
    /// fire gate, so <c>NextFireTick</c> never moves however long the trigger is held, and the
    /// weapon's authored <c>fireInterval</c> is dead configuration for these three assets. A
    /// continuous weapon needs a LEVEL, not an edge.</para>
    ///
    /// <para><b>The level is already replicated.</b> <c>FireHeld</c> is bit 0 of the flag byte in
    /// the same 31-byte <c>WeaponControllerState</c> — component 4 of the D-6 avatar baseline —
    /// and <c>Slot</c> plus the loadout the client already holds names the weapon.
    /// <c>BaselineApplySystem</c> restores both onto every client-side avatar, owner and remote
    /// proxy alike, so "that player's repair beam is ON, and it is the repair tool" costs zero new
    /// protocol bytes. v12 is untouched. This component reads that restored level straight off the
    /// live <c>WeaponController</c> rather than through a network call site, which is why it needs
    /// no wiring in the networking layer and works identically offline.</para>
    ///
    /// <para><b>THE REMOTE LINE, AND WHY IT NOW DRAWS (v13).</b> A beam is a line, and a line
    /// needs a direction. Until v13 the aim direction did not replicate in this direction —
    /// <c>PlayerCommand</c> carried <c>PitchDegrees</c> client-to-SERVER, but the baseline carried
    /// yaw (<c>HeadingDegrees</c>) alone, so a remote proxy's aim frame was
    /// <c>Euler(0, heading, 0)</c>. A 15 m repair beam drawn along that forward vector pointed at
    /// the horizon while its wielder was aiming down at a generator, and unlike a tracer it stayed
    /// wrong for as long as the trigger was held. This class refused it and took the sustained
    /// AUDIO alone, which is position-only and true.</para>
    ///
    /// <para>v13 put <c>PitchUnits</c> on <c>AvatarBaselineFull</c> and <c>AvatarStateDelta</c>,
    /// and <c>RemoteSnapshotPresenter</c> poses the proxy's camera rig from it. The muzzle hangs
    /// off that rig, so <c>_weapons.muzzle.forward</c> on a proxy is now the wielder's real aim
    /// vector rather than a flattened one — the line resolves through the SAME
    /// <c>BeamWeaponDef.ResolveVisualEndPoint</c> the wielder's own peer uses, and ends where the
    /// beam ends. The refusal survives as <see cref="BeamCueReason.RemoteNoDirection"/> for the
    /// case that still deserves it: an avatar with no replicated pitch yet, or a wielder that is
    /// not a <c>PlayerAvatar</c>. What was the launch gap is now the fallback.</para>
    ///
    /// <para>The honest residual: the proxy's rig is interpolated six ticks behind
    /// (<c>RemoteSnapshotBuffer.InterpolationDelayTicks</c>) and its pitch is quantized to 1/256°.
    /// The line is therefore a hair late and a hair coarse — which is what every other remote
    /// visual in this game already is, and is a different thing from being wrong.</para>
    ///
    /// <para><b>The wielder's own beam is drawn in full, immediately.</b> Firing is unpredicted, so
    /// the EFFECT — the heal, the drain, the paint — happens on the server and arrives as
    /// replicated health and energy. The LINE is a §C5 layer-2b local cue keyed to the player's own
    /// input, and it is resolved through <c>BeamWeaponDef.ResolveVisualEndPoint</c>: the same query
    /// the authoritative tick uses, so the line ends where the beam ends rather than at a second,
    /// drifting approximation. It renders no number and decides no outcome.</para>
    ///
    /// <para><b>Presentation only, and never fatal.</b> It reads restored gameplay state and
    /// authored config and writes none. Every dereference is guarded; a missing audio device,
    /// viewmodel or muzzle degrades to silence rather than to an exception.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ReplicatedBeamCue : MonoBehaviour
    {
        [SimField(SimFieldClass.Presentation)]
        WeaponController _weapons;
        [SimField(SimFieldClass.Presentation)]
        PlayerInputRelay _relay;
        [SimField(SimFieldClass.Presentation)]
        ViewmodelController _viewmodel;
        [SimField(SimFieldClass.Presentation)]
        PlayerAvatar _avatar;
        [SimField(SimFieldClass.Presentation)]
        LineRenderer _line;
        [SimField(SimFieldClass.Presentation)]
        AudioSource _audio;
        [SimField(SimFieldClass.Presentation)]
        BeamCueState _state;

        /// <summary>The most recent decision. Test and §C13 telemetry surface.</summary>
        public BeamCueState State => _state;

        /// <summary>Off-to-on transitions observed since this component was added.</summary>
        public int ActivationCount { get; private set; }

        /// <summary>
        /// Activations that produced sound but no line because the direction was not replicated.
        ///
        /// <para>SEMANTICS CHANGED AT v13, and the counter was kept rather than deleted precisely
        /// so the change is measurable. Pre-v13 this counted EVERY remote activation and was the
        /// size of the launch gap. Post-v13 a remote activation carries pitch and draws its line,
        /// so in a healthy session this must stay ZERO: a nonzero reading now means a proxy is
        /// running without replicated pitch — an unbaselined avatar, or a beam wielder that is not
        /// a <c>PlayerAvatar</c>. It has gone from a gap meter to a regression detector.</para>
        /// </summary>
        public int DirectionlessActivationCount { get; private set; }

        /// <summary>
        /// NEW AT v13. Activations that drew a real line from a REPLICATED aim — the ones that
        /// were silent-and-lineless before the bump. The positive half of the same measurement.
        /// </summary>
        public int ReplicatedAimActivationCount { get; private set; }

        /// <summary>
        /// THE WHOLE DECISION, as a pure function of five inputs — no component, no scene, no
        /// render path. Every rule this class exists to enforce is provable here.
        /// </summary>
        /// <param name="beam">The selected weapon, if it is a beam; null otherwise.</param>
        /// <param name="fireHeld">The replicated held-trigger level (WeaponControllerState bit 0).</param>
        /// <param name="aimIsLocallyAuthored">
        /// True when THIS peer produces this avatar's look input, so its pitch is real rather than
        /// anything reconstructed.
        /// </param>
        /// <param name="steppedLocally">
        /// True when this peer's own weapon step is already drawing the beam (offline, listen
        /// host). The line is suppressed to avoid a second one on top of it; the audio is not,
        /// because the locally-stepped beam branch plays none.
        /// </param>
        /// <param name="aimIsReplicated">
        /// NEW AT v13. True when this avatar's aim PITCH arrived on the wire
        /// (<c>PlayerAvatar.HasReplicatedAimPitch</c>), so its camera rig — and therefore its
        /// muzzle — is posed at the wielder's real elevation. Only consulted when the aim is not
        /// locally authored; a peer that authors the aim never needs the wire's copy of it.
        /// </param>
        public static BeamCueState Evaluate(
            BeamWeaponDef beam,
            bool fireHeld,
            bool aimIsLocallyAuthored,
            bool steppedLocally,
            bool aimIsReplicated = false)
        {
            if (beam == null || !fireHeld) return BeamCueState.Idle;

            if (steppedLocally)
                return new BeamCueState(true, false, true, BeamCueReason.SteppedLocally);

            if (aimIsLocallyAuthored)
                return new BeamCueState(true, true, true, BeamCueReason.LocalAim);

            return aimIsReplicated
                ? new BeamCueState(true, true, true, BeamCueReason.RemoteReplicatedAim)
                : new BeamCueState(true, false, true, BeamCueReason.RemoteNoDirection);
        }

        /// <summary>
        /// Feed one evaluated decision and latch the transition counters. Separated from
        /// <see cref="LateUpdate"/> so a test can drive the state machine directly.
        /// </summary>
        public BeamCueState Observe(
            BeamWeaponDef beam,
            bool fireHeld,
            bool aimIsLocallyAuthored,
            bool steppedLocally,
            bool aimIsReplicated = false)
        {
            BeamCueState next = Evaluate(
                beam, fireHeld, aimIsLocallyAuthored, steppedLocally, aimIsReplicated);

            if (next.Active && !_state.Active)
            {
                ActivationCount++;
                if (!next.LineVisible && next.Reason == BeamCueReason.RemoteNoDirection)
                    DirectionlessActivationCount++;
                else if (next.Reason == BeamCueReason.RemoteReplicatedAim)
                    ReplicatedAimActivationCount++;
            }

            _state = next;
            return next;
        }

        void Awake()
        {
            _weapons = GetComponent<WeaponController>();
            _relay = GetComponent<PlayerInputRelay>();
            _viewmodel = GetComponent<ViewmodelController>();
            _avatar = GetComponent<PlayerAvatar>();
        }

        /// <summary>
        /// LateUpdate, not Update: the viewmodel and camera rig have already been posed for this
        /// frame, so the line starts at the barrel where it is now rather than where it was.
        /// </summary>
        void LateUpdate()
        {
            if (_weapons == null) _weapons = GetComponent<WeaponController>();
            if (_weapons == null) return;

            var beam = _weapons.Current as BeamWeaponDef;

            // The aim gate. A disabled relay is precisely how NetworkPlayerOwnership marks an
            // avatar this peer does not drive (`_input.enabled = ownsPresentation`), so asking the
            // relay asks the same question the networking layer already answered — without this
            // assembly referencing it, which the asmdef ladder forbids anyway.
            if (_relay == null) _relay = GetComponent<PlayerInputRelay>();
            bool localAim = _relay != null && _relay.isActiveAndEnabled;

            // v13. Asking the AVATAR rather than the networking layer keeps this assembly below
            // Tarsiege.Networking on the asmdef ladder, exactly as the relay question above does.
            // A wielder that is not a PlayerAvatar — a turret, a vehicle gun — answers false and
            // falls back to the pre-v13 audio-only remote cue, which is the correct answer for it:
            // nothing replicates its elevation either.
            if (_avatar == null) _avatar = GetComponent<PlayerAvatar>();
            bool replicatedAim = _avatar != null && _avatar.HasReplicatedAimPitch;

            BeamCueState state = Observe(
                beam, _weapons.FireHeld, localAim, _weapons.BeamLineActive, replicatedAim);

            ApplyLine(beam, state);
            ApplyAudio(beam, state);
        }

        void ApplyLine(BeamWeaponDef beam, in BeamCueState state)
        {
            if (!state.LineVisible)
            {
                if (_line != null && _line.enabled) _line.enabled = false;
                return;
            }

            Transform aim = _weapons.muzzle != null ? _weapons.muzzle : transform;
            if (_viewmodel == null) _viewmodel = GetComponent<ViewmodelController>();

            // Cosmetic origin at the VISIBLE barrel, authoritative origin at the muzzle node —
            // the same split FireContext.VisualOrigin makes, and for the same reason: the
            // authoritative muzzle sits at screen centre on the camera rig.
            //
            // v13: the viewmodel barrel is the FIRST-PERSON one, and on a remote proxy it is the
            // wrong object AND a hidden one — the observer sees that player's third-person body.
            // A proxy's line therefore starts at the muzzle node on the (now correctly pitched)
            // camera rig, which sits at eye height on the aim vector. Slightly high on the
            // silhouette, never detached from it.
            Vector3 from =
                state.Reason != BeamCueReason.RemoteReplicatedAim &&
                _viewmodel != null && _viewmodel.MuzzleVisual != null
                    ? _viewmodel.MuzzleVisual.position
                    : aim.position;
            Vector3 to = beam.ResolveVisualEndPoint(
                aim.position, aim.forward, _weapons.gameObject);

            if (_line == null) _line = CreateLine();
            if (_line == null) return;

            bool visible = (to - from).sqrMagnitude > 0.01f;
            _line.enabled = visible;
            if (!visible) return;

            _line.SetPosition(0, from);
            _line.SetPosition(1, to);
            _line.startColor = beam.beamColor;
            _line.endColor = beam.beamColor;
            Material mat = _line.material;
            if (mat == null) return;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", beam.beamColor);
            else if (mat.HasProperty("_Color")) mat.SetColor("_Color", beam.beamColor);
        }

        void ApplyAudio(BeamWeaponDef beam, in BeamCueState state)
        {
            var clip = state.AudioLooping && beam != null ? beam.fireSound as AudioClip : null;

            if (clip == null)
            {
                if (_audio != null && _audio.isPlaying) _audio.Stop();
                return;
            }

            if (_audio == null) _audio = CreateAudio();
            if (_audio == null) return;

            // A DEDICATED source, not the shooter's shared one. PlayWeaponAudio's PlayOneShot
            // path uses that source for every other weapon, and a looping clip assigned there
            // would be cut short — or left running — by any impulse the same avatar plays.
            if (_audio.clip != clip)
            {
                _audio.clip = clip;
                _audio.Stop();
            }
            if (!_audio.isPlaying) _audio.Play();
        }

        LineRenderer CreateLine()
        {
            var go = new GameObject("BeamCueLine");
            go.transform.SetParent(transform, false);
            var line = go.AddComponent<LineRenderer>();
            line.positionCount = 2;
            line.startWidth = 0.08f;
            line.endWidth = 0.04f;
            line.useWorldSpace = true;
            line.enabled = false;

            Shader shader = UrpShaders.Find(UrpShaders.Unlit);
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader != null) line.material = new Material(shader);
            return line;
        }

        AudioSource CreateAudio()
        {
            var go = new GameObject("BeamCueAudio");
            go.transform.SetParent(transform, false);
            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = true;
            // Fully spatialized: a third party locating a repairman by ear is the entire
            // remaining value of this cue once the line is refused.
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.maxDistance = 40f;
            return source;
        }

        void OnDisable()
        {
            _state = BeamCueState.Idle;
            if (_line != null) _line.enabled = false;
            if (_audio != null && _audio.isPlaying) _audio.Stop();
        }
    }
}
#endif
