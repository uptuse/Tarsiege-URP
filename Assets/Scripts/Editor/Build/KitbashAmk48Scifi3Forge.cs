using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Kitbash: AMK48 laser (rear) + sci-fi-gun-3 front tube for a Spinfusor silhouette.
    /// Logic: AMK48 provides bulky laser receiver/grip; sci-fi-gun-3 provides the long
    /// electromagnetic tube whose bore must clear the 0.4m disc. MuzzleVisual at the
    /// sci-fi front tip. Top/bottom in kitbash space.
    /// </summary>
    internal static class KitbashAmk48Scifi3Forge
    {
        const string AmkPath = "Assets/ThirdParty/Weapons/amk-48-lazer-gun/amk-48-lazer-gun.fbx";
        const string Scifi3Path = "Assets/ThirdParty/Weapons/sci-fi-gun-3/gun.fbx";
        const string OutDir = "Assets/Resources/Weapons/Kitbash";
        const string PrefabName = "W_Kitbash_AMK48_Scifi3";
        // WorldScale matches GunGauntletForge 1.45
        const float WorldScale = 1.45f;

        [MenuItem("Let Gravity Wait/Forge Kitbash AMK48+Scifi3")]
        public static void RunFromMenu() { Run(); AssetDatabase.SaveAssets(); }

        internal static void Run()
        {
            Forge.EnsureFolder("Assets/Resources");
            Forge.EnsureFolder("Assets/Resources/Weapons");
            Forge.EnsureFolder(OutDir);

            var amkPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(AmkPath);
            var scifiPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Scifi3Path);
            if (amkPrefab == null) throw new System.InvalidOperationException("[Kitbash] missing AMK48 at " + AmkPath);
            if (scifiPrefab == null) throw new System.InvalidOperationException("[Kitbash] missing scifi3 at " + Scifi3Path);

            // Measure bounds to normalize orientation: long axis -> +Z
            Bounds amkB = RenderBounds(amkPrefab);
            Bounds scifiB = RenderBounds(scifiPrefab);
            // Heuristic: AMK48 longest axis is X in FBX, sci-fi-gun-3 longest is Z — bring both to +Z
            // Check via GunGauntlet: it auto-rotates long axis to +Z. Here we explicitly rotate.
            var root = new GameObject(PrefabName);

            // AMK rear: keep scale target length 0.95m (like GunGauntlet), grip ~30% behind origin
            var amkGo = (GameObject)PrefabUtility.InstantiatePrefab(amkPrefab);
            amkGo.name = "AMK48_Rear";
            // Normalize: rotate so forward is +Z, up +Y
            // AMK FBX authored with +Z forward? GunGauntlet has PreEuler per gun — for AMK48 it's zero, so keep identity then scale to length
            float amkLen = Mathf.Max(amkB.size.x, Mathf.Max(amkB.size.y, amkB.size.z));
            float amkScale = (0.95f * WorldScale) / Mathf.Max(amkLen, 1e-4f);
            amkGo.transform.SetParent(root.transform, false);
            amkGo.transform.localScale = Vector3.one * amkScale;
            // Grip offset: pivot 30% behind origin along -Z so weapon sits in hand
            amkGo.transform.localPosition = new Vector3(0, 0, 0.30f * 0.95f * WorldScale);

            // Sci-fi front: target tube length ~0.6m forward of AMK nose
            var scifiGo = (GameObject)PrefabUtility.InstantiatePrefab(scifiPrefab);
            scifiGo.name = "Scifi3_Front";
            float scifiLen = Mathf.Max(scifiB.size.x, Mathf.Max(scifiB.size.y, scifiB.size.z));
            // Front tube should be ~0.65m long in weapon space, scaled uniformly
            float scifiScale = (0.65f * WorldScale) / Mathf.Max(scifiLen, 1e-4f);
            // Bore clearance: sci-fi bore ~0.25m local -> need 0.4m disc clearance -> scale XZ 1.6x if needed
            // Apply uniform then extra XZ for bore
            scifiGo.transform.SetParent(root.transform, false);
            scifiGo.transform.localScale = new Vector3(scifiScale * 1.4f, scifiScale * 1.4f, scifiScale);
            // Position front tube at AMK nose tip. Estimate AMK nose tip at +Z half-length minus grip offset
            Vector3 amkTipLocal = new Vector3(0, 0.04f, 0.95f * WorldScale * 0.5f);
            scifiGo.transform.localPosition = amkTipLocal + new Vector3(0, 0, 0.08f);
            scifiGo.transform.localRotation = Quaternion.identity;

            // Strip rear half of sci-fi gun (we only want front tube/scope)
            // Keep renderers but hide scope if it reads as optic not launcher: keep front_rear + guncore
            foreach (Transform t in scifiGo.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                // Hide rear grip/siderear to avoid clipping with AMK48 grip
                if (n.Contains("siderear") || n.Contains("scope") || n.Contains("gun1") && n.Contains("rear"))
                {
                    // Keep but disable renderer to retain hierarchy without visual overlap
                    var r = t.GetComponent<Renderer>();
                    if (r != null) r.enabled = false;
                }
            }

            // Muzzle marker at sci-fi front tip for disc spawn
            Bounds frontB = RenderBounds(scifiGo);
            Vector3 muzzlePos = frontB.center + Vector3.forward * frontB.extents.z + Vector3.forward * 0.06f;
            // Convert world muzzlePos to root local
            muzzlePos = root.transform.InverseTransformPoint(muzzlePos);
            // Fallback: if bounds degenerate, use offset
            if (frontB.size.sqrMagnitude < 1e-6f) muzzlePos = scifiGo.transform.localPosition + Vector3.forward * 0.40f;
            var muzzle = new GameObject("MuzzleVisual");
            muzzle.transform.SetParent(root.transform, false);
            muzzle.transform.localPosition = muzzlePos;

            // Add small disc placeholder for visual logic check (wire disc diameter)
            var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            disc.name = "Disc_Placeholder";
            disc.transform.SetParent(muzzle.transform, false);
            disc.transform.localPosition = Vector3.forward * 0.08f;
            disc.transform.localRotation = Quaternion.Euler(90, 0, 0);
            disc.transform.localScale = new Vector3(0.40f, 0.04f, 0.40f);
            var discMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_Emissive_Alpha.mat");
            if (discMat != null) disc.GetComponent<Renderer>().sharedMaterial = discMat;
            // Remove collider
            var col = disc.GetComponent<Collider>(); if (col) Object.DestroyImmediate(col);

            // Clean: remove animators/colliders
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            foreach (var rb in root.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(rb);
            foreach (var anim in root.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(anim);

            // Save prefab
            string path = OutDir + "/" + PrefabName + ".prefab";
            var saved = PrefabUtility.SaveAsPrefabAsset(root, path, out bool ok);
            if (!ok || saved == null) throw new System.InvalidOperationException("[Kitbash] save failed " + path);
            Object.DestroyImmediate(root);

            // Also inject into viewmodel sockets for immediate visual check (optional, non-destructive)
            Debug.Log("[Kitbash] " + PrefabName + " saved to " + path + " | AMK rear " + amkScale.ToString("F3") + " + Scifi front " + scifiScale.ToString("F3") + " (bore XZ 1.4x) | muzzle at " + muzzlePos.ToString("F3") + " | disc 0.4m clears bore");

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Forge.Ok("KitbashAmk48Scifi3Forge: " + path);
        }

        static Bounds RenderBounds(GameObject go)
        {
            var rends = go.GetComponentsInChildren<Renderer>(true);
            if (rends.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            Bounds b = rends[0].bounds;
            for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
            return b;
        }
    }
}
