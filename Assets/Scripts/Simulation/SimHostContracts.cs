using System;

namespace Tarsiege.Simulation
{
    /// <summary>The sole wall-clock seam used by the Unity host.</summary>
    public interface ISimFrameClock
    {
        double ElapsedSeconds { get; }
    }

    /// <summary>One movement body advanced by both named movement stages.</summary>
    public interface ISimMovementActor
    {
        EntityId Entity { get; }

        bool IsTickOpen { get; }
        bool IsActive { get; }
        void BeginTick();
        void AdvanceSubstep(float deltaSeconds);
        void EndTick();
    }

    /// <summary>A movement roster ordered by ascending stable entity ID.</summary>
    public interface ISimMovementActorSet
    {
        int Count { get; }
        ISimMovementActor Actor(int index);
    }

    /// <summary>
    /// One of the two explicit movement substep systems. Two instances run during one
    /// pipeline pass; the pipeline itself is never run once per substep.
    /// </summary>
    public sealed class SimMovementSubstepSystem : ISimSystem
    {
        [SimField(SimFieldClass.SimConfig)]
        readonly ISimMovementActorSet _actors;
        [SimField(SimFieldClass.SimConfig)]
        readonly uint _stableSystemId;
        [SimField(SimFieldClass.SimConfig)]
        readonly SimStage _stage;

        public uint StableSystemId => _stableSystemId;
        public SimStage Stage => _stage;
        public short OrderWithinStage => 0;

        public SimMovementSubstepSystem(
            uint stableSystemId,
            SimStage stage,
            ISimMovementActorSet actors)
        {
            if (stableSystemId == 0)
                throw new ArgumentOutOfRangeException(nameof(stableSystemId));
            if (stage != SimStage.MovementSubstep1 && stage != SimStage.MovementSubstep2)
                throw new ArgumentOutOfRangeException(
                    nameof(stage), "A movement substep system must use a named movement stage.");

            _stableSystemId = stableSystemId;
            _stage = stage;
            _actors = actors ?? throw new ArgumentNullException(nameof(actors));
        }

public void Tick(in SimContext context)
        {
            if (context.Stage != _stage)
                throw new InvalidOperationException("The movement system received the wrong pipeline stage.");

            SimTime simTime = context.Time;
            float deltaSeconds = (float)simTime.SubstepSeconds;
            bool beginsTick = _stage == SimStage.MovementSubstep1;

            int count = _actors.Count;
            if (count < 0)
                throw new InvalidOperationException("A movement actor set reported a negative count.");

            for (int i = 0; i < count; i++)
            {
                ISimMovementActor actor = _actors.Actor(i);
                if (actor == null)
                    throw new InvalidOperationException("A movement actor set contained a null capability.");

                if (beginsTick)
                {
                    if (!actor.IsActive) continue;
                    if (actor.IsTickOpen)
                        throw new InvalidOperationException(
                            "A movement actor entered a tick with an open bracket.");

                    actor.BeginTick();
                    try
                    {
                        actor.AdvanceSubstep(deltaSeconds);
                    }
                    catch
                    {
                        actor.EndTick();
                        throw;
                    }
                    continue;
                }

                // Activity is sampled at the authoritative tick boundary. Once BeginTick
                // succeeds, substep 2 and EndTick must run even if a component disables
                // itself during substep 1.
                if (!actor.IsTickOpen)
                {
                    if (actor.IsActive)
                        throw new InvalidOperationException(
                            "An active movement actor reached substep 2 without BeginTick.");
                    continue;
                }

                try
                {
                    actor.AdvanceSubstep(deltaSeconds);
                }
                finally
                {
                    actor.EndTick();
                }
            }
        }
    }
}
