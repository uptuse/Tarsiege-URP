// Fixture simulation contracts. Miniature, not a copy of Assets/Scripts/Simulation —
// it declares the same shapes the A2 rules parse (the classification enum and
// attribute, the seven §C11 policy enums, the content kinds, the delivery policies,
// a movement state and its codec) and nothing else.
//
// This file is deliberately clean: no forbidden API, every mutable field classified,
// every enum value distinct. The overlays next door break exactly one thing each.
//
// It also exercises the parser the way real code does — a doc comment naming
// UnityEngine.Random below must NOT be reported, which is the whole reason
// strip-cs.awk exists.

using System;

namespace Tarsiege.Simulation
{
    public enum SimFieldClass : byte
    {
        SimState = 1,
        SimConfig = 2,
        DerivedCache = 3,
        TickScratch = 4,
        Presentation = 5
    }

    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class SimFieldAttribute : Attribute
    {
        public SimFieldClass Classification { get; }

        public SimFieldAttribute(SimFieldClass classification) =>
            Classification = classification;
    }

    public enum EntityAuthorityPolicy : byte
    {
        Server = 1,
        OwnerRequestsServer = 2
    }

    public enum EntitySimulationPolicy : byte
    {
        ServerOnly = 1,
        OwnerPredicted = 2,
        DeterministicShared = 3
    }

    public enum EntityReplicationPolicy : byte
    {
        StateSnapshots = 1,
        SpawnOnceSparseCorrections = 2,
        ReliableEventsOnly = 3
    }

    public enum EntityPersistencePolicy : byte
    {
        MatchScoped = 1,
        RoundScoped = 2,
        PersistentProfileReference = 3
    }

    public enum EntityVisibilityPolicy : byte
    {
        Public = 1,
        TeamOnly = 2,
        OwnerOnly = 3,
        ServerOnly = 4
    }

    public enum EntityLifecyclePolicy : byte
    {
        ServerSpawned = 1,
        OwnerPredictedMergeable = 2,
        SceneBound = 3
    }

    public enum EntityRelevancePolicy : byte
    {
        Always = 1,
        DistanceTiered = 2,
        TeamObjective = 3,
        OwnerOnly = 4
    }

    public enum SimulationContentKind : ushort
    {
        Armor = 1,
        Weapon = 2,
        Pack = 3,
        MovementTuning = 4,
        PhysicsSettings = 5,
        MapColliderRevision = 6,
        NetworkPrefab = 7,
        EntityPolicy = 8
    }

    public enum NetworkDeliveryPolicy : byte
    {
        Unreliable = 1,
        UnreliableSequenced = 2,
        Reliable = 3,
        ReliableSequenced = 4
    }

    public readonly struct SimVec3
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;

        public SimVec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }
    }

    /// <summary>
    /// Deliberately free of <c>UnityEngine</c>: a simulation struct never reads
    /// <c>Time.deltaTime</c> or <c>UnityEngine.Random</c>. Those names appear here in
    /// prose only, and A2-001 must stay silent about them.
    /// </summary>
    public struct PlayerMovementState
    {
        public const ushort CurrentSchemaVersion = 1;

        [SimField(SimFieldClass.SimState)] public SimVec3 Position;
        [SimField(SimFieldClass.SimState)] public float Speed;
        [SimField(SimFieldClass.SimState)] public bool Grounded;
    }

    public static class PlayerMovementStateCodec
    {
        // 12 (SimVec3) + 4 (float) + 1 (one bool, bit-packed and rounded up) = 17.
        public const int ByteSize = 17;
    }

    /// A SECOND governed state struct. It exists so the layout-clause fixtures can plant a
    /// violation in a struct the pre-R19 gate did not govern at all — which is the whole
    /// capability the widening adds.
    public struct DemoHealthState
    {
        public const ushort CurrentSchemaVersion = 1;

        [SimField(SimFieldClass.SimState)] public float Current;
        [SimField(SimFieldClass.SimState)] public ulong DeathTick;

        /// A FIXED-CAPACITY ARRAY FIELD. Its wire width is a property of this FIELD —
        /// eight slots of ulong — not of the type `ulong[]`, which is why codec-sizes.tsv
        /// cannot size it and config.tsv's state_array table must.
        [SimField(SimFieldClass.SimState)] public ulong[] Slots;
    }

    public static class DemoHealthStateCodec
    {
        // 4 (float) + 8 (ulong) + 64 (8 ulong slots) = 76.
        public const int ByteSize = 76;
    }

    public readonly struct SimTick
    {
        public readonly ulong Value;

        public SimTick(ulong value) => Value = value;
    }

    public readonly struct SimTime
    {
        public readonly SimTick Tick;
        public readonly float DeltaSeconds;

        public SimTime(SimTick tick, float deltaSeconds)
        {
            Tick = tick;
            DeltaSeconds = deltaSeconds;
        }
    }

    public readonly struct SimContext
    {
        public readonly SimTime Time;

        public SimContext(SimTime time) => Time = time;
    }

    /// <summary>
    /// §C4's sanctioned time source, exercised the way real systems spell it:
    /// <c>context.Time.Tick</c> is a member access on SimContext, not the engine
    /// clock, and the TIME pattern must stay silent about it. Under the pre-2026-08-02
    /// over-broad pattern this valid tree failed A2-001, so this type is what pins
    /// the refinement: revert the pattern and --self-test breaks.
    /// </summary>
    public sealed class TickObserver
    {
        [SimField(SimFieldClass.TickScratch)] SimTick _tick;

        public SimTick Observed => _tick;

        public void BeginTick(in SimContext context) => _tick = context.Time.Tick;
    }
}
