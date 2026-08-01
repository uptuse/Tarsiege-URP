using UnityEngine;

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
        public Team team = Team.Alpha;

        [Tooltip("How close a carrier must get to score.")]
        public float captureRadius = 3.5f;

        [Tooltip("Where this team's own flag rests. Falls back to this transform.")]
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
