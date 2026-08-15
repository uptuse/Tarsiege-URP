using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Cuts arm-and-hand geometry out of the Trooper's skinned meshes so the 1P view
    /// wears the exact same arms the 3P body does — same mesh data, same materials,
    /// same skin weights, just without the parts of the body that would fill the
    /// screen from behind the camera.
    ///
    /// The cut is by skin weight, not by UV island or submesh: a vertex belongs to
    /// the arms when its DOMINANT bone is an arm bone, and a triangle survives only
    /// when all three of its vertices do. Dominant-bone (rather than any-influence)
    /// is what keeps the shoulder seam tight — torso triangles routinely carry a
    /// small upperarm weight and would otherwise drag a slab of chest into view.
    ///
    /// The rebuilt mesh keeps the source bindposes, bone indices and submesh count
    /// untouched, so the sliced mesh drops straight onto the FBX's own
    /// SkinnedMeshRenderer (its bones[] and sharedMaterials[] stay valid).
    /// </summary>
    internal static class ArmsMeshForge
    {
        internal const string MeshDir = "Assets/Meshes/Character/";

        /// <summary>
        /// Arm bones of the Unreal-mannequin rig, cut at the shoulder: upper/lower
        /// arm (+ their twist and "Muscle" helpers), hand and every finger joint.
        /// clavicle_* is deliberately excluded — the deltoid/shoulder cap it drives
        /// reads as a floating lump when the camera sits inside the character.
        /// </summary>
        static readonly string[] FingerPrefixes =
            { "index_", "middle_", "ring_", "pinky_", "thumb_" };

        internal static bool IsArmBone(string boneName)
        {
            if (string.IsNullOrEmpty(boneName)) return false;
            string n = boneName.ToLowerInvariant();

            if (n.StartsWith("upperarm_") || n.StartsWith("lowerarm_") ||
                n.StartsWith("hand_"))
                return true;
            // "l_upperarm_Muscle", "r_forearm_Muscle" — side-prefixed, so match the tail.
            if (n.EndsWith("_upperarm_muscle") || n.EndsWith("_forearm_muscle"))
                return true;
            foreach (string f in FingerPrefixes)
                if (n.StartsWith(f)) return true;
            return false;
        }

        /// <summary>
        /// Slices every SkinnedMeshRenderer under <paramref name="root"/> down to its
        /// arm geometry, saving each result as a Mesh asset named
        /// "&lt;assetPrefix&gt;_&lt;renderer&gt;". Renderers left with no triangles are
        /// disabled (a model-prefab instance will not let us delete its children).
        /// Returns the number of renderers that still draw something.
        /// </summary>
        internal static int SliceInPlace(GameObject root, string assetPrefix)
            => SliceInPlace(root, null, assetPrefix);

        /// <summary>
        /// Humanoid-aware arm slicing. Vendor rigs use unrelated bone naming schemes,
        /// so descendants of the avatar's upper-arm bones are authoritative; legacy
        /// name matching remains only as a fallback for non-humanoid imports.
        /// </summary>
        internal static int SliceInPlace(GameObject root, Animator animator,
            string assetPrefix, bool includeUpperArms = true)
        {
            Forge.EnsureFolder(MeshDir.TrimEnd('/'));
            int kept = 0;

            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Mesh src = smr.sharedMesh;
                if (src == null) continue;

                if (!src.isReadable)
                {
                    Debug.LogWarning("[Forge] ArmsMesh: '" + src.name + "' is not readable — " +
                                     "cannot slice arms (check the FBX import settings); " +
                                     "renderer disabled.");
                    smr.enabled = false;
                    continue;
                }

                bool[] armBone = ArmBoneFlags(
                    smr.bones, animator, includeUpperArms);
                Mesh sliced = Slice(src, armBone, assetPrefix + "_" + smr.name);
                if (sliced == null)
                {
                    // Nothing of this piece is arm — boots, backpack, helmet…
                    smr.enabled = false;
                    smr.gameObject.SetActive(false);
                    continue;
                }

                smr.sharedMesh = sliced;
                // The camera sits inside these; a real bounds box would cull them the
                // moment the head bone leaves the frustum.
                smr.updateWhenOffscreen = true;
                kept++;
            }

            return kept;
        }

        static bool[] ArmBoneFlags(Transform[] bones, Animator animator,
            bool includeUpperArms)
        {
            var flags = new bool[bones != null ? bones.Length : 0];
            Transform left = animator != null
                ? animator.GetBoneTransform(HumanBodyBones.LeftUpperArm)
                : null;
            Transform right = animator != null
                ? animator.GetBoneTransform(HumanBodyBones.RightUpperArm)
                : null;
            for (int i = 0; i < flags.Length; i++)
            {
                Transform bone = bones[i];
                if (bone == null) continue;
                bool inLeftArm = left != null &&
                    (bone == left || bone.IsChildOf(left));
                bool inRightArm = right != null &&
                    (bone == right || bone.IsChildOf(right));
                bool upperArm = IsUpperArmBone(bone);
                flags[i] = bone != null &&
                    (((inLeftArm || inRightArm) &&
                      (includeUpperArms || !upperArm)) ||
                     ((left == null || right == null) && IsArmBone(bone.name) &&
                      (includeUpperArms || !upperArm)));
            }
            return flags;
        }

        static bool IsUpperArmBone(Transform bone)
        {
            for (Transform current = bone; current != null; current = current.parent)
            {
                string n = current.name.ToLowerInvariant();
                if (n.StartsWith("lowerarm_") || n.StartsWith("hand_") ||
                    n.EndsWith("_forearm_muscle"))
                    return false;
                if (n.StartsWith("upperarm_") ||
                    n.EndsWith("_upperarm_muscle"))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Rebuilds <paramref name="src"/> keeping only triangles whose three vertices
        /// are all dominated by an arm bone. Returns null when nothing survives.
        /// </summary>
        internal static Mesh Slice(Mesh src, bool[] armBone, string assetName)
        {
            BoneWeight[] weights = src.boneWeights;
            if (weights == null || weights.Length == 0)
            {
                Debug.LogWarning("[Forge] ArmsMesh: '" + src.name + "' has no skin weights — skipped.");
                return null;
            }

            bool[] keepVert = new bool[weights.Length];
            for (int i = 0; i < weights.Length; i++)
            {
                BoneWeight w = weights[i];
                int best = w.boneIndex0;
                float bw = w.weight0;
                if (w.weight1 > bw) { best = w.boneIndex1; bw = w.weight1; }
                if (w.weight2 > bw) { best = w.boneIndex2; bw = w.weight2; }
                if (w.weight3 > bw) { best = w.boneIndex3; }
                keepVert[i] = best >= 0 && best < armBone.Length && armBone[best];
            }

            Vector3[] srcVerts = src.vertices;
            Vector3[] srcNormals = src.normals;
            Vector4[] srcTangents = src.tangents;
            Vector2[] srcUv = src.uv;
            Vector2[] srcUv2 = src.uv2;
            Color[] srcColors = src.colors;

            var remap = new int[srcVerts.Length];
            for (int i = 0; i < remap.Length; i++) remap[i] = -1;

            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var tangents = new List<Vector4>();
            var uv = new List<Vector2>();
            var uv2 = new List<Vector2>();
            var colors = new List<Color>();
            var bw2 = new List<BoneWeight>();

            // Submesh count is preserved even when a submesh empties out, so the
            // renderer's sharedMaterials array still lines up one-for-one.
            var subTris = new List<int[]>(src.subMeshCount);
            int total = 0;

            for (int s = 0; s < src.subMeshCount; s++)
            {
                int[] tris = src.GetTriangles(s);
                var outTris = new List<int>(tris.Length);
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                    if (!keepVert[a] || !keepVert[b] || !keepVert[c]) continue;

                    outTris.Add(Emit(a));
                    outTris.Add(Emit(b));
                    outTris.Add(Emit(c));
                }
                total += outTris.Count;
                subTris.Add(outTris.ToArray());
            }

            if (total == 0) return null;

            var mesh = new Mesh
            {
                name = assetName,
                indexFormat = verts.Count > 65000
                    ? UnityEngine.Rendering.IndexFormat.UInt32
                    : UnityEngine.Rendering.IndexFormat.UInt16,
            };
            mesh.SetVertices(verts);
            if (normals.Count == verts.Count) mesh.SetNormals(normals);
            if (tangents.Count == verts.Count) mesh.SetTangents(tangents);
            if (uv.Count == verts.Count) mesh.SetUVs(0, uv);
            if (uv2.Count == verts.Count) mesh.SetUVs(1, uv2);
            if (colors.Count == verts.Count) mesh.SetColors(colors);

            mesh.boneWeights = bw2.ToArray();
            mesh.bindposes = src.bindposes;   // bone indices are untouched

            mesh.subMeshCount = subTris.Count;
            for (int s = 0; s < subTris.Count; s++)
                mesh.SetTriangles(subTris[s], s, false);

            mesh.RecalculateBounds();

            return Forge.CreateAsset(mesh, MeshDir + assetName + ".asset");

            int Emit(int i)
            {
                if (remap[i] >= 0) return remap[i];
                int n = verts.Count;
                remap[i] = n;
                verts.Add(srcVerts[i]);
                if (srcNormals != null && srcNormals.Length > i) normals.Add(srcNormals[i]);
                if (srcTangents != null && srcTangents.Length > i) tangents.Add(srcTangents[i]);
                if (srcUv != null && srcUv.Length > i) uv.Add(srcUv[i]);
                if (srcUv2 != null && srcUv2.Length > i) uv2.Add(srcUv2[i]);
                if (srcColors != null && srcColors.Length > i) colors.Add(srcColors[i]);
                bw2.Add(weights[i]);
                return n;
            }
        }
    }
}
