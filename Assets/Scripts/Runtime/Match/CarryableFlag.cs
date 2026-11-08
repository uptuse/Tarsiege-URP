using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// A team's flag: the thing the other side steals.
    ///
    /// Proximity-polled rather than trigger-based. CTF pickup is a touch, not a
    /// look-and-press, so <see cref="IInteractable"/> is wrong; and a poll over the
    /// handful of registered infantry avoids depending on the layer collision matrix
    /// and on CharacterController trigger quirks for the single most important
    /// interaction in the mode. There are two flags in a match — the cost is nil.
    ///
    /// This component holds no rules. Every state change is requested from
    /// MatchDirector, which is the only thing allowed to decide, and which only
    /// decides when it holds authority.
    /// </summary>
    public class CarryableFlag : MonoBehaviour
    {
        [Tooltip("Which team this Key belongs to — i.e. whose Relay loses it when it is taken.")]
        public Team team = Team.Beta;

        [Tooltip("Touch distance for pickup and for a friendly return.")]
        public float pickupRadius = 2.5f;

        [Tooltip("Seconds a dropped Key lies in the field before returning to its Relay.")]
        public float returnDelay = 30f;

        [Tooltip("Carry position in the carrier's local space.")]
        public Vector3 carryOffset = new Vector3(0.35f, 1.15f, -0.45f);

        /// <summary>
        /// Raised each poll in which a hostile stood in pickup reach but the pickup
        /// was refused (F0029: touching a locked flag previously did nothing at
        /// all). Presentation (FlagLockStatus) subscribes and decides whether and
        /// how to tell the player; this file stays clock- and GameEvents-free so
        /// §C9 keeps holding for the Match lane. Fires only on the authority path,
        /// like every other flag decision here.
        /// </summary>
        public event System.Action<TargetableEntity> PickupRefused;

        public FlagCarryState State { get; private set; } = FlagCarryState.AtStand;
        public TargetableEntity Carrier { get; private set; }

        /// <summary>Seconds until a dropped flag returns itself; 0 when not dropped.</summary>
        public float ReturnCountdown { get; private set; }

        public Vector3 HomePosition { get; private set; }
        public Quaternion HomeRotation { get; private set; }

        void Awake()
        {
            HomePosition = transform.position;
            HomeRotation = transform.rotation;
        }

        void OnEnable() => RegistryOf<CarryableFlag>.Register(this);
        void OnDisable() => RegistryOf<CarryableFlag>.Unregister(this);

        /// <summary>Finds the flag belonging to a team, or null.</summary>
        public static CarryableFlag For(Team team)
        {
            var items = RegistryOf<CarryableFlag>.Items;
            for (int i = 0; i < items.Count; i++)
                if (items[i] != null && items[i].team == team) return items[i];
            return null;
        }

        /// <summary>Re-reads the current transform as home. Used by the forge after placement.</summary>
        public void MarkHomeHere()
        {
            HomePosition = transform.position;
            HomeRotation = transform.rotation;
        }

        void Update()
        {
            // Presentation runs everywhere: a remote client still has to see the flag
            // travel with whoever is carrying it.
            if (State == FlagCarryState.Carried && Carrier != null)
                transform.SetPositionAndRotation(
                    Carrier.transform.TransformPoint(carryOffset),
                    Carrier.transform.rotation);

            var director = MatchDirector.Instance;
            if (director == null || !MatchAuthority.IsAuthority) return;

            switch (State)
            {
                case FlagCarryState.Carried:
                    // A carrier that died, despawned or was disabled drops it where it fell.
                    if (Carrier == null || !Carrier.IsAlive)
                        director.RequestDrop(this);
                    break;

                case FlagCarryState.Dropped:
                    ReturnCountdown -= Time.deltaTime;
                    if (ReturnCountdown <= 0f) director.RequestReturn(this, null);
                    else ScanForActors(director);
                    break;

                default:
                    ScanForActors(director);
                    break;
            }
        }

        /// <summary>
        /// Hostile infantry in reach takes the flag; friendly infantry in reach returns
        /// a dropped one, which is the standard CTF recovery and costs nothing to
        /// support one-way.
        /// </summary>
        void ScanForActors(MatchDirector director)
        {
            var items = RegistryOf<TargetableEntity>.Items;
            float sqrRadius = pickupRadius * pickupRadius;

            for (int i = 0; i < items.Count; i++)
            {
                var actor = items[i];
                if (actor == null || actor.kind != TargetKind.Infantry || !actor.IsAlive) continue;
                if ((actor.transform.position - transform.position).sqrMagnitude > sqrRadius) continue;

                if (TeamUtil.IsHostile(team, actor.team))
                {
                    if (director.RequestPickup(this, actor)) return;
                    PickupRefused?.Invoke(actor);
                }
                else if (State == FlagCarryState.Dropped && actor.team == team)
                {
                    if (director.RequestReturn(this, actor)) return;
                }
            }
        }

        // ------------------------------------------------------------ director-driven

        /// <summary>Applied by MatchDirector only. Do not call from gameplay code.</summary>
        internal void ApplyCarried(TargetableEntity carrier)
        {
            State = FlagCarryState.Carried;
            Carrier = carrier;
            ReturnCountdown = 0f;
        }

        internal void ApplyDropped()
        {
            // Drop where the carrier stood, not where the flag was being rendered.
            if (Carrier != null) transform.position = Carrier.transform.position + Vector3.up * 0.5f;
            transform.rotation = HomeRotation;
            State = FlagCarryState.Dropped;
            Carrier = null;
            ReturnCountdown = returnDelay;
        }

        internal void ApplyHome()
        {
            transform.SetPositionAndRotation(HomePosition, HomeRotation);
            State = FlagCarryState.AtStand;
            Carrier = null;
            ReturnCountdown = 0f;
        }
    }
}
