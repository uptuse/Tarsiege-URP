#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    internal static class WorldBoundaryForge
    {
        const string RootName = "WorldBoundary";
        const string MeshPath = "Assets/Meshes/Environment/world_boundary_field.asset";
        const string PatchMeshPath = "Assets/Meshes/Environment/world_boundary_rubber_patch.asset";
        const string MaterialPath = "Assets/Materials/M_WorldBoundaryForceField.mat";
        const float MinimumCoordinate = 596f;
        const float MaximumCoordinate = 3500f;
        const float Bottom = -100f;
        const float Top = 1150f;

        [MenuItem("Let Gravity Wait/World/Forge Playable Boundary")]
        internal static void Run()
        {
            Shader shader = Shader.Find("Tarsiege/WorldBoundaryForceField");
            if (shader == null)
                throw new System.InvalidOperationException("Tarsiege/WorldBoundaryForceField shader missing.");

            Forge.EnsureFolder("Assets/Meshes/Environment");

            var material = new Material(shader)
            {
                name = "M_WorldBoundaryForceField",
                enableInstancing = true
            };
            material.SetColor("_FieldColor", new Color(0.055f, 0.82f, 1.7f, 1f));
            material.SetFloat("_IdleAlpha", 0.0045f);
            material.SetFloat("_HitDuration", 1.1f);
            material.SetVector("_HitNormal", Vector3.forward);
            material.SetFloat("_ImpactStrength", 1f);
            material.SetFloat("_PatchMode", 0f);
            material = Forge.CreateAsset(material, MaterialPath);

            Mesh mesh = Forge.CreateAsset(BuildWallMesh(), MeshPath);
            Mesh patchMesh = Forge.CreateAsset(BuildPatchMesh(), PatchMeshPath);

            var staleRoots = new List<GameObject>();
            foreach (Transform candidate in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include))
                if (candidate.name == RootName && candidate.parent == null)
                    staleRoots.Add(candidate.gameObject);
            foreach (GameObject stale in staleRoots)
                Object.DestroyImmediate(stale);

            var root = new GameObject(RootName);
            var boundary = root.AddComponent<WorldBoundaryForceField>();
            boundary.center = new Vector2(2048f, 2048f);
            boundary.minimumCoordinate = MinimumCoordinate;
            boundary.maximumCoordinate = MaximumCoordinate;
            boundary.correctionSkin = 1f;
            boundary.maximumPenetration = 9f;
            boundary.maximumStretchSeconds = 0.14f;
            boundary.restitution = 0.82f;
            boundary.minimumReturnSpeed = 32f;
            boundary.hitDuration = 1.1f;
            boundary.remoteCueProximity = 20f;
            boundary.impactLightIntensity = 7.5f;

            var wall = new GameObject("ForceFieldSurface");
            wall.transform.SetParent(root.transform, false);
            wall.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = wall.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            renderer.allowOcclusionWhenDynamic = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            boundary.fieldRenderer = renderer;

            var patchRenderers = new Renderer[4];
            for (int i = 0; i < patchRenderers.Length; i++)
            {
                var patch = new GameObject("RubberNetPatch_" + i);
                patch.transform.SetParent(root.transform, false);
                patch.AddComponent<MeshFilter>().sharedMesh = patchMesh;
                var patchRenderer = patch.AddComponent<MeshRenderer>();
                patchRenderer.sharedMaterial = material;
                patchRenderer.shadowCastingMode = ShadowCastingMode.Off;
                patchRenderer.receiveShadows = false;
                patchRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                patchRenderer.allowOcclusionWhenDynamic = false;
                patchRenderer.lightProbeUsage = LightProbeUsage.Off;
                patchRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                patchRenderer.enabled = false;
                patchRenderers[i] = patchRenderer;
            }
            boundary.impactPatchRenderers = patchRenderers;

            EditorUtility.SetDirty(root);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            EditorSceneManager.SaveOpenScenes();
            AssetDatabase.SaveAssets();
            Debug.Log("[WorldBoundary] forged bounds 596..3500 with controlled penetration, rubber-net rebound, and four pooled impact patches.");
        }

        static Mesh BuildWallMesh()
        {
            var vertices = new List<Vector3>(16);
            var normals = new List<Vector3>(16);
            var uv = new List<Vector2>(16);
            var triangles = new List<int>(24);
            float length = MaximumCoordinate - MinimumCoordinate;

            AddWall(vertices, normals, uv, triangles,
                new Vector3(MinimumCoordinate, Bottom, MinimumCoordinate),
                new Vector3(MaximumCoordinate, Bottom, MinimumCoordinate),
                Vector3.forward, length);
            AddWall(vertices, normals, uv, triangles,
                new Vector3(MaximumCoordinate, Bottom, MaximumCoordinate),
                new Vector3(MinimumCoordinate, Bottom, MaximumCoordinate),
                Vector3.back, length);
            AddWall(vertices, normals, uv, triangles,
                new Vector3(MinimumCoordinate, Bottom, MaximumCoordinate),
                new Vector3(MinimumCoordinate, Bottom, MinimumCoordinate),
                Vector3.right, length);
            AddWall(vertices, normals, uv, triangles,
                new Vector3(MaximumCoordinate, Bottom, MinimumCoordinate),
                new Vector3(MaximumCoordinate, Bottom, MaximumCoordinate),
                Vector3.left, length);

            var mesh = new Mesh
            {
                name = "world_boundary_field",
                vertices = vertices.ToArray(),
                normals = normals.ToArray(),
                uv = uv.ToArray(),
                triangles = triangles.ToArray()
            };
            mesh.RecalculateBounds();
            return mesh;
        }

        static void AddWall(
            List<Vector3> vertices,
            List<Vector3> normals,
            List<Vector2> uv,
            List<int> triangles,
            Vector3 bottomA,
            Vector3 bottomB,
            Vector3 inwardNormal,
            float length)
        {
            int start = vertices.Count;
            Vector3 topA = new Vector3(bottomA.x, Top, bottomA.z);
            Vector3 topB = new Vector3(bottomB.x, Top, bottomB.z);
            vertices.Add(bottomA);
            vertices.Add(topA);
            vertices.Add(bottomB);
            vertices.Add(topB);
            normals.Add(inwardNormal);
            normals.Add(inwardNormal);
            normals.Add(inwardNormal);
            normals.Add(inwardNormal);
            uv.Add(new Vector2(0f, Bottom));
            uv.Add(new Vector2(0f, Top));
            uv.Add(new Vector2(length, Bottom));
            uv.Add(new Vector2(length, Top));
            triangles.Add(start);
            triangles.Add(start + 1);
            triangles.Add(start + 2);
            triangles.Add(start + 2);
            triangles.Add(start + 1);
            triangles.Add(start + 3);
        }
    

