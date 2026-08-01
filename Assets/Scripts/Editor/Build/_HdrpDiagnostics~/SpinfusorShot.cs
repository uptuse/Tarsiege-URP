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
    /// TEMPORARY verification tool: renders the assembled Spinfusor viewmodel on
    /// clean sky from a 3/4 side view, for A/B against the reference art. Delete
    /// once the model is signed off.
    /// </summary>
    public static class SpinfusorShot
    {
        const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";

        public static void Run()
        {
            try { Build(); }
            catch (Exception e)
            {
                Debug.LogError("[Shot] FAILED: " + e);
                if (Application.isBatchMode) EditorApplication.Exit(1);
                return;
            }
            // Batchmode is launched without -quit, so like every Pipeline step this
            // has to exit itself — otherwise the editor sits holding the project lock
            // after the work is done and blocks every later run.
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        static void Build()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            PinExposure(13.0f);

            // Park the weapon well above the terrain so the backdrop is pure sky.
            var origin = new Vector3(900f, 900f, 1250f);

            GameObject root = SpinfusorVisualForge.Instantiate(
                SpinfusorVisualForge.Variant.Alpha, "SpinfusorShotSubject");
            root.transform.position = origin;
            // Muzzle toward +X so a camera on -Z sees the reference's side profile.
            root.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            root.SetActive(true);

            // Camera sits on the weapon's +X flank looking back across it, so the
            // muzzle falls to the right of frame — the reference image's framing.
            Capture(root, origin, "spinfusor_side", new Vector3(1.30f, 0.03f, 0.06f));
            Capture(root, origin, "spinfusor_hero", new Vector3(1.05f, 0.34f, 0.46f));
            Capture(root, origin, "spinfusor_top34", new Vector3(0.85f, 0.64f, -0.45f));
            Capture(root, origin, "spinfusor_cradle", new Vector3(0.52f, 0.42f, -0.18f));

            UnityEngine.Object.DestroyImmediate(root);
            CapturePov(origin);
        }

        /// <summary>
        /// Exact 1P reproduction: the arms prefab placed at the offset PrefabForge gives
        /// FirstPersonRig relative to CameraRig, with the camera at the CameraRig origin.
        /// This is what the player actually sees, viewmodel offsets included.
        /// </summary>
        static void CapturePov(Vector3 eye)
        {
            var arms = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab");
            if (arms == null) { Debug.LogWarning("[Shot] arms prefab missing; POV skipped."); return; }

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(arms);
            try
            {
                inst.transform.position = eye + new Vector3(0f, -0.12f, 0.10f);
                inst.transform.rotation = Quaternion.identity;

                // One-of-N, same contract as ViewmodelController: show the Spinfusor,
                // hide the skinned arms (they need a running Animator to pose).
                foreach (var t in inst.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name.StartsWith("VM_"))
                        t.gameObject.SetActive(t.name == "VM_weapon_spinfusor");
                    if (t.name == "Arms")
                        foreach (var r in t.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                }
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                    r.shadowCastingMode = ShadowCastingMode.Off;

                CaptureAt(eye, eye + Vector3.forward * 30f, "spinfusor_pov", fov: 75f);
            }
            finally { UnityEngine.Object.DestroyImmediate(inst); }
        }

        static void Capture(GameObject subject, Vector3 origin, string name, Vector3 camOffset)
        {
            // Frame on the receiver, a little forward of the grip.
            Vector3 target = origin + subject.transform.rotation * new Vector3(0f, 0.02f, 0.12f);
            CaptureAt(origin + subject.transform.rotation * camOffset, target, name, fov: 42f);
        }

        static void CaptureAt(Vector3 camPos, Vector3 lookAt, string name, float fov)
        {
            GameObject go = null;
            RenderTexture rt = null;
            Texture2D tex = null;
            try
            {
                go = new GameObject("ShotCam");
                var cam = go.AddComponent<Camera>();
                cam.fieldOfView = fov;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 4000f;
                go.AddComponent<HDAdditionalCameraData>();

                go.transform.position = camPos;
                go.transform.LookAt(lookAt);

                rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
                rt.Create();
                cam.targetTexture = rt;
                for (int i = 0; i < 24; i++) cam.Render();

                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                tex = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;

                string dir = Path.Combine(Forge.ProjectRoot, "Screenshots");
                Directory.CreateDirectory(dir);
                string outPath = Path.Combine(dir, name + ".png");
                File.WriteAllBytes(outPath, tex.EncodeToPNG());
                Debug.Log("[Shot] wrote " + outPath);
            }
            finally
            {
                if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
                if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
        }

        static void PinExposure(float ev)
        {
            foreach (var v in UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Include,
                         FindObjectsSortMode.None))
            {
                if (v.profile == null) continue;
                UrpExposure.Pin(v.profile, ev);
            }
        }
    }
}
