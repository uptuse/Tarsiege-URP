using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Exports the shipping sandbox's static collider broadphase bounds for the
    /// standalone E6 occlusion-cost model. The export is measurement input, not a
    /// replacement for Unity Physics: mesh and terrain shapes are deliberately
    /// represented by their world AABBs and must be confirmed in-engine.
    /// </summary>
    internal static class RelevancyGeometryExporter
    {
        internal const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";
        internal const string OutputPath = "Tools/relevancy/collider-aabbs.tsv";

        static readonly int[] StaticMapLayers =
        {
            0, GameLayers.BaseObject, GameLayers.Terrain,
        };

        readonly struct Row
        {
            internal readonly uint StableId;
            internal readonly string ColliderType;
            internal readonly Bounds Bounds;

            internal Row(uint stableId, string colliderType, Bounds bounds)
            {
                StableId = stableId;
                ColliderType = colliderType;
                Bounds = bounds;
            }
        }

        [MenuItem("Let Gravity Wait/Multiplayer/Export Relevancy Geometry")]
        public static void ExportInEditor() => Run();

        internal static void Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || scene.path != ScenePath)
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            var rows = new List<Row>();
            var ids = new HashSet<uint>();
            foreach ((string key, GameObject go) in
                     MapColliderIdentity.EnumerateColliderObjects(scene))
            {
                if (Array.IndexOf(StaticMapLayers, go.layer) < 0)
                    continue;

                Collider[] colliders = go.GetComponents<Collider>();
                if (colliders.Length != 1)
                    throw new InvalidOperationException(
                        key + ": expected exactly one static Collider, found " +
                        colliders.Length + ".");

                Collider collider = colliders[0];
                Bounds bounds = collider.bounds;
                if (!Finite(bounds.min) || !Finite(bounds.max) ||
                    bounds.size.x <= 0f || bounds.size.y <= 0f ||
                    bounds.size.z <= 0f)
                    throw new InvalidOperationException(
                        key + ": collider has non-finite or empty world bounds.");

                uint stableId = MapColliderIdentity.StableId(key);
                if (!ids.Add(stableId))
                    throw new InvalidOperationException(
                        "duplicate stable collider id " + stableId + ".");

                rows.Add(new Row(stableId, collider.GetType().Name, bounds));
            }

            if (rows.Count == 0)
                throw new InvalidOperationException(
                    "No static collider bounds found in " + ScenePath + ".");

            rows.Sort((left, right) => left.StableId.CompareTo(right.StableId));
            string output = BuildOutput(rows);
            string absolute = Path.Combine(
                Forge.ProjectRoot,
                OutputPath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(absolute));
            bool changed = !File.Exists(absolute) ||
                           File.ReadAllText(absolute).Replace("\r\n", "\n") != output;
            if (changed)
                File.WriteAllText(absolute, output, new UTF8Encoding(false));

            Debug.Log("[RelevancyGeometry] " + rows.Count +
                      " static collider AABBs exported to " + OutputPath +
                      (changed ? " (rewritten)." : " (unchanged)."));
        }

        static string BuildOutput(List<Row> rows)
        {
            var text = new StringBuilder();
            text.Append("# schema=1\n");
            text.Append("# source=").Append(ScenePath).Append("\n");
            text.Append("# representation=world-aabb broadphase-only; confirm in Unity Physics\n");
            text.Append("stable_id\tcollider_type\tmin_x\tmin_y\tmin_z\tmax_x\tmax_y\tmax_z\n");
            foreach (Row row in rows)
            {
                Vector3 min = row.Bounds.min;
                Vector3 max = row.Bounds.max;
                text.Append(row.StableId).Append('\t')
                    .Append(row.ColliderType).Append('\t')
                    .Append(F(min.x)).Append('\t')
                    .Append(F(min.y)).Append('\t')
                    .Append(F(min.z)).Append('\t')
                    .Append(F(max.x)).Append('\t')
                    .Append(F(max.y)).Append('\t')
                    .Append(F(max.z)).Append('\n');
            }
            return text.ToString();
        }

        static bool Finite(Vector3 value) =>
            !(float.IsNaN(value.x) || float.IsInfinity(value.x) ||
              float.IsNaN(value.y) || float.IsInfinity(value.y) ||
              float.IsNaN(value.z) || float.IsInfinity(value.z));

        static string F(float value) =>
            value.ToString("R", CultureInfo.InvariantCulture);
    }
}
