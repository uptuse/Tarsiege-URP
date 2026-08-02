using System;
using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    // Numeric values are protocol-visible ordering. Append-only; never renumber.
    public enum SimStage : byte
    {
        AcceptAndValidateCommands = 1,
        PreSimulationTransactions = 2,
        MovementSubstep1 = 3,
        MovementSubstep2 = 4,
        WeaponsAndActions = 5,
        ProjectilesAndCollisions = 6,
        DamageImpulseAndDeathState = 7,
        ObjectivesAndWorldRules = 8,
        FinalizeStateHash = 9,
        BuildSnapshots = 10,
        CommitConfirmedEffects = 11
    }

    public interface ISimSystem
    {
        uint StableSystemId { get; }
        SimStage Stage { get; }
        short OrderWithinStage { get; }
        void Tick(in SimContext context);
    }

    public sealed class SimPipeline
    {
        [SimField(SimFieldClass.SimConfig)]
        readonly List<ISimSystem> _systems = new List<ISimSystem>();
        [SimField(SimFieldClass.SimConfig)]
        readonly HashSet<uint> _ids = new HashSet<uint>();
        [SimField(SimFieldClass.SimConfig)]
        bool _sealed;

        public int SystemCount => _systems.Count;
        public bool IsSealed => _sealed;

        public void Register(ISimSystem system)
        {
            if (system == null) throw new ArgumentNullException(nameof(system));
            if (_sealed) throw new InvalidOperationException("The tick pipeline is sealed.");
            if (system.StableSystemId == 0)
                throw new ArgumentException("A simulation system must declare a non-zero stable ID.", nameof(system));
            if (!Enum.IsDefined(typeof(SimStage), system.Stage))
                throw new ArgumentException("A simulation system must declare a valid pipeline stage.", nameof(system));
            if (!_ids.Add(system.StableSystemId))
                throw new InvalidOperationException($"Duplicate simulation system ID {system.StableSystemId}.");

            _systems.Add(system);
        }

        public void Seal()
        {
            if (_sealed) return;
            _systems.Sort(CompareSystems);
            _sealed = true;
        }

        public void Tick(in SimContext context)
        {
            if (!_sealed)
                throw new InvalidOperationException("Seal the tick pipeline before execution.");

            for (int i = 0; i < _systems.Count; i++)
            {
                ISimSystem system = _systems[i];
                SimContext staged = context.ForStage(system.Stage);
                system.Tick(staged);
            }
        }

        public void CopyScheduleTo(ICollection<uint> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (!_sealed)
                throw new InvalidOperationException("Seal the tick pipeline before reading its schedule.");

            for (int i = 0; i < _systems.Count; i++)
                destination.Add(_systems[i].StableSystemId);
        }

        static int CompareSystems(ISimSystem left, ISimSystem right)
        {
            int stage = ((byte)left.Stage).CompareTo((byte)right.Stage);
            if (stage != 0) return stage;

            int order = left.OrderWithinStage.CompareTo(right.OrderWithinStage);
            if (order != 0) return order;

            return left.StableSystemId.CompareTo(right.StableSystemId);
        }
    }
}
