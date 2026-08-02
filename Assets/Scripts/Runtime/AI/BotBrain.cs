using UnityEngine;

namespace Tarsiege
{
    public enum BotRole { Capper, Chaser, Defender, Rover }

    /// <summary>
    /// Per-bot decision layer: reads only IBotWorldView, thinks at ~5 Hz, and
    /// composes a destination (BotPilot's half) with a firing solution (BotAim's
    /// half) into one BotIntent per think. Role behaviour keys off the objective
    /// oracle — MatchCore.StageFor already walks BreachPower → TakeFlag →
    /// ReturnFlag from world state, so bots do the right thing when a generator
    /// is repaired or a flag is dropped without any extra logic here.
    /// </summary>
    public sealed class BotBrain
    {
        public const float ThinkInterval = 0.2f;

        readonly OfflineBotWorldView _view;
        readonly BotPilot _pilot;
        readonly BotAim _aim;
        readonly BotRole _role;
        readonly uint _seed;

        float _nextThink = -1f;
        BotIntent _intent;

        public BotBrain(PlayerAvatar avatar, BotRole role, uint seed)
        {
            _view = new OfflineBotWorldView(avatar);
            _pilot = new BotPilot(avatar);
            _aim = new BotAim(avatar, seed);
            _role = role;
            _seed = seed;
            _intent = BotIntent.Idle(avatar.transform.position);
        }

        public BotRole Role => _role;
        public uint Seed => _seed;

        /// <summary>Returns the current intent, rethinking when due.</summary>
        public BotIntent Think(float now)
        {
            if (_nextThink < 0f)
            {
                // First think lands at a seeded phase inside the interval. Without
                // this every brain spawned in the same wave rethinks in the same
                // frame forever, and 32 aligned perception sweeps (each a pile of
                // LOS raycasts) turn the think rate into a recurring frame spike.
                _nextThink = now + ThinkInterval * ((_seed & 7) / 8f);
                return _intent;
            }
            if (now < _nextThink) return _intent;
            _nextThink = now + ThinkInterval;

            _view.Refresh(now);

            var intent = new BotIntent();
            Vector3 destination = PickDestination(out bool breaching);

            _pilot.Steer(_view, destination, ref intent);

            // Default look: where we are going.
            intent.LookAt = _view.MyPosition + intent.MoveWorld * 30f + Vector3.up * 1.5f;

            // Combat overlay. A carrier never stops to fight; everyone else fires
            // on the move. The enemy flag carrier is everyone's priority target.
            if (!_view.IAmCarrying)
            {
                bool engaged = _aim.Engage(_view, _view.EnemyFlagCarrier, ref intent);
                if (!engaged && breaching &&
                    _view.TryGetEnemyGenerator(out Vector3 gen, out bool alive) && alive)
                {
                    _aim.EngageStructure(_view, gen, ref intent);
                }
            }

            _intent = intent;
            return _intent;
        }

        Vector3 PickDestination(out bool breaching)
        {
            breaching = false;

            // Carrying the enemy flag: run it home. MatchDirector handles capture
            // by proximity at our stand.
            if (_view.IAmCarrying) return _view.MyStandPosition;

            RaidStage stage = _view.Objective;
            switch (_role)
            {
                case BotRole.Capper:
                    if (stage == RaidStage.BreachPower &&
                        _view.TryGetEnemyGenerator(out Vector3 gen, out bool alive) && alive)
                    {
                        breaching = true;
                        return Standoff(gen, 45f);
                    }
                    // Flag liftable (or dropped in the field): go get it.
                    return _view.EnemyFlagPosition;

                case BotRole.Chaser:
                    if (_view.MyFlagState == FlagCarryState.Carried &&
                        _view.EnemyFlagCarrier != null)
                        return _view.EnemyFlagCarrier.transform.position;
                    if (_view.MyFlagState == FlagCarryState.Dropped)
                        return _view.MyFlagPosition; // walk over it to auto-return
                    // Patrol midfield between the stands.
                    return Vector3.Lerp(_view.MyStandPosition, _view.EnemyStandPosition,
                        0.45f + 0.15f * Wander(3f));

                case BotRole.Defender:
                    if (_view.MyFlagState == FlagCarryState.Dropped)
                        return _view.MyFlagPosition;
                    if (_view.MyFlagState == FlagCarryState.Carried &&
                        _view.EnemyFlagCarrier != null)
                        return _view.EnemyFlagCarrier.transform.position;
                    // Hold a loose orbit around the stand, not a statue on it.
                    return _view.MyStandPosition +
                           new Vector3(Wander(7f), 0f, Wander(11f)) * 18f;

                case BotRole.Rover:
                default:
                    if (stage == RaidStage.BreachPower &&
                        _view.TryGetEnemyGenerator(out Vector3 rGen, out bool rAlive) && rAlive)
                    {
                        breaching = true;
                        return Standoff(rGen, 55f);
                    }
                    if (stage == RaidStage.ReturnFlag)
                    {
                        // Escort whoever carries: converge on our carrier's route home.
                        var enemyFlag = CarryableFlag.For(MatchCore.Opponent(_view.MyTeam));
                        if (enemyFlag != null && enemyFlag.State == FlagCarryState.Carried &&
                            enemyFlag.Carrier != null)
                            return enemyFlag.Carrier.transform.position;
                    }
                    return Vector3.Lerp(_view.MyStandPosition, _view.EnemyStandPosition,
                        0.6f + 0.2f * Wander(5f));
            }
        }

        /// <summary>Approach point offset from a structure so bots shoot from range, not point blank.</summary>
        Vector3 Standoff(Vector3 structure, float range)
        {
            Vector3 back = MathsUtil.Horizontal(_view.MyStandPosition - structure);
            if (back.sqrMagnitude < 1f) back = Vector3.forward;
            return structure + back.normalized * range;
        }

        /// <summary>Deterministic wander in [-1, 1], slow, per-bot (§C7: NoiseUtil, no UnityEngine.Random).</summary>
        float Wander(float rate)
        {
            return NoiseUtil.Value3D(
                new Vector3(_view.Now / rate, _seed * 0.37f, 0f), _seed) * 2f - 1f;
        }
    }
}
