using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Promotes the guns chosen in the feel-test gauntlet into real viewmodels.
    ///
    /// GunGauntletForge builds all 30 candidates as a disposable batch that only exists
    /// while the dev HUD is on; GunFeelTestDirector wears them over the real loadout at
    /// runtime and hands the originals back on teardown. Nothing there survives into a
    /// normal game. This forge is the other half: once a choice is locked, the model
    /// stops being a harness override and becomes the weapon's actual viewmodel —
    /// injected under every socket as VM_&lt;id&gt; / W3P_&lt;id&gt;, exactly like the
    /// spinfusor and Blood Eagle visuals, and selected by WeaponDefinition.viewmodelId
    /// which AssetForge authors.
    ///
    /// Two contracts make this durable, and both have bitten this project before:
    ///   * The ids are written in AssetForge, not patched onto the assets afterwards.
    ///     ForgeGameAssets recreates every WeaponDefinition from a fresh instance, so a
    ///     post-hoc assignment survives exactly until the next content forge.
    ///   * This runs from the tail of CharacterForge.Run, because that forge
    ///     delete-and-recreates the arms and body prefabs — the same reason
    ///     SpinfusorVisualForge.InjectExistingCharacterPrefabs is chained there.
    ///
    /// Ids are deliberately NOT the existing weapon_* ones: the forged spinfusor still
    /// owns VM_weapon_spinfusor, and two nodes of one name under a socket is a silent
    /// coin-flip over which one ShowOnly reveals.
    /// </summary>
    internal static class LockedGunForge
    {
        const string FeelTestPrefix = "Assets/ThirdParty/Weapons/_FeelTest/Resources/FeelTestGuns/FT_";
        const string ArmsPrefab = "Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab";
        const string BodyPrefab = "Assets/Resources/Prefabs/Character/TerraformerBody_3P.prefab";
        const string PlayerPrefab = "Assets/Resources/Prefabs/Player/Player.prefab";

        // ---- framing ------------------------------------------------------------------
        //
        // The mount is authored in CAMERA space and converted to socket-local at forge
        // time. That distinction is the whole reason this forge exists in its current
        // shape: ViewmodelSocket hangs off hand_r at a local rotation of (355.7, 89.1,
        // 72.3), so socket-space "right/up/forward" are three diagonals with no relation
        // to the screen. Hand-tuning in that frame produced a mount whose guns projected
        // to viewport x 0.96..21.35 — every one of them entirely outside the 0..1 frame,
        // several behind the near plane — while reading as plausible numbers.
        //
        // Targets are read off Tribes: Ascend reference frames (viewport coords, y up):
        // the weapon spans x 0.50..1.02 and y -0.05..0.50, i.e. it owns the lower right
        // and runs off both edges. Centre and width below are those numbers; they are
        // estimated from screenshots, so treat them as the knob, not as physics.
        const float CamFov = 60f;          // matches the scene camera
        const float CamAspect = 16f / 9f;
        // Aim point for the gun's BOUNDS centre. It is left of where the silhouette centre
        // lands: the gun runs off the right and bottom edges, so its visible mass sits
        // outboard of its bounds centre. Measured silhouette centroid came in at x 0.805
        // against a 0.76 aim, hence the 0.045 of lead here — the audit numbers below are
        // the silhouette, which is what the eye actually judges.
        static readonly Vector2 TargetCentre = new Vector2(0.652f, 0.225f);

        // Consistency comes from a shared WORLD length, not from a shared projected width.
        // Matching projected width was tried and is a trap: a gun pointing away from the
        // camera has almost no screen-space X extent, so the solve inflated every model to
        // ~1.8 m to make its *width* fill half the screen, and they ended up straddling the
        // near plane (measured min z of -0.4 to -0.93, i.e. behind the camera). Eight guns
        // at one length, one distance and one centre read consistently because they are
        // physically the same size, which is also what makes the 3P silhouettes sane.
        const float TargetLength = 0.75f;   // metres, longest axis of the held weapon
        const float NearMargin = 0.14f;     // keep the nearest corner this far off the lens

        // Camera space, so these read as they sound. The yaw is the load-bearing one: a
        // gun aimed straight down the view axis is seen end-on and reads as a stub, which
        // is what the reference frames avoid — Ascend's weapons sit across the lower right
        // at a clear angle, showing their length. GunGauntletForge already normalised every
        // gun to +Z-muzzle, which is what lets one rotation serve all eight.
        static readonly Vector3 CamEuler = new Vector3(-4f, -22f, 5f);

        /// <summary>Per-gun solved pose, filled by Solve() and logged for the audit.</summary>
        struct Framing
        {
            public Vector3 localPos;
            public Quaternion localRot;
            public float localScale;
            public float solvedScale;   // world scale applied to the model
        }

        sealed class Choice
        {
            public string id;        // viewmodelId; must match AssetForge exactly
            public string weapon;    // WeaponDefinition asset name, for the log only
            public string[] slugs;   // feel-test slug(s); 2 = kitbash pair, see below
            public string note;
        }

        static readonly Choice[] Choices =
        {
            // Spinfusor is a KITBASH that has not been cut yet: the AMK-48 body with the
            // Sci-Fi Gun III front. Both halves are wired side by side under one node so
            // the pairing is recorded in the project rather than in someone's memory —
            // this is a staging state and reads like one in game, on purpose.
            new Choice { id = "gun_spinfusor", weapon = "Spinfusor",
                slugs = new[] { "amk-48-lazer-gun", "sci-fi-gun-3" },
                note = "kitbash pending: AMK-48 body + Sci-Fi Gun III front" },

            new Choice { id = "gun_sniper", weapon = "LaserRifle",
                slugs = new[] { "sci-fi-weapon-gameready-gun-rifle" } },
            new Choice { id = "gun_plasma", weapon = "Plasma",
                slugs = new[] { "tech-gun" } },
            new Choice { id = "gun_mortar", weapon = "Mortar",
                slugs = new[] { "gun-repulzer" } },
            new Choice { id = "gun_grenade", weapon = "GrenadeLauncher",
                slugs = new[] { "sci-fi-gun-2" } },
            // One model, two weapons: repair and targeting are the same projector in hand.
            new Choice { id = "gun_repair", weapon = "RepairTool",
                slugs = new[] { "retro-proj" } },
            new Choice { id = "gun_targeting", weapon = "TargetingLaser",
                slugs = new[] { "retro-proj" } },
            new Choice { id = "gun_elf", weapon = "Elf",
                slugs = new[] { "sci-fi-gun" } },
        };

        /// <summary>Side-by-side offset for the un-cut kitbash donor, in mount space.</summary>
        static readonly Vector3 DonorOffset = new Vector3(0f, 0f, 0.45f);

        [MenuItem("Tarsiege/Weapons/Forge Locked Guns")]
        internal static void RunFromMenu()
        {
            Run();
            AssetDatabase.SaveAssets();
        }

        internal static void Run()
        {
            var solved = new Dictionary<string, Framing>();
            if (ResolveCameraToSocket(out Matrix4x4 camToSocket, out Quaternion socketRot,
                                      out float socketScale))
                foreach (Choice c in Choices)
                    if (Solve(c, camToSocket, socketRot, socketScale, out Framing f)) solved[c.id] = f;

            int injected = Inject(ArmsPrefab, "ViewmodelSocket", "VM_", true, solved);
            injected += Inject(BodyPrefab, "WeaponSocket_R", "W3P_", false, solved);
            if (injected > 0) AssetDatabase.SaveAssets();
            Forge.Ok("LockedGunForge: " + injected + " viewmodel node(s), " +
                     solved.Count + "/" + Choices.Length + " framed in camera space");
        }

        /// <summary>
        /// The transform that turns a camera-space point into a ViewmodelSocket-local one,
        /// sampled in the IDLE pose rather than bind pose — the socket rides an animated
        /// hand, and framing baked against bind pose is not the framing the player sees.
        /// This is the same reason ScreenshotTool poses the rig before its weapon_pov shot.
        /// </summary>
        static bool ResolveCameraToSocket(out Matrix4x4 camToSocket, out Quaternion socketRotation,
                                          out float socketScale)
        {
            camToSocket = Matrix4x4.identity;
            socketRotation = Quaternion.identity;
            socketScale = 1f;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefab);
            if (prefab == null)
            {
                Debug.LogWarning("[LockedGun] no Player prefab at " + PlayerPrefab +
                                 " — cannot solve framing; guns keep their authored pose.");
                return false;
            }

            var player = (GameObject)Object.Instantiate(prefab);
            try
            {
                Transform rig = null, socket = null;
                foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "CameraRig") rig = t;
                    if (t.name == "ViewmodelSocket") socket = t;
                }
                if (rig == null || socket == null)
                {
                    Debug.LogWarning("[LockedGun] Player prefab has no CameraRig/ViewmodelSocket " +
                                     "— cannot solve framing.");
                    return false;
                }

                // The matrix MUST be read while the clip is still sampled. Reading it after
                // animation mode stops gives the bind pose — which measured 10x off frame
                // and looked like a maths error rather than a sequencing one.
                bool posed = BeginIdlePose(player.transform);
                try
                {
                    // Rotation-only for the camera rig: its own scale is not part of the
                    // camera-space frame, and folding it in skews every offset.
                    Matrix4x4 rigToWorld = Matrix4x4.TRS(rig.position, rig.rotation, Vector3.one);
                    Matrix4x4 worldToSocket =
                        Matrix4x4.TRS(socket.position, socket.rotation, socket.lossyScale).inverse;
                    camToSocket = worldToSocket * rigToWorld;
                    socketRotation = Quaternion.Inverse(socket.rotation) * rig.rotation;
                    socketScale = Mathf.Max(1e-4f, socket.lossyScale.x);
                }
                finally { if (posed) AnimationMode.StopAnimationMode(); }
                return true;
            }
            finally { Object.DestroyImmediate(player); }
        }

        /// <summary>
        /// Sample frame 0 of the first-person idle onto the humanoid rig and LEAVE
        /// animation mode running — the caller reads transforms out of the posed rig and
        /// stops it afterwards. Returns false when nothing was sampled.
        /// </summary>
        static bool BeginIdlePose(Transform root)
        {
            Animator animator = null;
            foreach (var a in root.GetComponentsInChildren<Animator>(true))
                if (a.avatar != null && a.avatar.isHuman) { animator = a; break; }
            if (animator == null) return false;

            AnimationClip clip = null;
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(
                         CharacterPaths.FpClipDir + "Firstperson--Idle.anim.fbx"))
                if (o is AnimationClip c && !c.name.StartsWith("__preview__")) { clip = c; break; }
            if (clip == null)
            {
                Debug.LogWarning("[LockedGun] first-person idle clip not found — framing " +
                                 "solved against bind pose, which the player never sees.");
                return false;
            }

            AnimationMode.StartAnimationMode();
            AnimationMode.BeginSampling();
            AnimationMode.SampleAnimationClip(animator.gameObject, clip, 0f);
            AnimationMode.EndSampling();
            return true;
        }

        /// <summary>
        /// Closed-form fit of one gun into the target frame. Uniform scale comes from the
        /// gun's own projected width, so eight models of eight different authored sizes
        /// end up occupying the same slice of screen — which is what "consistent" means
        /// here. Position then places the projected centre on TargetCentre exactly.
        /// </summary>
        static bool Solve(Choice c, Matrix4x4 camToSocket, Quaternion socketRotation,
                          float socketScale, out Framing f)
        {
            f = default;
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(FeelTestPrefix + c.slugs[0] + ".prefab");
            if (src == null) return false;

            var probe = (GameObject)Object.Instantiate(src);
            Bounds raw;
            try
            {
                // Position and rotation are neutralised, scale is NOT: GunGauntletForge
                // bakes a per-gun size into the prefab root, and measuring at scale 1 while
                // Build() injects the authored scale made every solve wrong by that factor
                // (widths came out between 0.16 and 16.3 instead of a constant 0.52).
                probe.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var rends = probe.GetComponentsInChildren<Renderer>(true);
                if (rends.Length == 0) return false;
                raw = rends[0].bounds;
                for (int i = 1; i < rends.Length; i++) raw.Encapsulate(rends[i].bounds);
            }
            finally { Object.DestroyImmediate(probe); }

            // AABB of the gun once rotated into its camera-space pose.
            Quaternion rot = Quaternion.Euler(CamEuler);
            Vector3 lo = Vector3.one * float.MaxValue, hi = Vector3.one * float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3(
                    (i & 1) == 0 ? raw.min.x : raw.max.x,
                    (i & 2) == 0 ? raw.min.y : raw.max.y,
                    (i & 4) == 0 ? raw.min.z : raw.max.z);
                Vector3 p = rot * corner;
                lo = Vector3.Min(lo, p);
                hi = Vector3.Max(hi, p);
            }
            Vector3 size = hi - lo, centre = (hi + lo) * 0.5f;
            if (size.x <= 1e-5f) return false;

            float tanV = Mathf.Tan(CamFov * 0.5f * Mathf.Deg2Rad);
            float tanH = CamAspect * tanV;

            // One world length for every gun.
            float longest = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            if (longest <= 1e-5f) return false;
            float scale = TargetLength / longest;

            // Far enough out that the nearest corner clears the lens once scaled. Solving
            // this rather than picking a distance is what stops a long gun from reaching
            // back through the camera while a short one floats.
            float halfDepth = 0.5f * size.z * scale;
            float z = halfDepth + NearMargin;

            var target = new Vector3(
                z * (TargetCentre.x - 0.5f) * 2f * tanH,
                z * (TargetCentre.y - 0.5f) * 2f * tanV,
                z);
            Vector3 camPos = target - scale * centre;

            f.localPos = camToSocket.MultiplyPoint3x4(camPos);
            f.localRot = socketRotation * rot;
            f.localScale = scale / socketScale;
            f.solvedScale = scale;
            Debug.Log("[LockedGun] " + c.id + " solved: scale " + scale.ToString("F3") +
                      " (raw size " + size.ToString("F2") + ") -> local pos " +
                      f.localPos.ToString("F3"));
            return true;
        }

        static int Inject(string prefabPath, string socketName, string prefix, bool firstPerson,
                          Dictionary<string, Framing> solved)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null)
            {
                Debug.LogWarning("[LockedGun] missing character prefab " + prefabPath +
                                 " — run ForgeCharacter first.");
                return 0;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            int count = 0;
            try
            {
                // Three armour tiers means three sockets in the body rig; every one of
                // them needs the node or the gun vanishes on a tier the tester did not try.
                var sockets = new List<Transform>();
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == socketName) sockets.Add(t);
                if (sockets.Count == 0)
                {
                    Debug.LogWarning("[LockedGun] no '" + socketName + "' under " + prefabPath);
                    return 0;
                }

                foreach (Transform socket in sockets)
                    foreach (Choice c in Choices)
                    {
                        solved.TryGetValue(c.id, out Framing f);
                        if (Build(socket, prefix + c.id, c, firstPerson, f)) count++;
                    }

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }

            Forge.Ok(prefabPath + " <- " + count + " " + prefix + "* node(s)");
            return count;
        }

        static bool Build(Transform socket, string nodeName, Choice c, bool firstPerson,
                          Framing f)
        {
            // Idempotent: this forge re-runs on every character re-forge.
            Transform old = socket.Find(nodeName);
            if (old != null) Object.DestroyImmediate(old.gameObject);

            var node = new GameObject(nodeName);
            // A fresh GameObject lands on Default (0). Every other node under this socket
            // is on the socket's own layer, and the first-person camera selects what it
            // draws by layer — so a Default container is a viewmodel that can silently
            // fail to render, or render in the wrong pass.
            node.layer = socket.gameObject.layer;
            node.transform.SetParent(socket, false);
            if (firstPerson)
            {
                if (f.localScale <= 0f)
                {
                    Debug.LogWarning("[LockedGun] " + nodeName + ": framing unsolved, node " +
                                     "left at the socket origin (it will sit inside the camera).");
                    return false;
                }
                node.transform.localPosition = f.localPos;
                node.transform.localRotation = f.localRot;
                node.transform.localScale = Vector3.one * f.localScale;
            }
            else
            {
                // The 3P socket is already posed by the body rig; a second offset here
                // would double it and float the gun off the hand.
                node.transform.localPosition = Vector3.zero;
                node.transform.localRotation = Quaternion.identity;
            }

            int built = 0;
            for (int i = 0; i < c.slugs.Length; i++)
            {
                string path = FeelTestPrefix + c.slugs[i] + ".prefab";
                var src = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (src == null)
                {
                    Debug.LogWarning("[LockedGun] " + c.weapon + ": no feel-test prefab at " +
                                     path + " — run Tools/forge.sh TriageWeapons ForgeGunGauntlet " +
                                     "(that output is gitignored and does not survive a clean).");
                    continue;
                }

                var model = (GameObject)PrefabUtility.InstantiatePrefab(src);
                PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely,
                    InteractionMode.AutomatedAction);
                model.name = (i == 0 ? "Base_" : "FrontDonor_") + c.slugs[i];
                model.transform.SetParent(node.transform, false);
                model.transform.localPosition = i == 0 ? Vector3.zero : DonorOffset;
                model.transform.localRotation = Quaternion.identity;

                foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
                    t.gameObject.layer = socket.gameObject.layer;
                // A viewmodel never brings collision or physics into the camera rig.
                foreach (var col in model.GetComponentsInChildren<Collider>(true))
                    Object.DestroyImmediate(col);
                foreach (var rb in model.GetComponentsInChildren<Rigidbody>(true))
                    Object.DestroyImmediate(rb);
                if (firstPerson)
                    foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
                        r.shadowCastingMode = ShadowCastingMode.Off;
                built++;
            }

            if (built == 0)
            {
                Object.DestroyImmediate(node);
                return false;
            }

            // Inactive by default — ViewmodelController.ShowOnly activates the node whose
            // id matches the equipped weapon, and an always-on node means every gun in the
            // loadout renders at once.
            node.SetActive(false);
            if (c.note != null) Debug.Log("[LockedGun] " + nodeName + " — " + c.note);
            return true;
        }
    }
}
