using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Tarsiege.EditorBuild
{
    /// <summary>Temporary diagnostic: dump star cubemap + PBS space-emission stats.</summary>
    internal static class SkyDiag
    {
        /// <summary>
        /// Bisect the sky blowout: render one night + one day pose with sky
        /// contributors toggled one at a time under a pinned Fixed exposure,
        /// log mean luminance per config, save PNGs to Screenshots/Diag/.
        /// </summary>
        public static void Bisect()
        {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                "Assets/Scenes/TarsiegeSandbox.unity");
            var director = UnityEngine.Object.FindFirstObjectByType<SkyDirector>(
                FindObjectsInactive.Include);

            // Deterministic exposure pin: highest-priority global volume.
            var pinGo = new GameObject("DiagExposurePin");
            var pinVol = pinGo.AddComponent<Volume>();
            pinVol.isGlobal = true;
            pinVol.priority = 1000f;
            var pinProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            var exp = pinProfile.Add<ColorAdjustments>(true);
            exp.postExposure.overrideState = true;
            pinVol.sharedProfile = pinProfile;

            var camGo = new GameObject("DiagCam");
            var cam = camGo.AddComponent<Camera>();
            cam.farClipPlane = 6000f;
            camGo.AddComponent<HDAdditionalCameraData>();
            camGo.transform.position = new Vector3(900f, 200f, 940f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0.743f, 0.1f, 0.669f));

            var rt = new RenderTexture(960, 540, 24, RenderTextureFormat.ARGBHalf);
            var tex = new Texture2D(960, 540, TextureFormat.RGBAFloat, false);
            string dir = "Screenshots/Diag";
            Directory.CreateDirectory(dir);

            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(
                "Assets/Settings/TarsiegeVolumeProfile.asset");
            Fog fog = null; VisualEnvironment env = null; CloudLayer clouds = null;
            VolumetricClouds vclouds = null; PhysicallyBasedSky pbs = null;
            object flare = null;
            if (profile != null)
            {
                profile.TryGet(out fog); profile.TryGet(out env);
                profile.TryGet(out clouds); profile.TryGet(out vclouds);
                profile.TryGet(out pbs);
                foreach (var c in profile.components)
                    if (c.GetType().Name == "ScreenSpaceLensFlare") flare = c;
            }
            var rig = GameObject.Find("SkyRig");
            var sun = GameObject.Find("Sun");

            foreach (var (label, t01, ev) in new[]
                     { ("night", 0f, 6.5f), ("day", 0.638f, 13.5f) })
            {
                if (director != null)
                {
                    director.TimeOfDay01 = t01;
                    director.StormWeight01 = 0f;
                    director.ApplyImmediate();
                }
                exp.postExposure.value = UrpExposure.ToPostExposure(ev);

                var configs = new List<(string, Action, Action)>
                {
                    ("baseline", () => { }, () => { }),
                    ("noSkyRig",
                        () => { if (rig != null) rig.SetActive(false); },
                        () => { if (rig != null) rig.SetActive(true); }),
                    ("noFog",
                        () => { if (fog != null) fog.active = false; },
                        () => { if (fog != null) fog.active = true; }),
                    ("noClouds",
                        () => { if (clouds != null) clouds.active = false;
                                if (vclouds != null) vclouds.active = false; },
                        () => { if (clouds != null) clouds.active = true;
                                if (vclouds != null) vclouds.active = true; }),
                    ("noFlare",
                        () => { if (flare != null) ((VolumeComponent)flare).active = false; },
                        () => { if (flare != null) ((VolumeComponent)flare).active = true; }),
                    ("noPbsSky",
                        () => { if (env != null) { env.skyType.overrideState = true;
                                                   env.skyType.value = 0; } },
                        () => { if (env != null) env.skyType.value = (int)SkyType.PhysicallyBased; }),
                    ("noSun",
                        () => { if (sun != null) sun.SetActive(false); },
                        () => { if (sun != null) sun.SetActive(true); }),
                };
                foreach (var (name, on, off) in configs)
                {
                    on();
                    try
                    {
                        cam.targetTexture = rt;
                        for (int i = 0; i < 8; i++) cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0);
                        tex.Apply();
                        RenderTexture.active = null;
                        cam.targetTexture = null;
                        Color[] px = tex.GetPixels();
                        float sum = 0f, max = 0f;
                        foreach (var p in px)
                        {
                            float l = 0.2126f * p.r + 0.7152f * p.g + 0.0722f * p.b;
                            sum += l; max = Mathf.Max(max, l);
                        }
                        Debug.Log("[SkyDiag] " + label + "/" + name +
                                  " mean=" + (sum / px.Length).ToString("F4") +
                                  " max=" + max.ToString("F3"));
                        File.WriteAllBytes(dir + "/" + label + "_" + name + ".png",
                            tex.EncodeToPNG());
                    }
                    finally { off(); }
                }
            }
            UnityEngine.Object.DestroyImmediate(camGo);
            UnityEngine.Object.DestroyImmediate(pinGo);
            UnityEngine.Object.DestroyImmediate(rt);
        }

        /// <summary>
        /// Pin exposure via the scene profile's own ColorAdjustments component (the exact
        /// ScreenshotTool.PinExposure path), then render day/night with rig on/off.
        /// </summary>
        public static void Verify()
        {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                "Assets/Scenes/TarsiegeSandbox.unity");
            var director = UnityEngine.Object.FindFirstObjectByType<SkyDirector>(
                FindObjectsInactive.Include);
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(
                "Assets/Settings/TarsiegeVolumeProfile.asset");
            if (profile == null || !profile.TryGet(out ColorAdjustments exposure))
            { Debug.Log("[SkyDiag] no ColorAdjustments in profile"); return; }

            foreach (var v in UnityEngine.Object.FindObjectsByType<Volume>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var p = v.sharedProfile;
                string expInfo = "noExposure";
                if (p != null && p.TryGet(out ColorAdjustments e2))
                    expInfo = "postExposure=" + e2.postExposure.value + "(ov:" +
                              e2.postExposure.overrideState + ")" +
                              ";";  // URP ColorAdjustments has no auto-exposure limits
                Debug.Log("[SkyDiag] VOL '" + v.name + "' global=" + v.isGlobal +
                          " prio=" + v.priority + " weight=" + v.weight +
                          " profile=" + (p != null ? p.name : "NULL") + " " + expInfo);
            }

            var camGo = new GameObject("DiagCam");
            var cam = camGo.AddComponent<Camera>();
            cam.farClipPlane = 6000f;
            camGo.AddComponent<HDAdditionalCameraData>();
            camGo.transform.position = new Vector3(900f, 200f, 940f);
            camGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0.743f, 0.1f, 0.669f));
            var rt = new RenderTexture(960, 540, 24, RenderTextureFormat.ARGBHalf);
            var tex = new Texture2D(960, 540, TextureFormat.RGBAFloat, false);
            Directory.CreateDirectory("Screenshots/Diag");
            var rig = GameObject.Find("SkyRig");
            var prevFix = exposure.postExposure.value;
            var prevFixOv = exposure.postExposure.overrideState;
            try
            {
                exposure.postExposure.overrideState = true;

                foreach (var (label, t01, ev) in new[]
                         { ("day", 0.638f, 13.5f), ("night", 0f, 6.5f) })
                {
                    exposure.postExposure.value = UrpExposure.ToPostExposure(ev);
                    if (director != null)
                    {
                        director.TimeOfDay01 = t01;
                        director.StormWeight01 = 0f;
                        director.ApplyImmediate();
                    }
                    var sun = GameObject.Find("Sun");
                    var sl = sun != null ? sun.GetComponent<Light>() : null;
                    Debug.Log("[SkyDiag] " + label + " sunIntensity=" +
                              (sl != null ? sl.intensity.ToString("F0") : "NULL") +
                              " sunRot=" + (sl != null ? sl.transform.eulerAngles.ToString() : "?"));
                    foreach (bool rigOn in new[] { false, true })
                    {
                        if (rig != null) rig.SetActive(rigOn);
                        cam.targetTexture = rt;
                        for (int i = 0; i < 8; i++) cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0);
                        tex.Apply();
                        RenderTexture.active = null;
                        cam.targetTexture = null;
                        Color[] px = tex.GetPixels();
                        float sum = 0f;
                        foreach (var p in px)
                            sum += 0.2126f * p.r + 0.7152f * p.g + 0.0722f * p.b;
                        Debug.Log("[SkyDiag] " + label + " rig=" + rigOn +
                                  " mean=" + (sum / px.Length).ToString("F4"));
                        File.WriteAllBytes("Screenshots/Diag/v_" + label + "_rig" + rigOn + ".png",
                            tex.EncodeToPNG());
                    }
                    if (rig != null) rig.SetActive(true);
                }
            }
            finally
            {
                exposure.postExposure.value = UrpExposure.ToPostExposure(prevFix);
                exposure.postExposure.overrideState = prevFixOv;
                UnityEngine.Object.DestroyImmediate(camGo);
                UnityEngine.Object.DestroyImmediate(rt);
            }
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        /// <summary>Toggle ScreenSpaceLensFlare off in the profile asset (blowout test).</summary>
        public static void FlareOff()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(
                "Assets/Settings/TarsiegeVolumeProfile.asset");
            if (profile == null) { Debug.Log("[SkyDiag] no profile"); return; }
            foreach (var c in profile.components)
                if (c.GetType().Name == "ScreenSpaceLensFlare")
                {
                    c.active = false;
                    EditorUtility.SetDirty(profile);
                    AssetDatabase.SaveAssets();
                    Debug.Log("[SkyDiag] lens flare disabled in profile");
                    return;
                }
            Debug.Log("[SkyDiag] no ScreenSpaceLensFlare component found");
        }

        /// <summary>Rig-off day bisect: find what darkens the sunlit scene at Fixed EV 13.5.</summary>
        public static void Bisect2()
        {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                "Assets/Scenes/TarsiegeSandbox.unity");
            var director = UnityEngine.Object.FindFirstObjectByType<SkyDirector>(
                FindObjectsInactive.Include);
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(
                "Assets/Settings/TarsiegeVolumeProfile.asset");
            if (profile == null || !profile.TryGet(out ColorAdjustments exposure)) return;
            profile.TryGet(out Fog fog);
            profile.TryGet(out VolumetricClouds vclouds);
            profile.TryGet(out CloudLayer clayer);

            var rig = GameObject.Find("SkyRig");
            bool rigOff = Array.IndexOf(Environment.GetCommandLineArgs(), "-diagRigOn") < 0;
            if (rig != null && rigOff) rig.SetActive(false);
            bool pristine = Environment.GetCommandLineArgs() != null &&
                            Array.IndexOf(Environment.GetCommandLineArgs(), "-diagPristine") >= 0;
            if (!pristine && director != null)
            {
                director.TimeOfDay01 = 0.638f; director.StormWeight01 = 0f;
                director.ApplyImmediate();
            }
            var sunGo = GameObject.Find("Sun");
            var sunL = sunGo != null ? sunGo.GetComponent<Light>() : null;
            if (sunL != null)
                Debug.Log("[SkyDiag] pristine=" + pristine + " sun intensity=" + sunL.intensity +
                          " unit=" + (sunGo.GetComponent<HDAdditionalLightData>() != null
                              ? sunGo.GetComponent<HDAdditionalLightData>().lightUnit.ToString() : "?") +
                          " rot=" + sunL.transform.eulerAngles);
            exposure.postExposure.overrideState = true;
            exposure.postExposure.value = UrpExposure.ToPostExposure(13.5f);

            var camGo = new GameObject("DiagCam");
            var cam = camGo.AddComponent<Camera>();
            cam.farClipPlane = 6000f;
            camGo.AddComponent<HDAdditionalCameraData>();
            camGo.transform.position = new Vector3(900f, 200f, 940f);
            camGo.transform.rotation = Quaternion.LookRotation(new Vector3(0.743f, 0.1f, 0.669f));
            var rt = new RenderTexture(960, 540, 24, RenderTextureFormat.ARGBHalf);
            var tex = new Texture2D(960, 540, TextureFormat.RGBAFloat, false);
            Directory.CreateDirectory("Screenshots/Diag");

            var configs = new List<(string, Action, Action)>
            {
                ("base2", () => { }, () => { }),
                ("noFog", () => { if (fog != null) fog.active = false; },
                          () => { if (fog != null) fog.active = true; }),
                ("noVClouds", () => { if (vclouds != null) vclouds.active = false; },
                              () => { if (vclouds != null) vclouds.active = true; }),
                ("noCloudLayer", () => { if (clayer != null) clayer.active = false; },
                                 () => { if (clayer != null) clayer.active = true; }),
                ("noCloudsNoFog",
                    () => { if (fog != null) fog.active = false;
                            if (vclouds != null) vclouds.active = false;
                            if (clayer != null) clayer.active = false; },
                    () => { if (fog != null) fog.active = true;
                            if (vclouds != null) vclouds.active = true;
                            if (clayer != null) clayer.active = true; }),
                ("noSunShadows",
                    () => { if (sunL != null) sunL.shadows = LightShadows.None; },
                    () => { if (sunL != null) sunL.shadows = LightShadows.Soft; }),
            };
            if (rig != null)
            {
                rig.SetActive(true);
                var all = new[] { "Planet", "PlanetRing", "Moon_A", "Moon_B",
                                  "Ribbon_0", "Ribbon_1", "Ribbon_2" };
                foreach (string only in new[] { "Planet", "PlanetRing", "Moon_A", "Ribbon_0" })
                {
                    string captured = only;
                    configs.Add(("only_" + captured,
                        () => { foreach (string n in all) {
                                    var t = FindDeep(rig.transform, n);
                                    if (t != null) t.gameObject.SetActive(n == captured ||
                                        (captured.StartsWith("Ribbon") && n.StartsWith("Ribbon"))); } },
                        () => { foreach (string n in all) {
                                    var t = FindDeep(rig.transform, n);
                                    if (t != null) t.gameObject.SetActive(true); } }));
                }
            }
            foreach (var (name, on, off) in configs)
            {
                on();
                try
                {
                    cam.targetTexture = rt;
                    for (int i = 0; i < 8; i++) cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0);
                    tex.Apply();
                    RenderTexture.active = null;
                    cam.targetTexture = null;
                    Color[] px = tex.GetPixels();
                    float sum = 0f;
                    foreach (var p in px)
                        sum += 0.2126f * p.r + 0.7152f * p.g + 0.0722f * p.b;
                    Debug.Log("[SkyDiag] day2/" + name + " mean=" + (sum / px.Length).ToString("F4"));
                    File.WriteAllBytes("Screenshots/Diag/d2_" + name + ".png", tex.EncodeToPNG());
                }
                finally { off(); }
            }
            if (rig != null) rig.SetActive(true);
            UnityEngine.Object.DestroyImmediate(camGo);
            UnityEngine.Object.DestroyImmediate(rt);
        }

        /// <summary>Scene-side state: SkyRig placement, celestial transforms, materials.</summary>
        public static void RunScene()
        {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                "Assets/Scenes/TarsiegeSandbox.unity");
            var director = UnityEngine.Object.FindFirstObjectByType<SkyDirector>(
                FindObjectsInactive.Include);
            Debug.Log("[SkyDiag] director=" + (director != null) +
                      " skyAnchor=" + (director != null && director.skyAnchor != null
                          ? director.skyAnchor.name : "NULL"));
            var rig = GameObject.Find("SkyRig") ?? GameObject.Find("SkyRig(Clone)");
            if (rig == null && director != null && director.skyAnchor != null)
                rig = director.skyAnchor.gameObject;
            if (rig == null) { Debug.Log("[SkyDiag] NO SkyRig instance in scene"); return; }
            Debug.Log("[SkyDiag] rig '" + rig.name + "' pos=" + rig.transform.position +
                      " active=" + rig.activeInHierarchy);
            foreach (var r in rig.GetComponentsInChildren<Renderer>(true))
            {
                var b = r.bounds;
                Debug.Log("[SkyDiag] child " + r.name + " active=" + r.gameObject.activeInHierarchy +
                          " enabled=" + r.enabled + " layer=" + r.gameObject.layer +
                          " worldPos=" + r.transform.position + " lossyScale=" + r.transform.lossyScale +
                          " boundsCenter=" + b.center + " boundsExt=" + b.extents +
                          " mat=" + (r.sharedMaterial != null
                              ? r.sharedMaterial.name + "/" +
                                (r.sharedMaterial.shader != null ? r.sharedMaterial.shader.name : "?")
                              : "NULL"));
            }
            var cam = Camera.main;
            Debug.Log("[SkyDiag] mainCam=" + (cam != null ? cam.transform.position.ToString() : "NULL"));
        }

        public static void Run()
        {
            var cube = AssetDatabase.LoadAssetAtPath<Cubemap>(
                "Assets/Textures/Sky/star_space_cube.asset");
            if (cube == null) { Debug.Log("[SkyDiag] cubemap MISSING"); }
            else
            {
                Debug.Log("[SkyDiag] cubemap " + cube.width + "px fmt=" + cube.format +
                          " mips=" + cube.mipmapCount);
                foreach (CubemapFace face in new[] { CubemapFace.PositiveX, CubemapFace.PositiveY })
                {
                    try
                    {
                        Color[] px = cube.GetPixels(face, 0);
                        float max = 0f, sum = 0f;
                        int over1 = 0, over100 = 0;
                        for (int i = 0; i < px.Length; i++)
                        {
                            float l = Mathf.Max(px[i].r, Mathf.Max(px[i].g, px[i].b));
                            if (float.IsNaN(l) || float.IsInfinity(l)) { over100++; continue; }
                            max = Mathf.Max(max, l);
                            sum += l;
                            if (l > 1f) over1++;
                            if (l > 100f) over100++;
                        }
                        Debug.Log("[SkyDiag] face " + face + ": max=" + max +
                                  " mean=" + (sum / px.Length) + " px>1:" + over1 +
                                  " px>100(or NaN):" + over100 + " of " + px.Length);
                    }
                    catch (Exception e)
                    {
                        Debug.Log("[SkyDiag] face " + face + " unreadable: " + e.Message);
                    }
                }
            }

            var profile = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.VolumeProfile>(
                "Assets/Settings/TarsiegeVolumeProfile.asset");
            if (profile == null) { Debug.Log("[SkyDiag] profile missing"); return; }
            foreach (var comp in profile.components)
            {
                if (!comp.GetType().Name.Contains("PhysicallyBasedSky")) continue;
                var so = new SerializedObject(comp);
                for (var p = so.GetIterator(); p.NextVisible(true);)
                {
                    if (p.name.IndexOf("space", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        p.name.IndexOf("Emission", StringComparison.Ordinal) >= 0)
                        Debug.Log("[SkyDiag] PBS." + p.propertyPath + " type=" + p.propertyType +
                                  (p.propertyType == SerializedPropertyType.Float
                                      ? " val=" + p.floatValue : ""));
                }
            }
        }
    }
}
