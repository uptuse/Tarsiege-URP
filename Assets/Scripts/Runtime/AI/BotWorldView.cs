using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>One perceived hostile, with the staleness bookkeeping brains need.</summary>
    public struct BotContact
    {
        public TargetableEntity Target;
        public Vector3 LastSeenPosition;
        public Vector3 LastSeenVelocity;
        public float LastSeenTime;
        public bool VisibleNow;
    }

    /// <summary>
    /// Everything a bot brain may read. Brains depend on this interface only —
    /// the offline implementation below reads registries and MatchDirector, and a
    /// future networked implementation reads simulation state; brains survive the
    /// swap untouched.
    /// </summary>
    public interface IBotWorldView
    {
        Team MyTeam { get; }
        Vector3 MyPosition { get; }
        Vector3 MyVelocity { get; }
        float MySpeed { get; }
        bool MyGrounded { get; }
        float MyEnergyFraction { get; }
        float MyHealthFraction { get; }

        RaidStage Objective { get; }
        FlagCarryState MyFlagState { get; }
        FlagCarryState EnemyFlagState { get; }
        Vector3 MyFlagPosition { get; }
        Vector3 EnemyFlagPosition { get; }
        Vector3 MyStandPosition { get; }
        Vector3 EnemyStandPosition { get; }
        /// <summary>The hostile carrying our flag, or null.</summary>
        TargetableEntity EnemyFlagCarrier { get; }
        /// <summary>True while THIS bot carries the enemy flag.</summary>
        bool IAmCarrying { get; }

        IReadOnlyList<BotContact> Contacts { get; }
        float Now { get; }

        /// <summary>Enemy generator to breach (position + liveness), if one exists.</summary>
        bool TryGetEnemyGenerator(out Vector3 position, out bool alive);
    }

    /// <summary>
    /// Offline world view: per-bot perception through TargetFilter (this bot's eye
    /// as the sensor position, so cloak/jammer/sensor-net rules apply per observer)
    /// with a short memory so brains can chase last-seen positions.
    /// </summary>
    public sealed class OfflineBotWorldView : IBotWorldView
    {
        const float MemorySeconds = 4f;
        const float PerceptionRange = 500f;

        readonly PlayerAvatar _self;
        readonly List<BotContact> _contacts = new List<BotContact>(16);
        readonly Dictionary<TargetableEntity, BotContact> _memory =
            new Dictionary<TargetableEntity, BotContact>(16);

        public OfflineBotWorldView(PlayerAvatar self)
        {
            _self = self;
        }

        public Team MyTeam => _self.team;
        public Vector3 MyPosition => _self.transform.position;
        public Vector3 MyVelocity => _self.motor != null ? _self.motor.Velocity : Vector3.zero;
        public float MySpeed => _self.motor != null ? _self.motor.Speed : 0f;
        public bool MyGrounded => _self.motor == null || _self.motor.Grounded;
        public float MyEnergyFraction => _self.energy != null ? _self.energy.Fraction : 0f;
        public float MyHealthFraction => _self.health != null ? _self.health.Fraction : 0f;

        public RaidStage Objective
        {
            get
            {
                var director = MatchDirector.Instance;
                return director != null ? director.Core.StageFor(MyTeam) : RaidStage.TakeFlag;
            }
        }

        public FlagCarryState MyFlagState
        {
            get { var f = CarryableFlag.For(MyTeam); return f != null ? f.State : FlagCarryState.AtStand; }
        }

        public FlagCarryState EnemyFlagState
        {
            get { var f = CarryableFlag.For(MatchCore.Opponent(MyTeam)); return f != null ? f.State : FlagCarryState.AtStand; }
        }

        public Vector3 MyFlagPosition
        {
            get { var f = CarryableFlag.For(MyTeam); return f != null ? f.transform.position : MyStandPosition; }
        }

        public Vector3 EnemyFlagPosition
        {
            get { var f = CarryableFlag.For(MatchCore.Opponent(MyTeam)); return f != null ? f.transform.position : EnemyStandPosition; }
        }

        public Vector3 MyStandPosition
        {
            get { var s = FlagStand.For(MyTeam); return s != null ? s.RestPosition : MyPosition; }
        }

        public Vector3 EnemyStandPosition
        {
            get { var s = FlagStand.For(MatchCore.Opponent(MyTeam)); return s != null ? s.RestPosition : MyPosition; }
        }

        public TargetableEntity EnemyFlagCarrier
        {
            get { var f = CarryableFlag.For(MyTeam); return f != null ? f.Carrier : null; }
        }

        public bool IAmCarrying
        {
            get
            {
                var f = CarryableFlag.For(MatchCore.Opponent(MyTeam));
                return f != null && f.State == FlagCarryState.Carried &&
                       f.Carrier == _self.targetable;
            }
        }

        public IReadOnlyList<BotContact> Contacts => _contacts;
        public float Now => Time.time;

        Health _enemyGenerator;

        public bool TryGetEnemyGenerator(out Vector3 position, out bool alive)
        {
            if (_enemyGenerator == null)
            {
                Team enemy = MatchCore.Opponent(MyTeam);
                var all = RegistryOf<Health>.Items;
                for (int i = 0; i < all.Count; i++)
                {
                    Health h = all[i];
                    if (h != null && h.team == enemy &&
                        h.category == HealthCategory.BaseObject &&
                        h.GetComponent<Generator>() != null)
                    {
                        _enemyGenerator = h;
                        break;
                    }
                }
            }

            if (_enemyGenerator == null)
            {
                position = default;
                alive = false;
                return false;
            }

            position = _enemyGenerator.transform.position;
            alive = _enemyGenerator.IsAlive;
            return true;
        }

        /// <summary>Refreshes perception. Called at the brain's think rate, not per frame.
        /// The clock arrives as an argument (the brain already holds it) rather than
        /// being read again here — one wall-clock read per frame, in the director.</summary>
        public void Refresh(float now)
        {
            Vector3 eye = _self.cameraRig != null
                ? _self.cameraRig.position
                : MyPosition + Vector3.up * 1.7f;

            var targets = RegistryOf<TargetableEntity>.Items;
            for (int i = 0; i < targets.Count; i++)
            {
                TargetableEntity t = targets[i];
                if (t == null || t == _self.targetable) continue;
                if (!TeamUtil.IsHostile(MyTeam, t.team)) continue;
                if (!TargetFilter.IsValidTarget(MyTeam, eye, t, PerceptionRange)) continue;

                _memory[t] = new BotContact
                {
                    Target = t,
                    LastSeenPosition = t.AimPoint,
                    LastSeenVelocity = t.Velocity,
                    LastSeenTime = now,
                    VisibleNow = true,
                };
            }

            _contacts.Clear();
            s_Expired.Clear();
            foreach (var pair in _memory)
            {
                BotContact c = pair.Value;
                if (c.Target == null || !c.Target.IsAlive ||
                    now - c.LastSeenTime > MemorySeconds)
                {
                    s_Expired.Add(pair.Key);
                    continue;
                }
                c.VisibleNow = now - c.LastSeenTime < 0.01f;
                _contacts.Add(c);
            }
            for (int i = 0; i < s_Expired.Count; i++) _memory.Remove(s_Expired[i]);
        }

        static readonly List<TargetableEntity> s_Expired = new List<TargetableEntity>(8);

        // Domain reload is disabled; a TickScratch list must not carry entries
        // from one play session into the next (StaticResetTests).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_Expired.Clear();
    }
}
