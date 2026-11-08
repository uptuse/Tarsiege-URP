using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// First-person flight-feel proof: renders a 15 s scripted flight through a
    /// pillar field from the wearer's eye, exercising the FOV speed kick, the
    /// bank lean, the burn rumble, and the low-tank sputter. The Dutch/FOV math
    /// mirrors CameraDirector.FlightDutch with explicit time because Time.time
    /// and Time.deltaTime are frozen in edit mode — reflection-driving the
    /// production method cannot animate here (its damping sees dt = 0).
    /// The third-person body renders shadows-only, exactly like the local
    /// player's own view.
    /// </summary>
    internal static class FpFeelProofCapture
    {
        const string PlayerPath = "Assets/Resources/Prefabs/Player/Player.prefab";
        const string OutDir = "Artifacts/jet-hardware-v3/fp-feel-proof/frames";
        const float StageY = 10000f;
        const int Width = 1280, Height = 720, Fps = 24, Frames = 360;

        static readonly BindingFlags Priv = BindingFlags.NonPublic | BindingFlags.Instance;
        static readonly MethodInfo SetEmission = typeof(JetpackVisualController)
            .GetMethod("SetEmission", Priv);
        static readonly MethodInfo DriveEnergyGauge = typeof(JetpackVisualController)
            .GetMethod("DriveEnergyGauge", Priv);
        static readonly FieldInfo AfterburnerField = typeof(JetpackVisualController)
            .GetField("_afterburnerBlend", Priv);
        static readonly FieldInfo ViewCameraField = typeof(JetpackVisualController)
            .GetField("_viewCamera", Priv);
        static readonly FieldInfo MotionStateField = typeof(JetpackMotionState)
            .GetField("state", Priv);

        [MenuItem("Let Gravity Wait/Frame Flight/Capture FP Feel Proof")]
        internal static void Run()
        {
            if (SetEmission == null || DriveEnergyGauge == null ||
                AfterburnerField == null || ViewCameraField == null ||
                MotionStateField == null)
                throw new MissingMemberException(
                    "FP feel proof bindings drifted from the production controller.");
            EditorApplication.delayCall += Capture;
            Debug.Log("[FpFeelProof] Scheduled capture.");
        }

        static void Capture()
        {
            var created = new List<GameObject>();
            RenderTexture rt = null;
            Texture2D image = null;
            try
            {
                Directory.CreateDirectory(OutDir);

                GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                floor.name = "FpProofFloor";
                floor.hideFlags = HideFlags.HideAndDontSave;
                floor.transform.position = new Vector3(0f, StageY - 0.5f, 420f);
                floor.transform.localScale = new Vector3(400f, 1f, 1200f);
                created.Add(floor);

                var rnd = new System.Random(1337);
                for (float z = 25f; z < 860f; z += 24f)
                    for (int s = -1; s <= 1; s += 2)
                    {
                        GameObject pillar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        pillar.hideFlags = HideFlags.HideAndDontSave;
                        float xo = 13f + (float)(rnd.NextDouble() * 26.0);
                        float h = 16f + (float)(rnd.NextDouble() * 30.0);
                        pillar.transform.position = new Vector3(
                            s * xo, StageY + h * 0.5f,
                            z + (float)(rnd.NextDouble() * 10.0));
                        pillar.transform.localScale = new Vector3(3.5f, h, 3.5f);
                        created.Add(pillar);
                    }

                var lightGo = new GameObject("FpProofSun");
                lightGo.hideFlags = HideFlags.HideAndDontSave;
                var sun = lightGo.AddComponent<Light>();
                sun.type = LightType.Directional;
                sun.intensity = 1.3f;
                sun.color = new Color(1f, 0.96f, 0.9f);
                lightGo.transform.rotation = Quaternion.Euler(52f, 40f, 0f);
                created.Add(lightGo);

                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
                if (prefab == null)
                    throw new InvalidOperationException("Missing player prefab: " + PlayerPath);
                GameObject player = UnityEngine.Object.Instantiate(prefab);
                player.hideFlags = HideFlags.HideAndDontSave;
                created.Add(player);
                foreach (Camera embedded in player.GetComponentsInChildren<Camera>(true))
                    embedded.enabled = false;
                foreach (AudioSource source in player.GetComponentsInChildren<AudioSource>(true))
                    source.enabled = false;
                foreach (Collider collider in player.GetComponentsInChildren<Collider>(true))
                    collider.enabled = false;
                foreach (LODGroup lodGroup in player.GetComponentsInChildren<LODGroup>(true))
                    lodGroup.ForceLOD(0);

                Transform fpRig = null, tpBody = null;
                foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "FirstPersonRig") fpRig = t;
                    if (t.name == "ThirdPersonBody") tpBody = t;
                }
                if (fpRig == null || tpBody == null)
                    throw new InvalidOperationException("Player presentation roots missing.");
                fpRig.gameObject.SetActive(true);
                tpBody.gameObject.SetActive(true);
                foreach (Transform child in tpBody)
                    if (child.name.StartsWith("TIER_"))
                        child.gameObject.SetActive(child.name == "TIER_Medium");

                // The wearer's eye: the disabled FP camera embedded in the rig.
                Transform eye = null;
                foreach (Camera embedded in fpRig.GetComponentsInChildren<Camera>(true))
                { eye = embedded.transform; break; }

                var controller = player.GetComponent<JetpackVisualController>();
                var motionState = player.GetComponent<JetpackMotionState>();
                if (controller == null || motionState == null)
                    throw new InvalidOperationException("Jetpack components missing.");
                controller.ApplyArmorProfile(
                    Resources.Load<ArmorDefinition>("Data/Armors/Medium"));
                controller.RefreshTeamMaterials();

                foreach (Renderer r in tpBody.GetComponentsInChildren<Renderer>(true))
                    if (!(r is ParticleSystemRenderer) && !(r is TrailRenderer) &&
                        !(r is LineRenderer))
                        r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;

                var camGo = new GameObject("FpProofCam");
                camGo.hideFlags = HideFlags.HideAndDontSave;
                var cam = camGo.AddComponent<Camera>();
                cam.nearClipPlane = 0.04f;
                cam.farClipPlane = 5000f;
                cam.fieldOfView = 75f;
                camGo.AddComponent<UniversalAdditionalCameraData>()
                    .renderPostProcessing = true;
                created.Add(camGo);
                ViewCameraField.SetValue(controller, cam);

                var labelGo = new GameObject("FpProofLabel");
                labelGo.hideFlags = HideFlags.HideAndDontSave;
                var label = labelGo.AddComponent<TextMesh>();
                label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                labelGo.GetComponent<MeshRenderer>().sharedMaterial = label.font.material;
                label.fontSize = 42;
                label.characterSize = 0.010f;
                label.anchor = TextAnchor.UpperLeft;
                label.color = Color.white;
                created.Add(labelGo);

                rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
                    { antiAliasing = 4, hideFlags = HideFlags.HideAndDontSave };
                image = new Texture2D(Width, Height, TextureFormat.RGB24, false)
                    { hideFlags = HideFlags.HideAndDontSave };
                cam.targetTexture = rt;

                Type snapType = typeof(JetpackMotionState.Snapshot);
                float dt = 1f / Fps;
                float speed = 10f, z2 = 0f, lean = 0f, fov = 75f;
                for (int frame = 0; frame < Frames; frame++)
                {
                    float t = frame * dt;
                    string phase;
                    float targetSpeed, accelY, energy, alt, lateralVel = 0f, xPos = 0f;
                    if (t < 3.5f)
                    {
                        phase = "SPEED  -  FOV KICK";
                        targetSpeed = 70f; accelY = 12f;
                        energy = 1f - t * 0.03f; alt = 4f;
                    }
                    else if (t < 7.5f)
                    {
                        phase = "STRAFE WEAVE  -  BANK LEAN";
                        targetSpeed = 55f; accelY = 6f; energy = 0.9f; alt = 4.5f;
                        float wt = t - 3.5f;
                        xPos = 9f * Mathf.Sin(wt * 1.5f);
                        lateralVel = 13.5f * Mathf.Cos(wt * 1.5f);
                    }
                    else if (t < 11f)
                    {
                        phase = "FULL BURN  -  THRUST RUMBLE";
                        targetSpeed = 68f; accelY = 18f;
                        energy = 0.9f - (t - 7.5f) * 0.14f;
                        alt = 4.5f + (t - 7.5f) * 1.6f;
                    }
                    else
                    {
                        phase = "TANK EMPTY  -  ENGINE SPUTTER";
                        targetSpeed = 30f;
                        energy = Mathf.Lerp(0.24f, 0.04f, (t - 11f) / 4f);
                        accelY = 5f * Mathf.Max(0f, Mathf.Sin(t * 6.5f));
                        alt = Mathf.Lerp(10.1f, 2.5f, (t - 11f) / 4f);
                    }
                    speed = Mathf.MoveTowards(speed, targetSpeed, 24f * dt);
                    z2 += speed * dt;

                    var worldVel = new Vector3(lateralVel, 0f, speed);
                    player.transform.position = new Vector3(xPos, StageY + alt, z2);
                    player.transform.rotation = Quaternion.identity;

                    object snap = Activator.CreateInstance(snapType);
                    SetSnap(snapType, snap, "worldPosition", player.transform.position);
                    SetSnap(snapType, snap, "worldVelocity", worldVel);
                    SetSnap(snapType, snap, "localVelocity", worldVel);
                    SetSnap(snapType, snap, "localAccel", new Vector3(0f, accelY, 0f));
                    SetSnap(snapType, snap, "speed", speed);
                    SetSnap(snapType, snap, "speed01", Mathf.Clamp01(speed / 80f));
                    SetSnap(snapType, snap, "flyActive", true);
                    SetSnap(snapType, snap, "energy01", energy);
                    SetSnap(snapType, snap, "grounded", false);
                    SetSnap(snapType, snap, "posture", JetpackPosture.Thrust);
                    MotionStateField.SetValue(motionState, snap);

                    AfterburnerField.SetValue(controller,
                        t >= 7.5f && t < 11f ? Mathf.Clamp01((t - 7.5f) * 2.2f) : 0f);
                    SetEmission.Invoke(controller, new object[] { true, frame == 0 });
                    DriveEnergyGauge.Invoke(controller, null);
                    foreach (ParticleSystem ps in
                             player.GetComponentsInChildren<ParticleSystem>(false))
                        if (ps.isPlaying)
                            ps.Simulate(dt, false, false, true);

                    // CameraDirector.FlightDutch, explicit-time twin.
                    float leanTarget = Mathf.Clamp(-lateralVel * 0.22f, -5f, 5f);
                    lean += (leanTarget - lean) * (1f - Mathf.Exp(-7f * dt));
                    float thrust01 = Mathf.Clamp01(accelY / 18f);
                    float rumble = (Mathf.PerlinNoise(t * 23f, 0.5f) - 0.5f) * 2f *
                                   0.45f * thrust01;
                    float sputter = 0f;
                    if (energy < 0.25f)
                    {
                        float strain = 1f - Mathf.InverseLerp(0.03f, 0.25f, energy);
                        sputter = Mathf.Sin(t * 41f) *
                                  Mathf.Max(0f, Mathf.Sin(t * 6.5f)) * 0.7f * strain;
                    }
                    float s01 = Mathf.Clamp01(speed / 80f);
                    float fovTarget = Mathf.Lerp(75f, 83f, s01 * s01);
                    fov += (fovTarget - fov) * (1f - Mathf.Exp(-6f * dt));
                    float dutch = (lean + rumble + sputter) * (fov / 75f);
                    cam.fieldOfView = fov;

                    Vector3 camPos = eye != null
                        ? eye.position
                        : fpRig.position + Vector3.up * 0.2f;
                    Quaternion camRot = Quaternion.Euler(5f, 0f, dutch);
                    camGo.transform.SetPositionAndRotation(camPos, camRot);

                    label.text = phase + "   energy " +
                                 Mathf.RoundToInt(energy * 100f) + "%";
                    labelGo.transform.rotation = camRot;
                    labelGo.transform.position =
                        camPos + camRot * new Vector3(-0.85f, 0.52f, 1.6f);

                    cam.Render();
                    RenderTexture.active = rt;
                    image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                    image.Apply();
                    RenderTexture.active = null;
                    File.WriteAllBytes(
                        Path.Combine(OutDir, "frame_" + frame.ToString("D4") + ".png"),
                        image.EncodeToPNG());
                }
                Debug.Log("[FpFeelProof] capture complete: " + Frames + " frames");
            }
            catch (Exception e)
            {
                Debug.LogError("[FpFeelProof] " + e);
            }
            finally
            {
                if (rt != null)
                {
                    RenderTexture.active = null;
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (image != null) UnityEngine.Object.DestroyImmediate(image);
                foreach (GameObject go in created)
                    if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
        }

        static void SetSnap(Type snapType, object snap, string field, object value)
        {
            FieldInfo f = snapType.GetField(field);
            if (f != null) f.SetValue(snap, value);
        }
    }
}
