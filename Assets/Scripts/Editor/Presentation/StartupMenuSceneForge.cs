#if UNITY_EDITOR
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

public static class StartupMenuSceneForge
{
    private const string ScenePath = "Assets/Scenes/Presentation/StartupMenu.unity";
    private const string AssetRoot = "Assets/Presentation/StartupMenu";
    private const string InterfaceFontPath = AssetRoot + "/Fonts/Inter-Regular.otf";

    [MenuItem("Tools/Tarsiege/Presentation/Rebuild Startup Menu")]
    public static void Rebuild()
    {
        EnsureFolder("Assets/Scenes/Presentation");
        EnsureFolder(AssetRoot);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.18f, 0.25f, 0.31f);
        RenderSettings.ambientEquatorColor = new Color(0.055f, 0.08f, 0.1f);
        RenderSettings.ambientGroundColor = new Color(0.018f, 0.024f, 0.028f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = new Color(0.025f, 0.055f, 0.07f);
        RenderSettings.fogDensity = 0.0045f;

        var root = new GameObject("StartupMenu_Root");
        CreateCamera(root.transform);
        CreateWorldPlate(root.transform);
        CreateDeck(root.transform);
        CreateLighting(root.transform);

        StartupPresentationActor[] actors;
        Transform[] sockets;
        CreateFormation(root.transform, out actors, out sockets);
        CreateInterface(root.transform);
        CreateDirector(root.transform, actors, sockets);
        CreateDeckAccents(root.transform);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Selection.activeGameObject = root;
        Debug.Log("[StartupMenu] Rebuilt dedicated presentation scene with six slots.");
    }

