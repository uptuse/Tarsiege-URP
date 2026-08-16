using System;
using System.Collections.Generic;
using System.IO;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Stamps the §C11 entity policy onto every network-relevant prefab, reading the
    /// declaration straight out of <c>Tools/boundary/a2/network-prefabs.tsv</c>.
    ///
    /// This exists because the policy used to be a hand-attached component on prefabs
    /// that forges rebuild from scratch (F0053). Nothing generated it, so the first
    /// ForgePrefabs run since it was added silently dropped it and broke A2-003 — the
    /// exact "hand-edits on generated output are lost" failure this repository warns
    /// about, hiding on the one asset where losing it is worst.
    ///
    /// The ledger is the single source of truth in both directions now: A2-003 asserts
    /// the asset matches the row, and this forge makes the asset from the row. A new
    /// network prefab needs a ledger row and a re-forge — never a hand-edit — and the
    /// two can no longer disagree.
    ///
    /// Runs as a post-pass at the very end of PrefabForge.Run, after ShipVisualForge
    /// has cloned Vehicle_R35 / Vehicle_Sparrow off the Shrike.
    ///
    /// Because it runs last over exactly the ledgered set, it also carries the network
    /// IDENTITY backstop (NetworkIdentityForge): a §C11 policy row and a NetworkObject
    /// describe the same claim, and the vehicles shipped for weeks with the row and
    /// without the component, which NGO answers by dropping the prefab entirely.
    /// </summary>
    internal static class NetworkPolicyForge
    {
        internal const string LedgerPath = "Tools/boundary/a2/network-prefabs.tsv";

        struct Row
        {
            public string PrefabPath;
            public uint StableId;
            public string Authority, Simulation, Replication, Persistence,
                          Visibility, Lifecycle, Relevance;
        }

        internal static void Run()
        {
            string ledger = Path.Combine(
                Directory.GetParent(Application.dataPath).FullName, LedgerPath);
            if (!File.Exists(ledger))
            {
                // Degrade, never throw: a missing ledger must not take the batch down.
                Debug.LogWarning("[Forge] " + LedgerPath +
                                 " missing; entity policies not stamped.");
                return;
            }

            List<Row> rows;
            try
            {
                rows = ParseLedger(File.ReadAllLines(ledger));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] " + LedgerPath + " unreadable (" + e.Message +
                                 "); entity policies not stamped.");
                return;
            }

            int stamped = 0;
            foreach (Row row in rows)
            {
                if (Apply(row)) stamped++;
            }
            Forge.Ok("entity policies (" + stamped + "/" + rows.Count + " network prefabs)");
        }

        static List<Row> ParseLedger(string[] lines)
        {
            var rows = new List<Row>();
            foreach (string raw in lines)
            {
                string line = raw.TrimEnd();
                if (line.Length == 0 || line.StartsWith("#")) continue;

                string[] c = line.Split('\t');
                if (c.Length < 9) continue;
                if (c[0] == "prefab_path") continue;          // header
                if (!uint.TryParse(c[1], out uint id)) continue;

                rows.Add(new Row
                {
                    PrefabPath = c[0],
                    StableId = id,
                    Authority = c[2],
                    Simulation = c[3],
                    Replication = c[4],
                    Persistence = c[5],
                    Visibility = c[6],
                    Lifecycle = c[7],
                    Relevance = c[8],
                });
            }
            return rows;
        }

        static bool Apply(Row row)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(row.PrefabPath) == null)
            {
                Debug.LogWarning("[Forge] entity policy: prefab missing, skipped: " +
                                 row.PrefabPath);
                return false;
            }

            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(row.PrefabPath);

                // Backstop for the network identity itself. Every forge that produces a
                // ledgered prefab is supposed to call NetworkIdentityForge.EnsureDeclared
                // at its own save site, but this pass runs LAST over exactly the ledgered
                // set and is already rewriting these assets — so a forge that forgets
                // costs nothing here instead of shipping an entry Netcode drops. It is
                // idempotent, and it is the reason a §C11 row cannot describe a prefab
                // that has no NetworkObject to describe.
                NetworkIdentityForge.EnsureIdentity(root);

                var policy = root.GetComponent<NetworkEntityPolicyAuthoring>();
                if (policy == null) policy = root.AddComponent<NetworkEntityPolicyAuthoring>();

                var so = new SerializedObject(policy);
                bool ok = true;
                ok &= Forge.SetProp(so, "stableContentId",
                    p => p.uintValue = row.StableId);
                ok &= SetEnum<EntityAuthorityPolicy>(so, "authority", row.Authority, row);
                ok &= SetEnum<EntitySimulationPolicy>(so, "simulation", row.Simulation, row);
                ok &= SetEnum<EntityReplicationPolicy>(so, "replication", row.Replication, row);
                ok &= SetEnum<EntityPersistencePolicy>(so, "persistence", row.Persistence, row);
                ok &= SetEnum<EntityVisibilityPolicy>(so, "visibility", row.Visibility, row);
                ok &= SetEnum<EntityLifecyclePolicy>(so, "lifecycle", row.Lifecycle, row);
                ok &= SetEnum<EntityRelevancePolicy>(so, "relevance", row.Relevance, row);
                so.ApplyModifiedPropertiesWithoutUndo();

                if (!ok)
                {
                    Debug.LogWarning("[Forge] entity policy incomplete for " +
                                     row.PrefabPath + " — A2-003 will report it.");
                }
                PrefabUtility.SaveAsPrefabAsset(root, row.PrefabPath);

                // A ledger row means "Netcode spawns this", so the list entry belongs to
                // the same declaration. Idempotent; refuses if the identity above failed.
                NetworkIdentityForge.Register(
                    AssetDatabase.LoadAssetAtPath<GameObject>(row.PrefabPath));
                return ok;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] entity policy failed for " + row.PrefabPath +
                                 ": " + e.Message);
                return false;
            }
            finally
            {
                if (root != null) PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>
        /// Enum cells are copied verbatim from the ledger, so a typo there must fail
        /// loudly here rather than silently stamping the enum's zero value.
        /// </summary>
        static bool SetEnum<T>(SerializedObject so, string field, string value, Row row)
            where T : struct, Enum
        {
            if (!Enum.TryParse(value, false, out T parsed))
            {
                Debug.LogWarning("[Forge] entity policy: '" + value + "' is not a " +
                                 typeof(T).Name + " (" + row.PrefabPath + ", " +
                                 field + ")");
                return false;
            }
            return Forge.SetProp(so, field, p => p.intValue = Convert.ToInt32(parsed));
        }
    }
}
