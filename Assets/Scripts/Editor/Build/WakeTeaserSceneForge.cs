using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tarsiege.EditorBuild
{
    internal static class WakeTeaserSceneForge
    {
        internal const string ScenePath =
            "Assets/Scenes/Presentation/WakeTeaserBowl.unity";

        [MenuItem("Let Gravity Wait/Presentation/Build Wake Teaser Bowl")]
        internal static void Build()
        {
            Scene original = SceneManager.GetActiveScene();
            Scene teaser = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(teaser);

            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            Camera camera = cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            camera.allowHDR = true;
            camera.fieldOfView = 52f;
            camera.nearClipPlane = 0.08f;
            camera.farClipPlane = 1400f;
            camera.transform.position = new Vector3(0f, 4.35f, -11.2f);

            var lightObject = new GameObject("Wake Teaser Cool Key");
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.35f;
            light.color = new Color(0.82f, 0.9f, 1f);
            light.transform.rotation = Quaternion.Euler(34f, -28f, 0f);

            var directorObject = new GameObject("Wake Teaser Bowl Director");
            WakeTeaserBowlDirector director =
                directorObject.AddComponent<WakeTeaserBowlDirector>();
            director.ConfigureScene(
                camera,
                light,
                LoadClip("Assets/Audio/Generated/wind_loop.wav"),
                LoadClip("Assets/Audio/Generated/meteor_rumble.wav"),
                LoadClip("Assets/Audio/Generated/jet_loop.wav"),
                LoadClip("Assets/Vefects/Easy Shockwaves VFX URP/Audio/WAV/" +
                         "SFX_Vefects_Shockwave_14_500ms.wav"));

            EnsureFolder("Assets/Scenes", "Presentation");
            EditorSceneManager.SaveScene(teaser, ScenePath);
            AddToBuildSettings();
            EditorUtility.SetDirty(director);
            AssetDatabase.SaveAssets();

            if (original.IsValid() && original.isLoaded)
                SceneManager.SetActiveScene(original);
            EditorSceneManager.CloseScene(teaser, true);
            Debug.Log("[WakeTeaser] Built reusable cinematic scene: " + ScenePath);
        }

        static AudioClip LoadClip(string path)
        {
            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip == null)
                Debug.LogWarning("[WakeTeaser] Optional audio clip missing: " + path);
            return clip;
        }

        static void EnsureFolder(string parent, string child)
        {
            string path = parent + "/" + child;
            if (!AssetDatabase.IsValidFolder(path))
                AssetDatabase.CreateFolder(parent, child);
        }

        static void AddToBuildSettings()
        {
            EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
            if (scenes.Any(scene => scene.path == ScenePath)) return;
            EditorBuildSettings.scenes = scenes.Concat(new[]
            {
                new EditorBuildSettingsScene(ScenePath, true)
            }).ToArray();
        }
    }
}
