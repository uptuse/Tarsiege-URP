using UnityEngine;

namespace Tarsiege
{
    /// <summary>Marker for player spawn locations (placed by SceneForge).</summary>
    public class SpawnPoint : MonoBehaviour
    {
        public Team team = Team.Alpha;

        /// <summary>
        /// Stable authored identity, unique within a team. Selection order is derived
        /// from this rather than from scene order or instance id, because
        /// docs/MULTIPLAYER_DESIGN.md §C6 requires a canonical ordering and §C8 requires
        /// identity that is never a path, a name, or an incidental Unity handle. Two
        /// processes loading the same scene must agree on which marker is "first".
        ///
        /// Zero means unassigned, which is what markers authored before this field
        /// existed carry; <see cref="SpawnAllocator"/> falls back to quantized position
        /// for those, so an un-migrated scene still orders deterministically.
        /// </summary>
        public int ordinal;

        void OnEnable() => RegistryOf<SpawnPoint>.Register(this);

        void OnDisable() => RegistryOf<SpawnPoint>.Unregister(this);

        /// <summary>
        /// Where a body actually stands. The player capsule has its origin at the feet
        /// (<c>center = (0, 1, 0)</c>, <c>height = 2</c>), so the lift here is clearance
        /// off the authored ground plane, not a half-height correction.
        /// </summary>
        public Vector3 StandPosition => transform.position + Vector3.up * SpawnAllocator.GroundLift;

        /// <summary>Yaw only — a spawn marker's pitch and roll are authoring noise.</summary>
        public Quaternion StandRotation => Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
    }
}
