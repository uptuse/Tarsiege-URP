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
        /// Pick a spawn point for <paramref name="team"/>. Returns false when the team has
        /// no markers. Before returning, the composition layer raises the selected or fallback
        /// position above the active Terrain; the allocator itself stays deterministic and
        /// engine-query-free, while a stale marker or the legacy (0,2,0) fallback can no longer
        /// instantiate a live player hundreds of metres under a reforged map.
        ///
        /// Callers that want to know *how good* the placement was, or that need to supply
        /// their own clock, should use <see cref="SpawnAllocator.TryAllocate"/> directly.
        /// This overload reads <c>Time.time</c> on their behalf, which is why it is a
        /// composition-layer convenience and not the allocator's own API (§C4).
        /// </summary>
        public static bool TryPick(Team team, out Vector3 position, out Quaternion rotation)
        {
            bool found = SpawnAllocator.TryAllocate(team, Time.time, out SpawnPlacement placement);
            position = EnsureAboveActiveTerrain(placement.Position);
            rotation = placement.Rotation;
            return found;
        }

        static Vector3 EnsureAboveActiveTerrain(Vector3 position)
        {
            Terrain terrain = Terrain.activeTerrain;
            TerrainData data = terrain != null ? terrain.terrainData : null;
            if (data == null) return position;

            Vector3 local = position - terrain.transform.position;
            Vector3 size = data.size;
            if (local.x < 0f || local.z < 0f || local.x > size.x || local.z > size.z)
                return position;

            float surfaceY = terrain.SampleHeight(position) + terrain.transform.position.y;
            float minimumY = surfaceY + SpawnAllocator.GroundLift;
            if (position.y < minimumY) position.y = minimumY;
            return position;
        }
    }
}