    private static void CreateCamera(Transform parent)
    {
        var go = new GameObject("Main Camera");
        go.tag = "MainCamera";
        go.transform.SetParent(parent);
        go.transform.position = new Vector3(3.35f, 1.55f, -7.55f);
        go.transform.LookAt(new Vector3(3.35f, 1.48f, 0.25f));
        var camera = go.AddComponent<Camera>();
        camera.fieldOfView = 38f;
        camera.nearClipPlane = 0.1f;
        camera.farClipPlane = 100f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.008f, 0.014f, 0.02f);
        camera.allowHDR = true;
        camera.allowMSAA = true;
        go.AddComponent<StartupCinematicCamera>();
    }

    private static void CreateWorldPlate(Transform parent)
    {
        var plate = GameObject.CreatePrimitive(PrimitiveType.Quad);
        plate.name = "GameWorld_BackgroundPlate";
        plate.transform.SetParent(parent);
        plate.transform.position = new Vector3(3.35f, 2.62f, 7.4f);
        plate.transform.rotation = Quaternion.identity;
        plate.transform.localScale = new Vector3(23.5f, 13.21f, 1f);
        Object.DestroyImmediate(plate.GetComponent<Collider>());

        var material = GetMaterial(AssetRoot + "/M_StartupWorldPlate.mat", "Universal Render Pipeline/Unlit", "Unlit/Texture");
        material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetRoot + "/T_StartupWorldPlate_AAA_v2.png");
        material.color = Color.white;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
        var renderer = plate.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        EditorUtility.SetDirty(material);
    }

    private static void CreateDeck(Transform parent)
    {
        var deck = GameObject.CreatePrimitive(PrimitiveType.Cube);
        deck.name = "Presentation Deck";
        deck.transform.SetParent(parent);
        deck.transform.position = new Vector3(2.45f, -0.09f, 0.35f);
        deck.transform.localScale = new Vector3(15.5f, 0.12f, 5.8f);
        var material = GetMaterial(AssetRoot + "/M_StartupDeck.mat", "Universal Render Pipeline/Lit", "Standard");
        material.color = new Color(0.004f, 0.008f, 0.011f, 1f);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", material.color);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.22f);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0.08f);
        if (material.HasProperty("_SpecularHighlights")) material.SetFloat("_SpecularHighlights", 0f);
        if (material.HasProperty("_EnvironmentReflections")) material.SetFloat("_EnvironmentReflections", 0f);
        deck.GetComponent<MeshRenderer>().sharedMaterial = material;
        EditorUtility.SetDirty(material);
    }

    private static void CreateLighting(Transform parent)
    {
        CreateLight(parent, "Cold Key", LightType.Directional, new Color(0.64f, 0.82f, 1f), 1.25f, new Vector3(42f, -33f, 0f), true);
        CreateLight(parent, "Warm Rim", LightType.Directional, new Color(1f, 0.48f, 0.23f), 0.78f, new Vector3(24f, 142f, 8f), false);
        var hero = CreateLight(parent, "Selection Key", LightType.Point, new Color(1f, 0.42f, 0.17f), 2.15f, Vector3.zero, true);
        hero.transform.position = new Vector3(3.35f, 1.85f, -1.05f);
        hero.range = 3.65f;
    }

    private static void CreateFormation(Transform parent, out StartupPresentationActor[] actors, out Transform[] sockets)
    {
        string[] armorPaths =
        {
            "Assets/Resources/Prefabs/Character/Approved/Light/PF_Kite_Light_Forge_v1.prefab",
            "Assets/Meshes/Character/Approved/Medium/SK_Roamer_Medium_v1.fbx",
            "Assets/Meshes/Character/Approved/Heavy/SK_Breaker_Heavy_v1.fbx",
            "Assets/Meshes/Character/Approved/Heavy/SK_Breaker_Heavy_v1.fbx",
            "Assets/Meshes/Character/Approved/Medium/SK_Roamer_Medium_v1.fbx",
            "Assets/Resources/Prefabs/Character/Approved/Light/PF_Kite_Light_Gale_v1.prefab"
        };
        float[] x = { 0.95f, 2.15f, 3.35f, 4.65f, 5.85f, 7.05f };
        float[] z = { 0.75f, 0.35f, 0f, 0f, 0.35f, 0.75f };
        float[] height = { 2.2f, 2.45f, 2.76f, 2.76f, 2.45f, 2.2f };

        var formation = new GameObject("Armor Formation");
        formation.transform.SetParent(parent);
        actors = new StartupPresentationActor[6];
        sockets = new Transform[6];
        var roamerForge = GetMaterial(AssetRoot + "/M_Roamer_Forge_Placeholder.mat", "Universal Render Pipeline/Lit", "Standard");
        ConfigurePlaceholder(roamerForge, new Color(0.16f, 0.19f, 0.2f), new Color(0.8f, 0.24f, 0.08f));
        var roamerGale = GetMaterial(AssetRoot + "/M_Roamer_Gale_Placeholder.mat", "Universal Render Pipeline/Lit", "Standard");
        ConfigurePlaceholder(roamerGale, new Color(0.12f, 0.25f, 0.27f), new Color(0.05f, 0.72f, 0.88f));
        var breakerForge = GetMaterial(AssetRoot + "/M_Breaker_Forge_Approved.mat", "Universal Render Pipeline/Lit", "Standard");
        ConfigureBreaker(breakerForge, "Forge");
        var breakerGale = GetMaterial(AssetRoot + "/M_Breaker_Gale_Approved.mat", "Universal Render Pipeline/Lit", "Standard");
        ConfigureBreaker(breakerGale, "Gale");
        var selectionMaterial = GetMaterial(AssetRoot + "/M_SelectionHalo.mat", "Universal Render Pipeline/Unlit", "Unlit/Color");
        selectionMaterial.color = new Color(0.03f, 0.72f, 1f, 1f);
        if (selectionMaterial.HasProperty("_BaseColor")) selectionMaterial.SetColor("_BaseColor", selectionMaterial.color);
        EditorUtility.SetDirty(selectionMaterial);

        for (int i = 0; i < 6; i++)
        {
            var slot = new GameObject("Armor Slot " + (i + 1).ToString("00"));
            slot.transform.SetParent(formation.transform);
            slot.transform.localPosition = new Vector3(x[i], 0f, z[i]);
            slot.transform.localRotation = Quaternion.Euler(0f, 180f + (i < 3 ? 4f + i * 2f : -4f - (5 - i) * 2f), 0f);
            actors[i] = slot.AddComponent<StartupPresentationActor>();
            actors[i].phase = i / 6f;
            actors[i].clipIndex = 9;
            actors[i].selectedClipIndex = i == 0 || i == 5 ? 9 : 2;
            actors[i].selected = i == 2;

            var halo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            halo.name = "Selection Halo";
            halo.transform.SetParent(slot.transform);
            halo.transform.localPosition = new Vector3(0f, 0.006f, -0.03f);
            halo.transform.localScale = new Vector3(0.48f, 0.008f, 0.48f);
            halo.GetComponent<MeshRenderer>().sharedMaterial = selectionMaterial;
            halo.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            halo.GetComponent<MeshRenderer>().enabled = i == 2;
            Object.DestroyImmediate(halo.GetComponent<Collider>());

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(armorPaths[i]);
            if (prefab != null)
            {
                var instance = PrefabUtility.InstantiatePrefab(prefab, slot.transform) as GameObject;
                instance.name = "Armor_" + (i + 1).ToString("00") + "_" + prefab.name;
                instance.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                NormalizeHeight(instance, height[i]);
                if (i == 1) ApplyMaterial(instance, roamerForge);
                if (i == 2) ApplyMaterial(instance, breakerForge);
                if (i == 3) ApplyMaterial(instance, breakerGale);
                if (i == 4) ApplyMaterial(instance, roamerGale);
                bool hasHumanoidAnimator = EnsureHumanoidAnimator(instance, armorPaths[i]);
                if (!hasHumanoidAnimator)
                {
                    var procedural = instance.AddComponent<StartupProceduralRigMotion>();
                    procedural.actor = actors[i];
                    procedural.phase = actors[i].phase;
                }
                StripInstance(instance, i == 2 || i == 3);
            }

            var socket = new GameObject("Weapon Display Socket");
            socket.transform.SetParent(slot.transform);
            socket.transform.localPosition = new Vector3(i < 3 ? -0.58f : 0.58f, 0.72f, -0.38f);
            socket.transform.localRotation = Quaternion.Euler(12f, i < 3 ? -18f : 198f, 78f);
            sockets[i] = socket.transform;
        }
    }

    private static void CreateDirector(Transform parent, StartupPresentationActor[] actors, Transform[] sockets)
    {
        var go = new GameObject("Presentation Director");
        go.transform.SetParent(parent);
        var director = go.AddComponent<StartupPresentationDirector>();
        var serialized = new SerializedObject(director);
        SetArray(serialized.FindProperty("actors"), actors.Cast<Object>().ToArray());
        SetArray(serialized.FindProperty("weaponSockets"), sockets.Cast<Object>().ToArray());
        string[] paths =
        {
            "Assets/Content/Weapons/LockedModels/chaingun.fbx",
            "Assets/Content/Weapons/LockedModels/grenade-launcher.fbx",
            "Assets/Content/Weapons/LockedModels/mortar.fbx",
            "Assets/Content/Weapons/LockedModels/spinfusor-edited.fbx",
            "Assets/Content/Weapons/LockedModels/spinfusor.fbx"
        };
        SetArray(serialized.FindProperty("weaponPrefabs"), paths.Select(AssetDatabase.LoadAssetAtPath<GameObject>).Where(x => x != null).Cast<Object>().ToArray());
        SetArray(serialized.FindProperty("armorHitZones"), Enumerable.Range(1, 6).Select(i => GameObject.Find("Armor Selector " + i.ToString("00")).GetComponent<RectTransform>()).Cast<Object>().ToArray());
        SetArray(serialized.FindProperty("armorSlotLabels"), Enumerable.Range(1, 6).Select(i => GameObject.Find("Armor Selector Label " + i.ToString("00")).GetComponent<Text>()).Cast<Object>().ToArray());
        SetArray(serialized.FindProperty("armorSlotIndicators"), Enumerable.Range(1, 6).Select(i => GameObject.Find("Armor Selector Indicator " + i.ToString("00")).GetComponent<Image>()).Cast<Object>().ToArray());
        string[] labels =
        {
            "LIGHT  —  KITE FRAME  //  FORGE",
            "MEDIUM  —  ROAMER FRAME  //  FORGE",
            "HEAVY  —  BREAKER FRAME  //  FORGE",
            "HEAVY  —  BREAKER FRAME  //  GALE",
            "MEDIUM  —  ROAMER FRAME  //  GALE",
            "LIGHT  —  KITE FRAME  //  GALE"
        };
        var labelProperty = serialized.FindProperty("armorLabels");
        labelProperty.arraySize = labels.Length;
        for (int i = 0; i < labels.Length; i++) labelProperty.GetArrayElementAtIndex(i).stringValue = labels[i];
        serialized.FindProperty("selectedLabel").objectReferenceValue = GameObject.Find("Armor Name").GetComponent<Text>();
        serialized.FindProperty("statusLabel").objectReferenceValue = GameObject.Find("Armor Hint").GetComponent<Text>();
        serialized.FindProperty("frameCounterLabel").objectReferenceValue = GameObject.Find("Frame Counter").GetComponent<Text>();
        serialized.FindProperty("selectionLight").objectReferenceValue = GameObject.Find("Selection Key").GetComponent<Light>();
        serialized.FindProperty("selectedIndex").intValue = 2;
        serialized.FindProperty("randomSeed").intValue = 0;
        serialized.FindProperty("targetWeaponLength").floatValue = 1.05f;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void CreateInterface(Transform parent)
    {
        var go = new GameObject("Startup Menu UI", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        go.transform.SetParent(parent);
        go.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        go.GetComponent<Canvas>().sortingOrder = 100;
        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        AddImage(go.transform, "Left Cinematic Shade", new Color(0.006f, 0.014f, 0.02f, 0.88f), new Vector2(0f, 0f), new Vector2(0.315f, 1f));
        AddText(go.transform, "System Eyebrow", "FRONTIER NETWORK  /  RIDER ACCESS", 9f, FontStyle.Bold, new Color(0.33f, 0.58f, 0.67f), new Vector2(0.048f, 0.932f), new Vector2(0.29f, 0.956f), TextAnchor.MiddleLeft, 1f);
        AddText(go.transform, "Brand Let", "LET", 14f, FontStyle.Bold, new Color(0.62f, 0.72f, 0.77f), new Vector2(0.048f, 0.885f), new Vector2(0.12f, 0.92f), TextAnchor.MiddleLeft, 2f);
        AddText(go.transform, "Brand Gravity", "GRAVITY", 43f, FontStyle.Bold, new Color(0.95f, 0.98f, 1f), new Vector2(0.047f, 0.814f), new Vector2(0.288f, 0.885f), TextAnchor.MiddleLeft, 4.5f);
        AddText(go.transform, "Brand Wait", "WAIT", 27f, FontStyle.Bold, new Color(0.83f, 0.94f, 0.98f), new Vector2(0.188f, 0.775f), new Vector2(0.289f, 0.822f), TextAnchor.MiddleRight, 3f);
        var routeCut = AddImage(go.transform, "Wordmark Route Cut", new Color(0.18f, 0.84f, 1f, 0.96f), new Vector2(0.168f, 0.798f), new Vector2(0.205f, 0.802f));
        routeCut.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 11f);
        AddImage(go.transform, "Signal Line", new Color(0.12f, 0.82f, 1f, 0.92f), new Vector2(0.047f, 0.759f), new Vector2(0.26f, 0.763f));
        AddText(go.transform, "Subtitle", "EVERY SURFACE IS MOVEMENT.", 11f, FontStyle.Bold, new Color(0.25f, 0.84f, 1f), new Vector2(0.048f, 0.716f), new Vector2(0.29f, 0.751f), TextAnchor.MiddleLeft, 2.2f);
        AddImage(go.transform, "Active Navigation Backing", new Color(0.05f, 0.32f, 0.40f, 0.32f), new Vector2(0.042f, 0.653f), new Vector2(0.278f, 0.702f));
        AddImage(go.transform, "Active Navigation Rail", new Color(0.19f, 0.84f, 1f, 0.95f), new Vector2(0.042f, 0.653f), new Vector2(0.0445f, 0.702f));
        AddText(go.transform, "Navigation", "<color=#82E7FF>01</color>   PLAY\n\n<color=#667681>02</color>   LOADOUT\n\n<color=#667681>03</color>   SETTINGS\n\n<color=#667681>04</color>   QUIT", 22f, FontStyle.Normal, new Color(0.82f, 0.87f, 0.9f), new Vector2(0.048f, 0.40f), new Vector2(0.285f, 0.69f), TextAnchor.UpperLeft, 1.2f);
        AddText(go.transform, "Armor Name", "HEAVY  —  BREAKER FRAME  //  FORGE", 17f, FontStyle.Bold, new Color(0.85f, 0.94f, 0.98f), new Vector2(0.37f, 0.082f), new Vector2(0.68f, 0.125f), TextAnchor.MiddleLeft, 1.3f);
        AddText(go.transform, "Armor Hint", "A / D  OR CLICK  SELECT FRAME     •     R  REROLL     •     RANDOMIZED LOADOUT", 11f, FontStyle.Normal, new Color(0.38f, 0.56f, 0.64f), new Vector2(0.37f, 0.047f), new Vector2(0.77f, 0.085f), TextAnchor.MiddleLeft, 1.7f);
        AddImage(go.transform, "Bottom Rule", new Color(0.1f, 0.66f, 0.82f, 0.62f), new Vector2(0.37f, 0.132f), new Vector2(0.69f, 0.1345f));
        AddText(go.transform, "Frame Counter", "03  /  06", 11f, FontStyle.Bold, new Color(0.53f, 0.83f, 0.92f), new Vector2(0.655f, 0.087f), new Vector2(0.718f, 0.124f), TextAnchor.MiddleRight, 1.5f);
        CreateArmorSelector(go.transform);
        AddText(go.transform, "Movement Line", "DIVE.   <color=#49D9F4>DRIFT.</color>   FLY.", 12f, FontStyle.Bold, new Color(0.72f, 0.81f, 0.85f), new Vector2(0.048f, 0.098f), new Vector2(0.29f, 0.135f), TextAnchor.MiddleLeft, 1.4f);
        AddText(go.transform, "Build Mark", "LET GRAVITY WAIT  //  PRESENTATION BUILD", 9.5f, FontStyle.Normal, new Color(0.31f, 0.41f, 0.46f), new Vector2(0.047f, 0.035f), new Vector2(0.29f, 0.065f), TextAnchor.MiddleLeft, 1f);
    }

    private static void CreateArmorSelector(Transform parent)
    {
        string[] labels = { "LIGHT / KITE", "MEDIUM / ROAMER", "HEAVY / BREAKER", "HEAVY / BREAKER", "MEDIUM / ROAMER", "LIGHT / KITE" };
        const float left = 0.35f;
        const float right = 0.79f;
        float width = (right - left) / labels.Length;
        AddText(parent, "Forge Selector Header", "FORGE  /  HOLD THE LINE TRUE", 8f, FontStyle.Bold, new Color(1f, 0.42f, 0.17f, 0.9f), new Vector2(left, 0.196f), new Vector2(left + width * 3f - 0.003f, 0.216f), TextAnchor.MiddleLeft, 0.8f);
        AddText(parent, "Gale Selector Header", "GALE  /  LEAVE A WAY THROUGH", 8f, FontStyle.Bold, new Color(0.15f, 0.85f, 0.51f, 0.9f), new Vector2(left + width * 3f, 0.196f), new Vector2(right, 0.216f), TextAnchor.MiddleRight, 0.8f);
        for (int i = 0; i < labels.Length; i++)
        {
            float minX = left + i * width;
            float maxX = minX + width - 0.003f;
            var backing = AddImage(parent, "Armor Selector " + (i + 1).ToString("00"), new Color(0.015f, 0.045f, 0.058f, 0.42f), new Vector2(minX, 0.155f), new Vector2(maxX, 0.194f));
            backing.raycastTarget = false;
            AddText(parent, "Armor Selector Label " + (i + 1).ToString("00"), labels[i], 9f, FontStyle.Bold, new Color(0.36f, 0.49f, 0.55f, 0.82f), new Vector2(minX + 0.004f, 0.157f), new Vector2(maxX - 0.004f, 0.19f), TextAnchor.MiddleCenter, 0.8f);
            AddImage(parent, "Armor Selector Indicator " + (i + 1).ToString("00"), new Color(0.08f, 0.2f, 0.24f, 0.42f), new Vector2(minX, 0.151f), new Vector2(maxX, 0.154f));
        }
    }

    private static void CreateDeckAccents(Transform parent)
    {
        var material = GetMaterial(AssetRoot + "/M_StartupAccent.mat", "Universal Render Pipeline/Unlit", "Unlit/Color");
        material.color = new Color(0.05f, 0.82f, 1f, 1f);
        EditorUtility.SetDirty(material);
        for (int i = 0; i < 4; i++)
        {
            var strip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            strip.name = "Deck Signal " + (i + 1).ToString("00");
            strip.transform.SetParent(parent);
            strip.transform.position = new Vector3(-0.2f + i * 2.05f, 0.002f, -0.55f + (i % 2) * 0.18f);
            strip.transform.localScale = new Vector3(0.9f, 0.012f, 0.025f);
            strip.GetComponent<MeshRenderer>().sharedMaterial = material;
            strip.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            Object.DestroyImmediate(strip.GetComponent<Collider>());
        }
    }

    private static Image AddImage(Transform parent, string name, Color color, Vector2 min, Vector2 max)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var image = go.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        SetRect(image.rectTransform, min, max);
        return image;
    }

    private static void AddText(Transform parent, string name, string value, float size, FontStyle style, Color color, Vector2 min, Vector2 max, TextAnchor align, float spacing)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        go.transform.SetParent(parent, false);
        var text = go.GetComponent<Text>();
        text.text = value;
        text.font = AssetDatabase.LoadAssetAtPath<Font>(InterfaceFontPath) ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = Mathf.RoundToInt(size);
        text.fontStyle = style;
        text.color = color;
        text.alignment = align;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;
        var shadow = go.AddComponent<Shadow>();
        shadow.effectColor = name == "Title" ? new Color(0f, 0.18f, 0.25f, 0.72f) : new Color(0f, 0f, 0f, 0.55f);
        shadow.effectDistance = name == "Title" ? new Vector2(2f, -2f) : new Vector2(1f, -1f);
        shadow.useGraphicAlpha = true;
        SetRect(text.rectTransform, min, max);
    }

    private static void SetRect(RectTransform rect, Vector2 min, Vector2 max)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static Light CreateLight(Transform parent, string name, LightType type, Color color, float intensity, Vector3 euler, bool shadows)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent);
        go.transform.rotation = Quaternion.Euler(euler);
        var light = go.AddComponent<Light>();
        light.type = type;
        light.color = color;
        light.intensity = intensity;
        light.shadows = shadows ? LightShadows.Soft : LightShadows.None;
        return light;
    }

    private static void NormalizeHeight(GameObject instance, float target)
    {
        var renderers = instance.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return;
        var bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        if (bounds.size.y > 0.001f) instance.transform.localScale *= target / bounds.size.y;
        renderers = instance.GetComponentsInChildren<Renderer>(true);
        bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        instance.transform.position += Vector3.up * -bounds.min.y;
    }

    private static void StripInstance(GameObject instance, bool shadows)
    {
        foreach (var item in instance.GetComponentsInChildren<MonoBehaviour>(true))
            if (!(item is StartupProceduralRigMotion))
                item.enabled = false;
        foreach (var item in instance.GetComponentsInChildren<Collider>(true)) item.enabled = false;
        foreach (var item in instance.GetComponentsInChildren<Rigidbody>(true)) { item.isKinematic = true; item.detectCollisions = false; }
        foreach (var item in instance.GetComponentsInChildren<AudioSource>(true)) item.enabled = false;
        foreach (var item in instance.GetComponentsInChildren<ParticleSystem>(true)) item.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        foreach (var item in instance.GetComponentsInChildren<Renderer>(true)) { item.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off; item.receiveShadows = true; }
        var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/Animations/TarsiegeMovementSuite/TarsiegeMovementSuite_Showcase.controller");
        foreach (var item in instance.GetComponentsInChildren<Animator>(true))
        {
            if (item.avatar == null || !item.avatar.isValid || !item.avatar.isHuman)
            {
                item.enabled = false;
                continue;
            }
            item.runtimeAnimatorController = controller;
            item.applyRootMotion = false;
            item.updateMode = AnimatorUpdateMode.Normal;
            item.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            item.speed = 0.62f;
            item.enabled = true;
        }
    }

    private static bool EnsureHumanoidAnimator(GameObject instance, string sourcePath)
    {
        Animator animator = instance.GetComponentInChildren<Animator>(true);
        if (animator != null && animator.avatar != null && animator.avatar.isValid && animator.avatar.isHuman)
            return true;

        Avatar avatar = AssetDatabase.LoadAllAssetsAtPath(sourcePath)
            .OfType<Avatar>()
            .FirstOrDefault(candidate => candidate != null && candidate.isValid && candidate.isHuman);
        if (avatar == null)
            return false;

        if (animator == null)
            animator = instance.AddComponent<Animator>();
        animator.avatar = avatar;
        return true;
    }

    private static void ApplyMaterial(GameObject instance, Material material)
    {
        foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
        {
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++) materials[i] = material;
            renderer.sharedMaterials = materials;
        }
    }

    private static void ConfigurePlaceholder(Material material, Color baseColor, Color emission)
    {
        material.color = baseColor;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", baseColor);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0.72f);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.42f);
        if (material.HasProperty("_EmissionColor")) material.SetColor("_EmissionColor", emission * 0.35f);
        material.EnableKeyword("_EMISSION");
        EditorUtility.SetDirty(material);
    }

    private static void ConfigureBreaker(Material material, string faction)
    {
        const string root = "Assets/Resources/Textures/Character/BreakerHeavyApproved/T_Breaker_";
        var baseMap = AssetDatabase.LoadAssetAtPath<Texture2D>(root + faction + "_BaseColor.png");
        var metallic = AssetDatabase.LoadAssetAtPath<Texture2D>(root + faction + "_MetallicSmoothness.png");
        var emission = AssetDatabase.LoadAssetAtPath<Texture2D>(root + faction + "_Emissive.png");
        var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(root + "NormalGL.png");
        material.color = Color.white;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", baseMap);
        if (material.HasProperty("_MetallicGlossMap")) material.SetTexture("_MetallicGlossMap", metallic);
        if (material.HasProperty("_BumpMap")) material.SetTexture("_BumpMap", normal);
        if (material.HasProperty("_EmissionMap")) material.SetTexture("_EmissionMap", emission);
        if (material.HasProperty("_EmissionColor")) material.SetColor("_EmissionColor", Color.white * 0.8f);
        material.EnableKeyword("_METALLICSPECGLOSSMAP");
        material.EnableKeyword("_NORMALMAP");
        material.EnableKeyword("_EMISSION");
        EditorUtility.SetDirty(material);
    }

    private static void SetArray(SerializedProperty property, Object[] values)
    {
        property.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }

    private static Material GetMaterial(string path, string preferred, string fallback)
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        var shader = Shader.Find(preferred) ?? Shader.Find(fallback) ?? Shader.Find("Standard");
        if (material == null) { material = new Material(shader); AssetDatabase.CreateAsset(material, path); }
        else material.shader = shader;
        return material;
    }

    private static void EnsureFolder(string path)
    {
        string[] parts = path.Split('/');
        string current = parts[0];
        for (int i = 1; i < parts.Length; i++)
        {
            string next = current + "/" + parts[i];
            if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
            current = next;
        }
    }
}
#endif
