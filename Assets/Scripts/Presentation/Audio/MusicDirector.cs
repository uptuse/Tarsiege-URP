using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Adaptive soundtrack conductor. Two field loops (calm bed + combat layer) are
    /// started on the same dspTime and never stopped — identical length, so combat
    /// intensity is purely a volume ramp on an always-synced layer. The menu drone
    /// crossfades against the pair, and match-end stings duck everything.
    ///
    /// Volume ownership: this component multiplies its own fades by the music slider
    /// each frame instead of registering with SoundMixer — SoundMixer snaps
    /// registered sources back to base×bucket on every settings change, which would
    /// fight the fades. The master slider still applies via AudioListener.volume.
    /// </summary>
    public class MusicDirector : MonoBehaviour
    {
        public AudioClip menuLoop;
        public AudioClip calmLoop;
        public AudioClip combatLayer;
        public AudioClip stingVictory;
        public AudioClip stingDefeat;

        const float CombatHold = 8f;      // seconds of quiet before combat relaxes
        const float DuckLevel = 0.15f;

        AudioSource _menuSrc;
        AudioSource _calmSrc;
        AudioSource _combatSrc;
        AudioSource _stingSrc;

        float _menuFade;
        float _calmFade;
        float _combatFade;
        float _combatHeat;
        float _duckUntil = float.MinValue;
        Health _boundHealth;

        void Awake()
        {
            _menuSrc = MakeLoop(menuLoop);
            _calmSrc = MakeLoop(calmLoop);
            _combatSrc = MakeLoop(combatLayer);
            _stingSrc = gameObject.AddComponent<AudioSource>();
            _stingSrc.playOnAwake = false;
            _stingSrc.spatialBlend = 0f;

            // One shared start time keeps calm and combat phase-locked forever.
            double start = AudioSettings.dspTime + 0.2;
            if (_menuSrc != null) _menuSrc.PlayScheduled(start);
            if (_calmSrc != null) _calmSrc.PlayScheduled(start);
            if (_combatSrc != null) _combatSrc.PlayScheduled(start);

            _menuFade = 1f;   // scenes open on the menu
        }

        AudioSource MakeLoop(AudioClip clip)
        {
            if (clip == null) return null;
            var src = gameObject.AddComponent<AudioSource>();
            src.clip = clip;
            src.loop = true;
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            src.volume = 0f;
            return src;
        }

        void OnEnable()
        {
            GameEvents.DamageDealt += OnDamageDealt;
            GameEvents.MatchEnded += OnMatchEnded;
            LocalPlayerContext.Changed += OnLocalAvatarChanged;
            OnLocalAvatarChanged(LocalPlayerContext.Avatar);
        }

        void OnDisable()
        {
            GameEvents.DamageDealt -= OnDamageDealt;
            GameEvents.MatchEnded -= OnMatchEnded;
            LocalPlayerContext.Changed -= OnLocalAvatarChanged;
            BindHealth(null);
        }

        void OnLocalAvatarChanged(PlayerAvatar avatar)
            => BindHealth(avatar != null ? avatar.health : null);

        void BindHealth(Health health)
        {
            if (_boundHealth != null) _boundHealth.Damaged -= OnLocalDamaged;
            _boundHealth = health;
            if (_boundHealth != null) _boundHealth.Damaged += OnLocalDamaged;
        }

        void OnLocalDamaged(DamageInfo info) => _combatHeat = CombatHold;

        void OnDamageDealt(Vector3 pos, float amount, bool lethal)
            => _combatHeat = CombatHold;

        /// <summary>External escalation hook (demo pressure, alarms).</summary>
        public void SetCombat(float seconds)
            => _combatHeat = Mathf.Max(_combatHeat, seconds);

        void OnMatchEnded(MatchOutcome outcome)
        {
            var director = MatchDirector.Instance;
            Team view = director != null ? director.ViewTeam : Team.Alpha;
            bool won = (outcome == MatchOutcome.AlphaWin && view == Team.Alpha) ||
                       (outcome == MatchOutcome.BetaWin && view == Team.Beta);
            AudioClip sting = outcome == MatchOutcome.Draw
                ? stingDefeat
                : won ? stingVictory : stingDefeat;
            if (sting != null && _stingSrc != null)
            {
                _stingSrc.volume = SettingsStore.Current.musicVolume;
                _stingSrc.PlayOneShot(sting);
            }
            _duckUntil = Time.unscaledTime + 5f;
            _combatHeat = 0f;
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            _combatHeat = Mathf.Max(0f, _combatHeat - dt);

            bool menuUp = MenuScreen.Instance != null && MenuScreen.Instance.IsOpen;
            float menuTarget = menuUp ? 1f : 0f;
            float calmTarget = menuUp ? 0f : 1f;
            float combatTarget = !menuUp && _combatHeat > 0f ? 1f : 0f;

            float duck = Time.unscaledTime < _duckUntil ? DuckLevel : 1f;

            // In: 2 s for beds, out: 2.5 s; combat leaves slowly (5 s) so a lull
            // does not slam the mix.
            _menuFade = MoveToward(_menuFade, menuTarget, dt / 2.5f);
            _calmFade = MoveToward(_calmFade, calmTarget, dt / 2.5f);
            _combatFade = MoveToward(_combatFade, combatTarget,
                combatTarget > _combatFade ? dt / 2f : dt / 5f);

            float music = SettingsStore.Current.musicVolume;
            if (_menuSrc != null) _menuSrc.volume = _menuFade * duck * music * 0.9f;
            if (_calmSrc != null) _calmSrc.volume = _calmFade * duck * music * 0.8f;
            if (_combatSrc != null) _combatSrc.volume = _combatFade * duck * music * 0.9f;
        }

        static float MoveToward(float value, float target, float step)
            => Mathf.MoveTowards(value, target, step);
    }
}
