using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Proof capture made from the equipped vehicle prefabs at render time. Nothing is
    /// cloned into Assets, so these images cannot drift into a second source of truth.
    /// </summary>
    internal static class TeamVehicleScreenshotTool
    {
        const string Output = "Artifacts/team-identity/vehicles";
        const int Width = 800;
        const int Height = 500;

        static readonly (string Label, string Path)[] Vehicles =
        {
            ("shrike", "Assets/Resources/Prefabs/Vehicles/Vehicle_Shrike.prefab"),
            ("sparrow", "Assets/Resources/Prefabs/Vehicles/Vehicle_Sparrow.prefab"),
            ("havoc", "Assets/Resources/Prefabs/Vehicles/Vehicle_Havoc.prefab"),
            ("r35", "Assets/Resources/Prefabs/Vehicles/Vehicle_R35.prefab"),
        };

        [MenuItem("Let Gravity Wait/Vehicles/Capture Gale + Forge Vehicle Proof")]
        internal static void Run()
        {
            Directory.CreateDirectory(Output);
            GameObject cameraGo = new GameObject("TeamVehicleProofCamera");
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 42f;
            camera.aspect = (float)Width / Height;
            camera.nearClipPlane = .025f;
            camera.farClipPlane = 500f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.045f, .060f, .085f);
            camera.allowHDR = true;

            GameObject keyGo = Light("TeamVehicleProofKey", 1.65f,
                Color.white, new Vector3(38f, -38f, 0f));
            GameObject fillGo = Light("TeamVehicleProofFill", .72f,
                new Color(.50f, .68f, 1f), new Vector3(18f, 145f, 0f));

            try
            {
                foreach (var vehicle in Vehicles)
                    foreach (Team team in new[] { Team.Alpha, Team.Beta })
                        CaptureVehicle(camera, vehicle.Label, vehicle.Path, team);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(keyGo);
                UnityEngine.Object.DestroyImmediate(fillGo);
            }
            Debug.Log("[TeamVehicleProof] captured the four equipped vehicle prefabs " +
                      "for Gale and Forge to " + Output);
        }

        static GameObject Light(string name, float intensity, Color color,
                                Vector3 euler)
        {
            GameObject go = new GameObject(name);
            Light light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = intensity;
            light.color = color;
            go.transform.rotation = Quaternion.Euler(euler);
            return go;
        }

        static void CaptureVehicle(Camera camera, string label, string path, Team team)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) throw new InvalidOperationException("Missing " + path);
            GameObject instance = UnityEngine.Object.Instantiate(prefab);
            instance.name = "TeamVehicleProof_" + label;
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                foreach (Camera embedded in instance.GetComponentsInChildren<Camera>(true))
                    embedded.enabled = false;
                Health health = instance.GetComponent<Health>();
                VehicleRoot root = instance.GetComponent<VehicleRoot>();
                if (health == null || root == null)
                    throw new InvalidOperationException(label + " lacks Health/VehicleRoot");
                health.team = team;
                MethodInfo refresh = typeof(VehicleRoot).GetMethod(
                    "RefreshTeamVisual", BindingFlags.Instance | BindingFlags.NonPublic);
                refresh.Invoke(root, new object[] { true });

                Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true)
                    .Where(r => !(r is ParticleSystemRenderer) &&
                                !(r is TrailRenderer) && r.enabled).ToArray();
                if (renderers.Length == 0)
                    throw new InvalidOperationException(label + " has no renderers");
                Bounds bounds = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++)
                    bounds.Encapsulate(renderers[i].bounds);

                Vector3 direction = new Vector3(1f, .52f, 1f).normalized;
                float halfFov = camera.fieldOfView * .5f * Mathf.Deg2Rad;
                float distance = Mathf.Max(bounds.extents.magnitude * 1.28f /
                    Mathf.Tan(halfFov), 3f);
                camera.transform.position = bounds.center + direction * distance;
                camera.transform.LookAt(bounds.center);
                Capture(camera, Path.Combine(Output,
                    TeamUtil.DisplayName(team).ToLowerInvariant() + "_" + label + ".png"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        static void Capture(Camera camera, string path)
        {
            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 4
            };
            var texture = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            RenderTexture old = RenderTexture.active;
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            camera.targetTexture = null;
            RenderTexture.active = old;
            UnityEngine.Object.DestroyImmediate(texture);
            UnityEngine.Object.DestroyImmediate(rt);
        }
    }
}
