using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Shared world-extent queries for the out-of-bounds systems (playtest S1: no
    /// kill plane, no bounds — a Shrike flew past the terrain edge unbounded and a
    /// mid-air-exited pilot fell for ever). The playable footprint is the active
    /// terrain's rect; below <see cref="VoidFloorY"/> something has left the world.
    /// Consumers: OfflineBotDirector (avatar void rescue + out-of-bounds kill
    /// timer) and FlyerMotor (vehicle push-back).
    /// </summary>
    public static class WorldBounds
    {
        /// <summary>
        /// Below this an avatar/vehicle has fallen out of the world — the same
        /// y &lt; -40 convention the bot void rescue always used.
        /// </summary>
        public const float VoidFloorY = -40f;

        /// <summary>Grace band beyond the terrain rect before anything is out of bounds.</summary>
        public const float Margin = 64f;

        /// <summary>Terrain footprint on the XZ plane. False when no terrain is active.</summary>
        public static bool TryGetPlayableRect(out Rect rect)
        {
            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null || terrain.terrainData == null)
            {
                rect = default;
                return false;
            }
            Vector3 pos = terrain.GetPosition();
            Vector3 size = terrain.terrainData.size;
            rect = new Rect(pos.x, pos.z, size.x, size.z);
            return true;
        }

        /// <summary>
        /// Horizontal metres beyond the playable rect + <see cref="Margin"/>; 0 when
        /// inside or when no terrain exists to measure against. <paramref name="inward"/>
        /// is the horizontal unit direction back toward the rect (zero when inside).
        /// </summary>
        public static float Overshoot(Vector3 position, out Vector3 inward)
        {
            inward = Vector3.zero;
            if (!TryGetPlayableRect(out Rect rect)) return 0f;

            float dx = Mathf.Clamp(position.x, rect.xMin - Margin, rect.xMax + Margin) - position.x;
            float dz = Mathf.Clamp(position.z, rect.yMin - Margin, rect.yMax + Margin) - position.z;
            float over = Mathf.Sqrt(dx * dx + dz * dz);
            if (over > 0.001f) inward = new Vector3(dx, 0f, dz) / over;
            return over;
        }

        /// <summary>Overshoot without the direction, for pure inside/outside checks.</summary>
        public static float Overshoot(Vector3 position) => Overshoot(position, out _);
    }
}
