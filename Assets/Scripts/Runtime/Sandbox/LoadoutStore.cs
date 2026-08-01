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
