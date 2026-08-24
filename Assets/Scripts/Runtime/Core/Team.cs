using UnityEngine;

namespace Tarsiege
{
    public enum Team
    {
        Neutral = 0,
        Alpha = 1, // player faction
        Beta = 2   // hostile faction
    }

    public static class TeamUtil
    {
        public static bool IsHostile(Team a, Team b)
        {
            if (a == Team.Neutral || b == Team.Neutral) return false;
            return a != b;
        }

        public static Color AccentColor(Team t)
        {
            switch (t)
            {
                case Team.Alpha: return new Color32(0x25, 0xD9, 0x82, 0xFF); // Gale velocity green
                case Team.Beta: return new Color32(0xFF, 0x6B, 0x2C, 0xFF);  // Forge signal orange
                default: return new Color(0.7f, 0.7f, 0.7f);
            }
        }

        /// <summary>Player-facing faction name; serialized and network identifiers stay stable.</summary>
        public static string DisplayName(Team t)
        {
            switch (t)
            {
                case Team.Alpha: return "Gale";
                case Team.Beta: return "Forge";
                default: return "Neutral";
            }
        }

        /// <summary>
        /// Faction body paint. The robot pack's colour "variants" are not different
        /// materials in any meaningful sense — diffing M_Tactical_Blue against
        /// M_Tactical_Red shows they differ in exactly two values, _PaintColor and
        /// _EmissiveColor, and share every texture, keyword and float. So team colour
        /// is a runtime parameter, not an asset choice: bodies are built on the
        /// neutral M_&lt;Character&gt; material and painted from here through a
        /// MaterialPropertyBlock.
        ///
        /// That matters beyond tidiness — it means changing the faction palette never
        /// requires re-forging anything, works for teams that do not exist yet, and
        /// costs no extra material or draw call.
        /// </summary>
        public static Color BodyPaintColor(Team t)
        {
            switch (t)
            {
                case Team.Alpha: return new Color32(0x07, 0x3D, 0x2A, 0xFF); // deep pine
                case Team.Beta: return new Color32(0x51, 0x23, 0x14, 0xFF);  // burnt umber
                default: return new Color(0.690f, 0.690f, 0.690f);          // pack "BareMetal"
            }
        }

        /// <summary>Structured secondary armor panels for the two-tone robot shader.</summary>
        public static Color BodySecondaryPaintColor(Team t)
        {
            switch (t)
            {
                case Team.Alpha: return new Color32(0xE8, 0xEF, 0xE7, 0xFF); // mineral white
                case Team.Beta: return new Color32(0xFF, 0xF1, 0xD5, 0xFF);  // hot ivory
                default: return new Color(0.420f, 0.440f, 0.450f);
            }
        }

        /// <summary>Emissive trim, the second half of a faction's paint.</summary>
        public static Color BodyEmissiveColor(Team t)
        {
            switch (t)
            {
                case Team.Alpha: return new Color32(0x25, 0xD9, 0x82, 0xFF);
                case Team.Beta: return new Color32(0xFF, 0x6B, 0x2C, 0xFF);
                default: return Color.white;
            }
        }

        /// <summary>
        /// Robot-pack material-variant suffix, for the few places that still need an
        /// ASSET rather than a runtime paint — scene-placed props with no PlayerAvatar
        /// to drive them. Prefer BodyPaintColor for anything with a team component.
        /// </summary>
        public static string BodyColorName(Team t)
        {
            switch (t)
            {
                case Team.Alpha: return "Blue";
                case Team.Beta: return "Red";
                default: return "BareMetal";
            }
        }
    }
}
