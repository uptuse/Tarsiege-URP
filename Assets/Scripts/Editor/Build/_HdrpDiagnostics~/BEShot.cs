using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Headless hero-shot renderer for the Blood Eagle Spinfusor: assembles the
    /// weapon in an empty scene with fixed exposure + studio lights and renders
    /// reference-comparison PNGs to Screenshots/. Runs in batchmode (needs GPU —
    /// no -nographics): -executeMethod Tarsiege.EditorBuild.BEShot.RunBatch
    /// </summary>
    internal static class BEShot
    {
        const int W = 1920, H = 1080;

        public static void RunBatch()
        {
            try
            {
                Run();
                Debug.Log("[BEShot] Completed cleanly.");
                if (Application.isBatchMode) EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError("[BEShot] FAILED: " + e);
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }

        [MenuItem("Let Gravity Wait/Weapons/Render Disc Launcher Variant Shots")]
        public static void Run()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject weapon = BloodEagleForge.BuildWeaponNode("BES_Hero");
            weapon.SetActive(true);

            // Studio lighting: warm key over the camera's left shoulder, cool rim
            // from behind-right, faint fill from below.
            MakeLight("Key", new Vector3(0.75f, -0.5f, 0.35f), Color.white, 12000f);
            MakeLight("Rim", new Vector3(-0.4f, -0.2f, -0.85f), new Color(1f, 0.55f, 0.45f), 3000f);
            MakeLight("Fill", new Vector3(0.3f, 0.8f, 0.2f), new Color(0.95f, 0.95f, 1f), 900f);

            // Fixed exposure so batchmode renders don't depend on eye adaptation.
            var volumeGo = new GameObject("ShotVolume");
            var volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = true;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var exposure = profile.Add<ColorAdjustments>(true);
            exposure.postExposure.overrideState = true;
            exposure.postExposure.value = UrpExposure.ToPostExposure(8.5f);
            volume.sharedProfile = profile;

            var camGo = new GameObject("ShotCam");
            var cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 50f;
            cam.fieldOfView = 30f;
            var hd = camGo.AddComponent<HDAdditionalCameraData>();
            hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
            hd.backgroundColorHDR = new Color(0.012f, 0.008f, 0.008f);

            string dir = Path.Combine(Forge.ProjectRoot, "Screenshots");
            Directory.CreateDirectory(dir);

            // First HDRP frame after scene load renders with stale ambient/exposure;
            // burn a few warmup frames before the real shots.
            var warmup = new RenderTexture(64, 64, 24);
            cam.targetTexture = warmup;
            cam.transform.position = new Vector3(-1.6f, 0.25f, 0.13f);
            cam.transform.rotation = Quaternion.LookRotation(new Vector3(0f, 0f, 0.13f) - cam.transform.position);
            for (int i = 0; i < 4; i++) cam.Render();
            cam.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(warmup);

            // Weapon seen from its left flank; mirror=true flips muzzle to screen-
            // right so the PNG lays out exactly like the reference image.
            Shoot(cam, new Vector3(-1.6f, 0.26f, 0.13f), new Vector3(0f, 0.01f, 0.13f),
                  Path.Combine(dir, "bespinfusor_hero.png"), mirror: true);
            Shoot(cam, new Vector3(-1.75f, 0.05f, 0.13f), new Vector3(0f, 0.03f, 0.13f),
                  Path.Combine(dir, "bespinfusor_side.png"), mirror: true);
            Shoot(cam, new Vector3(-0.9f, 0.55f, -0.55f), new Vector3(0f, 0.1f, 0.05f),
                  Path.Combine(dir, "bespinfusor_top34.png"));
            Shoot(cam, new Vector3(-0.42f, 0.32f, -0.28f), new Vector3(0f, 0.14f, 0.02f),
                  Path.Combine(dir, "bespinfusor_cradle.png"));
        }

        static void MakeLight(string name, Vector3 dir, Color color, float lux)
        {
            var go = new GameObject(name);
            go.transform.rotation = Quaternion.LookRotation(dir.normalized);
            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = color;
            go.AddComponent<HDAdditionalLightData>();
            try { light.intensity = lux; }
            catch (Exception e) { Debug.LogWarning("[BEShot] light intensity: " + e.Message); }
        }

        static void Shoot(Camera cam, Vector3 pos, Vector3 lookAt, string absPath, bool mirror = false)
        {
            cam.transform.position = pos;
            cam.transform.rotation = Quaternion.LookRotation(lookAt - pos);

            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();

            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            cam.targetTexture = null;

            if (mirror)
            {
                Color32[] src = tex.GetPixels32();
                var dst = new Color32[src.Length];
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                        dst[y * W + x] = src[y * W + (W - 1 - x)];
                tex.SetPixels32(dst);
                tex.Apply();
            }

            File.WriteAllBytes(absPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
            Debug.Log("[BEShot] wrote " + absPath);
        }
    }
}
