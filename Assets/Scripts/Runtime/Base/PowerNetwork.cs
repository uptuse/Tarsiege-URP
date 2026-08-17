using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Static per-team power state. A team is powered while any of its registered
    /// generators is alive. Generators register/unregister themselves and call
    /// RaiseChanged on death/revive.
    ///
    /// <para><b>THE FILING IS THE STATE, and every lookup asks the filing rather than the
    /// generator.</b> <see cref="Register"/> files a generator under the team it had at
    /// the time; <c>Generator.Team</c> forwards to <c>Health.team</c>, which is a
    /// <c>SimState</c> byte the authority may rewrite mid-match (a rebalance, a team
    /// switch, or the replicated restore on any peer). <see cref="Unregister"/> used to
    /// re-read <c>generator.Team</c> and remove from THAT list, so a generator whose team
    /// had moved since it registered was removed from a list it was never in: the
    /// <c>List.Remove</c> returned false, no recompute was broadcast, and the object sat
    /// in its old team's list for the rest of the process — powering the base it had left
    /// even after its GameObject was gone. Looking up where a generator is ACTUALLY filed
    /// makes that unreachable whether or not anyone noticed the change.</para>
    /// </summary>
    public static class PowerNetwork
    {
        static readonly Dictionary<Team, List<Generator>> Generators =
            new Dictionary<Team, List<Generator>>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Generators.Clear();

        public static void Register(Generator generator)
        {
            if (generator == null) return;
            Team team = generator.Team;
            if (!Generators.TryGetValue(team, out var list))
            {
                list = new List<Generator>(4);
                Generators[team] = list;
            }
            if (!list.Contains(generator)) list.Add(generator);
            RaiseChanged(team);
        }

        public static void Unregister(Generator generator)
        {
            if (generator == null) return;
            // THE FILED TEAM, not the live one. See the type doc: these two disagree
            // exactly when a team change happened between register and unregister, which
            // is the one case the old code silently failed to handle.
            if (!TryGetFiledTeam(generator, out Team filed)) return;
            if (Generators[filed].Remove(generator)) RaiseChanged(filed);
        }

        /// <summary>
        /// Moves a generator to the team it now belongs to, and recomputes BOTH sides.
        ///
        /// <para>Called by <c>Generator</c> from <c>Health.TeamChanged</c> — the wave-1
        /// event, raised by <c>Health.RestoreSimulationState</c> when the authority's value
        /// arrives. Re-filing at the moment of the change rather than at disable is what
        /// makes the two bases agree promptly: the old base has to go dark on the frame it
        /// loses its last generator, not whenever that generator's GameObject happens to be
        /// destroyed.</para>
        ///
        /// <para>Idempotent, and silent when nothing moved: a restore that repeats the
        /// current team must not broadcast a power change that did not happen — force
        /// fields, turrets and the HUD all react to the broadcast rather than polling, and
        /// a spurious one flickers every one of them.</para>
        ///
        /// <para>Registers an unfiled generator rather than refusing it, so this is also
        /// the safe call for a generator whose <c>OnEnable</c> has not run.</para>
        /// </summary>
        public static void Refile(Generator generator)
        {
            if (generator == null) return;
            Team live = generator.Team;

            if (!TryGetFiledTeam(generator, out Team filed))
            {
                Register(generator);
                return;
            }
            if (filed == live) return;

            Generators[filed].Remove(generator);

            if (!Generators.TryGetValue(live, out var target))
            {
                target = new List<Generator>(4);
                Generators[live] = target;
            }
            if (!target.Contains(generator)) target.Add(generator);

            // Both, and in this order: the base that lost it first, so a listener that
            // watches one team never sees the world briefly powered on neither side and
            // never sees it powered on both.
            RaiseChanged(filed);
            RaiseChanged(live);
        }

        /// <summary>
        /// Where this generator is currently filed, or false when it is filed nowhere.
        /// A read-only walk: nothing here may mutate <see cref="Generators"/>, because the
        /// callers above remove by key immediately afterwards.
        /// </summary>
        static bool TryGetFiledTeam(Generator generator, out Team team)
        {
            foreach (KeyValuePair<Team, List<Generator>> entry in Generators)
            {
                if (!entry.Value.Contains(generator)) continue;
                team = entry.Key;
                return true;
            }
            team = Team.Neutral;
            return false;
        }

        /// <summary>True while any registered generator of this team is alive.</summary>
        public static bool IsPowered(Team team)
        {
            if (!Generators.TryGetValue(team, out var list)) return false;
            for (int i = 0; i < list.Count; i++)
            {
                var g = list[i];
                if (g != null && g.IsOnline) return true;
            }
            return false;
        }

        /// <summary>Recompute and broadcast the team's powered state.</summary>
        public static void RaiseChanged(Team team)
        {
            GameEvents.RaisePowerChanged(team, IsPowered(team));
        }
    }
}
