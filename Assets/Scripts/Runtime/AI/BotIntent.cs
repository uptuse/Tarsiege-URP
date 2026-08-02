using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// One tick of bot will: where to move (world space), where to look, and which
    /// held verbs are down. This is the permanent boundary between decision code
    /// and whatever carries the input — offline it is applied through
    /// PlayerAvatar.SetExternalInput; under a bound simulation session the same
    /// intent serializes into a SimPlayerCommand instead. Brains never see the
    /// transport.
    /// </summary>
    public struct BotIntent
    {
        /// <summary>World-space movement direction; magnitude is ignored by the motor.</summary>
        public Vector3 MoveWorld;
        /// <summary>World point the bot looks at (drives yaw + pitch, and therefore aim).</summary>
        public Vector3 LookAt;
        public bool Ski;
        public bool Jet;
        public bool Fire;

        public static BotIntent Idle(Vector3 position) => new BotIntent
        {
            MoveWorld = Vector3.zero,
            LookAt = position + Vector3.forward,
        };
    }

    /// <summary>Applies a BotIntent to a body. One implementation per transport.</summary>
    public interface IBotActuator
    {
        void Apply(in BotIntent intent);
        /// <summary>Zero all inputs (death, despawn, brain disabled).</summary>
        void Clear();
    }

    /// <summary>
    /// Offline actuator: converts intent to yaw/pitch/move-axes and applies it via
    /// PlayerAvatar.SetExternalInput — the same seam PlayerAvatarCommandApplier
    /// uses for accepted SimPlayerCommands, so decision code written against this
    /// runs unchanged when the command path replaces it.
    /// </summary>
    public sealed class DirectAvatarActuator : IBotActuator
    {
        readonly PlayerAvatar _avatar;

        public DirectAvatarActuator(PlayerAvatar avatar)
        {
            _avatar = avatar;
        }

        public void Apply(in BotIntent intent)
        {
            if (_avatar == null) return;

            Vector3 eye = _avatar.cameraRig != null
                ? _avatar.cameraRig.position
                : _avatar.transform.position + Vector3.up * 1.7f;
            Vector3 look = intent.LookAt - eye;
            if (look.sqrMagnitude < 1e-6f) look = _avatar.transform.forward;

            float yaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg;
            float pitch = -Mathf.Atan2(
                look.y, MathsUtil.Horizontal(look).magnitude) * Mathf.Rad2Deg;
            pitch = Mathf.Clamp(pitch, -89f, 89f);

            // moveInput is consumed in the yaw frame (the camera rig carries no yaw
            // of its own), so rotate the world-space wish into it.
            Vector3 wish = MathsUtil.Horizontal(intent.MoveWorld);
            Vector2 move = Vector2.zero;
            if (wish.sqrMagnitude > 1e-6f)
            {
                Vector3 local = Quaternion.Euler(0f, -yaw, 0f) * wish.normalized;
                move = new Vector2(local.x, local.z);
            }

            // The motor's !_diving gate: airborne ski suppresses the jet entirely,
            // so a jetting intent must never also hold ski.
            bool ski = intent.Ski && !intent.Jet;

            _avatar.SetExternalInput(move, intent.Jet, ski, intent.Fire, yaw, pitch);
        }

        public void Clear()
        {
            if (_avatar == null) return;
            float yaw = _avatar.transform.eulerAngles.y;
            _avatar.SetExternalInput(Vector2.zero, false, false, false, yaw, 0f);
        }
    }
}
