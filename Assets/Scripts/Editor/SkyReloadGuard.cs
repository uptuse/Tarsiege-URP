using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tarsiege.EditorTools
{
    /// <summary>
    /// Keeps the sky alive across domain reloads, and keeps the DontSave skybox
    /// instance out of the saved scene file.
    ///
    /// <para><b>Why the sky disappears.</b> <see cref="Tarsiege.SkyDirector"/> cannot write
    /// exposure/tint/blend to the shared <c>TarsiegeSky.mat</c> asset — that would dirty the
    /// project on every frame — so it clones it with <see cref="HideFlags.DontSave"/> and
    /// installs the clone into <see cref="RenderSettings.skybox"/>. A domain reload destroys
    /// that clone. SkyDirector is deliberately NOT <c>[ExecuteAlways]</c> (its Update drives
    /// pools, audio and a weather FSM that have no business running in edit mode), so in edit
    /// mode nothing ever calls <see cref="Tarsiege.SkyDirector.ApplyImmediate"/> again and the
    /// sky simply stays gone for the rest of the session. Anything that triggers a reload does
    /// it: deleting assets, editing a script, a package refresh.</para>
    ///
    /// <para><b>Why it could become permanent.</b> <c>RenderSettings.skybox</c> is SCENE state.
    /// Save the scene while the clone is destroyed and <c>m_SkyboxMaterial</c> serialises as
    /// <c>{fileID: 0}</c> — the reference is gone from the scene file and no reload restores it.
    /// Save while the clone is merely *alive* and it serialises as a reference to an object that
    /// will not exist next session, which is the same outcome one reload later.
    /// <see cref="ApvForge"/> makes this reachable without anyone touching Ctrl-S: it saves the
    /// scene itself right after a probe bake.</para>
    ///
    /// Two guards, both edit-mode only:
    /// <list type="number">
    /// <item>after a reload / scene open / leaving play mode, if the skybox is null, drive one
    /// <c>ApplyImmediate()</c> to rebuild the instance;</item>
    /// <item>around a scene save, swap the DontSave instance out for the source ASSET so the
    /// scene file records something that still exists tomorrow, then swap the live instance
    /// back afterwards.</item>
    /// </list>
    ///
    /// SkyDirector itself is untouched — its runtime semantics are correct, it was only ever
    /// missing an edit-mode heartbeat.
    /// </summary>
    [InitializeOnLoad]
    internal static class SkyReloadGuard
    {
        const string SkyAssetPath = "Assets/Settings/TarsiegeSky.mat";

        /// <summary>The live DontSave instance parked during a save, restored after.</summary>
        static Material _parked;

        static SkyReloadGuard()
        {
            // delayCall rather than the static ctor body: on assembly reload the scene is not
            // guaranteed loaded yet, so FindAnyObjectByType would come back empty.
            EditorApplication.delayCall += Restore;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorSceneManager.sceneSaving += OnSceneSaving;
            EditorSceneManager.sceneSaved += OnSceneSaved;
        }

        static void OnSceneOpened(Scene scene, OpenSceneMode mode)
            => EditorApplication.delayCall += Restore;

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            // Leaving play mode tears down the play-mode instance the same way a reload does.
            if (change == PlayModeStateChange.EnteredEditMode)
                EditorApplication.delayCall += Restore;
        }

        static void Restore()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            // A destroyed UnityEngine.Object compares equal to null, so this is exactly the
            // "the clone died" test. When the skybox is healthy we do nothing at all — this
            // must not stomp a deliberate skybox choice or dirty the scene on every reload.
            if (RenderSettings.skybox != null) return;

            var director = UnityEngine.Object.FindAnyObjectByType<SkyDirector>();
            if (director == null) return;

            // Arm the serialized fallback if the forge never did (older scenes) so
            // ApplySkyAmbient's own self-heal has something to find next time.
            if (director.skyboxSource == null)
                director.skyboxSource = AssetDatabase.LoadAssetAtPath<Material>(SkyAssetPath);

            director.ApplyImmediate();
        }

        static void OnSceneSaving(Scene scene, string path)
        {
            Material live = RenderSettings.skybox;
            if (live == null || live.hideFlags != HideFlags.DontSave) return;

            var director = UnityEngine.Object.FindAnyObjectByType<SkyDirector>();
            Material source = director != null ? director.skyboxSource : null;
            if (source == null)
                source = AssetDatabase.LoadAssetAtPath<Material>(SkyAssetPath);

            // No asset to point at: leave the instance in place rather than writing fileID 0.
            // A stale reference is recoverable by a re-forge; a null one reads as "deliberate".
            if (source == null)
            {
                Debug.LogWarning("[SkyReloadGuard] Skybox is a DontSave instance and no source " +
                                 "asset was found — the saved scene will carry a dead reference. " +
                                 "Run SetupUrp to rebuild " + SkyAssetPath + ".");
                return;
            }

            _parked = live;
            RenderSettings.skybox = source;
        }

        static void OnSceneSaved(Scene scene)
        {
            if (_parked == null) return;
            RenderSettings.skybox = _parked;
            _parked = null;
        }
    }
}
