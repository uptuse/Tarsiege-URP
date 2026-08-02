// PROPOSED target: Assets/Scripts/SimulationUnity/EntityLifecycleService.cs
using System;
using Tarsiege.Simulation;

namespace Tarsiege.SimulationUnity
{
    [Flags]
    public enum EntityLifecycleBackendCapabilities : ushort
    {
        None = 0,
        AuthorityValidation = 1,
        AuthoritativeSpawn = 2,
        PredictedSpawn = 4,
        Despawn = 8,
        Pooling = 16,
        StableNetworkIdentity = 32,
        SessionReset = 64,
        Required = AuthorityValidation | AuthoritativeSpawn | PredictedSpawn | Despawn |
                   Pooling | StableNetworkIdentity | SessionReset
    }

    public interface IEntityLifecycleBackend : IPredictedArtifactBackend
    {
        EntityLifecycleBackendCapabilities LifecycleCapabilities { get; }
        bool IsAuthorized(
            SimulationAuthority authority,
            in EntityLifecycleRequest request,
            out string rejectionCode);
        bool TrySpawnAuthoritative(
            in EntityLifecycleRequest request,
            out IEntityLifecycleInstance instance,
            out string rejectionCode);
        bool TrySpawnPredicted(
            in EntityLifecycleRequest request,
            out IPredictedArtifact artifact,
            out string rejectionCode);
        bool TryDespawn(IEntityLifecycleInstance instance, out string rejectionCode);
        bool TryResetSession(SimTick baseline, out string rejectionCode);
    }

    public readonly struct EntityLifecycleServiceConfig
    {
        public readonly ushort RetentionTicks;
        public readonly ushort MaxRequestsPerTick;
        public readonly ushort MaxActiveEntities;

        public EntityLifecycleServiceConfig(
            ushort retentionTicks,
            ushort maxRequestsPerTick,
            ushort maxActiveEntities)
        {
            if (retentionTicks == 0) throw new ArgumentOutOfRangeException(nameof(retentionTicks));
            if (maxRequestsPerTick == 0) throw new ArgumentOutOfRangeException(nameof(maxRequestsPerTick));
            if (maxActiveEntities == 0) throw new ArgumentOutOfRangeException(nameof(maxActiveEntities));
            RetentionTicks = retentionTicks;
            MaxRequestsPerTick = maxRequestsPerTick;
            MaxActiveEntities = maxActiveEntities;
        }

        public int HistoryCapacity
        {
            get
            {
                uint capacity = ((uint)RetentionTicks + 1U) * MaxRequestsPerTick;
                if (capacity > 65536U) throw new InvalidOperationException("Lifecycle history bound exceeds 65536.");
                return (int)capacity;
            }
        }
    }

    public readonly struct EntityLifecycleJournalEntry
    {
        public readonly EntityLifecycleRequest Request;
        public readonly EntityId AppliedEntity;

        public EntityLifecycleJournalEntry(in EntityLifecycleRequest request, EntityId appliedEntity)
        {
            Request = request;
            AppliedEntity = appliedEntity;
        }
    }

    /// <summary>Bounded, authority-validating implementation of the C1 IEntityLifecycle seam.</summary>
    public sealed class EntityLifecycleService : IEntityLifecycle
    {
        struct HistoryEntry
        {
            public bool Used;
            public EntityLifecycleRequest Request;
            public EntityLifecycleResult Result;
        }

        struct ActiveEntry
        {
            public bool Used;
            public IEntityLifecycleInstance Instance;
        }

        readonly SimulationAuthority _authority;
        readonly IEntityLifecycleBackend _backend;
        readonly PredictedArtifactRegistry _predicted;
        readonly EntityLifecycleServiceConfig _config;
        readonly HistoryEntry[] _history;
        readonly EntityLifecycleJournalEntry[] _journal;
        readonly ActiveEntry[] _active;
        int _journalCount;
        SimTick _latestTick;
        SimTick _baseline;
        bool _initialized;

        public EntityLifecycleService(
            SimulationAuthority authority,
            IEntityLifecycleBackend backend,
            PredictedArtifactRegistry predicted,
            EntityLifecycleServiceConfig config)
        {
            if (!Enum.IsDefined(typeof(SimulationAuthority), authority))
                throw new ArgumentOutOfRangeException(nameof(authority));
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
            _predicted = predicted ?? throw new ArgumentNullException(nameof(predicted));
            if (!ReferenceEquals(predicted.Backend, backend))
                throw new InvalidOperationException("Lifecycle service and predicted registry must share one backend.");
            if ((backend.LifecycleCapabilities & EntityLifecycleBackendCapabilities.Required) !=
                EntityLifecycleBackendCapabilities.Required)
                throw new InvalidOperationException("Lifecycle backend is not a complete ObjectPool/NGO capability.");
            _authority = authority;
            _config = config;
            _history = new HistoryEntry[config.HistoryCapacity];
            _journal = new EntityLifecycleJournalEntry[config.HistoryCapacity];
            _active = new ActiveEntry[config.MaxActiveEntities];
        }

