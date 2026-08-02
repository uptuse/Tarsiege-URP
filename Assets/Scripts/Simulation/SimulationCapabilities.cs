using System;

namespace Tarsiege.Simulation
{
    public enum SimColliderClass : byte
    {
        StaticLevel = 1,
        RemoteAvatarAuthoritativeProxy = 2,
        DeterministicDynamic = 3,
        ServerOnlyDynamic = 4
    }

    [Flags]
    public enum SimColliderClassMask : byte
    {
        None = 0,
        StaticLevel = 1 << 0,
        RemoteAvatarAuthoritativeProxy = 1 << 1,
        DeterministicDynamic = 1 << 2,
        ServerOnlyDynamic = 1 << 3,
        PredictorDefault = StaticLevel |
                           RemoteAvatarAuthoritativeProxy |
                           DeterministicDynamic,
        ServerAll = PredictorDefault | ServerOnlyDynamic
    }

    public readonly struct SimRaycastQuery
    {
        public readonly SimVec3 Origin;
        public readonly SimVec3 Direction;
        public readonly float MaxDistance;
        public readonly uint LayerMask;
        public readonly ushort ResultLimit;

        public SimRaycastQuery(
            SimVec3 origin,
            SimVec3 direction,
            float maxDistance,
            uint layerMask,
            ushort resultLimit)
        {
            SimQueryValidation.ValidateVector(origin, nameof(origin));
            SimQueryValidation.ValidateDirection(direction, nameof(direction));
            SimQueryValidation.ValidateFiniteNonNegative(maxDistance, nameof(maxDistance));
            if (resultLimit == 0)
                throw new ArgumentOutOfRangeException(nameof(resultLimit));

            Origin = origin;
            Direction = direction;
            MaxDistance = maxDistance;
            LayerMask = layerMask;
            ResultLimit = resultLimit;
        }
    }

    public enum SimInitialOverlapPolicy : byte
    {
        Exclude = 1,
        Include = 2
    }

    public readonly struct SimSphereCastQuery
    {
        public readonly SimVec3 Origin;
        public readonly SimVec3 Direction;
        public readonly float Radius;
        public readonly float MaxDistance;
        public readonly uint LayerMask;
        public readonly ushort ResultLimit;
        public readonly SimInitialOverlapPolicy InitialOverlapPolicy;

        public SimSphereCastQuery(
            SimVec3 origin,
            SimVec3 direction,
            float radius,
            float maxDistance,
            uint layerMask,
            ushort resultLimit,
            SimInitialOverlapPolicy initialOverlapPolicy)
        {
            SimQueryValidation.ValidateVector(origin, nameof(origin));
            SimQueryValidation.ValidateDirection(direction, nameof(direction));
            SimQueryValidation.ValidateFiniteNonNegative(maxDistance, nameof(maxDistance));
            if (float.IsNaN(radius) || float.IsInfinity(radius) || radius <= 0f)
                throw new ArgumentOutOfRangeException(nameof(radius));
            if (resultLimit == 0)
                throw new ArgumentOutOfRangeException(nameof(resultLimit));
            if (!Enum.IsDefined(typeof(SimInitialOverlapPolicy), initialOverlapPolicy))
                throw new ArgumentOutOfRangeException(nameof(initialOverlapPolicy));

            Origin = origin;
            Direction = direction;
            Radius = radius;
            MaxDistance = maxDistance;
            LayerMask = layerMask;
            ResultLimit = resultLimit;
            InitialOverlapPolicy = initialOverlapPolicy;
        }
    }

    public readonly struct SimQueryHit
    {
        public readonly StableColliderId ColliderId;
        public readonly EntityId EntityId;
        public readonly SimColliderClass ColliderClass;
        public readonly uint QuantizedDistance;
        public readonly float Distance;
        public readonly SimVec3 Point;
        public readonly SimVec3 Normal;

        public SimQueryHit(
            StableColliderId colliderId,
            EntityId entityId,
            SimColliderClass colliderClass,
            uint quantizedDistance,
            float distance,
            SimVec3 point,
            SimVec3 normal)
        {
            if (colliderId.Value == 0)
                throw new ArgumentOutOfRangeException(nameof(colliderId));
            if (!Enum.IsDefined(typeof(SimColliderClass), colliderClass))
                throw new ArgumentOutOfRangeException(nameof(colliderClass));
            SimQueryValidation.ValidateFiniteNonNegative(distance, nameof(distance));

            ColliderId = colliderId;
            EntityId = entityId;
            ColliderClass = colliderClass;
            QuantizedDistance = quantizedDistance;
            Distance = distance;
            Point = point;
            Normal = normal;
        }
    }

    public readonly struct SimQueryResult
    {
        public readonly int Count;
        public readonly bool Overflowed;

        public SimQueryResult(int count, bool overflowed)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            Count = count;
            Overflowed = overflowed;
        }

