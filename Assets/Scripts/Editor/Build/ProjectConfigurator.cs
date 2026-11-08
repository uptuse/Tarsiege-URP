using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Layers, collision matrix, gravity/timestep, player settings, input handler,
    /// UI Toolkit PanelSettings, build scene list. Mirrors Tarsiege.GameLayers.
    /// </summary>
    internal static class ProjectConfigurator
    {
        const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";
        const string PanelSettingsPath = "Assets/Resources/UI/TarsiegePanelSettings.asset";
        const string LegacyThemePath = "Assets/Resources/UI/TarsiegeTheme.asset";
        const string ThemeTssPath = "Assets/Resources/UI/TarsiegeTheme.tss";
        const string DefaultThemePath = "Assets/UI Toolkit/UnityThemes/UnityDefaultRuntimeTheme.tss";

        internal static void Run()
        {
            ConfigureLayers();
            ConfigureCollisionMatrix();
            ConfigurePhysicsAndTime();
            ConfigurePlayerSettings();
            ConfigureActiveInputHandler();
            CreatePanelSettings();
            ConfigureBuildScenes();
        }

        // Layer indices must match Assets/Scripts/Runtime/Core/GameLayers.cs.
        static readonly (int index, string name)[] Layers =
        {
            (6, "Player"),
            (7, "Vehicle"),
            (8, "Projectile"),
            (9, "BaseObject"),
            (10, "Deployable"),
            (11, "Terrain"),
            (12, "ForceField"),
            (13, "Sensor"),
            (14, "Interactable"),
            (15, "SkyObject"),
            (16, "InteriorSkiable"),
        };

        static void ConfigureLayers()
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
            if (assets == null || assets.Length == 0)
                throw new InvalidOperationException("TagManager.asset not found");
            var tagManager = new SerializedObject(assets[0]);
            SerializedProperty layersProp = tagManager.FindProperty("layers");
            if (layersProp == null || !layersProp.isArray)
                throw new InvalidOperationException("TagManager 'layers' property not found");

            foreach (var (index, name) in Layers)
            {
                SerializedProperty el = layersProp.GetArrayElementAtIndex(index);
                el.stringValue = name;
            }
            tagManager.ApplyModifiedProperties();
            Forge.Ok("ProjectSettings/TagManager.asset (layers 6-15)");
        }

        static void ConfigureCollisionMatrix()
        {
            const int Projectile = 8, Deployable = 10, Sensor = 13;

            // Sensor layer is trigger-query only: ignore against everything.
            for (int i = 0; i < 32; i++)
                Physics.IgnoreLayerCollision(Sensor, i, true);

            // Projectiles never collide with each other.
            Physics.IgnoreLayerCollision(Projectile, Projectile, true);
            Physics.IgnoreLayerCollision(Projectile, Sensor, true);

            // Deployable x Projectile must collide (default on; set explicitly for idempotence).
            Physics.IgnoreLayerCollision(Deployable, Projectile, false);

            Forge.Ok("ProjectSettings/DynamicsManager.asset (collision matrix)");
        }

        static void ConfigurePhysicsAndTime()
        {
            // Gravity: set live value AND persist via DynamicsManager.
            Physics.gravity = new Vector3(0f, -20f, 0f);
            var dynAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/DynamicsManager.asset");
            if (dynAssets != null && dynAssets.Length > 0)
            {
                var dyn = new SerializedObject(dynAssets[0]);
                Forge.SetProp(dyn, "m_Gravity", p => p.vector3Value = new Vector3(0f, -20f, 0f));
                dyn.ApplyModifiedProperties();
            }
            else
            {
                Debug.LogWarning("[Forge] DynamicsManager.asset not loadable; relied on Physics.gravity only.");
            }

            var timeAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TimeManager.asset");
            if (timeAssets != null && timeAssets.Length > 0)
            {
                var time = new SerializedObject(timeAssets[0]);
                Forge.SetProp(time, "Fixed Timestep", p => p.floatValue = 0.02f);
                time.ApplyModifiedProperties();
            }
            Time.fixedDeltaTime = 0.02f;

            // VSync on: caps the M4 laptop at 120/60 Hz — thermal stability keeps the
            // bookmark stopwatch numbers honest (uncapped runs throttle mid-session).
            QualitySettings.vSyncCount = 1;
            Forge.Ok("ProjectSettings (gravity -20, fixedTimestep 0.02, vsync 1)");
        }

        static void ConfigurePlayerSettings()
        {
            PlayerSettings.productName = "Let Gravity Wait";
            PlayerSettings.companyName = "Uptuse";
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.defaultScreenWidth = 1920;
            PlayerSettings.defaultScreenHeight = 1080;
            PlayerSettings.macRetinaSupport = true;
            Forge.Ok("ProjectSettings/ProjectSettings.asset (player settings)");
        }

        static void ConfigureActiveInputHandler()
        {
            // 0 = legacy Input Manager, 1 = Input System package, 2 = both.
            try
            {
                var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
                if (assets == null || assets.Length == 0)
                {
                    Debug.LogWarning("[Forge] ProjectSettings.asset not loadable; activeInputHandler unchanged.");
                    return;
                }
                var so = new SerializedObject(assets[0]);
                SerializedProperty p = so.FindProperty("activeInputHandler");
                if (p == null)
                {
                    Debug.LogWarning("[Forge] 'activeInputHandler' property not found; skipped (set manually if needed).");
                    return;
                }
                p.intValue = 1;
                so.ApplyModifiedProperties();
                Forge.Ok("ProjectSettings (activeInputHandler = InputSystem)");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] Could not set activeInputHandler: " + e.Message);
            }
        }

        static void CreatePanelSettings()
        {
            Forge.EnsureFolder("Assets/Resources/UI");

            // Theme: a REAL theme is mandatory. The previous empty-ThemeStyleSheet fallback
            // left the runtime panel without the default styles, which collapsed
            // UIDocument.rootVisualElement to a zero-height layout: the reticle anchored to
            // y=0 and every bottom-anchored HUD element sat off-screen. Kill the stale empty
            // asset and import the built-in default theme through a .tss file instead.
            if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(LegacyThemePath) != null)
                AssetDatabase.DeleteAsset(LegacyThemePath);

            ThemeStyleSheet theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(DefaultThemePath);
            if (theme == null)
            {
                Forge.WriteBytesAndImport(ThemeTssPath,
                    System.Text.Encoding.UTF8.GetBytes("@import url(\"unity-theme://default\");\n"));
                theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemeTssPath);
            }
            if (theme == null)
                throw new InvalidOperationException(
                    "Runtime theme failed to import (" + ThemeTssPath +
                    "); an empty theme would zero the whole HUD layout.");

            var panel = ScriptableObject.CreateInstance<PanelSettings>();
            panel.name = "TarsiegePanelSettings";
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(1920, 1080);
            panel.match = 0.5f;
            panel.themeStyleSheet = theme; // hard requirement — let any exception fail the step
            Forge.CreateAsset(panel, PanelSettingsPath);
        }

        static void ConfigureBuildScenes()
        {
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true)
            };
            Forge.Ok("EditorBuildSettings (" + ScenePath + ")");
        }
    }
}
