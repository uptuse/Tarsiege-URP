using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Session combat/movement records, cleared at each match start. Static so the
    /// results screen can read it without a scene lookup; every field resets on
    /// SubsystemRegistration (domain reload is disabled in this project).
    /// </summary>
    public static class AccoladeSession
    {
        public static int Kills;
        public static int MidAirs;
        public static int ShotsFired;
        public static int ShotsHit;
        public static float MaxSpeed;
        public static float DistanceSkied;
        public static float DamageDealt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Clear();

        public static void Clear()
        {
            Kills = 0;
            MidAirs = 0;
            ShotsFired = 0;
            ShotsHit = 0;
            MaxSpeed = 0f;
            DistanceSkied = 0f;
            DamageDealt = 0f;
        }

        /// <summary>One-line record for the results screen; null when nothing happened.</summary>
        public static string Summary()
        {
            if (ShotsFired == 0 && MaxSpeed < 1f) return null;
            var sb = new System.Text.StringBuilder(96);
            sb.Append("Kills ").Append(Kills);
            if (MidAirs > 0) sb.Append("   ·   Airbreaks ").Append(MidAirs);
            sb.Append("   ·   Top speed ").Append(Mathf.RoundToInt(MaxSpeed)).Append(" m/s");
            if (DistanceSkied >= 100f)
                sb.Append("   ·   Drifted ").Append((DistanceSkied / 1000f).ToString("0.0"))
                  .Append(" km");
            if (ShotsFired > 0)
                // Hits-of-shots-fired, hard-capped: multi-hit weapons (pellets,
                // splash over several victims) once inflated this past 100%
                // (playtest: "Hit rate 203%").
                sb.Append("   ·   Hit rate ")
                  .Append(Mathf.Min(100, Mathf.RoundToInt(100f * ShotsHit / ShotsFired)))
                  .Append("%");
            return sb.ToString();
        }
    }

    /// <summary>
    /// Feeds <see cref="AccoladeSession"/> and pops the brag toasts — MID-AIR! on an
    /// explosive kill against an airborne victim (the Tribes signature), and a speed
    /// toast at each new 20 m/s band. Pure presentation: reads events and the motor,
    /// mutates nothing in gameplay.
    /// </summary>
    public class AccoladeTracker : MonoBehaviour
    {
        const float SkiCountSpeed = 20f;

        PlayerAvatar _avatar;
        WeaponController _weapons;
        float _nextSpeedToast = 60f;
        int _lastHitFrame = -1;

        void OnEnable()
        {
            GameEvents.DamageDealt += OnDamageDealt;
            GameEvents.ObjectDestroyed += OnObjectDestroyed;
        }

        void OnDisable()
        {
            GameEvents.DamageDealt -= OnDamageDealt;
            GameEvents.ObjectDestroyed -= OnObjectDestroyed;
            Rebind(null);
        }

        void Update()
        {
            var avatar = LocalPlayerContext.Avatar;
            if (!ReferenceEquals(avatar, _avatar)) Rebind(avatar);
            if (_avatar == null || _avatar.motor == null) return;

            float speed = _avatar.motor.Speed;
            if (speed > AccoladeSession.MaxSpeed)
            {
                AccoladeSession.MaxSpeed = speed;
                if (speed >= _nextSpeedToast)
                {
                    _nextSpeedToast = (Mathf.Floor(speed / 20f) + 1f) * 20f;
                    UIRouter.Instance?.Hud?.ShowAlert(
                        Mathf.RoundToInt(speed) + " M/S!", 1.2f, Styles.XpGold);
                }
            }

            if (_avatar.relay != null && _avatar.relay.SkiHeld && speed > SkiCountSpeed)
                AccoladeSession.DistanceSkied += speed * Time.deltaTime;
        }

        void Rebind(PlayerAvatar avatar)
        {
            if (_weapons != null) _weapons.Fired -= OnFired;
            _avatar = avatar;
            _weapons = avatar != null ? avatar.GetComponent<WeaponController>() : null;
            if (_weapons != null) _weapons.Fired += OnFired;
            if (avatar != null) _nextSpeedToast = Mathf.Max(_nextSpeedToast, 60f);
        }

        void OnFired(WeaponDefinition def) => AccoladeSession.ShotsFired++;

        void OnDamageDealt(Vector3 worldPos, float amount, bool lethal)
        {
            AccoladeSession.DamageDealt += amount;
            // Hit rate is hits-of-shots-fired: a shotgun blast or a splash hit that
            // damages several victims lands all its DamageDealt events in the same
            // frame — credit one hit, not one per pellet/victim (F: 203% hit rate).
            if (Time.frameCount != _lastHitFrame &&
                AccoladeSession.ShotsHit < AccoladeSession.ShotsFired)
            {
                _lastHitFrame = Time.frameCount;
                AccoladeSession.ShotsHit++;
            }
        }

        void OnObjectDestroyed(Health victim, DamageInfo info)
        {
            var local = LocalPlayerContext.Avatar;
            if (local == null || victim == null || info.source == null) return;
            if (info.source.GetComponentInParent<PlayerAvatar>() != local) return;

            AccoladeSession.Kills++;

            if (info.type != DamageType.Explosive) return;
            var rb = victim.GetComponentInParent<Rigidbody>();
            bool airborne = rb != null && !rb.isKinematic &&
                            Mathf.Abs(rb.linearVelocity.y) > 2.5f;
            if (!airborne) return;

            AccoladeSession.MidAirs++;
            ProgressionHooks.Award(15, "Airbreak");
            UIRouter.Instance?.Hud?.ShowAlert("AIRBREAK", 1.4f, Styles.XpGold);
        }
    }
}
