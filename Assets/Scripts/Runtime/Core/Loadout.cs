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
        public List<string> weapons = new List<string> { "Spinfusor", "Chaingun", "SpinfusorBE", "RepairTool" };
        public string pack = "EnergyPack";
        public int grenades = 4;
        public int mines = 3;

        public Loadout Clone()
        {
            return new Loadout
            {
                armor = armor,
                weapons = new List<string>(weapons),
                pack = pack,
                grenades = grenades,
                mines = mines
            };
        }
    }
}
