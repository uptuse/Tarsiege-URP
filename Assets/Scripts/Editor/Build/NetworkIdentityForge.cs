using System;
using System.Collections.Generic;
using System.IO;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// The one place a forge gives a prefab its NetworkObject identity and its row in
    /// <c>Assets/DefaultNetworkPrefabs.asset</c>.
    ///
    /// It exists because those two halves used to be private methods on
    /// <c>PrefabForge.ForgePlayer</c>, so only the Player ever got them.
    /// <c>ForgeVehicles</c> called neither, while <c>ShipVisualForge</c> registered its
    /// cloned Vehicle_R35 / Vehicle_Sparrow in the prefab list anyway — which produced
    /// the worst of the two halves: entries Netcode reads at startup pointing at
    /// prefabs carrying no NetworkObject, which NGO drops as "invalid network prefab".
    /// A registration without an identity is not a half-working prefab, it is an
    /// unspawnable one, and the failure only ever surfaced in a soak log.
    ///
    /// **The intended set is DATA, not a name list in code.**
    /// <c>Tools/boundary/a2/network-prefabs.tsv</c> is already the §C11 ledger that
    /// A2-003 validates <c>DefaultNetworkPrefabs.asset</c> against, so
    /// <see cref="EnsureDeclared(string)"/> acts only on prefabs that have a row there.
    /// That is what keeps Vehicle_Shrike / Vehicle_Havoc out of the list until the wave
    /// that gives them rows and DoD records — and it makes admitting them a one-line
    /// ledger edit plus a re-forge rather than a forge change.
    ///
    /// Gating the IDENTITY on the ledger too (not just the registration) is deliberate.
    /// NGO's <c>NetworkPrefabProcessor</c> is an AssetPostprocessor that auto-appends
    /// ANY imported prefab carrying a NetworkObject to the default list whenever
    /// <c>GenerateDefaultNetworkPrefabs</c> is on — and it is on, by default, in this
    /// project. Adding a NetworkObject to Shrike/Havoc "harmlessly" would therefore
    /// register them behind our back and turn A2-003 red on the next import.
    ///
    /// Degrades, never throws: a missing ledger or an unreadable prefab produces a
    /// warning and a skipped prefab, never a dead batch.
    /// </summary>
    internal static class NetworkIdentityForge
    {
        internal const string PrefabListPath = "Assets/DefaultNetworkPrefabs.asset";

        /// <summary>
        /// Gives an in-memory root its NetworkObject (idempotent). Use this on the
        /// temp GameObject a forge is still assembling, or on the root returned by
        /// <c>PrefabUtility.LoadPrefabContents</c>.
        ///
        /// GlobalObjectIdHash is NOT set here and must not be: NetworkObject.OnValidate
        /// derives it from the saved asset's GlobalObjectId, so it lands correctly the
        /// moment the prefab is written and stays stable for as long as the prefab's
        /// GUID does. Writing prefabs in place (never delete-then-create) is what keeps
        /// that hash — and therefore every client's spawn table — from moving.
        /// </summary>
        internal static NetworkObject EnsureIdentity(GameObject root)
        {
            if (root == null) return null;
            NetworkObject netObject = root.GetComponent<NetworkObject>();
            if (netObject == null) netObject = root.AddComponent<NetworkObject>();

            // NetworkObject.OnValidate -> CheckForInScenePlaced() flips this PUBLIC
            // serialized field when the temp GameObject is built inside a scene that is
            // in the build list — and TarsiegeSandbox is. SaveAsPrefabAsset would then
            // bake the contaminated value into the asset. Reset it explicitly.
            netObject.SceneMigrationSynchronization = true;
            return netObject;
        }

        /// <summary>Does this prefab asset already carry a NetworkObject?</summary>
        internal static bool HasIdentity(GameObject prefab)
        {
            return prefab != null && prefab.GetComponent<NetworkObject>() != null;
        }

        /// <summary>
        /// Gives an already-saved prefab asset its NetworkObject, rewriting the asset
        /// only when one is actually missing. Returns false when the prefab could not
        /// be read or written.
        /// </summary>
        internal static bool EnsureIdentityOnAsset(string prefabPath)
        {
            if (string.IsNullOrEmpty(prefabPath)) return false;
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (existing == null)
            {
                Debug.LogWarning("[Forge] network identity: prefab missing, skipped: " +
                                 prefabPath);
                return false;
            }
            if (HasIdentity(existing)) return true;

            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(prefabPath);
                EnsureIdentity(root);
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool ok);
                if (!ok)
                {
                    Debug.LogWarning("[Forge] network identity: save failed for " +
                                     prefabPath);
                    return false;
                }
                Forge.Ok(prefabPath + " (+NetworkObject)");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] network identity failed for " + prefabPath +
                                 ": " + e.Message);
                return false;
            }
            finally
            {
                if (root != null) PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>
        /// Registers a prefab in DefaultNetworkPrefabs (idempotent). NGO's
        /// NetworkPrefabProcessor will probably do this on its own, but it is an
        /// AssetPostprocessor with a static cache, it is ordering-sensitive, and it
        /// silently no-ops if GenerateDefaultNetworkPrefabs is ever turned off.
        /// "Probably" is not good enough for the thing that decides whether a client
        /// can spawn at all.
        ///
        /// Refuses, loudly, to register a prefab with no NetworkObject. That refusal is
        /// the whole point of this class: the list entry is what makes Netcode look, and
        /// an entry with nothing behind it is the defect this file was written for.
        /// </summary>
        internal static bool Register(GameObject prefab)
        {
            if (prefab == null) return false;
            string path = AssetDatabase.GetAssetPath(prefab);

            if (!HasIdentity(prefab))
            {
                Debug.LogWarning("[Forge] refusing to register " + path + " in " +
                                 PrefabListPath + " — it carries no NetworkObject, so " +
                                 "Netcode would drop the entry as an invalid network " +
                                 "prefab at startup. Call EnsureIdentity first.");
                return false;
            }

            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(PrefabListPath);
            if (list == null)
            {
                Debug.LogWarning("[Forge] " + PrefabListPath + " missing — " + prefab.name +
                                 " will not be spawnable in a session until NGO " +
                                 "regenerates it.");
                return false;
            }

            if (list.Contains(prefab))
            {
                Forge.Ok(PrefabListPath + " (" + prefab.name + " already registered)");
                return true;
            }

            list.Add(new NetworkPrefab { Prefab = prefab });
            EditorUtility.SetDirty(list);
            AssetDatabase.SaveAssetIfDirty(list);
            Forge.Ok(PrefabListPath + " (+" + prefab.name + ")");
            return true;
        }

        /// <summary>
        /// The one-liner every forge calls on a prefab it has just saved: identity plus
        /// registration, but ONLY for prefabs the §C11 ledger declares network-relevant.
        /// A prefab with no ledger row is left completely alone — no component, no list
        /// entry — because both would fail A2-003 the moment they existed.
        /// </summary>
        internal static bool EnsureDeclared(GameObject prefabAsset)
        {
            if (prefabAsset == null) return false;
            return EnsureDeclared(AssetDatabase.GetAssetPath(prefabAsset));
        }

        /// <inheritdoc cref="EnsureDeclared(GameObject)"/>
        internal static bool EnsureDeclared(string prefabPath)
        {
            if (string.IsNullOrEmpty(prefabPath)) return false;
            if (!IsDeclared(prefabPath)) return false;   // deliberate, and silent
            if (!EnsureIdentityOnAsset(prefabPath)) return false;
            return Register(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath));
        }

        /// <summary>
        /// Does the §C11 ledger declare this prefab network-relevant? Fail-closed: an
        /// absent or unreadable ledger declares nothing, so nothing is registered.
        /// </summary>
        internal static bool IsDeclared(string prefabPath)
        {
            return DeclaredPrefabPaths().Contains(NormalizePath(prefabPath));
        }

        /// <summary>
        /// The prefab_path column of <c>Tools/boundary/a2/network-prefabs.tsv</c>. Read
        /// fresh each call — the file is tiny, and a cache would hand a forge a stale
        /// answer after a ledger edit, since editing a .tsv triggers no domain reload.
        /// </summary>
        internal static HashSet<string> DeclaredPrefabPaths()
        {
            var paths = new HashSet<string>(StringComparer.Ordinal);
            string ledger;
            try
            {
                ledger = Path.Combine(Forge.ProjectRoot, NetworkPolicyForge.LedgerPath);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] network identity: cannot locate " +
                                 NetworkPolicyForge.LedgerPath + " (" + e.Message + ")");
                return paths;
            }

            if (!File.Exists(ledger))
            {
                Debug.LogWarning("[Forge] " + NetworkPolicyForge.LedgerPath +
                                 " missing; no prefab will be given a network identity " +
                                 "or registered with Netcode.");
                return paths;
            }

            try
            {
                foreach (string raw in File.ReadAllLines(ledger))
                {
                    string line = raw.TrimEnd();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int tab = line.IndexOf('\t');
                    if (tab <= 0) continue;
                    string path = line.Substring(0, tab).Trim();
                    if (path.Length == 0 || path == "prefab_path") continue;
                    paths.Add(NormalizePath(path));
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] " + NetworkPolicyForge.LedgerPath +
                                 " unreadable (" + e.Message + "); no prefab will be " +
                                 "given a network identity or registered with Netcode.");
            }
            return paths;
        }

        static string NormalizePath(string path)
        {
            return string.IsNullOrEmpty(path) ? string.Empty : path.Replace('\\', '/');
        }
    }
}
