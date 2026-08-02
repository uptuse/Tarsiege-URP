using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Difficulty is only ever perception and execution — reaction latency, aim
    /// jitter, lead error. Never damage or health multipliers, so bots stay a
    /// valid instrument for balance.
    /// </summary>
    [System.Serializable]
    public struct BotSkill
    {
        public float reactionSeconds;
        public float aimJitterDegrees;
        /// <summary>0 = perfect lead, 1 = no lead at all.</summary>
        public float leadError;
        public float fireConeDegrees;

        public static BotSkill Easy => new BotSkill
        { reactionSeconds = 0.9f, aimJitterDegrees = 4.5f, leadError = 0.6f, fireConeDegrees = 6f };
        public static BotSkill Normal => new BotSkill
        { reactionSeconds = 0.5f, aimJitterDegrees = 2.5f, leadError = 0.3f, fireConeDegrees = 5f };
        public static BotSkill Hard => new BotSkill
        { reactionSeconds = 0.25f, aimJitterDegrees = 1.0f, leadError = 0.1f, fireConeDegrees = 4f };
    }

    /// <summary>
    /// Target selection (TurretBrain-style scoring) and the firing solution
    /// (MathsUtil.LeadPoint driven by the live weapon definition — new weapons
    /// aim correctly without bot changes). Fills the LookAt/Fire half of an
    /// intent; movement is BotPilot's half.
    /// </summary>
    public sealed class BotAim
    {
        const float EngageRange = 220f;

        readonly PlayerAvatar _avatar;
        readonly uint _jitterSeed;

        BotContact _current;
        float _acquiredAt = -999f;

        public BotAim(PlayerAvatar avatar, uint jitterSeed)
        {
            _avatar = avatar;
            _jitterSeed = jitterSeed;
        }

        public bool HasTarget => _current.Target != null && _current.Target.IsAlive;

        /// <summary>
        /// Picks a target and writes LookAt/Fire. Returns true when engaged (so the
        /// brain can decide whether to keep travelling or orbit the fight).
        /// A non-null preferred target (the enemy flag carrier) always wins.
        /// </summary>
        public bool Engage(IBotWorldView view, TargetableEntity preferred, ref BotIntent intent)
        {
            BotContact best = default;
            float bestScore = 0f;
            var contacts = view.Contacts;
            for (int i = 0; i < contacts.Count; i++)
            {
                BotContact c = contacts[i];
                float dist = Vector3.Distance(view.MyPosition, c.LastSeenPosition);
                if (dist > EngageRange) continue;

                float score = 1f - dist / EngageRange;
                if (!c.VisibleNow) score *= 0.4f;
                if (preferred != null && c.Target == preferred) score += 10f;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = c;
                }
            }

            if (best.Target == null)
            {
                _current = default;
                intent.Fire = false;
                return false;
            }

            if (best.Target != _current.Target)
            {
                _current = best;
                _acquiredAt = view.Now; // reaction clock starts on acquisition
            }
            else
            {
                _current = best;
            }

            Vector3 eye = _avatar.cameraRig != null
                ? _avatar.cameraRig.position
                : view.MyPosition + Vector3.up * 1.7f;

            Vector3 aim = SolveAim(view, eye, best);
            aim = ApplyJitter(view.Now, eye, aim);
            intent.LookAt = aim;

            BotSkill skill = OfflineBotDirector.Skill;
            bool reacted = view.Now - _acquiredAt >= skill.reactionSeconds;
            Vector3 toAim = aim - eye;
            float error = Vector3.Angle(
                _avatar.cameraRig != null ? _avatar.cameraRig.forward : _avatar.transform.forward,
                toAim);
            intent.Fire = reacted && best.VisibleNow && error < skill.fireConeDegrees;
            return true;
        }

        /// <summary>Aim at a static structure (generator breach). Fires inside range with LOS.</summary>
        public void EngageStructure(IBotWorldView view, Vector3 structurePos, ref BotIntent intent)
        {
            Vector3 eye = _avatar.cameraRig != null
                ? _avatar.cameraRig.position
                : view.MyPosition + Vector3.up * 1.7f;
            Vector3 aimPoint = structurePos + Vector3.up * 1.5f;
            intent.LookAt = aimPoint;

            float dist = Vector3.Distance(eye, aimPoint);
            if (dist > 90f)
            {
                intent.Fire = false;
                return;
            }

            Vector3 dir = (aimPoint - eye).normalized;
            bool blocked = Physics.Raycast(eye + dir, dir, out RaycastHit hit, dist - 2f,
                GameLayers.LosBlockMask, QueryTriggerInteraction.Ignore) &&
                Vector3.Distance(hit.point, aimPoint) > 4f;
            float error = Vector3.Angle(
                _avatar.cameraRig != null ? _avatar.cameraRig.forward : _avatar.transform.forward,
                dir);
            intent.Fire = !blocked && error < 4f;
        }

        Vector3 SolveAim(IBotWorldView view, Vector3 eye, in BotContact contact)
        {
            Vector3 targetPos = contact.VisibleNow && contact.Target != null
                ? contact.Target.AimPoint
                : contact.LastSeenPosition;
            Vector3 targetVel = contact.LastSeenVelocity;

            var projectile = _avatar.weapons != null
                ? _avatar.weapons.Current as ProjectileWeaponDef
                : null;
            if (projectile == null || projectile.muzzleSpeed <= 0f)
                return targetPos; // hitscan or beam: aim direct

            BotSkill skill = OfflineBotDirector.Skill;
            Vector3 lead = MathsUtil.LeadPoint(
                eye, projectile.muzzleSpeed, targetPos, targetVel);
            return Vector3.Lerp(lead, targetPos, skill.leadError);
        }

        Vector3 ApplyJitter(float now, Vector3 eye, Vector3 aim)
        {
            BotSkill skill = OfflineBotDirector.Skill;
            if (skill.aimJitterDegrees <= 0f) return aim;

            // Deterministic wander (NoiseUtil, never UnityEngine.Random — §C7).
            Vector3 sample = new Vector3(now * 1.7f, _jitterSeed * 0.61f, now * 2.3f);
            float nx = NoiseUtil.Value3D(sample, _jitterSeed) - 0.5f;
            float ny = NoiseUtil.Value3D(sample + Vector3.one * 17.3f, _jitterSeed) - 0.5f;

            float dist = Vector3.Distance(eye, aim);
            float radians = skill.aimJitterDegrees * Mathf.Deg2Rad;
            Vector3 dir = (aim - eye).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, dir).normalized;
            if (right.sqrMagnitude < 0.01f) right = Vector3.right;
            Vector3 up = Vector3.Cross(dir, right);

            return aim + (right * nx + up * ny) * (2f * radians * dist);
        }
    }
}
