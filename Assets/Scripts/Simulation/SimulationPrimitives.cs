using System;

namespace Tarsiege.Simulation
{
    public readonly struct SimTick : IEquatable<SimTick>, IComparable<SimTick>
    {
        public readonly ulong Value;

        public SimTick(ulong value) => Value = value;

        public SimTick Next() => new SimTick(unchecked(Value + 1UL));

        public int CompareTo(SimTick other) => Value.CompareTo(other.Value);
        public bool Equals(SimTick other) => Value == other.Value;
        public override bool Equals(object obj) => obj is SimTick other && Equals(other);
        public override int GetHashCode() => unchecked((int)Value ^ (int)(Value >> 32));
        public override string ToString() => Value.ToString();

        public static bool operator ==(SimTick left, SimTick right) => left.Equals(right);
        public static bool operator !=(SimTick left, SimTick right) => !left.Equals(right);
        public static bool operator <(SimTick left, SimTick right) => left.Value < right.Value;
        public static bool operator >(SimTick left, SimTick right) => left.Value > right.Value;
        public static bool operator <=(SimTick left, SimTick right) => left.Value <= right.Value;
        public static bool operator >=(SimTick left, SimTick right) => left.Value >= right.Value;
    }

    public readonly struct SimTime
    {
        public readonly SimTick Tick;
        public readonly ushort TickRate;
        public readonly byte SubstepsPerTick;

        public SimTime(SimTick tick, ushort tickRate, byte substepsPerTick)
        {
            if (tickRate == 0) throw new ArgumentOutOfRangeException(nameof(tickRate));
            if (substepsPerTick == 0) throw new ArgumentOutOfRangeException(nameof(substepsPerTick));
            Tick = tick;
            TickRate = tickRate;
            SubstepsPerTick = substepsPerTick;
        }

        public double Seconds => Tick.Value / (double)TickRate;
        public double TickSeconds => 1.0 / TickRate;
        public double SubstepSeconds => 1.0 / (TickRate * (double)SubstepsPerTick);
    }

    public readonly struct SimVec3 : IEquatable<SimVec3>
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

