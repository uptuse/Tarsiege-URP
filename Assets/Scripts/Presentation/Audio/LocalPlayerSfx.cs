using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// The local player's body sounds — the audio half of game feel that the world's
    /// 3D sources can't carry: a ground-contact ski slide loop (speed-driven, distinct
    /// from SkiFlowFeedback's airspeed wind), landing thumps scaled by impact, the
    /// hit-confirm tick (audio hitmarker, mirroring the reticle flash off the same
    /// GameEvents.DamageDealt), and a damage-taken thud off the local Health.
    /// Everything is 2D and folds the SFX slider in locally, SkiFlowFeedback-style —
    /// speed-driven volumes and SoundMixer's base-volume snapback don't mix.
    /// Clips are forge-wired by SceneForge; each is silently inactive if absent.
    /// </summary>
    public class LocalPlayerSfx : MonoBehaviour
    {
        public AudioClip skiLoop;
        public AudioClip[] landThumps;
        public AudioClip hitConfirm;
        public AudioClip hitConfirmKill;
        public AudioClip[] damageTaken;

        public float skiSpeedMin = 8f;
        public float skiSpeedMax = 50f;
        public float landMinFallSpeed = 7f;
        public float landMaxFallSpeed = 32f;

        static readonly System.Random Rng = new System.Random(7331);

        AudioSource _ski;
        AudioSource _oneShot;
        PlayerAvatar _boundAvatar;
        Health _boundHealth;
        WeaponController _boundWeapons;
        float _lastLocalFire = float.MinValue;
        bool _wasGrounded;
        float _prevY;
        float _fallSpeed;
        float _nextHitTime;
        float _nextHurtTime;

        void Awake()
        {
            _oneShot = gameObject.AddComponent<AudioSource>();
            _oneShot.playOnAwake = false;
            _oneShot.spatialBlend = 0f;

            _ski = gameObject.AddComponent<AudioSource>();
            _ski.clip = skiLoop;
            _ski.loop = true;
            _ski.playOnAwake = false;
            _ski.spatialBlend = 0f;
            _ski.volume = 0f;
            if (skiLoop != null) _ski.Play();
        }

        void OnEnable()
        {
            GameEvents.DamageDealt += OnDamageDealt;
            LocalPlayerContext.Changed += OnLocalAvatarChanged;
            OnLocalAvatarChanged(LocalPlayerContext.Avatar);
        }

        void OnDisable()
        {
            GameEvents.DamageDealt -= OnDamageDealt;
            LocalPlayerContext.Changed -= OnLocalAvatarChanged;
            BindHealth(null);
            BindWeapons(null);
        }

        void OnLocalAvatarChanged(PlayerAvatar avatar)
        {
            _boundAvatar = avatar;
            _wasGrounded = true; // never thump on spawn
            _fallSpeed = 0f;
            _prevY = avatar != null ? avatar.transform.position.y : 0f;
            BindHealth(avatar != null ? avatar.health : null);
            BindWeapons(avatar != null ? avatar.weapons : null);
        }

        void BindWeapons(WeaponController weapons)
        {
            if (_boundWeapons != null) _boundWeapons.Fired -= OnLocalFired;
            _boundWeapons = weapons;
            if (_boundWeapons != null) _boundWeapons.Fired += OnLocalFired;
        }

        void OnLocalFired(WeaponDefinition def) => _lastLocalFire = Time.unscaledTime;

        void BindHealth(Health health)
        {
            if (_boundHealth != null) _boundHealth.Damaged -= OnLocalDamaged;
            _boundHealth = health;
            if (_boundHealth != null) _boundHealth.Damaged += OnLocalDamaged;
        }

        // GameEvents.DamageDealt — the reticle-hitmarker signal, but it fires for ANY
        // player-avatar-sourced damage, and bots ARE player avatars: in a 16v16 bot
        // brawl (or idling at the menu over one) it fires constantly. Audio makes that
        // flaw unbearable where the silent reticle flash never was, so the tick only
        // plays when it can plausibly be OUR hit: the local player fired in the last
        // few seconds or is holding a beam, and the menu is down.
        void OnDamageDealt(Vector3 worldPos, float amount, bool lethal)
        {
            if (MenuScreen.Instance != null && MenuScreen.Instance.IsOpen) return;
            if (_boundAvatar == null) return;
            bool firedRecently = Time.unscaledTime - _lastLocalFire < 4f;
            bool beamHeld = _boundWeapons != null && _boundWeapons.FireHeld;
            if (!firedRecently && !beamHeld) return;
            if (Time.unscaledTime < _nextHitTime && !lethal) return;
            _nextHitTime = Time.unscaledTime + 0.06f; // chaingun spam gates, kills always land
            AudioClip clip = lethal && hitConfirmKill != null ? hitConfirmKill : hitConfirm;
            if (clip == null) return;
            _oneShot.pitch = 1f + ((float)Rng.NextDouble() * 2f - 1f) * 0.03f;
            _oneShot.PlayOneShot(clip, 0.9f * Sfx());
        }

        void OnLocalDamaged(DamageInfo info)
        {
            if (damageTaken == null || damageTaken.Length == 0) return;
            if (Time.unscaledTime < _nextHurtTime) return;
            _nextHurtTime = Time.unscaledTime + 0.15f;
            var clip = damageTaken[Rng.Next(damageTaken.Length)];
            if (clip == null) return;
            _oneShot.pitch = 1f + ((float)Rng.NextDouble() * 2f - 1f) * 0.06f;
            _oneShot.PlayOneShot(clip, Sfx());
        }

        void Update()
        {
            var avatar = LocalPlayerContext.Avatar;
            if (!ReferenceEquals(avatar, _boundAvatar))
                OnLocalAvatarChanged(avatar);

            var motor = _boundAvatar != null && !_boundAvatar.InVehicle
                ? _boundAvatar.motor : null;

            UpdateFall(motor);
            UpdateSki(motor);
        }

        void UpdateFall(PlayerMotor motor)
        {
            if (motor == null || _boundAvatar == null)
            {
                _wasGrounded = true;
                _fallSpeed = 0f;
                return;
            }

            // Presentation-side vertical speed: the motor doesn't expose velocity, and
            // this only feeds a thump volume, so a transform delta is plenty.
            float y = _boundAvatar.transform.position.y;
            float dt = Time.deltaTime;
            if (dt > 0.0001f)
            {
                float vy = (y - _prevY) / dt;
                // Track the deepest recent descent, not the instantaneous frame — the
                // motor may already be resolving the surface on the frame Grounded flips.
                _fallSpeed = vy < 0f ? Mathf.Max(_fallSpeed, -vy) : Mathf.Max(0f, _fallSpeed - 60f * dt);
            }
            _prevY = y;

            bool grounded = motor.Grounded;
            if (grounded && !_wasGrounded && _fallSpeed > landMinFallSpeed &&
                landThumps != null && landThumps.Length > 0)
            {
                float impact = Mathf.Clamp01((_fallSpeed - landMinFallSpeed) /
                                             (landMaxFallSpeed - landMinFallSpeed));
                var clip = landThumps[Rng.Next(landThumps.Length)];
                if (clip != null)
                {
                    _oneShot.pitch = 1f + ((float)Rng.NextDouble() * 2f - 1f) * 0.07f;
                    _oneShot.PlayOneShot(clip, (0.35f + 0.65f * impact) * Sfx());
                }
                _fallSpeed = 0f;
            }
            _wasGrounded = grounded;
        }

        void UpdateSki(PlayerMotor motor)
        {
            if (_ski == null) return;
            bool sliding = motor != null && motor.Skiing && motor.Grounded;
            float speed = motor != null ? motor.Speed : 0f;
            float t = sliding
                ? Mathf.Clamp01((speed - skiSpeedMin) / (skiSpeedMax - skiSpeedMin))
                : 0f;
            float target = sliding ? Mathf.Lerp(0.25f, 1f, t) : 0f;
            _ski.volume = Mathf.Lerp(_ski.volume, target * 0.7f * Sfx(),
                MathsUtil.ExpDamp(10f, Time.deltaTime));
            _ski.pitch = 0.85f + 0.4f * t;
        }

        static float Sfx() => SettingsStore.Current.sfxVolume;
    }
}
