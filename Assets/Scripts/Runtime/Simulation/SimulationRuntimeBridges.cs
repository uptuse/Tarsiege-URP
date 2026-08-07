using System;
using System.Collections.Generic;
using Tarsiege.Simulation;

using EntityId = Tarsiege.Simulation.EntityId;
using Tarsiege.SimulationUnity;
using UnityEngine;

namespace Tarsiege
{
    public sealed class UnityFrameClock : ISimFrameClock
    {
        public double ElapsedSeconds => Time.deltaTime;
    }

    public sealed class RuntimeSimDiagnostics : ISimDiagnostics
    {
        [SimField(SimFieldClass.Presentation)]
        readonly Dictionary<ushort, long> _counters = new Dictionary<ushort, long>();
        [SimField(SimFieldClass.SimConfig)]
        readonly string _reporterName;
        [SimField(SimFieldClass.SimConfig)]
        readonly int _reporterInstanceId;

        public long TraceCount { get; private set; }

        public RuntimeSimDiagnostics(string reporterName, int reporterInstanceId)
        {
            _reporterName = reporterName ?? string.Empty;
            _reporterInstanceId = reporterInstanceId;
        }

        public void Counter(ushort metricId, long delta)
        {
            _counters.TryGetValue(metricId, out long current);
            _counters[metricId] = current + delta;

            if (metricId == SimMetrics.TickOverrunBacklogTicks && delta > 0L)
                SimulationDiagnostics.ReportTickOverrun(
                    delta > int.MaxValue ? int.MaxValue : (int)delta,
                    _reporterInstanceId,
                    _reporterName);
        }

        public void Trace(ushort traceId, EntityId entity, long value) => TraceCount++;

        public long Total(ushort metricId)
        {
            _counters.TryGetValue(metricId, out long current);
            return current;
        }
    }

    public sealed class PlayerMotorMovementActor : ISimMovementActor
    {
        [SimField(SimFieldClass.SimConfig)]
        readonly PlayerMotor _motor;
        [SimField(SimFieldClass.TickScratch)]
        bool _tickOpen;
        [SimField(SimFieldClass.SimConfig)]
        readonly EntityId _entity;

        public EntityId Entity => _entity;
        public PlayerMotor Motor => _motor;

        public bool IsTickOpen => _tickOpen;
        public bool IsAlive => _motor != null;
        public bool IsActive =>
            _motor != null &&
            _motor.isActiveAndEnabled &&
            _motor.DrivenExternally &&
            _motor.armor != null;

        public PlayerMotorMovementActor(EntityId entity, PlayerMotor motor)
        {
            _entity = entity;
            _motor = motor != null ? motor : throw new ArgumentNullException(nameof(motor));
        }

        public void BeginTick()
        {
            if (_tickOpen)
                throw new InvalidOperationException("The motor tick bracket is already open.");
            _motor.BeginExternalTick();
            _tickOpen = true;
        }
        public void AdvanceSubstep(float deltaSeconds)
        {
            if (!_tickOpen)
                throw new InvalidOperationException("A motor substep ran outside its tick bracket.");
            _motor.Tick(deltaSeconds);
        }
        public void EndTick()
        {
            if (!_tickOpen)
                throw new InvalidOperationException("The motor tick bracket is not open.");
            try
            {
                _motor.EndExternalTick();
            }
            finally
            {
                _tickOpen = false;
            }
        }
        public void ApplyRenderAlpha(float alpha) => _motor.ApplyExternalRenderAlpha(alpha);
    }

    public sealed class PlayerMotorActorSet : ISimMovementActorSet, ISimRenderInterpolator
    {
        [SimField(SimFieldClass.SimState)]
        readonly List<PlayerMotorMovementActor> _actors =
            new List<PlayerMotorMovementActor>(16);

        public int Count => _actors.Count;
        public ISimMovementActor Actor(int index) => _actors[index];

        public bool Contains(PlayerMotor motor)
        {
            for (int i = 0; i < _actors.Count; i++)
                if (ReferenceEquals(_actors[i].Motor, motor)) return true;
            return false;
        }

