using System;
using System.IO;
using System.Reflection;
using MCPForUnity.Editor.Helpers;
using MCPForUnity.Editor.Tools;
using Newtonsoft.Json.Linq;
using Tarsiege.EditorBuild;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.McpTools
{
    /// <summary>
    /// Editor lease protocol (FABLE rule 5, mechanized). The lease file is
    /// .claude/editor-lease.json: {"owner": str, "acquired_at": unix, "expires_at": unix}.
    /// Mutating tools refuse to run without a live lease — the point is to
    /// force explicit single-writer coordination, not to authenticate callers.
    /// Shell twin: Tools/session/lease.sh.
    /// </summary>
    internal static class EditorLease
    {
        /// <summary>
        /// Steps that open scenes or rebuild assets must never run during a
        /// play session (the user may be play-testing in this editor).
        /// </summary>
        internal static string CheckNotPlaying()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return "Editor is in PLAY MODE (someone is play-testing). Mutating " +
                       "steps are refused until play mode ends.";
            return null;
        }

        internal static string ProjectRoot =>
            Directory.GetParent(Application.dataPath).FullName;

        internal static string LeasePath =>
            Path.Combine(ProjectRoot, ".claude", "editor-lease.json");

        /// <summary>Returns null when a live lease exists, else a refusal reason.</summary>
        internal static string CheckHeld(out string owner)
        {
            owner = null;
            try
            {
                if (!File.Exists(LeasePath))
                    return "No editor lease held (.claude/editor-lease.json absent). " +
                           "Acquire one first: Tools/session/lease.sh acquire --owner <you>";
                var lease = JObject.Parse(File.ReadAllText(LeasePath));
                owner = lease.Value<string>("owner");
                long expires = lease.Value<long?>("expires_at") ?? 0;
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (expires > 0 && now > expires)
                    return "Editor lease expired at " + expires + " (owner '" + owner +
                           "'). Re-acquire: Tools/session/lease.sh acquire --owner <you>";
                return null;
            }
            catch (Exception e)
            {
                return "Editor lease unreadable: " + e.Message;
            }
        }
    }

    /// <summary>
    /// Shared reflective reader for the editor console (internal LogEntries
    /// API). Defensive throughout: any surprise returns partial data rather
    /// than throwing at the tool caller.
    /// </summary>
    internal static class ConsoleReader
    {
        internal static System.Collections.Generic.List<string> ReadAll(int maxEntries)
        {
            var lines = new System.Collections.Generic.List<string>();
            var editorAsm = typeof(EditorApplication).Assembly;
            var logEntriesType = editorAsm.GetType("UnityEditor.LogEntries");
            var logEntryType = editorAsm.GetType("UnityEditor.LogEntry");
            if (logEntriesType == null || logEntryType == null) return lines;
            var start = logEntriesType.GetMethod("StartGettingEntries",
                BindingFlags.Public | BindingFlags.Static);
            var end = logEntriesType.GetMethod("EndGettingEntries",
                BindingFlags.Public | BindingFlags.Static);
            var getEntry = logEntriesType.GetMethod("GetEntryInternal",
                BindingFlags.Public | BindingFlags.Static);
            var messageField = logEntryType.GetField("message")
                               ?? logEntryType.GetField("condition");
            if (start == null || end == null || getEntry == null || messageField == null)
                return lines;
            int count = (int)start.Invoke(null, null);
            try
            {
                object entry = Activator.CreateInstance(logEntryType);
                int limit = Math.Min(count, maxEntries);
                for (int i = 0; i < limit; i++)
                {
                    getEntry.Invoke(null, new[] { (object)i, entry });
                    if (messageField.GetValue(entry) is string message &&
                        !string.IsNullOrEmpty(message))
                        lines.Add(message);
                }
            }
            finally
            {
                end.Invoke(null, null);
            }
            return lines;
        }

        internal static string FirstLine(string message)
        {
            int nl = message.IndexOf('\n');
            return nl > 0 ? message.Substring(0, nl) : message;
        }
    }

    /// <summary>
    /// tarsiege_compile_settle — the MCP_VALIDATION "log-based compile
    /// settling" as code. Cheap status probe; poll it after refresh_unity or
    /// any script change until settled=true, then act on compile_failed /
    /// first_error. Read-only: no lease required.
    /// </summary>
    [McpForUnityTool("tarsiege_compile_settle",
        Description = "Tarsiege: report whether the editor has settled after a script change " +
                      "(compiling/updating flags, compile failure, first CS error from the console).")]
    public static class CompileSettleTool
    {
        public static object HandleCommand(JObject @params)
        {
            bool compiling = EditorApplication.isCompiling;
            bool updating = EditorApplication.isUpdating;
            bool failed = EditorUtility.scriptCompilationFailed;
            string firstError = null;
            string reflectionNote = null;
            try
            {
                firstError = FirstCompileErrorFromConsole();
            }
            catch (Exception e)
            {
                reflectionNote = "console reflection failed: " + e.Message;
            }
            return new SuccessResponse("compile status", new
            {
                settled = !compiling && !updating,
                is_compiling = compiling,
                is_updating = updating,
                compile_failed = failed,
                first_error = firstError,
                note = reflectionNote,
            });
        }

        static string FirstCompileErrorFromConsole()
        {
            foreach (var message in ConsoleReader.ReadAll(2000))
                if (message.Contains("error CS"))
                    return ConsoleReader.FirstLine(message);
            return null;
        }
    }

    /// <summary>
    /// tarsiege_smoke — SmokeRunner in the live editor with a fail-closed
    /// dirty-scene guard: RunSmoke OPENS the sandbox scene, which would stomp
    /// unsaved work in an interactively used editor. Requires the lease.
    /// Params: {"allow_scene_change": true} to proceed past a clean-but-
    /// different open scene; refuses outright when the open scene has unsaved
    /// modifications.
    /// </summary>
    [McpForUnityTool("tarsiege_smoke",
        Description = "Tarsiege: run the non-playmode smoke gate (Resources loads + scene wiring) " +
                      "in the live editor. Opens the sandbox scene — guarded against unsaved scene work.")]
    public static class SmokeTool
    {
        public static object HandleCommand(JObject @params)
        {
            bool allow = @params?.Value<bool?>("allow_scene_change") ?? false;
            string playProblem = EditorLease.CheckNotPlaying();
            if (playProblem != null)
                return new ErrorResponse("PLAY-MODE: " + playProblem);
            string leaseProblem = EditorLease.CheckHeld(out string owner);
            if (leaseProblem != null)
                return new ErrorResponse("LEASE: " + leaseProblem);
            var scene = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
            if (scene.isDirty)
                return new ErrorResponse(
                    "Active scene '" + scene.name + "' has UNSAVED changes; smoke would " +
                    "discard them. Save or discard in the editor first.");
            if (!allow && !scene.path.EndsWith("TarsiegeSandbox.unity"))
                return new ErrorResponse(
                    "Active scene is '" + scene.name + "', not the sandbox. Pass " +
                    "{allow_scene_change:true} to let smoke open TarsiegeSandbox.");
            var result = PipelineSteps.RunOne("RunSmoke");
            var smokeLines = new System.Collections.Generic.List<string>();
            foreach (var line in ConsoleReader.ReadAll(2000))
                if (line.Contains("[Smoke]"))
                    smokeLines.Add(ConsoleReader.FirstLine(line));
            var data = new
            {
                ok = result.Ok,
                duration_ms = result.DurationMs,
                error = result.Error,
                smoke_lines_tail = smokeLines.Count <= 25
                    ? smokeLines
                    : smokeLines.GetRange(smokeLines.Count - 25, 25),
                lease_owner = owner,
            };
            return result.Ok
                ? (object)new SuccessResponse("smoke passed", data)
                : new ErrorResponse("smoke FAILED", data);
        }
    }

    /// <summary>
    /// tarsiege_screenshot — run the full bookmarked screenshot sweep in the
    /// live editor (ScreenshotTool captures every bookmark at pinned EV) and
    /// report the produced files. Same scene guard as smoke.
    /// </summary>
    [McpForUnityTool("tarsiege_screenshot",
        Description = "Tarsiege: capture the bookmarked fixed-EV screenshot sweep in the live editor; " +
                      "returns produced file paths. Opens the sandbox scene — guarded like tarsiege_smoke.")]
    public static class ScreenshotSweepTool
    {
        public static object HandleCommand(JObject @params)
        {
            bool allow = @params?.Value<bool?>("allow_scene_change") ?? false;
            string playProblem = EditorLease.CheckNotPlaying();
            if (playProblem != null)
                return new ErrorResponse("PLAY-MODE: " + playProblem);
            string leaseProblem = EditorLease.CheckHeld(out string owner);
            if (leaseProblem != null)
                return new ErrorResponse("LEASE: " + leaseProblem);
            var scene = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
            if (scene.isDirty)
                return new ErrorResponse(
                    "Active scene '" + scene.name + "' has UNSAVED changes; refusing.");
            if (!allow && !scene.path.EndsWith("TarsiegeSandbox.unity"))
                return new ErrorResponse(
                    "Active scene is '" + scene.name + "'. Pass {allow_scene_change:true} " +
                    "to let the sweep open TarsiegeSandbox.");
            string shotsDir = Path.Combine(EditorLease.ProjectRoot, "Screenshots");
            DateTime before = DateTime.UtcNow;
            var result = PipelineSteps.RunOne("Screenshot");
            var produced = new System.Collections.Generic.List<string>();
            if (Directory.Exists(shotsDir))
                foreach (var f in Directory.GetFiles(shotsDir, "*.png",
                             SearchOption.AllDirectories))
                    if (File.GetLastWriteTimeUtc(f) >= before.AddSeconds(-5))
                        produced.Add(f);
            produced.Sort();
            var data = new { ok = result.Ok, duration_ms = result.DurationMs,
                             error = result.Error, produced, lease_owner = owner };
            return result.Ok
                ? (object)new SuccessResponse("screenshot sweep completed", data)
                : new ErrorResponse("screenshot sweep failed", data);
        }
    }

    /// <summary>
    /// tarsiege_console_triage — console → verdict. Dedupes by first line,
    /// classifies errors vs warnings, and applies the A2-008 allowlist-and-
    /// count rule from Tools/boundary/a2/evidence-baseline.tsv: a warning
    /// matching no row is NEW (fails); a matched row over max_count fails.
    /// Read-only: no lease required.
    /// </summary>
    [McpForUnityTool("tarsiege_console_triage",
        Description = "Tarsiege: dedupe + classify the editor console against the evidence-baseline " +
                      "allowlist (A2-008 allowlist-and-count). Returns unique errors, new warnings, " +
                      "over-count warnings, and a verdict.")]
    public static class ConsoleTriageTool
    {
        public static object HandleCommand(JObject @params)
        {
            int max = @params?.Value<int?>("count") ?? 2000;
            var lines = ConsoleReader.ReadAll(max);

            var errorCounts = new System.Collections.Generic.Dictionary<string, int>();
            var warnings = new System.Collections.Generic.List<string>();
            foreach (var raw in lines)
            {
                string first = ConsoleReader.FirstLine(raw);
                bool isError = first.Contains("error CS") || raw.Contains("Exception")
                               || first.StartsWith("[Forge] STEP FAILED")
                               || first.Contains("[Smoke] FAIL");
                bool isWarning = !isError && (first.Contains("warning CS")
                               || first.StartsWith("WARNING", StringComparison.OrdinalIgnoreCase)
                               || first.StartsWith("[Forge] Serialized property not found"));
                if (isError)
                    errorCounts[first] = errorCounts.TryGetValue(first, out int c) ? c + 1 : 1;
                else if (isWarning)
                    warnings.Add(first);
            }

            // evidence-baseline.tsv: severity \t max_count \t pattern \t note
            var rows = new System.Collections.Generic.List<(string pattern, int maxCount)>();
            string baselinePath = Path.Combine(EditorLease.ProjectRoot,
                "Tools", "boundary", "a2", "evidence-baseline.tsv");
            try
            {
                foreach (var line in File.ReadAllLines(baselinePath))
                {
                    if (line.StartsWith("#") || string.IsNullOrWhiteSpace(line)) continue;
                    var cols = line.Split('\t');
                    if (cols.Length >= 3 && cols[0].Trim() == "warning"
                        && int.TryParse(cols[1].Trim(), out int mc))
                        rows.Add((cols[2].Trim(), mc));
                }
            }
            catch (Exception e)
            {
                return new ErrorResponse("evidence-baseline.tsv unreadable (fail-closed): "
                                         + e.Message);
            }

            var knownCounts = new int[rows.Count];
            var newWarnings = new System.Collections.Generic.Dictionary<string, int>();
            foreach (var w in warnings)
            {
                int hit = -1;
                for (int i = 0; i < rows.Count; i++)
                    if (w.Contains(rows[i].pattern)) { hit = i; break; }
                if (hit >= 0) knownCounts[hit]++;
                else newWarnings[w] = newWarnings.TryGetValue(w, out int c) ? c + 1 : 1;
            }
            var overCount = new System.Collections.Generic.List<object>();
            for (int i = 0; i < rows.Count; i++)
                if (knownCounts[i] > rows[i].maxCount)
                    overCount.Add(new { pattern = rows[i].pattern,
                                        count = knownCounts[i], max = rows[i].maxCount });

            bool fail = errorCounts.Count > 0 || newWarnings.Count > 0 || overCount.Count > 0;
            var data = new
            {
                verdict = fail ? "fail" : "clean",
                unique_errors = errorCounts,
                new_warnings = newWarnings,
                over_count_warnings = overCount,
                scanned = lines.Count,
            };
            return fail
                ? (object)new ErrorResponse("console triage: FAIL", data)
                : new SuccessResponse("console triage: clean", data);
        }
    }

    /// <summary>
    /// tarsiege_preflight — one read-only call answering "is this editor in a
    /// state worth validating in": settle status, compile failure, console
    /// triage verdict, lease, step-table drift, active scene. The full
    /// validate (tests + red-set) is client-orchestrated per the
    /// mcp-validation skill because test jobs are async by design.
    /// </summary>
    [McpForUnityTool("tarsiege_preflight",
        Description = "Tarsiege: one read-only editor-state probe — compile settle, console triage " +
                      "verdict, lease status, PipelineSteps drift, active scene.")]
    public static class PreflightTool
    {
        public static object HandleCommand(JObject @params)
        {
            var settle = CompileSettleTool.HandleCommand(null);
            var triage = ConsoleTriageTool.HandleCommand(null);
            string leaseProblem = EditorLease.CheckHeld(out string owner);
            var drift = PipelineSteps.ValidateStepTable();
            var scene = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
            return new SuccessResponse("preflight", new
            {
                settle = (settle as SuccessResponse)?.Data,
                console = triage is SuccessResponse sr ? sr.Data : (triage as ErrorResponse)?.Data,
                lease_held = leaseProblem == null,
                lease_owner = owner,
                lease_problem = leaseProblem,
                step_table_drift = drift,
                active_scene = new { scene.name, scene.path, scene.isDirty },
            });
        }
    }

    /// <summary>
    /// tarsiege_forge_run — run any Pipeline step inside the live editor,
    /// without the batch Guard's EditorApplication.Exit. Requires the editor
    /// lease. Long steps (ForgeTerrain, ForgeCharacter) block the main thread
    /// for minutes — prefer the batch chain (Tools/forge.sh) for those.
    /// Params: {"step": "ForgeGameAssets"} or {"list": true}.
    /// </summary>
    [McpForUnityTool("tarsiege_forge_run",
        Description = "Tarsiege: run a named Pipeline forge step in the live editor " +
                      "(no editor exit). Pass {list:true} to enumerate steps. Requires the editor lease.")]
    public static class ForgeRunTool
    {
        public static object HandleCommand(JObject @params)
        {
            bool list = @params?.Value<bool?>("list") ?? false;
            if (list)
            {
                var drift = PipelineSteps.ValidateStepTable();
                return new SuccessResponse("step table", new
                {
                    steps = PipelineSteps.StepNames,
                    drift_missing = drift,
                });
            }

            string step = @params?.Value<string>("step");
            if (string.IsNullOrWhiteSpace(step))
                return new ErrorResponse("Required parameter 'step' missing (or pass {list:true}).");

            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return new ErrorResponse(
                    "Editor is compiling/updating; settle first (tarsiege_compile_settle).");

            string playProblem = EditorLease.CheckNotPlaying();
            if (playProblem != null)
                return new ErrorResponse("PLAY-MODE: " + playProblem);

            string leaseProblem = EditorLease.CheckHeld(out string owner);
            if (leaseProblem != null)
                return new ErrorResponse("LEASE: " + leaseProblem);

            var result = PipelineSteps.RunOne(step);
            var data = new
            {
                step = result.Step,
                ok = result.Ok,
                duration_ms = result.DurationMs,
                error = result.Error,
                lease_owner = owner,
            };
            return result.Ok
                ? (object)new SuccessResponse("step '" + step + "' completed", data)
                : new ErrorResponse("step '" + step + "' failed", data);
        }
    }
}
