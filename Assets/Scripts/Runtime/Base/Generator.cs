using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Base generator. Requires a Health sibling (forge sets destroyOnDeath=false so
    /// the generator stays in scene as disabled-repairable). Feeds PowerNetwork.
    /// </summary>
    [RequireComponent(typeof(Health))]
    public class Generator : MonoBehaviour
    {
        Health _health;

        public Team Team => _health != null ? _health.team : Team.Neutral;
        public bool IsOnline => _health != null && _health.IsAlive;

        void Awake()
        {
            _health = GetComponent<Health>();
        }

        void OnEnable()
        {
            if (_health == null) _health = GetComponent<Health>();
            if (_health != null)
            {
                _health.Died += OnDied;
                _health.Revived += OnRevived;
                _health.TeamChanged += OnTeamChanged;
            }
            PowerNetwork.Register(this);
        }

        void OnDisable()
        {
            if (_health != null)
            {
                _health.Died -= OnDied;
                _health.Revived -= OnRevived;
                _health.TeamChanged -= OnTeamChanged;
            }
            PowerNetwork.Unregister(this);
        }

        /// <summary>
        /// The authority moved this generator to the other side, so its power has to move
        /// with it.
        ///
        /// <para><c>Health.TeamChanged</c> is raised by <c>Health.RestoreSimulationState</c>
        /// and only there — i.e. by a peer applying the authority's answer, on the one
        /// carrier team already travels on (<c>HealthState.Team</c>, baseline component 3).
        /// Zero protocol atoms: the byte was on the wire and nobody was listening to it.</para>
        ///
        /// <para>The argument (the new team) is deliberately ignored:
        /// <see cref="PowerNetwork.Refile"/> reads <see cref="Team"/>, which forwards to the
        /// same <c>Health</c> field the event announces. Taking the value here instead would
        /// create a second opinion about where this generator belongs, and the two would
        /// disagree the first time a handler ran out of order.</para>
        /// </summary>
        void OnTeamChanged(Team team) => PowerNetwork.Refile(this);

        void OnDied(Health health, DamageInfo info)
        {
            PowerNetwork.RaiseChanged(Team);
            GameEvents.Notify(TeamUtil.DisplayName(Team) + " POWER DOWN — RELAY BLOCKED");
        }

        void OnRevived(Health health)
        {
            PowerNetwork.RaiseChanged(Team);
            GameEvents.Notify(TeamUtil.DisplayName(Team) + " POWER RESTORED — RELAY ONLINE");
        }
    }
}
