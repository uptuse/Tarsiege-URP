using UnityEngine;
using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// A team's flag plinth: home for its own flag, and the place its members bring a
    /// stolen enemy flag to score.
    ///
    /// Like <see cref="CarryableFlag"/> this polls rather than using triggers, and it
    /// decides nothing — it asks MatchDirector, which owns the rules and the authority
    /// check. There are two stands in a match, so the poll cost is nil.
    /// </summary>
    public class FlagStand : MonoBehaviour
    {
        /// <summary>
        /// §C6 <b>SimConfig</b> — authored map content, and the honest answer to "does a
        /// stand ever change hands?" is NO.
        ///
        /// <para>The only writer in the tree is <c>SceneForge</c>, at forge time
        /// (SceneForge.cs, the two-stand build): one stand per team, placed at that team's
        /// base, for the life of the map. Nothing in Runtime or Networking writes it, and
        /// <see cref="For"/> — the lookup every consumer uses, HUD, bots, the world-bounds
        /// sentinel and the demo director — treats it as a stable key. A CTF plinth that
        /// changed hands mid-match would be a different game mode (base capture), not a
        /// state transition of this one, and it would arrive with its own rules and its own
        /// authority path rather than by mutating this field.</para>
        ///
        /// <para><b>Which is why no TeamChanged listener is wired here, and that is a
        /// decision rather than an omission.</b> The wave-1 fan-out
        /// (<c>Health.TeamChanged</c> → <c>PlayerAvatar.SetTeam</c>) carries the AVATAR's
        /// replicated team to the four SimConfig copies that live on an avatar. A stand has
        /// no <c>Health</c>, is not an avatar, and receives nothing over the wire: both
        /// peers load the same forged scene, so both read the same authored value and there
        /// is nothing to disagree about. Subscribing to a replication event for a field no
        /// replication touches would be ceremony that a reader would then have to disprove.
        /// If a mode ever does flip a stand, it is SimState, it is captured, and it needs a
        /// protocol atom — none of which this classification is pretending to cover.</para>
        /// </summary>
        [SimField(SimFieldClass.SimConfig)]
        public Team team = Team.Alpha;

        [Tooltip("How close a carrier must get to score.")]
        [SimField(SimFieldClass.SimConfig)]
        public float captureRadius = 3.5f;

        [Tooltip("Where this team's own Key rests at its Relay. Falls back to this transform.")]
        public Transform flagAnchor;

        public Vector3 RestPosition =>
            flagAnchor != null ? flagAnchor.position : transform.position;

        void OnEnable() => RegistryOf<FlagStand>.Register(this);
        void OnDisable() => RegistryOf<FlagStand>.Unregister(this);

        void Update()
        {
            var director = MatchDirector.Instance;
            if (director == null || !MatchAuthority.IsAuthority) return;

            var flags = RegistryOf<CarryableFlag>.Items;
            float sqrRadius = captureRadius * captureRadius;

            for (int i = 0; i < flags.Count; i++)
            {
                var flag = flags[i];
                if (flag == null || flag.State != FlagCarryState.Carried) continue;

                // Only an enemy flag scores here, and only when carried by one of ours.
                if (!TeamUtil.IsHostile(team, flag.team)) continue;
                var carrier = flag.Carrier;
                if (carrier == null || carrier.team != team) continue;

                if ((carrier.transform.position - RestPosition).sqrMagnitude <= sqrRadius)
                {
                    director.RequestCapture(this, flag);
                    return;
                }
            }
        }

        /// <summary>Finds the stand belonging to a team, or null.</summary>
        public static FlagStand For(Team team)
        {
            var items = RegistryOf<FlagStand>.Items;
            for (int i = 0; i < items.Count; i++)
                if (items[i] != null && items[i].team == team) return items[i];
            return null;
        }
    }
}
