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

        /// <summary>
        /// The energy-wall boundary: terrain rect deflated by this inset
        /// (x,z in [48, 4048] on the 4096 m map). The wall VISUAL and the
        /// push-back/return-timer enforcement both derive from this one
        /// constant so physics and picture can never disagree.
        /// </summary>
        public const float WallInset = 48f;

        /// <summary>Playable rect bounded by the energy wall.</summary>
        public static bool TryGetSoftWallRect(out Rect rect)
        {
            if (!TryGetPlayableRect(out rect)) return false;
            rect.xMin += WallInset; rect.xMax -= WallInset;
            rect.yMin += WallInset; rect.yMax -= WallInset;
            return true;
        }

        /// <summary>Metres beyond the energy wall (0 inside), with the inward
        /// push direction — the wall-aligned twin of <see cref="Overshoot"/>.</summary>
        public static float WallOvershoot(Vector3 position, out Vector3 inward)
        {
            inward = Vector3.zero;
            if (!TryGetSoftWallRect(out Rect rect)) return 0f;
            float dx = position.x < rect.xMin ? rect.xMin - position.x
                     : position.x > rect.xMax ? rect.xMax - position.x : 0f;
            float dz = position.z < rect.yMin ? rect.yMin - position.z
                     : position.z > rect.yMax ? rect.yMax - position.z : 0f;
            if (dx == 0f && dz == 0f) return 0f;
            inward = new Vector3(dx, 0f, dz).normalized;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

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