        public int ActiveCount { get; private set; }
        public int HistoryCount { get; private set; }
        public int JournalCount => _journalCount;

        public bool TryResetSession(SimTick baseline, out string rejectionCode)
        {
            if (!_backend.TryResetSession(baseline, out rejectionCode))
            {
                if (string.IsNullOrEmpty(rejectionCode)) rejectionCode = "lifecycle.backend_reset_failed";
                return false;
            }

            Array.Clear(_history, 0, _history.Length);
            Array.Clear(_journal, 0, _journal.Length);
            Array.Clear(_active, 0, _active.Length);
            _predicted.ClearAfterBackendReset();
            HistoryCount = 0;
            _journalCount = 0;
            ActiveCount = 0;
            _baseline = baseline;
            _latestTick = baseline;
            _initialized = true;
            rejectionCode = string.Empty;
            return true;
        }

        public EntityLifecycleResult Apply(in EntityLifecycleRequest request)
        {
            if (!_initialized) return Reject(request.Entity, "lifecycle.not_initialized");
            if (!Validate(request, out string code)) return Reject(request.Entity, code);
            if (!_backend.IsAuthorized(_authority, request, out code))
                return Reject(request.Entity, string.IsNullOrEmpty(code) ? "lifecycle.unauthorized" : code);

            AdvanceAndTrim(request.Tick);
            int sameTick = 0;
            int free = -1;
            for (int i = 0; i < _history.Length; i++)
            {
                if (!_history[i].Used)
                {
                    if (free < 0) free = i;
                    continue;
                }
                if (_history[i].Request.Tick.Equals(request.Tick)) sameTick++;
                if (_history[i].Request.RequestSequence != request.RequestSequence) continue;
                if (!SameRequest(_history[i].Request, request))
                    return Reject(request.Entity, "lifecycle.request_sequence_conflict");
                EntityLifecycleResult prior = _history[i].Result;
                return new EntityLifecycleResult(false, true, prior.Entity, string.Empty);
            }

            if (IsOlderThan(request.Tick, _latestTick, _config.RetentionTicks))
                return Reject(request.Entity, "lifecycle.request_stale");
            if (sameTick >= _config.MaxRequestsPerTick)
                return Reject(request.Entity, "lifecycle.per_tick_capacity");
            if (free < 0 || _journalCount >= _journal.Length)
                return Reject(request.Entity, "lifecycle.history_capacity");

            EntityLifecycleResult result = ApplyNew(request);
            if (!result.Applied) return result;

            _history[free].Used = true;
            _history[free].Request = request;
            _history[free].Result = result;
            HistoryCount++;
            _journal[_journalCount++] = new EntityLifecycleJournalEntry(request, result.Entity);
            return result;
        }

        public int CopyJournalTo(EntityLifecycleJournalEntry[] destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (destination.Length < _journalCount) throw new ArgumentException("Destination is too small.", nameof(destination));
            Array.Copy(_journal, destination, _journalCount);
            return _journalCount;
        }

        EntityLifecycleResult ApplyNew(in EntityLifecycleRequest request)
        {
            string code;
            switch (request.Kind)
            {
                case EntityLifecycleKind.Spawn:
                    if (request.Prediction.HasValue)
                    {
                        if (!_backend.TrySpawnPredicted(request, out IPredictedArtifact artifact, out code))
                            return Reject(request.Entity, DefaultCode(code, "lifecycle.predicted_spawn_failed"));
                        PredictedArtifactResult registered = _predicted.Register(artifact, request.Tick);
                        if (registered.Status != PredictedArtifactStatus.Applied)
                        {
                            if (!_backend.TryCancel(artifact, out string cleanupCode))
                                throw new InvalidOperationException("Failed to roll back an unregistered predicted spawn: " + cleanupCode);
                            return Reject(request.Entity, registered.Code);
                        }
                        return Applied(request.Entity);
                    }

                    if (ActiveCount >= _active.Length) return Reject(request.Entity, "lifecycle.active_capacity");
                    if (!_backend.TrySpawnAuthoritative(request, out IEntityLifecycleInstance spawned, out code))
                        return Reject(request.Entity, DefaultCode(code, "lifecycle.spawn_failed"));
                    ValidateInstance(spawned, request.Entity, request.Content);
                    if (FindActive(request.Entity) >= 0)
                        throw new InvalidOperationException("Backend spawned an entity whose stable identity is already active.");
                    AddActive(spawned);
                    return Applied(request.Entity);

                case EntityLifecycleKind.MergePredicted:
                    if (!request.Prediction.HasValue) return Reject(request.Entity, "lifecycle.prediction_required");
                    if (ActiveCount >= _active.Length) return Reject(request.Entity, "lifecycle.active_capacity");
                    PredictedArtifactResult merged = _predicted.Merge(
                        request.Prediction.Value, request.Entity, request.Content);
                    if (merged.Status != PredictedArtifactStatus.Applied)
                        return Reject(request.Entity, merged.Code);
                    AddActive(merged.MergedInstance);
                    return Applied(request.Entity);

                case EntityLifecycleKind.CancelPredicted:
                    if (!request.Prediction.HasValue) return Reject(request.Entity, "lifecycle.prediction_required");
                    PredictedArtifactResult cancelled = _predicted.Cancel(request.Prediction.Value);
                    return cancelled.Status == PredictedArtifactStatus.Applied
                        ? Applied(request.Entity)
                        : Reject(request.Entity, cancelled.Code);

                case EntityLifecycleKind.Despawn:
                    int active = FindActive(request.Entity);
                    if (active < 0) return Reject(request.Entity, "lifecycle.entity_not_active");
                    if (!_backend.TryDespawn(_active[active].Instance, out code))
                        return Reject(request.Entity, DefaultCode(code, "lifecycle.despawn_failed"));
                    _active[active] = default;
                    ActiveCount--;
                    return Applied(request.Entity);

                default:
                    return Reject(request.Entity, "lifecycle.kind_invalid");
            }
        }

