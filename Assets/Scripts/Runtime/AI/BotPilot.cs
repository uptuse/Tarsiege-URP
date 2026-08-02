using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Locomotion heuristics: given a destination, produce move/ski/jet that the
    /// motor's physics actually reward. Greedy terrain-sampled steering — not the
    /// measured-table planner; that upgrades this class later behind the same
    /// signature. Encodes three hard motor rules: ski and jet are mutually
    /// exclusive (airborne ski = dive suppresses the jet), cleanline (moveInput
    /// along velocity) buys 22% grip relief above the ski floor, and grounded
    /// jets only fire on near-flat ground or while moving uphill.
    /// </summary>
    public sealed class BotPilot
    {
        const float SkiMinSpeed = 12f;      // below this flat skiing just bleeds speed
        const float CleanlineSpeed = 30f;   // above this, steer along velocity not target
        const float JetEnergyFloor = 0.25f; // keep a fighting reserve
        const float DiveHeight = 15f;       // metres of clearance before dive pays

        readonly PlayerAvatar _avatar;

        // Stuck escape: greedy steering can pin a bot against a face too steep to
        // walk and too tall for one jet arc. Detect no-progress and break out with
        // a jet burst on an offset heading before resuming the greedy course.
        Vector3 _lastProgressPos;
        float _stuckSince = -1f;
        float _escapeUntil = -1f;
        float _escapeSign = 1f;

        public BotPilot(PlayerAvatar avatar)
        {
            _avatar = avatar;
        }

        /// <summary>Fills the movement half of an intent (Move/Ski/Jet), leaving aim alone.</summary>
        public void Steer(IBotWorldView view, Vector3 destination, ref BotIntent intent)
        {
            if (UpdateStuckEscape(view, destination, ref intent)) return;
            Vector3 pos = view.MyPosition;
            Vector3 toTarget = MathsUtil.Horizontal(destination - pos);
            float distance = toTarget.magnitude;
            Vector3 dir = distance > 0.5f ? toTarget / distance : _avatar.transform.forward;
            float speed = view.MySpeed;
            Vector3 velocity = view.MyVelocity;

            float groundAhead = SampleHeight(pos + dir * 25f);
            float groundHere = SampleHeight(pos);
            float climb = groundAhead - groundHere;
            bool uphill = climb > 4f;
            bool downhill = climb < -4f;

            if (!view.MyGrounded)
            {
                float clearance = pos.y - groundHere;
                bool descending = velocity.y < -3f;

                if (descending && clearance > DiveHeight)
                {
                    // Dive: ski held while airborne. Free, doubles gravity, steers
                    // toward the fall line — and holds ski through the landing for
                    // the redirect bonus.
                    intent.Ski = true;
                    intent.Jet = false;
                    intent.MoveWorld = dir;
                }
                else if ((uphill || speed < SkiMinSpeed) &&
                         view.MyEnergyFraction > JetEnergyFloor)
                {
                    intent.Ski = false;
                    intent.Jet = true;
                    intent.MoveWorld = dir;
                }
                else
                {
                    // Plain air control; keep ski down if we are about to land fast
                    // so the landing redirect fires.
                    intent.Ski = speed > SkiMinSpeed;
                    intent.Jet = false;
                    intent.MoveWorld = dir;
                }
                return;
            }

            // Grounded.
            if (uphill && speed < 20f && view.MyEnergyFraction > JetEnergyFloor)
            {
                // Stalling into a climb: jet over it. Grounded jets fire while
                // moving uphill, and releasing ski is mandatory.
                intent.Ski = false;
                intent.Jet = true;
                intent.MoveWorld = dir;
                return;
            }

            bool ski = downhill || speed > SkiMinSpeed;
            intent.Ski = ski;
            intent.Jet = false;

            if (ski && speed > CleanlineSpeed)
            {
                // Cleanline: hold the velocity heading unless the target has drifted
                // far enough off it to be worth paying the grip penalty to correct.
                Vector3 velDir = MathsUtil.Horizontal(velocity).normalized;
                float offCourse = Vector3.SignedAngle(velDir, dir, Vector3.up);
                intent.MoveWorld = Mathf.Abs(offCourse) < 12f
                    ? velDir
                    : Vector3.Slerp(velDir, dir, 0.35f);
            }
            else
            {
                intent.MoveWorld = dir;
            }
        }

        static float SampleHeight(Vector3 at)
        {
            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null) return at.y;
            return terrain.SampleHeight(at) + terrain.GetPosition().y;
        }

        /// <summary>True while an escape overrides normal steering.</summary>
        bool UpdateStuckEscape(IBotWorldView view, Vector3 destination, ref BotIntent intent)
        {
            float now = view.Now;

            if (now < _escapeUntil)
            {
                Vector3 dir = MathsUtil.Horizontal(destination - view.MyPosition).normalized;
                intent.MoveWorld = Quaternion.Euler(0f, 35f * _escapeSign, 0f) * dir;
                intent.Ski = false;
                intent.Jet = view.MyEnergyFraction > 0.05f;
                return true;
            }

            bool wantsProgress =
                MathsUtil.Horizontal(destination - view.MyPosition).magnitude > 30f;
            bool crawling = view.MySpeed < 3f;

            if (!wantsProgress || !crawling)
            {
                _stuckSince = -1f;
                _lastProgressPos = view.MyPosition;
                return false;
            }

            if (_stuckSince < 0f)
            {
                _stuckSince = now;
                _lastProgressPos = view.MyPosition;
                return false;
            }

            if (now - _stuckSince > 2.5f &&
                Vector3.Distance(view.MyPosition, _lastProgressPos) < 4f)
            {
                _escapeUntil = now + 1.5f;
                _escapeSign = -_escapeSign; // alternate sides on repeated stalls
                _stuckSince = -1f;
            }
            return false;
        }
    }
}
