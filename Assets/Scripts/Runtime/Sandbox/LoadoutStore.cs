using System;
using System.IO;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>JSON persistence for the player's loadout (survives respawns + sessions).</summary>
    public static class LoadoutStore
    {
        static string FilePath => Path.Combine(Application.persistentDataPath, "loadout.json");

        public static void Save(Loadout loadout)
        {
            if (loadout == null) return;
            try
            {
                File.WriteAllText(FilePath, JsonUtility.ToJson(loadout, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[LoadoutStore] Save failed: " + e.Message);
            }
        }

        /// <summary>
        /// Swap retired weapons for their replacements in a loadout read off disk, and
        /// re-save when anything changed so the migration happens once rather than on
        /// every load. A save that ends up with no weapons at all falls back to defaults —
        /// spawning empty-handed is worse than losing a slot choice.
        /// </summary>
        static void Migrate(Loadout loadout)
        {
            bool changed = false;
            int chassis = SpinfusorCustomizationCatalog.ClampChassis(loadout.spinfusorChassis);
            int colorway = SpinfusorCustomizationCatalog.ClampColorway(loadout.spinfusorColorway);
            if (chassis != loadout.spinfusorChassis || colorway != loadout.spinfusorColorway)
            {
                loadout.spinfusorChassis = chassis;
                loadout.spinfusorColorway = colorway;
                changed = true;
            }
            for (int i = loadout.weapons.Count - 1; i >= 0; i--)
            {
                string name = loadout.weapons[i];
                if (name == null || !Loadout.Retired.TryGetValue(name, out string replacement))
                    continue;
                if (string.IsNullOrEmpty(replacement) || loadout.weapons.Contains(replacement))
                    loadout.weapons.RemoveAt(i);
                else
                    loadout.weapons[i] = replacement;
                changed = true;
                Debug.Log("[LoadoutStore] retired '" + name + "' -> '" + replacement + "'");
            }
            if (!changed) return;
            if (loadout.weapons.Count == 0)
                loadout.weapons = new Loadout().weapons;
            Save(loadout);
        }

        /// <summary>Returns the saved loadout, or defaults if missing/corrupt.</summary>
        public static Loadout Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var loadout = JsonUtility.FromJson<Loadout>(File.ReadAllText(FilePath));
                    if (loadout != null)
                    {
                        if (loadout.weapons == null)
                            loadout.weapons = new System.Collections.Generic.List<string>();
                        Migrate(loadout);
                        return loadout;
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[LoadoutStore] Load failed: " + e.Message);
            }
            return new Loadout();
        }
    }
}
