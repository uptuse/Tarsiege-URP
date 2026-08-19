using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>The eight ski-route shapes BaseComplexForge composes a course from.</summary>
    internal enum RoutePrimitive
    {
        /// <summary>Closed C-section pipe you ride the inside of (a slit lets light in).</summary>
        Tube,
        /// <summary>U trough: floor transitions into two walls.</summary>
        HalfPipe,
        /// <summary>One wall transition — floor to vertical, the classic wall ride.</summary>
        QuarterPipe,
        /// <summary>Banked helical ramp: level changes without stairs.</summary>
        HelixRamp,
        /// <summary>Surface of revolution — a skate bowl (flat pan + rim fillet).</summary>
        Bowl,
        /// <summary>Kicker lip + air gap + landing table (two ribbons, one piece).</summary>
        LaunchGap,
        /// <summary>Sinusoidal pump corridor tuned to the ski gain band.</summary>
        RollerSpine,
        /// <summary>Full 360-degree vertical loop — the ski-glue showcase.</summary>
        WallLoop,
    }

    /// <summary>
    /// Ski-route primitive library. Every piece is authored as a spine plus a 2D
    /// cross-section and emitted TWICE from the SAME spline samples: a render mesh
    /// (24-32 profile segments) and a decimated collision mesh (8-12 requested).
    /// The two can never disagree about where the surface is, because only the
    /// PROFILE is decimated — the station list is shared verbatim.
    ///
    /// That is the direct application of CliffRibbonForge's two hard-won laws:
    ///   * Clamp, never skip a sample. Dropping stations on the collision mesh is
    ///     exactly the "5 m crease" failure in ribbon form — the renderer draws a
    ///     curve the physics engine has chorded off.
    ///   * Smoothing may RAISE as well as lower. <see cref="SmoothPolyline"/> is a
    ///     symmetric Laplacian pass, deliberately not min-ed against the input.
    ///
    /// Design rules enforced here (they come from Track B's capsule decision — the
    /// player keeps CharacterController.Move with an upright capsule, so a concave
    /// transition tighter than the capsule support radius cannot be ridden):
    ///   * corridor width 8-44 m (<see cref="MinCorridorWidth"/>/<see cref="MaxCorridorWidth"/>)
    ///   * every concave fillet radius >= 7 m (<see cref="MinFilletRadius"/>) — HARD, throws
    ///   * sampled spine curvature >= 7 m — SOFT, warns (resampling and smoothing
    ///     make this noisy; the seam gate below is the one that must fail closed)
    ///
    /// SEAM-CONTINUITY GATE. After every piece the collision grid is walked and the
    /// angle between adjacent quad normals is measured in BOTH directions
    /// (station-to-station, which is the ride direction, and profile-to-profile,
    /// which is the ride direction on a bowl or when carving up a pipe wall). Any
    /// pair over <see cref="MaxSeamDeviationDeg"/> throws, naming the piece. Only the
    /// RIDE bands of a profile are measured — the shell's own back and edges carry
    /// deliberate 90-degree corners and are not surfaces anybody skis.
    ///
    /// That is also why <see cref="ResolveCollisionSegments"/> is allowed to RAISE the
    /// requested 8-12: a full-revolution section at 10 segments would face
    /// 36-degree facets. The gate, not the target, is authoritative.
    ///
    /// BACK FACES. Physics queries do not hit the back faces of a non-convex
    /// MeshCollider, so a surface you ride the INSIDE of is invisible to a
    /// raycast/spherecast unless a front face points at the rider. Two things handle
    /// that here, belt and braces: (1) every profile is a closed SHELL, so the inner
    /// arc's front faces already point into the cavity — a lofted single-sided ribbon,
    /// the intuitive construction, is the thing that fails; and (2)
    /// <see cref="MakeDoubleSided"/> then appends a reversed copy of every collision
    /// triangle, so a query hits from either side even if a profile is ever authored
    /// the wrong way round. Vertices are shared, so this costs index memory only, and
    /// the RENDER meshes are untouched (a double-sided render mesh would z-fight).
    /// This was diagnosed in the ski-glue gauntlet, where glue simply "did not work"
    /// inside otherwise correct-looking geometry.
    ///
    /// Planted red: <see cref="SelfTestContinuityGate"/> feeds a deliberately kinked
    /// spline (smoothing off, so the kink survives) and returns true only if the gate
    /// throws. Call it from an editor scratch or a future EditMode test before
    /// trusting any green from this file.
    ///
    /// Frame convention mirrors <c>MeshBuilder.Loft</c> exactly (parallel transport
    /// from an initial frame built against world up): profile +x follows the frame
    /// RIGHT axis, profile +y follows the frame UP axis, and the profile polygon is
    /// counter-clockwise in that plane for outward normals. Profiles are authored so
    /// that the origin (0,0) IS THE RIDE SURFACE — material sits on the -up side and
    /// the walls rise toward +up — which means a spine coordinate is a place you can
    /// stand. The one exception is <see cref="RoutePrimitive.Tube"/>, where the spine
    /// is the AXIS and the ride surface is one radius below it.
    /// </summary>
    internal static class SkiRouteBuilder
    {
        // ------------------------------------------------------------------ rules

        /// <summary>Capsule support constraint from Track B. Concave fillets below this cannot be skied.</summary>
        internal const float MinFilletRadius = 7f;
        internal const float MinCorridorWidth = 8f;
        // The Carved Broadside's primary avenues are architecture-scale. Legacy
        // routes retain their authored dimensions; the wider ceiling permits a
        // 16-20 m flat deck plus two independently safe 12 m wall transitions.
        internal const float MaxCorridorWidth = 44f;

        /// <summary>Seam gate: max angle between adjacent collision-mesh quad normals.</summary>
        internal const float MaxSeamDeviationDeg = 25f;

        /// <summary>Station spacing along every resampled spine, metres.</summary>
        internal const float StationSpacing = 1.5f;

        /// <summary>Hard cap so a mis-authored spine cannot allocate a 200k-vertex mesh.</summary>
        const int MaxStations = 600;

        /// <summary>Smooth shading angle for render meshes (smooth along curvature, crisp at profile corners).</summary>
        const float RenderSmoothingAngle = 55f;

        // ------------------------------------------------------------------- spec

        /// <summary>
        /// One authored route piece. Only the fields the chosen primitive reads are
        /// consulted; everything else keeps its default. Building-local coordinates.
        /// </summary>
        internal sealed class RouteSpec
        {
            public string name = "route";
            public RoutePrimitive primitive = RoutePrimitive.HalfPipe;

            /// <summary>Spine control points. Catmull-Rom control polygon by default.</summary>
            public Vector3[] controlPoints;

            /// <summary>
            /// True when <see cref="controlPoints"/> is already a dense polyline
            /// (analytic arcs concatenated by the caller) rather than a control
            /// polygon. It is then smoothed and resampled but not re-interpolated.
            /// </summary>
            public bool controlPointsArePolyline;

            /// <summary>LaunchGap only: the landing ribbon, authored the same way.</summary>
            public Vector3[] landingPoints;

            /// <summary>HelixRamp / WallLoop: optional tangential approach and exit runs.</summary>
            public Vector3[] leadIn;
            public Vector3[] leadOut;

            /// <summary>Corridor width, metres. Trough radius is half of it; for a
            /// QuarterPipe it IS the transition radius.</summary>
            public float width = 14f;

            /// <summary>Extra wall above the trough's own transition, metres.</summary>
            public float wallExtra = 1.5f;

            /// <summary>
            /// HalfPipe only: optional flat ride deck between the two curved wall
            /// transitions. Zero preserves the legacy semicircular trough. A positive
            /// value turns the route into a Broadside-style carved corridor; each wall
            /// fillet radius becomes (width - flatWidth) / 2.
            /// </summary>
            public float flatWidth;

            /// <summary>Shell thickness, metres.</summary>
            public float thickness = 1.5f;

            /// <summary>Constant bank (roll) applied to the profile, degrees.</summary>
            public float bankDegrees;

            /// <summary>Total roll swept from the first station to the last, degrees (corkscrew slit).</summary>
            public float rollDegrees;

            public int renderSegments = 28;
            public int collisionSegments = 10;

            /// <summary>Tube: angular width of the open slit, centred on frame up.</summary>
            public float slitDegrees = 14f;

            /// <summary>QuarterPipe: +1 curls toward frame right, -1 toward frame left.</summary>
            public int side = 1;

            /// <summary>Deck primitives (HelixRamp / RollerSpine / LaunchGap).</summary>
            public float curbHeight = 1.4f;
            public float deckThickness = 1.2f;
            public float curbFillet = 1.0f;

            // --- parametric primitives (HelixRamp, WallLoop)
            public Vector3 center;
            public float radius;
            public float startDeg;
            public float sweepDeg;
            public float rise;

            /// <summary>WallLoop only: plane normal of the loop (default world +Z).</summary>
            public Vector3 loopNormal = Vector3.forward;

            // --- Bowl
            public float bowlRadius = 18f;
            public float bowlDepth = 9f;
            public float bowlFillet = 9f;
            public float bowlLip = 2f;

            // --- RollerSpine
            public float rollerAmplitude = 2.8f;
            public float rollerWavelength = 26f;
            public float rollerRampMetres = 12f;

            /// <summary>Laplacian smoothing passes over the sampled spine (0 disables).</summary>
            public int smoothPasses = 2;

            /// <summary>Cap the lofted ends. Off by default: a cap across a pipe mouth is a wall.</summary>
            public bool capEnds;
        }

        /// <summary>What one route piece produced.</summary>
        internal sealed class RouteMeshes
        {
            public string name;
            public Mesh render;
            public Mesh collision;

            /// <summary>Sampled spine (the ride line for troughs and decks, the axis for a Tube).</summary>
            public Vector3[] spine;

            /// <summary>Worst adjacent-quad-normal angle found on the collision grid, degrees.</summary>
            public float maxSeamDeg;

            /// <summary>Profile segments the seam gate forced the collision mesh up to.</summary>
            public int resolvedCollisionSegments;

            public int renderVertexCount;
            public int collisionVertexCount;
        }

        /// <summary>A profile polygon plus the band range that is actually ridden.</summary>
        struct ProfileData
        {
            public Vector2[] points;
            /// <summary>Inclusive band range; band k spans points[k] -> points[k+1].</summary>
            public int rideFirstBand;
            public int rideLastBand;
        }

        // -------------------------------------------------------------------- api

        /// <summary>
        /// Builds one route piece. Throws <see cref="InvalidOperationException"/>
        /// (naming the piece) on a rule violation or a seam-continuity failure —
        /// a forge must never emit an unrideable surface and report OK.
        /// </summary>
        internal static RouteMeshes Build(RouteSpec spec)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            ValidateRules(spec);

            return spec.primitive == RoutePrimitive.Bowl
                ? BuildBowl(spec)
                : BuildSwept(spec);
        }

        /// <summary>
        /// PLANTED RED for the seam gate. Feeds a spline with a hard 90-degree corner
        /// and smoothing switched off; returns true only when
        /// <see cref="ContinuityGate"/> throws. Green from this file is worth nothing
        /// until this has been observed returning true.
        /// </summary>
        internal static bool SelfTestContinuityGate()
        {
            var kinked = new RouteSpec
            {
                name = "SelfTest_Kink",
                primitive = RoutePrimitive.HalfPipe,
                controlPoints = new[]
                {
                    new Vector3(0f, 0f, 0f),
                    new Vector3(20f, 0f, 0f),
                    new Vector3(20f, 0f, 20f),
                },
                controlPointsArePolyline = true,
                smoothPasses = 0,
                width = 14f,
                wallExtra = 1f,
                thickness = 1.5f,
            };
            try
            {
                RouteMeshes produced = Build(kinked);
                DestroyMeshes(produced);
                Debug.LogError("[SkiRoute] SELF-TEST FAILED: a 90-degree kink passed the " +
                               "seam gate. The gate is not protecting anything.");
                return false;
            }
            catch (InvalidOperationException e)
            {
                bool named = e.Message.Contains("SelfTest_Kink") && e.Message.Contains("seam");
                if (!named)
                {
                    Debug.LogError("[SkiRoute] SELF-TEST FAILED: something threw, but not the " +
                                   "seam gate: " + e.Message);
                    return false;
                }
                Debug.Log("[SkiRoute] self-test OK — planted kink rejected: " + e.Message);
                return true;
            }
        }

        /// <summary>
        /// Appends a reverse-wound copy of every triangle so the collision mesh is
        /// hit from BOTH sides.
        ///
        /// Physics queries ignore the back faces of a non-convex MeshCollider. A rider
        /// inside a tube, a bowl or a ceiling channel is, by definition, on the side a
        /// single-winding surface does not face — the glue probe and the ground probe
        /// return nothing, and glue reads as "completely broken inside the base" even
        /// though the geometry is right there on screen. The ski-glue gauntlet hit
        /// exactly this and fixed it the same way.
        ///
        /// Vertices are SHARED, so the cost is one extra index buffer and no extra
        /// vertex memory, and the maximum index is unchanged (so a 16-bit mesh stays
        /// 16-bit). Applied to collision meshes ONLY: a double-wound render mesh
        /// z-fights with itself.
        /// </summary>
        static Mesh MakeDoubleSided(Mesh mesh)
        {
            int[] tris = mesh.triangles;
            var doubled = new int[tris.Length * 2];
            Array.Copy(tris, doubled, tris.Length);
            for (int i = 0; i < tris.Length; i += 3)
            {
                int o = tris.Length + i;
                doubled[o] = tris[i];
                doubled[o + 1] = tris[i + 2];
                doubled[o + 2] = tris[i + 1];
            }
            mesh.triangles = doubled;
            mesh.RecalculateBounds();
            return mesh;
        }

        static void DestroyMeshes(RouteMeshes produced)
        {
            if (produced == null) return;
            if (produced.render != null) UnityEngine.Object.DestroyImmediate(produced.render);
            if (produced.collision != null) UnityEngine.Object.DestroyImmediate(produced.collision);
        }

        // ------------------------------------------------------------ rule checks

        static void ValidateRules(RouteSpec spec)
        {
            string who = "[SkiRoute] " + spec.name + ": ";

            if (spec.primitive != RoutePrimitive.Bowl &&
                (spec.width < MinCorridorWidth || spec.width > MaxCorridorWidth))
                throw new InvalidOperationException(who + "corridor width " + spec.width +
                    " m is outside the authored band [" + MinCorridorWidth + ", " +
                    MaxCorridorWidth + "] m.");

            switch (spec.primitive)
            {
                case RoutePrimitive.Tube:
                case RoutePrimitive.WallLoop:
                    RequireFillet(who, "trough/pipe radius", spec.width * 0.5f);
                    break;
                case RoutePrimitive.HalfPipe:
                    float halfPipeRadius = spec.flatWidth > 0f
                        ? (spec.width - spec.flatWidth) * .5f
                        : spec.width * .5f;
                    if (spec.flatWidth < 0f || spec.flatWidth >= spec.width)
                        throw new InvalidOperationException(who + "flat width " +
                            spec.flatWidth + " m must be zero or inside the corridor width.");
                    RequireFillet(who, "trough wall radius", halfPipeRadius);
                    break;
                case RoutePrimitive.QuarterPipe:
                    RequireFillet(who, "transition radius", spec.width);
                    break;
                case RoutePrimitive.Bowl:
                    RequireFillet(who, "bowl rim fillet", spec.bowlFillet);
                    if (spec.bowlFillet > spec.bowlRadius)
                        throw new InvalidOperationException(who + "bowl fillet " + spec.bowlFillet +
                            " m exceeds the bowl radius " + spec.bowlRadius + " m.");
                    if (spec.bowlDepth + 0.001f < spec.bowlFillet)
                        throw new InvalidOperationException(who + "bowl depth " + spec.bowlDepth +
                            " m is shallower than its rim fillet " + spec.bowlFillet +
                            " m — the pan would never reach level.");
                    break;
            }

            if (spec.primitive == RoutePrimitive.HelixRamp ||
                spec.primitive == RoutePrimitive.WallLoop)
            {
                RequireFillet(who, "arc radius", spec.radius);
                if (Mathf.Abs(spec.sweepDeg) < 1f)
                    throw new InvalidOperationException(who + "sweep is effectively zero.");
            }

            if (spec.thickness <= 0.05f)
                throw new InvalidOperationException(who + "shell thickness must be positive.");
        }

        static void RequireFillet(string who, string label, float radius)
        {
            if (radius + 0.0005f < MinFilletRadius)
                throw new InvalidOperationException(who + label + " " + radius +
                    " m is below the " + MinFilletRadius + " m capsule minimum — " +
                    "a skier cannot hold this transition.");
        }

        // ----------------------------------------------------------- swept pieces

        static RouteMeshes BuildSwept(RouteSpec spec)
        {
            var render = new MeshBuilder();
            var collision = new MeshBuilder();

            int collisionSegments = ResolveCollisionSegments(spec);
            ProfileData renderProfile = Profile(spec, spec.renderSegments);
            ProfileData collisionProfile = Profile(spec, collisionSegments);

            float worstSeam = 0f;
            Vector3[] firstSpine = null;

            foreach (Vector3[] spine in SubSpines(spec))
            {
                if (firstSpine == null) firstSpine = spine;
                float[] roll = RollArray(spec, spine.Length);

                render.Loft(spine, renderProfile.points, null, null, roll, spec.capEnds);
                collision.Loft(spine, collisionProfile.points, null, null, roll, spec.capEnds);

                Vector3[,] grid = LoftGrid(spine, collisionProfile.points, roll);
                worstSeam = Mathf.Max(worstSeam, ContinuityGate(
                    spec.name, grid, closedProfile: true,
                    collisionProfile.rideFirstBand, collisionProfile.rideLastBand));
                WarnOnTightCurvature(spec.name, spine);
            }

            if (firstSpine == null)
                throw new InvalidOperationException(
                    "[SkiRoute] " + spec.name + ": no spine — controlPoints is empty.");

            Mesh renderMesh = render.Build(spec.name, RenderSmoothingAngle);
            Mesh collisionMesh = MakeDoubleSided(collision.Build(spec.name + "_col"));
            return new RouteMeshes
            {
                name = spec.name,
                render = renderMesh,
                collision = collisionMesh,
                spine = firstSpine,
                maxSeamDeg = worstSeam,
                resolvedCollisionSegments = collisionSegments,
                renderVertexCount = renderMesh.vertexCount,
                collisionVertexCount = collisionMesh.vertexCount,
            };
        }

        /// <summary>
        /// One spine per ribbon in the piece. Everything is single-ribbon except
        /// LaunchGap, which is a kicker and a landing table with real air between —
        /// two ribbons that must stay one asset so the pair cannot drift apart.
        /// </summary>
        static IEnumerable<Vector3[]> SubSpines(RouteSpec spec)
        {
            yield return ResolveSpine(spec, spec.controlPoints);
            if (spec.primitive == RoutePrimitive.LaunchGap &&
                spec.landingPoints != null && spec.landingPoints.Length >= 2)
                yield return ResolveSpine(spec, spec.landingPoints);
        }

        static Vector3[] ResolveSpine(RouteSpec spec, Vector3[] control)
        {
            Vector3[] raw;
            switch (spec.primitive)
            {
                case RoutePrimitive.HelixRamp:
                    raw = Concat(SampleLead(spec.leadIn),
                                 Helix(spec.center, spec.radius, spec.startDeg, spec.sweepDeg,
                                       spec.rise, ArcSamples(spec)),
                                 SampleLead(spec.leadOut));
                    break;
                case RoutePrimitive.WallLoop:
                    raw = Concat(SampleLead(spec.leadIn),
                                 VerticalLoop(spec),
                                 SampleLead(spec.leadOut));
                    break;
                default:
                    raw = SampleControl(spec, control);
                    break;
            }

            if (raw == null || raw.Length < 2)
                throw new InvalidOperationException(
                    "[SkiRoute] " + spec.name + ": spine needs at least two points.");

            raw = Dedupe(raw);
            raw = SmoothPolyline(raw, spec.smoothPasses);
            raw = ResampleByArcLength(spec.name, raw, StationSpacing);

            if (spec.primitive == RoutePrimitive.RollerSpine)
                raw = ApplyRollers(spec, raw);

            return raw;
        }

        static Vector3[] SampleControl(RouteSpec spec, Vector3[] control)
        {
            if (control == null || control.Length == 0) return null;
            if (control.Length < 4 || spec.controlPointsArePolyline)
                return (Vector3[])control.Clone();
            return CatmullRom(control, 8);
        }

        /// <summary>
        /// Lead-in / lead-out runs are ALWAYS control polygons, never dense polylines:
        /// controlPointsArePolyline describes the main spine, and a parametric piece
        /// whose approach is a hand-authored U-turn needs that U-turn interpolated or
        /// its 30-degree corners fail the seam gate they deserve to fail.
        /// </summary>
        static Vector3[] SampleLead(Vector3[] control)
        {
            if (control == null || control.Length == 0) return null;
            if (control.Length < 4) return (Vector3[])control.Clone();
            return CatmullRom(control, 8);
        }

        static int ArcSamples(RouteSpec spec)
        {
            float arc = Mathf.Abs(spec.sweepDeg) * Mathf.Deg2Rad * spec.radius;
            return Mathf.Clamp(Mathf.CeilToInt(arc / StationSpacing) + 1, 8, MaxStations);
        }

        // --------------------------------------------------------------- profiles

        static ProfileData Profile(RouteSpec spec, int segments)
        {
            segments = Mathf.Max(3, segments);
            ProfileData data;
            switch (spec.primitive)
            {
                case RoutePrimitive.Tube:
                    data = TubeProfile(spec, segments);
                    break;
                case RoutePrimitive.HalfPipe:
                case RoutePrimitive.WallLoop:
                    data = TroughProfile(spec, segments);
                    break;
                case RoutePrimitive.QuarterPipe:
                    data = QuarterPipeProfile(spec, segments);
                    break;
                default:
                    data = DeckProfile(spec);
                    break;
            }
            return EnsureCounterClockwise(data);
        }

        /// <summary>
        /// U trough, origin ON the ride surface. The inner arc of radius r is centred
        /// at (0, r) so its lowest point is the origin; the shell hangs t below it and
        /// both walls rise to r + wallExtra. Used by HalfPipe and by WallLoop, where
        /// parallel transport keeps the opening pointed at the loop centre all the way
        /// round — which is exactly what makes a full loop rideable.
        /// </summary>
        static ProfileData TroughProfile(RouteSpec spec, int segments)
        {
            if (spec.flatWidth > 0f)
                return FlatBottomTroughProfile(spec, segments);

            float r = spec.width * 0.5f;
            float t = spec.thickness;
            float h = Mathf.Max(0f, spec.wallExtra);
            int arc = Mathf.Max(2, segments);

            var pts = new List<Vector2>(arc * 2 + 8);
            pts.Add(new Vector2(-(r + t), r + h));                 // 0
            pts.Add(new Vector2(-(r + t), r));                     // 1
            for (int i = 0; i <= arc; i++)                         // 2 .. 2+arc  outer arc
            {
                float a = Mathf.Lerp(-90f, 90f, i / (float)arc) * Mathf.Deg2Rad;
                pts.Add(new Vector2((r + t) * Mathf.Sin(a), r - (r + t) * Mathf.Cos(a)));
            }
            pts.Add(new Vector2(r + t, r + h));                    // 3+arc
            pts.Add(new Vector2(r, r + h));                        // 4+arc
            for (int i = arc; i >= 0; i--)                         // 5+arc .. 5+2arc inner arc
            {
                float a = Mathf.Lerp(-90f, 90f, i / (float)arc) * Mathf.Deg2Rad;
                pts.Add(new Vector2(r * Mathf.Sin(a), r - r * Mathf.Cos(a)));
            }
            pts.Add(new Vector2(-r, r + h));                       // 6+2arc

            // Ride bands: right wall inner face, the whole inner arc, left wall inner face.
            return new ProfileData
            {
                points = pts.ToArray(),
                rideFirstBand = 4 + arc,
                rideLastBand = 5 + 2 * arc,
            };
        }

        /// <summary>
        /// Broad flat deck with quarter-circle transitions into both walls. This is
        /// the architectural corridor profile: it retains glue-continuous curvature
        /// without making every hallway look like a freestanding halfpipe.
        /// </summary>
        static ProfileData FlatBottomTroughProfile(RouteSpec spec, int segments)
        {
            float flat = Mathf.Clamp(spec.flatWidth, .1f, spec.width - .1f);
            float halfFlat = flat * .5f;
            float r = (spec.width - flat) * .5f;
            float halfWidth = halfFlat + r;
            float t = spec.thickness;
            float h = Mathf.Max(0f, spec.wallExtra);
            int arc = Mathf.Max(3, segments / 2);
            var pts = new List<Vector2>(arc * 4 + 12);

            // Outer shell: left wall, left fillet, underside, right fillet, wall.
            pts.Add(new Vector2(-(halfWidth + t), r + h));
            pts.Add(new Vector2(-(halfWidth + t), r));
            for (int i = 1; i <= arc; i++)
            {
                float a = Mathf.Lerp(-90f, 0f, i / (float)arc) * Mathf.Deg2Rad;
                pts.Add(new Vector2(-halfFlat + (r + t) * Mathf.Sin(a),
                    r - (r + t) * Mathf.Cos(a)));
            }
            pts.Add(new Vector2(halfFlat, -t));
            for (int i = 1; i <= arc; i++)
            {
                float a = Mathf.Lerp(0f, 90f, i / (float)arc) * Mathf.Deg2Rad;
                pts.Add(new Vector2(halfFlat + (r + t) * Mathf.Sin(a),
                    r - (r + t) * Mathf.Cos(a)));
            }
            pts.Add(new Vector2(halfWidth + t, r + h));

            // Inner ride surface, returned from right wall to left wall.
            int rideFirst = pts.Count;
            pts.Add(new Vector2(halfWidth, r + h));
            pts.Add(new Vector2(halfWidth, r));
            for (int i = 1; i <= arc; i++)
            {
                float a = Mathf.Lerp(90f, 0f, i / (float)arc) * Mathf.Deg2Rad;
                pts.Add(new Vector2(halfFlat + r * Mathf.Sin(a),
                    r - r * Mathf.Cos(a)));
            }
            pts.Add(new Vector2(-halfFlat, 0f));
            for (int i = 1; i <= arc; i++)
            {
                float a = Mathf.Lerp(0f, -90f, i / (float)arc) * Mathf.Deg2Rad;
                pts.Add(new Vector2(-halfFlat + r * Mathf.Sin(a),
                    r - r * Mathf.Cos(a)));
            }
            pts.Add(new Vector2(-halfWidth, r + h));

            return new ProfileData
            {
                points = pts.ToArray(),
                rideFirstBand = rideFirst,
                rideLastBand = pts.Count - 2,
            };
        }

        /// <summary>
        /// C-section pipe: an annulus with a slit centred on frame up. Origin is the
        /// AXIS (ride surface sits r below it) because that is how a pipe is naturally
        /// authored — a tube spine is a centreline, not a floor. A closed annulus
        /// cannot be one Loft profile, and the slit is not a workaround: it is the
        /// light slot that makes a long tube readable from inside.
        /// </summary>
        static ProfileData TubeProfile(RouteSpec spec, int segments)
        {
            float r = spec.width * 0.5f;
            float t = spec.thickness;
            float slit = Mathf.Clamp(spec.slitDegrees, 2f, 90f);
            float sweep = 360f - slit;
            int arc = Mathf.Max(3, segments);
            float start = 90f + slit * 0.5f;

            var pts = new List<Vector2>(arc * 2 + 4);
            for (int i = 0; i <= arc; i++)                         // 0 .. arc      outer, CCW
            {
                float a = (start + sweep * (i / (float)arc)) * Mathf.Deg2Rad;
                pts.Add(new Vector2((r + t) * Mathf.Cos(a), (r + t) * Mathf.Sin(a)));
            }
            for (int i = arc; i >= 0; i--)                         // arc+1 .. 2arc+1 inner
            {
                float a = (start + sweep * (i / (float)arc)) * Mathf.Deg2Rad;
                pts.Add(new Vector2(r * Mathf.Cos(a), r * Mathf.Sin(a)));
            }

            return new ProfileData
            {
                points = pts.ToArray(),
                rideFirstBand = arc + 1,
                rideLastBand = 2 * arc,
            };
        }

        /// <summary>
        /// One wall transition. Origin is the TOE, where the transition meets the flat
        /// floor, so the spine can be laid along the floor line. The arc of radius R is
        /// centred at (0, R) and curls toward <c>side</c>; above it the wall continues
        /// straight for wallExtra.
        /// </summary>
        static ProfileData QuarterPipeProfile(RouteSpec spec, int segments)
        {
            float radius = spec.width;                             // width IS the radius here
            float t = spec.thickness;
            float h = Mathf.Max(0f, spec.wallExtra);
            float s = spec.side >= 0 ? 1f : -1f;
            int arc = Mathf.Max(2, segments);

            var pts = new List<Vector2>(arc * 2 + 6);
            pts.Add(new Vector2(0f, -t));                          // 0  under the toe
            for (int i = 0; i <= arc; i++)                         // 1 .. 1+arc  outer arc
            {
                float a = Mathf.Lerp(0f, 90f, i / (float)arc) * Mathf.Deg2Rad;
                pts.Add(new Vector2(s * (radius + t) * Mathf.Sin(a),
                                    radius - (radius + t) * Mathf.Cos(a)));
            }
            pts.Add(new Vector2(s * (radius + t), radius + h));    // 2+arc
            pts.Add(new Vector2(s * radius, radius + h));          // 3+arc
            for (int i = arc; i >= 0; i--)                         // 4+arc .. 4+2arc inner arc
            {
                float a = Mathf.Lerp(0f, 90f, i / (float)arc) * Mathf.Deg2Rad;
                pts.Add(new Vector2(s * radius * Mathf.Sin(a),
                                    radius - radius * Mathf.Cos(a)));
            }

            // Ride bands: the straight wall above the transition plus the whole arc.
            return new ProfileData
            {
                points = pts.ToArray(),
                rideFirstBand = 3 + arc,
                rideLastBand = 3 + 2 * arc,
            };
        }

        /// <summary>
        /// Flat deck with chamfered curbs, origin on the ride surface. Deliberately NOT
        /// filleted to 7 m at the curb: a curb is an edge stop you clip, not a
        /// transition you ride into, and the ride surface itself is planar (infinite
        /// radius). Used by HelixRamp, RollerSpine and LaunchGap.
        /// </summary>
        static ProfileData DeckProfile(RouteSpec spec)
        {
            float w = spec.width * 0.5f;
            float d = Mathf.Max(0.2f, spec.deckThickness);
            float c = Mathf.Max(0f, spec.curbHeight);
            float f = Mathf.Clamp(spec.curbFillet, 0.05f, Mathf.Min(2f, w * 0.25f));

            var pts = new[]
            {
                new Vector2(-(w + f), -d),        // 0
                new Vector2(w + f, -d),           // 1
                new Vector2(w + f, c),            // 2
                new Vector2(w, c + f * 0.5f),     // 3
                new Vector2(w - f, c),            // 4
                new Vector2(w - f, 0f),           // 5
                new Vector2(-(w - f), 0f),        // 6
                new Vector2(-(w - f), c),         // 7
                new Vector2(-w, c + f * 0.5f),    // 8
                new Vector2(-(w + f), c),         // 9
            };

            // Ride band: the DECK ONLY (band 5, points[5] -> points[6]).
            //
            // The two inner curb faces (bands 4 and 6) are deliberately excluded. They
            // meet the deck at a designed right angle, so declaring them ridden made
            // the seam gate report a 90-degree crease on every deck route — which is
            // what it should do, given a wrong declaration. A curb is an edge stop you
            // clip at a shallow angle, not a transition you carve into, exactly as the
            // summary above says; the ride surface here is planar, so it has no
            // lateral curvature for the gate to measure and only the along-the-ride
            // direction is meaningful.
            return new ProfileData { points = pts, rideFirstBand = 5, rideLastBand = 5 };
        }

        /// <summary>
        /// Signed-area guard. A profile authored in the wrong direction renders
        /// inside-out with no error anywhere; this is cheaper than trusting a hand
        /// traversal of a C-shaped shell. Reversing the point list also mirrors the
        /// band indices, so the ride range keeps pointing at the ride surface.
        /// </summary>
        static ProfileData EnsureCounterClockwise(ProfileData data)
        {
            Vector2[] profile = data.points;
            double twiceArea = 0d;
            for (int i = 0; i < profile.Length; i++)
            {
                Vector2 a = profile[i];
                Vector2 b = profile[(i + 1) % profile.Length];
                twiceArea += (double)a.x * b.y - (double)b.x * a.y;
            }
            if (twiceArea >= 0d) return data;

            // Reversing maps old point i to new index n-1-i, so old band k (points
            // k, k+1) becomes new band n-2-k. Getting this wrong would silently point
            // the gate at the shell's back and certify a creased ride surface.
            Array.Reverse(profile);
            int n = profile.Length;
            int first = Mathf.Max(0, n - 2 - data.rideLastBand);
            int last = Mathf.Max(first, n - 2 - data.rideFirstBand);
            return new ProfileData { points = profile, rideFirstBand = first, rideLastBand = last };
        }

        /// <summary>
        /// The requested 8-12 collision segments is a TARGET, not a licence: the seam
        /// gate is authoritative, so a profile whose arc sweeps further than
        /// segments * MaxSeamDeviationDeg is raised until it fits. A half pipe or a
        /// quarter pipe is happy at the target; a full-revolution Tube is not.
        /// </summary>
        static int ResolveCollisionSegments(RouteSpec spec)
        {
            float arcSweep;
            switch (spec.primitive)
            {
                case RoutePrimitive.Tube:
                    arcSweep = 360f - Mathf.Clamp(spec.slitDegrees, 2f, 90f);
                    break;
                case RoutePrimitive.HalfPipe:
                case RoutePrimitive.WallLoop:
                    arcSweep = 180f;
                    break;
                case RoutePrimitive.QuarterPipe:
                    arcSweep = 90f;
                    break;
                default:
                    arcSweep = 0f;                                  // planar deck
                    break;
            }
            int needed = arcSweep <= 0f
                ? 1
                : Mathf.CeilToInt(arcSweep / (MaxSeamDeviationDeg * 0.85f));
            int resolved = Mathf.Max(spec.collisionSegments, needed);
            if (resolved > spec.collisionSegments)
                Debug.Log("[SkiRoute] " + spec.name + ": collision profile raised " +
                          spec.collisionSegments + " -> " + resolved +
                          " segments so the lateral facets stay under the " +
                          MaxSeamDeviationDeg + " deg seam limit.");
            return resolved;
        }

        // ------------------------------------------------------------ spine maths

        /// <summary>Uniform Catmull-Rom through every control point (ends duplicated).</summary>
        internal static Vector3[] CatmullRom(Vector3[] control, int perSpan)
        {
            if (control == null || control.Length < 2) return control;
            perSpan = Mathf.Max(1, perSpan);
            int n = control.Length;
            var outPts = new List<Vector3>((n - 1) * perSpan + 1);
            for (int i = 0; i < n - 1; i++)
            {
                Vector3 p0 = control[Mathf.Max(0, i - 1)];
                Vector3 p1 = control[i];
                Vector3 p2 = control[i + 1];
                Vector3 p3 = control[Mathf.Min(n - 1, i + 2)];
                for (int s = 0; s < perSpan; s++)
                {
                    float t = s / (float)perSpan;
                    outPts.Add(0.5f * (
                        2f * p1 +
                        (p2 - p0) * t +
                        (2f * p0 - 5f * p1 + 4f * p2 - p3) * (t * t) +
                        (-p0 + 3f * p1 - 3f * p2 + p3) * (t * t * t)));
                }
            }
            outPts.Add(control[n - 1]);
            return outPts.ToArray();
        }

        /// <summary>Planar arc: centre + radius * (cos*u + sin*v).</summary>
        internal static Vector3[] Arc(Vector3 center, Vector3 u, Vector3 v, float radius,
                                      float startDeg, float sweepDeg, int samples)
        {
            samples = Mathf.Max(2, samples);
            var pts = new Vector3[samples];
            for (int i = 0; i < samples; i++)
            {
                float a = (startDeg + sweepDeg * (i / (float)(samples - 1))) * Mathf.Deg2Rad;
                pts[i] = center + u * (Mathf.Cos(a) * radius) + v * (Mathf.Sin(a) * radius);
            }
            return pts;
        }

        /// <summary>Vertical arc in the XY plane at a fixed Z (wall and ceiling transitions).</summary>
        internal static Vector3[] ArcXY(Vector3 center, float radius, float startDeg,
                                        float sweepDeg, int samples) =>
            Arc(center, Vector3.right, Vector3.up, radius, startDeg, sweepDeg, samples);

        /// <summary>Vertical arc in the ZY plane at a fixed X.</summary>
        internal static Vector3[] ArcZY(Vector3 center, float radius, float startDeg,
                                        float sweepDeg, int samples) =>
            Arc(center, Vector3.forward, Vector3.up, radius, startDeg, sweepDeg, samples);

        /// <summary>Horizontal arc in the XZ plane at a fixed Y (floor and ceiling yaw turns).</summary>
        internal static Vector3[] ArcXZ(Vector3 center, float radius, float startDeg,
                                        float sweepDeg, int samples) =>
            Arc(center, Vector3.right, Vector3.forward, radius, startDeg, sweepDeg, samples);

        /// <summary>Helix around world +Y: plan circle in XZ, linear rise in Y.</summary>
        internal static Vector3[] Helix(Vector3 center, float radius, float startDeg,
                                        float sweepDeg, float rise, int samples)
        {
            samples = Mathf.Max(2, samples);
            var pts = new Vector3[samples];
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)(samples - 1);
                float a = (startDeg + sweepDeg * t) * Mathf.Deg2Rad;
                pts[i] = new Vector3(
                    center.x + Mathf.Cos(a) * radius,
                    center.y + rise * t,
                    center.z + Mathf.Sin(a) * radius);
            }
            return pts;
        }

        /// <summary>Arc-length sample count for a given radius/sweep at StationSpacing.</summary>
        internal static int SamplesForArc(float radius, float sweepDeg) =>
            Mathf.Clamp(Mathf.CeilToInt(
                Mathf.Abs(sweepDeg) * Mathf.Deg2Rad * radius / StationSpacing) + 1, 8, MaxStations);

        static Vector3[] VerticalLoop(RouteSpec spec)
        {
            Vector3 normal = spec.loopNormal.sqrMagnitude < 0.0001f
                ? Vector3.forward : spec.loopNormal.normalized;
            Vector3 u = Vector3.Cross(Vector3.up, normal);
            if (u.sqrMagnitude < 0.0001f) u = Vector3.right;
            u.Normalize();
            Vector3 v = Vector3.Cross(normal, u).normalized;
            return Arc(spec.center, u, v, spec.radius, spec.startDeg, spec.sweepDeg,
                       ArcSamples(spec));
        }

        static Vector3[] ApplyRollers(RouteSpec spec, Vector3[] spine)
        {
            float total = PolylineLength(spine);
            if (total <= 0.001f) return spine;
            float ramp = Mathf.Max(0.001f, spec.rollerRampMetres);
            float travelled = 0f;
            var outPts = new Vector3[spine.Length];
            for (int i = 0; i < spine.Length; i++)
            {
                if (i > 0) travelled += (spine[i] - spine[i - 1]).magnitude;
                float envelope = Mathf.Min(
                    Mathf.SmoothStep(0f, 1f, travelled / ramp),
                    Mathf.SmoothStep(0f, 1f, (total - travelled) / ramp));
                float phase = travelled / Mathf.Max(1f, spec.rollerWavelength) * Mathf.PI * 2f;
                outPts[i] = spine[i] + Vector3.up *
                    (envelope * spec.rollerAmplitude * (1f - Mathf.Cos(phase)) * 0.5f);
            }
            return outPts;
        }

        static Vector3[] Concat(params Vector3[][] parts)
        {
            var all = new List<Vector3>();
            foreach (Vector3[] part in parts)
            {
                if (part == null) continue;
                all.AddRange(part);
            }
            return all.ToArray();
        }

        static Vector3[] Dedupe(Vector3[] pts)
        {
            var kept = new List<Vector3>(pts.Length) { pts[0] };
            for (int i = 1; i < pts.Length; i++)
                if ((pts[i] - kept[kept.Count - 1]).sqrMagnitude > 0.0004f)
                    kept.Add(pts[i]);
            return kept.ToArray();
        }

        /// <summary>
        /// Symmetric Laplacian pass with the endpoints pinned. Deliberately free to
        /// move a sample in EITHER direction (CliffRibbonForge's second law): min-ing
        /// the result against the input is what makes a smoothing pass unable to
        /// remove the step it was added to remove.
        /// </summary>
        static Vector3[] SmoothPolyline(Vector3[] pts, int passes)
        {
            if (passes <= 0 || pts.Length < 3) return pts;
            var current = (Vector3[])pts.Clone();
            var next = new Vector3[current.Length];
            const float weight = 0.2f;
            for (int p = 0; p < passes; p++)
            {
                next[0] = current[0];
                next[current.Length - 1] = current[current.Length - 1];
                for (int i = 1; i < current.Length - 1; i++)
                    next[i] = Vector3.Lerp(current[i],
                        (current[i - 1] + current[i + 1]) * 0.5f, weight);
                Vector3[] swap = current; current = next; next = swap;
            }
            return current;
        }

        static float PolylineLength(Vector3[] pts)
        {
            float total = 0f;
            for (int i = 1; i < pts.Length; i++) total += (pts[i] - pts[i - 1]).magnitude;
            return total;
        }

        /// <summary>
        /// Constant-spacing resample. Never SKIPS a sample of the source polyline's
        /// shape: it walks the full arc length and interpolates, so a feature shorter
        /// than the spacing still bends the result rather than disappearing.
        /// </summary>
        static Vector3[] ResampleByArcLength(string who, Vector3[] pts, float spacing)
        {
            float total = PolylineLength(pts);
            if (total < 0.001f)
                throw new InvalidOperationException(
                    "[SkiRoute] " + who + ": spine has zero length.");
            int stations = Mathf.Clamp(Mathf.CeilToInt(total / spacing) + 1, 4, MaxStations);
            float step = total / (stations - 1);

            var outPts = new Vector3[stations];
            outPts[0] = pts[0];
            outPts[stations - 1] = pts[pts.Length - 1];

            int segment = 0;
            float consumed = 0f;
            float segLen = (pts[1] - pts[0]).magnitude;
            for (int i = 1; i < stations - 1; i++)
            {
                float target = step * i;
                while (segment < pts.Length - 2 && consumed + segLen < target)
                {
                    consumed += segLen;
                    segment++;
                    segLen = (pts[segment + 1] - pts[segment]).magnitude;
                }
                float t = segLen < 0.0001f ? 0f : Mathf.Clamp01((target - consumed) / segLen);
                outPts[i] = Vector3.Lerp(pts[segment], pts[segment + 1], t);
            }
            return outPts;
        }

        static float[] RollArray(RouteSpec spec, int stations)
        {
            var roll = new float[stations];
            for (int i = 0; i < stations; i++)
            {
                float t = stations < 2 ? 0f : i / (float)(stations - 1);
                roll[i] = spec.bankDegrees + spec.rollDegrees * t;
            }
            return roll;
        }

        // ------------------------------------------------------------- loft frames

        /// <summary>
        /// Mirror of MeshBuilder.Loft's parallel transport, line for line. It is
        /// duplicated rather than exposed because the gate must measure the mesh that
        /// is actually emitted — a second, "equivalent" frame implementation would let
        /// the two drift and the gate would certify geometry nobody ships.
        /// </summary>
        static void ParallelFrames(Vector3[] spine, out Vector3[] right, out Vector3[] up)
        {
            int n = spine.Length;
            right = new Vector3[n];
            up = new Vector3[n];
            var tan = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 d = i == 0 ? spine[1] - spine[0]
                          : i == n - 1 ? spine[i] - spine[i - 1]
                          : spine[i + 1] - spine[i - 1];
                tan[i] = d.normalized;
                if (i == 0)
                {
                    Vector3 upRef = Mathf.Abs(Vector3.Dot(tan[0], Vector3.up)) > 0.92f
                        ? Vector3.forward : Vector3.up;
                    right[0] = Vector3.Cross(tan[0], upRef).normalized;
                    up[0] = Vector3.Cross(right[0], tan[0]);
                }
                else
                {
                    // FromToRotation has no defined axis for a 180-degree reversal, so
                    // a spine that doubles back on itself would transport a garbage
                    // frame from here on. The seam gate does catch the consequence
                    // (the ride normal flips, reporting ~180 degrees), but it reports
                    // it as a crease somewhere downstream rather than as the authoring
                    // error it is. Fail here, where the cause is.
                    if (Vector3.Dot(tan[i - 1], tan[i]) < -0.98f)
                        throw new InvalidOperationException(
                            "[SkiRoute] spine reverses direction at station " + i +
                            " (local " + spine[i].ToString("F1") + "). Parallel transport " +
                            "has no defined frame through a 180-degree turn — split the " +
                            "piece, or give the turnaround a real radius.");
                    Quaternion q = Quaternion.FromToRotation(tan[i - 1], tan[i]);
                    right[i] = q * right[i - 1];
                    up[i] = q * up[i - 1];
                }
            }
        }

        static Vector3[,] LoftGrid(Vector3[] spine, Vector2[] profile, float[] roll)
        {
            ParallelFrames(spine, out Vector3[] right, out Vector3[] up);
            int n = spine.Length, pn = profile.Length;
            var grid = new Vector3[n, pn];
            for (int i = 0; i < n; i++)
            {
                float r = (roll != null ? roll[i] : 0f) * Mathf.Deg2Rad;
                float cr = Mathf.Cos(r), sr = Mathf.Sin(r);
                for (int j = 0; j < pn; j++)
                {
                    Vector2 p = profile[j];
                    var q = new Vector2(p.x * cr - p.y * sr, p.x * sr + p.y * cr);
                    grid[i, j] = spine[i] + right[i] * q.x + up[i] * q.y;
                }
            }
            return grid;
        }

        // -------------------------------------------------------- continuity gate

        /// <summary>
        /// THE gate. Walks the collision grid's quad normals over the RIDE bands only
        /// and reports the worst adjacent-pair angle in both directions, throwing over
        /// <see cref="MaxSeamDeviationDeg"/> with the offending piece, direction and
        /// local position named — an unrideable crease must cost a forge run, not a
        /// playtest. Non-ride bands (the shell's back, edges and Loft end caps) are
        /// excluded on purpose: they carry deliberate right angles.
        /// </summary>
        static float ContinuityGate(string name, Vector3[,] grid, bool closedProfile,
                                    int rideFirstBand, int rideLastBand)
        {
            int n = grid.GetLength(0), pn = grid.GetLength(1);
            if (n < 2 || pn < 2) return 0f;

            int bandCount = closedProfile ? pn : pn - 1;
            int first = Mathf.Clamp(rideFirstBand, 0, bandCount - 1);
            int last = Mathf.Clamp(rideLastBand, first, bandCount - 1);

            var normals = new Vector3[n - 1, bandCount];
            for (int i = 0; i < n - 1; i++)
            {
                for (int j = first; j <= last; j++)
                {
                    int j1 = (j + 1) % pn;
                    Vector3 a = grid[i, j];
                    Vector3 nrm = Vector3.Cross(grid[i + 1, j] - a, grid[i, j1] - a);
                    normals[i, j] = nrm.sqrMagnitude > 1e-10f ? nrm.normalized : Vector3.zero;
                }
            }

            float worst = 0f;
            string worstWhere = null;
            string worstDir = null;
            for (int i = 0; i < n - 1; i++)
            {
                for (int j = first; j <= last; j++)
                {
                    Vector3 here = normals[i, j];
                    if (here == Vector3.zero) continue;
                    if (i + 1 < n - 1)
                    {
                        Vector3 ahead = normals[i + 1, j];
                        if (ahead != Vector3.zero)
                        {
                            float angle = Vector3.Angle(here, ahead);
                            if (angle > worst)
                            {
                                worst = angle;
                                worstWhere = grid[i + 1, j].ToString("F1");
                                worstDir = "along the ride";
                            }
                        }
                    }
                    if (j + 1 <= last)
                    {
                        Vector3 across = normals[i, j + 1];
                        if (across != Vector3.zero)
                        {
                            float angle = Vector3.Angle(here, across);
                            if (angle > worst)
                            {
                                worst = angle;
                                worstWhere = grid[i, j + 1].ToString("F1");
                                worstDir = "across the section";
                            }
                        }
                    }
                }
            }

            if (worst > MaxSeamDeviationDeg)
                throw new InvalidOperationException(
                    "[SkiRoute] " + name + ": seam-normal deviation " + worst.ToString("F1") +
                    " deg " + worstDir + " near local " + worstWhere + " exceeds the " +
                    MaxSeamDeviationDeg + " deg limit. A skier crossing that crease is " +
                    "bounced off the surface. Soften the spine, add stations, or raise " +
                    "the profile segment count.");
            return worst;
        }

        /// <summary>
        /// Soft check: the sampled spine's local turn radius. Warn rather than throw,
        /// because resampling plus smoothing makes a per-station radius estimate noisy
        /// enough that a hard gate here would either be toothless or fire on geometry
        /// that plays fine. The AUTHORED radii are hard-checked in ValidateRules, and
        /// the seam gate above is the one that fails closed.
        /// </summary>
        static void WarnOnTightCurvature(string name, Vector3[] spine)
        {
            float worst = float.MaxValue;
            Vector3 where = Vector3.zero;
            for (int i = 1; i < spine.Length - 1; i++)
            {
                Vector3 a = spine[i] - spine[i - 1];
                Vector3 b = spine[i + 1] - spine[i];
                float la = a.magnitude, lb = b.magnitude;
                if (la < 0.001f || lb < 0.001f) continue;
                float angle = Vector3.Angle(a, b) * Mathf.Deg2Rad;
                if (angle < 0.0005f) continue;
                float radius = (la + lb) * 0.5f / (2f * Mathf.Sin(angle * 0.5f));
                if (radius < worst) { worst = radius; where = spine[i]; }
            }
            if (worst < MinFilletRadius * 0.9f)
                Debug.LogWarning("[SkiRoute] " + name + ": sampled spine turns at about " +
                                 worst.ToString("F1") + " m radius near local " +
                                 where.ToString("F1") + ", under the " + MinFilletRadius +
                                 " m capsule minimum. Widen that corner.");
        }

        // ------------------------------------------------------------------- bowl

        /// <summary>
        /// Surface of revolution. The cup is a flat pan out to (radius - fillet) and
        /// then a circular fillet up to a vertical rim, which is what keeps the rim
        /// inside the capsule constraint — the obvious ellipsoid bowl has a rim
        /// curvature of depth^2/radius, only 4.5 m on an 18x9 m bowl, and is
        /// unrideable at the one place everybody rides.
        ///
        /// The profile is traversed rim-inward so the cup's normals point up into the
        /// bowl: MeshBuilder.ArcLathe faces an ASCENDING profile outward, so the
        /// riding face of a cup has to descend.
        /// </summary>
        static RouteMeshes BuildBowl(RouteSpec spec)
        {
            float R = spec.bowlRadius;
            float D = spec.bowlDepth;
            float F = spec.bowlFillet;
            float lip = Mathf.Max(0f, spec.bowlLip);
            float t = spec.thickness;
            const int filletBands = 8;                             // 90/8 = 11.25 deg facets

            var profile = new List<Vector2>(filletBands + 6);
            profile.Add(new Vector2(0f, -D - t));                   // 0 underside on the axis
            profile.Add(new Vector2(R + lip, -D - t));              // 1 underside out to the lip
            profile.Add(new Vector2(R + lip, 0f));                  // 2 up the outside
            profile.Add(new Vector2(R, 0f));                        // 3 rim top face, inward
            for (int i = 0; i <= filletBands; i++)                  // 4 .. 4+bands rim fillet
            {
                float a = Mathf.Lerp(90f, 0f, i / (float)filletBands) * Mathf.Deg2Rad;
                profile.Add(new Vector2((R - F) + F * Mathf.Sin(a), -D + F - F * Mathf.Cos(a)));
            }
            profile.Add(new Vector2(0f, -D));                       // 5+bands flat pan to the axis

            Vector2[] prof = profile.ToArray();
            int collisionRadial = Mathf.Max(spec.collisionSegments,
                Mathf.CeilToInt(360f / (MaxSeamDeviationDeg * 0.85f)));
            int renderRadial = Mathf.Max(spec.renderSegments, collisionRadial);

            Matrix4x4 m = Matrix4x4.TRS(spec.center, Quaternion.identity, Vector3.one);
            var render = new MeshBuilder();
            render.Lathe(m, prof, renderRadial);
            var collision = new MeshBuilder();
            collision.Lathe(m, prof, collisionRadial);

            // Grid is [angular ring, profile point] to match the swept convention;
            // ring[collisionRadial] repeats ring[0] so the wrap seam is measured too.
            float worst = ContinuityGate(spec.name,
                LatheGrid(spec.center, prof, collisionRadial),
                closedProfile: false, rideFirstBand: 3, rideLastBand: 4 + filletBands);

            Mesh renderMesh = render.Build(spec.name, RenderSmoothingAngle);
            Mesh collisionMesh = MakeDoubleSided(collision.Build(spec.name + "_col"));
            return new RouteMeshes
            {
                name = spec.name,
                render = renderMesh,
                collision = collisionMesh,
                spine = new[] { spec.center + Vector3.down * D, spec.center },
                maxSeamDeg = worst,
                resolvedCollisionSegments = collisionRadial,
                renderVertexCount = renderMesh.vertexCount,
                collisionVertexCount = collisionMesh.vertexCount,
            };
        }

        /// <summary>
        /// Grid for a lathe, indexed [angular ring, profile point] so the seam gate
        /// reads it exactly like a swept piece. A bowl is ridden AROUND as much as
        /// across, so its circumferential facets are longitudinal seams — which is why
        /// a bowl's collision lathe needs ~17 radial segments where a swept corridor's
        /// profile is happy at 8-12.
        /// </summary>
        static Vector3[,] LatheGrid(Vector3 center, Vector2[] profile, int segments)
        {
            var grid = new Vector3[segments + 1, profile.Length];
            for (int j = 0; j <= segments; j++)
            {
                float a = j / (float)segments * Mathf.PI * 2f;
                float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                for (int p = 0; p < profile.Length; p++)
                    grid[j, p] = center +
                        new Vector3(ca * profile[p].x, profile[p].y, sa * profile[p].x);
            }
            return grid;
        }
    }
}
