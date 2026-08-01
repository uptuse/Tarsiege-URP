using UnityEngine;

namespace Tarsiege
{
    public enum PingKind
    {
        Location,
        Enemy
    }

    /// <summary>
    /// A live ping in the world, consumed by HUD compass/minimap/world labels via
    /// RegistryOf&lt;PingMarker&gt;. Lifetime and follow are ticked by PingSystem
    /// (deterministic + EditMode-testable); Expired markers are destroyed by it.
    /// </summary>
    public class PingMarker : MonoBehaviour
    {
        public PingKind kind = PingKind.Location;
        public string label = "PING";
        [Tooltip("Enemy pings track this transform while it lives.")]
        public Transform follow;
        public float duration = 8f;

        /// <summary>HudScreen compass-pip handle owned by PingSystem (-1 = none).</summary>
        [HideInInspector] public int hudPipHandle = -1;

        public float Age { get; private set; }
        public float Remaining => Mathf.Max(0f, duration - Age);
        public bool Expired => Age >= duration;

        public Color Color => kind == PingKind.Enemy
            ? new Color(1f, 0.25f, 0.25f)
            : new Color(1f, 0.89f, 0.29f);

        void OnEnable() => RegistryOf<PingMarker>.Register(this);
        void OnDisable() => RegistryOf<PingMarker>.Unregister(this);

        /// <summary>Advances lifetime + follow; called by PingSystem (or tests).</summary>
        public void Tick(float dt)
        {
            Age += dt;
            if (follow != null)
                transform.position = follow.position;
        }
    }
}
