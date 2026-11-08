using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Feel-test gauntlet for SKI GLUE, in the same disposable spirit as
    /// <see cref="GunGauntletForge"/>: six interior-ski pieces the owner can actually
    /// ride, placed as INACTIVE scene children so <see cref="ColliderIdentityForge"/>
    /// can stamp them. <see cref="SkiGlueGauntletDirector"/> activates them at runtime
    /// behind a marker file; nothing touches them otherwise.
    ///
    /// <para><b>Every piece is a CLOSED SOLID SHELL, emitted TWICE with opposite
    /// winding.</b> That is the one non-obvious decision in this file and it is worth
    /// stating plainly. Unity physics queries do not hit the back faces of a
    /// non-convex MeshCollider (<c>Physics.queriesHitBackfaces</c> is off, and it is a
    /// project-wide setting nobody should flip for a test rig). A tube lofted the
    /// intuitive way has its triangles facing OUT, so a player riding the inside casts
    /// against a surface the physics engine cannot see and glue never engages — a
    /// failure that looks exactly like a broken motor. Emitting both windings makes the
    /// question moot at the cost of triangles nobody is counting on a disposable prop,
    /// and it renders correctly from both sides into the bargain.</para>
    ///
    /// <para><b>Fillet radii are ≥ 7 m by rule, not by taste.</b> Ski glue keeps
    /// CharacterController.Move, so the capsule stays UPRIGHT: it never tips into the
    /// surface it is stuck to, and the snap works off the capsule support function
    /// instead. Tighter curvature than roughly 7 m makes the upright capsule's corner
    /// fight the surface. Every radius here is 8 m or more, and the base generator
    /// inherits the same rule.</para>
    ///
    /// <para>Meshes: Assets/ThirdParty/SkiGlueGauntlet/ (gitignored) — recipe committed,
    /// geometry reproducible. Scene placement: <see cref="PlaceInScene"/> is called from
    /// <see cref="SceneForge.Run"/>, and the pieces sit inactive until the director
    /// activates them.</para>
    /// </summary>
    internal static class SkiGlueGauntletForge
    {
        const string Root = "Assets/ThirdParty/SkiGlueGauntlet";
        const string MeshDir = Root + "/Meshes/";
        const string MaterialPath = "Assets/Materials/M_Floor.mat";

        /// <summary>The name SceneForge gives the placed gauntlet root; scene-inventory
        /// row <c>ski_glue_gauntlet</c> matches it.</summary>
        internal const string SceneRootName = "SkiGlueGauntlet";

        /// <summary>
        /// Interior radius shared by the pipe family. 10 m: comfortably over the
        /// upright-capsule floor of ~7 m, and tight enough that a 30 m/s rider feels the
        /// curve rather than a flat wall with a rounded corner.
        /// </summary>
        const float PipeRadius = 10f;
        const float ShellThickness = 1.5f;
        const int ArcSegments = 16;

        /// <summary>
        /// Local X origin of each piece. The director publishes these as WORLD anchors
        /// so the PlayBridge feel script can teleport straight to a piece instead of
        /// skiing across the whole course to reach the sixth one.
        /// </summary>
        internal static readonly (string name, float x)[] PieceOrigins =
        {
            ("quarterpipe", 0f),
            ("halfpipe", 60f),
            ("tube", 120f),
            ("wallrun", 190f),
            ("loop", 250f),
            ("dome", 320f),
        };

        [MenuItem("Let Gravity Wait/Movement/Forge Drift Surface Gauntlet")]
        internal static void RunFromMenu() => Run();

        internal static void Run()
        {
            Forge.EnsureFolder(MeshDir.TrimEnd('/'));

            foreach ((string name, float x) piece in PieceOrigins)
                BuildPiece(piece.name);

            AssetDatabase.SaveAssets();
            Forge.Ok(MeshDir + " (" + PieceOrigins.Length + " piece meshes, layer " +
                     GameLayers.InteriorSkiable + ")");
        }

        /// <summary>
        /// Place the gauntlet as INACTIVE scene children under <paramref name="parent"/>.
        /// Called from <see cref="SceneForge.Run"/> during the scene build, so
        /// <see cref="ColliderIdentityForge"/> (which runs later in the chain) can stamp
        /// the colliders with permanent ids. The pieces start inactive and are activated
        /// at runtime by <see cref="SkiGlueGauntletDirector"/>.
        ///
        /// <para>Degrades gracefully if the meshes have not been built yet (fresh clone
        /// before ForgeSkiGlueGauntlet) — logs a warning and returns null.</para>
        /// </summary>
        /// <returns>The gauntlet root GameObject, or null if meshes are absent.</returns>
        internal static GameObject PlaceInScene(Transform parent)
        {
            // Check that the meshes exist — they are gitignored and require
            // ForgeSkiGlueGauntlet to have been run first.
            string firstMeshPath = MeshDir + "skiglue_" + PieceOrigins[0].name + ".asset";
            if (AssetDatabase.LoadAssetAtPath<Mesh>(firstMeshPath) == null)
            {
                Debug.LogWarning("[SkiGlueGauntlet] meshes missing — gauntlet skipped. " +
                                 "Run ForgeSkiGlueGauntlet first (its output is gitignored).");
                return null;
            }

            Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
                Debug.LogWarning("[SkiGlueGauntlet] " + MaterialPath + " missing — pieces " +
                                 "will render with the default material. Run ForgeMaterials " +
                                 "for the intended look; the geometry is unaffected.");

            var root = new GameObject(SceneRootName);
            root.transform.SetParent(parent, false);

            var anchors = new GameObject("Anchors");
            anchors.transform.SetParent(root.transform, false);

            foreach ((string name, float x) piece in PieceOrigins)
            {
                string meshPath = MeshDir + "skiglue_" + piece.name + ".asset";
                Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                if (mesh == null)
                {
                    Debug.LogWarning("[SkiGlueGauntlet] mesh missing: " + meshPath);
                    continue;
                }

                var go = new GameObject("Piece_" + piece.name);
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = new Vector3(piece.x, 0f, 0f);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                if (material != null) mr.sharedMaterial = material;
                var mc = go.AddComponent<MeshCollider>();
                mc.sharedMesh = mesh;
                mc.convex = false;

                var anchor = new GameObject("Start_" + piece.name);
                anchor.transform.SetParent(anchors.transform, false);
                anchor.transform.localPosition = new Vector3(piece.x, 2f, -18f);
            }

            SetLayerRecursive(root, GameLayers.InteriorSkiable);
            // Anchors are markers, not geometry: keeping them off the ski layer stops
            // a glue cast from ever resolving one.
            SetLayerRecursive(anchors, 0);

            // INACTIVE: the gauntlet must not interfere with normal gameplay. The
            // director activates it at runtime behind the marker file gate.
            root.SetActive(false);

            return root;
        }

        // ------------------------------------------------------------------- pieces

        static Mesh BuildPiece(string name)
        {
            var b = new MeshBuilder();
            switch (name)
            {
                case "quarterpipe":
                    // Flat run-up into a single 90° wall transition: the simplest thing
                    // that answers "does the floor hand me to the wall cleanly?"
                    Apron(b, 40f);
                    ArcRun(b, 0f, 90f, 40f, 0f);
                    break;

                case "halfpipe":
                    // 60 m trough. The pump/carve piece — ride one wall, cross, ride the
                    // other, and see whether the frame rotation costs speed.
                    Apron(b, 20f);
                    ArcRun(b, -90f, 180f, 60f, 0f);
                    break;

                case "tube":
                    // Straight tube into a curved one. The curve is where the look-ahead
                    // earns its keep: a tube that turns is a normal that rotates about an
                    // axis the rider is not travelling along.
                    Apron(b, 20f);
                    ArcRun(b, -175f, 350f, 40f, 0f);
                    CurvedTube(b, 40f);
                    break;

                case "wallrun":
                    // Plain vertical face plus its approach floor: no curvature at all, so
                    // it isolates "does glue hold a flat 90° wall at speed".
                    Apron(b, 60f);
                    // Face at x = -0.5, half a metre off the course centreline: a rider
                    // skiing straight down the apron is already inside the capsule's
                    // resting gap when the wall arrives, which is the engage case this
                    // piece exists to isolate.
                    b.ChamferBox(
                        Matrix4x4.TRS(new Vector3(-1.5f, 12f, 20f),
                            Quaternion.identity, Vector3.one),
                        new Vector3(2f, 24f, 60f), 0.6f);
                    break;

                case "loop":
                    // Wall lip up and over into a ceiling — the moment the player is
                    // upside down, which is the whole reason glue exists.
                    Apron(b, 20f);
                    ArcRun(b, 0f, 180f, 40f, 0f);
                    break;

                case "dome":
                    Apron(b, 20f);
                    DomeShell(b, 15f);
                    break;

                default:
                    throw new InvalidOperationException(
                        "[SkiGlueGauntlet] unknown piece " + name);
            }

            // 45°: smooth around the curves, hard where a panel genuinely meets a wall.
            Mesh mesh = b.Build("skiglue_" + name, 45f);
            return Forge.CreateAsset(mesh, MeshDir + "skiglue_" + name + ".asset");
        }

        /// <summary>
        /// The flat approach every piece needs. Glue is a MOMENTUM move — it refuses to
        /// engage under glueMinSpeed — so a piece with no run-up is a piece the owner can
        /// never test.
        /// </summary>
        static void Apron(MeshBuilder b, float length)
        {
            // Spans z ∈ [-length, 0] with its top at y = 0, so it meets the trough floor
            // of every arc piece with no seam — a gap here reads as glue "failing" when
            // what actually happened is the player fell through a hole in the test rig.
            b.Box(
                Matrix4x4.TRS(new Vector3(0f, -0.75f, -length * 0.5f),
                    Quaternion.identity, Vector3.one),
                new Vector3(24f, 1.5f, length));
        }

        /// <summary>
        /// A constant-section arc shell run along +Z: the quarter-pipe, the half-pipe,
        /// the tube and the loop are all this function with a different sweep.
        /// </summary>
        static void ArcRun(MeshBuilder b, float startDeg, float sweepDeg,
                           float length, float z0)
        {
            var spine = new[]
            {
                new Vector3(0f, 0f, z0),
                new Vector3(0f, 0f, z0 + length * 0.5f),
                new Vector3(0f, 0f, z0 + length),
            };
            Vector2[] profile = ArcShellProfile(startDeg, sweepDeg);
            LoftBothWindings(b, spine, profile);
        }

        /// <summary>A tube that turns — a Bezier spine with the same shell section.</summary>
        static void CurvedTube(MeshBuilder b, float z0)
        {
            Vector3[] spine = MeshBuilder.Bezier(
                new Vector3(0f, 0f, z0),
                new Vector3(0f, 0f, z0 + 25f),
                new Vector3(18f, 0f, z0 + 45f),
                new Vector3(40f, 0f, z0 + 55f),
                14);
            LoftBothWindings(b, spine, ArcShellProfile(-175f, 350f));
        }

        /// <summary>
        /// Closed cross-section of a shell arc, in the loft frame's (right, up) plane.
        /// Angles are measured from straight DOWN, so 0° is the bottom of a trough, ±90°
        /// its two lips and 180° the top of a tube. The loop is the OUTER arc out and the
        /// INNER arc back, which closes the section into a solid the rider stands inside.
        /// </summary>
        static Vector2[] ArcShellProfile(float startDeg, float sweepDeg)
        {
            var centre = new Vector2(0f, PipeRadius);
            var pts = new List<Vector2>((ArcSegments + 1) * 2);
            for (int i = 0; i <= ArcSegments; i++)
                pts.Add(centre + ArcDir(startDeg + sweepDeg * i / ArcSegments) *
                        (PipeRadius + ShellThickness));
            for (int i = ArcSegments; i >= 0; i--)
                pts.Add(centre + ArcDir(startDeg + sweepDeg * i / ArcSegments) * PipeRadius);
            return pts.ToArray();
        }

        static Vector2 ArcDir(float degrees)
        {
            float r = degrees * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(r), -Mathf.Cos(r));
        }

        /// <summary>
        /// Hemispherical shell around local Y, ridable on the inside. Stopped a degree
        /// short of the pole: a band whose two rings both sit at radius zero revolves
        /// into nothing but degenerate triangles.
        /// </summary>
        static void DomeShell(MeshBuilder b, float radius)
        {
            const int bands = 12;
            var profile = new List<Vector2>((bands + 1) * 2 + 1);
            for (int i = 0; i <= bands; i++)
            {
                float a = i * 89f / bands * Mathf.Deg2Rad;
                profile.Add(new Vector2(
                    Mathf.Cos(a) * (radius + ShellThickness),
                    Mathf.Sin(a) * (radius + ShellThickness)));
            }
            for (int i = bands; i >= 0; i--)
            {
                float a = i * 89f / bands * Mathf.Deg2Rad;
                profile.Add(new Vector2(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius));
            }
            profile.Add(profile[0]); // close the section

            // Centred so the inner rim lands at z ≈ 1: the equator of a hemisphere is
            // vertical, so the rider meets it as a wall and is carried up and over.
            var m = Matrix4x4.TRS(new Vector3(0f, 0f, 16f), Quaternion.identity, Vector3.one);
            Vector2[] forward = profile.ToArray();
            b.ArcLathe(m, forward, 28, 0f, 360f);
            profile.Reverse();
            b.ArcLathe(m, profile.ToArray(), 28, 0f, 360f);
        }

        /// <summary>
        /// Emit the same loft twice, the second time with the section reversed. See the
        /// class comment: this is what makes an interior surface visible to physics
        /// queries coming from inside it, and it removes a whole class of "glue is
        /// broken" reports that are really "the triangles face the wrong way".
        /// </summary>
        static void LoftBothWindings(MeshBuilder b, Vector3[] spine, Vector2[] profile)
        {
            b.Loft(spine, profile);
            var reversed = new Vector2[profile.Length];
            for (int i = 0; i < profile.Length; i++)
                reversed[i] = profile[profile.Length - 1 - i];
            b.Loft(spine, reversed);
        }

        static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform)
                SetLayerRecursive(child.gameObject, layer);
        }
    }
}
