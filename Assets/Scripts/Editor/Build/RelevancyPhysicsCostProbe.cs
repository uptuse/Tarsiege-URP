using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// E6 editor-side confirmation for the standalone broadphase model. Measures
    /// staggered 64-player Physics.Raycast work against the shipping sandbox.
    /// Editor measurements are conservative diagnostics, never dedicated-server
    /// release evidence.
    /// </summary>
    internal static class RelevancyPhysicsCostProbe
    {
        const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";
        const string OutputPath = "Tools/relevancy/unity-physics-cost.json";
        const int PlayerCount = 64;
        const int TickRate = 60;
        const int OcclusionRate = 10;
        const int BatchCount = TickRate / OcclusionRate;
        const int WarmupTicks = 30;
        const int SampleTicks = 360;
        const double P99BudgetMilliseconds = 2.0;

        [MenuItem("Let Gravity Wait/Multiplayer/Benchmark Relevancy Physics")]
        public static void Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || scene.path != ScenePath)
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            Vector3[] points = BuildPlayerPoints();
            List<(int observer, int target)>[] batches = BuildBatches();
            int mask = (1 << 0) |
                       (1 << GameLayers.BaseObject) |
                       (1 << GameLayers.Terrain);
            Physics.SyncTransforms();

            int hits = 0;
            for (int tick = 0; tick < WarmupTicks; tick++)
                hits += TraceBatch(points, batches[tick % BatchCount], mask);

            var samples = new double[SampleTicks];
            long beforeAllocation = GC.GetAllocatedBytesForCurrentThread();
            for (int tick = 0; tick < SampleTicks; tick++)
            {
                long start = Stopwatch.GetTimestamp();
                hits += TraceBatch(points, batches[tick % BatchCount], mask);
                long end = Stopwatch.GetTimestamp();
                samples[tick] =
                    (end - start) * 1000.0 / Stopwatch.Frequency;
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - beforeAllocation;

            Array.Sort(samples);
            double p50 = Percentile(samples, 0.50);
            double p95 = Percentile(samples, 0.95);
            double p99 = Percentile(samples, 0.99);
            double max = samples[samples.Length - 1];
            int minQueries = int.MaxValue;
            int maxQueries = 0;
            int totalQueries = 0;
            foreach (List<(int observer, int target)> batch in batches)
            {
                minQueries = Math.Min(minQueries, batch.Count);
                maxQueries = Math.Max(maxQueries, batch.Count);
                totalQueries += batch.Count;
            }

            string json = BuildJson(
                minQueries, maxQueries, totalQueries, hits, allocated,
                p50, p95, p99, max);
            string absolute = Path.Combine(
                Forge.ProjectRoot,
                OutputPath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(absolute));
            File.WriteAllText(absolute, json, new UTF8Encoding(false));

            Debug.Log("[RelevancyPhysics] 64-player staggered LOS: " +
                      minQueries + "-" + maxQueries + " raycasts/tick, p99=" +
                      F(p99) + " ms, budget=" + F(P99BudgetMilliseconds) +
                      " ms => " + (p99 <= P99BudgetMilliseconds ? "PASS" : "FAIL") +
                      ". Editor diagnostic written to " + OutputPath + ".");
        }

        static Vector3[] BuildPlayerPoints()
        {
            SpawnPoint[] spawns = UnityEngine.Object.FindObjectsByType<SpawnPoint>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (spawns.Length == 0)
                throw new InvalidOperationException(
                    "No SpawnPoint components found in " + ScenePath + ".");

            Array.Sort(spawns, (left, right) =>
                string.CompareOrdinal(StablePath(left.transform),
                                      StablePath(right.transform)));
            var points = new Vector3[PlayerCount];
            const float goldenAngle = 2.39996323f;
            for (int i = 0; i < points.Length; i++)
            {
                Vector3 origin = spawns[i % spawns.Length].transform.position;
                int ring = i / spawns.Length;
                float radius = 8f + ring * 13f;
                float angle = i * goldenAngle;
                points[i] = origin + new Vector3(
                    Mathf.Cos(angle) * radius,
                    1.6f + (i % 3) * 0.7f,
                    Mathf.Sin(angle) * radius);
            }
            return points;
        }

        static List<(int observer, int target)>[] BuildBatches()
        {
            var batches = new List<(int observer, int target)>[BatchCount];
            for (int i = 0; i < batches.Length; i++)
                batches[i] = new List<(int observer, int target)>(672);

            int ordinal = 0;
            for (int observer = 0; observer < PlayerCount; observer++)
            {
                for (int target = 0; target < PlayerCount; target++)
                {
                    if (observer == target) continue;
                    batches[ordinal % BatchCount].Add((observer, target));
                    ordinal++;
                }
            }
            return batches;
        }

        static int TraceBatch(
            Vector3[] points,
            List<(int observer, int target)> batch,
            int mask)
        {
            int hits = 0;
            for (int i = 0; i < batch.Count; i++)
            {
                (int observer, int target) pair = batch[i];
                Vector3 delta = points[pair.target] - points[pair.observer];
                float distance = delta.magnitude;
                if (distance <= 0.001f) continue;
                if (Physics.Raycast(
                        points[pair.observer],
                        delta / distance,
                        distance,
                        mask,
                        QueryTriggerInteraction.Ignore))
                    hits++;
            }
            return hits;
        }

        static string StablePath(Transform transform)
        {
            var parts = new Stack<string>();
            for (Transform current = transform;
                 current != null;
                 current = current.parent)
                parts.Push(current.name);
            return string.Join("/", parts);
        }

        static double Percentile(double[] sorted, double percentile)
        {
            int index = (int)Math.Ceiling(percentile * sorted.Length) - 1;
            return sorted[Math.Max(0, Math.Min(sorted.Length - 1, index))];
        }

        static string BuildJson(
            int minQueries,
            int maxQueries,
            int relations,
            int hits,
            long allocated,
            double p50,
            double p95,
            double p99,
            double max)
        {
            var text = new StringBuilder();
            text.Append("{\n");
            text.Append("  \"schema\": 1,\n");
            text.Append("  \"claim\": \"editor-diagnostic-not-release-evidence\",\n");
            text.Append("  \"scene\": \"").Append(ScenePath).Append("\",\n");
            text.Append("  \"unity_version\": \"")
                .Append(Application.unityVersion).Append("\",\n");
            text.Append("  \"platform\": \"")
                .Append(Application.platform).Append("\",\n");
            text.Append("  \"players\": ").Append(PlayerCount).Append(",\n");
            text.Append("  \"tick_rate_hz\": ").Append(TickRate).Append(",\n");
            text.Append("  \"occlusion_refresh_hz\": ")
                .Append(OcclusionRate).Append(",\n");
            text.Append("  \"observer_target_relations\": ")
                .Append(relations).Append(",\n");
            text.Append("  \"queries_per_tick_min\": ")
                .Append(minQueries).Append(",\n");
            text.Append("  \"queries_per_tick_max\": ")
                .Append(maxQueries).Append(",\n");
            text.Append("  \"warmup_ticks\": ").Append(WarmupTicks).Append(",\n");
            text.Append("  \"sample_ticks\": ").Append(SampleTicks).Append(",\n");
            text.Append("  \"hits_including_warmup\": ").Append(hits).Append(",\n");
            text.Append("  \"managed_allocated_bytes_during_samples\": ")
                .Append(allocated).Append(",\n");
            text.Append("  \"p50_ms\": ").Append(F(p50)).Append(",\n");
            text.Append("  \"p95_ms\": ").Append(F(p95)).Append(",\n");
            text.Append("  \"p99_ms\": ").Append(F(p99)).Append(",\n");
            text.Append("  \"max_ms\": ").Append(F(max)).Append(",\n");
            text.Append("  \"p99_budget_ms\": ")
                .Append(F(P99BudgetMilliseconds)).Append(",\n");
            text.Append("  \"verdict\": \"")
                .Append(p99 <= P99BudgetMilliseconds ? "pass" : "fail")
                .Append("\"\n");
            text.Append("}\n");
            return text.ToString();
        }

        static string F(double value) =>
            value.ToString("0.######", CultureInfo.InvariantCulture);
    }
}
