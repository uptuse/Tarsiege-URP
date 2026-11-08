using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Reproducible batch-mode entry points for the Phase A1 development client and
    /// dedicated server. Each invocation builds one target and exits the Editor.
    /// </summary>
    public static class PlayerBuilder
    {
        const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";

        /// A development player carries the profiler, deep stack traces and unstripped
        /// debug logging, which costs real framerate — measurably so in the bot-populated
        /// sandbox. Every player a human plays must therefore be a RELEASE build, and
        /// development is opt-in: set TARSIEGE_DEV_BUILD=1 (or pass -development) when you
        /// actually want to attach a profiler. Builds before 2026-08-07 were unconditionally
        /// development because they only ever fed two-process smoke tests; the first human to
        /// play one on a laptop found it immediately.
        static bool DevelopmentRequested =>
            !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("TARSIEGE_DEV_BUILD"))
            || System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-development") >= 0;
        const string DefaultMacClientPath = "Builds/Mac/Let Gravity Wait.app";
        const string DefaultWindowsClientPath = "Builds/Windows64/LetGravityWait.exe";
        const string DefaultLinuxClientPath = "Builds/Linux64Client/LetGravityWaitClient";
        const string DefaultLinuxServerPath = "Builds/Linux64/LetGravityWaitServer";

        const string LinuxServerReportPath = "Builds/Logs/linux-server-buildreport.tsv";
        const string LinuxClientReportPath = "Builds/Logs/linux-client-buildreport.tsv";

        /// <summary>Backwards-compatible alias for the original macOS player build.</summary>
        public static void Run() => BuildMacClient();

        public static void BuildMacClient() => Build(
            BuildTarget.StandaloneOSX,
            StandaloneBuildSubtarget.Player,
            DefaultMacClientPath,
            "development client");

        public static void BuildLinuxClient() => Build(
            BuildTarget.StandaloneLinux64,
            StandaloneBuildSubtarget.Player,
            DefaultLinuxClientPath,
            "Linux development client");

        public static void BuildWindowsClient() => Build(
            BuildTarget.StandaloneWindows64,
            StandaloneBuildSubtarget.Player,
            DefaultWindowsClientPath,
            "Windows client");

        public static void BuildLinuxServer() => Build(
            BuildTarget.StandaloneLinux64,
            StandaloneBuildSubtarget.Server,
            DefaultLinuxServerPath,
            "dedicated server");

        [MenuItem("Let Gravity Wait/Build/Linux Dedicated Server (MCP)")]
        public static void BuildLinuxServerFromEditor()
        {
            // The MCP command transport has a shorter timeout than a clean player build.
            // Queue the work so ExecuteMenuItem can acknowledge immediately and cannot
            // retry the same destructive clean build while it is already in progress.
            EditorApplication.delayCall += () => Build(
                BuildTarget.StandaloneLinux64,
                StandaloneBuildSubtarget.Server,
                DefaultLinuxServerPath,
                "dedicated server",
                exitEditor: false);
        }

        [MenuItem("Let Gravity Wait/Build/Linux Client (MCP)")]
        public static void BuildLinuxClientFromEditor()
        {
            EditorApplication.delayCall += () => Build(
                BuildTarget.StandaloneLinux64,
                StandaloneBuildSubtarget.Player,
                DefaultLinuxClientPath,
                "Linux client",
                exitEditor: false);
        }

        [MenuItem("Let Gravity Wait/Build/Windows Client (MCP)")]
        public static void BuildWindowsClientFromEditor()
        {
            EditorApplication.delayCall += () => Build(
                BuildTarget.StandaloneWindows64,
                StandaloneBuildSubtarget.Player,
                DefaultWindowsClientPath,
                "Windows client",
                exitEditor: false);
        }

        /// <summary>
        /// Completes a server build started by Unity MCP's asynchronous build job.
        /// The job owns compilation; this method owns the fail-closed managed closure
        /// prune and the authoritative shipped-artifact report.
        /// </summary>
        public static void FinalizeLatestLinuxServerBuildFromMcp()
        {
            BuildReport report = BuildReport.GetLatestReport();
            if (report == null || report.summary.result != BuildResult.Succeeded ||
                report.summary.platform != BuildTarget.StandaloneLinux64 ||
                report.summary.GetSubtarget<StandaloneBuildSubtarget>() !=
                    StandaloneBuildSubtarget.Server)
                throw new InvalidOperationException(
                    "Latest Unity BuildReport is not a successful Linux dedicated server.");

            string location = Path.GetFullPath(report.summary.outputPath);
            List<string> pruned = PruneUnreachableServerPresentationClosure(location);
            WriteLinuxServerBuildReport(report, location, pruned);
        }

        public static void FinalizeLatestLinuxClientBuildFromMcp()
        {
            BuildReport report = BuildReport.GetLatestReport();
            if (report == null || report.summary.result != BuildResult.Succeeded ||
                report.summary.platform != BuildTarget.StandaloneLinux64 ||
                report.summary.GetSubtarget<StandaloneBuildSubtarget>() !=
                    StandaloneBuildSubtarget.Player)
                throw new InvalidOperationException(
                    "Latest Unity BuildReport is not a successful Linux client.");

            string location = Path.GetFullPath(report.summary.outputPath);
            WriteLinuxClientBuildReport(report, location);
        }

