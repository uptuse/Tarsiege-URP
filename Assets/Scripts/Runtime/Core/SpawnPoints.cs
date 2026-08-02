using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Shared spawn-point picker.
    ///
    /// Extracted from RespawnManager so the networked path can use the same placement.
    /// That matters more than it looks: with an owner-authoritative NetworkTransform a
    /// server-side teleport does not replicate, so the OWNER has to place itself — and if
    /// it used different logic from the offline path the two would drift apart silently.
    ///
    /// The selection rules now live in <see cref="SpawnAllocator"/>. This stays as the
    /// call-compatible façade so the offline and networked paths keep sharing one
    /// implementation, which is the whole reason the type was extracted.
    /// </summary>
    public static class SpawnPoints
    {
        /// <summary>
        /// Pick a spawn point for <paramref name="team"/>. Returns false (with
        /// <see cref="SpawnAllocator.FallbackPosition"/>) when the team has no markers —
        /// the case in unit tests and in a bare scene.
        ///
        /// Callers that want to know *how good* the placement was, or that need to supply
        /// their own clock, should use <see cref="SpawnAllocator.TryAllocate"/> directly.
        /// This overload reads <c>Time.time</c> on their behalf, which is why it is a
        /// composition-layer convenience and not the allocator's own API (§C4).
        /// </summary>
        public static bool TryPick(Team team, out Vector3 position, out Quaternion rotation)
        {
            bool found = SpawnAllocator.TryAllocate(team, Time.time, out SpawnPlacement placement);
            position = placement.Position;
            rotation = placement.Rotation;
            return found;
        }
    }
}
