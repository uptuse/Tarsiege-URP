using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Near-field ground detail kit: bakes grass-blade clump textures (green summer
    /// tuft), builds a crossed-quad tuft mesh with up-facing
    /// normals, creates alpha-clipped GPU-instanced HDRP/Lit materials and the
    /// detail-prototype prefabs that TerrainForge wires into the terrain detail
    /// system. Seed-stable and idempotent.
    /// </summary>
    internal static class GrassForge
    {
        const int TexSize = 256;
        const string TexDir = "Assets/Textures/Grass/";
        const string PrefabDir = "Assets/Prefabs/Detail/";

        internal static void Run()
        {
            // The constraint that produced the old green-only palette was a VALUE
            // constraint, not a hue one: dark blade bases read as a speckle carpet from
            // elevated cameras, so base->tip value contrast stays low and the mean stays
            // near the splat it grows out of. A straw palette obeys that same rule, so
            // the "no contrasting straw layer" restriction it was written as does not
            // follow. Dry is now the DOMINANT read (TerrainForge paints green only along
            // the moist valley belt), which is what puts bare mineral soil between clumps
            // instead of a continuous lawn.
            //
            // SATURATION IS PINNED TO THE TERRAIN, and this was measured the hard way.
            // The received advice — author hotter and let LUT_L2_broadside's 0.68
            // desaturation pull it back — does NOT survive the render: a first pass built
            // that way landed tip albedo at saturation 0.84 (green) and 0.79 (dry) against
            // terrain remaps of 0.25 (rocky_terrain_02) and 0.24 (dirt_floor), i.e. over
            // 3x the ground it grows out of, and read as fluorescent plastic. The grade
            // compresses far less than that headroom assumes. Author AT the target.
            //
            // VALUE is pinned the same way, and also measured. BuildTuftMesh forces every
            // blade normal to +Y, which is right on flat ground and WRONG on a hillside:
            // the tuft takes full overhead sun while the slope under it does not, so grass
            // out-lights its own ground the steeper the terrain gets. Measured on the
            // vista plate (elevated camera, grazing hillside — the worst case): grass at
            // terrain value made the dense region 68.2% brighter than the same region
            // before grass, against +0.1% on a no-grass control region in the same frame.
            // Scaling authored value to 0.65x brings that to roughly +28%, which reads as
            // dry grass catching the light rather than as glowing plastic. The remaining
            // excess is the +Y normal and cannot be tuned out from the palette alone.
            // Colour lives in the texture; both materials tint neutral white.
            BakeBladeTexture("grass_blades", 11,
                baseCol: new Color(0.16f, 0.18f, 0.10f),
                tipCol: new Color(0.31f, 0.35f, 0.23f),
                tipYellow: new Color(0.36f, 0.38f, 0.25f));
            // Straw. Anchored to dirt_floor's remap (0.55,0.49,0.42) the way the green is
            // anchored to rocky_terrain_02's (0.66,0.72,0.54); same low base->tip spread.
            // Allowed marginally more saturation than the ground — dead grass is the one
            // thing out here that legitimately carries a warm cast.
            BakeBladeTexture("grass_dry", 17,
                baseCol: new Color(0.18f, 0.16f, 0.10f),
                tipCol: new Color(0.38f, 0.33f, 0.23f),
                tipYellow: new Color(0.43f, 0.38f, 0.25f));

            Mesh tuftMesh = BuildTuftMesh("grass_tuft", 31);
            Forge.CreateAsset(tuftMesh, "Assets/Meshes/grass_tuft.asset");
            tuftMesh = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Meshes/grass_tuft.asset");

            Material green = CreateGrassMaterial("M_GrassBlades", TexDir + "grass_blades.png",
                Color.white);
            Material dry = CreateGrassMaterial("M_GrassDry", TexDir + "grass_dry.png",
                Color.white);

            CreatePrototypePrefab("GrassTuft", tuftMesh, green);
            CreatePrototypePrefab("DryTuft", tuftMesh, dry);
            // Far-ring prototype: same mesh, dry material because dry is the dominant
            // read. TerrainForge paints it sparse-large so a low-frequency silhouette
            // carries past where the dense-small layers fade.
            CreatePrototypePrefab("FarTuft", tuftMesh, dry);
        }

        // ---------------------------------------------------------------- texture

        /// <summary>Paint tapered curved blades in three fanning clumps into an RGBA PNG.</summary>
        static void BakeBladeTexture(string name, int seed, Color baseCol, Color tipCol, Color tipYellow)
        {
            var rng = new System.Random(seed);
            float R() => (float)rng.NextDouble();

            // Background RGB = mid blade color with alpha 0: mips average RGB across
            // the alpha edge, so a black background darkens distant tufts to specks.
            Color bleed = Color.Lerp(baseCol, tipCol, 0.6f);
            var px = new Color[TexSize * TexSize];
            for (int i = 0; i < px.Length; i++)
                px[i] = new Color(bleed.r, bleed.g, bleed.b, 0f);

            void Plot(int x, int y, Color c)
            {
                if (x < 0 || x >= TexSize || y < 0 || y >= TexSize) return;
                if (c.a > px[y * TexSize + x].a) px[y * TexSize + x] = c;
            }

            int[] clumps = { 46, 128, 210 };
            foreach (int cx in clumps)
            {
                int blades = 24 + rng.Next(8);
                for (int b = 0; b < blades; b++)
                {
                    float baseX = cx + (R() * 2f - 1f) * 16f;
                    float h = 110f + R() * 130f;
                    float lean = (baseX - cx) * (1.6f + R() * 1.2f); // fan outward
                    float bend = (R() * 2f - 1f) * 34f;              // extra curl
                    float bright = 0.86f + R() * 0.28f; // low per-blade value spread
                    float tipMix = R() * R();                        // some yellow tips

                    for (int y = 0; y < (int)h; y++)
                    {
                        float t = y / h;
                        float x = baseX + lean * t + bend * t * t;
                        float w = Mathf.Lerp(2.6f, 0.5f, t);
                        Color c = Color.Lerp(baseCol, Color.Lerp(tipCol, tipYellow, tipMix), t);
                        c *= bright;
                        c.a = 1f;
                        int x0 = Mathf.FloorToInt(x - w * 0.5f), x1 = Mathf.CeilToInt(x + w * 0.5f);
                        for (int ix = x0; ix <= x1; ix++)
                            Plot(ix, y, c);
                    }
                }
            }

            var tex = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, false);
            tex.SetPixels(px);
            tex.Apply();
            string path = TexDir + name + ".png";
            Forge.WritePngAndImport(path, tex);
            UnityEngine.Object.DestroyImmediate(tex);

            if (AssetImporter.GetAtPath(path) is TextureImporter imp)
            {
                imp.alphaIsTransparency = true;
                imp.mipmapEnabled = true;
                imp.mipMapsPreserveCoverage = true;
                imp.alphaTestReferenceValue = 0.35f;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.SaveAndReimport();
            }
        }

        // ------------------------------------------------------------------- mesh

        /// <summary>
        /// Three crossed planes (2 vertical segments each, slight forward bend),
        /// ~1.08 m tall x 1.3 m wide. Slightly bigger than v1 (+18% width, +8%
        /// height) so the retuned fewer-instances detail paint keeps its coverage at
        /// the 380 m draw distance (B3 grass fix). All normals forced to +Y so
        /// blades take terrain-like lighting with no dark backfaces.
        /// </summary>
        static Mesh BuildTuftMesh(string name, int seed)
        {
            var rng = new System.Random(seed);
            float R() => (float)rng.NextDouble();

            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            for (int p = 0; p < 3; p++)
            {
                float yawDeg = p * 60f + (R() * 2f - 1f) * 12f;
                Quaternion q = Quaternion.Euler(0f, yawDeg, 0f);
                Vector3 right = q * Vector3.right;
                Vector3 fwd = q * Vector3.forward;
                Vector3 root = fwd * ((R() * 2f - 1f) * 0.06f);
                float bendSign = R() > 0.5f ? 1f : -1f;

                float[] rowY = { 0f, 0.59f, 1.08f };
                float[] rowBend = { 0f, 0.07f, 0.22f };
                int baseIdx = verts.Count;
                for (int r = 0; r < 3; r++)
                {
                    Vector3 c = root + Vector3.up * rowY[r] + fwd * (bendSign * rowBend[r]);
                    verts.Add(c - right * 0.65f);
                    verts.Add(c + right * 0.65f);
                    float v = rowY[r] / rowY[2]; // normalized: mesh is now >1 m tall
                    uvs.Add(new Vector2(0f, v));
                    uvs.Add(new Vector2(1f, v));
                }
                for (int r = 0; r < 2; r++)
                {
                    int i0 = baseIdx + r * 2;
                    tris.Add(i0); tris.Add(i0 + 2); tris.Add(i0 + 3);
                    tris.Add(i0); tris.Add(i0 + 3); tris.Add(i0 + 1);
                }
            }

            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            var normals = new Vector3[verts.Count];
            for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.up;
            mesh.SetNormals(normals);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        // --------------------------------------------------------------- material

        static Material CreateGrassMaterial(string name, string texPath, Color tint)
        {
            Shader lit = UrpShaders.Find(UrpShaders.Lit);
            if (lit == null)
                throw new InvalidOperationException("URP Lit shader not found — is URP active?");
            var mat = new Material(lit) { name = name };
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex != null) mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", tint);
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_Smoothness", 0.22f);
            // URP alpha clipping needs the keyword and queue, not just the float — setting
            // _AlphaClip alone left every tuft rendering as an opaque quad.
            UrpMaterialCompat.SetAlphaClip(mat, 0.33f);
            mat.SetFloat("_Cull", 0f); // double-sided; URP has no normal-mode option
            // HDRP's _DoubleSidedNormalMode/_DoubleSidedConstants (used here to stop backfaces
            // flipping to -Y and rendering near-black) have no URP counterpart. URP's Lit always
            // flips backface normals; doubleSidedGI keeps the indirect term symmetric, which is
            // the part that was making the mid-field speckle read as a dark carpet.
            mat.doubleSidedGI = true;
            mat.enableInstancing = true;
            MaterialForge.Validate(mat);
            Forge.CreateAsset(mat, "Assets/Materials/" + name + ".mat");
            return AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/" + name + ".mat");
        }

        // ----------------------------------------------------------------- prefab

        static void CreatePrototypePrefab(string name, Mesh mesh, Material mat)
        {
            Forge.EnsureFolder(PrefabDir.TrimEnd('/'));
            string path = PrefabDir + name + ".prefab";
            var go = new GameObject(name);
            try
            {
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                // Save in place so Unity preserves the prefab GUID.
                PrefabUtility.SaveAsPrefabAsset(go, path);
                Forge.Ok(path);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
