using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Stands up the URP pipeline asset and an empty probe scene matched to the HDRP baseline
    /// (camera + directional light + one cube, shadows 60 m / 2 cascades, HDR on, MSAA off,
    /// SMAA, and the same post stack) so the two floors can be compared like for like.
    /// </summary>
    public static class UrpBootstrap
    {
        const string SettingsDir = "Assets/Settings";
        const string ScenePath = "Assets/Scenes/_PerfEmpty.unity";

        public static void Run()
        {
            try
            {
                Directory.CreateDirectory(SettingsDir);
                Directory.CreateDirectory("Assets/Scenes");

                var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(rendererData, $"{SettingsDir}/URP_Renderer.asset");

                UniversalRenderPipelineAsset urp =
                    UniversalRenderPipelineAsset.Create(rendererData);
                urp.name = "URP_M4_1080p";
                urp.msaaSampleCount = 4;
                urp.supportsHDR = true;
                urp.shadowDistance = 60f;                // matches Performance tier
                urp.shadowCascadeCount = 2;
                urp.renderScale = 1f;
                urp.supportsCameraDepthTexture = true;
                urp.supportsCameraOpaqueTexture = false;
                AssetDatabase.CreateAsset(urp, $"{SettingsDir}/URP_M4_1080p.asset");

                GraphicsSettings.defaultRenderPipeline = urp;
                QualitySettings.renderPipeline = urp;

                var scene = EditorSceneManager.NewScene(
                    NewSceneSetup.EmptyScene, NewSceneMode.Single);

                var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
                camGo.transform.position = new Vector3(0f, 2f, -6f);
                Camera cam = camGo.AddComponent<Camera>();
                cam.farClipPlane = 2200f;
                UniversalAdditionalCameraData camData =
                    camGo.AddComponent<UniversalAdditionalCameraData>();
                camData.renderPostProcessing = true;
                camData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;

                var lightGo = new GameObject("Directional Light");
                lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
                Light light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 3f;
                light.shadows = LightShadows.Soft;

                GameObject.CreatePrimitive(PrimitiveType.Cube).transform.position = Vector3.zero;

                // Match HDRP's global volume stack so post cost is not silently excluded.
                var profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, $"{SettingsDir}/URP_GlobalVolume.asset");
                profile.Add<Tonemapping>(true).mode.Override(TonemappingMode.ACES);
                Bloom bloom = profile.Add<Bloom>(true);
                bloom.intensity.Override(0.4f);
                profile.Add<FilmGrain>(false).intensity.Override(0f);
                profile.Add<ChromaticAberration>(false).intensity.Override(0f);
                EditorUtility.SetDirty(profile);

                var volumeGo = new GameObject("Global Volume");
                Volume volume = volumeGo.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.profile = profile;

                new GameObject("Managers").AddComponent<FrameBudgetMonitor>();

                EditorSceneManager.SaveScene(scene, ScenePath);

                PlayerSettings.runInBackground = true;
                PlayerSettings.enableFrameTimingStats = true;
                PlayerSettings.colorSpace = ColorSpace.Linear;
                PlayerSettings.companyName = "Uptuse";
                PlayerSettings.productName = "Let Gravity Wait";
                AssetDatabase.SaveAssets();

                var options = new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = "Builds/LetGravityWait.app",
                    target = BuildTarget.StandaloneOSX,
                    options = BuildOptions.None
                };
                BuildReport report = BuildPipeline.BuildPlayer(options);
                if (report.summary.result != BuildResult.Succeeded)
                {
                    Debug.LogError($"[UrpBootstrap] BUILD FAILED: {report.summary.result} " +
                                   $"errors={report.summary.totalErrors}");
                    EditorApplication.Exit(1);
                    return;
                }
                Debug.Log($"[UrpBootstrap] OK Builds/LetGravityWait.app " +
                          $"({report.summary.totalSize / (1024 * 1024)} MB)");
                EditorApplication.Exit(0);
            }
            catch (System.Exception e)
            {
                Debug.LogError("[UrpBootstrap] FAILED: " + e);
                EditorApplication.Exit(1);
            }
        }
    }
}
