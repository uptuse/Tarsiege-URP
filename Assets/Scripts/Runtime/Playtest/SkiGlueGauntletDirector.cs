using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Owner feel-test rig for SKI GLUE: activates the forge-authored gauntlet that
    /// sits inactive in the scene, turns the experimental flag on for the local player,
    /// and puts them on the first piece. The gauntlet pieces are placed by
    /// <c>SkiGlueGauntletForge.PlaceInScene</c> during the scene build, so
    /// <c>ColliderIdentityForge</c> stamps their colliders — no runtime-spawned
    /// colliders on layer 16.
    ///
    /// <para>Armed ONLY by the marker file <c>Tools/playtest/SKI_GLUE_ENABLE</c>, the
    /// same pattern as <see cref="FxShowcaseDirector"/> and PlayBridge. Offline-only
    /// (never under a bound multiplayer session — the flag is client-side experimental
    /// state and has no business on an authoritative body), sandbox-only, never in
    /// batch mode. That triple gate is why glue can ship flag-off inside the shared
    /// motor: nothing but a file the owner creates by hand can turn it on.</para>
    ///
    /// <para>It also publishes the six piece anchors as world coordinates to
    /// <c>Artifacts/skiglue/anchors.json</c>, because the PlayBridge feel script drives
    /// the session over a socket and has no way to ask the scene where the half-pipe
    /// ended up.</para>
    /// </summary>
    [DefaultExecutionOrder(600)]
    public sealed class SkiGlueGauntletDirector : MonoBehaviour
    {
        const string MarkerPath = "Tools/playtest/SKI_GLUE_ENABLE";
        const string SceneRootName = "SkiGlueGauntlet";
        const string AnchorsPath = "Artifacts/skiglue/anchors.json";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (Application.isBatchMode) return;
            if (!File.Exists(MarkerPath)) return;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (!scene.name.Contains("TarsiegeSandbox")) return;
            if (Networking.LaunchConfigProvider.Current.Role != Networking.LaunchRole.None)
                return;

            var go = new GameObject("__SkiGlueGauntletDirector");
            DontDestroyOnLoad(go);
            go.AddComponent<SkiGlueGauntletDirector>();
            Debug.Log("[SkiGlue] armed — activating the forge-authored gauntlet");
        }

        GameObject _course;

        IEnumerator Start()
        {
            // The sandbox boots to the main menu and NOTHING spawns a player until
            // PLAY is pressed — the first feel session drove teleports at a menu
            // screen. Press it programmatically, then wait for the avatar.
            for (int i = 0; i < 600; i++)
            {
                var menu = FindFirstObjectByType<MenuScreen>(FindObjectsInactive.Include);
                if (menu != null)
                {
                    menu.StartPlay();
                    Debug.Log("[SkiGlue] pressed PLAY programmatically");
                    break;
                }
                yield return null;
            }
            for (int i = 0; i < 600; i++)
            {
                if (FindFirstObjectByType<PlayerAvatar>() != null) break;
                yield return null;
            }

            // The gauntlet is forge-authored as inactive scene children (placed by
            // SkiGlueGauntletForge.PlaceInScene during ForgeScene). Find and activate
            // it instead of spawning raw colliders at runtime — runtime-spawned
            // colliders on layer 16 bypass ColliderIdentityForge and latch the
            // SimulationHost fatal.
            _course = FindInactiveByName(SceneRootName);
            if (_course == null)
            {
                Debug.LogWarning("[SkiGlue] gauntlet not found in scene — run " +
                                 "Tools/forge.sh ForgeSkiGlueGauntlet ForgeScene " +
                                 "(the gauntlet is placed as inactive scene children " +
                                 "during the scene build).");
                enabled = false;
                yield break;
            }

            _course.SetActive(true);
            WriteAnchors(_course);

            // The avatar is spawned by the sandbox session, which may not have run yet.
            PlayerAvatar avatar = null;
            for (int frame = 0; frame < 600 && avatar == null; frame++)
            {
                avatar = LocalPlayerContext.Avatar;
                if (avatar == null) yield return null;
            }
            if (avatar == null || avatar.motor == null)
            {
                Debug.LogWarning("[SkiGlue] no local avatar after 600 frames — course is " +
                                 "placed, but nothing was armed or teleported.");
                yield break;
            }

            avatar.motor.experimentalSkiGlue = true;
            Transform start = FindAnchor(_course.transform, "Start_quarterpipe");
            if (start != null)
                avatar.motor.Teleport(start.position, Vector3.zero);

            Debug.Log("[SkiGlue] glue ON for the local player; course at " +
                      _course.transform.position + "; anchors -> " + AnchorsPath);
        }

        /// <summary>
        /// Find an inactive root GameObject by name in the active scene. The gauntlet
        /// is placed inactive by the forge, so <c>FindFirstObjectByType</c> (which
        /// skips inactive by default) cannot reach it; a manual root-walk is needed.
        /// </summary>
        static GameObject FindInactiveByName(string objectName)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                GameObject found = SearchChildren(root.transform, objectName);
                if (found != null) return found;
            }
            return null;
        }

        static GameObject SearchChildren(Transform t, string objectName)
        {
            if (t.name == objectName) return t.gameObject;
            for (int i = 0; i < t.childCount; i++)
            {
                GameObject found = SearchChildren(t.GetChild(i), objectName);
                if (found != null) return found;
            }
            return null;
        }

        static Transform FindAnchor(Transform root, string anchorName)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == anchorName) return t;
            return null;
        }

        /// <summary>
        /// World positions of every start pad, as JSON, for Tools/skiglue-feel.py. Hand
        /// written rather than JsonUtility-serialized: this is six numbers a python
        /// script reads, and a wrapper type in Runtime for that would outlive the rig.
        /// </summary>
        void WriteAnchors(GameObject course)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AnchorsPath));
                var sb = new StringBuilder();
                sb.Append("{\"anchors\":{");
                bool first = true;
                foreach (Transform t in course.GetComponentsInChildren<Transform>(true))
                {
                    if (!t.name.StartsWith("Start_")) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append('"').Append(t.name.Substring("Start_".Length)).Append("\":[")
                      .Append(F(t.position.x)).Append(',')
                      .Append(F(t.position.y)).Append(',')
                      .Append(F(t.position.z)).Append(']');
                }
                sb.Append("}}");
                File.WriteAllText(AnchorsPath, sb.ToString());
            }
            catch (IOException e)
            {
                Debug.LogWarning("[SkiGlue] could not publish anchors: " + e.Message);
            }
        }

        static string F(float value) =>
            value.ToString("F2", CultureInfo.InvariantCulture);
    }
}