        public bool IsExactFull(int effectiveCapacity) =>
            Count == effectiveCapacity && !Overflowed;
    }

    public interface ISimWorldQuery
    {
        SimQueryResult Raycast(in SimRaycastQuery query, SimQueryHit[] results);
        SimQueryResult SphereCast(in SimSphereCastQuery query, SimQueryHit[] results);
    }

    public enum EntityLifecycleKind : byte
    {
        Spawn = 1,
        MergePredicted = 2,
        CancelPredicted = 3,
        Despawn = 4
    }

    public readonly struct EntityLifecycleRequest
    {
        public readonly EntityLifecycleKind Kind;
        public readonly EntityId Entity;
        public readonly PredictionId? Prediction;
        public readonly StableContentId Content;
        public readonly SimTick Tick;
        public readonly ulong RequestSequence;

        public EntityLifecycleRequest(
            EntityLifecycleKind kind,
            EntityId entity,
            PredictionId? prediction,
            StableContentId content,
            SimTick tick,
            ulong requestSequence)
        {
            Kind = kind;
            Entity = entity;
            Prediction = prediction;
            Content = content;
            Tick = tick;
            RequestSequence = requestSequence;
        }
    }

    public readonly struct EntityLifecycleResult
    {
        public readonly bool Applied;
        public readonly bool WasDuplicate;
        public readonly EntityId Entity;
        public readonly string RejectionCode;

        public EntityLifecycleResult(
            bool applied,
            bool wasDuplicate,
            EntityId entity,
            string rejectionCode)
        {
            Applied = applied;
            WasDuplicate = wasDuplicate;
            Entity = entity;
            RejectionCode = rejectionCode ?? string.Empty;
        }
    }

    public interface IEntityLifecycle
    {
        EntityLifecycleResult Apply(in EntityLifecycleRequest request);
    }

    public enum SimulationEffectLayer : byte
    {
        DeterministicMutation = 1,
        ReversiblePredictedArtifact = 2,
        SpeculativeLocalCue = 3,
        CommittedEffect = 4
    }

    public readonly struct SimulationEventKey : IEquatable<SimulationEventKey>
    {
        public readonly EntityId Source;
        public readonly SimTick Tick;
        public readonly ulong ActionSequence;
        public readonly ushort PerActionOrdinal;

        public SimulationEventKey(
            EntityId source,
            SimTick tick,
            ulong actionSequence,
            ushort perActionOrdinal)
        {
            Source = source;
            Tick = tick;
            ActionSequence = actionSequence;
            PerActionOrdinal = perActionOrdinal;
        }

        public bool Equals(SimulationEventKey other) =>
            Source.Equals(other.Source) &&
            Tick.Equals(other.Tick) &&
            ActionSequence == other.ActionSequence &&
            PerActionOrdinal == other.PerActionOrdinal;

        public override bool Equals(object obj) =>
            obj is SimulationEventKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Source.GetHashCode();
                hash = hash * 397 ^ Tick.GetHashCode();
                hash = hash * 397 ^ (int)ActionSequence;
                return hash * 397 ^ PerActionOrdinal;
            }
        }
    }

    public readonly struct SimulationEvent
    {
        public readonly SimulationEventKey Key;
        public readonly ushort EventType;
        public readonly SimulationEffectLayer Layer;
        public readonly ReadOnlyMemory<byte> Payload;

        public SimulationEvent(
            SimulationEventKey key,
            ushort eventType,
            SimulationEffectLayer layer,
            ReadOnlyMemory<byte> payload)
        {
            if (eventType == 0) throw new ArgumentOutOfRangeException(nameof(eventType));
            Key = key;
            EventType = eventType;
            Layer = layer;
            Payload = payload;
        }
    }

    public interface ISimMutationSink
    {
        void ComponentMutated(EntityId entity, ComponentTypeId component);
    }

    public interface ISimEventSink
    {
        void Emit(in SimulationEvent simulationEvent);
    }

    public interface ISimDiagnostics
    {
        void Counter(ushort metricId, long delta);
        void Trace(ushort traceId, EntityId entity, long value);
    }

    public interface IDeterministicRngStreams
    {
        uint NextUInt(RngStream stream, EntityId entity, ulong actionSequence);
        RngState Capture(RngStream stream, EntityId entity, ulong actionSequence);
        void Restore(RngStream stream, EntityId entity, ulong actionSequence, in RngState state);
    }

    public readonly struct SimContext
    {
        public readonly SimTime Time;
        public readonly SimStage Stage;
        public readonly SimulationAuthority Authority;
        public readonly SimulationExecutionMode ExecutionMode;
        public readonly IDeterministicRngStreams Rng;
        public readonly ISimWorldQuery World;
        public readonly IEntityLifecycle Lifecycle;
        public readonly ISimMutationSink Mutations;
        public readonly ISimEventSink Events;
        public readonly SimulationConfig Config;
        public readonly ISimDiagnostics Diagnostics;

        public SimContext(
            SimTime time,
            SimStage stage,
            SimulationAuthority authority,
            SimulationExecutionMode executionMode,
            IDeterministicRngStreams rng,
            ISimWorldQuery world,
            IEntityLifecycle lifecycle,
            ISimMutationSink mutations,
            ISimEventSink events,
            SimulationConfig config,
            ISimDiagnostics diagnostics)
        {
            Time = time;
            Stage = stage;
            Authority = authority;
            ExecutionMode = executionMode;
            Rng = rng ?? throw new ArgumentNullException(nameof(rng));
            World = world ?? throw new ArgumentNullException(nameof(world));
            Lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
            Mutations = mutations ?? throw new ArgumentNullException(nameof(mutations));
            Events = events ?? throw new ArgumentNullException(nameof(events));
            Config = config;
            Diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        }

        public bool IsReplay => ExecutionMode == SimulationExecutionMode.Replay;

        internal SimContext ForStage(SimStage stage) =>
            new SimContext(
                Time,
                stage,
                Authority,
                ExecutionMode,
                Rng,
                World,
                Lifecycle,
                Mutations,
                Events,
                Config,
                Diagnostics);
    }
}
