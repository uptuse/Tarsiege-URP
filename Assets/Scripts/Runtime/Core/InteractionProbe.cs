using UnityEngine;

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
    /// Raycasts from the view camera for IInteractable targets. Lives on the player avatar.
    /// </summary>
    public class InteractionProbe : MonoBehaviour
    {
        public float range = 3.5f;
        public Transform viewOrigin; // camera rig; set by PlayerAvatar

        public IInteractable Current { get; private set; }
        public string CurrentPrompt { get; private set; }

        void Update()
        {
            Current = null;
            CurrentPrompt = null;
            if (viewOrigin == null) return;

            if (Physics.Raycast(viewOrigin.position, viewOrigin.forward, out RaycastHit hit,
                    range, GameLayers.InteractMask | GameLayers.SolidMask,
                    QueryTriggerInteraction.Collide))
            {
                var interactable = hit.collider.GetComponentInParent<IInteractable>();
                if (interactable != null && interactable.CanInteract(gameObject))
                {
                    Current = interactable;
                    CurrentPrompt = interactable.Prompt;
                }
            }
        }

        public bool TryInteract()
        {
            if (Current == null) return false;
            Current.Interact(gameObject);
            return true;
        }
    }
}
