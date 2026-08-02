using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Reactive (unscheduled) base alarm: when the player damages a Beta base
    /// object, the Beta base goes on alert for 60 s — a klaxon loop at the base
    /// center plus a turret buff (TurretBrain rangeMultiplier 1.25, refireMultiplier
    /// 0.75). Watches Beta BaseObject Health.Damaged directly (registry sweep,
    /// refreshed periodically for late spawns). Klaxon clip is forge-wired.
    /// </summary>
    public class BaseAlarmSystem : MonoBehaviour
    {
        [Tooltip("Forge-wired alarm loop clip (AudioForge 'alarm_klaxon'). Optional.")]
        public AudioClip klaxonClip;
        public float alarmDuration = 60f;
        public float rangeBuff = 1.25f;
        public float refireBuff = 0.75f;

        [Tooltip("Extra turret range/refire pressure added per capture conceded.")]
        public float escalationStep = 0.12f;

        public static BaseAlarmSystem Instance { get; private set; }

        public bool AlarmActive { get; private set; }

        /// <summary>Captures conceded so far; steps the turret buffs up.</summary>
        public int EscalationLevel { get; private set; }

        /// <summary>
        /// While latched the alarm cannot time out. The match director holds this
        /// during a flag carry: a base whose flag is being run should stay lit up
        /// rather than relax 60 s after the last shot was fired at it.
        /// </summary>
        public bool Latched { get; private set; }

        readonly HashSet<Health> _watched = new HashSet<Health>();
        float _rewatchTimer;
        float _alarmLeft;
        AudioSource _klaxon;
        Vector3 _betaCenter;
        bool _haveBetaCenter;

        void Awake() => Instance = this;

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void OnEnable()
        {
            WatchBetaBaseObjects();
            GameEvents.PlayerSpawned += OnPlayerSpawned;
        }

        void OnDisable()
        {
            GameEvents.PlayerSpawned -= OnPlayerSpawned;
            foreach (var h in _watched)
                if (h != null) h.Damaged -= OnBetaBaseDamaged;
            _watched.Clear();
            EndAlarm();
        }

        void OnPlayerSpawned(GameObject player) => WatchBetaBaseObjects();

        void Update()
        {
            // Periodic refresh catches forge/deployable objects created after Awake.
            _rewatchTimer -= Time.deltaTime;
            if (_rewatchTimer <= 0f)
            {
                _rewatchTimer = 5f;
                WatchBetaBaseObjects();
            }

            if (AlarmActive && !Latched)
            {
                _alarmLeft -= Time.deltaTime;
                if (_alarmLeft <= 0f) EndAlarm();
            }
        }

        // ------------------------------------------------------------ match hooks

        /// <summary>Raises the alarm, or refreshes it if already up.</summary>
        public void Alert()
        {
            if (AlarmActive) _alarmLeft = alarmDuration;
            else StartAlarm();
        }

        /// <summary>Holds the alarm up until released. Raises it if it was down.</summary>
        public void SetLatched(bool latched)
        {
            Latched = latched;
            if (latched) Alert();
            else _alarmLeft = Mathf.Max(_alarmLeft, alarmDuration);
        }

        /// <summary>
        /// Drops the alarm now and clears the turret buffs.
        ///
        /// Distinct from <c>SetLatched(false)</c>, which only stops the alarm being *held*
        /// up and then extends its timer by a full duration. Restarting a match needs the
        /// alarm actually down, not down-in-a-minute.
        /// </summary>
        public void Silence()
        {
            Latched = false;
            _alarmLeft = 0f;
            EndAlarm();
        }

        /// <summary>Steps defensive pressure. Applies immediately if the alarm is up.</summary>
        public void SetEscalation(int level)
        {
            EscalationLevel = Mathf.Max(0, level);
            if (AlarmActive) ApplyBuffs();
        }

        void ApplyBuffs() =>
            SetTurretBuff(rangeBuff + escalationStep * EscalationLevel,
                          Mathf.Max(0.35f, refireBuff - escalationStep * 0.5f * EscalationLevel));

        void WatchBetaBaseObjects()
        {
            var items = RegistryOf<Health>.Items;
            for (int i = 0; i < items.Count; i++)
            {
                var h = items[i];
                if (h == null || h.team != Team.Beta ||
                    h.category != HealthCategory.BaseObject) continue;
                if (_watched.Add(h))
                    h.Damaged += OnBetaBaseDamaged;
                if (!_haveBetaCenter)
                {
                    var label = h.GetComponentInParent<BaseLabel>();
                    if (label != null)
                    {
                        _betaCenter = label.transform.position;
                        _haveBetaCenter = true;
                    }
                }
            }
        }

        void OnBetaBaseDamaged(DamageInfo info)
        {
            if (info.sourceTeam != Team.Alpha) return;
            if (AlarmActive)
            {
                _alarmLeft = alarmDuration; // refresh
                return;
            }
            StartAlarm();
        }

        void StartAlarm()
        {
            AlarmActive = true;
            _alarmLeft = alarmDuration;
            ApplyBuffs();

            if (klaxonClip != null && _klaxon == null)
            {
                var go = new GameObject("BetaKlaxon");
                go.transform.position = _haveBetaCenter
                    ? _betaCenter + Vector3.up * 8f
                    : FallbackBetaCenter();
                _klaxon = go.AddComponent<AudioSource>();
                _klaxon.clip = klaxonClip;
                _klaxon.loop = true;
                _klaxon.spatialBlend = 1f;
                _klaxon.maxDistance = 600f;
                _klaxon.rolloffMode = AudioRolloffMode.Linear;
                _klaxon.volume = 0.9f;
                SoundMixer.Register(_klaxon, SoundBucket.Sfx);
                _klaxon.Play();
            }
            else if (_klaxon != null)
            {
                _klaxon.Play();
            }

            GameEvents.Notify("BETA BASE ALARM — defenses heightened");
            UIRouter.Instance?.Hud?.ShowAlert("BETA BASE ALARM", 4f);
        }

        void EndAlarm()
        {
            if (!AlarmActive && _klaxon == null) return;
            AlarmActive = false;
            SetTurretBuff(1f, 1f);
            if (_klaxon != null) _klaxon.Stop();
        }

        void SetTurretBuff(float range, float refire)
        {
            var brains = RegistryOf<TurretBrain>.Items;
            for (int i = 0; i < brains.Count; i++)
            {
                var brain = brains[i];
                if (brain == null || brain.OwnerTeam != Team.Beta) continue;
                brain.rangeMultiplier = range;
                brain.refireMultiplier = refire;
            }
        }

        Vector3 FallbackBetaCenter()
        {
            foreach (var label in FindObjectsByType<BaseLabel>())
                if (label.team == Team.Beta)
                {
                    _betaCenter = label.transform.position;
                    _haveBetaCenter = true;
                    return _betaCenter + Vector3.up * 8f;
                }
            return Vector3.zero;
        }
    }
}
