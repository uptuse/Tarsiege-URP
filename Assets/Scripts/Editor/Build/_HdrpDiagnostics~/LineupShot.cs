#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// TEMPORARY. Renders the ColourLineup group to PNGs so the team colour pair can be
    /// chosen from stills. The sandbox scene is authored at night, so this forces its
    /// own key light and a fixed exposure rather than fighting the day/night rig.
    /// Delete along with SceneForge.ColourLineupEnabled once the colours are picked.
    /// </summary>
    internal static class LineupShot
    {
        public static void Run()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/TarsiegeSandbox.unity",
                OpenSceneMode.Single);

            var root = GameObject.Find("ColourLineup");
            if (root == null) { Debug.LogError("[LineupShot] ColourLineup not found."); return; }

            GameObject rig = BuildLightingRig();

            // Portrait per variant, with every other figure hidden so nothing from the
            // neighbouring rows leaks into frame (they are only 4.5 m apart).
            var figures = new System.Collections.Generic.List<Transform>();
            foreach (Transform c in root.transform)
                if (c.GetComponentInChildren<Renderer>(true) != null) figures.Add(c);

            foreach (Transform target in figures)
            {
                foreach (Transform other in figures) other.gameObject.SetActive(other == target);
                ShootOne(target, "/tmp/shot_" + target.name.Replace(' ', '_') + ".png");
            }
            foreach (Transform t in figures) t.gameObject.SetActive(true);

            Object.DestroyImmediate(rig);
        }

        /// <summary>
        /// Renders the three TIER_* bodies out of the forged 3P body prefab, so the
        /// silhouette progression can be compared without entering play mode.
        /// </summary>
        public static void RunTiers()
        {
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            GameObject rig = BuildLightingRig();

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Resources/Prefabs/Character/TerraformerBody_3P.prefab");
            if (prefab == null) { Debug.LogError("[LineupShot] body prefab missing"); return; }

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.transform.position = Vector3.zero;

            var tiers = new System.Collections.Generic.List<Transform>();
            foreach (Transform t in inst.transform)
                if (t.name.StartsWith("TIER_")) tiers.Add(t);
            Debug.Log("[LineupShot] tiers found: " + tiers.Count);

            foreach (Transform target in tiers)
            {
                foreach (Transform o in tiers) o.gameObject.SetActive(o == target);
                ShootOne(target, "/tmp/tier_" + target.name + ".png");
            }

            Object.DestroyImmediate(inst);
            Object.DestroyImmediate(rig);
        }

        /// <summary>Daylight key + fixed exposure, at a priority that beats the scene volume.</summary>
        static GameObject BuildLightingRig()
        {
            var rig = new GameObject("__ShotRig");

            var sunGo = new GameObject("__ShotSun");
            sunGo.transform.SetParent(rig.transform, false);
            sunGo.transform.rotation = Quaternion.Euler(38f, 150f, 0f);
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = Color.white;
            var hd = sunGo.AddComponent<HDAdditionalLightData>();
            hd.SetIntensity(28000f, LightUnit.Lux);
            hd.EnableShadows(true);

            var volGo = new GameObject("__ShotVolume");
            volGo.transform.SetParent(rig.transform, false);
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 10000f;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            vol.sharedProfile = profile;

            var exp = profile.Add<ColorAdjustments>(true);
            exp.postExposure.overrideState = true;
            exp.postExposure.value = UrpExposure.ToPostExposure(10.2f);

            var fog = profile.Add<Fog>(true);
            fog.enabled.overrideState = true;
            fog.enabled.value = false;

            return rig;
        }

        static void ShootOne(Transform figure, string outPath)
        {
            Bounds b = default(Bounds);
            bool first = true;
            foreach (var r in figure.GetComponentsInChildren<Renderer>(true))
            {
                if (first) { b = r.bounds; first = false; }
                else b.Encapsulate(r.bounds);
            }
            if (first) { Debug.LogWarning("[LineupShot] no renderer on " + figure.name); return; }

            var camGo = new GameObject("__LineupCam");
            var cam = camGo.AddComponent<Camera>();
            camGo.AddComponent<HDAdditionalCameraData>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 900f;

            // Figures were placed facing YawOf(180), so their own forward is the view
            // normal — standing off along it gives a straight-on front portrait.
            float dist = b.size.y / (2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad)) * 1.30f;
            camGo.transform.position = b.center + figure.forward * dist;
            camGo.transform.LookAt(b.center);

            int w = 520, h = 760;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;

            File.WriteAllBytes(outPath, tex.EncodeToPNG());
            Debug.Log("[LineupShot] wrote " + outPath + " dist=" + dist.ToString("F1"));

            Object.DestroyImmediate(camGo);
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(tex);
        }
    }
}
#endif
