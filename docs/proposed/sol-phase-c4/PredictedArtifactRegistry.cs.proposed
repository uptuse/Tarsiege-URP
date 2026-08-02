// PROPOSED target: Assets/Scripts/SimulationUnity/PredictedArtifactRegistry.cs
using System;
using Tarsiege.Simulation;

namespace Tarsiege.SimulationUnity
{
    [Flags]
    public enum PredictedArtifactBackendCapabilities : byte
    {
        None = 0,
        Merge = 1,
        Cancel = 2,
        StableIdentity = 4,
        Required = Merge | Cancel | StableIdentity
    }

    public interface IPredictedArtifact
    {
        PredictionId PredictionId { get; }
        StableContentId ContentId { get; }
        bool IsAlive { get; }
    }

    public interface IEntityLifecycleInstance
    {
        EntityId EntityId { get; }
        StableContentId ContentId { get; }
        bool IsAlive { get; }
    }

    public interface IPredictedArtifactBackend
    {
        PredictedArtifactBackendCapabilities PredictedCapabilities { get; }
        bool TryMerge(
            IPredictedArtifact artifact,
            EntityId authoritativeEntity,
            out IEntityLifecycleInstance merged,
            out string rejectionCode);
        bool TryCancel(IPredictedArtifact artifact, out string rejectionCode);
    }

    public readonly struct PredictedArtifactRegistryConfig
    {
        public readonly ushort Capacity;
        public readonly ushort TimeoutTicks;

        public PredictedArtifactRegistryConfig(ushort capacity, ushort timeoutTicks)
        {
            if (capacity == 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            if (timeoutTicks == 0) throw new ArgumentOutOfRangeException(nameof(timeoutTicks));
            Capacity = capacity;
            TimeoutTicks = timeoutTicks;
        }
    }

    public enum PredictedArtifactStatus : byte
    {
        Applied = 1,
        Duplicate = 2,
        Rejected = 3,
        NotFound = 4
    }

    public readonly struct PredictedArtifactResult
    {
        public readonly PredictedArtifactStatus Status;
        public readonly string Code;
        public readonly IEntityLifecycleInstance MergedInstance;

        public PredictedArtifactResult(
            PredictedArtifactStatus status,
            string code,
            IEntityLifecycleInstance mergedInstance = null)
        {
            Status = status;
            Code = code ?? string.Empty;
            MergedInstance = mergedInstance;
        }
    }

    public sealed class PredictedArtifactRegistry
    {
        struct Slot
        {
            public bool Used;
            public SimTick SpawnTick;
            public IPredictedArtifact Artifact;
        }

        readonly IPredictedArtifactBackend _backend;
        readonly PredictedArtifactRegistryConfig _config;
        readonly Slot[] _slots;

        public PredictedArtifactRegistry(
            IPredictedArtifactBackend backend,
            PredictedArtifactRegistryConfig config)
        {
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
            if ((backend.PredictedCapabilities & PredictedArtifactBackendCapabilities.Required) !=
                PredictedArtifactBackendCapabilities.Required)
                throw new InvalidOperationException("Predicted backend lacks merge/cancel/stable-identity capability.");
            _config = config;
            _slots = new Slot[config.Capacity];
        }

        public int Count { get; private set; }
        public int Capacity => _slots.Length;
        internal IPredictedArtifactBackend Backend => _backend;

        public PredictedArtifactResult Register(IPredictedArtifact artifact, SimTick spawnTick)
        {
            if (artifact == null || !artifact.IsAlive ||
                artifact.PredictionId.Value == 0UL || artifact.ContentId.Value == 0U)
                return Reject("artifact.invalid");

            int free = -1;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Used)
                {
                    if (free < 0) free = i;
                    continue;
                }
                if (!_slots[i].Artifact.PredictionId.Equals(artifact.PredictionId)) continue;
                if (ReferenceEquals(_slots[i].Artifact, artifact))
                    return new PredictedArtifactResult(PredictedArtifactStatus.Duplicate, "artifact.duplicate");
                return Reject("artifact.prediction_conflict");
            }

            if (free < 0) return Reject("artifact.capacity");
            _slots[free].Used = true;
            _slots[free].SpawnTick = spawnTick;
            _slots[free].Artifact = artifact;
            Count++;
            return new PredictedArtifactResult(PredictedArtifactStatus.Applied, string.Empty);
        }

        public PredictedArtifactResult Merge(
            PredictionId prediction,
            EntityId authoritativeEntity,
            StableContentId expectedContent)
        {
            int slot = Find(prediction);
            if (slot < 0) return new PredictedArtifactResult(PredictedArtifactStatus.NotFound, "artifact.not_found");
            IPredictedArtifact artifact = _slots[slot].Artifact;
            if (!artifact.IsAlive || !artifact.ContentId.Equals(expectedContent))
                return Reject("artifact.content_or_liveness_mismatch");
            if (!_backend.TryMerge(artifact, authoritativeEntity, out IEntityLifecycleInstance merged, out string code))
                return Reject(string.IsNullOrEmpty(code) ? "artifact.merge_failed" : code);
            if (merged == null || !merged.IsAlive || !merged.EntityId.Equals(authoritativeEntity) ||
                !merged.ContentId.Equals(expectedContent))
                throw new InvalidOperationException("Predicted backend returned an invalid merged identity.");

            Remove(slot);
            return new PredictedArtifactResult(PredictedArtifactStatus.Applied, string.Empty, merged);
        }

        public PredictedArtifactResult Cancel(PredictionId prediction)
        {
            int slot = Find(prediction);
            if (slot < 0) return new PredictedArtifactResult(PredictedArtifactStatus.NotFound, "artifact.not_found");
            if (!_backend.TryCancel(_slots[slot].Artifact, out string code))
                return Reject(string.IsNullOrEmpty(code) ? "artifact.cancel_failed" : code);
            Remove(slot);
            return new PredictedArtifactResult(PredictedArtifactStatus.Applied, string.Empty);
        }

        public bool TryCancelExpired(SimTick currentTick, out int cancelled, out string rejectionCode)
        {
            cancelled = 0;
            rejectionCode = string.Empty;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Used) continue;
                if (currentTick.Value < _slots[i].SpawnTick.Value)
                {
                    rejectionCode = "artifact.tick_regression";
                    return false;
                }
                if (currentTick.Value - _slots[i].SpawnTick.Value < _config.TimeoutTicks) continue;
                if (!_backend.TryCancel(_slots[i].Artifact, out string code))
                {
                    rejectionCode = string.IsNullOrEmpty(code) ? "artifact.timeout_cancel_failed" : code;
                    return false;
                }
                Remove(i);
                cancelled++;
            }
            return true;
        }

        /// <summary>Called only after the lifecycle backend atomically reset its session.</summary>
        public void ClearAfterBackendReset()
        {
            Array.Clear(_slots, 0, _slots.Length);
            Count = 0;
        }

        int Find(PredictionId prediction)
        {
            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i].Used && _slots[i].Artifact.PredictionId.Equals(prediction)) return i;
            return -1;
        }

        void Remove(int slot)
        {
            _slots[slot] = default;
            Count--;
        }

        static PredictedArtifactResult Reject(string code) =>
            new PredictedArtifactResult(PredictedArtifactStatus.Rejected, code);
    }
}
