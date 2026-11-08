using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GLTFast.Export;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Exports the forged Project Gun armatures and authored presentation values for
    /// the live web review workbench. Weapon visuals are converted from their locked
    /// FBX sources by the companion Blender script; the rigs must come from Unity so
    /// the generated arm-only meshes, bone names, sockets, and armor scales are exact.
    /// The Spinfusor visual also comes through Unity because its animated top-rail
    /// hierarchy is not reproduced faithfully by Blender's direct FBX importer.
    /// </summary>
    internal static class ProjectGunWebExporter
    {
        const string ArmsPrefab =
            "Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab";
        const string BodyPrefab =
            "Assets/Resources/Prefabs/Character/TerraformerBody_3P.prefab";
        const string IdleClip = CharacterPaths.FpClipDir +
                                "Firstperson--Idle.anim.fbx";
        const string SpinfusorSource =
            "Assets/Content/Weapons/LockedModels/spinfusor.fbx";

        static readonly string[] Armors = { "Light", "Medium", "Heavy" };
        static readonly (string id, string name)[] Weapons =
        {
            ("gun_spinfusor", "Spinfusor"),
            ("gun_grenade", "Grenade Launcher"),
            ("gun_plasma", "Plasma Gun"),
            ("gun_laser", "Laser Rifle"),
            ("gun_mortar", "Mortar"),
            ("gun_chaingun", "Chaingun"),
            ("gun_blaster", "Blaster"),
        };

        static bool _running;

        [MenuItem("Let Gravity Wait/Weapons/Export Project Gun Web Viewer")]
        internal static async void RunFromMenu()
        {
            if (_running)
            {
                Debug.LogWarning("[ProjectGunWeb] export already running");
                return;
            }

            _running = true;
            try { await Run(); }
            catch (Exception exception)
            {
                WriteStatus("failed", exception.ToString());
                Debug.LogException(exception);
            }
            finally { _running = false; }
        }

        static async Task Run()
        {
            string output = OutputRoot();
            Directory.CreateDirectory(output);
            WriteStatus("exporting", "Unity is exporting six live armature rigs.");

            foreach (string armor in Armors)
            {
                await ExportRig(ArmsPrefab, "1p", "VM_", armor, output);
                await ExportRig(BodyPrefab, "3p", "W3P_", armor, output);
            }

            await ExportSpinfusorVisual(output);
            WriteManifest(output);
            WriteStatus("complete", "Six rigs, Unity Spinfusor, and presentation data exported.");
            Debug.Log("[ProjectGunWeb] live viewer rigs -> " + output);
        }

        static async Task ExportSpinfusorVisual(string output)
        {
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(SpinfusorSource);
            if (source == null)
                throw new InvalidOperationException("Missing " + SpinfusorSource);

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
            try
            {
                instance.name = "Spinfusor_UnitySource";
                instance.SetActive(true);
                foreach (Animation animation in instance.GetComponentsInChildren<Animation>(true))
                {
                    animation.playAutomatically = false;
                    animation.Stop();
                    animation.enabled = false;
                }
                foreach (Animator animator in instance.GetComponentsInChildren<Animator>(true))
                    animator.enabled = false;

                string path = Path.Combine(output, "weapon-spinfusor.glb");
                var exportSettings = new ExportSettings
                {
                    Format = GltfFormat.Binary,
                    ImageDestination = ImageDestination.MainBuffer,
                    FileConflictResolution = FileConflictResolution.Overwrite,
                    Compression = Compression.Uncompressed,
                    JpgQuality = 78,
                };
                var exporter = new GameObjectExport(exportSettings,
                    new GameObjectExportSettings { OnlyActiveInHierarchy = true });
                if (!exporter.AddScene(new[] { instance }, "Spinfusor Unity Source"))
                    throw new InvalidOperationException("Could not collect Unity Spinfusor");
                if (!await exporter.SaveToFileAndDispose(path))
                    throw new InvalidOperationException("Could not save " + path);
                Debug.Log("[ProjectGunWeb] exported Unity Spinfusor " + path);
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        static async Task ExportRig(string prefabPath, string view, string weaponPrefix,
            string armor, string output)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                Transform selected = SelectTier(root.transform, armor);
                foreach (Transform transform in
                         selected.GetComponentsInChildren<Transform>(true))
                    if (transform.name.StartsWith(weaponPrefix, StringComparison.Ordinal))
                        transform.gameObject.SetActive(false);

                SampleIdle(selected);
                foreach (Animator animator in selected.GetComponentsInChildren<Animator>(true))
                    animator.enabled = false;

                string path = Path.Combine(output,
                    "rig-" + view + "-" + armor.ToLowerInvariant() + ".glb");
                var exportSettings = new ExportSettings
                {
                    Format = GltfFormat.Binary,
                    ImageDestination = ImageDestination.MainBuffer,
                    FileConflictResolution = FileConflictResolution.Overwrite,
                    Compression = Compression.Uncompressed,
                    JpgQuality = 78,
                };
                var hierarchySettings = new GameObjectExportSettings
                {
                    OnlyActiveInHierarchy = true,
                };
                var exporter = new GameObjectExport(exportSettings, hierarchySettings);
                if (!exporter.AddScene(new[] { selected.gameObject },
                        view.ToUpperInvariant() + " " + armor))
                    throw new InvalidOperationException("Could not collect " + view + "/" + armor);
                if (!await exporter.SaveToFileAndDispose(path))
                    throw new InvalidOperationException("Could not save " + path);
                Debug.Log("[ProjectGunWeb] exported " + path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        static Transform SelectTier(Transform root, string armor)
        {
            Transform selected = null;
            foreach (Transform child in root)
                if (child.name.StartsWith("TIER_", StringComparison.Ordinal))
                {
                    bool active = child.name == "TIER_" + armor;
                    child.gameObject.SetActive(active);
                    if (active) selected = child;
                }
            return selected ?? throw new InvalidOperationException("Missing TIER_" + armor);
        }

        static void SampleIdle(Transform tier)
        {
            Animator animator = tier.GetComponentInChildren<Animator>(true);
            if (animator == null) return;
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(IdleClip)
                .OfType<AnimationClip>()
                .FirstOrDefault(candidate =>
                    !candidate.name.StartsWith("__preview__", StringComparison.Ordinal));
            if (clip == null) return;
            clip.SampleAnimation(animator.gameObject, 0f);
            animator.Update(0f);
        }

        static void WriteManifest(string output)
        {
            var manifest = new WebManifest { weapons = new List<WebWeapon>() };
            GameObject arms = PrefabUtility.LoadPrefabContents(ArmsPrefab);
            GameObject body = PrefabUtility.LoadPrefabContents(BodyPrefab);
            try
            {
                foreach (var weapon in Weapons)
                {
                    var item = new WebWeapon
                    {
                        id = weapon.id,
                        name = weapon.name,
                        firstPerson = new List<WebTierPose>(),
                        thirdPerson = new List<WebTierPose>(),
                    };
                    foreach (string armor in Armors)
                    {
                        Transform vm = FindWeapon(SelectTier(arms.transform, armor),
                            "VM_" + weapon.id);
                        Transform w3p = FindWeapon(SelectTier(body.transform, armor),
                            "W3P_" + weapon.id);
                        WeaponPresentation presentation =
                            vm.GetComponent<WeaponPresentation>();
                        if (presentation == null)
                            throw new InvalidOperationException("Missing WeaponPresentation on " + vm.name);

                        if (string.IsNullOrEmpty(item.animationPolicy))
                        {
                            item.canonicalLength = presentation.canonicalLength;
                            item.normalizedModelEuler = presentation.normalizedModelEuler;
                            item.gripLPosition = presentation.authoredGripLPosition;
                            item.gripLEuler = presentation.gripL != null
                                ? presentation.gripL.localEulerAngles : Vector3.zero;
                            item.muzzlePosition = presentation.muzzleVisual != null
                                ? presentation.muzzleVisual.localPosition : Vector3.zero;
                            item.animationPolicy = presentation.animationPolicy.ToString();
                        }

                        item.firstPerson.Add(new WebTierPose
                        {
                            armor = armor.ToLowerInvariant(),
                            rigPosition = presentation.firstPersonRigPosition,
                            rigEuler = presentation.firstPersonRigEuler,
                            rigScale = presentation.firstPersonRigScale,
                            weaponScale = vm.localScale,
                        });
                        item.thirdPerson.Add(new WebTierPose
                        {
                            armor = armor.ToLowerInvariant(),
                            rigPosition = Vector3.zero,
                            rigEuler = Vector3.zero,
                            rigScale = Vector3.one,
                            weaponScale = w3p.localScale,
                        });
                    }
                    manifest.weapons.Add(item);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(arms);
                PrefabUtility.UnloadPrefabContents(body);
            }
            File.WriteAllText(Path.Combine(output, "presentation.json"),
                JsonUtility.ToJson(manifest, true));
        }

        static Transform FindWeapon(Transform tier, string name)
        {
            return tier.GetComponentsInChildren<Transform>(true)
                       .FirstOrDefault(transform => transform.name == name)
                   ?? throw new InvalidOperationException("Missing " + tier.name + "/" + name);
        }

        static string OutputRoot()
        {
            string repository = Directory.GetParent(Application.dataPath)!.FullName;
            return Path.Combine(repository, "Tools", "project-gun-reviewer", "public", "models");
        }

        static void WriteStatus(string state, string message)
        {
            string output = OutputRoot();
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, "export-status.json"),
                JsonUtility.ToJson(new WebStatus { state = state, message = message }, true));
        }

        [Serializable] sealed class WebStatus { public string state; public string message; }
        [Serializable] sealed class WebManifest { public List<WebWeapon> weapons; }

        [Serializable]
        sealed class WebWeapon
        {
            public string id;
            public string name;
            public float canonicalLength;
            public Vector3 normalizedModelEuler;
            public Vector3 gripLPosition;
            public Vector3 gripLEuler;
            public Vector3 muzzlePosition;
            public string animationPolicy;
            public List<WebTierPose> firstPerson;
            public List<WebTierPose> thirdPerson;
        }

        [Serializable]
        sealed class WebTierPose
        {
            public string armor;
            public Vector3 rigPosition;
            public Vector3 rigEuler;
            public Vector3 rigScale;
            public Vector3 weaponScale;
        }
    }
}
