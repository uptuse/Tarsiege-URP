using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Tarsiege.EditorBuild
{
    /// <summary>Playable, lit hall behind the cliff-embedded Obsidian Citadel facade.</summary>
    internal static class CitadelInteriorForge
    {
        internal const float HallHalfWidth = 38f;
        internal const float HallFront = 140f;
        internal const float HallBack = -92f;
        internal const float HoleHalfWidth = 38f;
        internal const float HoleFront = 128f;
        internal const float HoleBack = -96f;
        const float MainFront = 108f;
        const float EntryHalfWidth = 28f;
        const float EntryFloorTop = -55f;
        const float EntryCeilingBottom = -30f;
        const float FloorTop = -55f;
        const float CeilingBottom = -30f;
        const string InteriorName = "Playable Interior";

        [MenuItem("Let Gravity Wait/Build/Forge Citadel Interior")]
        internal static void Run()
        {
            GameObject gate = GameObject.Find("Citadel Gate");
            if (gate == null)
            {
                Debug.LogWarning("[CitadelInteriorForge] Citadel Gate is not present in the active scene.");
                return;
            }

            CitadelCarveForge.Run();
            Transform root = gate.transform.parent != null ? gate.transform.parent : gate.transform;
            RemoveExisting(root);
            PlaceInScene(gate, root);
            EditorSceneManager.MarkSceneDirty(gate.scene);
            EditorSceneManager.SaveScene(gate.scene);
            Forge.Ok("Citadel interior rebuilt: terrain opened, playable hall sealed and brightly lit.");
        }

        internal static void PlaceInScene(GameObject gate, Transform root)
        {
            RemoveExisting(root);
            CarveFacadeMesh(gate);
            var interior = new GameObject(InteriorName);
            interior.transform.SetParent(root, true);

            Material wall = LoadMaterial("Assets/Materials/M_Interior_Alpha.mat");
            Material floor = LoadMaterial("Assets/Materials/M_ComplexFloor.mat");
            Material trim = LoadMaterial("Assets/Materials/M_TrimInterior_Alpha.mat");
            Material glow = LoadMaterial("Assets/Materials/M_Emissive_Alpha.mat");

            float length = MainFront - HallBack;
            float centerZ = (MainFront + HallBack) * 0.5f;
            float wallHeight = CeilingBottom - FloorTop + 8f;
            float wallY = (CeilingBottom + FloorTop) * 0.5f;

            CreateBox(gate, interior.transform, "Citadel Hall Floor",
                new Vector3(0f, FloorTop - 2f, centerZ),
                new Vector3(HallHalfWidth * 2f, 4f, length), floor, true);
            CreateBox(gate, interior.transform, "Citadel Hall Ceiling",
                new Vector3(0f, CeilingBottom + 2f, centerZ),
                new Vector3(HallHalfWidth * 2f, 4f, length), wall, true);
            CreateBox(gate, interior.transform, "Citadel Hall Wall L",
                new Vector3(-HallHalfWidth - 2f, wallY, centerZ),
                new Vector3(4f, wallHeight, length), wall, true);
            CreateBox(gate, interior.transform, "Citadel Hall Wall R",
                new Vector3(HallHalfWidth + 2f, wallY, centerZ),
                new Vector3(4f, wallHeight, length), wall, true);
            CreateBox(gate, interior.transform, "Citadel Hall Rear Bulkhead",
                new Vector3(0f, wallY, HallBack - 2f),
                new Vector3(HallHalfWidth * 2f + 8f, wallHeight, 4f), wall, true);

            float entryLength = HallFront - MainFront;
            float entryCenter = (HallFront + MainFront) * 0.5f;
            float entryWallHeight = EntryCeilingBottom - EntryFloorTop + 8f;
            float entryWallY = (EntryCeilingBottom + EntryFloorTop) * 0.5f;
            CreateBox(gate, interior.transform, "Citadel Entry Floor",
                new Vector3(0f, EntryFloorTop - 2f, entryCenter),
                new Vector3(EntryHalfWidth * 2f, 4f, entryLength), floor, true);
            CreateBox(gate, interior.transform, "Citadel Entry Ceiling",
                new Vector3(0f, EntryCeilingBottom + 2f, entryCenter),
                new Vector3(EntryHalfWidth * 2f, 4f, entryLength), wall, true);
            CreateBox(gate, interior.transform, "Citadel Entry Wall L",
                new Vector3(-EntryHalfWidth - 2f, entryWallY, entryCenter),
                new Vector3(4f, entryWallHeight, entryLength), wall, true);
            CreateBox(gate, interior.transform, "Citadel Entry Wall R",
                new Vector3(EntryHalfWidth + 2f, entryWallY, entryCenter),
                new Vector3(4f, entryWallHeight, entryLength), wall, true);

            float[] stations = { 92f, 56f, 20f, -16f, -48f, -76f };
            for (int i = 0; i < stations.Length; i++)
            {
                float z = stations[i];
                CreateBox(gate, interior.transform, "Ceiling Panel L " + (i + 1),
                    new Vector3(-18f, CeilingBottom - 0.3f, z),
                    new Vector3(28f, 0.6f, 6f), glow, false);
                CreateBox(gate, interior.transform, "Ceiling Panel R " + (i + 1),
                    new Vector3(18f, CeilingBottom - 0.3f, z),
                    new Vector3(28f, 0.6f, 6f), glow, false);
                CreateBox(gate, interior.transform, "Wall Guide L " + (i + 1),
                    new Vector3(-HallHalfWidth + 0.25f, -42.5f, z),
                    new Vector3(0.5f, 18f, 5f), trim != null ? trim : glow, false);
                CreateBox(gate, interior.transform, "Wall Guide R " + (i + 1),
                    new Vector3(HallHalfWidth - 0.25f, -42.5f, z),
                    new Vector3(0.5f, 18f, 5f), trim != null ? trim : glow, false);
                if (i == 1 || i == 4)
                    CreateLight(gate, interior.transform, "Citadel Hall Light " + (i + 1),
                        new Vector3(0f, -34f, z));
            }

            CreateBox(gate, interior.transform, "Rear Navigation Panel",
                new Vector3(0f, -42.5f, HallBack + 0.25f),
                new Vector3(34f, 18f, 0.5f), glow, false);
            Forge.Ok("Citadel playable interior: 200 m hall, 76 m clear width, 2 high-output light stations");
        }

        internal static void CarveTerrainHoles(TerrainData td)
        {
            if (td == null || td.holesResolution <= 0) return;
            int res = td.holesResolution;
            float texelX = td.size.x / res;
            float texelZ = td.size.z / res;
            float span = Mathf.Max(HoleHalfWidth, Mathf.Max(Mathf.Abs(HoleFront), Mathf.Abs(HoleBack))) + 8f;
            int x0 = Mathf.Clamp(Mathf.FloorToInt((CitadelCarveForge.SiteX - span) / texelX), 0, res - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((CitadelCarveForge.SiteX + span) / texelX), 0, res - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((CitadelCarveForge.SiteZ - span) / texelZ), 0, res - 1);
            int z1 = Mathf.Clamp(Mathf.CeilToInt((CitadelCarveForge.SiteZ + span) / texelZ), 0, res - 1);

            bool[,] holes = td.GetHoles(x0, z0, x1 - x0 + 1, z1 - z0 + 1);
            float yaw = CitadelCarveForge.SiteYaw * Mathf.Deg2Rad;
            float cos = Mathf.Cos(yaw);
            float sin = Mathf.Sin(yaw);
            int carved = 0;

            for (int zi = 0; zi < holes.GetLength(0); zi++)
            for (int xi = 0; xi < holes.GetLength(1); xi++)
            {
                float wx = (x0 + xi + 0.5f) * texelX;
                float wz = (z0 + zi + 0.5f) * texelZ;
                float dx = wx - CitadelCarveForge.SiteX;
                float dz = wz - CitadelCarveForge.SiteZ;
                float u = cos * dx - sin * dz;
                float v = sin * dx + cos * dz;
                holes[zi, xi] = true; // reset this forge-owned patch before applying the aperture
                float apertureHalfWidth = v > MainFront ? 24f : HoleHalfWidth;
                if (Mathf.Abs(u) <= apertureHalfWidth && v >= HoleBack && v <= HoleFront)
                {
                    if (holes[zi, xi]) carved++;
                    holes[zi, xi] = false;
                }
            }

            td.SetHoles(x0, z0, holes);
            Forge.Ok("Citadel interior terrain opening: " + carved + " hole samples");
        }

        static void CarveFacadeMesh(GameObject gate)
        {
            const string sourcePath = "Assets/Content/Stations/ObsidianCitadel/FinalWeatheredBasalt/ObsidianCitadel_FinalWeatheredBasalt_15K.fbx";
            const string outputPath = "Assets/Meshes/Citadel/ObsidianCitadel_Hollowed.asset";
            MeshFilter visual = gate.GetComponentInChildren<MeshFilter>(true);
            if (visual == null) { Debug.LogWarning("[CitadelInteriorForge] Citadel visual MeshFilter not found."); return; }
            Mesh source = null;
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(sourcePath))
                if (asset is Mesh mesh) { source = mesh; break; }
            if (source == null) { Debug.LogWarning("[CitadelInteriorForge] Source mesh missing: " + sourcePath); return; }

            Mesh carved = Object.Instantiate(source);
            carved.name = "ObsidianCitadel_Hollowed";
            Vector3[] vertices = source.vertices;
            int removed = 0;
            for (int sub = 0; sub < source.subMeshCount; sub++)
            {
                int[] triangles = source.GetTriangles(sub);
                var kept = new System.Collections.Generic.List<int>(triangles.Length);
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    Vector3 a = WorldToGate(gate, visual.transform.TransformPoint(vertices[triangles[i]]));
                    Vector3 b = WorldToGate(gate, visual.transform.TransformPoint(vertices[triangles[i + 1]]));
                    Vector3 c = WorldToGate(gate, visual.transform.TransformPoint(vertices[triangles[i + 2]]));
                    Vector3 center = (a + b + c) / 3f;
                    bool frontPortal = center.z > MainFront;
                    float carveHalfWidth = frontPortal ? EntryHalfWidth : HallHalfWidth + 2f;
                    float carveFloor = frontPortal ? EntryFloorTop : FloorTop;
                    float carveCeiling = frontPortal ? EntryCeilingBottom : CeilingBottom;
                    bool overlapsHall = Mathf.Abs(center.x) <= carveHalfWidth &&
                        center.y >= carveFloor && center.y <= carveCeiling &&
                        center.z >= HoleBack && center.z <= HallFront;
                    if (!overlapsHall) overlapsHall = CoversPortalSample(a, b, c);
                    if (overlapsHall) { removed++; continue; }
                    kept.Add(triangles[i]); kept.Add(triangles[i + 1]); kept.Add(triangles[i + 2]);
                }
                carved.SetTriangles(kept, sub, false);
            }
            carved.RecalculateBounds();
            Forge.EnsureFolder("Assets/Meshes/Citadel");
            AssetDatabase.DeleteAsset(outputPath);
            AssetDatabase.CreateAsset(carved, outputPath);
            visual.sharedMesh = carved;
            MeshCollider collider = visual.GetComponent<MeshCollider>();
            if (collider != null) { collider.sharedMesh = null; collider.sharedMesh = carved; }
            Forge.Ok("Citadel hollow mesh: removed " + removed + " blocking triangles");
        }

        static Vector3 WorldToGate(GameObject gate, Vector3 world)
        {
            Vector3 delta = world - gate.transform.position;
            return new Vector3(Vector3.Dot(delta, gate.transform.right), delta.y,
                Vector3.Dot(delta, gate.transform.forward));
        }

        static bool CoversPortalSample(Vector3 a, Vector3 b, Vector3 c)
        {
            float minZ = Mathf.Min(a.z, Mathf.Min(b.z, c.z));
            float maxZ = Mathf.Max(a.z, Mathf.Max(b.z, c.z));
            if (maxZ < MainFront || minZ > HallFront) return false;

            for (float x = -22f; x <= 22f; x += 11f)
            for (float y = EntryFloorTop + 2f; y <= EntryCeilingBottom - 2f; y += 7f)
                if (PointInTriangle2D(new Vector2(x, y),
                    new Vector2(a.x, a.y), new Vector2(b.x, b.y), new Vector2(c.x, c.y)))
                    return true;
            return false;
        }

        static bool PointInTriangle2D(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Cross2D(p, a, b);
            float d2 = Cross2D(p, b, c);
            float d3 = Cross2D(p, c, a);
            bool hasNegative = d1 < 0f || d2 < 0f || d3 < 0f;
            bool hasPositive = d1 > 0f || d2 > 0f || d3 > 0f;
            return !(hasNegative && hasPositive);
        }

        static float Cross2D(Vector2 p, Vector2 a, Vector2 b)
        {
            return (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
        }

        static void CreateLight(GameObject gate, Transform parent, string name, Vector3 local)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, true);
            go.transform.position = ToWorld(gate, local);
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 115f;
            light.color = new Color(0.88f, 0.95f, 1f);
            light.shadows = LightShadows.None;
            light.intensity = UrpLightUnits.Punctual(65000f, 0f);
            go.AddComponent<UniversalAdditionalLightData>().usePipelineSettings = true;
        }

        static GameObject CreateBox(GameObject gate, Transform parent, string name,
            Vector3 localCenter, Vector3 size, Material material, bool collide)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = GameLayers.BaseObject;
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(ToWorld(gate, localCenter), gate.transform.rotation);
            go.transform.localScale = size;
            go.isStatic = true;
            var renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null && material != null) renderer.sharedMaterial = material;
            if (!collide)
            {
                Collider collider = go.GetComponent<Collider>();
                if (collider != null) Object.DestroyImmediate(collider);
            }
            return go;
        }

        static Vector3 ToWorld(GameObject gate, Vector3 local)
        {
            return gate.transform.position + gate.transform.right * local.x +
                   Vector3.up * local.y + gate.transform.forward * local.z;
        }

        static Material LoadMaterial(string path)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null) Debug.LogWarning("[CitadelInteriorForge] Missing material " + path);
            return material;
        }

        static void RemoveExisting(Transform root)
        {
            Transform existing = root.Find(InteriorName);
            if (existing != null) Object.DestroyImmediate(existing.gameObject);
        }
    }
}
