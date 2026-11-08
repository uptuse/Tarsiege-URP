using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Carves the terrain collar that seats the Citadel Gate into the wall NW of the
    /// Alpha yard — the "carved into the mountain" read the old Meshy massif got from
    /// its baked rock skirt, reproduced here with the heightmap instead: zero runtime
    /// cost, and the slope-driven splat paints the collar as cliff rock by itself.
    ///
    /// Owns the citadel's placement constants; SceneForge.BuildCitadelGate reads them
    /// so the carve and the building can never disagree about where the gate is.
    ///
    /// The patch is a pure function of (texel, constants) applied with max(), so
    /// re-running is a no-op — and TerrainForge.Run chains it before the surface
    /// pass, so a full terrain re-forge re-applies it with pristine splat.
    /// </summary>
    internal static class CitadelCarveForge
    {
        // Placement (probed 2026-08-26, scale-4 composition: face spans the wall,
        // ramp fan lands 20 m short of the flag stand).
        // 40 m deeper into the wall than the first probe: the scale-4 east ramp fan
        // otherwise overlaps Gale Hangar's vehicle-egress clearance box (smoke gate).
        // Deeper also reads MORE carved-in — facade flush with the cliff line.
        internal const float SiteX = 725f;
        internal const float SiteY = 315f;
        internal const float SiteZ = 698f;
        internal const float SiteYaw = 32f;    // entrance (local +Z) faces the flag stand
        internal const float SiteScale = 4f;

        // Mesh-local geometry of P_ObsidianCitadel_Final (world metres at scale 1):
        // bounds c=(3.7,-3.5,5.4) s=(125,74.8,123.8); front wall ~ local z +34.
        const float HalfWidth = 62.5f;
        const float BackDepth = 56.5f;    // local -z reach (rock/tower side)
        const float FrontWall = 34.1f;    // local +z of the portal wall

        // Collar shaping, world metres.
        const float ShoulderHeight = 0.42f;  // fraction of structure height the collar laps to
        const float CollarReach = 130f;      // how far the talus feathers outward
        // Approach corridors kept clear of collar (degrees off the portal axis): the
        // portal + centre ramp, and the two diagonal side ramps.
        const float PortalClearDeg = 18f;
        const float RampClearCenterDeg = 38f;
        const float RampClearHalfDeg = 12f;
        // The collar tapers from full shoulder height behind the citadel down to a low
        // corner talus beside the facade, so the front corner walls rise from rock
        // instead of grass without the ramps being swallowed.
        const float CornerTaperStartDeg = 42f;
        const float CornerTaperEndDeg = 115f;
        const float CornerShoulderY = 202f;   // talus top beside the facade (yard is 180)

        [MenuItem("Let Gravity Wait/Build/Forge Citadel Carve")]
        internal static void Run()
        {
            var td = AssetDatabase.LoadAssetAtPath<TerrainData>(
                "Assets/Settings/TarsiegeTerrain.asset");
            if (td == null)
            {
                Debug.LogWarning("[CitadelCarveForge] TarsiegeTerrain.asset missing — run ForgeTerrain first.");
                return;
            }
            Apply(td);
        }

        /// <summary>Height patch. Safe on a heights array mid-TerrainForge or on the live asset.</summary>
        internal static void Apply(TerrainData td)
        {
            int res = td.heightmapResolution;
            float size = td.size.x;
            float hRange = td.size.y;
            float texel = size / (res - 1);

            float yawRad = SiteYaw * Mathf.Deg2Rad;
            float cos = Mathf.Cos(yawRad), sin = Mathf.Sin(yawRad);

            // Structure metrics at scale.
            float hw = HalfWidth * SiteScale;
            float back = BackDepth * SiteScale;
            float front = FrontWall * SiteScale;
            float structBottom = SiteY - 40.9f * SiteScale;
            float shoulderY = structBottom + (74.8f * SiteScale) * ShoulderHeight;

            // Patch bbox in heightmap texels (oriented footprint + reach, axis-aligned hull).
            float span = Mathf.Max(hw, Mathf.Max(back, front)) + CollarReach + 8f;
            int x0 = Mathf.Clamp(Mathf.FloorToInt((SiteX - span) / texel), 0, res - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((SiteX + span) / texel), 0, res - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((SiteZ - span) / texel), 0, res - 1);
            int z1 = Mathf.Clamp(Mathf.CeilToInt((SiteZ + span) / texel), 0, res - 1);

            float[,] h = td.GetHeights(x0, z0, x1 - x0 + 1, z1 - z0 + 1);
            int raised = 0;
            for (int zi = 0; zi <= z1 - z0; zi++)
            for (int xi = 0; xi <= x1 - x0; xi++)
            {
                float wx = (x0 + xi) * texel;
                float wz = (z0 + zi) * texel;
                float dx = wx - SiteX, dz = wz - SiteZ;
                // world -> citadel-local (u lateral, v depth; +v = entrance side)
                float u = cos * dx - sin * dz;
                float v = sin * dx + cos * dz;

                // Keep the approach corridors untouched: portal + centre ramp, and the
                // two diagonal side ramps. Everything between them may collar.
                float ang = Mathf.Atan2(u, v) * Mathf.Rad2Deg; // 0 = straight out the portal
                float absAng = Mathf.Abs(ang);
                if (v > 0f && (absAng < PortalClearDeg ||
                    Mathf.Abs(absAng - RampClearCenterDeg) < RampClearHalfDeg)) continue;

                // Signed distance outside the oriented footprint rectangle.
                float du = Mathf.Abs(u) - hw;
                float dv = Mathf.Max(-v - back, v - front);
                float outside = Mathf.Max(du, dv);

                // Shoulder tapers by bearing: full height behind the citadel, low corner
                // talus beside the facade.
                float taper = Mathf.InverseLerp(CornerTaperStartDeg, CornerTaperEndDeg, absAng);
                float shoulderEff = Mathf.Lerp(CornerShoulderY, shoulderY,
                    taper * taper * (3f - 2f * taper));

                float target;
                if (outside <= 0f)
                {
                    // Inside the footprint (flanks/back): lap terrain up the walls so
                    // lower decks emerge from ground, not stand on it.
                    target = shoulderEff;
                }
                else if (outside < CollarReach)
                {
                    // Talus: cosine falloff from shoulder to existing grade.
                    float t = outside / CollarReach;
                    float fall = 0.5f + 0.5f * Mathf.Cos(t * Mathf.PI);
                    // Falling toward the local existing height keeps the collar seated
                    // on whatever the mountain already does there.
                    float existing = h[zi, xi] * hRange;
                    target = Mathf.Lerp(existing, shoulderEff, fall);
                }
                else continue;

                float norm = Mathf.Clamp01(target / hRange);
                if (norm > h[zi, xi])
                {
                    h[zi, xi] = norm;
                    raised++;
                }
            }

            td.SetHeights(x0, z0, h);  // also moves the TerrainCollider
            CitadelInteriorForge.CarveTerrainHoles(td);
            Forge.Ok($"CitadelCarve: collar applied, {raised} texels raised " +
                     $"(shoulder {shoulderY:F0} m tapering to {CornerShoulderY:F0} m at the facade, " +
                     $"reach {CollarReach:F0} m, corridors ±{PortalClearDeg:F0}°/{RampClearCenterDeg:F0}°±{RampClearHalfDeg:F0}°)");
        }
    }
}
