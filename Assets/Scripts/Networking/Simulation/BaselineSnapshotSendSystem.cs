using System;
using System.Collections.Generic;
using Tarsiege.Simulation;


    /// <summary>
    /// Truth seam used by D7: a source must prove that the joining client applied the
    /// source's current full baseline. NetworkPlayerOwnership adopts this interface only
    /// in the operator-owned v11 transaction, so pre-freeze builds fail closed.
    /// </summary>
    internal interface ILateJoinBaselineSource
    {
        bool IsBaselineVisibleTo(ulong clientId);
        bool HasAcknowledgedCurrentBaseline(ulong clientId);
    }
namespace Tarsiege.Networking
{
    /// <summary>
    /// Authoritative D6 snapshot scheduler. Avatar capture and transport occur only at the
    /// named BuildSnapshots boundary, at the declared 30 Hz initial relevance tier.
    /// </summary>
    public sealed class BaselineSnapshotSendSystem :
        ISimSystem, IBaselineRecoveryAuthority
    {
        public const uint SystemId = 34;
        public const int SourceCapacity = 64;

        readonly NetworkPlayerOwnership[] _sources =
            new NetworkPlayerOwnership[SourceCapacity];
        readonly BaselineRecoveryLimiter _recovery;

        public BaselineSnapshotSendSystem()
        {
            _recovery = new BaselineRecoveryLimiter(
                SourceCapacity, this);
        }

        public uint StableSystemId => SystemId;
        public SimStage Stage => SimStage.BuildSnapshots;
        public short OrderWithinStage => 1;
        public long PublishedTicks { get; private set; }
        public long AdmittedRecoveries { get; private set; }
        public long RefusedRecoveries { get; private set; }

        public bool Register(NetworkPlayerOwnership source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            for (int i = 0; i < _sources.Length; i++)
                if (ReferenceEquals(_sources[i], source)) return false;
            for (int i = 0; i < _sources.Length; i++)
            {
                if (_sources[i] != null) continue;
                _sources[i] = source;
                return true;
            }
            throw new InvalidOperationException("The baseline source table is full.");
        }

        public bool Unregister(NetworkPlayerOwnership source)
        {
            for (int i = 0; i < _sources.Length; i++)
            {
                if (!ReferenceEquals(_sources[i], source)) continue;
                _sources[i] = null;
                return true;
            }
            return false;
        }

        public void Tick(in SimContext context)
        {
            if (context.Stage != Stage)
                throw new InvalidOperationException(
                    "The baseline snapshot sender received the wrong pipeline stage.");
            if (context.Authority != SimulationAuthority.Server || context.IsReplay) return;

            uint tick = unchecked((uint)context.Time.Tick.Value);
            if ((tick & 1U) != 0U) return;

            for (int i = 0; i < _sources.Length; i++)
                if (_sources[i] != null)
                    _sources[i].PublishBaselineSnapshotTick(tick);
            PublishedTicks++;
        }

        public BaselineRecoveryResult HandleControl(
            NetworkPlayerOwnership source,
            ulong clientId,
            in BaselineControl control,
            uint currentTick)
        {
            if (source == null || control.EntityId != source.BaselineEntityId.Value ||
                control.Generation != source.BaselineGeneration)
            {
                RefusedRecoveries++;
                return BaselineRecoveryResult.Reject(
                    SimDiagnosticCode.BaselineInvalid);
            }

            if (control.Operation == BaselineControlOperation.AppliedAck)
            {
                source.AcknowledgeBaseline(
                    clientId, control.Generation, control.BaselineTick);
                return BaselineRecoveryResult.Coalesce();
            }

            BaselineRecoveryResult result = _recovery.TryAdmit(
                clientId,
                source.BaselineEntityId,
                control.Generation,
                currentTick);
            if (!result.Accepted)
            {
                RefusedRecoveries++;
                return result;
            }
            if (result.ShouldSendFull)
            {
                source.RequestFullBaseline(clientId);
                AdmittedRecoveries++;
            }
            return result;
        }

        public bool TryGetObservedGeneration(
            ulong clientId,
            EntityId entityId,
            out uint generation)
        {
            for (int i = 0; i < _sources.Length; i++)
            {
                NetworkPlayerOwnership source = _sources[i];
                if (source == null || source.BaselineEntityId != entityId ||
                    !source.IsBaselineVisibleTo(clientId))
                    continue;
                generation = source.BaselineGeneration;
                return true;
            }
            generation = 0;
            return false;
        }
    

        /// <summary>
        /// True only when every currently visible baseline source has positively
        /// acknowledged its current generation and baseline tick. An empty visible set
        /// is a complete empty baseline; a source that has not adopted the truth seam
        /// is incomplete, never guessed ready.
        /// </summary>
        public bool IsLateJoinBaselineComplete(ulong clientId)
        {
            for (int i = 0; i < _sources.Length; i++)
            {
                NetworkPlayerOwnership source = _sources[i];
                if (source == null || !source.IsBaselineVisibleTo(clientId))
                    continue;
                ILateJoinBaselineSource acknowledgementSource =
                    source as object as ILateJoinBaselineSource;
                if (acknowledgementSource == null ||
                    !acknowledgementSource.HasAcknowledgedCurrentBaseline(clientId))
                    return false;
            }
            return true;
        }
}
}
