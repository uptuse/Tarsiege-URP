using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using Debug = UnityEngine.Debug;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Non-exiting execution surface for the Pipeline steps.
    ///
    /// Pipeline.cs entry points wrap every step in Guard(), which calls
    /// EditorApplication.Exit — correct for one-shot batch boots, fatal for a
    /// live editor session and wasteful for chains (one boot per step). This
    /// class owns a name→action table mirroring Pipeline 1:1 so that:
    ///   • MCP tools (Tarsiege.McpTools) run any step inside the live editor;
    ///   • RunSteps executes an ordered chain in ONE batch boot
    ///     (Unity -batchmode -executeMethod Tarsiege.EditorBuild.PipelineSteps.RunSteps
    ///      with TARSIEGE_STEPS="ForgeAudio,ForgeGameAssets,ForgePrefabs").
    ///
    /// Pipeline.cs is deliberately not modified. ValidateStepTable() detects
    /// drift between the two files and fails closed: an unmapped step refuses
    /// to run rather than silently doing nothing.
    /// </summary>
    public static class PipelineSteps
    {
        public sealed class StepResult
        {
            public string Step;
            public bool Ok;
            public string Error;   // null when Ok
            public long DurationMs;
            public bool Skipped;   // true when an earlier step failed
        }

        // Mirrors Pipeline.cs 1:1 (composites reproduce the same ordering
        // rationale documented there). Keep alphabetically unsorted — this is
        // declaration order for readability against Pipeline.cs.
        static readonly Dictionary<string, Action> Table = new Dictionary<string, Action>
        {
            { "ConfigureProject", ProjectConfigurator.Run },
            { "SetupUrp", UrpSetup.Run },
            { "FetchAssets", AssetFetcher.Run },
            { "ForgeTerrain", TerrainForge.Run },
            // Read-only terrain measurement: height hash, site pins, slope bands, ski-line rock.
            { "TerrainFingerprint", TerrainFingerprint.Run },
            // Packs the terrain material palette into Texture2DArrays (lifts the 4-layer ceiling).
            { "ForgeTerrainArrays", TerrainLayerArrayForge.Run },
            { "ForgeGrass", GrassForge.Run },
            { "ForgeMaterials", MaterialForge.Run },
            { "UpgradePlaneMaterials", PlaneMaterialUpgrade.Run },
            { "UpgradeTerrainSurfaces", TerrainSurfaceUpgrade.Run },
            { "RepaintTerrainSurfaces", () => { TerrainSurfaceUpgrade.Run(); TerrainForge.RepaintExisting(); } },
            { "BakeDecals", DecalAtlasBaker.Run },
            { "BakeVfxTextures", VfxTextureBaker.Run },
            { "ForgeAudio", AudioForge.Run },
            { "ForgeSky", SkyForge.Run },
            { "ForgeFab", FabForge.Run },
            { "ForgeShipVisuals", ShipVisualForge.Run },
            { "ForgeVfxSwap", VfxSwapForge.Run },
            { "ForgeExplosionFx", ExplosionFxForge.Run },
            { "ForgeExhaustFx", ExhaustFxForge.Run },
            { "ForgeMeshes", MeshForge.Run },
            { "ForgeGameAssets", AssetForge.Run },
            { "ForgeCredits", CreditsForge.Run },
            { "ForgeBaseStructures", BaseStructureForge.Run },
            { "ForgeBaseVisuals", BaseVisualForge.Run },
            // Triage first, credits second (licence records feed CreditsForge).
            { "TriageWeapons", () => { WeaponImportForge.Run(); CreditsForge.Run(); } },
            { "ForgeGunGauntlet", GunGauntletForge.Run },
            { "ForgeSkiGlueGauntlet", SkiGlueGauntletForge.Run },
            { "ForgeLockedGuns", LockedGunForge.Run },
            { "ForgeGunViewer", GunViewerForge.Run },
            { "ForgeCollisionProxies", CollisionProxyForge.Run },
            { "ForgeUiSkin", UiSkinForge.Run },
            { "ForgePrefabs", PrefabForge.Run },
            { "ForgeArchitecture", ArchitectureForge.Run },
            // Site C complex. Emits a PREFAB only; ForgeScene places it, so this must
            // precede ForgeScene rather than chain from it.
            { "ForgeBaseComplex", BaseComplexForge.Run },
            // Fable 5 / The Reliquary. Also prefab-first: SceneForge owns world placement.
            { "ForgeReliquary", ReliquaryBaseForge.Run },
            { "ForgeCitadelCarve", CitadelCarveForge.Run },
            { "ForgeCliffs", CliffForge.Run },
            // Horizon backdrop. Emits MESHES only; SceneForge.BuildMountainRing places
            // them, so this must precede ForgeScene rather than chain from it.
            { "ForgeMountainRing", MountainRingForge.Run },
            { "ForgeAesthetics", AestheticForge.Run },
            { "ForgeScene", SceneForge.Run },
            { "ForgeCloseQuartersArena", CloseQuartersArenaForge.Run },
            { "ForgeColliderIdentity", ColliderIdentityForge.Run },
            { "ExportRelevancyGeometry", RelevancyGeometryExporter.Run },
            { "PatchSpawnPoints", SceneForge.PatchSpawnPoints },
            { "BakeApv", ApvForge.Run },
            { "CheckApv", ApvForge.Check },
            { "EmitProtocolGoldenVectors", EmitProtocolGoldenVectorsBody },
            { "RunSmoke", SmokeRunner.Run },
            { "Screenshot", ScreenshotTool.Run },
            { "ReportShaderErrors", ReportShaderErrorsBody },
            { "RecordCliffFlythrough", FlythroughRecorder.RunCliffOrbit },
            { "FetchCharacter", CharacterFetch.Run },
            { "ForgeCharacter", CharacterForge.Run },
            { "ForgeSpinfusorVisuals", SpinfusorVisualForge.Run },
            { "CheckRobotImport", CharacterForge.CheckRobots },
            { "ForgePhotorealEnvironment", () =>
                { AestheticForge.Run(); CliffForge.Run(); TerrainForge.Run(); UrpSetup.Run(); SceneForge.Run(); } },
            // MUST run after ForgeCharacter (viewmodel injection into rebuilt prefabs).
            { "ForgeBloodEagle", BloodEagleForge.Run },
            { "ForgeArmorChain", () =>
                { MeshForge.Run(); MaterialForge.Run(); CharacterForge.Run(); PrefabForge.Run(); } },

            // --- steps that had no batch entry point before this table -----------
            // Blender-authored weapon visuals; menu-only previously.
            { "ForgeGeneratedWeapons", WeaponVisualForge.Forge },
            // Procedural app icon + application identity; orphaned previously.
            { "ForgeIcons", IconForge.Run },
            // D-9 canonical network-prefab digests (NetworkPrefabRevision.g.cs). Menu-only
            // previously, which made the ONE step that must follow every ledger change the
            // one step no chain could run: adding a network prefab left the generated file
            // short a row, and CanonicalManifestSource.Build() throws outright when its
            // count disagrees with ContentManifestIds — a whole session that cannot compose.
            { "ForgeNetworkPrefabContent", Tarsiege.Editor.NetworkPrefabContentForge.Run },
            // D-9 shipping artifact for Health-owned scene entities. Requires the
            // sandbox scene active (the forge asserts it), so the step opens it —
            // same scene-destructive class as RunSmoke. Was menu-only, which made
            // the step every scene change must re-run unrunnable from any chain.
            { "ForgeMapInitialPopulation", () =>
                {
                    UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                        "Assets/Scenes/TarsiegeSandbox.unity",
                        UnityEditor.SceneManagement.OpenSceneMode.Single);
                    Tarsiege.Editor.MapInitialPopulationForge.Run();
                } },
            // Arg-taking audits, parameterized via env (batch has no argv per step).
            { "AuditAnimOrientation", () => AnimOrientationAudit.Run(
                EnvOr("TARSIEGE_OUT_DIR", "Artifacts/audits"),
                EnvOr("TARSIEGE_PREFIX", "anim")) },
            { "AuditProjectileGlow", () => ProjectileGlowAudit.Capture(
                EnvOr("TARSIEGE_OUT_DIR", "Artifacts/audits"),
                EnvOr("TARSIEGE_VARIANT", "default")) },
            // Deterministic explosion captures; env: TARSIEGE_OUT_DIR,
            // TARSIEGE_FX_DOUBLE=1 for the byte-identity double run.
            { "AuditExplosionFx", () => FxGauntlet.Run(
                EnvOr("TARSIEGE_OUT_DIR", "Artifacts/fxgauntlet")) },
        };

        static string EnvOr(string name, string fallback)
        {
            string v = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrEmpty(v) ? fallback : v;
        }

        // Pipeline entry points that are deliberately not steps.
        static readonly HashSet<string> ValidationExclusions = new HashSet<string>
        {
            "ForgePrefabsInEditor",
        };

        public static IEnumerable<string> StepNames => Table.Keys;

        /// <summary>
        /// Fail-closed drift check: every zero-arg public static void on
        /// Pipeline must have a table entry. Returns missing names.
        /// </summary>
        public static List<string> ValidateStepTable()
        {
            var missing = new List<string>();
            foreach (var m in typeof(Pipeline).GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (m.ReturnType != typeof(void) || m.GetParameters().Length != 0) continue;
                if (ValidationExclusions.Contains(m.Name)) continue;
                if (!Table.ContainsKey(m.Name)) missing.Add(m.Name);
            }
            return missing;
        }

        /// <summary>Run one step in place. Never exits the editor.</summary>
        public static StepResult RunOne(string step)
        {
            return RunOne(step, saveAndRefresh: true);
        }

        /// <summary>
        /// Overload for read-only check steps (CheckApv, ReportShaderErrors,
        /// CheckRobotImport): saveAndRefresh=false skips AssetDatabase.SaveAssets
        /// so probing a live editor never flushes the user's unsaved asset edits.
        /// </summary>
        public static StepResult RunOne(string step, bool saveAndRefresh)
        {
            var result = new StepResult { Step = step };
            var drift = ValidateStepTable();
            if (drift.Count > 0)
            {
                result.Error = "Step table drift — Pipeline has steps unknown to PipelineSteps: "
                               + string.Join(", ", drift) + ". Update PipelineSteps.Table first.";
                return result;
            }
            if (string.IsNullOrEmpty(step) || !Table.TryGetValue(step, out var action))
            {
                result.Error = "Unknown step '" + step + "'. Valid: " + string.Join(", ", Table.Keys);
                return result;
            }
            var sw = Stopwatch.StartNew();
            try
            {
                action();
                if (saveAndRefresh)
                {
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh();
                }
                result.Ok = true;
                Debug.Log("[PipelineSteps] OK " + step + " (" + sw.ElapsedMilliseconds + " ms)");
            }
            catch (Exception e)
            {
                result.Error = e.ToString();
                Debug.LogError("[PipelineSteps] FAILED " + step + ": " + e);
            }
            result.DurationMs = sw.ElapsedMilliseconds;
            return result;
        }

        /// <summary>
        /// Batch entry: run TARSIEGE_STEPS (comma-separated) in order, in ONE
        /// editor boot. Stops at the first failure (downstream steps depend on
        /// upstream outputs); the rest are recorded as skipped. Writes
        /// Logs/forge-run.json and exits 0/1.
        /// </summary>
        public static void RunSteps()
        {
            string raw = Environment.GetEnvironmentVariable("TARSIEGE_STEPS") ?? string.Empty;
            var steps = raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                           .Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            var results = new List<StepResult>();
            bool allOk = steps.Count > 0;
            var total = Stopwatch.StartNew();

            if (steps.Count == 0)
            {
                Debug.LogError("[PipelineSteps] TARSIEGE_STEPS is empty; nothing to run.");
            }

            bool failed = false;
            foreach (var step in steps)
            {
                if (failed)
                {
                    results.Add(new StepResult { Step = step, Skipped = true });
                    continue;
                }
                var r = RunOne(step);
                results.Add(r);
                if (!r.Ok) { failed = true; allOk = false; }
            }

            WriteRunJson(results, allOk, total.ElapsedMilliseconds, "forge-run.json");
            Debug.Log("[PipelineSteps] Chain " + (allOk ? "completed cleanly." : "FAILED."));
            EditorApplication.Exit(allOk ? 0 : 1);
        }

        /// <summary>
        /// Batch entry: the standard post-change verification bundle in one
        /// boot — RunSmoke → Screenshot (all bookmarks) → CheckApv →
        /// ReportShaderErrors. Independent checks, so no fail-fast: every
        /// sub-verdict is recorded even when an earlier one fails. Skip
        /// entries via TARSIEGE_VERIFY_SKIP="Screenshot,CheckApv". Writes
        /// Logs/verify-bundle.json; exits 0 only when every check passed.
        /// Run WITH graphics (Screenshot renders).
        /// </summary>
        public static void VerifyBundle()
        {
            var steps = new[] { "RunSmoke", "Screenshot", "CheckApv", "ReportShaderErrors" };
            string skipRaw = Environment.GetEnvironmentVariable("TARSIEGE_VERIFY_SKIP") ?? string.Empty;
            var skip = new HashSet<string>(skipRaw.Split(new[] { ',' },
                StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()));
            var results = new List<StepResult>();
            bool allOk = true;
            var total = Stopwatch.StartNew();
            foreach (var step in steps)
            {
                if (skip.Contains(step))
                {
                    results.Add(new StepResult { Step = step, Skipped = true, Ok = true });
                    continue;
                }
                var r = RunOne(step);
                results.Add(r);
                if (!r.Ok) allOk = false;
            }
            WriteRunJson(results, allOk, total.ElapsedMilliseconds, "verify-bundle.json");
            Debug.Log("[PipelineSteps] VerifyBundle " + (allOk ? "PASSED." : "FAILED."));
            EditorApplication.Exit(allOk ? 0 : 1);
        }

        static void WriteRunJson(List<StepResult> results, bool allOk, long totalMs, string fileName)
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("{\"verdict\":\"").Append(allOk ? "pass" : "fail")
                  .Append("\",\"duration_ms\":").Append(totalMs).Append(",\"steps\":[");
                for (int i = 0; i < results.Count; i++)
                {
                    var r = results[i];
                    if (i > 0) sb.Append(',');
                    sb.Append("{\"step\":\"").Append(JsonEscape(r.Step))
                      .Append("\",\"ok\":").Append(r.Ok ? "true" : "false")
                      .Append(",\"skipped\":").Append(r.Skipped ? "true" : "false")
                      .Append(",\"duration_ms\":").Append(r.DurationMs)
                      .Append(",\"error\":");
                    if (r.Error == null) sb.Append("null");
                    else sb.Append('"').Append(JsonEscape(r.Error)).Append('"');
                    sb.Append('}');
                }
                sb.Append("]}");
                string dir = Path.Combine(Directory.GetParent(UnityEngine.Application.dataPath).FullName, "Logs");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, fileName), sb.ToString());
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PipelineSteps] Could not write " + fileName + ": " + e.Message);
            }
        }

        static string JsonEscape(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            var sb = new StringBuilder(s.Length + 16);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        // Duplicated from Pipeline.ReportShaderErrors (a lambda there; Pipeline.cs
        // carries uncommitted work and is not modified by tooling changes).
        /// <summary>
        /// C5 v6 staging: writes candidate golden vectors for the governed state structs to
        /// Artifacts. It NEVER touches Tools/boundary/a2/golden/** — that file is deny-listed
        /// and is appended only by the staged apply script under the operator's hand.
        /// </summary>
        static void EmitProtocolGoldenVectorsBody() =>
            UnityEngine.Debug.Log(
                "[EmitProtocolGoldenVectors] wrote " + ProtocolGoldenVectors.Emit());

        static void ReportShaderErrorsBody()
        {
            int broken = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Shader", new[] { "Assets/Shaders" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var shader = AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(path);
                if (shader == null) continue;
                var messages = ShaderUtil.GetShaderMessages(shader);
                if (messages == null || messages.Length == 0) continue;
                broken++;
                Debug.Log("[ShaderCheck] " + path + " — " + messages.Length + " message(s)");
                foreach (var m in messages)
                    Debug.Log(string.Format("[ShaderCheck]   {0}({1}): {2}",
                        string.IsNullOrEmpty(m.file) ? path : m.file, m.line, m.message));
            }
            Debug.Log("[ShaderCheck] Shaders with messages: " + broken);
        }
    }
}
