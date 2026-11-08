using System.Collections.Generic;
using Tarsiege;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tarsiege.Editor
{
    /// <summary>
    /// Removes presentation-only scene objects from the transient copy Unity processes
    /// for a dedicated-server build. The source scene and prefabs are never modified.
    /// </summary>
    public sealed class DedicatedServerSceneStripper : IProcessSceneWithReport
    {
        static readonly HashSet<string> PresentationRoots = new HashSet<string>
        {
            "UI",
            "SettingsUI",
            "PauseUI",
            "CommandMapUI",
            "TuningUI",
            "MenuUI",
            "MultiplayerUI",
            "CreditsUI",
            "Sun",
            "Global Volume",
            "Main Camera",
            "SkyDirector",
            "SkyRig",
        };

        public int callbackOrder => -1000;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null ||
                report.summary.platformGroup != BuildTargetGroup.Standalone ||
                report.summary.GetSubtarget<StandaloneBuildSubtarget>() !=
                    StandaloneBuildSubtarget.Server)
                return;

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (PresentationRoots.Contains(root.name))
                {
                    Object.DestroyImmediate(root);
                    continue;
                }

                // Remove presentation scripts before the engine components they require.
                // Unity refuses to remove a required AudioSource/Camera/Renderer while its
                // dependent MonoBehaviour is still attached to the transient build scene.
                Remove<SfxSourceTag>(root);
                Remove<FrameBudgetMonitor>(root);
                Remove<VisualQualityController>(root);
                Remove<DynamicResolutionController>(root);
                Remove<MinimapSystem>(root);
                Remove<PingSystem>(root);
                Remove<SkiFlowFeedback>(root);
                Remove<NightVisionController>(root);
                Remove<NightModeController>(root);
                Remove<BESViewmodelWatcher>(root);
                Remove<SkiTrailController>(root);
                Remove<PhotoMode>(root);
                Remove<TeamMarkers>(root);
                Remove<HostileHighlighter>(root);
                // SpotHud is pure HUD. SpotSystem goes too: spots are a client-side
                // designation aid with no authoritative state behind them.
                Remove<SpotHud>(root);
                Remove<SpotSystem>(root);

                // Package presentation components can carry RequireComponent edges to
                // Light/Camera. Remove them by assembly before the engine components so
                // Unity does not record false build errors while processing its transient
                // scene copy. This deliberately does not mutate the source scene.
                foreach (MonoBehaviour behaviour in
                         root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (behaviour == null) continue;
                    string assembly = behaviour.GetType().Assembly.GetName().Name;
                    if (assembly.StartsWith("Unity.RenderPipelines.Universal") ||
                        assembly == "Unity.Cinemachine" ||
                        assembly.StartsWith("Tarsiege.Presentation"))
                        Object.DestroyImmediate(behaviour);
                }

                Remove<Renderer>(root);
                Remove<Light>(root);
                Remove<ReflectionProbe>(root);
                Remove<Camera>(root);
                Remove<AudioSource>(root);
                Remove<AudioListener>(root);
                Remove<AudioReverbZone>(root);
                Remove<ParticleSystem>(root);
            }
        }

        static void Remove<T>(GameObject root) where T : Component
        {
            foreach (T component in root.GetComponentsInChildren<T>(true))
                Object.DestroyImmediate(component);
        }
    }
}
