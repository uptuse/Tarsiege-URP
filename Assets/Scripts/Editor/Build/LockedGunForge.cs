using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Source of truth for held-weapon presentation. Every generated node uses the same
    /// contract: node origin/Grip_R is the trigger hand, +Z is muzzle, +Y is top.
    /// </summary>
    internal static class LockedGunForge
    {
        const string FeelTestPrefix =
            "Assets/ThirdParty/Weapons/_FeelTest/Resources/FeelTestGuns/FT_";
        const string LockedModelRoot = "Assets/Content/Weapons/LockedModels/";
        const string ArmsPrefab =
            "Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab";
        const string BodyPrefab =
            "Assets/Resources/Prefabs/Character/TerraformerBody_3P.prefab";

        sealed class Choice
        {
            public string id;
            public string weapon;
            public string source;
            public Vector3 modelEuler;
            public float canonicalLength;
            public float rightZ;
            public float rightY;
            public float leftZ;
            public float leftY;
            public Vector3 leftEuler;
            public Vector3 rigPosition;
            public Vector3 rigEuler;
            public Vector3 firstPersonAnchorPosition;
            public float firstPersonPitch = -18f;
            public float firstPersonYaw = -40f;
            public float firstPersonRoll;
            public float firstPersonScaleMultiplier = 1f;
            public WeaponPresentation.AnimationPolicy animationPolicy;
            public string note;
        }

        // Grip coordinates are fractions of the normalized (+Z) model bounds. They are
        // authored per weapon from the approved placements, then converted to metres at
        // forge time so both views consume identical anchors.
        // Phase 1 fallback for utility weapons outside the Project Gun acceptance set.
        // Core guns each carry an explicit camera-space Grip_R anchor below. Separate
        // depths compensate for their very different grip-to-muzzle geometry while all
        // model transforms remain uniformly scaled.
        // The reviewer works in glTF space (screen-right is -X); Unity mirrors X, which
        // inverts yaw and roll. Re-export from the reviewer to change these three values.
        // Phase 1 weapon-only framing, matched to the approved chaingun reference at
        // 16:9 / 75 degree FOV. The closer depth gives the weapon its intended bulk;
        // the chaingun muzzle lands at viewport (0.58, 0.50), while the trigger grip
        // remains beyond the lower-right edge at about (1.09, 0.04). canonicalLength
        // preserves the intended relative size differences between the core guns.
        static readonly Vector3 FirstPersonFallbackAnchorPosition =
            new Vector3(.1620f, -.0700f, .1000f);
        // The reviewer uses THREE.Euler's XYZ order.  Mirroring its quaternion across
        // X gives this Unity-space quaternion; using Quaternion.Euler(-4,-6,0) here
        // silently switches to Unity's ZXY order and is about 0.42 degrees off.
        static readonly Quaternion FirstPersonAnchorRotation = new Quaternion(
            -.03489418f, -.01744177f, .00060908f, .99923861f);
        const float FirstPersonAnchorScale = .6800000f;

        static readonly Choice[] Choices =
        {
            new Choice { id="gun_spinfusor", weapon="Spinfusor",
                source=LockedModelRoot+"spinfusor.fbx", modelEuler=new Vector3(0f,90f,0f),
                canonicalLength=.85f, rightZ=.20f, rightY=.20f, leftZ=.59f, leftY=.14f,
                rigPosition=new Vector3(.20f,-.39f,.25f), rigEuler=new Vector3(-1f,0f,0f),
                firstPersonAnchorPosition=new Vector3(.162f,-.171f,.080f),
                firstPersonPitch=1.904f, firstPersonYaw=3.329f, firstPersonRoll=1.943f,
                firstPersonScaleMultiplier=1.0648498f,
                animationPolicy=WeaponPresentation.AnimationPolicy.OneShot,
                note="rear trigger grip / forward underside cradle" },
            new Choice { id="gun_grenade", weapon="GrenadeLauncher",
                source=LockedModelRoot+"grenade-launcher.fbx", canonicalLength=.90f,
                rightZ=.16f, rightY=.22f, leftZ=.57f, leftY=.06f,
                leftEuler=new Vector3(12f,0f,0f), rigPosition=new Vector3(.19f,-.40f,.28f),
                firstPersonAnchorPosition=new Vector3(.292f,-.211f,.080f), firstPersonPitch=-15.5f,
                animationPolicy=WeaponPresentation.AnimationPolicy.OneShot,
                note="rear trigger grip / lower foregrip frame" },
            new Choice { id="gun_plasma", weapon="Plasma",
                source=LockedModelRoot+"plasma-gun.fbx", modelEuler=new Vector3(0f,180f,0f),
                canonicalLength=.75f,
                rightZ=.19f, rightY=.21f, leftZ=.60f, leftY=.13f,
                rigPosition=new Vector3(.21f,-.40f,.24f),
                firstPersonAnchorPosition=new Vector3(.224f,-.242f,.090f), firstPersonPitch=-23f,
                note="rear trigger grip / forward underside" },
            new Choice { id="gun_laser", weapon="LaserRifle",
                source=LockedModelRoot+"laser-rifle.fbx", canonicalLength=1.05f,
                rightZ=.25f, rightY=.22f, leftZ=.61f, leftY=.23f,
                rigPosition=new Vector3(.16f,-.39f,.29f), rigEuler=new Vector3(-1f,0f,0f),
                firstPersonAnchorPosition=new Vector3(.313f,-.248f,.090f), firstPersonPitch=-17f,
                note="rear trigger grip with stock rearward / forward handguard" },
            new Choice { id="gun_mortar", weapon="Mortar",
                source=LockedModelRoot+"mortar.fbx", canonicalLength=1.00f,
                rightZ=.15f, rightY=.24f, leftZ=.55f, leftY=.08f,
                leftEuler=new Vector3(8f,0f,0f), rigPosition=new Vector3(.19f,-.42f,.30f),
                firstPersonAnchorPosition=new Vector3(.330f,-.257f,.090f), firstPersonPitch=-16.5f,
                animationPolicy=WeaponPresentation.AnimationPolicy.OneShot,
                note="rear control grip / forward underside" },
            new Choice { id="gun_chaingun", weapon="Chaingun",
                source=LockedModelRoot+"chaingun.fbx", modelEuler=new Vector3(0f,90f,0f),
                canonicalLength=1.00f, rightZ=.16f, rightY=.24f, leftZ=.53f, leftY=.11f,
                rigPosition=new Vector3(.18f,-.40f,.29f),
                firstPersonAnchorPosition=new Vector3(.341f,-.2595f,.070f), firstPersonPitch=-17.5f,
                animationPolicy=WeaponPresentation.AnimationPolicy.ContinuousRotor,
                note="rear control grip / stationary forward underside" },
            new Choice { id="gun_blaster", weapon="Blaster",
                source=FeelTestPrefix+"scifi-futuristic-gun-weapon-3d-model.prefab",
                canonicalLength=.55f, rightZ=.18f, rightY=.22f, leftZ=.66f, leftY=.05f,
                leftEuler=new Vector3(-8f,0f,0f), rigPosition=new Vector3(.23f,-.38f,.22f),
                firstPersonAnchorPosition=new Vector3(.168f,-.196f,.140f),
                note="rear trigger grip / dedicated front vertical grip" },

            // Existing utility viewmodels stay supported and are deliberately outside
            // the Project Gun acceptance matrix.
            new Choice { id="gun_repair", weapon="RepairTool",
                source=FeelTestPrefix+"retro-proj.prefab", canonicalLength=.55f,
                rightZ=.18f,rightY=.22f,leftZ=.58f,leftY=.12f,
                rigPosition=new Vector3(.20f,-.39f,.24f) },
            new Choice { id="gun_targeting", weapon="TargetingLaser",
                source=FeelTestPrefix+"retro-proj.prefab", canonicalLength=.55f,
                rightZ=.18f,rightY=.22f,leftZ=.58f,leftY=.12f,
                rigPosition=new Vector3(.20f,-.39f,.24f) },
            new Choice { id="gun_elf", weapon="Elf",
                source=FeelTestPrefix+"sci-fi-gun.prefab", canonicalLength=.60f,
                rightZ=.18f,rightY=.22f,leftZ=.58f,leftY=.12f,
                rigPosition=new Vector3(.20f,-.39f,.24f) },
        };

        [MenuItem("Tarsiege/Weapons/Forge Locked Guns")]
        internal static void RunFromMenu()
        {
            Run();
            AssetDatabase.SaveAssets();
        }

        internal static void Run()
        {
            ConfigureLockedModelImports();
            int count = Inject(ArmsPrefab, "ViewmodelSocket", "VM_", true);
            count += Inject(BodyPrefab, "WeaponSocket_R", "W3P_", false);
            if (count > 0) AssetDatabase.SaveAssets();
            Forge.Ok("LockedGunForge: authored " + count +
                     " grip-normalized weapon presentation nodes");
        }

        static int Inject(string prefabPath, string socketName, string prefix, bool firstPerson)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null)
            {
                Debug.LogWarning("[LockedGun] missing character prefab " + prefabPath);
                return 0;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            int count = 0;
            try
            {
                var sockets = new List<Transform>();
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == socketName) sockets.Add(t);

                foreach (Transform socket in sockets)
                {
                    RemoveStaleNodes(socket, prefix);
                    EnsureIkTarget(socket);
                    foreach (Choice choice in Choices)
                        if (Build(socket, prefix + choice.id, choice, firstPerson)) count++;
                }

                if (firstPerson)
                {
                    EnsureFirstPersonArmDrivers(root.transform);
                    SolveFirstPersonPoses(root.transform);
                }

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            return count;
        }

        static bool Build(Transform socket, string nodeName, Choice choice, bool firstPerson)
        {
            Transform old = socket.Find(nodeName);
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);

            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(choice.source);
            if (source == null)
            {
                Debug.LogWarning("[LockedGun] " + choice.weapon + ": missing " + choice.source);
                return false;
            }

            var node = new GameObject(nodeName);
            node.layer = socket.gameObject.layer;
            node.transform.SetParent(socket, false);

            var model = (GameObject)PrefabUtility.InstantiatePrefab(source);
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely,
                InteractionMode.AutomatedAction);
            model.name = "Model_" + choice.id;
            model.transform.SetParent(node.transform, false);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.Euler(choice.modelEuler);

            StripForbiddenComponents(model);
            SetLayerRecursive(model.transform, socket.gameObject.layer);

            Transform sourceMuzzle = FindSourceMuzzle(model.transform);
            Vector3 sourceMuzzlePosition = sourceMuzzle != null
                ? node.transform.InverseTransformPoint(sourceMuzzle.position)
                : Vector3.positiveInfinity;
            if (sourceMuzzle != null && sourceMuzzle.name == "MuzzleVisual")
                sourceMuzzle.name = "SourceMuzzle";

            if (!TryLocalBounds(node.transform, model.transform, out Bounds bounds) ||
                bounds.size.z <= 1e-5f)
            {
                UnityEngine.Object.DestroyImmediate(node);
                Debug.LogWarning("[LockedGun] " + choice.weapon + ": no usable +Z bounds");
                return false;
            }

            Vector3 right = FractionPoint(bounds, .5f, choice.rightY, choice.rightZ);
            Vector3 left = FractionPoint(bounds, .5f, choice.leftY, choice.leftZ);
            model.transform.localPosition -= right;
            left -= right;

            Vector3 muzzle = sourceMuzzlePosition.x < float.PositiveInfinity
                ? sourceMuzzlePosition - right
                : new Vector3(0f, bounds.center.y - right.y, bounds.max.z - right.z);
            if (muzzle.z <= left.z)
                muzzle = new Vector3(muzzle.x, muzzle.y, bounds.max.z - right.z);

            // Both views normalize the model to its canonical length. First person also
            // divides out the socket chain's scale so a weapon covers the SAME screen
            // area on every armor tier (the tiers differ by 0.94 / 1.00 / 1.18), then
            // applies the reviewer's approved on-screen size.
            float scale = choice.canonicalLength / bounds.size.z;
            scale /= firstPerson ? SocketScaleUnderRig(socket) : ParentUniformScale(socket);
            if (firstPerson)
                scale *= FirstPersonAnchorScale * choice.firstPersonScaleMultiplier;
            node.transform.localScale = Vector3.one * scale;

            Transform gripR = Marker(node.transform, "Grip_R", Vector3.zero, Vector3.zero);
            Transform gripL = Marker(node.transform, "Grip_L", left, choice.leftEuler);
            Transform muzzleVisual = Marker(node.transform, "MuzzleVisual", muzzle, Vector3.zero);

            // The first-person rig pose seeded here is a fallback: SolveFirstPersonPoses
            // overwrites it for every weapon in every tier from the shared screen anchor.
            var presentation = node.AddComponent<WeaponPresentation>();
            Vector3 tierOffset = FirstPersonTierOffset(socket);
            presentation.Configure(gripR, gripL, muzzleVisual, choice.canonicalLength,
                choice.modelEuler, choice.rigPosition + tierOffset,
                choice.rigEuler + new Vector3(-2f, -18f, 4f),
                Vector3.one * .68f, choice.animationPolicy);
            if (firstPerson)
            {
                presentation.firstPersonAnchorPosition = FirstPersonAnchor(choice);
                presentation.firstPersonAnchorRotation = FirstPersonRotation(choice);
            }

            foreach (Animation animation in model.GetComponentsInChildren<Animation>(true))
            {
                animation.playAutomatically = false;
                foreach (AnimationState state in animation)
                    state.wrapMode = choice.animationPolicy ==
                        WeaponPresentation.AnimationPolicy.ContinuousRotor
                        ? WrapMode.Loop : WrapMode.Once;
                animation.Stop();
            }
            if (firstPerson)
                foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
                {
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                }

            node.SetActive(false);
            if (!string.IsNullOrEmpty(choice.note))
                Debug.Log("[LockedGun] " + nodeName + " — " + choice.note);
            return true;
        }

        static Vector3 FirstPersonTierOffset(Transform socket)
        {
            for (Transform t = socket; t != null; t = t.parent)
            {
                if (t.name == "TIER_Light") return new Vector3(.01f, .015f, -.01f);
                if (t.name == "TIER_Heavy") return new Vector3(-.015f, -.02f, .02f);
            }
            return Vector3.zero;
        }

        /// <summary>
        /// Locks every first-person weapon to its camera-space Grip_R anchor by moving
        /// the COMPLETE arms rig so its ViewmodelSocket lands on that anchor. Each gun
        /// gets a different depth/offset, but all three armor tiers solve to the same
        /// per-gun framing and every rig scale remains exactly one.
        /// </summary>
        static void SolveFirstPersonPoses(Transform completeRig)
        {
            Vector3 oldPosition = completeRig.localPosition;
            Quaternion oldRotation = completeRig.localRotation;
            Vector3 oldScale = completeRig.localScale;
            try
            {
                foreach (Transform tier in completeRig)
                {
                    if (!tier.name.StartsWith("TIER_", StringComparison.Ordinal)) continue;
                    foreach (Transform other in completeRig)
                        if (other.name.StartsWith("TIER_", StringComparison.Ordinal))
                            other.gameObject.SetActive(other == tier);

                    // With the rig at identity the socket's world pose IS its pose
                    // relative to the rig root, so this is one rigid solve per tier
                    // rather than a search: rig = anchor * socket⁻¹.
                    completeRig.localPosition = Vector3.zero;
                    completeRig.localRotation = Quaternion.identity;
                    completeRig.localScale = Vector3.one;
                    SampleFirstPersonIdle(tier);

                    Transform socket = FindNamed(tier, "ViewmodelSocket");
                    if (socket == null) continue;
                    int posed = 0;
                    foreach (Choice choice in Choices)
                    {
                        Transform node = socket.Find("VM_" + choice.id);
                        WeaponPresentation presentation = node == null
                            ? null : node.GetComponent<WeaponPresentation>();
                        if (presentation == null) continue;
                        Quaternion anchorRotation = FirstPersonRotation(choice);
                        Quaternion rigRotation =
                            anchorRotation * Quaternion.Inverse(socket.rotation);
                        Vector3 anchorPosition = FirstPersonAnchor(choice);
                        Vector3 rigPosition =
                            anchorPosition - rigRotation * socket.position;
                        presentation.firstPersonAnchorPosition = anchorPosition;
                        presentation.firstPersonAnchorRotation = anchorRotation;
                        presentation.firstPersonRigPosition = rigPosition;
                        presentation.firstPersonRigEuler = rigRotation.eulerAngles;
                        presentation.firstPersonRigScale = Vector3.one;
                        posed++;
                    }
                    Debug.Log("[ProjectGun] " + tier.name + " solved " + posed +
                              " per-weapon camera anchors and rotations");
                }
            }
            finally
            {
                completeRig.localPosition = oldPosition;
                completeRig.localRotation = oldRotation;
                completeRig.localScale = oldScale;
                foreach (Transform tier in completeRig)
                    if (tier.name.StartsWith("TIER_", StringComparison.Ordinal))
                        tier.gameObject.SetActive(tier.name == "TIER_Medium");
            }
        }

        static void EnsureFirstPersonArmDrivers(Transform completeRig)
        {
            foreach (FirstPersonArmPresentation stale in
                     completeRig.GetComponentsInChildren<FirstPersonArmPresentation>(true))
            {
                Animator owner = stale.GetComponent<Animator>();
                if (owner == null || !owner.isHuman)
                    UnityEngine.Object.DestroyImmediate(stale);
            }
            foreach (Animator animator in completeRig.GetComponentsInChildren<Animator>(true))
            {
                if (!animator.isHuman) continue;
                FirstPersonArmPresentation driver =
                    animator.GetComponent<FirstPersonArmPresentation>();
                if (driver == null)
                    driver = animator.gameObject.AddComponent<FirstPersonArmPresentation>();
                driver.Configure(FirstPersonFallbackAnchorPosition, FirstPersonAnchorRotation);
                driver.weaponOnlyPhase = true;
            }
        }

        static Vector3 FirstPersonAnchor(Choice choice) =>
            choice.firstPersonAnchorPosition.sqrMagnitude > 1e-8f
                ? choice.firstPersonAnchorPosition
                : FirstPersonFallbackAnchorPosition;

        static Quaternion FirstPersonRotation(Choice choice) =>
            string.IsNullOrEmpty(choice.id) || !choice.id.StartsWith("gun_", StringComparison.Ordinal)
                ? FirstPersonAnchorRotation
                : Quaternion.Euler(choice.firstPersonPitch, choice.firstPersonYaw,
                    choice.firstPersonRoll);

        /// <summary>
        /// Uniform scale accumulated from the socket up to (but excluding) the rig root,
        /// which is what the runtime rig pose scales against.
        /// </summary>
        static float SocketScaleUnderRig(Transform socket)
        {
            float scale = 1f;
            for (Transform t = socket; t != null && t.parent != null; t = t.parent)
            {
                Vector3 s = t.localScale;
                scale *= (Mathf.Abs(s.x) + Mathf.Abs(s.y) + Mathf.Abs(s.z)) / 3f;
            }
            return Mathf.Max(1e-5f, scale);
        }

        static void SampleFirstPersonIdle(Transform tier)
        {
            Animator animator = tier.GetComponentInChildren<Animator>(true);
            if (animator == null) return;
            AnimationClip clip = null;
            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(
                         CharacterPaths.FpClipDir + "Firstperson--Idle.anim.fbx"))
                if (asset is AnimationClip candidate &&
                    !candidate.name.StartsWith("__preview__", StringComparison.Ordinal))
                { clip = candidate; break; }
            if (clip != null) clip.SampleAnimation(animator.gameObject, 0f);
        }

        static Transform FindNamed(Transform root, string name)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.name == name) return child;
            return null;
        }

        static float ParentUniformScale(Transform socket)
        {
            Vector3 s = socket.lossyScale;
            return Mathf.Max(1e-5f,
                (Mathf.Abs(s.x) + Mathf.Abs(s.y) + Mathf.Abs(s.z)) / 3f);
        }

        static Vector3 FractionPoint(Bounds bounds, float x, float y, float z) =>
            new Vector3(Mathf.Lerp(bounds.min.x, bounds.max.x, x),
                        Mathf.Lerp(bounds.min.y, bounds.max.y, y),
                        Mathf.Lerp(bounds.min.z, bounds.max.z, z));

        static Transform Marker(Transform parent, string name, Vector3 position, Vector3 euler)
        {
            var marker = new GameObject(name);
            marker.layer = parent.gameObject.layer;
            marker.transform.SetParent(parent, false);
            marker.transform.localPosition = position;
            marker.transform.localRotation = Quaternion.Euler(euler);
            return marker.transform;
        }

        static bool TryLocalBounds(Transform node, Transform model, out Bounds bounds)
        {
            bounds = default;
            Renderer[] renderers = model.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return false;
            Vector3 min = Vector3.one * float.MaxValue;
            Vector3 max = Vector3.one * float.MinValue;
            foreach (Renderer renderer in renderers)
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = new Vector3(
                        (i & 1) == 0 ? renderer.bounds.min.x : renderer.bounds.max.x,
                        (i & 2) == 0 ? renderer.bounds.min.y : renderer.bounds.max.y,
                        (i & 4) == 0 ? renderer.bounds.min.z : renderer.bounds.max.z);
                    Vector3 local = node.InverseTransformPoint(corner);
                    min = Vector3.Min(min, local);
                    max = Vector3.Max(max, local);
                }
            bounds.SetMinMax(min, max);
            return true;
        }

        static Transform FindSourceMuzzle(Transform root)
        {
            string[] exact = { "SOCKET_MUZZLE", "MuzzleVisual", "Muzzle", "muzzle" };
            foreach (string name in exact)
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == name) return t;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name.IndexOf("muzzle", StringComparison.OrdinalIgnoreCase) >= 0)
                    return t;
            return null;
        }

        static void StripForbiddenComponents(GameObject model)
        {
            foreach (Collider component in model.GetComponentsInChildren<Collider>(true))
                UnityEngine.Object.DestroyImmediate(component);
            foreach (Rigidbody component in model.GetComponentsInChildren<Rigidbody>(true))
                UnityEngine.Object.DestroyImmediate(component);
            foreach (Camera component in model.GetComponentsInChildren<Camera>(true))
                UnityEngine.Object.DestroyImmediate(component);
            foreach (Light component in model.GetComponentsInChildren<Light>(true))
                UnityEngine.Object.DestroyImmediate(component);
            foreach (AudioListener component in model.GetComponentsInChildren<AudioListener>(true))
                UnityEngine.Object.DestroyImmediate(component);
        }

        static void SetLayerRecursive(Transform root, int layer)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = layer;
        }

        static void EnsureIkTarget(Transform socket)
        {
            Transform legacy = socket.Find("Foregrip");
            if (legacy != null) UnityEngine.Object.DestroyImmediate(legacy.gameObject);
            if (socket.Find("LeftHandIKTarget") != null) return;
            Marker(socket, "LeftHandIKTarget", Vector3.zero, Vector3.zero);
        }

        static void RemoveStaleNodes(Transform socket, string prefix)
        {
            string[] stale = { "weapon_spinfusor", "weapon_spinfusor_be", "gun_spinfusor",
                               "gun_sniper" };
            foreach (string id in stale)
            {
                Transform old = socket.Find(prefix + id);
                if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
            }
        }

        static void ConfigureLockedModelImports()
        {
            foreach (Choice choice in Choices)
            {
                if (!choice.source.StartsWith(LockedModelRoot, StringComparison.Ordinal)) continue;
                if (!(AssetImporter.GetAtPath(choice.source) is ModelImporter model)) continue;
                bool animate = choice.animationPolicy != WeaponPresentation.AnimationPolicy.None;
                bool changed = false;
                if (model.materialImportMode != ModelImporterMaterialImportMode.ImportStandard)
                { model.materialImportMode = ModelImporterMaterialImportMode.ImportStandard; changed = true; }
                if (model.animationType != ModelImporterAnimationType.Legacy)
                { model.animationType = ModelImporterAnimationType.Legacy; changed = true; }
                if (model.importAnimation != animate)
                { model.importAnimation = animate; changed = true; }
                if (model.importBlendShapes)
                { model.importBlendShapes = false; changed = true; }
                if (model.importCameras)
                { model.importCameras = false; changed = true; }
                if (model.importLights)
                { model.importLights = false; changed = true; }
                if (model.importNormals != ModelImporterNormals.Import)
                { model.importNormals = ModelImporterNormals.Import; changed = true; }
                if (model.importTangents != ModelImporterTangents.CalculateMikk)
                { model.importTangents = ModelImporterTangents.CalculateMikk; changed = true; }
                if (model.meshCompression != ModelImporterMeshCompression.Off)
                { model.meshCompression = ModelImporterMeshCompression.Off; changed = true; }
                if (model.isReadable)
                { model.isReadable = false; changed = true; }
                if (changed) model.SaveAndReimport();
            }
        }
    }
}
