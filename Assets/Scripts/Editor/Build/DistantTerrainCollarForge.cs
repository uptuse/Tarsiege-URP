#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Bakes a cheap, world-static 3D terrain collar around the 4096 m playable Terrain.
    /// Eight independently culled sectors each carry 97/49/25 sample LODs. At LOD0 the
    /// entire collar is only 75,272 vertices / 147,456 triangles; a normal camera sees
    /// roughly two or three sectors. There is no runtime generation, collider, vegetation,
    /// motion vector, or realtime shadow work.
    /// </summary>
    internal static class DistantTerrainCollarForge
    {
        const string RootName = "DistantTerrainCollarPrototype";
        const string MeshDir = "Assets/Meshes/Environment/DistantTerrainPrototype/";
        const string MaterialPath = "Assets/Materials/M_DistantTerrainPrototype.mat";
        const string TerrainPath = "Assets/Settings/TarsiegeTerrain.asset";
        const string MacroLayerPath = "Assets/Settings/Layer_aerial_grass_rock.asset";
        const string RockLayerPath = "Assets/Settings/Layer_rock_face_03.asset";

        const float MapSize = 4096f;
        const float CollarDepth = 3000f;
        static readonly int[] LodResolution = { 97, 49, 25 };

        struct Massif
        {
            public float angle, halfWidth, height;
        }

        // Eight authored rear-range groups. Broad lobes overlap into long chains, but their
        // unequal crowns preserve identifiable silhouettes. This is deliberately art direction,
        // not uniform noise: a skyline needs memorable masses before it needs surface detail.
        static readonly Massif[] Massifs =
        {
            new Massif { angle=12f,  halfWidth=30f, height=2160f },
            new Massif { angle=57f,  halfWidth=26f, height=1640f },
            new Massif { angle=99f,  halfWidth=34f, height=2520f },
            new Massif { angle=148f, halfWidth=29f, height=1760f },
            new Massif { angle=193f, halfWidth=33f, height=2320f },
            new Massif { angle=238f, halfWidth=26f, height=1580f },
            new Massif { angle=281f, halfWidth=35f, height=2460f },
            new Massif { angle=329f, halfWidth=30f, height=1860f },
        };

        struct Sector
        {
            public string name;
            public float x0, x1, z0, z1;
        }

        static readonly Sector[] Sectors =
        {
            new Sector { name="North",     x0=0,           x1=MapSize,              z0=MapSize,      z1=MapSize+CollarDepth },
            new Sector { name="South",     x0=0,           x1=MapSize,              z0=-CollarDepth, z1=0 },
            new Sector { name="East",      x0=MapSize,     x1=MapSize+CollarDepth,  z0=0,            z1=MapSize },
            new Sector { name="West",      x0=-CollarDepth,x1=0,                    z0=0,            z1=MapSize },
            new Sector { name="NorthEast", x0=MapSize,     x1=MapSize+CollarDepth,  z0=MapSize,      z1=MapSize+CollarDepth },
            new Sector { name="NorthWest", x0=-CollarDepth,x1=0,                    z0=MapSize,      z1=MapSize+CollarDepth },
            new Sector { name="SouthEast", x0=MapSize,     x1=MapSize+CollarDepth,  z0=-CollarDepth, z1=0 },
            new Sector { name="SouthWest", x0=-CollarDepth,x1=0,                    z0=-CollarDepth, z1=0 },
        };

        [MenuItem("Let Gravity Wait/World/Prototype Distant Terrain Collar")]
        internal static void Run()
        {
            TerrainData terrain = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainPath);
            if (terrain == null)
                throw new InvalidOperationException("TerrainData missing at " + TerrainPath);

            Forge.EnsureFolder(MeshDir.TrimEnd('/'));
            Material material = CreateMaterial();

            var meshes = new Mesh[Sectors.Length, LodResolution.Length];
            for (int s = 0; s < Sectors.Length; s++)
            for (int l = 0; l < LodResolution.Length; l++)
            {
                Mesh generated = BuildSector(terrain, Sectors[s], LodResolution[l]);
                generated.name = "distant_" + Sectors[s].name.ToLowerInvariant() + "_lod" + l;
                string path = MeshDir + "distant_" + Sectors[s].name.ToLowerInvariant() +
                              "_lod" + l + ".asset";
                Mesh mainAsset = Forge.CreateAsset(generated, path);
                // Keep the stable main-asset GUID, but render a fresh persistent subasset. Unity
                // 6 can retain the main Mesh's old GPU buffer after CopySerialized even while its
                // CPU arrays and bounds are current. A newly constructed subasset has a fresh GPU
                // resource and still serializes through the same stable asset GUID.
                foreach (UnityEngine.Object existing in AssetDatabase.LoadAllAssetsAtPath(path))
                    if (existing is Mesh existingMesh && existingMesh != mainAsset)
                        UnityEngine.Object.DestroyImmediate(existingMesh, true);
                Mesh renderMesh = UnityEngine.Object.Instantiate(mainAsset);
                renderMesh.name = mainAsset.name + "_render";
                AssetDatabase.AddObjectToAsset(renderMesh, mainAsset);
                renderMesh.UploadMeshData(false);
                meshes[s, l] = renderMesh;
            }
            AssetDatabase.SaveAssets();

            Place(meshes, material);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            EditorSceneManager.SaveOpenScenes();
            Debug.Log("[DistantTerrain] prototype baked: 8 sectors, LOD 97/49/25, " +
                      "no colliders or shadows.");
        }

        static Material CreateMaterial()
        {
            Shader shader = Shader.Find("Tarsiege/DistantTerrainPrototype");
            if (shader == null)
                throw new InvalidOperationException("Tarsiege/DistantTerrainPrototype shader missing");

            var material = new Material(shader)
            {
                name = "M_DistantTerrainPrototype",
                enableInstancing = true
            };
            TerrainLayer macroLayer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(MacroLayerPath);
            if (macroLayer != null && macroLayer.diffuseTexture != null)
                material.SetTexture("_MacroTex", macroLayer.diffuseTexture);
            TerrainLayer rockLayer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(RockLayerPath);
            if (rockLayer != null && rockLayer.diffuseTexture != null)
                material.SetTexture("_RockTex", rockLayer.diffuseTexture);

            // Keep the 3D collar in the photographic panorama's restrained colour language.
            // These values are authored here as well as on the checked-in material so a future
            // re-forge cannot silently return the front range to saturated orange/green.
            material.SetColor("_TerrainOlive", new Color(0.205f, 0.215f, 0.155f, 1f));
            material.SetColor("_RockTaupe", new Color(0.34f, 0.315f, 0.29f, 1f));
            material.SetColor("_HighRock", new Color(0.31f, 0.335f, 0.385f, 1f));
            material.SetColor("_ShadowBlue", new Color(0.48f, 0.58f, 0.70f, 1f));
            material.SetColor("_HazeColor", new Color(0.40f, 0.485f, 0.585f, 1f));
            material.SetColor("_BoundaryFogColor", new Color(0.40f, 0.47f, 0.56f, 1f));
            material.SetFloat("_PaletteStrength", 0.90f);
            material.SetFloat("_ShadowStrength", 0.44f);
            material.SetFloat("_AerialStrength", 0.78f);
            material.SetFloat("_BoundaryFogStrength", 0.32f);
            return Forge.CreateAsset(material, MaterialPath);
        }

        static Mesh BuildSector(TerrainData terrain, Sector sector, int resolution)
        {
            int count = resolution * resolution;
            var vertices = new Vector3[count];
            var uv = new Vector2[count];
            var triangles = new int[(resolution - 1) * (resolution - 1) * 6];

            for (int z = 0; z < resolution; z++)
            {
                float v = z / (float)(resolution - 1);
                float worldZ = Mathf.Lerp(sector.z0, sector.z1, v);
                for (int x = 0; x < resolution; x++)
                {
                    float u = x / (float)(resolution - 1);
                    float worldX = Mathf.Lerp(sector.x0, sector.x1, u);
                    int i = z * resolution + x;
                    vertices[i] = new Vector3(worldX, SampleHeight(terrain, worldX, worldZ), worldZ);
                    uv[i] = new Vector2(worldX / 512f, worldZ / 512f);
                }
            }

            int t = 0;
            for (int z = 0; z < resolution - 1; z++)
            for (int x = 0; x < resolution - 1; x++)
            {
                int a = z * resolution + x;
                int b = a + 1;
                int c = a + resolution;
                int d = c + 1;
                triangles[t++] = a; triangles[t++] = c; triangles[t++] = b;
                triangles[t++] = b; triangles[t++] = c; triangles[t++] = d;
            }

            var mesh = new Mesh
            {
                name = "distant_" + sector.name.ToLowerInvariant() + "_" + resolution,
                indexFormat = count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                vertices = vertices,
                uv = uv,
                triangles = triangles
            };
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();

            Vector3[] normals = mesh.normals;
            var colors = new Color[count];
            for (int z = 0; z < resolution; z++)
            for (int x = 0; x < resolution; x++)
            {
                int i = z * resolution + x;
                float reliefShadow = BakeReliefShadow(vertices, resolution, x, z, sector);
                colors[i] = VertexColor(vertices[i], normals[i], reliefShadow);
            }
            mesh.colors = colors;
            mesh.RecalculateBounds();
            // Keep CPU data until the generated Mesh has been copied into its persistent
            // asset. UploadMeshData(true) here makes CopySerialized persist an empty mesh.
            return mesh;
        }

        static float SampleHeight(TerrainData terrain, float x, float z)
        {
            float nearestX = Mathf.Clamp(x, 0f, MapSize);
            float nearestZ = Mathf.Clamp(z, 0f, MapSize);
            float dx = x - nearestX;
            float dz = z - nearestZ;
            float outside = Mathf.Sqrt(dx * dx + dz * dz);

            float edge = terrain.GetInterpolatedHeight(nearestX / MapSize, nearestZ / MapSize);
            if (outside < 0.01f) return edge;

            // Domain-warped 2D detail is retained for actual plan-view depth and parallax, but
            // it no longer owns the skyline. Random ridged noise around all 360 degrees made a
            // serrated enclosing wall; the authored angular massifs below own the large read.
            float warpX = (Mathf.PerlinNoise((x + 810f) * 0.00042f, (z - 370f) * 0.00042f) - 0.5f) * 850f;
            float warpZ = (Mathf.PerlinNoise((x - 440f) * 0.00039f, (z + 920f) * 0.00039f) - 0.5f) * 850f;
            float wx = x + warpX;
            float wz = z + warpZ;

            float broad = Mathf.PerlinNoise((wx + 1200f) * 0.00024f, (wz - 800f) * 0.00024f);
            float ridgeA = Ridged(wx, wz, 0.00066f, 113f, 791f);
            float ridgeC = Ridged(wx, wz, 0.0026f, 361f, 149f);
            float detail = Mathf.PerlinNoise((wx - 220f) * 0.0032f, (wz + 610f) * 0.0032f);

            float angle = Mathf.Repeat(Mathf.Atan2(z - MapSize * 0.5f,
                                                   x - MapSize * 0.5f) * Mathf.Rad2Deg, 360f);
            float hero = MassifProfile(angle);
            float foregroundHero = ForegroundGapProfile(angle);
            // The rear ridge meanders in plan view, so strafing along the boundary produces
            // parallax instead of revealing one perfectly circular band.
            float angleRad = angle * Mathf.Deg2Rad;
            float ridgeDistance = 1820f + Mathf.Sin(angleRad * 3f + 0.7f) * 210f +
                                  Mathf.Sin(angleRad * 5f - 1.1f) * 115f;
            float rearBand = Bell(outside, ridgeDistance, 690f);
            // Interstitial peaks occupy a genuinely closer plan-view band. They sit between
            // neighbouring rear massifs, so gaps gain a lower silhouette plus real parallax
            // instead of simply becoming wider shoulders on the same distant mountains.
            float foregroundDistance = ridgeDistance - 610f +
                                       Mathf.Sin(angleRad * 4f + 1.8f) * 95f;
            float foregroundBand = Bell(outside, foregroundDistance, 520f);
            float foothillBand = Bell(outside, 760f, 780f);

            float foothills = (50f + broad * 135f + detail * 38f) *
                              Smooth01((outside - 160f) / 1080f);
            float nearRange = foothillBand * Smooth01(hero / 520f) *
                              (75f + 125f * Mathf.Pow(ridgeA, 3.2f));
            float crownDetail = (broad - 0.5f) * 150f +
                                (Mathf.Pow(ridgeC, 3.5f) - 0.35f) * 105f;
            // A low, irregular rear chain joins the authored massifs. This closes the large
            // sky holes without turning the collar into a constant-height enclosing wall.
            float rearChain = rearBand * (72f + 92f * Mathf.Pow(ridgeA, 2.8f));
            float farRange = rearBand * Mathf.Max(0f, hero + crownDetail *
                                                   Smooth01(hero / 320f)) + rearChain;
            float foregroundDetail = (broad - 0.5f) * 105f +
                                     (Mathf.Pow(ridgeC, 2.8f) - 0.38f) * 74f;
            float foregroundRange = foregroundBand * Mathf.Max(0f,
                foregroundHero + foregroundDetail * Smooth01(foregroundHero / 280f));
            float generated = 42f + foothills + nearRange + foregroundRange + farRange;

            // Exactly matches the current terrain at the seam, with a wide enough blend that
            // a future boundary ridge can hide it without requiring that boundary to exist now.
            float seam = Smooth01((outside - 120f) / 1120f);
            return Mathf.Lerp(edge, generated, seam);
        }

        static float MassifProfile(float angle)
        {
            float result = 0f;
            for (int i = 0; i < Massifs.Length; i++)
            {
                Massif m = Massifs[i];
                float q = Mathf.Abs(Mathf.DeltaAngle(angle, m.angle)) / m.halfWidth;
                if (q >= 1f) continue;
                float lobe = Smooth01(1f - q);
                // One slow crown modulation gives every broad lobe shoulders without turning
                // its silhouette into the high-frequency saw teeth of the noise-only version.
                float crown = 0.86f + 0.14f * Mathf.Sin((angle - m.angle) *
                                                       Mathf.Deg2Rad * 11f + i * 1.7f);
                result = Mathf.Max(result, m.height * lobe * crown);
            }
            return result;
        }

        static float ForegroundGapProfile(float angle)
        {
            float result = 0f;
            for (int i = 0; i < Massifs.Length; i++)
            {
                Massif left = Massifs[i];
                Massif right = Massifs[(i + 1) % Massifs.Length];
                float signedGap = Mathf.DeltaAngle(left.angle, right.angle);
                float midpoint = Mathf.Repeat(left.angle + signedGap * 0.5f, 360f);
                float halfWidth = Mathf.Abs(signedGap) * 0.42f;
                float q = Mathf.Abs(Mathf.DeltaAngle(angle, midpoint)) / halfWidth;
                if (q >= 1f) continue;

                // Start from the neighbouring peaks' average, then reduce it to 52% so this
                // new layer fills their valley without competing with the doubled hero range.
                float averagedHeight = (left.height + right.height) * 0.5f;
                float lobe = Smooth01(1f - q);
                float asymmetricCrown = 0.82f + 0.18f * Mathf.Sin(
                    (angle - midpoint) * Mathf.Deg2Rad * 13f + i * 2.11f);
                result = Mathf.Max(result, averagedHeight * 0.52f * lobe * asymmetricCrown);
            }
            return result;
        }

        static float Ridged(float x, float z, float frequency, float ox, float oz)
        {
            float n = Mathf.PerlinNoise((x + ox) * frequency, (z + oz) * frequency);
            // Mathf.PerlinNoise can overshoot [0,1] by a tiny amount. Fractional powers
            // of the resulting negative ridge value become NaN and poison mesh bounds.
            return Mathf.Clamp01(1f - Mathf.Abs(n * 2f - 1f));
        }

        static float Bell(float x, float center, float width)
        {
            float q = (x - center) / width;
            return Mathf.Exp(-q * q);
        }

        static float Smooth01(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }

        static float BakeReliefShadow(Vector3[] vertices, int resolution, int x, int z,
                                      Sector sector)
        {
            // Trace a handful of heightfield samples toward a fixed low sun. The result is
            // stored in vertex colour, so broad ravines and overhang-like ridge lines survive
            // even on the unshadowed LOD meshes with zero runtime shadow-map cost.
            const float towardSunX = -0.78f;
            const float towardSunZ = 0.63f;
            const float sunSlope = 0.31f; // ~17 degree stylised sun elevation.
            int i = z * resolution + x;
            float sourceY = vertices[i].y;
            float dx = (sector.x1 - sector.x0) / (resolution - 1f);
            float dz = (sector.z1 - sector.z0) / (resolution - 1f);
            float gridStep = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz));
            float obstruction = 0f;
            for (int step = 1; step <= 12; step++)
            {
                float sx = x + towardSunX * step;
                float sz = z + towardSunZ * step;
                if (sx < 0f || sz < 0f || sx >= resolution - 1f || sz >= resolution - 1f)
                    break;
                int x0 = Mathf.FloorToInt(sx), z0 = Mathf.FloorToInt(sz);
                float fx = sx - x0, fz = sz - z0;
                float h00 = vertices[z0 * resolution + x0].y;
                float h10 = vertices[z0 * resolution + x0 + 1].y;
                float h01 = vertices[(z0 + 1) * resolution + x0].y;
                float h11 = vertices[(z0 + 1) * resolution + x0 + 1].y;
                float sampleY = Mathf.Lerp(Mathf.Lerp(h00, h10, fx),
                                           Mathf.Lerp(h01, h11, fx), fz);
                float distance = gridStep * step;
                obstruction = Mathf.Max(obstruction,
                    sampleY - sourceY - distance * sunSlope);
            }
            return Smooth01((obstruction - 4f) / 115f);
        }

        static Color VertexColor(Vector3 position, Vector3 normal, float reliefShadow)
        {
            float slope = 1f - Mathf.Clamp01(normal.y);
            float rock = Smooth01((slope - 0.18f) / 0.48f);
            float high = Smooth01((position.y - 930f) / 520f) * (1f - rock * 0.55f);
            float variation = Mathf.PerlinNoise((position.x + 91f) * 0.0017f,
                                                (position.z - 47f) * 0.0017f) - 0.5f;

            Color grass = new Color(0.27f, 0.31f, 0.23f);
            Color stone = new Color(0.39f, 0.37f, 0.34f);
            Color highStone = new Color(0.34f, 0.40f, 0.43f);
            Color c = Color.Lerp(grass, stone, rock);
            // High elevations stay bare, cool stone: no snow on this temperate map.
            c = Color.Lerp(c, highStone, high * 0.72f);
            c *= 1f + variation * 0.20f;
            // Cool, directional baked relief lines. This remains restrained enough that the
            // live sun still owns the large light read, but the far mesh no longer looks flat.
            c = Color.Lerp(c, c * new Color(0.62f, 0.72f, 0.86f), reliefShadow * 0.46f);
            c.a = 1f;
            // Mesh vertex colors are consumed as linear values by the shader. Converting
            // here a second time crushed the collar into a nearly black silhouette.
            return c;
        }

        static void Place(Mesh[,] meshes, Material material)
        {
            // GameObject.Find ignores inactive objects. Visual A/B work can leave an inactive
            // prior collar in the scene; delete every matching root so a re-forge never stacks
            // duplicate sectors or serializes a hidden copy.
            var staleRoots = new System.Collections.Generic.List<GameObject>();
            foreach (Transform candidate in UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include))
                if (candidate.name == RootName && candidate.parent == null)
                    staleRoots.Add(candidate.gameObject);
            foreach (GameObject staleRoot in staleRoots)
                UnityEngine.Object.DestroyImmediate(staleRoot);

            var root = new GameObject(RootName);
            root.layer = GameLayers.SkyObject;
            // Do not set Unity's Static flag: static batching can fold every LOD mesh into
            // scene combined meshes, defeating LODGroup and multiplying submitted geometry.
            // These transforms are still immutable at runtime.
            root.isStatic = false;

            for (int s = 0; s < Sectors.Length; s++)
            {
                var sectorRoot = new GameObject("Sector_" + Sectors[s].name);
                sectorRoot.transform.SetParent(root.transform, false);
                sectorRoot.layer = GameLayers.SkyObject;
                sectorRoot.isStatic = false;

                var renderers = new Renderer[LodResolution.Length];
                for (int l = 0; l < LodResolution.Length; l++)
                {
                    var child = new GameObject("LOD" + l);
                    child.transform.SetParent(sectorRoot.transform, false);
                    child.layer = GameLayers.SkyObject;
                    child.isStatic = false;

                    child.AddComponent<MeshFilter>().sharedMesh = meshes[s, l];
                    var renderer = child.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = material;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                    renderer.allowOcclusionWhenDynamic = true;
                    renderers[l] = renderer;
                }

                var group = sectorRoot.AddComponent<LODGroup>();
                group.fadeMode = LODFadeMode.CrossFade;
                group.animateCrossFading = false;
                var lod0 = new LOD(0.18f, new[] { renderers[0] }) { fadeTransitionWidth = 0.08f };
                var lod1 = new LOD(0.055f, new[] { renderers[1] }) { fadeTransitionWidth = 0.08f };
                var lod2 = new LOD(0.012f, new[] { renderers[2] }) { fadeTransitionWidth = 0.08f };
                group.SetLODs(new[] { lod0, lod1, lod2 });
                group.RecalculateBounds();
            }

            // Current backdrop remains in the scene for A/B but is disabled for this prototype.
            GameObject currentRing = GameObject.Find("MountainRing");
            if (currentRing != null) currentRing.SetActive(false);
        }
    }
}
#endif
