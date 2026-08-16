using UnityEngine;
using Tarsiege.Simulation;

namespace Tarsiege
{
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
    /// <para><b>What this deliberately does NOT show: the tracer and the impact.</b> Both need a
    /// direction, and the aim direction is not on the wire — the baseline carries yaw
    /// (<c>HeadingDegrees</c>) only, and <c>PlayerMovementState</c> carries no pitch at all, so a
    /// remote proxy's transform is <c>Euler(0, heading, 0)</c>. A tracer drawn along that forward
    /// vector would be flat-wrong for every shot taken up or down a hill, which in a momentum
    /// shooter is most of them. A wrong tracer reads worse than no tracer. Replicating the pitch or
    /// the hit point is a new protocol atom and belongs to the next version bump, not here.</para>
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
        }
    }
}