        void AdvanceAndTrim(SimTick tick)
        {
            if (tick.Value > _latestTick.Value) _latestTick = tick;
            for (int i = 0; i < _history.Length; i++)
            {
                if (!_history[i].Used || !IsOlderThan(
                        _history[i].Request.Tick, _latestTick, _config.RetentionTicks)) continue;
                _history[i] = default;
                HistoryCount--;
            }

            int write = 0;
            for (int read = 0; read < _journalCount; read++)
            {
                if (IsOlderThan(_journal[read].Request.Tick, _latestTick, _config.RetentionTicks)) continue;
                if (write != read) _journal[write] = _journal[read];
                write++;
            }
            for (int i = write; i < _journalCount; i++) _journal[i] = default;
            _journalCount = write;
        }

        bool Validate(in EntityLifecycleRequest request, out string code)
        {
            if (!Enum.IsDefined(typeof(EntityLifecycleKind), request.Kind))
                return Fail("lifecycle.kind_invalid", out code);
            if (request.Entity.Value == 0UL || request.Content.Value == 0U)
                return Fail("lifecycle.identity_invalid", out code);
            if (request.RequestSequence == 0UL)
                return Fail("lifecycle.request_sequence_zero", out code);
            if (request.Tick.Value < _baseline.Value)
                return Fail("lifecycle.before_baseline", out code);
            code = string.Empty;
            return true;
        }

        int FindActive(EntityId entity)
        {
            for (int i = 0; i < _active.Length; i++)
                if (_active[i].Used && _active[i].Instance.EntityId.Equals(entity)) return i;
            return -1;
        }

        void AddActive(IEntityLifecycleInstance instance)
        {
            if (FindActive(instance.EntityId) >= 0)
                throw new InvalidOperationException("Duplicate active entity identity.");
            for (int i = 0; i < _active.Length; i++)
            {
                if (_active[i].Used) continue;
                _active[i].Used = true;
                _active[i].Instance = instance;
                ActiveCount++;
                return;
            }
            throw new InvalidOperationException("Active capacity preflight was inconsistent.");
        }

        static void ValidateInstance(
            IEntityLifecycleInstance instance,
            EntityId entity,
            StableContentId content)
        {
            if (instance == null || !instance.IsAlive || !instance.EntityId.Equals(entity) ||
                !instance.ContentId.Equals(content))
                throw new InvalidOperationException("Lifecycle backend returned an invalid stable identity.");
        }

        static bool SameRequest(in EntityLifecycleRequest left, in EntityLifecycleRequest right) =>
            left.Kind == right.Kind && left.Entity.Equals(right.Entity) &&
            SamePrediction(left.Prediction, right.Prediction) && left.Content.Equals(right.Content) &&
            left.Tick.Equals(right.Tick) && left.RequestSequence == right.RequestSequence;

        static bool SamePrediction(PredictionId? left, PredictionId? right) =>
            left.HasValue == right.HasValue && (!left.HasValue || left.Value.Equals(right.Value));

        static bool IsOlderThan(SimTick value, SimTick reference, ulong distance) =>
            value.Value < reference.Value && reference.Value - value.Value > distance;

        static string DefaultCode(string code, string fallback) =>
            string.IsNullOrEmpty(code) ? fallback : code;

        static EntityLifecycleResult Applied(EntityId entity) =>
            new EntityLifecycleResult(true, false, entity, string.Empty);

        static EntityLifecycleResult Reject(EntityId entity, string code) =>
            new EntityLifecycleResult(false, false, entity, code);

        static bool Fail(string value, out string code)
        {
            code = value;
            return false;
        }
    }
}