        /// <summary>
        /// Whether the movement stage would tick this motor at the next tick boundary.
        /// "Registered" and "ticked" are different claims — an actor can sit in the set
        /// with <see cref="ISimMovementActor.IsActive"/> false and be silently skipped,
        /// which is indistinguishable from a dropped command unless something can ask.
        /// </summary>
        public bool IsActive(PlayerMotor motor)
        {
            for (int i = 0; i < _actors.Count; i++)
                if (ReferenceEquals(_actors[i].Motor, motor)) return _actors[i].IsActive;
            return false;
        }

        public bool Add(EntityId entity, PlayerMotor motor)
        {
            if (motor == null) throw new ArgumentNullException(nameof(motor));
            if (Contains(motor)) return false;

            for (int i = 0; i < _actors.Count; i++)
                if (_actors[i].Entity.Value == entity.Value) return false;

            var actor = new PlayerMotorMovementActor(entity, motor);
            int insertAt = _actors.Count;
            for (int i = 0; i < _actors.Count; i++)
            {
                if (_actors[i].Entity.Value <= entity.Value) continue;
                insertAt = i;
                break;
            }

            _actors.Insert(insertAt, actor);
            motor.DrivenExternally = true;
            return true;
        }

        public bool Remove(PlayerMotor motor)
        {
            for (int i = 0; i < _actors.Count; i++)
            {
                if (!ReferenceEquals(_actors[i].Motor, motor)) continue;
                _actors.RemoveAt(i);
                if (motor != null) motor.DrivenExternally = false;
                return true;
            }
            return false;
        }

        public int PruneDestroyed()
        {
            int removed = 0;
            for (int i = _actors.Count - 1; i >= 0; i--)
            {
                if (_actors[i].IsAlive) continue;
                _actors.RemoveAt(i);
                removed++;
            }
            return removed;
        }

        public void ReleaseAll()
        {
            for (int i = 0; i < _actors.Count; i++)
            {
                PlayerMotor motor = _actors[i].Motor;
                if (motor != null) motor.DrivenExternally = false;
            }
            _actors.Clear();
        }

        public void ApplyRenderAlpha(float alpha)
        {
            for (int i = 0; i < _actors.Count; i++)
                _actors[i].ApplyRenderAlpha(alpha);
        }
    }

    public sealed class PlayerAvatarCommandApplier : ISimCommandApplier
    {
        [SimField(SimFieldClass.SimState)]
        readonly List<ulong> _entities = new List<ulong>(16);
        [SimField(SimFieldClass.SimState)]
        readonly List<PlayerAvatar> _avatars = new List<PlayerAvatar>(16);
        /// <summary>
        /// Entities whose route was DELIBERATELY removed (a player disconnected, an
        /// avatar despawned). Bounded and ordered oldest-first.
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        readonly List<ulong> _retiredEntities = new List<ulong>(MaxRetiredEntities);
        [SimField(SimFieldClass.Presentation)]
        long _unroutedCommandCount;
        [SimField(SimFieldClass.Presentation)]
        long _retiredCommandCount;
        [SimField(SimFieldClass.Presentation)]
        long _appliedCommandCount;
        [SimField(SimFieldClass.Presentation)]
        long _appliedWeaponSlotCount;
        [SimField(SimFieldClass.Presentation)]
        long _refusedWeaponSlotCount;

        /// <summary>
        /// How many retirements are remembered. A command already in the queue when its
        /// owner disconnects has at most a queue's worth of ticks to arrive, so this only
        /// has to outlive the in-flight window, not the match.
        /// </summary>
        const int MaxRetiredEntities = 64;

        public long UnroutedCommandCount => _unroutedCommandCount;

        /// <summary>
        /// Commands that actually reached an avatar's input seam. The queue's
        /// "accepted" counter proves only that a command was admitted; this is the
        /// only counter that proves the applier ran. The two disagreeing is exactly
        /// the failure mode that cost a session to diagnose (2026-08-06).
        /// </summary>
        public long AppliedCommandCount => _appliedCommandCount;

        /// <summary>
        /// Commands dropped because their owner had already left. Not failures — the
        /// count exists so "players are disconnecting constantly" is visible rather than
        /// silent.
        /// </summary>
        public long RetiredCommandCount => _retiredCommandCount;

        /// <summary>Weapon-switch intents the authority honoured. The live half of D-1's
        /// round-trip claim: the client asked for a slot and the server took it.</summary>
        public long AppliedWeaponSlotCount => _appliedWeaponSlotCount;