static Mesh BuildPatchMesh()
        {
            const int columns = 31;
            const int rows = 23;
            const float width = 150f;
            const float height = 110f;
            var vertices = new Vector3[columns * rows];
            var normals = new Vector3[vertices.Length];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[(columns - 1) * (rows - 1) * 6];

            for (int y = 0; y < rows; y++)
            {
                float v = y / (float)(rows - 1);
                for (int x = 0; x < columns; x++)
                {
                    float u = x / (float)(columns - 1);
                    int index = y * columns + x;
                    vertices[index] = new Vector3(
                        Mathf.Lerp(-width * 0.5f, width * 0.5f, u),
                        Mathf.Lerp(-height * 0.5f, height * 0.5f, v),
                        0f);
                    normals[index] = Vector3.forward;
                    uv[index] = new Vector2(u, v);
                }
            }

            int triangle = 0;
            for (int y = 0; y < rows - 1; y++)
            for (int x = 0; x < columns - 1; x++)
            {
                int a = y * columns + x;
                int b = a + 1;
                int c = a + columns;
                int d = c + 1;
                triangles[triangle++] = a;
                triangles[triangle++] = c;
                triangles[triangle++] = b;
                triangles[triangle++] = b;
                triangles[triangle++] = c;
                triangles[triangle++] = d;
            }

            var mesh = new Mesh
            {
                name = "world_boundary_rubber_patch",
                vertices = vertices,
                normals = normals,
                uv = uv,
                triangles = triangles
            };
            // Vertex displacement reaches 11.5 m normal to the authored plane.
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(width, height, 28f));
            return mesh;
        }
}
}
#endif
