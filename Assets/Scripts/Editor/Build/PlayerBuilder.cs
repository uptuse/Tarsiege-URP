using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using System;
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
        const string DefaultMacClientPath = "Builds/Mac/Tarsiege.app";
        const string DefaultLinuxClientPath = "Builds/Linux64Client/TarsiegeClient";
        const string DefaultLinuxServerPath = "Builds/Linux64/TarsiegeServer";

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

        public static void BuildLinuxServer() => Build(
            BuildTarget.StandaloneLinux64,
            StandaloneBuildSubtarget.Server,
            DefaultLinuxServerPath,
            "dedicated server");

        static void Build(BuildTarget target,
                          StandaloneBuildSubtarget subtarget,
                          string defaultPath,
                          string label)
        {
            StandaloneBuildSubtarget previousSubtarget =
                EditorUserBuildSettings.standaloneBuildSubtarget;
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
                var options = new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = location,
                    target = target,
                    targetGroup = BuildTargetGroup.Standalone,
                    subtarget = (int)subtarget,
                    options = BuildOptions.Development
                };
                BuildReport report = BuildPipeline.BuildPlayer(options);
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
                EditorUserBuildSettings.standaloneBuildSubtarget = previousSubtarget;
            }

            EditorApplication.Exit(exitCode);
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
