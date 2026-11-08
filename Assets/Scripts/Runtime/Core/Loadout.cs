using System;
using System.Collections.Generic;

namespace Tarsiege
{
    /// <summary>
    /// A player's equipment selection. Names are Resources asset names
    /// (e.g. "Light", "Spinfusor", "EnergyPack"). JSON-serialized by LoadoutStore.
    /// </summary>
    [Serializable]
    public class Loadout
    {
        public string armor = "Medium";
        public List<string> weapons = new List<string> { "Spinfusor", "Chaingun", "RepairTool" };

        /// <summary>
        /// Weapons withdrawn from play, mapped to what replaces them in a saved loadout.
        ///
        /// Retiring a weapon from the default list is not enough on its own: loadouts are
        /// JSON on disk and survive sessions, so anyone who ever equipped one keeps it
        /// forever and never sees the replacement. LoadoutStore.Load applies this on the
        /// way in. The simulation's StableContentId for a retired weapon is deliberately
        /// NOT reclaimed — ids are protocol, and reusing one would silently reinterpret
        /// old replays and mismatched clients.
        /// </summary>
        public static readonly Dictionary<string, string> Retired = new Dictionary<string, string>
        {
            { "SpinfusorBE", "Spinfusor" },
        };
        public string pack = "EnergyPack";
        public int grenades = 4;
        public int mines = 3;

        // Cosmetic-only Armory choices for the Disc Launcher. These are stable catalog
        // indices so old loadout JSON keeps working as new presentation data is added.
        public int spinfusorChassis;
        public int spinfusorColorway;

        public Loadout Clone()
        {
            return new Loadout
            {
                armor = armor,
                weapons = new List<string>(weapons),
                pack = pack,
                grenades = grenades,
                mines = mines,
                spinfusorChassis = spinfusorChassis,
                spinfusorColorway = spinfusorColorway
            };
        }
    }
}
