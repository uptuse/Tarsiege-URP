using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Authors Furnace Nine, a compact close-quarters arena on the south-east mesa.
    /// The arena is deliberately open-roofed for jet play while its walls, staggered
    /// cover and twin catwalks keep sightlines short. SceneForge chains PlaceInScene
    /// so a full sandbox rebuild cannot silently erase it.
    /// </summary>
    internal static class CloseQuartersArenaForge
    {
        internal const string RootName = "FurnaceNine_CQC";
        const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";
        const string MaterialDir = "Assets/Materials/CloseQuarters/";
        static readonly Vector3 Site = new Vector3(3300f, 0f, 700f);

        [MenuItem("Let Gravity Wait/World/Forge Furnace Nine CQC Arena")]
        internal static void Run()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || scene.path != ScenePath)
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            PlaceInScene();

            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("[FurnaceNine] Failed saving " + ScenePath);

            AssetDatabase.SaveAssets();

            // Targeted runs happen after the main scene forge, so they must restore
            // the permanent simulation-collider identity closure themselves.
            ColliderIdentityForge.Run();
            Forge.Ok("Furnace Nine close-quarters arena -> " + ScenePath);
        }

        internal static void PlaceInScene()
        {
            GameObject old = GameObject.Find(RootName);
            if (old != null)
                UnityEngine.Object.DestroyImmediate(old);

            Terrain terrain = UnityEngine.Object.FindFirstObjectByType<Terrain>();
            if (terrain == null)
                throw new InvalidOperationException("[FurnaceNine] Active scene has no Terrain.");

            Material floor = ArenaMaterial("M_F9_Floor", new Color(0.055f, 0.070f, 0.078f), 0.68f, 0.34f, Color.black);
            Material wall = ArenaMaterial("M_F9_Wall", new Color(0.105f, 0.125f, 0.132f), 0.74f, 0.25f, Color.black);
            Material dark = ArenaMaterial("M_F9_Dark", new Color(0.020f, 0.027f, 0.032f), 0.82f, 0.22f, Color.black);
            Material alpha = ArenaMaterial("M_F9_Alpha", new Color(0.018f, 0.13f, 0.17f), 0.42f, 0.38f, new Color(0.00f, 1.20f, 1.65f));
            Material beta = ArenaMaterial("M_F9_Beta", new Color(0.20f, 0.055f, 0.018f), 0.42f, 0.38f, new Color(2.10f, 0.40f, 0.035f));
            Material hot = ArenaMaterial("M_F9_Reactor", new Color(0.14f, 0.075f, 0.012f), 0.50f, 0.30f, new Color(2.30f, 0.62f, 0.035f));
            Material warning = ArenaMaterial("M_F9_Warning", new Color(0.28f, 0.22f, 0.025f), 0.34f, 0.28f, new Color(1.45f, 0.72f, 0.04f));

            float deckY = HighestGround(terrain, Site.x, Site.z, 64f, 54f) + 1.25f;
            float lowestY = LowestGround(terrain, Site.x, Site.z, 64f, 54f);
            float foundationDepth = Mathf.Max(8f, deckY - lowestY + 2f);

            GameObject root = new GameObject(RootName);
            root.transform.position = new Vector3(Site.x, deckY, Site.z);

            // Foundation and combat deck.
            Box(root.transform, "Mesa Foundation", new Vector3(0f, -foundationDepth * 0.5f, 0f),
                new Vector3(128f, foundationDepth, 108f), dark, true);
            Box(root.transform, "Arena Deck", new Vector3(0f, -0.45f, 0f),
                new Vector3(120f, 0.9f, 100f), floor, true);

            BuildOuterShell(root.transform, wall, dark, alpha, beta, warning);
            BuildSpawnBays(root.transform, wall, dark, alpha, beta);
            BuildReactorRing(root.transform, wall, dark, hot, warning);
            BuildCoverLanes(root.transform, wall, dark);
            BuildCatwalks(root.transform, wall, dark, warning);
            BuildLaneLighting(root.transform, alpha, beta, hot, warning);
            BuildSpawnPoints(root.transform);
            BuildWaypoint(root.transform, deckY);

            int colliderCount = root.GetComponentsInChildren<Collider>(true).Length;
            int lightCount = root.GetComponentsInChildren<Light>(true).Length;
            Forge.Ok(RootName + " (colliders=" + colliderCount + ", lights=" + lightCount +
                     ", deckY=" + deckY.ToString("F1") + ")");
        }

        static void BuildOuterShell(Transform root, Material wall, Material dark,
            Material alpha, Material beta, Material warning)
        {
            Transform shell = Group("Breach Shell", root);

            // North/south walls leave a 14 m breach at center.
            Box(shell, "North Wall L", new Vector3(-33.5f, 3.5f, 49f), new Vector3(53f, 7f, 2f), wall, true);
            Box(shell, "North Wall R", new Vector3(33.5f, 3.5f, 49f), new Vector3(53f, 7f, 2f), wall, true);
            Box(shell, "South Wall L", new Vector3(-33.5f, 3.5f, -49f), new Vector3(53f, 7f, 2f), wall, true);
            Box(shell, "South Wall R", new Vector3(33.5f, 3.5f, -49f), new Vector3(53f, 7f, 2f), wall, true);

            // East/west walls leave an 18 m breach aligned to the spawn bays.
            Box(shell, "West Wall N", new Vector3(-59f, 3.5f, 29f), new Vector3(2f, 7f, 40f), wall, true);
            Box(shell, "West Wall S", new Vector3(-59f, 3.5f, -29f), new Vector3(2f, 7f, 40f), wall, true);
            Box(shell, "East Wall N", new Vector3(59f, 3.5f, 29f), new Vector3(2f, 7f, 40f), wall, true);
            Box(shell, "East Wall S", new Vector3(59f, 3.5f, -29f), new Vector3(2f, 7f, 40f), wall, true);

            // Thick buttresses turn each breach into a readable, close-range threshold.
            float[] side = { -1f, 1f };
            foreach (float s in side)
            {
                Box(shell, "North Breach Buttress " + s, new Vector3(8.5f * s, 4.5f, 45f),
                    new Vector3(3f, 9f, 8f), dark, true);
                Box(shell, "South Breach Buttress " + s, new Vector3(8.5f * s, 4.5f, -45f),
                    new Vector3(3f, 9f, 8f), dark, true);
                Box(shell, "West Breach Buttress " + s, new Vector3(-55f, 4.5f, 11f * s),
                    new Vector3(8f, 9f, 3f), dark, true);
                Box(shell, "East Breach Buttress " + s, new Vector3(55f, 4.5f, 11f * s),
                    new Vector3(8f, 9f, 3f), dark, true);
            }

            // Exterior approach wedges. They intentionally do not promise a perfect
            // terrain seam; the arena spawns and waypoint are the primary entry path.
            Ramp(root, "North Breach Ramp", new Vector3(0f, -0.8f, 54f),
                new Vector3(14f, 1f, 12f), new Vector3(7f, 0f, 0f), floor: dark);
            Ramp(root, "South Breach Ramp", new Vector3(0f, -0.8f, -54f),
                new Vector3(14f, 1f, 12f), new Vector3(-7f, 0f, 0f), floor: dark);

            Box(shell, "Alpha Header", new Vector3(-58.7f, 8.4f, 0f), new Vector3(0.25f, 1.2f, 18f), alpha, false);
            Box(shell, "Beta Header", new Vector3(58.7f, 8.4f, 0f), new Vector3(0.25f, 1.2f, 18f), beta, false);
            Box(shell, "North Warning Header", new Vector3(0f, 8.4f, 48.7f), new Vector3(14f, 1.2f, 0.25f), warning, false);
            Box(shell, "South Warning Header", new Vector3(0f, 8.4f, -48.7f), new Vector3(14f, 1.2f, 0.25f), warning, false);
        }

        static void BuildSpawnBays(Transform root, Material wall, Material dark,
            Material alpha, Material beta)
        {
            Transform bays = Group("Team Spawn Bays", root);
            BuildSpawnBay(bays, "Alpha Bay", -1f, wall, dark, alpha);
            BuildSpawnBay(bays, "Beta Bay", 1f, wall, dark, beta);
        }

        static void BuildSpawnBay(Transform parent, string name, float side,
            Material wall, Material dark, Material accent)
        {
            Transform bay = Group(name, parent);
            float x = 48f * side;

            Box(bay, "Rear Wall", new Vector3(55f * side, 3f, 0f), new Vector3(2f, 6f, 22f), dark, true);
            Box(bay, "North Wing", new Vector3(x, 2.5f, 12f), new Vector3(16f, 5f, 2f), wall, true);
            Box(bay, "South Wing", new Vector3(x, 2.5f, -12f), new Vector3(16f, 5f, 2f), wall, true);
            Box(bay, "Center Shield", new Vector3(41f * side, 2f, 0f), new Vector3(3f, 4f, 8f), wall, true);
            Box(bay, "Spawn Pad", new Vector3(50f * side, 0.04f, 0f), new Vector3(9f, 0.08f, 18f), accent, false);
            Box(bay, "Threshold Strip", new Vector3(37.8f * side, 0.06f, 0f), new Vector3(0.18f, 0.10f, 20f), accent, false);
        }

        static void BuildReactorRing(Transform root, Material wall, Material dark,
            Material hot, Material warning)
        {
            Transform reactor = Group("Reactor Ring", root);

            Cylinder(reactor, "Reactor Plinth", new Vector3(0f, 0.6f, 0f),
                new Vector3(8f, 0.6f, 8f), dark, true);
            Cylinder(reactor, "Reactor Core", new Vector3(0f, 5.0f, 0f),
                new Vector3(4.2f, 4.4f, 4.2f), hot, true);
            Cylinder(reactor, "Reactor Crown", new Vector3(0f, 9.5f, 0f),
                new Vector3(5.2f, 0.35f, 5.2f), warning, false);

            // Eight tangent barriers create a circular flank with four intentional gaps.
            for (int i = 0; i < 8; i++)
            {
                float angle = i * 45f;
                float radians = angle * Mathf.Deg2Rad;
                Vector3 p = new Vector3(Mathf.Cos(radians) * 14f, 1.5f,
                    Mathf.Sin(radians) * 14f);
                Box(reactor, "Ring Cover " + i, p, new Vector3(7.2f, 3f, 2.2f),
                    i % 2 == 0 ? wall : dark, true, new Vector3(0f, -angle + 90f, 0f));
            }

            // Knee-high inner cover rewards movement around the objective without
            // making the reactor itself a safe bunker.
            Box(reactor, "Inner Cover NW", new Vector3(-7f, 1.05f, 7f), new Vector3(4f, 2.1f, 2f), wall, true, new Vector3(0f, 45f, 0f));
            Box(reactor, "Inner Cover SE", new Vector3(7f, 1.05f, -7f), new Vector3(4f, 2.1f, 2f), wall, true, new Vector3(0f, 45f, 0f));
        }

        static void BuildCoverLanes(Transform root, Material wall, Material dark)
        {
            Transform cover = Group("Staggered Cover Lanes", root);

            Cover(cover, "North A", -39f, 19f, 10f, 5f, wall, -12f);
            Cover(cover, "North B", -17f, 29f, 8f, 8f, dark, 10f);
            Cover(cover, "North C", 10f, 20f, 12f, 5f, wall, -8f);
            Cover(cover, "North D", 36f, 30f, 8f, 8f, dark, 14f);

            Cover(cover, "South A", -35f, -30f, 8f, 8f, dark, -14f);
            Cover(cover, "South B", -9f, -20f, 12f, 5f, wall, 8f);
            Cover(cover, "South C", 18f, -29f, 8f, 8f, dark, -10f);
            Cover(cover, "South D", 40f, -18f, 10f, 5f, wall, 12f);

            // Mid-lane diamonds break the direct spawn-to-spawn shot.
            Box(cover, "Mid Shield Alpha", new Vector3(-23f, 2f, -2f),
                new Vector3(9f, 4f, 2.5f), wall, true, new Vector3(0f, 28f, 0f));
            Box(cover, "Mid Shield Beta", new Vector3(23f, 2f, 2f),
                new Vector3(9f, 4f, 2.5f), wall, true, new Vector3(0f, 28f, 0f));

            // Corner stacks prevent perimeter peeking from collapsing both flank lanes.
            float[] xs = { -48f, 48f };
            float[] zs = { -38f, 38f };
            foreach (float x in xs)
                foreach (float z in zs)
                    Box(cover, "Corner Stack " + x + " " + z,
                        new Vector3(x, 2.75f, z), new Vector3(6f, 5.5f, 6f), dark, true);
        }

        static void BuildCatwalks(Transform root, Material wall, Material dark, Material warning)
        {
            Transform catwalks = Group("Jet Catwalks", root);

            // Two parallel bridges create a second layer without a dominant center perch.
            Box(catwalks, "West Catwalk", new Vector3(-28f, 5.5f, 0f),
                new Vector3(8f, 0.8f, 58f), wall, true);
            Box(catwalks, "East Catwalk", new Vector3(28f, 5.5f, 0f),
                new Vector3(8f, 0.8f, 58f), wall, true);

            Box(catwalks, "West Rail In", new Vector3(-23.9f, 6.3f, 0f),
                new Vector3(0.3f, 1.3f, 58f), dark, true);
            Box(catwalks, "West Rail Out", new Vector3(-32.1f, 6.3f, 0f),
                new Vector3(0.3f, 1.3f, 58f), dark, true);
            Box(catwalks, "East Rail In", new Vector3(23.9f, 6.3f, 0f),
                new Vector3(0.3f, 1.3f, 58f), dark, true);
            Box(catwalks, "East Rail Out", new Vector3(32.1f, 6.3f, 0f),
                new Vector3(0.3f, 1.3f, 58f), dark, true);

            // Angled access ramps are broad enough for skiing and short enough that
            // jets remain the faster route.
            Ramp(catwalks, "West North Ramp", new Vector3(-28f, 2.65f, 36f),
                new Vector3(8f, 0.8f, 18f), new Vector3(-18f, 0f, 0f), wall);
            Ramp(catwalks, "West South Ramp", new Vector3(-28f, 2.65f, -36f),
                new Vector3(8f, 0.8f, 18f), new Vector3(18f, 0f, 0f), wall);
            Ramp(catwalks, "East North Ramp", new Vector3(28f, 2.65f, 36f),
                new Vector3(8f, 0.8f, 18f), new Vector3(-18f, 0f, 0f), wall);
            Ramp(catwalks, "East South Ramp", new Vector3(28f, 2.65f, -36f),
                new Vector3(8f, 0.8f, 18f), new Vector3(18f, 0f, 0f), wall);

            // Overhead trusses visually compress the center but leave the roof open.
            Box(catwalks, "North Truss", new Vector3(0f, 11f, 16f),
                new Vector3(66f, 1f, 1f), dark, false);
            Box(catwalks, "South Truss", new Vector3(0f, 11f, -16f),
                new Vector3(66f, 1f, 1f), dark, false);
            for (int i = -2; i <= 2; i++)
                Box(catwalks, "Truss Warning " + i, new Vector3(i * 12f, 10.9f, 16f),
                    new Vector3(4f, 0.18f, 1.15f), warning, false);
        }

        static void BuildLaneLighting(Transform root, Material alpha, Material beta,
            Material hot, Material warning)
        {
            Transform marks = Group("Emissive Navigation", root);

            for (int i = -4; i <= 4; i++)
            {
                Box(marks, "Alpha Lane " + i, new Vector3(-48f + i * 4.2f, 0.035f, -15f),
                    new Vector3(2.2f, 0.07f, 0.24f), alpha, false);
                Box(marks, "Beta Lane " + i, new Vector3(48f - i * 4.2f, 0.035f, 15f),
                    new Vector3(2.2f, 0.07f, 0.24f), beta, false);
            }

            for (int i = 0; i < 12; i++)
            {
                float angle = i * 30f;
                float radians = angle * Mathf.Deg2Rad;
                Box(marks, "Reactor Chevron " + i,
                    new Vector3(Mathf.Cos(radians) * 20f, 0.04f, Mathf.Sin(radians) * 20f),
                    new Vector3(3f, 0.08f, 0.30f), i % 3 == 0 ? warning : hot, false,
                    new Vector3(0f, -angle, 0f));
            }
        }

        static void BuildSpawnPoints(Transform root)
        {
            Transform spawns = Group("Furnace Nine SpawnPoints", root);
            float[] rows = { -8.5f, -2.8f, 2.8f, 8.5f };
            for (int i = 0; i < rows.Length; i++)
            {
                Spawn(spawns, "SpawnPoint_Alpha_F9_" + i, new Vector3(-50f, 0.15f, rows[i]), 90f, Team.Alpha, 110 + i);
                Spawn(spawns, "SpawnPoint_Beta_F9_" + i, new Vector3(50f, 0.15f, rows[i]), 270f, Team.Beta, 210 + i);
            }

            // Authored disabled: SpawnAllocator gathers every active marker of a team
            // scene-wide, so live arena markers put half of all match spawns 2.3 km from
            // the bases. An arena mode that wants them enables this group for its round.
            spawns.gameObject.SetActive(false);
        }

        static void BuildWaypoint(Transform root, float deckY)
        {
            GameObject prefab = Resources.Load<GameObject>("Prefabs/Sandbox/WaypointMarker");
            GameObject wp;
            if (prefab != null)
                wp = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            else
                wp = new GameObject("Waypoint Furnace Nine");

            wp.name = "Waypoint Furnace Nine";
            wp.transform.SetParent(root, false);
            wp.transform.localPosition = new Vector3(0f, 1f, 43f);
            Waypoint waypoint = wp.GetComponent<Waypoint>();
            if (waypoint == null)
                waypoint = wp.AddComponent<Waypoint>();
            waypoint.label = "Furnace Nine — Close Quarters";
        }

        static void Spawn(Transform parent, string name, Vector3 position, float yaw, Team team,
            int ordinal)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            SpawnPoint spawn = go.AddComponent<SpawnPoint>();
            spawn.team = team;
            // SpawnAllocator orders by ordinal (§C6) and SceneForge validation rejects
            // duplicates. Base spawns own x00..x03 per team; Furnace Nine owns x10..x13.
            spawn.ordinal = ordinal;
        }

        static void Cover(Transform parent, string name, float x, float z,
            float width, float depth, Material material, float yaw)
        {
            Box(parent, name, new Vector3(x, 1.7f, z),
                new Vector3(width, 3.4f, depth), material, true,
                new Vector3(0f, yaw, 0f));
        }

        static Transform Group(string name, Transform parent)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        static GameObject Box(Transform parent, string name, Vector3 localPosition,
            Vector3 localScale, Material material, bool collider, Vector3? localEuler = null)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = Quaternion.Euler(localEuler ?? Vector3.zero);
            go.transform.localScale = localScale;
            go.isStatic = collider;

            Renderer renderer = go.GetComponent<Renderer>();
            renderer.sharedMaterial = material;

            if (!collider)
            {
                Collider c = go.GetComponent<Collider>();
                if (c != null)
                    UnityEngine.Object.DestroyImmediate(c);
            }
            else
            {
                int layer = LayerMask.NameToLayer("InteriorSkiable");
                go.layer = layer >= 0 ? layer : 0;
            }
            return go;
        }

        static GameObject Ramp(Transform parent, string name, Vector3 localPosition,
            Vector3 localScale, Vector3 localEuler, Material floor)
        {
            return Box(parent, name, localPosition, localScale, floor, true, localEuler);
        }

        static GameObject Cylinder(Transform parent, string name, Vector3 localPosition,
            Vector3 localScale, Material material, bool collider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localScale = localScale;
            go.isStatic = collider;

            Renderer renderer = go.GetComponent<Renderer>();
            renderer.sharedMaterial = material;

            if (!collider)
            {
                Collider c = go.GetComponent<Collider>();
                if (c != null)
                    UnityEngine.Object.DestroyImmediate(c);
            }
            else
            {
                int layer = LayerMask.NameToLayer("InteriorSkiable");
                go.layer = layer >= 0 ? layer : 0;
            }
            return go;
        }

        static Material ArenaMaterial(string name, Color baseColor, float metallic,
            float smoothness, Color emission)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Standard");
            if (shader == null)
                throw new InvalidOperationException("[FurnaceNine] No lit shader available.");

            Material material = new Material(shader) { name = name };
            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", baseColor);
            else if (material.HasProperty("_Color"))
                material.SetColor("_Color", baseColor);
            if (material.HasProperty("_Metallic"))
                material.SetFloat("_Metallic", metallic);
            if (material.HasProperty("_Smoothness"))
                material.SetFloat("_Smoothness", smoothness);
            if (emission.maxColorComponent > 0.001f && material.HasProperty("_EmissionColor"))
            {
                material.SetColor("_EmissionColor", emission);
                material.EnableKeyword("_EMISSION");
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }

            return Forge.CreateAsset(material, MaterialDir + name + ".mat");
        }

        static float HighestGround(Terrain terrain, float cx, float cz, float halfX, float halfZ)
        {
            float result = float.MinValue;
            for (int x = 0; x <= 8; x++)
                for (int z = 0; z <= 8; z++)
                {
                    float wx = cx - halfX + x * (halfX * 2f / 8f);
                    float wz = cz - halfZ + z * (halfZ * 2f / 8f);
                    result = Mathf.Max(result, SampleHeight(terrain, wx, wz));
                }
            return result;
        }

        static float LowestGround(Terrain terrain, float cx, float cz, float halfX, float halfZ)
        {
            float result = float.MaxValue;
            for (int x = 0; x <= 8; x++)
                for (int z = 0; z <= 8; z++)
                {
                    float wx = cx - halfX + x * (halfX * 2f / 8f);
                    float wz = cz - halfZ + z * (halfZ * 2f / 8f);
                    result = Mathf.Min(result, SampleHeight(terrain, wx, wz));
                }
            return result;
        }

        static float SampleHeight(Terrain terrain, float x, float z)
        {
            return terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
        }
    }
}
