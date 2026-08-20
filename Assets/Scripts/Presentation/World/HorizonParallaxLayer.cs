using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Retains a small, bounded share of camera translation on one mountain band while its
    /// parent horizon anchor follows the camera. Nearer bands use a larger strength, giving
    /// the layered backdrop real parallax without allowing scenery to enter the play space.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HorizonParallaxLayer : MonoBehaviour
    {
        [Range(0f, 0.2f)]
        [Tooltip("Share of camera XZ travel retained as inverse local movement. Nearer bands should use larger values.")]
        public float strength = 0.05f;

        Transform _view;
        Vector3 _lastViewPosition;

        // Spawn, respawn and spectator cuts should recenter the matte rather than sliding
        // it hundreds of metres. Normal skiing/jetting cannot cross this in one frame.
        const float TeleportThreshold = 250f;

        void OnEnable()
        {
            _view = null;
        }

        void LateUpdate()
        {
            if (_view == null)
            {
                if (!ResolveView()) return;
                _lastViewPosition = _view.position;
                return;
            }

            Vector3 travel = _view.position - _lastViewPosition;
            _lastViewPosition = _view.position;
            travel.y = 0f;
            if (travel.sqrMagnitude > TeleportThreshold * TeleportThreshold) return;

            transform.localPosition -= travel * strength;
        }

        bool ResolveView()
        {
            Camera cam = Camera.main;
            if (cam == null) return false;

            _view = cam.transform;
            return true;
        }
    }
}
