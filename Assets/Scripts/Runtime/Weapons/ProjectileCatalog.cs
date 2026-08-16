using System;
using System.Collections.Generic;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// C5 milestone 5: the projectile content catalog, the exact shape
    /// <see cref="PackDeployableCatalog"/> already is for deployables.
    ///
    /// <para><b>A projectile's stable content id is the FIRING WEAPON's protocol id</b>
    /// (<see cref="WeaponTypeIds"/>) — the R12 rule the deployable half already follows for
    /// weapon-placed content, applied one weapon class over. It is a 1:1 mapping
    /// (`projectilePrefabName` per projectile weapon), already frozen by the weapon table,
    /// so no new registry rows are invented and no id is allocated. It is also exactly what
    /// <see cref="ProjectileState.WeaponContentId"/> carries, so the state, the lifecycle
    /// request and the content hash all name the projectile by the same number rather than
    /// by three that have to be kept in step.</para>
    ///
    /// <para>Fail-closed: an unregistered projectile weapon or a missing prefab throws here,
    /// at composition, rather than shipping a catalog with a hole the backend would name at
    /// spawn time as <c>lifecycle.unknown_content</c> — mid-match, with a rocket missing.</para>
    ///
    /// <para>HOMING weapons are deliberately EXCLUDED. <c>HomingMissile</c> is F7 and is not
    /// migrated this wave; cataloguing its prefab would advertise a bound spawn path that
    /// nothing drives. Excluded by the same predicate that selects the migrated path, so the
    /// two cannot disagree.</para>
    /// </summary>
    public static class ProjectileCatalog
    {
        /// <summary>
        /// True when this weapon's projectiles are the C5 milestone-5 deterministic kind.
        /// The ONE predicate; the catalog and the fire path both ask it.
        /// </summary>
        public static bool IsMigrated(ProjectileWeaponDef def) =>
            def != null && !def.homing && !string.IsNullOrEmpty(def.projectilePrefabName);

        /// <summary>
        /// Merges every migrated projectile weapon's prefab into <paramref name="catalog"/>,
        /// keyed by the weapon's protocol id. Returns how many were added.
        ///
        /// <para><b>TWO directories, and the second one was the gap.</b>
        /// <c>Data/Weapons/</c> holds what a player carries; <c>Data/Turrets/</c> holds the
        /// barrel definitions AND the projectile-weapon assets those barrels fire
        /// (TurretAAShot 4018, TurretMissile 4019, TurretMortarShot 4020, TurretPlasmaShot
        /// 4021, ClampShot 4003 — all already in <see cref="WeaponTypeIds"/>, none of them
        /// in the catalog). Scanning only the first directory was invisible for as long as
        /// turrets took the legacy pooled path, and becomes a mid-match
        /// <c>lifecycle.unknown_content</c> the moment a turret asks the backend to spawn
        /// one — which is exactly what <c>BaseTurret.TryFireBound</c> now does. Both
        /// directories, one merge, one duplicate guard.</para>
        /// </summary>
        public static int AddTo(Dictionary<uint, GameObject> catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            return AddFrom(catalog, TarsiegePaths.WeaponDir) +
                   AddFrom(catalog, TarsiegePaths.TurretDir);
        }

        static int AddFrom(Dictionary<uint, GameObject> catalog, string resourceDir)
        {
            WeaponDefinition[] definitions =
                Resources.LoadAll<WeaponDefinition>(resourceDir);
            int added = 0;
            for (int i = 0; i < definitions.Length; i++)
            {
                if (!(definitions[i] is ProjectileWeaponDef definition) ||
                    !IsMigrated(definition))
                    continue;

                if (!WeaponTypeIds.TryFromLegacyWeaponId(
                        definition.weaponId, out StableContentId id))
                    throw new InvalidOperationException(
                        $"Projectile weapon '{definition.name}' has no registered protocol id.");

                GameObject prefab = Resources.Load<GameObject>(
                    TarsiegePaths.ProjectilePrefabDir + definition.projectilePrefabName);
                if (prefab == null)
                    throw new InvalidOperationException(
                        $"Projectile weapon '{definition.name}' names a missing prefab " +
                        $"'{TarsiegePaths.ProjectilePrefabDir}{definition.projectilePrefabName}'.");

                if (catalog.ContainsKey(id.Value))
                    throw new InvalidOperationException(
                        $"Duplicate projectile content ID {id.Value}.");
                catalog.Add(id.Value, prefab);
                added++;
            }
            return added;
        }
    }
}
