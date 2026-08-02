using System;
using System.Collections.Generic;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// C4 item 6: the deployable content catalog. A deployable's stable content ID is
    /// the ID of the pack that deploys it — a 1:1 mapping today (`deployPrefabName` per
    /// pack), already frozen by the pack table, so no new registry rows are invented.
    /// Fail-closed: an unregistered deployable pack or a missing prefab throws rather
    /// than shipping a catalog with a hole the backend would later name at spawn time.
    /// </summary>
    public static class PackDeployableCatalog
    {
        public static Dictionary<uint, GameObject> Build()
        {
            var catalog = new Dictionary<uint, GameObject>();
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

            return catalog;
        }
    }
}
