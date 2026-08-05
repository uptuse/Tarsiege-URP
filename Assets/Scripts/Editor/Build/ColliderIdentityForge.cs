using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Manifest closure step 2 — PERMANENT COLLIDER IDENTITY.
    ///
    /// <para>The simulation may never guess which collider it hit.
    /// <c>SimColliderRegistry</c> already fails closed on an in-mask collider with no
    /// <c>SimColliderAuthoring</c>; this forge is the other half — the SCENE
    /// REGISTRATION that makes the fail-closed path satisfiable. It stamps a
    /// permanent id + class onto every static map collider in the sandbox scene and
    /// emits the generated <c>Runtime/Simulation/MapColliderRevision.g.cs</c> table,
    /// which manifest row 6101 hashes. A generated C# table rather than a
    /// ScriptableObject on purpose: the a2 §C8 inventory already names the SCENE as
    /// row 6101's source, and a new content asset would demand a second inventory row
    /// for the same thing.</para>
    ///
    /// <para>IDS ARE DERIVED, NOT ALLOCATED — <c>MapColliderIdentity.StableId</c>
    /// (FNV-1a-32) over the collider's stable scene key: its hierarchy path with
    /// per-parent duplicate-name disambiguation. A pure function of the forged scene
    /// structure, so two re-forges from the same inputs produce identical ids and
    /// inserting an unrelated object never renumbers its neighbours. NOT
    /// <c>GetInstanceID</c>, not random, not run order. A hash collision is a named
    /// failure, never a silent merge.</para>
    ///
    /// <para>SCOPE: static level colliders only — layers Default/BaseObject/Terrain,
    /// class <c>StaticLevel</c>, which is exactly the set whose identity is a MAP
    /// property. Dynamic in-mask colliders (Player, Vehicle, Deployable, ForceField)
    /// carry an entity id that only exists at spawn, so they are authored by the
    /// spawn path, not here; any sitting in the scene at forge time are reported by
    /// name and remain a registry failure at bind — the honest outcome.</para>
    ///
    /// <para>The authoring/quantization rules live in
    /// <c>Runtime/Simulation/MapColliderIdentity.cs</c>: <c>Tarsiege.Editor</c> does
    /// not reference <c>Tarsiege.Simulation.Unity</c>, so the forge reaches the
    /// authoring component through that Runtime seam rather than widening the
    /// asmdef ladder.</para>
    ///
    /// Chained from the tail of <c>SceneForge.Run</c>: that step rebuilds the scene
    /// from empty and would otherwise eat every stamped component.
    /// </summary>
    internal static class ColliderIdentityForge
    {
        internal const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";
        /// <summary>Generated table manifest row 6101 hashes. Never hand-edited.</summary>
        internal const string GeneratedPath =
            "Assets/Scripts/Runtime/Simulation/MapColliderRevision.g.cs";

        /// <summary>Layers whose colliders ARE the map. Everything else is spawned.</summary>
        static readonly int[] StaticMapLayers =
        {
            0, GameLayers.BaseObject, GameLayers.Terrain,
        };

        /// <summary>In-mask but dynamic: reported, never stamped (no entity id yet).</summary>
        static readonly int[] DynamicSimLayers =
        {
            GameLayers.Player, GameLayers.Vehicle,
            GameLayers.Deployable, GameLayers.ForceField,
        };

        internal static void Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || scene.path != ScenePath)
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            var errors = new List<string>();
            var dynamicFound = new List<string>();
            var byId = new Dictionary<uint, string>();
            var targets = new List<(uint id, GameObject go)>();

            foreach ((string key, GameObject go) in EnumerateColliderObjects(scene))
            {
                int layer = go.layer;
                if (Array.IndexOf(DynamicSimLayers, layer) >= 0)
                {
                    dynamicFound.Add(key);
                    continue;
                }
                if (Array.IndexOf(StaticMapLayers, layer) < 0) continue;

                uint id = MapColliderIdentity.StableId(key);
                if (byId.TryGetValue(id, out string previous))
                {
                    errors.Add("stable collider id " + id + " collides: " +
                               previous + " and " + key + ".");
                    continue;
                }
                byId.Add(id, key);
                targets.Add((id, go));
            }

            if (errors.Count == 0 && targets.Count == 0)
                errors.Add("no static map colliders in " + ScenePath +
                           " — a map with no collider identity is a forge failure, " +
                           "not an empty revision.");

            targets.Sort((left, right) => left.id.CompareTo(right.id));

            var entries = new List<MapColliderRevisionEntry>(targets.Count);
            foreach ((uint id, GameObject go) in targets)
            {
                try
                {
                    entries.Add(MapColliderIdentity.AuthorStaticLevel(go, id));
                }
                catch (InvalidOperationException exception)
                {
                    errors.Add(byId[id] + ": " + exception.Message);
                }
            }

            if (errors.Count != 0)
            {
                errors.Sort(StringComparer.Ordinal);
                throw new InvalidOperationException(
                    "[ColliderIdentity] scene registration failed:\n- " +
                    string.Join("\n- ", errors));
            }

            bool rewrote = WriteGeneratedTable(entries);

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException(
                    "[ColliderIdentity] failed saving " + ScenePath);

            if (dynamicFound.Count != 0)
            {
                dynamicFound.Sort(StringComparer.Ordinal);
                Debug.Log("[ColliderIdentity] " + dynamicFound.Count +
                          " in-mask DYNAMIC scene collider(s) left unauthored (they " +
                          "need a spawn-time entity id — step 3): " +
                          string.Join(", ", dynamicFound.GetRange(
                              0, Math.Min(12, dynamicFound.Count)).ToArray()));
            }
            Debug.Log("[ColliderIdentity] " + entries.Count +
                      " static map collider(s) authored; generated table " +
                      (rewrote ? "REWRITTEN" : "unchanged") + ".");
            Forge.Ok(GeneratedPath);
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>
        /// The stable scene-key walk moved to <c>MapColliderIdentity</c> (Runtime) so
        /// that this forge and the session's bind-time scene-entity adoption derive
        /// identity from ONE definition of "the same object" — ADR-0007 R3.
        /// </summary>
        static IEnumerable<(string key, GameObject go)> EnumerateColliderObjects(
            Scene scene) => MapColliderIdentity.EnumerateColliderObjects(scene);

        /// <summary>
        /// Emits the generated table. Written ONLY when the content changed: an
        /// unconditional write would trigger a domain reload on every forge run and
        /// could cut a multi-step boot short. A construction METHOD rather than a
        /// static array field, so the Runtime assembly gains no mutable static.
        /// </summary>
        static bool WriteGeneratedTable(List<MapColliderRevisionEntry> entries)
        {
            var text = new StringBuilder();
            text.Append("// <auto-generated>\n");
            text.Append("// GENERATED by Assets/Scripts/Editor/Build/ColliderIdentityForge.cs\n");
            text.Append("// from ").Append(ScenePath).Append(" — DO NOT EDIT BY HAND.\n");
            text.Append("// Manifest closure step 2: permanent identity + quantized world\n");
            text.Append("// transform of every static map collider; manifest row 6101 hashes it.\n");
            text.Append("// Re-emit with: Tools/forge.sh ForgeColliderIdentity --force\n");
            text.Append("// </auto-generated>\n");
            text.Append("namespace Tarsiege\n{\n");
            text.Append("    public static class MapColliderRevision\n    {\n");
            text.Append("        public const string SourceScene = \"")
                .Append(ScenePath).Append("\";\n\n");
            text.Append("        /// <summary>Ascending by stable collider id; ")
                .Append(entries.Count).Append(" entries.</summary>\n");
            text.Append("        public static MapColliderRevisionEntry[] Entries() =>\n");
            text.Append("            new[]\n            {\n");
            foreach (MapColliderRevisionEntry e in entries)
            {
                text.Append("                new MapColliderRevisionEntry(")
                    .Append(e.StableColliderId).Append("U, ")
                    .Append(e.ColliderClass).Append(", ")
                    .Append(e.PositionXMillimetres).Append(", ")
                    .Append(e.PositionYMillimetres).Append(", ")
                    .Append(e.PositionZMillimetres).Append(", ")
                    .Append(e.RotationXMicro).Append(", ")
                    .Append(e.RotationYMicro).Append(", ")
                    .Append(e.RotationZMicro).Append(", ")
                    .Append(e.RotationWMicro).Append(", ")
                    .Append(e.ScaleXMillimetres).Append(", ")
                    .Append(e.ScaleYMillimetres).Append(", ")
                    .Append(e.ScaleZMillimetres).Append("),\n");
            }
            text.Append("            };\n    }\n}\n");

            string absolute = Forge.ToAbsolute(GeneratedPath);
            string produced = text.ToString();
            if (File.Exists(absolute) &&
                File.ReadAllText(absolute).Replace("\r\n", "\n") == produced)
                return false;

            File.WriteAllText(absolute, produced, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(GeneratedPath, ImportAssetOptions.ForceUpdate);
            return true;
        }
    }
}
