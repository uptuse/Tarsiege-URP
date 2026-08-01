using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Measures and photographs the 3P body's POSE ORIENTATION relative to the player
    /// root, per armor tier, in edit mode.
    ///
    /// Why edit mode and manual Animator.Update: Play mode does not tick while the
    /// Editor is unfocused, so an MCP-driven audit that enters Play mode reads a frozen
    /// frame and cannot be stepped. Instantiating the body, stepping its Animator by
    /// hand and rendering an audit camera is fully deterministic and gives identical
    /// numbers on every run — which is what a before/after comparison needs.
    ///
    /// What it asserts: with the player root at identity, a correctly imported
    /// locomotion clip must leave the spine facing +Z and upright. Any residual yaw or
    /// pitch here is a clip ROOT-TRANSFORM baking error (Bake Into Pose measured
    /// "Based Upon: Original" preserves the source FBX's authored root rotation), not
    /// an animation-authoring or camera problem.
    /// </summary>
    internal static class AnimOrientationAudit
    {
        internal struct Reading
        {
            public string Tier;
            public float YawDegrees;      // + = pose twisted to the player's right
            public float PitchDownDegrees; // + = pose leaning face-down
            public float RollDegrees;
            public float FeetAboveRoot;   // lowest foot bone above the root plane
        }

        const int Width = 640;
        const int Height = 800;

        /// <summary>
        /// Instantiates the 3P body, poses each tier from the base locomotion state,
        /// and returns one reading per tier. <paramref name="outDir"/> non-null also
        /// writes a from-directly-behind PNG per tier named "&lt;prefix&gt;_&lt;tier&gt;.png".
        /// </summary>
        internal static List<Reading> Run(string outDir, string prefix)
        {
            var readings = new List<Reading>();

            GameObject bodyPrefab =
                AssetDatabase.LoadAssetAtPath<GameObject>(CharacterForge.BodyPrefabPath);
            if (bodyPrefab == null)
            {
                Debug.LogError("[AnimAudit] No body prefab at " + CharacterForge.BodyPrefabPath);
                return readings;
            }

            var root = new GameObject("__AnimAudit_Root");
            root.transform.SetPositionAndRotation(AuditOrigin(), Quaternion.identity);

            var body = (GameObject)PrefabUtility.InstantiatePrefab(bodyPrefab);
            body.transform.SetParent(root.transform, false);

            Camera cam = null;
            if (outDir != null)
            {
                Directory.CreateDirectory(outDir);
                var camGo = new GameObject("__AnimAudit_Cam");
                cam = camGo.AddComponent<Camera>();
                cam.fieldOfView = 45f;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 500f;
                cam.enabled = false;
            }

            try
            {
                var tiers = new List<Transform>();
                foreach (Transform t in body.transform)
                    if (t.name.StartsWith("TIER_")) tiers.Add(t);

                foreach (Transform tier in tiers)
                {
                    foreach (Transform t in body.transform) t.gameObject.SetActive(t == tier);

                    Animator anim = HumanoidAnimator(tier);
                    if (anim == null) continue;

                    // Settle the state machine on its default state, then hold a pose.
                    anim.Rebind();
                    anim.SetBool("Grounded", true);
                    anim.SetBool("Jetting", false);
                    anim.SetFloat("VelX", 0f);
                    anim.SetFloat("VelZ", 0f);
                    anim.SetFloat("AimPitch01", 0.5f);   // level aim
                    anim.Update(0f);
                    for (int i = 0; i < 10; i++) anim.Update(1f / 30f);

                    readings.Add(Measure(tier.name, root.transform, anim));

                    if (cam != null)
                        Shoot(cam, root.transform, outDir + prefix + "_" + tier.name + ".png");
                }
            }
            finally
            {
                if (cam != null) Object.DestroyImmediate(cam.gameObject);
                Object.DestroyImmediate(root);
            }

            return readings;
        }

        static Reading Measure(string tier, Transform root, Animator anim)
        {
            // The spine is the pose's trunk: the mask'd Aim layer and the procedural
            // lean both act here, so it is what the player reads as "which way am I
            // facing". Hips alone would miss an authored spine twist.
            Transform spine = anim.GetBoneTransform(HumanBodyBones.Spine) ??
                              anim.GetBoneTransform(HumanBodyBones.Hips);

            Vector3 fwd = root.InverseTransformDirection(spine.forward);
            Vector3 up = root.InverseTransformDirection(spine.up);

            float lowestFoot = float.MaxValue;
            foreach (var b in new[] { HumanBodyBones.LeftToes, HumanBodyBones.RightToes,
                                      HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot })
            {
                Transform t = anim.GetBoneTransform(b);
                if (t == null) continue;
                lowestFoot = Mathf.Min(lowestFoot, root.InverseTransformPoint(t.position).y);
            }

            return new Reading
            {
                Tier = tier,
                YawDegrees = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg,
                PitchDownDegrees = -Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg,
                RollDegrees = Mathf.Atan2(up.x, up.y) * Mathf.Rad2Deg,
                FeetAboveRoot = lowestFoot == float.MaxValue ? 0f : lowestFoot
            };
        }

        static void Shoot(Camera cam, Transform root, string path)
        {
            Vector3 focus = root.position + new Vector3(0f, 1.15f, 0f);
            cam.transform.position = focus + root.forward * -4.2f + new Vector3(0f, 0.35f, 0f);
            cam.transform.rotation = Quaternion.LookRotation(focus - cam.transform.position, Vector3.up);

            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = null;

            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;

            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            rt.Release();
            Object.DestroyImmediate(rt);
        }

        /// <summary>
        /// Spawn clear of the sandbox's own geometry but on the terrain, so the shot has
        /// a ground plane to read the pose's footing against.
        /// </summary>
        static Vector3 AuditOrigin()
        {
            var terrain = Terrain.activeTerrain;
            if (terrain == null) return Vector3.zero;
            Vector3 c = terrain.transform.position +
                        new Vector3(terrain.terrainData.size.x * 0.5f, 0f,
                                    terrain.terrainData.size.z * 0.5f);
            c.y = terrain.SampleHeight(c) + terrain.transform.position.y;
            return c;
        }

        static Animator HumanoidAnimator(Transform under)
        {
            foreach (var a in under.GetComponentsInChildren<Animator>(true))
                if (a.avatar != null && a.avatar.isHuman) return a;
            return null;
        }

        internal static string Format(IEnumerable<Reading> readings)
        {
            var sb = new StringBuilder();
            foreach (Reading r in readings)
                sb.AppendLine($"{r.Tier,-14} yaw={r.YawDegrees,7:F1}  pitchDown={r.PitchDownDegrees,6:F1}" +
                              $"  roll={r.RollDegrees,6:F1}  feetAboveRoot={r.FeetAboveRoot,5:F2}m");
            return sb.ToString();
        }
    }
}
