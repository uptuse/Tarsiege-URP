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

        // Per-bot spread around the difficulty baseline (seeded, fixed for the
        // bot's life). A 16-strong team with identical reaction and jitter reads
        // as one organism; ±30% makes it read as sixteen shooters. Difficulty
        // semantics survive: Hard's slowest reactor still beats Easy's fastest.
        readonly float _reactionScale;
        readonly float _jitterScale;
        readonly float _leadScale;

        BotContact _current;
        float _acquiredAt = -999f;

        public BotAim(PlayerAvatar avatar, uint jitterSeed)
        {
            _avatar = avatar;
            _jitterSeed = jitterSeed;
            _reactionScale = Mathf.Lerp(0.75f, 1.3f,
                NoiseUtil.Value3D(new Vector3(1.7f, 9.1f, 3.3f), jitterSeed));
            _jitterScale = Mathf.Lerp(0.7f, 1.35f,
                NoiseUtil.Value3D(new Vector3(5.9f, 2.2f, 8.4f), jitterSeed));
            _leadScale = Mathf.Lerp(0.8f, 1.25f,
                NoiseUtil.Value3D(new Vector3(4.4f, 6.8f, 1.2f), jitterSeed));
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
            BotContact held = default;
            float heldScore = -1f;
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
                if (c.Target == _current.Target)
                {
                    held = c;
                    heldScore = score;
                }
            }

            // Stickiness: keep the tracked target unless the alternative is clearly
            // better. At 16v16 density near-equal contacts otherwise swap on almost
            // every think, and every swap restarts the reaction clock — the 32-bot
            // soak deadlocked into a zero-kill match exactly this way. The flag
            // carrier's +10 bonus clears the margin, so carrier focus still wins
            // instantly.
            if (heldScore > 0f && bestScore < heldScore * 1.35f)
                best = held;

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

            // The trigger cone is judged against the CLEAN solution. Judging it
            // against the jittered point chases a moving goalpost: forward tracks
            // last think's jitter draw while the gate measures this think's, and
            // two independent draws sit outside a 4-6° cone often enough to
            // paralyse the trigger. Jitter still shapes where shots actually GO
            // (LookAt), which is the miss model doing its job.
            Vector3 solution = SolveAim(view, eye, best);
            Vector3 aim = ApplyJitter(view.Now, eye, solution);
            intent.LookAt = aim;

            BotSkill skill = OfflineBotDirector.Skill;
            bool reacted = view.Now - _acquiredAt >= skill.reactionSeconds * _reactionScale;
            // Fire on recent sight, not this-instant sight: a one-think LOS flicker
            // (bodies crossing, jitter clipping a wall edge) should not zero a
            // committed trigger; the shot goes to the last-seen point.
            bool recentlySeen = view.Now - best.LastSeenTime < 0.35f;
            float error = Vector3.Angle(
                _avatar.cameraRig != null ? _avatar.cameraRig.forward : _avatar.transform.forward,
                solution - eye);
            intent.Fire = reacted && recentlySeen && error < skill.fireConeDegrees &&
                          !FriendlyInFireLine(view.MyTeam, eye, aim);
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
            intent.Fire = !blocked && error < 4f &&
                          !FriendlyInFireLine(view.MyTeam, eye, aimPoint);
        }

        /// <summary>
        /// Friendly fire is real in this game (Health.ApplyDamage has no team
        /// gate), and a 16-bot team converging on one objective constantly
        /// crosses its own fire lanes. Hold fire while a living teammate stands
        /// inside a 1.5 m corridor along the shot. Registry sweep, no physics —
        /// runs only on ticks that would otherwise pull the trigger.
        /// </summary>
        bool FriendlyInFireLine(Team myTeam, Vector3 eye, Vector3 aim)
        {
            Vector3 line = aim - eye;
            float len = line.magnitude;
            if (len < 8f) return false; // point-blank duels are their own problem
            Vector3 dir = line / len;

            var avatars = RegistryOf<PlayerAvatar>.Items;
            for (int i = 0; i < avatars.Count; i++)
            {
                PlayerAvatar a = avatars[i];
                if (a == null || a == _avatar || a.team != myTeam) continue;
                if (a.health == null || !a.health.IsAlive) continue;

                Vector3 to = a.transform.position + Vector3.up * 1f - eye;
                float along = Vector3.Dot(to, dir);
                // A friendly close to the TARGET no longer screens the shot —
                // splash there lands on the enemy anyway, and in a 16-a-side brawl
                // an end-to-end corridor mutes half the team's triggers.
                if (along < 2f || along > len * 0.85f) continue;
                if ((to - dir * along).sqrMagnitude < 1.44f) return true;
            }
            return false;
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
            return Vector3.Lerp(lead, targetPos,
                Mathf.Clamp01(skill.leadError * _leadScale));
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
            float radians = skill.aimJitterDegrees * _jitterScale * Mathf.Deg2Rad;
            Vector3 dir = (aim - eye).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, dir).normalized;
            if (right.sqrMagnitude < 0.01f) right = Vector3.right;
            Vector3 up = Vector3.Cross(dir, right);

            return aim + (right * nx + up * ny) * (2f * radians * dist);
        }
    }
}