static void Build(BuildTarget target,
                          StandaloneBuildSubtarget subtarget,
                          string defaultPath,
                          string label,
                          bool exitEditor = true)
        {
            StandaloneBuildSubtarget previousSubtarget =
                EditorUserBuildSettings.standaloneBuildSubtarget;
            bool isDedicatedServer = subtarget == StandaloneBuildSubtarget.Server;
            ManagedStrippingLevel previousServerStripping = ManagedStrippingLevel.Disabled;
            bool restoreServerStripping = false;
            int exitCode = 1;

            try
            {
                if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, target))
                    throw new InvalidOperationException(
                        $"Unity build support for {target} is not installed.");

                string location = ResolveProjectPath(
                    CommandLineValue("-buildPath") ?? defaultPath);
                string parent = Path.GetDirectoryName(location);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                EditorUserBuildSettings.standaloneBuildSubtarget = subtarget;
                if (isDedicatedServer)
                {
                    DeleteExistingLinuxServerOutput(location);
                    previousServerStripping = PlayerSettings.GetManagedStrippingLevel(
                        UnityEditor.Build.NamedBuildTarget.Server);
                    if (previousServerStripping != ManagedStrippingLevel.High)
                    {
                        PlayerSettings.SetManagedStrippingLevel(
                            UnityEditor.Build.NamedBuildTarget.Server,
                            ManagedStrippingLevel.High);
                        restoreServerStripping = true;
                    }
                }

                var options = new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = location,
                    target = target,
                    targetGroup = BuildTargetGroup.Standalone,
                    subtarget = (int)subtarget,
                    options = (DevelopmentRequested ? BuildOptions.Development : BuildOptions.None)
                              | (isDedicatedServer ? BuildOptions.CleanBuildCache : BuildOptions.None)
                };
                BuildReport report = BuildPipeline.BuildPlayer(options);
                List<string> prunedManagedFiles = null;
                if (target == BuildTarget.StandaloneLinux64 && isDedicatedServer &&
                    report.summary.result == BuildResult.Succeeded)
                    prunedManagedFiles = PruneUnreachableServerPresentationClosure(location);
                if (target == BuildTarget.StandaloneLinux64 && isDedicatedServer)
                    WriteLinuxServerBuildReport(report, location, prunedManagedFiles);
                else if (target == BuildTarget.StandaloneLinux64 &&
                         subtarget == StandaloneBuildSubtarget.Player)
                    WriteLinuxClientBuildReport(report, location);
                if (report.summary.result != BuildResult.Succeeded)
                {
                    Debug.LogError($"[Build] FAILED: {report.summary.result}, errors {report.summary.totalErrors}");
                }
                else
                {
                    Debug.Log($"[Build] OK {label}: {location} " +
                              $"({report.summary.totalSize / (1024 * 1024)} MB, {report.summary.totalTime.TotalMinutes:F1} min)");
                    exitCode = 0;
                }
            }
            catch (System.Exception e)
            {
                Debug.LogError("[Build] FAILED: " + e);
            }
            finally
            {
                if (restoreServerStripping)
                    PlayerSettings.SetManagedStrippingLevel(
                        UnityEditor.Build.NamedBuildTarget.Server,
                        previousServerStripping);
                EditorUserBuildSettings.standaloneBuildSubtarget = previousSubtarget;
            }

            if (exitEditor) EditorApplication.Exit(exitCode);
        }

        static void DeleteExistingLinuxServerOutput(string location)
        {
            // BuildPipeline may retain unchanged managed libraries in an existing Linux
            // output and then report those stale files as current build inputs. A strip
            // gate must always measure a clean candidate, never an incremental directory.
            location = Path.GetFullPath(location);
            string root = Path.GetPathRoot(location);
            string parent = Path.GetDirectoryName(location);
            string name = Path.GetFileName(location);
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrEmpty(parent) ||
                string.Equals(location, root, StringComparison.Ordinal) ||
                string.Equals(parent, root, StringComparison.Ordinal) ||
                Directory.Exists(location))
                throw new InvalidOperationException(
                    "Refusing unsafe dedicated-server output cleanup target: " + location);
            RefuseReparsePointOrAncestor(location, parent);

            string[] generatedPaths =
            {
                location,
                location + "_Data",
                Path.Combine(parent, name + "_BurstDebugInformation_DoNotShip"),
                Path.Combine(parent, name + "_BackUpThisFolder_ButDontShipItWithYourGame"),
                Path.Combine(parent, "UnityPlayer.so"),
                Path.Combine(parent, "UnityCrashHandler64")
            };

            foreach (string path in generatedPaths)
            {
                string fullPath = Path.GetFullPath(path);
                if (!string.Equals(Path.GetDirectoryName(fullPath), parent,
                                   StringComparison.Ordinal) ||
                    string.IsNullOrWhiteSpace(Path.GetFileName(fullPath)))
                    throw new InvalidOperationException(
                        "Refusing non-sibling dedicated-server cleanup target: " + fullPath);
                RefuseReparsePointOrAncestor(fullPath, parent);
                if ((string.Equals(fullPath, location, StringComparison.Ordinal) ||
                     string.Equals(Path.GetFileName(fullPath), "UnityPlayer.so",
                                   StringComparison.Ordinal) ||
                     string.Equals(Path.GetFileName(fullPath), "UnityCrashHandler64",
                                   StringComparison.Ordinal)) && Directory.Exists(fullPath))
                    throw new InvalidOperationException(
                        "Refusing to recursively delete a server output file target: " +
                        fullPath);
                if (File.Exists(path) || Directory.Exists(path))
                    FileUtil.DeleteFileOrDirectory(fullPath);
            }
        }

        static void RefuseReparsePointOrAncestor(string target, string validatedParent)
        {
            if ((File.Exists(target) || Directory.Exists(target)) &&
                (File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException(
                    "Refusing symlink/reparse-point server cleanup target: " + target);

            string cursor = validatedParent;
            string root = Path.GetPathRoot(cursor);
            while (!string.IsNullOrEmpty(cursor))
            {
                if ((File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException(
                        "Refusing server cleanup through symlink/reparse-point ancestor: " +
                        cursor);
                if (string.Equals(cursor, root, StringComparison.Ordinal)) break;
                cursor = Path.GetDirectoryName(cursor);
            }
        }

        static List<string> PruneUnreachableServerPresentationClosure(string location)
        {
            // Unity ships two legacy/autoreferenced roots even when no server code uses
            // them: Cinemachine (which retains URP) and the UnityEngine facade (which
            // retains Video and Audio). Validate the complete closed component, then
            // remove its six optional payloads while retaining UnityEngine.dll: Mono
            // requires that compatibility facade during its initial assembly reload.
            // Fail before mutation if anything outside the component references it.
            var closure = new HashSet<string>(StringComparer.Ordinal)
            {
                "Unity.Cinemachine",
                "Unity.RenderPipeline.Universal.ShaderLibrary",
                "Unity.RenderPipelines.Universal.2D.Runtime",
                "Unity.RenderPipelines.Universal.Runtime",
                "UnityEngine",
                "UnityEngine.VideoModule",
                "UnityEngine.AudioModule"
            };

            string managedDirectory = location + "_Data/Managed";
            if (!Directory.Exists(managedDirectory))
                throw new InvalidOperationException(
                    "Dedicated-server managed output is unavailable: " + managedDirectory);

            string[] assemblies = Directory.GetFiles(managedDirectory, "*.dll");
            var pathsByName = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string path in assemblies)
            {
                string name = System.Reflection.AssemblyName.GetAssemblyName(path).Name;
                pathsByName[name] = path;
            }

            string[] missing = closure.Where(name => !pathsByName.ContainsKey(name))
                                      .OrderBy(name => name, StringComparer.Ordinal)
                                      .ToArray();
            if (missing.Length > 0)
                throw new InvalidOperationException(
                    "Expected server-prune assembly is absent before validation: " +
                    string.Join(", ", missing));

            var inbound = new List<string>();
            foreach (KeyValuePair<string, string> assembly in pathsByName)
            {
                if (closure.Contains(assembly.Key)) continue;
                System.Reflection.Assembly metadata =
                    System.Reflection.Assembly.ReflectionOnlyLoadFrom(assembly.Value);
                foreach (System.Reflection.AssemblyName reference in
                         metadata.GetReferencedAssemblies())
                {
                    if (closure.Contains(reference.Name))
                        inbound.Add(assembly.Key + " -> " + reference.Name);
                }
            }

            if (inbound.Count > 0)
                throw new InvalidOperationException(
                    "Refusing unsafe server managed-closure prune; retained references: " +
                    string.Join(", ", inbound.OrderBy(edge => edge, StringComparer.Ordinal)));

            var pruned = new List<string>();
            foreach (string name in closure.OrderBy(value => value, StringComparer.Ordinal))
            {
                if (name == "UnityEngine") continue;
                string path = pathsByName[name];
                File.Delete(path);
                pruned.Add(path);
            }

            Debug.Log("[Build] Pruned unreachable dedicated-server managed closure: " +
                      string.Join(", ", closure.Where(value => value != "UnityEngine")
                          .OrderBy(value => value, StringComparer.Ordinal)) +
                      "; retained mandatory compatibility facade UnityEngine.dll.");
            return pruned;
        }

        static void WriteLinuxServerBuildReport(BuildReport report, string location,
                                                IEnumerable<string> prunedManagedFiles)
        {
            BuildSummary summary = report.summary;
            string outputRoot = Path.GetDirectoryName(location);
            var lines = new List<string>
            {
                "schema\ttarsiege.server-build-report.v1",
                "summary\tresult\t" + Cell(summary.result.ToString()),
                "summary\tplatform\t" + Cell(summary.platform.ToString()),
                "summary\tsubtarget\t" +
                    Cell(summary.GetSubtarget<StandaloneBuildSubtarget>().ToString()),
                "summary\toutput_path\t" + Cell(summary.outputPath),
                "summary\tbuild_guid\t" + Cell(summary.guid.ToString()),
                "summary\tstarted_utc\t" + Cell(summary.buildStartedAt.ToUniversalTime().ToString("O")),
                "summary\tended_utc\t" + Cell(summary.buildEndedAt.ToUniversalTime().ToString("O")),
                "summary\ttotal_errors\t" + summary.totalErrors,
                "summary\ttotal_warnings\t" + summary.totalWarnings,
                "summary\ttotal_size_bytes\t" + summary.totalSize
            };

            StrippingInfo stripping = report.strippingInfo;
            if (stripping != null)
            {
                foreach (string module in stripping.includedModules.OrderBy(value => value,
                             StringComparer.Ordinal))
                {
                    lines.Add("module\t" + Cell(module));
                    foreach (string reason in stripping.GetReasonsForIncluding(module)
                                 .OrderBy(value => value, StringComparer.Ordinal))
                        lines.Add("module_reason\t" + Cell(module) + "\t" + Cell(reason));
                }
            }

            var prunedPaths = new HashSet<string>(
                prunedManagedFiles ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            foreach (BuildFile file in report.GetFiles()
                         .OrderBy(value => value.path, StringComparer.Ordinal))
            {
                if (File.Exists(file.path))
                    lines.Add("build_file\t" + Cell(file.role) + "\t" + file.size + "\t" +
                              Cell(file.path));
                else if (prunedPaths.Contains(file.path))
                    lines.Add("emitted_pruned_build_file\t" + Cell(file.role) + "\t" +
                              file.size + "\t" + Cell(file.path));
                else
                    lines.Add("missing_build_file\t" + Cell(file.role) + "\t" +
                              file.size + "\t" + Cell(file.path));
            }

            if (prunedManagedFiles != null)
            {
                foreach (string path in prunedManagedFiles.OrderBy(value => value,
                             StringComparer.Ordinal))
                    lines.Add("pruned_managed_file\tunreachable_closed_component\t" +
                              Cell(path));

                string compatibilityFacade = Path.Combine(
                    location + "_Data/Managed", "UnityEngine.dll");
                if (!File.Exists(compatibilityFacade))
                    throw new InvalidOperationException(
                        "Mandatory UnityEngine compatibility facade was not retained.");
                lines.Add("retained_closure_file\tcompatibility_facade\t" +
                          Cell(compatibilityFacade));
            }

            if (!string.IsNullOrEmpty(outputRoot) && Directory.Exists(outputRoot))
            {
                foreach (string path in Directory.GetFiles(
                             outputRoot, "*", SearchOption.AllDirectories)
                         .OrderBy(value => value, StringComparer.Ordinal))
                {
                    var info = new FileInfo(path);
                    lines.Add("artifact\t" + info.Length + "\t" +
                              Cell(Path.GetRelativePath(outputRoot, path)
                                  .Replace(Path.DirectorySeparatorChar, '/')));
                }
            }

            string reportPath = ResolveProjectPath(LinuxServerReportPath);
            string reportParent = Path.GetDirectoryName(reportPath);
            if (!string.IsNullOrEmpty(reportParent)) Directory.CreateDirectory(reportParent);
            string temporary = reportPath + ".tmp";
            File.WriteAllLines(temporary, lines);
            if (File.Exists(reportPath)) File.Delete(reportPath);
            File.Move(temporary, reportPath);
            Debug.Log("[Build] Wrote dedicated-server report: " + reportPath);
        }

        static void WriteLinuxClientBuildReport(BuildReport report, string location)
        {
            BuildSummary summary = report.summary;
            if (summary.result != BuildResult.Succeeded ||
                summary.platform != BuildTarget.StandaloneLinux64 ||
                summary.GetSubtarget<StandaloneBuildSubtarget>() !=
                    StandaloneBuildSubtarget.Player)
                throw new InvalidOperationException(
                    "Client report requires a successful StandaloneLinux64 Player BuildReport.");

            string outputRoot = Path.GetDirectoryName(location);
            if (string.IsNullOrEmpty(outputRoot) || !Directory.Exists(outputRoot) ||
                !File.Exists(location))
                throw new InvalidOperationException(
                    "Client report requires the live Linux client output.");

            var lines = new List<string>
            {
                "schema\ttarsiege.client-build-report.v1",
                "summary\tresult\t" + Cell(summary.result.ToString()),
                "summary\tplatform\t" + Cell(summary.platform.ToString()),
                "summary\tsubtarget\t" +
                    Cell(summary.GetSubtarget<StandaloneBuildSubtarget>().ToString()),
                "summary\toutput_path\t" + Cell(location),
                "summary\tbuild_guid\t" + Cell(summary.guid.ToString()),
                "summary\tstarted_utc\t" +
                    Cell(summary.buildStartedAt.ToUniversalTime().ToString("O")),
                "summary\tended_utc\t" +
                    Cell(summary.buildEndedAt.ToUniversalTime().ToString("O")),
                "summary\ttotal_errors\t" + summary.totalErrors,
                "summary\ttotal_warnings\t" + summary.totalWarnings,
                "summary\ttotal_size_bytes\t" + summary.totalSize
            };

            foreach (BuildFile file in report.GetFiles()
                         .OrderBy(value => value.path, StringComparer.Ordinal))
            {
                if (!File.Exists(file.path))
                    throw new InvalidOperationException(
                        "Client BuildReport file is missing: " + file.path);
                lines.Add("build_file\t" + Cell(file.role) + "\t" + file.size + "\t" +
                          Cell(file.path));
            }

            foreach (string path in Directory.GetFiles(
                         outputRoot, "*", SearchOption.AllDirectories)
                     .OrderBy(value => value, StringComparer.Ordinal))
            {
                var info = new FileInfo(path);
                lines.Add("artifact\t" + info.Length + "\t" +
                          Cell(Path.GetRelativePath(outputRoot, path)
                              .Replace(Path.DirectorySeparatorChar, '/')));
            }

            if (!lines.Any(line => line.StartsWith("artifact\t", StringComparison.Ordinal)))
                throw new InvalidOperationException(
                    "Client artifact inventory cannot be empty.");

            string reportPath = ResolveProjectPath(LinuxClientReportPath);
            string reportParent = Path.GetDirectoryName(reportPath);
            if (!string.IsNullOrEmpty(reportParent)) Directory.CreateDirectory(reportParent);
            string temporary = reportPath + ".tmp";
            File.WriteAllLines(temporary, lines);
            if (File.Exists(reportPath)) File.Delete(reportPath);
            File.Move(temporary, reportPath);
            Debug.Log("[Build] Wrote Linux-client report: " + reportPath);
        }

        static string Cell(string value)
        {
            if (string.IsNullOrEmpty(value)) return "-";
            return value.Replace("\\", "\\\\")
                        .Replace("\t", "\\t")
                        .Replace("\r", "\\r")
                        .Replace("\n", "\\n");
        }

        static string CommandLineValue(string flag)
        {
            string[] args = Environment.GetCommandLineArgs();
            string prefix = flag + "=";
            string value = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    value = args[i].Substring(prefix.Length);
                else if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase) &&
                         i + 1 < args.Length)
                    value = args[++i];
            }

            if (string.IsNullOrWhiteSpace(value)) return null;
            return value.Trim();
        }

        static string ResolveProjectPath(string path)
        {
            if (Path.IsPathRooted(path)) return Path.GetFullPath(path);
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.GetFullPath(Path.Combine(projectRoot, path));
        }






}
}
