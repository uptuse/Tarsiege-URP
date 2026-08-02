using System;
using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    public sealed class DeterministicRngStreams : IDeterministicRngStreams
    {
        readonly struct StreamKey : IEquatable<StreamKey>
        {
            public readonly RngStream Stream;
            public readonly ulong Entity;
            public readonly ulong Action;

            public StreamKey(RngStream stream, ulong entity, ulong action)
            {
                Stream = stream;
                Entity = entity;
                Action = action;
            }

            public bool Equals(StreamKey other) =>
                Stream == other.Stream && Entity == other.Entity && Action == other.Action;
            public override bool Equals(object obj) => obj is StreamKey other && Equals(other);
            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = (int)Stream;
                    hash = hash * 397 ^ (int)(Entity ^ (Entity >> 32));
                    return hash * 397 ^ (int)(Action ^ (Action >> 32));
                }
            }
        }

        [SimField(SimFieldClass.SimConfig)]
        readonly ulong _matchSeed;

        [SimField(SimFieldClass.SimState)]
        readonly Dictionary<StreamKey, RngState> _states =
            new Dictionary<StreamKey, RngState>();

        public DeterministicRngStreams(ulong matchSeed) => _matchSeed = matchSeed;

        public uint NextUInt(RngStream stream, EntityId entity, ulong actionSequence)
        {
            StreamKey key = new StreamKey(stream, entity.Value, actionSequence);
            DeterministicRng rng = Load(key);
            uint result = rng.NextUInt();
            _states[key] = rng.Capture();
            return result;
        }

        public RngState Capture(RngStream stream, EntityId entity, ulong actionSequence)
        {
            StreamKey key = new StreamKey(stream, entity.Value, actionSequence);
            if (_states.TryGetValue(key, out RngState state)) return state;
            return Create(key).Capture();
        }

        public void Restore(
            RngStream stream,
            EntityId entity,
            ulong actionSequence,
            in RngState state)
        {
            StreamKey key = new StreamKey(stream, entity.Value, actionSequence);
            var rng = Create(key);
            rng.Restore(state);
            _states[key] = rng.Capture();
        }

        DeterministicRng Load(StreamKey key)
        {
            DeterministicRng rng = Create(key);
            if (_states.TryGetValue(key, out RngState state)) rng.Restore(state);
            return rng;
        }

        DeterministicRng Create(StreamKey key) =>
            DeterministicRng.ForStream(_matchSeed, key.Stream, key.Entity, key.Action);
    }
}
