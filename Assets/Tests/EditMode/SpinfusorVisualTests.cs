using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.Tests
{
    public class SpinfusorVisualTests
    {
        const string Root = "Assets/Resources/Weapons/Spinfusors/";

        static readonly (string prefab, System.Type discType)[] Variants =
        {
            ("SpinfusorAlphaVisual.prefab", typeof(SpinfusorDisc)),
            ("SpinfusorBloodEagleVisual.prefab", typeof(BEDiscCradle)),
        };

        [Test]
        public void CanonicalPrefabs_HaveCompleteLodsAnchorsAndDiscAnimation()
        {
            foreach (var variant in Variants)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Root + variant.prefab);
                Assert.IsNotNull(prefab, variant.prefab);

                var lod = prefab.GetComponent<LODGroup>();
                Assert.IsNotNull(lod, variant.prefab + " has no LODGroup");
                LOD[] levels = lod.GetLODs();
                Assert.AreEqual(3, levels.Length, variant.prefab);
                for (int i = 0; i < levels.Length; i++)
                    Assert.Greater(levels[i].renderers.Length, 0,
                        variant.prefab + " LOD" + i + " is empty");

                Transform disc = FindDeep(prefab.transform, "DiscPivot");
                Transform muzzle = FindDeep(prefab.transform, "MuzzleVisual");
                Assert.IsNotNull(disc, variant.prefab + " has no DiscPivot");
                Assert.IsNotNull(muzzle, variant.prefab + " has no MuzzleVisual");
                Assert.AreEqual(1, prefab.GetComponentsInChildren(variant.discType, true).Length,
                    variant.prefab + " disc animation component count");
                Assert.Greater(muzzle.localPosition.z, 0.7f,
                    variant.prefab + " muzzle is not at the forward tip");
                Assert.Greater(disc.GetComponentsInChildren<MeshRenderer>(true).Length, 0,
                    variant.prefab + " loaded disc has no renderers");
            }
        }

        [Test]
        public void CanonicalPrefabs_UseTexturedUrpMaterials()
        {
            foreach (var variant in Variants)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Root + variant.prefab);
                var materials = new HashSet<Material>();
                foreach (var renderer in prefab.GetComponentsInChildren<MeshRenderer>(true))
                    if (renderer.sharedMaterial != null) materials.Add(renderer.sharedMaterial);

                Assert.GreaterOrEqual(materials.Count, 6, variant.prefab);
                foreach (Material mat in materials)
                {
                    Assert.IsNotNull(mat.shader, mat.name);
                    Assert.AreEqual("Universal Render Pipeline/Lit", mat.shader.name, mat.name);
                    Assert.IsNotNull(mat.GetTexture("_BaseMap"),
                        mat.name + " lacks the 4K authored surface map");
                    if (!mat.name.EndsWith("_Glass") && !mat.name.EndsWith("_Glow"))
                    {
                        Assert.IsNotNull(mat.GetTexture("_BumpMap"), mat.name);
                        Assert.IsNotNull(mat.GetTexture("_MetallicGlossMap"), mat.name);
                    }
                }
            }
        }

        [Test]
        public void CanonicalPrefabs_StayInsideTriangleBudgets()
        {
            uint[] budgets = { 90000, 35000, 12000 };
            foreach (var variant in Variants)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Root + variant.prefab);
                LOD[] levels = prefab.GetComponent<LODGroup>().GetLODs();
                for (int lod = 0; lod < levels.Length; lod++)
                {
                    ulong triangles = 0;
                    var seen = new HashSet<Mesh>();
                    foreach (Renderer renderer in levels[lod].renderers)
                    {
                        var filter = renderer.GetComponent<MeshFilter>();
                        if (filter == null || filter.sharedMesh == null ||
                            !seen.Add(filter.sharedMesh)) continue;
                        Mesh mesh = filter.sharedMesh;
                        for (int sub = 0; sub < mesh.subMeshCount; sub++)
                            triangles += mesh.GetIndexCount(sub) / 3;
                    }
                    Assert.LessOrEqual(triangles, budgets[lod],
                        variant.prefab + " LOD" + lod + " triangle count");
                }
            }
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }
}
