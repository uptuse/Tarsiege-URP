#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Bakes a purely scenic alpine lake into the southern mountain collar. Its shoreline
    /// spans the complete south edge plus 700 m around both adjacent sides: about one third
    /// of the 16,384 m map perimeter. It has no collider and costs one tiny static draw.
    /// </summary>
    internal static class DistantGorgeLakeForge
    {
        const string RootName = "DistantSouthGorgeLake";
        const string MeshPath = "Assets/Meshes/Environment/DistantGorgeLake.asset";
        const string MaterialPath = "Assets/Materials/M_DistantGorgeWater.mat";
        const string NormalPath = "Assets/Textures/Environment/T_DistantGorgeWaterNormals.asset";
        const string ShaderName = "Tarsiege/DistantGorgeWater";
        const float WaterY = 285f;

        [MenuItem("Let Gravity Wait/World/Forge Distant Gorge Lake")]
        internal static void Run()
        {
            EnsureFolder("Assets/Meshes/Environment");
            EnsureFolder("Assets/Textures/Environment");
            Texture2D normalMap = BuildNormalMap();
            Material material = BuildMaterial(normalMap);
            Mesh mesh = BuildLakeMesh();
            Place(mesh, material);

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            EditorSceneManager.SaveOpenScenes();
            Debug.Log("[DistantGorgeLake] baked southern collar lake: 5,496 m shoreline " +
                      "reach (~one-third perimeter), " + mesh.vertexCount +
                      " verts, no collider or shadows.");
        }

        static Material BuildMaterial(Texture2D normalMap)
        {
            Shader shader = Shader.Find(ShaderName);
            if (shader == null)
                throw new InvalidOperationException(ShaderName + " shader missing");

            Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                material = new Material(shader) { name = "M_DistantGorgeWater" };
                AssetDatabase.CreateAsset(material, MaterialPath);
            }
            else
            {
                material.shader = shader;
            }

            material.enableInstancing = true;
            material.SetColor("_DeepColor", new Color(0.012f, 0.072f, 0.102f, 1f));
            material.SetColor("_ShallowColor", new Color(0.045f, 0.225f, 0.255f, 1f));
            material.SetColor("_ReflectionColor", new Color(0.335f, 0.49f, 0.58f, 1f));
            material.SetColor("_FoamColor", new Color(0.50f, 0.63f, 0.64f, 1f));
            material.SetFloat("_RippleScale", 0.0045f);
            material.SetFloat("_RippleSpeed", 0.08f);
            material.SetFloat("_RippleStrength", 0.24f);
            material.SetFloat("_FresnelStrength", 0.78f);
            material.SetFloat("_SunGlint", 0.48f);
            material.SetFloat("_Roughness", 0.24f);
            material.SetFloat("_ColorVariation", 0.055f);
            material.SetTexture("_NormalMap", normalMap);
            material.SetFloat("_NormalTiling", 0.0105f);
            material.SetFloat("_NormalStrength", 0.46f);
            material.SetFloat("_NormalSpeed", 0.055f);
            EditorUtility.SetDirty(material);
            return material;
        }

        static Texture2D BuildNormalMap()
        {
            const int size = 256;
            var generated = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
            {
                name = "T_DistantGorgeWaterNormals",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 2
            };

            var pixels = new Color[size * size];
            // Integer-frequency waves make every edge tile perfectly. Combining six
            // non-parallel octaves produces natural capillary detail without paying for
            // procedural noise in every water pixel at runtime.
            int[] waveX = { 3, 1, 5, 8, 13, 21 };
            int[] waveY = { 1, -4, 3, -5, 8, -13 };
            float[] amplitude = { 0.70f, 0.56f, 0.31f, 0.19f, 0.11f, 0.065f };
            float[] phase = { 0.2f, 1.7f, 2.9f, 4.1f, 0.9f, 5.2f };
            const float twoPi = Mathf.PI * 2f;

            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float dx = 0f;
                    float dy = 0f;
                    for (int wave = 0; wave < waveX.Length; wave++)
                    {
                        float angle = twoPi * (waveX[wave] * u + waveY[wave] * v) + phase[wave];
                        float derivative = Mathf.Cos(angle) * amplitude[wave];
                        dx += derivative * waveX[wave];
                        dy += derivative * waveY[wave];
                    }

                    Vector2 slope = Vector2.ClampMagnitude(new Vector2(dx, dy) * 0.055f, 0.92f);
                    pixels[y * size + x] = new Color(slope.x * 0.5f + 0.5f,
                                                         slope.y * 0.5f + 0.5f, 0f, 1f);
                }
            }

            generated.SetPixels(pixels);
            generated.Apply(true, false);

            Texture2D asset = AssetDatabase.LoadAssetAtPath<Texture2D>(NormalPath);
            if (asset == null)
            {
                AssetDatabase.CreateAsset(generated, NormalPath);
                asset = generated;
            }
            else
            {
                EditorUtility.CopySerialized(generated, asset);
                UnityEngine.Object.DestroyImmediate(generated);
                EditorUtility.SetDirty(asset);
            }
            return asset;
        }

        static Mesh BuildLakeMesh()
        {
            const float mapSize = 4096f;
            // Keep a substantial dry collar between playable terrain and the lake. The old
            // 24 m seam was technically outside the Terrain but read as water painted onto
            // land from altitude; 320 m makes the separation unmistakable.
            const float seamInset = 320f;
            const float sideWrap = 700f;
            const int sideSamples = 12;
            const int cornerSamples = 13;
            const int southSamples = 65;

            var vertices = new List<Vector3>(240);
            var normals = new List<Vector3>(240);
            var uv = new List<Vector2>(240);
            int sampleIndex = 0;

            // Begin partway up the west edge and widen toward the southwest corner. The
            // coincident first pair gives the water a natural tapered terminus rather than
            // an artificial straight cut across the collar.
            for (int i = 0; i < sideSamples; i++)
            {
                float t = i / (float)(sideSamples - 1);
                float z = Mathf.Lerp(sideWrap, 0f, t);
                float depth = Mathf.SmoothStep(0f, 930f, t);
                float wobble = Mathf.Sin(t * 8.7f) * 46f * t;
                AddSample(vertices, normals, uv,
                    new Vector3(-seamInset, WaterY, z),
                    new Vector3(-seamInset - depth - wobble, WaterY, z), sampleIndex++);
            }

            // Round the southwest corner so the lake is one continuous body rather than
            // two rectangular strips meeting at a visible right angle.
            for (int i = 1; i < cornerSamples; i++)
            {
                float t = i / (float)(cornerSamples - 1);
                float angle = Mathf.Lerp(180f, 270f, t) * Mathf.Deg2Rad;
                Vector3 direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                float depth = 930f + Mathf.Sin(t * Mathf.PI) * 145f;
                AddSample(vertices, normals, uv,
                    direction * seamInset + Vector3.up * WaterY,
                    direction * depth + Vector3.up * WaterY, sampleIndex++);
            }

            // Carry the lake across the complete south edge. Its outer shoreline meanders
            // through the collar while the real generated hills break the surface into
            // coves, islands, and gorge walls.
            for (int i = 1; i < southSamples; i++)
            {
                float t = i / (float)(southSamples - 1);
                float x = Mathf.Lerp(0f, mapSize, t);
                float depth = 900f + Mathf.Sin(t * Mathf.PI * 3.1f + 0.4f) * 105f +
                              Mathf.Sin(t * Mathf.PI * 8.3f) * 42f;
                AddSample(vertices, normals, uv,
                    new Vector3(x, WaterY, -seamInset),
                    new Vector3(x, WaterY, -depth), sampleIndex++);
            }

            // Mirror the transition around the southeast corner.
            for (int i = 1; i < cornerSamples; i++)
            {
                float t = i / (float)(cornerSamples - 1);
                float angle = Mathf.Lerp(270f, 360f, t) * Mathf.Deg2Rad;
                Vector3 direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                float depth = 930f + Mathf.Sin(t * Mathf.PI) * 120f;
                Vector3 centre = new Vector3(mapSize, 0f, 0f);
                AddSample(vertices, normals, uv,
                    centre + direction * seamInset + Vector3.up * WaterY,
                    centre + direction * depth + Vector3.up * WaterY, sampleIndex++);
            }

            // Taper 700 m up the east edge. South plus both 700 m side wraps covers
            // 5,496 m / 16,384 m = 33.5% of the map perimeter.
            for (int i = 1; i < sideSamples; i++)
            {
                float t = i / (float)(sideSamples - 1);
                float z = Mathf.Lerp(0f, sideWrap, t);
                float depth = Mathf.SmoothStep(930f, 0f, t);
                float wobble = Mathf.Sin(t * 9.4f + 0.7f) * 38f * (1f - t);
                AddSample(vertices, normals, uv,
                    new Vector3(mapSize + seamInset, WaterY, z),
                    new Vector3(mapSize + seamInset + depth + wobble, WaterY, z),
                    sampleIndex++);
            }

            int pairCount = vertices.Count / 2;
            var triangles = new int[(pairCount - 1) * 6];
            int tri = 0;
            for (int row = 0; row < pairCount - 1; row++)
            {
                int a = row * 2;
                int b = a + 1;
                int c = a + 2;
                int d = a + 3;
                triangles[tri++] = a;
                triangles[tri++] = c;
                triangles[tri++] = b;
                triangles[tri++] = b;
                triangles[tri++] = c;
                triangles[tri++] = d;
            }

            var generated = new Mesh
            {
                name = "DistantGorgeLake",
                vertices = vertices.ToArray(),
                normals = normals.ToArray(),
                uv = uv.ToArray(),
                triangles = triangles
            };
            generated.RecalculateTangents();
            generated.RecalculateBounds();

            Mesh asset = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            if (asset == null)
            {
                AssetDatabase.CreateAsset(generated, MeshPath);
                asset = generated;
            }
            else
            {
                EditorUtility.CopySerialized(generated, asset);
                UnityEngine.Object.DestroyImmediate(generated);
                EditorUtility.SetDirty(asset);
            }
            return asset;
        }

        static void AddSample(List<Vector3> vertices, List<Vector3> normals, List<Vector2> uv,
                              Vector3 inner, Vector3 outer, int sampleIndex)
        {
            vertices.Add(inner);
            vertices.Add(outer);
            normals.Add(Vector3.up);
            normals.Add(Vector3.up);
            float v = sampleIndex * 0.18f;
            uv.Add(new Vector2(0f, v));
            uv.Add(new Vector2(1f, v));
        }

        static void Place(Mesh mesh, Material material)
        {
            var staleRoots = new List<GameObject>();
            foreach (Transform candidate in UnityEngine.Object.FindObjectsByType<Transform>(
                         FindObjectsInactive.Include))
            {
                if (candidate.parent == null && candidate.name == RootName)
                    staleRoots.Add(candidate.gameObject);
            }
            foreach (GameObject stale in staleRoots)
                UnityEngine.Object.DestroyImmediate(stale);

            var root = new GameObject(RootName);
            int skyLayer = LayerMask.NameToLayer("SkyObject");
            root.layer = skyLayer >= 0 ? skyLayer : 0;
            root.isStatic = false;

            var surface = new GameObject("WaterSurface");
            surface.transform.SetParent(root.transform, false);
            surface.layer = root.layer;
            surface.isStatic = false;
            surface.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = surface.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            renderer.allowOcclusionWhenDynamic = true;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            string folder = System.IO.Path.GetFileName(path);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, folder);
        }
    }
}
#endif
