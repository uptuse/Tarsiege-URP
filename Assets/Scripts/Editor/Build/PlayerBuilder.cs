using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using System;

namespace Tarsiege.EditorBuild
{
    /// <summary>Builds the standalone macOS player to Builds/Tarsiege.app.</summary>
    public static class PlayerBuilder
    {
        public static void Run()
        {
            try
            {
                string location = CommandLineValue("-buildPath") ?? "Builds/Tarsiege.app";
                var options = new BuildPlayerOptions
                {
                    scenes = new[] { "Assets/Scenes/TarsiegeSandbox.unity" },
                    locationPathName = location,
                    target = BuildTarget.StandaloneOSX,
                    options = BuildOptions.None
                };
                BuildReport report = BuildPipeline.BuildPlayer(options);
                if (report.summary.result != BuildResult.Succeeded)
                {
                    Debug.LogError($"[Build] FAILED: {report.summary.result}, errors {report.summary.totalErrors}");
                    EditorApplication.Exit(1);
                    return;
                }
                Debug.Log($"[Build] OK {location} " +
                          $"({report.summary.totalSize / (1024 * 1024)} MB, {report.summary.totalTime.TotalMinutes:F1} min)");
                EditorApplication.Exit(0);
            }
            catch (System.Exception e)
            {
                Debug.LogError("[Build] FAILED: " + e);
                EditorApplication.Exit(1);
            }
        }

        static string CommandLineValue(string flag)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            return null;
        }
    }
}
