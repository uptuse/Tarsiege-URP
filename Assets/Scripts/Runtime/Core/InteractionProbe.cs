using UnityEngine;

using Tarsiege.Simulation;
namespace Tarsiege
{
    public interface IInteractable
    {
        /// <summary>Short HUD prompt, e.g. "Enter Shrike".</summary>
        string Prompt { get; }
        bool CanInteract(GameObject interactor);
        void Interact(GameObject interactor);
    }

    /// <summary>
    /// Probes from the view camera for IInteractable targets. Lives on the player avatar.
    /// A thin spherecast (rather than a hairline ray) tolerates vehicle hulls whose
    /// visuals are much larger than their colliders. Vehicle hull hits resolve to the
    /// nearest enterable seat (playtest F0024: the hull collider occluded child seats
    /// and boarding needed a direct Interact call).
    /// </summary>
    public class InteractionProbe : MonoBehaviour
    {        [SimField(SimFieldClass.SimConfig)] public float range = 3.5f;
        [Tooltip("Probe thickness: aim tolerance for small colliders on big visuals.")]
        [SimField(SimFieldClass.SimConfig)] public float probeRadius = 0.35f;
        [SimField(SimFieldClass.SimConfig)] public Transform viewOrigin; // camera rig; set by PlayerAvatar

        public IInteractable Current { get; private set; }
        public string CurrentPrompt { get; private set; }

        void Update()
        {
            Current = null;
            CurrentPrompt = null;
            if (viewOrigin == null) return;

            int mask = GameLayers.InteractMask | GameLayers.SolidMask;
            if (!Physics.SphereCast(viewOrigin.position, Mathf.Max(probeRadius, 0.01f),
                    viewOrigin.forward, out RaycastHit hit, range, mask,
                    QueryTriggerInteraction.Collide))
                return;

            var interactable = hit.collider.GetComponentInParent<IInteractable>();
            if (interactable == null || !interactable.CanInteract(gameObject))
                interactable = NearestEnterableSeat(hit.collider);

            if (interactable != null && interactable.CanInteract(gameObject))
            {
                Current = interactable;
                CurrentPrompt = interactable.Prompt;
            }
        }

        /// <summary>
        /// Looking at any part of a vehicle surfaces its nearest enterable seat, even when
        /// the hit collider's own parent chain has no usable IInteractable (e.g. the pilot
        /// seat is occupied but a passenger seat is free, or the seat lives on a child).
        /// </summary>
        IInteractable NearestEnterableSeat(Collider hitCollider)
        {
            var vehicle = hitCollider.GetComponentInParent<VehicleRoot>();
            if (vehicle == null) return null;

            VehicleSeat best = null;
            float bestSqr = float.MaxValue;
            foreach (var seat in vehicle.GetComponentsInChildren<VehicleSeat>())
            {
                if (seat == null || !seat.CanInteract(gameObject)) continue;
                Vector3 seatPos = seat.seatAnchor != null
                    ? seat.seatAnchor.position
                    : seat.transform.position;
                float sqr = (seatPos - transform.position).sqrMagnitude;
                if (sqr < bestSqr) { bestSqr = sqr; best = seat; }
            }
            return best;
        }

        public bool TryInteract()
        {
            if (Current == null) return false;
            Current.Interact(gameObject);
            return true;
        }
    }
}