        public bool Equals(SimVec3 other) =>
            X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);
        public override bool Equals(object obj) => obj is SimVec3 other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = X.GetHashCode();
                hash = hash * 397 ^ Y.GetHashCode();
                return hash * 397 ^ Z.GetHashCode();
            }
        }
        public override string ToString() => $"({X}, {Y}, {Z})";
    }

    public readonly struct EntityId : IEquatable<EntityId>, IComparable<EntityId>
    {
        public readonly ulong Value;
        public EntityId(ulong value)
        {
            if (value == 0) throw new ArgumentOutOfRangeException(nameof(value), "Entity ID zero is reserved.");
            Value = value;
        }
        public int CompareTo(EntityId other) => Value.CompareTo(other.Value);
        public bool Equals(EntityId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is EntityId other && Equals(other);
        public override int GetHashCode() => unchecked((int)Value ^ (int)(Value >> 32));
        public override string ToString() => Value.ToString();
        public static bool operator ==(EntityId left, EntityId right) => left.Equals(right);
        public static bool operator !=(EntityId left, EntityId right) => !left.Equals(right);
    }

    public readonly struct PredictionId : IEquatable<PredictionId>
    {
        public readonly ulong Value;
        public PredictionId(ulong value)
        {
            if (value == 0) throw new ArgumentOutOfRangeException(nameof(value), "Prediction ID zero is reserved.");
            Value = value;
        }
        public bool Equals(PredictionId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is PredictionId other && Equals(other);
        public override int GetHashCode() => unchecked((int)Value ^ (int)(Value >> 32));
    }

    public readonly struct ComponentTypeId : IEquatable<ComponentTypeId>, IComparable<ComponentTypeId>
    {
        public readonly uint Value;
        public ComponentTypeId(uint value)
        {
            if (value == 0) throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }
        public int CompareTo(ComponentTypeId other) => Value.CompareTo(other.Value);
        public bool Equals(ComponentTypeId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is ComponentTypeId other && Equals(other);
        public override int GetHashCode() => unchecked((int)Value);
    }

    public readonly struct StableContentId : IEquatable<StableContentId>, IComparable<StableContentId>
    {
        public readonly uint Value;
        public StableContentId(uint value)
        {
            if (value == 0) throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }
        public int CompareTo(StableContentId other) => Value.CompareTo(other.Value);
        public bool Equals(StableContentId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is StableContentId other && Equals(other);
        public override int GetHashCode() => unchecked((int)Value);
        public override string ToString() => Value.ToString();
    }

    public readonly struct StableColliderId : IEquatable<StableColliderId>, IComparable<StableColliderId>
    {
        public readonly uint Value;
        public StableColliderId(uint value)
        {
            if (value == 0) throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }
        public int CompareTo(StableColliderId other) => Value.CompareTo(other.Value);
        public bool Equals(StableColliderId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is StableColliderId other && Equals(other);
        public override int GetHashCode() => unchecked((int)Value);
    }

    public readonly struct ContentHash256 : IEquatable<ContentHash256>
    {
        public readonly ulong A;
        public readonly ulong B;
        public readonly ulong C;
        public readonly ulong D;

        public ContentHash256(ulong a, ulong b, ulong c, ulong d)
        {
            A = a;
            B = b;
            C = c;
            D = d;
        }

        public bool Equals(ContentHash256 other) =>
            A == other.A && B == other.B && C == other.C && D == other.D;
        public override bool Equals(object obj) => obj is ContentHash256 other && Equals(other);
        public override int GetHashCode() => unchecked((int)(A ^ B ^ C ^ D));
        public override string ToString() => $"{A:x16}{B:x16}{C:x16}{D:x16}";
        public static bool operator ==(ContentHash256 left, ContentHash256 right) => left.Equals(right);
        public static bool operator !=(ContentHash256 left, ContentHash256 right) => !left.Equals(right);
    }

    public enum SimulationAuthority : byte
    {
        Server = 1,
        PredictingOwner = 2,
        Observer = 3
    }

    public enum SimulationExecutionMode : byte
    {
        Live = 1,
        Prediction = 2,
        Replay = 3,
        Shadow = 4
    }

    public readonly struct SimulationConfig
    {
        public readonly ushort ProtocolVersion;
        public readonly ushort TickRate;
        public readonly byte MovementSubsteps;
        public readonly ulong MatchSeed;
        public readonly ContentHash256 ContentHash;
        public readonly ushort DistanceQuantumMillimetres;
        public SimulationConfig(
            ushort protocolVersion,
            ushort tickRate,
            byte movementSubsteps,
            ulong matchSeed,
            ContentHash256 contentHash,
            ushort distanceQuantumMillimetres)
        {
            if (protocolVersion == 0) throw new ArgumentOutOfRangeException(nameof(protocolVersion));
            if (tickRate == 0) throw new ArgumentOutOfRangeException(nameof(tickRate));
            if (movementSubsteps == 0) throw new ArgumentOutOfRangeException(nameof(movementSubsteps));
            if (distanceQuantumMillimetres == 0) throw new ArgumentOutOfRangeException(nameof(distanceQuantumMillimetres));
            ProtocolVersion = protocolVersion;
            TickRate = tickRate;
            MovementSubsteps = movementSubsteps;
            MatchSeed = matchSeed;
            ContentHash = contentHash;
            DistanceQuantumMillimetres = distanceQuantumMillimetres;
        }
    }


    public static class SimulationProtocol
    {
        public const ushort Version = 12;
        public const ushort AuthoritativeTickRate = 60;
        public const byte MovementSubsteps = 2;
        public const ushort CommandHistoryTicks = 128;
        public const byte MaxRollbackTicks = 16;
    }
}
