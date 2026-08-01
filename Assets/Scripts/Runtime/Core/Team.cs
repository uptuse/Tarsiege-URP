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
                case Team.Alpha: return new Color(0.25f, 0.85f, 1f);   // cyan
                case Team.Beta: return new Color(1f, 0.62f, 0.12f);    // amber
                default: return new Color(0.7f, 0.7f, 0.7f);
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
                case Team.Alpha: return new Color(0.129f, 0.310f, 0.471f);  // faded navy
                case Team.Beta: return new Color(0.478f, 0.157f, 0.133f);   // oxidized red
                default: return new Color(0.690f, 0.690f, 0.690f);          // pack "BareMetal"
            }
        }

        /// <summary>Structured secondary armor panels for the two-tone robot shader.</summary>
        public static Color BodySecondaryPaintColor(Team t)
        {
            switch (t)
            {
                case Team.Alpha: return new Color(0.659f, 0.702f, 0.714f);  // cool off-white
                case Team.Beta: return new Color(0.200f, 0.125f, 0.169f);   // dark plum steel
                default: return new Color(0.420f, 0.440f, 0.450f);
            }
        }

        /// <summary>Emissive trim, the second half of a faction's paint.</summary>
        public static Color BodyEmissiveColor(Team t)
        {
            switch (t)
            {
                case Team.Alpha: return new Color(0f, 0.710f, 1f);
                case Team.Beta: return new Color(1f, 0.361f, 0f);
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
