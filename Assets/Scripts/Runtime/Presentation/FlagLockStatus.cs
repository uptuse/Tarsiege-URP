using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Presentation for the flag lock (playtest F0029: the lock was invisible — the
    /// HUD waypoint read "Beta Flag" like an open objective and touching a locked
    /// flag did nothing at all). Placed by SceneForge.BuildFlagArea on each flag
    /// marker next to its Waypoint (forge-emitted — change the generator).
    ///
    /// Two jobs, both read-only over authoritative state:
    /// 1. While the owning team's power protects the flag, the Waypoint label
    ///    carries a [LOCKED] suffix; it drops the instant CanTakeFlagOf flips.
    /// 2. When the flag refuses a hostile pickup (CarryableFlag.PickupRefused) and
    ///    the toucher is the LOCAL player, explain why — centre alert + sound — at
    ///    most once per few seconds. Local-only: bots need no consolation.
    ///
    /// The refusal used to go out as GameEvents.Notify, which HudScreen renders as a
    /// 13 px line in the top-right feed. In the 2026-08-02 playtest that feed was
    /// being farmed by turret kill spam, and the player standing on the flag reported
    /// "no feedback when touching locked flag" — the line was there and lost. The
    /// denial is a direct answer to something the player just tried to do, so it now
    /// takes the centre alert channel, where nothing competes with it.
    /// </summary>
    [RequireComponent(typeof(Waypoint))]
    public class FlagLockStatus : MonoBehaviour
    {
        const string LockedSuffix = " [LOCKED]";
        /// <summary>Seconds between shield-denied toasts (the poll fires every frame).</summary>
        const float DeniedFeedbackCooldown = 3f;

        [Tooltip("The team whose flag this marker labels (the flag's owner).")]
        public Team team = Team.Alpha;

        [Tooltip("Sound hook: played at the flag when the local player touches it " +
                 "while it is still shielded. Optional (null = toast only).")]
        public AudioClip shieldDeniedSound;

        Waypoint _waypoint;
        string _baseLabel;
        bool _locked;
        CarryableFlag _flag;
        float _nextDeniedFeedback;

        /// <summary>True while the waypoint label carries the LOCKED suffix. For tests.</summary>
        public bool IsLocked => _locked;

        /// <summary>
        /// How many times this marker has explained the lock to the local player.
        /// Exists so a PlayMode test can assert the feedback fired without standing up
        /// a HudScreen — the alert channel itself is a null-conditional call away.
        /// </summary>
        public int DeniedFeedbackCount { get; private set; }

        void Awake()
        {
            _waypoint = GetComponent<Waypoint>();
            _baseLabel = _waypoint != null ? _waypoint.label : null;
        }

        void OnDisable()
        {
            if (_flag != null) _flag.PickupRefused -= OnPickupRefused;
            _flag = null;
        }

        void Update()
        {
            // Lazy-bind the flag: registration order at scene load is arbitrary.
            if (_flag == null)
            {
                _flag = CarryableFlag.For(team);
                if (_flag != null) _flag.PickupRefused += OnPickupRefused;
            }

            if (_waypoint == null) return;
            var director = MatchDirector.Instance;
            MatchCore core = director != null ? director.Core : null;
            bool locked = core != null && core.State == MatchState.Active &&
                          !core.CanTakeFlagOf(team);
            if (locked == _locked) return;

            _locked = locked;
            _waypoint.label = locked ? _baseLabel + LockedSuffix : _baseLabel;
        }

        void OnPickupRefused(TargetableEntity actor)
        {
            var local = LocalPlayerContext.Avatar;
            if (local == null || actor == null || actor != local.targetable) return;
            if (Time.time < _nextDeniedFeedback) return;

            var director = MatchDirector.Instance;
            MatchCore core = director != null ? director.Core : null;
            if (core == null || core.State != MatchState.Active) return;
            if (core.CanTakeFlagOf(team)) return; // refused for another reason

            _nextDeniedFeedback = Time.time + DeniedFeedbackCooldown;
            DeniedFeedbackCount++;
            UIRouter.Instance?.Hud?.ShowAlert(
                "FLAG SHIELDED — DESTROY THE " + team.ToString().ToUpperInvariant() +
                " GENERATORS", 2.5f, Styles.Warn);
            if (shieldDeniedSound != null && _flag != null)
                AudioSource.PlayClipAtPoint(shieldDeniedSound, _flag.transform.position);
        }
    }
}
