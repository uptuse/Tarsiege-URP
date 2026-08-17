using System;
using System.Collections.Generic;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Client-side bounded baseline ingress and its sole live-state application boundary.
    /// Transport callbacks stage immutable data here; only stage 1 mutates an avatar.
    /// </summary>
    public sealed class BaselineApplySystem : ISimSystem
    {
        public const uint SystemId = 33;
        public const int TargetCapacity = 64;

        sealed class TargetSlot
        {
            public NetworkPlayerOwnership Target;
            public EntityId EntityId;
            public AvatarStateAdapterSet Adapters;
            public bool Pending;
            public bool PendingIncludesFull;
            public float PendingHeadingDegrees;

            /// <summary>
            /// v13 aim pitch in 1/256°. It is staged next to the heading because it arrives the
            /// same way: an out-of-component HEADER field on the full baseline and on the delta,
            /// outside the component mask and therefore outside the adapter restore loop below.
            /// A mask-driven restore would never see it.
            /// </summary>
            public short PendingPitchUnits;
            public bool RecoveryPending;
            public uint RecoveryGeneration;
            public uint RecoveryBaselineTick;
        }

        readonly EntityBaselineStore _store;
        readonly TargetSlot[] _targets;

        public BaselineApplySystem(int capacity = TargetCapacity)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            var componentSizes = new int[AvatarBaselineComponentLayout.ComponentCount];
            for (int i = 0; i < componentSizes.Length; i++)
                componentSizes[i] = AvatarBaselineComponentLayout.SizeAt(i);
            _store = new EntityBaselineStore(capacity, componentSizes);
            _targets = new TargetSlot[capacity];
            for (int i = 0; i < _targets.Length; i++) _targets[i] = new TargetSlot();
        }

        public uint StableSystemId => SystemId;
        public SimStage Stage => SimStage.AcceptAndValidateCommands;
        public short OrderWithinStage => -2;
        public int Capacity => _targets.Length;
        public long AppliedFullCount { get; private set; }
        public long AppliedDeltaCount { get; private set; }
        public long RejectedIngressCount { get; private set; }

        public bool Register(NetworkPlayerOwnership target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            EntityId entityId = target.BaselineEntityId;
            int existing = Find(target);
            if (existing >= 0) return false;
            int empty = FindEmpty();
            if (empty < 0)
                throw new InvalidOperationException("The baseline target table is full.");

            TargetSlot slot = _targets[empty];
            slot.Target = target;
            slot.EntityId = entityId;
            slot.Adapters = AvatarStateAdapterSet.Build(target.gameObject);
            slot.Pending = false;
            slot.PendingIncludesFull = false;
            slot.RecoveryPending = false;
            return true;
        }

        public bool Unregister(NetworkPlayerOwnership target)
        {
            int index = Find(target);
            if (index < 0) return false;
            TargetSlot slot = _targets[index];
            slot.Target = null;
            slot.EntityId = default;
            slot.Adapters = null;
            slot.Pending = false;
            slot.PendingIncludesFull = false;
            slot.RecoveryPending = false;
            return true;
        }

        public EntityBaselineStageResult StageFull(
            NetworkPlayerOwnership target,
            in AvatarBaselineFull baseline)
        {
            int index = Find(target);
            if (index < 0 || baseline.EntityId != _targets[index].EntityId.Value)
                return Reject(SimDiagnosticCode.BaselineInvalid);

            uint[] weapons = Weapons(in baseline);
            byte[][] components = Split(baseline.ComponentMask, baseline.ComponentPayloads);
            var data = new EntityBaselineFullData(
                new EntityId(baseline.EntityId),
                baseline.Generation,
                baseline.AuthoritativeTick,
                baseline.LayoutFingerprint,
                baseline.ArmourManifestContentId,
                weapons,
                components);
            EntityBaselineStageResult result = _store.TryStageFull(data);
            if (!result.Accepted)
            {
                RejectedIngressCount++;
                return result;
            }
            if (result.Published)
            {
                TargetSlot slot = _targets[index];
                slot.Pending = true;
                slot.PendingIncludesFull = true;
                slot.PendingHeadingDegrees = baseline.HeadingDegrees;
                slot.PendingPitchUnits = baseline.PitchUnits;
                slot.RecoveryPending = false;
            }
            return result;
        }

        public EntityBaselineStageResult StageDelta(
            NetworkPlayerOwnership target,
            in AvatarStateDelta delta,
            uint latestAllowedTick)
        {
            int index = Find(target);
            if (index < 0 || delta.EntityId != _targets[index].EntityId.Value)
                return Reject(SimDiagnosticCode.BaselineInvalid);

            byte[][] components = Split(delta.ComponentMask, delta.ComponentPayloads);
            var data = new EntityBaselineDeltaData(
                new EntityId(delta.EntityId),
                delta.Generation,
                delta.AuthoritativeTick,
                delta.BaselineTick,
                delta.LayoutFingerprint,
                delta.ComponentMask,
                components);
            EntityBaselineStageResult result =
                _store.TryStageDelta(data, latestAllowedTick);
            if (!result.Accepted)
            {
                RejectedIngressCount++;
                if (result.Code == SimDiagnosticCode.BaselineMissing)
                {
                    TargetSlot slot = _targets[index];
                    slot.RecoveryPending = true;
                    slot.RecoveryGeneration = delta.Generation;
                    slot.RecoveryBaselineTick = delta.BaselineTick;
                }
                return result;
            }
            if (result.Published)
            {
                _targets[index].Pending = true;
                _targets[index].PendingHeadingDegrees = delta.HeadingDegrees;
                _targets[index].PendingPitchUnits = delta.PitchUnits;
            }
            return result;
        }

        public void Tick(in SimContext context)
        {
            if (context.Stage != Stage)
                throw new InvalidOperationException(
                    "The baseline apply system received the wrong pipeline stage.");
            if (context.IsReplay) return;

            for (int i = 0; i < _targets.Length; i++)
            {
                TargetSlot slot = _targets[i];
                NetworkPlayerOwnership target = slot.Target;
                if (target == null) continue;

                if (slot.RecoveryPending)
                {
                    target.SendBaselineControl(
                        BaselineControlOperation.RequestFull,
                        slot.RecoveryGeneration,
                        slot.RecoveryBaselineTick);
                    slot.RecoveryPending = false;
                }

                if (!slot.Pending ||
                    !_store.TryGet(slot.EntityId, out EntityBaselineSnapshot snapshot))
                    continue;

                bool full = slot.PendingIncludesFull;
                Apply(slot, snapshot, full);
                slot.Pending = false;
                slot.PendingIncludesFull = false;
                if (full)
                {
                    AppliedFullCount++;
                    target.SendBaselineControl(
                        BaselineControlOperation.AppliedAck,
                        snapshot.Generation,
                        snapshot.FullBaselineTick);
                }
                else
                {
                    AppliedDeltaCount++;
                }
            }
        }

        void Apply(TargetSlot slot, EntityBaselineSnapshot snapshot, bool full)
        {
            AvatarStateAdapterSet adapters = slot.Adapters;
            adapters.RequireCompatibleLayout(snapshot.LayoutFingerprint);

            var payloads = new byte[AvatarBaselineComponentLayout.ComponentCount][];
            for (int i = 0; i < payloads.Length; i++)
                payloads[i] = snapshot.GetComponentPayload(i);

            // The wire codec already performs typed validation for every component. Decode the
            // weapon component again here to bind config identity before any live mutation.
            WeaponControllerState weaponState =
                WeaponControllerStateCodec.Deserialize(payloads[4]);
            var weaponIds = new uint[snapshot.WeaponCount];
            for (int i = 0; i < weaponIds.Length; i++)
                weaponIds[i] = snapshot.GetWeaponContentId(i);

            Loadout nextLoadout = null;
            if (full && !AvatarBaselineCatalog.TryBuildLoadout(
                    snapshot.ArmourContentId,
                    weaponIds,
                    slot.Target.BaselineAvatar.CurrentLoadout,
                    weaponState.LoadoutFingerprint,
                    out nextLoadout,
                    out string rejection))
                throw new InvalidOperationException(
                    "Authoritative avatar baseline config was refused: " + rejection);

            byte[][] previous = adapters.Registry.CaptureAll();
            Loadout previousLoadout = slot.Target.BaselineAvatar.CurrentLoadout.Clone();

            // The health this apply is about to overwrite. Taken HERE — before anything below
            // mutates it — because a transition is a comparison and the "before" side stops
            // existing the moment the restore loop runs. Five field reads off the live
            // component, not a decode of `previous[3]`: the health component's index is one
            // more magic number this method does not need, and the component is right there.
            //
            // The announcement itself is at the very bottom of this method, outside the try,
            // for the reason stated there.
            Health replicatedHealth = slot.Target.BaselineAvatar.health;
            HealthState healthBefore = replicatedHealth != null
                ? replicatedHealth.CaptureSimulationState()
                : default;
            // A complete owner baseline is stronger than message 5 and replaces movement
            // before prediction resets. Ordinary owner deltas retain message 5 as their
            // movement path. Remote movement is presentation-buffered and never restored.
            int firstComponent =
                full && slot.Target.BaselineIsPredictingOwner ? 0 : 1;
            try
            {
                if (full)
                    slot.Target.BaselineAvatar.ApplyLoadout(nextLoadout, refill: false);

                for (int component = firstComponent; component < payloads.Length; component++)
                    adapters.Adapters[component].Restore(payloads[component]);


                if (slot.Target.BaselineIsPredictingOwner)
                {
                    if (full) slot.Target.ResetPredictionForBaseline();
                }
                else
                {
                    PlayerMovementState movement =
                        PlayerMovementStateCodec.Deserialize(payloads[0]);

                    // The SAME decode now yields the presentation half as well. Velocity and the
                    // three locomotion flags were already in these bytes and were already being
                    // discarded here — the client held everything a remote animation needs and
                    // fed the animator a disabled motor instead. Publishing them alongside the
                    // position adds no message, no field and no version: this component is not
                    // restored onto a proxy's motor (see firstComponent above) precisely because
                    // a proxy does not simulate, and that decision is unchanged.
                    slot.Target.PublishRemoteBaselineSample(
                        snapshot.LastStateTick, movement.Position,
                        slot.PendingHeadingDegrees, slot.PendingPitchUnits,
                        movement.Velocity, movement.WasGrounded,
                        movement.Skiing, movement.Jetting);
                }

                StateValidationResult validation = adapters.Registry.ValidateAll();
                if (!validation.IsValid)
                    throw new InvalidOperationException(
                        "Applied baseline failed live validation: " + validation.Code);
                slot.Target.RecordBaselineApplied(snapshot.LastStateTick, full);
            }
            catch
            {
                slot.Target.BaselineAvatar.ApplyLoadout(previousLoadout, refill: false);
                for (int component = firstComponent; component < previous.Length; component++)
                    adapters.Adapters[component].Restore(previous[component]);
                throw;
            }

            // Deliberately OUTSIDE the try: this is a cosmetic fire cue derived from the weapon
            // component that was just committed, and it must be unable to trip the rollback above.
            // It also only runs on an apply that fully succeeded, so a cue can never announce a
            // shot from a baseline the client went on to reject.
            slot.Target.PublishWeaponFireCue(weaponState);

            // Deliberately OUTSIDE the try as well, and for a sharper version of the same
            // reason. Wave 2 gated Health.ApplyDamage on the firing authority, so on a client
            // this restore is now the ONLY thing that writes health — and it writes it
            // silently, which left remote deaths and revives invisible on every peer but the
            // server. This is the announcement of what the number that just landed MEANT.
            //
            // It must not be able to fire on a REJECTED apply: the catch above restores the
            // previous component payloads, and a Died raised on the way in and undone on the
            // way out is a kill the authority never sent. Reaching it only on the success path
            // is what makes that impossible, rather than merely unlikely.
            if (replicatedHealth != null)
                slot.Target.PublishReplicatedHealthTransition(healthBefore);
        }

        EntityBaselineStageResult Reject(SimDiagnosticCode code)
        {
            RejectedIngressCount++;
            return EntityBaselineStageResult.Reject(code);
        }

        int Find(NetworkPlayerOwnership target)
        {
            for (int i = 0; i < _targets.Length; i++)
                if (ReferenceEquals(_targets[i].Target, target)) return i;
            return -1;
        }

        int FindEmpty()
        {
            for (int i = 0; i < _targets.Length; i++)
                if (_targets[i].Target == null) return i;
            return -1;
        }

        static uint[] Weapons(in AvatarBaselineFull baseline)
        {
            var result = new uint[baseline.WeaponCount];
            if (result.Length > 0) result[0] = baseline.Weapon0;
            if (result.Length > 1) result[1] = baseline.Weapon1;
            if (result.Length > 2) result[2] = baseline.Weapon2;
            if (result.Length > 3) result[3] = baseline.Weapon3;
            return result;
        }

        static byte[][] Split(byte mask, byte[] flattened)
        {
            int count = 0;
            for (int i = 0; i < AvatarBaselineComponentLayout.ComponentCount; i++)
                if ((mask & (1 << i)) != 0) count++;

            var result = new byte[count][];
            int sourceOffset = 0;
            int resultIndex = 0;
            for (int component = 0;
                 component < AvatarBaselineComponentLayout.ComponentCount;
                 component++)
            {
                if ((mask & (1 << component)) == 0) continue;
                int size = AvatarBaselineComponentLayout.SizeAt(component);
                var payload = new byte[size];
                Buffer.BlockCopy(flattened, sourceOffset, payload, 0, size);
                sourceOffset += size;
                result[resultIndex++] = payload;
            }
            return result;
        }
    }
}
