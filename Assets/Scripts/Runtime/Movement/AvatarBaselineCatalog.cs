using System;
using System.Collections.Generic;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Resolves the configuration prefix of an authoritative avatar baseline without mutating
    /// the live avatar. Names remain a Resources-only migration bridge and never cross the wire.
    /// </summary>
    public static class AvatarBaselineCatalog
    {
        public static bool TryBuildLoadout(
            uint armourManifestContentId,
            IReadOnlyList<uint> weaponContentIds,
            Loadout current,
            ulong expectedLoadoutFingerprint,
            out Loadout loadout,
            out string rejection)
        {
            loadout = null;
            rejection = null;
            if (weaponContentIds == null || weaponContentIds.Count > 4)
                return Reject("baseline.weapon_count", out rejection);

            if (!TryResolveArmour(
                    armourManifestContentId, out string armourName, out ArmorDefinition armour))
                return Reject("baseline.armour_content", out rejection);
            if (weaponContentIds.Count > armour.weaponSlots)
                return Reject("baseline.weapon_slots", out rejection);

            var weaponNames = new List<string>(weaponContentIds.Count);
            var ids = new uint[weaponContentIds.Count];
            for (int i = 0; i < weaponContentIds.Count; i++)
            {
                uint raw = weaponContentIds[i];
                if (raw == 0U ||
                    !TryResolveWeapon(raw, out WeaponDefinition weapon) ||
                    !armour.AllowsWeapon(weapon.name))
                    return Reject("baseline.weapon_content", out rejection);
                ids[i] = raw;
                weaponNames.Add(weapon.name);
            }

            if (WeaponControllerState.ComputeLoadoutFingerprint(ids) !=
                expectedLoadoutFingerprint)
                return Reject("baseline.loadout_fingerprint", out rejection);

            Loadout preserved = current ?? new Loadout();
            loadout = new Loadout
            {
                armor = armourName,
                weapons = weaponNames,
                pack = preserved.pack,
                grenades = preserved.grenades,
                mines = preserved.mines,
                spinfusorChassis = preserved.spinfusorChassis,
                spinfusorColorway = preserved.spinfusorColorway
            };
            return true;
        }

        static bool TryResolveArmour(
            uint manifestContentId,
            out string armourName,
            out ArmorDefinition armour)
        {
            armourName = null;
            armour = null;
            foreach (KeyValuePair<string, uint> pair in ContentManifestIds.Armor)
            {
                if (pair.Value != manifestContentId) continue;
                armourName = pair.Key;
                armour = Resources.Load<ArmorDefinition>(
                    TarsiegePaths.ArmorDir + pair.Key);
                return armour != null;
            }
            return false;
        }

        static bool TryResolveWeapon(uint rawId, out WeaponDefinition definition)
        {
            definition = null;
            WeaponDefinition[] candidates =
                Resources.LoadAll<WeaponDefinition>(TarsiegePaths.WeaponDir);
            for (int i = 0; i < candidates.Length; i++)
            {
                WeaponDefinition candidate = candidates[i];
                if (candidate == null ||
                    !WeaponTypeIds.TryFromLegacyWeaponId(
                        candidate.weaponId, out StableContentId stable) ||
                    stable.Value != rawId)
                    continue;
                if (definition != null) return false;
                definition = candidate;
            }
            return definition != null;
        }

        static bool Reject(string code, out string rejection)
        {
            rejection = code;
            return false;
        }
    }
}
