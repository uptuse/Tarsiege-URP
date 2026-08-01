using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Static per-team power state. A team is powered while any of its registered
    /// generators is alive. Generators register/unregister themselves and call
    /// RaiseChanged on death/revive.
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
            Team team = generator.Team;
            if (Generators.TryGetValue(team, out var list) && list.Remove(generator))
                RaiseChanged(team);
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
