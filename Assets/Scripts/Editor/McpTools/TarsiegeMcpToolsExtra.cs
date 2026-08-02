using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MCPForUnity.Editor.Helpers;
using MCPForUnity.Editor.Tools;
using Newtonsoft.Json.Linq;
using Tarsiege.EditorBuild;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.McpTools
{
    /// <summary>
    /// tarsiege_forge_status — stamps, last chain results, and the step table
    /// in one read-only call. The full dirty-plan preview lives in
    /// `Tools/forge.sh &lt;targets&gt; --dry-run`; this is the in-editor view.
    /// </summary>
    [McpForUnityTool("tarsiege_forge_status",
        Description = "Tarsiege: read-only forge state — dirty stamps, last forge-run/verify-bundle " +
                      "results, and the PipelineSteps table.")]
    public static class ForgeStatusTool
    {
        public static object HandleCommand(JObject @params)
        {
            JToken ReadJson(string path)
            {
                try
                {
                    return File.Exists(path)
                        ? JToken.Parse(File.ReadAllText(path))
                        : null;
                }
                catch (Exception e) { return "unreadable: " + e.Message; }
            }
            string root = EditorLease.ProjectRoot;
            return new SuccessResponse("forge status", new
            {
                steps = PipelineSteps.StepNames,
                step_table_drift = PipelineSteps.ValidateStepTable(),
                stamps = ReadJson(Path.Combine(root, "Library", "ForgeStamps.json")),
                last_forge_run = ReadJson(Path.Combine(root, "Logs", "forge-run.json")),
                last_verify_bundle = ReadJson(Path.Combine(root, "Logs", "verify-bundle.json")),
            });
        }
    }

    /// <summary>
    /// tarsiege_editor_gates — the read-only in-editor checks in one call:
    /// CheckApv + ReportShaderErrors + CheckRobotImport. Uses the no-save
    /// RunOne overload so probing never flushes the user's unsaved edits.
    /// Safe during play mode (all three only read).
    /// </summary>
    [McpForUnityTool("tarsiege_editor_gates",
        Description = "Tarsiege: run the read-only editor checks (APV state, shader messages, " +
                      "character import) in one aggregated call.")]
    public static class EditorGatesTool
    {
        static readonly string[] Gates = { "CheckApv", "ReportShaderErrors", "CheckRobotImport" };

        public static object HandleCommand(JObject @params)
        {
            var results = new List<object>();
            bool allOk = true;
            foreach (var gate in Gates)
            {
                var r = PipelineSteps.RunOne(gate, saveAndRefresh: false);
                results.Add(new { step = r.Step, ok = r.Ok,
                                  duration_ms = r.DurationMs, error = r.Error });
                if (!r.Ok) allOk = false;
            }
            var data = new { ok = allOk, gates = results };
            return allOk
                ? (object)new SuccessResponse("editor gates passed", data)
                : new ErrorResponse("editor gate(s) failed", data);
        }
    }

    /// <summary>
    /// tarsiege_resources_ls — content discovery by stable ID: every asset
    /// under Resources/Data joined with its content-manifest.tsv row.
    /// </summary>
    [McpForUnityTool("tarsiege_resources_ls",
        Description = "Tarsiege: list Resources/Data assets joined with content-manifest stable IDs " +
                      "and kinds; optional {filter} substring.")]
    public static class ResourcesLsTool
    {
        public static object HandleCommand(JObject @params)
        {
            string filter = @params?.Value<string>("filter") ?? "";
            var manifest = new Dictionary<string, (string id, string kind)>();
            string tsv = Path.Combine(EditorLease.ProjectRoot,
                "Tools", "boundary", "a2", "content-manifest.tsv");
            try
            {
                foreach (var line in File.ReadAllLines(tsv))
                {
                    if (line.StartsWith("#") || string.IsNullOrWhiteSpace(line)) continue;
                    var cols = line.Split('\t');
                    if (cols.Length == 4 && cols[0].Trim() != "stable_id")
                        manifest[cols[3].Trim()] = (cols[0].Trim(), cols[1].Trim());
                }
            }
            catch (Exception e)
            {
                return new ErrorResponse("content-manifest.tsv unreadable: " + e.Message);
            }

            var items = new List<object>();
            foreach (var guid in AssetDatabase.FindAssets(
                         "t:ScriptableObject", new[] { "Assets/Resources/Data" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (filter.Length > 0 &&
                    path.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                var obj = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
                manifest.TryGetValue(path, out var row);
                items.Add(new
                {
                    path,
                    name = obj != null ? obj.name : Path.GetFileNameWithoutExtension(path),
                    type = obj != null ? obj.GetType().Name : "?",
                    stable_id = row.id,
                    kind = row.kind,
                    in_manifest = row.id != null,
                });
            }
            return new SuccessResponse("resources listing", new
            {
                count = items.Count,
                items = items.OrderBy(i => ((dynamic)i).path).ToList(),
            });
        }
    }

    /// <summary>
    /// tarsiege_prefab_wire_check — null-wiring scan for ONE prefab without a
    /// full ForgePrefabs run. Distinguishes BROKEN references (instance id
    /// recorded but object gone — dangling) from merely-unset fields, and
    /// counts missing scripts. Read-only.
    /// </summary>
    [McpForUnityTool("tarsiege_prefab_wire_check",
        Description = "Tarsiege: scan one prefab for missing scripts, dangling object references, " +
                      "and unset serialized refs. Param: {path} as Assets/... or Resources-relative.")]
    public static class PrefabWireCheckTool
    {
        public static object HandleCommand(JObject @params)
        {
            string path = @params?.Value<string>("path");
            if (string.IsNullOrWhiteSpace(path))
                return new ErrorResponse("Required parameter 'path' missing.");
            if (!path.StartsWith("Assets/"))
                path = "Assets/Resources/" + path.TrimStart('/');
            if (!path.EndsWith(".prefab")) path += ".prefab";

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                return new ErrorResponse("No prefab at " + path);

            int missingScripts = 0;
            var broken = new List<object>();
            var unset = new List<object>();
            foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
            {
                foreach (var comp in t.gameObject.GetComponents<Component>())
                {
                    if (comp == null) { missingScripts++; continue; }
                    var so = new SerializedObject(comp);
                    var prop = so.GetIterator();
                    bool enterChildren = true;
                    while (prop.NextVisible(enterChildren))
                    {
                        enterChildren = false;
                        if (prop.propertyType != SerializedPropertyType.ObjectReference)
                            continue;
                        if (prop.objectReferenceValue != null) continue;
                        var entry = new
                        {
                            node = t.name,
                            component = comp.GetType().Name,
                            field = prop.propertyPath,
                        };
                        if (prop.objectReferenceEntityIdValue != default) broken.Add(entry);
                        else unset.Add(entry);
                    }
                }
            }
            bool ok = missingScripts == 0 && broken.Count == 0;
            var data = new
            {
                path,
                missing_scripts = missingScripts,
                broken_refs = broken,
                unset_refs_count = unset.Count,
                unset_refs_sample = unset.Take(20).ToList(),
            };
            return ok
                ? (object)new SuccessResponse("wiring clean (unset refs are informational)", data)
                : new ErrorResponse("wiring problems found", data);
        }
    }

    /// <summary>
    /// tarsiege_socket_probe — weapon socket transforms per character prefab,
    /// so viewmodel/grip offsets are authored from numbers instead of rerun
    /// roulette. Read-only.
    /// </summary>
    [McpForUnityTool("tarsiege_socket_probe",
        Description = "Tarsiege: report weapon socket/mount transforms (local+world pose, bone path) " +
                      "in the character prefabs. Optional {name_contains} (default 'Socket').")]
    public static class SocketProbeTool
    {
        public static object HandleCommand(JObject @params)
        {
            string needle = @params?.Value<string>("name_contains") ?? "Socket";
            var reports = new List<object>();
            foreach (var guid in AssetDatabase.FindAssets(
                         "t:Prefab", new[] { "Assets/Resources/Prefabs/Character" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;
                var sockets = new List<object>();
                foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name.IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    var bonePath = new List<string>();
                    for (var walk = t; walk != null; walk = walk.parent)
                        bonePath.Add(walk.name);
                    bonePath.Reverse();
                    sockets.Add(new
                    {
                        name = t.name,
                        bone_path = string.Join("/", bonePath),
                        local_position = new { t.localPosition.x, t.localPosition.y, t.localPosition.z },
                        local_euler = new { t.localEulerAngles.x, t.localEulerAngles.y, t.localEulerAngles.z },
                        lossy_scale = new { t.lossyScale.x, t.lossyScale.y, t.lossyScale.z },
                        child_count = t.childCount,
                    });
                }
                reports.Add(new { prefab = path, sockets });
            }
            return new SuccessResponse("socket probe", new { prefabs = reports });
        }
    }

    /// <summary>
    /// tarsiege_terrain_probe — batch height/normal/steepness queries against
    /// the active terrain, so placement coordinates come from data instead of
    /// play-mode trial. Read-only. Params: {points: [[x,z], ...]}.
    /// </summary>
    [McpForUnityTool("tarsiege_terrain_probe",
        Description = "Tarsiege: batch terrain queries — height, normal, steepness at [[x,z],...] " +
                      "world points on the active terrain.")]
    public static class TerrainProbeTool
    {
        public static object HandleCommand(JObject @params)
        {
            var terrain = Terrain.activeTerrain;
            if (terrain == null)
                return new ErrorResponse(
                    "No active terrain — open a scene containing the terrain first.");
            var points = @params?["points"] as JArray;
            if (points == null || points.Count == 0)
                return new ErrorResponse("Required parameter 'points' ([[x,z],...]) missing.");

            var data = terrain.terrainData;
            Vector3 tpos = terrain.transform.position;
            var results = new List<object>();
            foreach (var token in points)
            {
                var pair = token as JArray;
                if (pair == null || pair.Count < 2) continue;
                float x = pair[0].Value<float>();
                float z = pair[1].Value<float>();
                float height = terrain.SampleHeight(new Vector3(x, 0f, z)) + tpos.y;
                float nx = (x - tpos.x) / data.size.x;
                float nz = (z - tpos.z) / data.size.z;
                Vector3 normal = data.GetInterpolatedNormal(nx, nz);
                float steepness = data.GetSteepness(nx, nz);
                results.Add(new
                {
                    x, z, height,
                    normal = new { normal.x, normal.y, normal.z },
                    steepness_degrees = steepness,
                    inside_terrain = nx >= 0f && nx <= 1f && nz >= 0f && nz <= 1f,
                });
            }
            return new SuccessResponse("terrain probe", new { terrain = terrain.name, results });
        }
    }

    /// <summary>
    /// tarsiege_scene_snapshot — structural summary of the open scene: object
    /// and component counts, missing scripts, top component types. Two
    /// snapshots + a diff answer "what did that step actually do". Read-only.
    /// </summary>
    [McpForUnityTool("tarsiege_scene_snapshot",
        Description = "Tarsiege: structural snapshot of the active scene — object/component counts, " +
                      "missing scripts, top component types, root list.")]
    public static class SceneSnapshotTool
    {
        public static object HandleCommand(JObject @params)
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
            if (!scene.IsValid())
                return new ErrorResponse("No valid active scene.");
            int objects = 0, components = 0, missingScripts = 0, inactive = 0;
            var byType = new Dictionary<string, int>();
            var roots = scene.GetRootGameObjects();
            foreach (var root in roots)
            {
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    objects++;
                    if (!t.gameObject.activeInHierarchy) inactive++;
                    foreach (var c in t.gameObject.GetComponents<Component>())
                    {
                        components++;
                        if (c == null) { missingScripts++; continue; }
                        string typeName = c.GetType().Name;
                        byType[typeName] = byType.TryGetValue(typeName, out int n) ? n + 1 : 1;
                    }
                }
            }
            return new SuccessResponse("scene snapshot", new
            {
                scene = scene.name,
                dirty = scene.isDirty,
                root_count = roots.Length,
                roots = roots.Select(r => r.name).OrderBy(n => n).ToList(),
                objects,
                inactive_objects = inactive,
                components,
                missing_scripts = missingScripts,
                top_component_types = byType.OrderByDescending(kv => kv.Value)
                    .Take(25).ToDictionary(kv => kv.Key, kv => kv.Value),
            });
        }
    }

    /// <summary>
    /// tarsiege_so_patch — type-checked field patches on a Data ScriptableObject.
    /// Requires lease + not-playing. Warns when the asset is spec-managed
    /// (weapongen): patch the spec too or the next forge clobbers this edit.
    /// </summary>
    [McpForUnityTool("tarsiege_so_patch",
        Description = "Tarsiege: patch serialized fields on a Resources/Data ScriptableObject " +
                      "({path, patches:{field:value}}). Lease-gated; warns on spec-managed assets.")]
    public static class SoPatchTool
    {
        public static object HandleCommand(JObject @params)
        {
            string playProblem = EditorLease.CheckNotPlaying();
            if (playProblem != null)
                return new ErrorResponse("PLAY-MODE: " + playProblem);
            string leaseProblem = EditorLease.CheckHeld(out string owner);
            if (leaseProblem != null)
                return new ErrorResponse("LEASE: " + leaseProblem);

            string path = @params?.Value<string>("path");
            var patches = @params?["patches"] as JObject;
            if (string.IsNullOrWhiteSpace(path) || patches == null || !patches.HasValues)
                return new ErrorResponse("Required: {path, patches:{field:value,...}}.");
            if (!path.StartsWith("Assets/"))
                path = "Assets/Resources/" + path.TrimStart('/');
            if (!path.EndsWith(".asset")) path += ".asset";

            var so = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
            if (so == null)
                return new ErrorResponse("No ScriptableObject at " + path);

            var serialized = new SerializedObject(so);
            var applied = new List<string>();
            var problems = new List<string>();
            foreach (var patch in patches.Properties())
            {
                var prop = serialized.FindProperty(patch.Name);
                if (prop == null)
                {
                    problems.Add(patch.Name + ": no such serialized field");
                    continue;
                }
                try
                {
                    switch (prop.propertyType)
                    {
                        case SerializedPropertyType.Float:
                            prop.floatValue = patch.Value.Value<float>(); break;
                        case SerializedPropertyType.Integer:
                            prop.intValue = patch.Value.Value<int>(); break;
                        case SerializedPropertyType.Boolean:
                            prop.boolValue = patch.Value.Value<bool>(); break;
                        case SerializedPropertyType.String:
                            prop.stringValue = patch.Value.Value<string>(); break;
                        case SerializedPropertyType.Enum:
                            prop.enumValueIndex = patch.Value.Type == JTokenType.String
                                ? Array.IndexOf(prop.enumNames, patch.Value.Value<string>())
                                : patch.Value.Value<int>();
                            if (prop.enumValueIndex < 0)
                            { problems.Add(patch.Name + ": unknown enum name"); continue; }
                            break;
                        default:
                            problems.Add(patch.Name + ": unsupported type " + prop.propertyType);
                            continue;
                    }
                    applied.Add(patch.Name);
                }
                catch (Exception e)
                {
                    problems.Add(patch.Name + ": " + e.Message);
                }
            }
            if (applied.Count > 0)
            {
                serialized.ApplyModifiedProperties();
                EditorUtility.SetDirty(so);
                AssetDatabase.SaveAssets();
            }

            string specWarning = null;
            string stem = Path.GetFileNameWithoutExtension(path);
            string specPath = Path.Combine(EditorLease.ProjectRoot,
                "Assets", "Content", "Specs", "weapons", stem + ".json");
            if (File.Exists(specPath))
                specWarning = "SPEC-MANAGED asset: also update Assets/Content/Specs/weapons/"
                              + stem + ".json (Tools/content/weapon_spec.py) or the next "
                              + "codegen/forge run clobbers this patch.";

            var data = new { path, applied, problems, spec_warning = specWarning,
                             lease_owner = owner };
            return problems.Count == 0
                ? (object)new SuccessResponse("patched", data)
                : new ErrorResponse("patched with problems", data);
        }
    }
}
