using System;
using System.Collections.Generic;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// C4 item 6: the deployable content catalog. A deployable's stable content ID is
    /// the ID of the thing that deploys it — a 1:1 mapping today (`deployPrefabName`
    /// per pack, per deployable weapon), already frozen by the pack and weapon tables,
    /// so no new registry rows are invented.
    /// Fail-closed: an unregistered deployable pack or a missing prefab throws rather
    /// than shipping a catalog with a hole the backend would later name at spawn time.
    ///
    /// <para>R12: a WEAPON-placed deployable is keyed by the weapon's PROTOCOL id
    /// (<see cref="WeaponTypeIds"/>, Mine = 4009), never its manifest id — the manifest
    /// numbering collides head-on with the pack band 2001–2011, and the protocol id is
    /// also exactly what <c>CanonicalManifestSource</c> already encodes as a deployable
    /// weapon's deployable link, so the catalog and the content hash agree by
    /// construction rather than by coincidence.</para>
    /// </summary>
    public static class PackDeployableCatalog
    {
        public static Dictionary<uint, GameObject> Build()
        {
            var catalog = new Dictionary<uint, GameObject>();
            AddPacks(catalog);
            AddDeployableWeapons(catalog);
            return catalog;
        }

        static void AddPacks(Dictionary<uint, GameObject> catalog)
        {
            PackDefinition[] definitions =
                Resources.LoadAll<PackDefinition>(TarsiegePaths.PackDir);
            for (int i = 0; i < definitions.Length; i++)
            {
                PackDefinition definition = definitions[i];
                if (definition == null ||
                    definition.kind != PackKind.Deployable ||
                    string.IsNullOrEmpty(definition.deployPrefabName))
                    continue;

                if (!PackTypeIds.TryFromLegacyPackId(
                        definition.packId, out StableContentId id))
                    throw new InvalidOperationException(
                        $"Deployable pack '{definition.name}' has no registered StableContentId.");

                GameObject prefab = Resources.Load<GameObject>(
                    TarsiegePaths.DeployablePrefabDir + definition.deployPrefabName);
                if (prefab == null)
                    throw new InvalidOperationException(
                        $"Deployable pack '{definition.name}' names a missing prefab " +
                        $"'{TarsiegePaths.DeployablePrefabDir}{definition.deployPrefabName}'.");

                if (catalog.ContainsKey(id.Value))
                    throw new InvalidOperationException(
                        $"Duplicate deployable content ID {id.Value}.");
                catalog.Add(id.Value, prefab);
            }
        }

        static void AddDeployableWeapons(Dictionary<uint, GameObject> catalog)
        {
            WeaponDefinition[] definitions =
                Resources.LoadAll<WeaponDefinition>(TarsiegePaths.WeaponDir);
            for (int i = 0; i < definitions.Length; i++)
            {
                if (!(definitions[i] is DeployableWeaponDef definition) ||
                    string.IsNullOrEmpty(definition.deployPrefabName))
                    continue;

                if (!WeaponTypeIds.TryFromLegacyWeaponId(
                        definition.weaponId, out StableContentId id))
                    throw new InvalidOperationException(
                        $"Deployable weapon '{definition.name}' has no registered protocol id.");

                GameObject prefab = Resources.Load<GameObject>(
                    TarsiegePaths.DeployablePrefabDir + definition.deployPrefabName);
                if (prefab == null)
                    throw new InvalidOperationException(
                        $"Deployable weapon '{definition.name}' names a missing prefab " +
                        $"'{TarsiegePaths.DeployablePrefabDir}{definition.deployPrefabName}'.");

                if (catalog.ContainsKey(id.Value))
                    throw new InvalidOperationException(
                        $"Duplicate deployable content ID {id.Value}.");
                catalog.Add(id.Value, prefab);
            }
        }
    }
}
