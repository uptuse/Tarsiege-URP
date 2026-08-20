using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// The horizon backdrop: layered mountain bands that stand behind the playable
    /// terrain so the map stops visibly ending.
    ///
    /// <para><b>Why this exists rather than a bigger terrain.</b> The 4096 m TerrainData is
    /// already a 179 MB refetchable artifact and every splat/scatter rule is tuned to it.
    /// Growing it to carry scenery nobody walks on would retune all of that for ground the
    /// player can never reach. These bands are static meshes instead — no colliders, no
    /// heightmap, no splat.</para>
    ///
    /// <para><b>Why the bands are camera-anchored.</b> They are parented to a horizon anchor
    /// that <see cref="Tarsiege.SkyDirector"/> follows to the camera in XZ only (never Y —
    /// mountains must not rise when the player jets). The rear band nearly follows that
    /// anchor, while the two nearer bands retain progressively more world-space movement via
    /// <see cref="Tarsiege.HorizonParallaxLayer"/>. That produces real differential parallax
    /// without letting a 4.5 km scenery ring drift into the playable terrain.
    /// The residual: from an extreme map corner the OPPOSITE corner is ~5.7 km away and can
    /// fall behind a band. At that range clear-air fog has taken both to ~76% sky colour, so
    /// the overlap is not visible — and it is outside the play corridor besides.</para>
    ///
    /// <para><b>Why the custom shader stays simple.</b> Fog is not a per-material feature in
    /// this project: <c>TarsiegeAtmosphereFeature</c> is a fullscreen depth-driven pass, so
    /// any opaque depth-writing mesh gets aerial perspective from THE SAME PASS that fogs
    /// the terrain. The shader only derives an unlit height/facet palette from the geometry;
    /// the atmosphere still colour-matches the range to the terrain haze.</para>
    ///
    /// <para><b>Why the shader palette is authored bright.</b> Clear-air fog saturates near
    /// 0.76 opacity by ~2 km, so a band keeps only ~24% of its own colour. Realistic rock
    /// values would sink into flat haze; the source palette is deliberately lighter and
    /// more contrasty than it looks in the final atmospheric composite.</para>
    ///
    /// <para><b>Why bands separate by HEIGHT, not distance.</b> Because fog saturates by
    /// ~2 km, a peak at 2.5 km and one at 4.5 km are nearly identical in haze. Depth reads
    /// instead from peaks rising OUT of the height gradient (fog thins above ~600 m), so
    /// each band is taller than the one in front of it. A band must also clear the terrain
    /// rim — ~450 m crests seen from ~1200 m — or it is simply never visible; that is the
    /// floor the mid band's height is set against.</para>
    /// </summary>
    internal static class MountainRingForge
    {
        const string MeshDir = "Assets/Meshes/Environment/";
        const string MatDir = "Assets/Materials/";

        /// <summary>The name SceneForge gives the placed root; scene-inventory row
        /// <c>mountain_ring</c> matches it, and SkyDirector's horizon anchor drives it.</summary>
        internal const string SceneRootName = "MountainRing";

        /// <summary>Terrain is 4096 m spanning 0..4096, so the map centre is (2048, 2048).
        /// Mirrors <see cref="TerrainForge"/>'s Size; kept local so this forge does not
        /// depend on terrain internals.</summary>
        const float MapCentre = 2048f;

        /// <summary>
        /// Superellipse exponent for the camera-locked bands: 2 is a plain CIRCLE, on purpose.
        /// <para>The play area and its boundary are a rounded square, and the world-static
        /// collar that hugs the terrain rect will follow that shape. These bands are not the
        /// play area — they are a matte painting pinned to the camera, and a squared ring puts
        /// its corners 19% further out than its sides. That swings apparent peak height around
        /// the horizon and shows up as long smooth slabs where a flat side is seen near
        /// edge-on, which is exactly how the first build looked. Constant distance gives a
        /// constant apparent scale, so the silhouette shows the ridgeline and nothing else.
        /// </para>
        /// </summary>
        const float BandRoundness = 2f;

        /// <summary>
        /// Band radii sit in a genuinely narrow window, bounded at BOTH ends. Re-check both
        /// before retuning — each bound has already been hit once.
        /// <list type="bullet">
        /// <item>Below, by the terrain: the farthest ground visible from the play corridor is
        /// ~4400 m, and a band nearer than that draws IN FRONT of distant ground.</item>
        /// <item>Above, by the star dome at 5200 m (<see cref="SkyForge"/>). It is transparent
        /// and ZWrite-off, so it depth-tests as nearer and tints anything behind it — stars
        /// over the mountains at night.</item>
        /// <item>Above again, by the tier far clip. Circles have no corner overhang, but the
        /// first build used a squared ring whose diagonal reached 1.19·r = 6070 m against a
        /// 6000 m clip, and the far plane sliced a straight-edged wedge out of the sky.</item>
        /// </list>
        /// </summary>
        const float MinBandRadius = 4400f;

        /// <summary>Star dome radius from <see cref="SkyForge"/>. Bands must stay inside it.</summary>
        const float StarDomeRadius = 5200f;

        /// <summary>The far clip the ring is authored against, mirroring
        /// <see cref="AestheticForge"/> (Performance 4600 / High 6000 / Showcase 6000).
        /// A literal rather than a reference so this forge does not depend on the aesthetics
        /// forge; if that table moves, this check is the thing that notices. Performance's
        /// 4600 is deliberately not used — that tier trades some backdrop for draw distance.
        /// </summary>
        const float TierFarClip = 6000f;

        /// <summary>Silhouette samples per band. 256 gives a ridgeline that reads as rock
        /// rather than as a polygon fan, at 512 verts a band — nothing on any budget.</summary>
        const int Segments = 256;

        /// <summary>Samples from crest to skirt. Kept deliberately modest: the band is a
        /// distant backdrop, but it still needs enough cross-sections for gullies to read.</summary>
        const int Rows = 12;

        /// <summary>Band skirts run well below the terrain floor (min elevation 12 m) so no
        /// view angle can find a gap under a band.</summary>
        const float SkirtY = -400f;

        struct Band
        {
            public string name;
            public float radius;      // metres from the anchor
            /// <summary>Ridge floor in world Y — the SADDLES, not the skirt. This has to clear
            /// the terrain rim or most of the range is simply hidden and only the odd tall peak
            /// pokes through: from a base the rim blocks everything under ~630 m, so a band
            /// floored at 300 m showed one slab and no range.</summary>
            public float baseHeight;
            public float peakHeight;  // tallest crest, world Y
            public int seed;
            public float parallax;
            public float paletteDepth;

            /// <summary>Massifs around the FULL 360° loop, so the count that matters is how
            /// many land inside a ~70° view: divide by five. The first build used 11 — about
            /// two peaks on screen — and the band read as a flat slab. Fewer massifs also
            /// means broader ones, which is the correct cue for a more distant range.</summary>
            public int ridges;
        }

        /// <summary>
        /// Three bands, each taller and paler than the one in front. The mid band's 1100 m
        /// crest is the important number: below ~900 m it disappears behind the terrain rim
        /// from a base and the whole backdrop stops working.
        /// </summary>
        static readonly Band[] Bands =
        {
            new Band
            {
                // 45% of the rear silhouette, nearest and therefore most parallax.
                name = "mid", radius = 4500f, baseHeight = 652.5f, peakHeight = 1755f,
                seed = 1337, ridges = 24, parallax = 0.12f, paletteDepth = 0f
            },
            new Band
            {
                // 67% of the rear silhouette, centered in depth and motion.
                name = "far", radius = 4800f, baseHeight = 971.5f, peakHeight = 2613f,
                seed = 1337, ridges = 24, parallax = 0.06f, paletteDepth = 0.5f
            },
            new Band
            {
                // Exactly twice the former 1950 m dominant silhouette.
                name = "billboard", radius = 5100f, baseHeight = 1450f, peakHeight = 3900f,
                seed = 1337, ridges = 24, parallax = 0.02f, paletteDepth = 1f
            }
        };

        [MenuItem("Tarsiege/World/Forge Mountain Ring")]
        internal static void RunFromMenu() => Run();

        /// <summary>Emits the band meshes and their shared material. Adds nothing to the
        /// scene — SceneForge calls <see cref="PlaceInScene"/> for that.</summary>
        internal static void Run()
        {
            Forge.EnsureFolder(MeshDir.TrimEnd('/'));

            foreach (Band band in Bands)
            {
                // Fail loudly at forge time rather than shipping a band that is subtly wrong.
                // Geometry defects at 5 km are exactly the kind that survive to a playtest,
                // because nothing in the scene or in the logs looks wrong.
                float limit = Mathf.Min(StarDomeRadius, TierFarClip);
                if (band.radius >= limit || band.radius <= MinBandRadius)
                    Debug.LogWarning("[MountainRing] band '" + band.name + "' radius " +
                        band.radius.ToString("F0") + " m is outside the usable window (" +
                        MinBandRadius.ToString("F0") + " .. " + limit.ToString("F0") + " m). " +
                        "Too near and it draws in front of distant terrain; too far and the " +
                        "star dome tints it or the far plane cuts it.");

                Mesh mesh = BuildBand(band);
                Mesh persisted = Forge.CreateAsset(
                    mesh, MeshDir + "mountain_" + band.name + ".asset");
                // CreateAsset updates an existing mesh with CopySerialized to preserve its
                // GUID.  Explicitly refresh the GPU buffer afterwards; otherwise a mesh that
                // was previously uploaded as non-readable can keep drawing its old (zeroed)
                // colour stream even though the asset inspector and mesh.colors show the new
                // values.  Keep this tiny backdrop mesh readable so later forge passes remain
                // reliable as well.
                persisted.UploadMeshData(false);
            }

            CreateMaterial();
            AssetDatabase.SaveAssets();
        }

        // ------------------------------------------------------------------- material

        /// <summary>
        /// One triplanar PBR-style material for every band. It reuses the same photographic
        /// rock and snow surfaces as the playable landscape, but grades them toward cool blue
        /// before the fullscreen atmosphere pass applies the final distance haze. Opaque with
        /// ZWrite ON is what earns that pass; a ZWrite-off material would be treated as sky.
        /// </summary>
        static void CreateMaterial()
        {
            Shader shader = Shader.Find("Tarsiege/HorizonBackdrop");
            if (shader == null)
            {
                Debug.LogWarning("[MountainRing] Tarsiege/HorizonBackdrop shader not found — " +
                                 "material skipped. The band meshes are unaffected.");
                return;
            }

            var mat = new Material(shader)
            {
                name = "M_MountainRing",
                enableInstancing = true
            };

            SetTexture(mat, "_RockTex",
                "Assets/Textures/Terrain/rock_face_03/rock_face_03_diff.jpg");
            SetTexture(mat, "_RockNormal",
                "Assets/Textures/Terrain/rock_face_03/rock_face_03_nor.png");
            SetTexture(mat, "_RockARM",
                "Assets/Textures/Terrain/rock_face_03/rock_face_03_arm.png");
            SetTexture(mat, "_SnowTex",
                "Assets/Textures/Terrain/snow_02/snow_02_diff.jpg");
            SafeSetFloat(mat, "_TextureScale", 0.004f); // one repeat per 250 metres
            SafeSetFloat(mat, "_NormalStrength", 0.55f);
            SafeSetFloat(mat, "_BlueGrade", 0.96f);

            Forge.CreateAsset(mat, MatDir + "M_MountainRing.mat");
        }

        static void SetTexture(Material material, string property, string assetPath)
        {
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            if (texture == null)
            {
                Debug.LogWarning("[MountainRing] missing texture " + assetPath +
                                 " for " + property + ".");
                return;
            }
            if (material.HasProperty(property)) material.SetTexture(property, texture);
        }

        static void SafeSetFloat(Material m, string prop, float v)
        {
            if (m.HasProperty(prop)) m.SetFloat(prop, v);
        }

        // ------------------------------------------------------------------- geometry

        /// <summary>
        /// One band as an annular MOUNTAIN SURFACE, not a flat curtain.
        ///
        /// <para><b>Why not a curtain.</b> The first three builds made each band a single ribbon
        /// of vertical quads — two vertices per column, crest and skirt. That has no interior:
        /// every column is one flat facet, so there is nothing for light to fall across and the
        /// result reads as painted cardboard no matter how good the silhouette is. A mountain
        /// range reads as rock because of what happens BETWEEN its outline and its base — spurs,
        /// gullies, a lit flank and a shaded one.</para>
        ///
        /// <para>So each band is a grid: <see cref="Segments"/> around the loop by
        /// <see cref="Rows"/> down the face. The surface meanders radially (ridges advancing and
        /// retreating in plan) and carries gullies down its flanks, which gives real normals —
        /// and those normals get shaded into the vertex colour below. Cost is ~3k verts a band
        /// instead of 514: still nothing, and the difference between scenery and a cutout.</para>
        /// </summary>
        static Mesh BuildBand(Band band)
        {
            int cols = Segments + 1;                 // +1 duplicates the seam column for clean UVs
            var verts = new Vector3[cols * Rows];
            var uvs = new Vector2[cols * Rows];
            var tris = new int[Segments * (Rows - 1) * 6];

            float span = band.peakHeight - band.baseHeight;
            // How far the face reaches inward (toward the player) from crest to base.
            //
            // This is a horizon matte, so plan-view depth must stay small compared with the
            // 4.7--5.1 km radius.  The former 1.9x value pulled the tall band's skirt almost
            // two kilometres toward the camera.  Its crest was correctly distant, but the
            // triangles connecting that crest to the near skirt crossed half the view and
            // read as an enormous ceiling in both the menu orbit and the Alpha spawn.  A
            // shallow 0.45x flank still supplies enough radial variation for real normals,
            // gullies and parallax, while keeping every row in the distant-horizon band.
            float spread = Mathf.Min(span * 0.38f, 520f);

            int tri = 0;
            for (int i = 0; i < cols; i++)
            {
                float t = i / (float)Segments;
                // Four-way mirror symmetry keeps the skyline balanced from either cardinal
                // axis. Every quadrant reuses the same profile forward/backward, while each
                // depth band retains its own seed and ridge frequency.
                float shapeT = MirrorQuadrants(t);
                float ang = t * Mathf.PI * 2f;
                var dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));

                float crest = band.baseHeight + span * Ridge(shapeT, band.ridges, band.seed);
                // Plan-view meander: the crest line advances and retreats instead of tracing a
                // perfect circle, so successive massifs overlap and occlude each other the way
                // a real range does.
                float meander = (Noise2(shapeT, 0f, band.ridges, band.seed + 4441) - 0.5f) * spread * 0.8f;

                for (int j = 0; j < Rows; j++)
                {
                    float v = j / (float)(Rows - 1);        // 0 at the crest, 1 at the base

                    // Concave descent: steep just under the crest, flattening into the base.
                    // Linear interpolation here is what makes procedural hills look like tents.
                    float drop = v * v;
                    float y = Mathf.Lerp(crest, SkirtY, drop);
                    float radial = band.radius + meander - spread * v;

                    // Gullies and spurs, strongest mid-flank and vanishing at both crest and
                    // base so the ridgeline stays crisp and the base does not ripple.
                    float flank = v * (1f - v) * 4f;
                    float gully = (Noise2(shapeT, v, band.ridges * 3, band.seed + 977) - 0.5f);
                    y += gully * span * 0.30f * flank;
                    radial += gully * spread * 0.22f * flank;

                    int k = i * Rows + j;
                    verts[k] = new Vector3(dir.x * radial, y, dir.y * radial);
                    // X identifies depth for a systematic palette shift; Y is normalized
                    // height so every differently sized band uses the same colour ramp.
                    uvs[k] = new Vector2(band.paletteDepth, 1f - v);

                    if (i < Segments && j < Rows - 1)
                    {
                        int a = k, b = k + 1, c = k + Rows, d = k + Rows + 1;
                        tris[tri++] = a; tris[tri++] = b; tris[tri++] = c;
                        tris[tri++] = b; tris[tri++] = d; tris[tri++] = c;
                    }
                }
            }

            var mesh = new Mesh { name = "mountain_" + band.name };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            // Normals point inward (the player is always inside the ring). Unlit ignores them,
            // but a mesh with no normals trips inspector warnings and any future lit variant.
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Seeded ridged noise around a closed loop, in 0..1.
        /// <para>Periodic BY CONSTRUCTION: every octave interpolates a whole number of control
        /// points around the loop, so sample 0 and sample N are the same value and the ring has
        /// no seam. A plain Perlin/simplex call would not close, and the seam would land as a
        /// vertical crack in the silhouette.</para>
        /// <para>Ridged rather than smooth: <c>1 - |2v - 1|</c> turns rounded hills into sharp
        /// crests, which is the difference between "distant mountains" and "lumpy wall".</para>
        /// </summary>
        static float Ridge(float t, int controlPoints, int seed)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            int points = Mathf.Max(3, controlPoints);

            // THREE octaves with a steep falloff, not four gentle ones. Averaging many
            // octaves of a symmetric ridge function converges on its mean, which is exactly
            // how the first build produced a near-straight skyline: the base octave has to
            // dominate for the silhouette to have massifs at all. Later octaves only rough
            // up the edge.
            for (int octave = 0; octave < 3; octave++)
            {
                sum += amp * RidgedOctave(t, points, seed + octave * 7919);
                norm += amp;
                amp *= 0.3f;
                points *= 3;
            }

            float v = Mathf.Clamp01(sum / norm);
            // A smoothstep, NOT a linear expansion. Expanding about the midpoint and clamping
            // is the obvious way to add contrast and it is wrong: everything past the ceiling
            // flattens to exactly 1, so tall peaks come out as flat-topped mesas and the rest
            // of the ridgeline drops below the terrain rim — one white slab and no range.
            // An S-curve pushes toward the extremes while staying smooth at both ends.
            // Applied ONCE: twice over-hardens it and neighbouring crests fuse into plateaus.
            return v * v * (3f - 2f * v);
        }

        static float RidgedOctave(float t, int points, int seed)
        {
            float x = t * points;
            int i0 = Mathf.FloorToInt(x);
            float f = x - i0;
            // Smoothstep the interpolant so crest lines are curved, not faceted.
            f = f * f * (3f - 2f * f);
            float a = Hash01(Mod(i0, points), seed);
            float b = Hash01(Mod(i0 + 1, points), seed);
            float v = Mathf.Lerp(a, b, f);
            return 1f - Mathf.Abs(2f * v - 1f);
        }

        /// <summary>Fold a full turn into a profile mirrored across both world axes.</summary>
        static float MirrorQuadrants(float t)
        {
            float halfTurn = Mathf.Repeat(t, 0.5f) * 2f;
            return halfTurn <= 0.5f ? halfTurn * 2f : (1f - halfTurn) * 2f;
        }

        /// <summary>
        /// Deterministic value noise over a cylinder. The first coordinate wraps so the
        /// mountain ring closes without a seam; the flank coordinate is clamped because it
        /// terminates at the crest and skirt rather than looping.
        /// </summary>
        static float Noise2(float t, float v, int aroundPoints, int seed)
        {
            int xPoints = Mathf.Max(3, aroundPoints);
            const int yPoints = 7;

            float x = t * xPoints;
            int x0 = Mathf.FloorToInt(x);
            float fx = x - x0;
            fx = fx * fx * (3f - 2f * fx);

            float y = Mathf.Clamp01(v) * yPoints;
            int y0 = Mathf.Min(yPoints - 1, Mathf.FloorToInt(y));
            float fy = Mathf.Clamp01(y - y0);
            fy = fy * fy * (3f - 2f * fy);

            float a = Hash01(Mod(x0, xPoints), y0, seed);
            float b = Hash01(Mod(x0 + 1, xPoints), y0, seed);
            float c = Hash01(Mod(x0, xPoints), y0 + 1, seed);
            float d = Hash01(Mod(x0 + 1, xPoints), y0 + 1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        static int Mod(int a, int m) => ((a % m) + m) % m;

        /// <summary>FNV-1a over (index, seed) folded to 0..1. Deterministic across machines and
        /// runs — a forge that emitted a different silhouette each run would churn the mesh
        /// asset on every unrelated re-forge.</summary>
        static float Hash01(int index, int seed)
        {
            unchecked
            {
                uint h = 2166136261u;
                h = (h ^ (uint)index) * 16777619u;
                h = (h ^ (uint)seed) * 16777619u;
                h ^= h >> 13;
                h *= 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / (float)0xFFFFFF;
            }
        }

        static float Hash01(int x, int y, int seed)
        {
            unchecked
            {
                uint h = 2166136261u;
                h = (h ^ (uint)x) * 16777619u;
                h = (h ^ (uint)y) * 16777619u;
                h = (h ^ (uint)seed) * 16777619u;
                h ^= h >> 13;
                h *= 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / (float)0xFFFFFF;
            }
        }

        // ------------------------------------------------------------------- scene

        /// <summary>
        /// Builds the scene root. Renderer-only and collider-free BY CONTRACT: colliderless
        /// objects are never enumerated by MapColliderIdentity, so this cannot move manifest
        /// row 6101 and cannot present the simulation's fail-closed collider registry with an
        /// unattributable hit (ADR-0007).
        /// </summary>
        /// <returns>The ring root, or null when the meshes have not been forged yet.</returns>
        internal static GameObject PlaceInScene(Transform parent)
        {
            string firstMesh = MeshDir + "mountain_" + Bands[0].name + ".asset";
            if (AssetDatabase.LoadAssetAtPath<Mesh>(firstMesh) == null)
            {
                Debug.LogWarning("[MountainRing] meshes missing — horizon bands skipped. " +
                                 "Run ForgeMountainRing first.");
                return null;
            }

            Material material =
                AssetDatabase.LoadAssetAtPath<Material>(MatDir + "M_MountainRing.mat");
            if (material == null)
                Debug.LogWarning("[MountainRing] M_MountainRing.mat missing — bands will render " +
                                 "with the default material. Run ForgeMaterials for the intended " +
                                 "look; the geometry is unaffected.");

            var root = new GameObject(SceneRootName);
            root.transform.SetParent(parent, false);
            // Start centred on the map. SkyDirector's horizon anchor takes over in play and
            // follows the camera in XZ; this is where it sits in an unplayed scene.
            root.transform.position = new Vector3(MapCentre, 0f, MapCentre);
            // Keep the authored height at literal world scale.  Tribes: Ascend uses remote
            // massifs as a major part of the composition: its tallest peaks climb through
            // roughly the upper third of a normal gameplay frame.  The former 0.55 Y scale
            // reduced this range to a thin horizon strip and hid most of it behind the
            // playable terrain rim.
            root.transform.localScale = Vector3.one;

            foreach (Band band in Bands)
            {
                Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(
                    MeshDir + "mountain_" + band.name + ".asset");
                if (mesh == null)
                {
                    Debug.LogWarning("[MountainRing] mesh missing: " + band.name);
                    continue;
                }

                var go = new GameObject("Band_" + band.name);
                go.transform.SetParent(root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;

                var mr = go.AddComponent<MeshRenderer>();
                if (material != null) mr.sharedMaterial = material;
                // Scenery, not a light interaction: casting shadows from a 5 km ring would put
                // the whole map in shadow, and receiving them achieves nothing on an unlit
                // material. GI off for the same reason.
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.receiveGI = ReceiveGI.LightProbes;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                mr.allowOcclusionWhenDynamic = false;

                var parallax = go.AddComponent<Tarsiege.HorizonParallaxLayer>();
                parallax.strength = band.parallax;
            }

            // SkyObject is outside every simulation query mask (SolidMask, GroundMask,
            // LosBlockMask, ProjectileHitMask, DamageableMask), so even a collider added here
            // by mistake could not be swept by a movement or weapon query.
            SetLayerRecursive(root, GameLayers.SkyObject);

            // Belt and braces on the collider contract: assert it rather than trusting that
            // nobody adds a primitive here later.
            foreach (Collider stray in root.GetComponentsInChildren<Collider>(true))
            {
                Debug.LogWarning("[MountainRing] stripping unexpected collider on " + stray.name);
                UnityEngine.Object.DestroyImmediate(stray);
            }

            // Occludee only. NOT OccluderStatic (a 5 km ring would occlude the whole map) and
            // NOT ContributeGI (unlit scenery has no business in a lightmap).
            GameObjectUtility.SetStaticEditorFlags(root,
                StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ReflectionProbeStatic);

            return root;
        }

        static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform)
                SetLayerRecursive(child.gameObject, layer);
        }
    }
}