        /// <summary>Weapon-switch intents the authority REFUSED — a slot outside this player's
        /// kit. Counted rather than thrown: the wire field is bounded by MaxWeaponSlot and the
        /// kit is bounded by the loadout, and the two are different bounds on purpose.</summary>
        public long RefusedWeaponSlotCount => _refusedWeaponSlotCount;

        public bool Register(EntityId entity, PlayerAvatar avatar)
        {
            if (avatar == null) throw new ArgumentNullException(nameof(avatar));
            for (int i = 0; i < _entities.Count; i++)
                if (_entities[i] == entity.Value) return false;

            _entities.Add(entity.Value);
            _avatars.Add(avatar);
            _retiredEntities.Remove(entity.Value);   // a respawn un-retires the id
            return true;
        }

        public bool Unregister(PlayerAvatar avatar)
        {
            for (int i = 0; i < _avatars.Count; i++)
            {
                if (!ReferenceEquals(_avatars[i], avatar)) continue;
                Retire(_entities[i]);
                _entities.RemoveAt(i);
                _avatars.RemoveAt(i);
                return true;
            }
            return false;
        }

        void Retire(ulong entity)
        {
            if (_retiredEntities.Contains(entity)) return;
            if (_retiredEntities.Count >= MaxRetiredEntities)
                _retiredEntities.RemoveAt(0);
            _retiredEntities.Add(entity);
        }

        public void ApplyCommand(in SimPlayerCommand command)
        {
            for (int i = 0; i < _entities.Count; i++)
            {
                if (_entities[i] != command.Entity.Value) continue;
                PlayerAvatar avatar = _avatars[i];
                if (avatar == null) break;

                // WEAPON-SWITCH INTENT, BEFORE the input so a switch and a trigger arriving in
                // the same command fire the weapon the owner asked for rather than the one it
                // was holding. The intent is an ABSOLUTE 1-based slot; 0 means "no intent
                // expressed" and is the pre-spawn / no-kit value. Out-of-kit slots are refused
                // by SelectSlot's own bounds check, which is a GAMEPLAY outcome at the tick
                // boundary — not an ingress rejection, because the ingress path deliberately
                // does not read per-player state to find out how many slots this player has.
                if (command.WeaponSlot > 0 && avatar.weapons != null)
                {
                    avatar.weapons.SelectSlot(command.WeaponSlot - 1);
                    if (avatar.weapons.CurrentSlot == command.WeaponSlot - 1)
                        _appliedWeaponSlotCount++;
                    else
                        _refusedWeaponSlotCount++;
                }

                // LEVELS, never edges. The edge is derived on this side from CONSECUTIVE
                // applications — WeaponController.SetFireHeld is the landed deriver
                // (`if (held && !_fireHeld) _triggerQueued = true`) and ButtonEdges states the
                // same arithmetic in the Simulation assembly. Nothing synthesizes one, and the
                // tick-keyed drain is what keeps these applications consecutive: at most one
                // command per entity per tick means a re-sent command cannot re-arm a trigger.
                avatar.SetExternalInput(
                    new Vector2(command.MoveX, command.MoveY),
                    command.SpaceHeld,
                    command.SkiHeld,
                    command.FireHeld,
                    command.YawDegrees,
                    command.PitchDegrees);
                _appliedCommandCount++;
                return;
            }

            // A command whose owner has LEFT is a normal race, not a defect: the client
            // disconnects while its last commands are still in the queue, and the route
            // is torn down before they are drained. Dropping it counted is the honest
            // answer — throwing here latched the host fatal on the server every time a
            // player quit, which is a whole match killed by one person leaving
            // (Artifacts/multiplayer-demo-long/server.log, 2026-08-05).
            //
            // A command for an entity that was NEVER registered still throws. That is a
            // different claim — the transport delivered a command for someone who does
            // not exist — and it stays fail-closed.
            if (_retiredEntities.Contains(command.Entity.Value))
            {
                _retiredCommandCount++;
                return;
            }

            _unroutedCommandCount++;
            throw new InvalidOperationException(
                "A command reached acceptance without a registered avatar route.");
        }

        public void ReleaseAll()
        {
            _entities.Clear();
            _avatars.Clear();
        }
    }
}
