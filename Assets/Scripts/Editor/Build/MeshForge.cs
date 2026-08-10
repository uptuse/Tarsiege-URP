using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Procedural game-ready silhouette meshes saved as .asset files under
    /// Assets/Meshes/. Pure C# mesh generation (boxes, trapezoid prisms, cylinders,
    /// lathe surfaces of revolution, noise-displaced icospheres, and the v2 swept
    /// surfaces: lofts, airfoils, tubes, tori) — deliberately no ProBuilder
    /// dependency for headless reliability. Multi-part shapes are composed into a
    /// single mesh (one submesh / one material slot) by MeshBuilder (own file).
    /// </summary>
    internal static class MeshForge
    {
        const string Dir = "Assets/Meshes/";

        internal static void Run()
        {
            Save("bunker_hall", BunkerHall());
            Save("bunker_small", BunkerSmall());
            Save("wall_segment", WallSegment());
            Save("landing_pad", LandingPad());
            Save("tower_mast", TowerMast());
            Save("generator_core", GeneratorCore());
            Save("inv_station", InvStation());
            Save("vehicle_pad", VehiclePad());
            Save("vehicle_bay_shell", VehicleBayShell());
            Save("vehicle_bay_frame", VehicleBayFrame());
            Save("vehicle_bay_glow", VehicleBayGlow());
            Save("turret_base", TurretBase());
            Save("turret_yoke", TurretYoke());
            Save("turret_barrel_aa", TurretBarrelAa());
            Save("turret_barrel_plasma", TurretBarrelPlasma());
            Save("turret_barrel_mortar", TurretBarrelMortar());
            Save("turret_barrel_missile", TurretBarrelMissile());
            Save("sensor_mast", SensorMast());
            Save("forcefield_frame", ForcefieldFrame());
            Save("shrike_hull", ShrikeHull());
            Save("shrike_canopy", ShrikeCanopy());
            Save("shrike_cockpit", ShrikeCockpit());
            Save("shrike_exhaust", ShrikeExhaust());
            Save("havoc_hull", HavocHull());
            Save("havoc_cockpit", HavocCockpit());
            Save("vehicle_jet_nozzle", VehicleJetNozzle());
            Save("drone_body", DroneBody());
            Save("supply_chute", SupplyChute());
            Save("disc_projectile", DiscProjectile());
            Save("mortar_shell", MortarShell());
            Save("missile", Missile());
            Save("flare_mesh", FlareMesh());
            Save("rock_a", Rock(11));
            Save("rock_b", Rock(22));
            Save("rock_c", Rock(33));
            Save("crate", Crate());
            Save("pipe_run", PipeRun());
            Save("roof_vent", RoofVent());
            Save("antenna_mast", AntennaMast());
            Save("antenna_tip", AntennaTip());
            Save("barrier", Barrier());
            Save("trim_strip", TrimStrip());
            Save("pad_light", PadLight());
            // Spinfusor ships as six part meshes (one material each) that
            // CharacterForge reassembles under a single viewmodel root.
            Save("weapon_spinfusor", WeaponSpinfusor());
            Save("weapon_spinfusor_red", WeaponSpinfusorRed());
            Save("weapon_spinfusor_steel", WeaponSpinfusorSteel());
            Save("weapon_spinfusor_glow", WeaponSpinfusorGlow());
            Save("weapon_spinfusor_screen", WeaponSpinfusorScreen());
            Save("weapon_spinfusor_disc", WeaponSpinfusorDisc());
            Save("weapon_spinfusor_disc_stripes", WeaponSpinfusorDiscStripes());
            Save("weapon_chaingun", WeaponChaingun());
            Save("weapon_generic", WeaponGeneric());
            Save("dummy_target", DummyTarget());
            ArmorKitForge.BuildMeshes();
        }

        static void Save(string name, MeshBuilder b)
        {
            Mesh mesh = b.Build(name);
            Forge.CreateAsset(mesh, Dir + name + ".asset");
        }

        // =================================================================== shapes

        static MeshBuilder BunkerHall()
        {
            var b = new MeshBuilder();
            // Trapezoid-section hall, 24 x 8 x 16, walls sloped inward at top.
            b.TrapezoidPrism(Matrix4x4.identity, new Vector2(24f, 16f), new Vector2(20f, 12f), 8f);
            // Recessed doorway on -Z face (opening ~3 x 3.5).
            b.Box(new Vector3(-2.0f, 1.75f, -7.9f), new Vector3(1.0f, 3.5f, 1.4f));
            b.Box(new Vector3(2.0f, 1.75f, -7.9f), new Vector3(1.0f, 3.5f, 1.4f));
            b.Box(new Vector3(0f, 4.0f, -7.9f), new Vector3(5.0f, 1.0f, 1.4f));
            b.Box(new Vector3(0f, 1.75f, -7.0f), new Vector3(3.0f, 3.5f, 0.2f)); // recessed slab
            // Roof greebles.
            b.Box(new Vector3(-6f, 8.3f, 2f), new Vector3(3f, 0.6f, 3f));
            b.Box(new Vector3(5f, 8.5f, -2f), new Vector3(2f, 1.0f, 2f));
            return b;
        }

        static MeshBuilder BunkerSmall()
        {
            var b = new MeshBuilder();
            b.TrapezoidPrism(Matrix4x4.identity, new Vector2(10f, 8f), new Vector2(8f, 6.2f), 5f);
            b.Box(new Vector3(-1.6f, 1.4f, -3.95f), new Vector3(0.8f, 2.8f, 1.0f));
            b.Box(new Vector3(1.6f, 1.4f, -3.95f), new Vector3(0.8f, 2.8f, 1.0f));
            b.Box(new Vector3(0f, 3.1f, -3.95f), new Vector3(4.0f, 0.7f, 1.0f));
            b.Box(new Vector3(0f, 1.4f, -3.4f), new Vector3(2.4f, 2.8f, 0.2f));
            return b;
        }

        static MeshBuilder WallSegment()
        {
            var b = new MeshBuilder();
            b.Box(new Vector3(0f, 1.5f, 0f), new Vector3(6f, 3f, 0.4f));
            b.Box(new Vector3(0f, 3.1f, 0f), new Vector3(6f, 0.25f, 0.7f)); // cap
            b.Box(new Vector3(0f, 0.2f, 0f), new Vector3(6f, 0.4f, 0.7f)); // skirt
            return b;
        }

        static MeshBuilder LandingPad()
        {
            var b = new MeshBuilder();
            // Disc r=6, deck recessed inside a raised rim ring.
            b.Lathe(Matrix4x4.identity, new[]
            {
                new Vector2(0f, 0f),
                new Vector2(6.3f, 0f),
                new Vector2(6.3f, 0.42f),
                new Vector2(6.0f, 0.42f),
                new Vector2(6.0f, 0.32f),
                new Vector2(0f, 0.32f),
            }, 40);
            return b;
        }

        static MeshBuilder TowerMast()
        {
            var b = new MeshBuilder();
            b.Lathe(Matrix4x4.identity, new[]
            {
                new Vector2(0f, 0f),
                new Vector2(0.55f, 0f),
                new Vector2(0.5f, 0.2f),
                new Vector2(0.35f, 6f),
                new Vector2(0.22f, 10.8f),
                new Vector2(0.40f, 11.0f),
                new Vector2(0.40f, 11.9f),
                new Vector2(0.30f, 12.0f),
                new Vector2(0f, 12.0f),
            }, 16);
            return b;
        }

        static MeshBuilder GeneratorCore()
        {
            var b = new MeshBuilder();
            b.Lathe(Matrix4x4.identity, new[]
            {
                new Vector2(0f, 0f),
                new Vector2(3.6f, 0f),
                new Vector2(3.6f, 0.6f),
                new Vector2(3.0f, 0.7f),
                new Vector2(3.1f, 1.6f),   // ring
                new Vector2(2.96f, 2.0f),
                new Vector2(3.16f, 2.4f),   // ring
                new Vector2(2.96f, 2.8f),
                new Vector2(3.1f, 3.2f),   // ring
                new Vector2(2.9f, 3.6f),
                new Vector2(2.7f, 4.6f),
                new Vector2(2.0f, 5.0f),
                new Vector2(1.0f, 5.2f),
                new Vector2(0f, 5.3f),
            }, 24);
            return b;
        }

        static MeshBuilder InvStation()
        {
            var b = new MeshBuilder();
            b.Box(new Vector3(0f, 0.1f, 0f), new Vector3(2f, 0.2f, 2f));            // pad
            b.Box(new Vector3(0f, 1.4f, 0.85f), new Vector3(0.6f, 2.4f, 0.3f));     // back pillar
            b.Box(new Vector3(0f, 2.55f, 0.35f), new Vector3(2f, 0.15f, 1.2f));     // canopy
            return b;
        }

        static MeshBuilder VehiclePad()
        {
            var b = new MeshBuilder();
            b.Box(new Vector3(0f, 0.15f, 0f), new Vector3(8f, 0.3f, 12f));
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    b.Box(new Vector3(sx * 3.7f, 0.55f, sz * 5.7f), new Vector3(0.3f, 0.5f, 0.3f));
            return b;
        }

        /// <summary>
        /// Drive-through vehicle shelter: two full side walls and a roof, with the
        /// local +/-Z ends intentionally open. The 12.6 m clear width and 7.5 m
        /// underside clear every current vehicle while the chamfers keep the canopy
        /// from reading as three raw cubes.
        /// </summary>
        static MeshBuilder VehicleBayShell()
        {
            var b = new MeshBuilder(MeshUvMode.WorldAligned);
            b.ChamferBox(Matrix4x4.TRS(new Vector3(-6.65f, 3.8f, 0f),
                Quaternion.identity, Vector3.one), new Vector3(0.7f, 7.6f, 18f), 0.3f);
            b.ChamferBox(Matrix4x4.TRS(new Vector3(6.65f, 3.8f, 0f),
                Quaternion.identity, Vector3.one), new Vector3(0.7f, 7.6f, 18f), 0.3f);
            b.ChamferBox(Matrix4x4.TRS(new Vector3(0f, 7.9f, 0f),
                Quaternion.identity, Vector3.one), new Vector3(14f, 0.8f, 18f), 0.75f);
            return b;
        }

        /// <summary>Dark structural exoskeleton and angled braces for the bay shell.</summary>
        static MeshBuilder VehicleBayFrame()
        {
            var b = new MeshBuilder(MeshUvMode.WorldAligned);
            foreach (float x in new[] { -6.35f, 6.35f })
            {
                foreach (float z in new[] { -7.8f, 0f, 7.8f })
                    b.ChamferBox(Matrix4x4.TRS(new Vector3(x, 3.65f, z),
                        Quaternion.identity, Vector3.one), new Vector3(0.55f, 7.3f, 0.7f), 0.2f);

                float lean = x < 0f ? -11f : 11f;
                foreach (float z in new[] { -5.7f, 5.7f })
                    b.ChamferBox(Matrix4x4.TRS(new Vector3(x, 3.25f, z),
                        Quaternion.Euler(0f, 0f, lean), Vector3.one),
                        new Vector3(0.6f, 6.5f, 0.8f), 0.22f);
            }
            foreach (float z in new[] { -8.65f, 0f, 8.65f })
                b.ChamferBox(Matrix4x4.TRS(new Vector3(0f, 7.4f, z),
                    Quaternion.identity, Vector3.one), new Vector3(13.1f, 0.35f, 0.45f), 0.16f);
            return b;
        }

        /// <summary>Faction-swappable opening markers visible from both approaches.</summary>
        static MeshBuilder VehicleBayGlow()
        {
            var b = new MeshBuilder();
            foreach (float z in new[] { -8.92f, 8.92f })
            {
                b.Box(new Vector3(0f, 7.28f, z), new Vector3(11.8f, 0.16f, 0.08f));
                foreach (float x in new[] { -6.18f, 6.18f })
                    b.Box(new Vector3(x, 4.25f, z), new Vector3(0.1f, 5.6f, 0.08f));
            }
            return b;
        }

        // Turret v2: same pivots and silhouette as v1 (base plate r=1.35, dome top
        // y=1.15 so the yaw pivot at 1.12 / deployable 0.5x-scale wiring in
        // PrefabForge keep working) with bolt rings, cable runs, hatches, a recoil
        // sleeve on every barrel, and per-type lofted shrouds.

        static MeshBuilder TurretBase()
        {
            var b = new MeshBuilder();
            var profile = new List<Vector2>
            {
                new Vector2(0f, 0f),
                new Vector2(1.35f, 0f),
                new Vector2(1.35f, 0.10f),      // base plate
                new Vector2(1.28f, 0.14f),
                new Vector2(1.30f, 0.17f),      // plate lip
                new Vector2(1.14f, 0.22f),
                new Vector2(1.16f, 0.30f),      // drum ring
                new Vector2(1.10f, 0.34f),
                new Vector2(1.14f, 0.44f),      // drum ring
                new Vector2(1.06f, 0.50f),
            };
            for (int i = 1; i <= 8; i++)        // dome, top exactly y = 1.15
            {
                float a = i / 8f * Mathf.PI * 0.5f;
                profile.Add(new Vector2(1.02f * Mathf.Cos(a), 0.52f + 0.63f * Mathf.Sin(a)));
            }
            b.Lathe(Matrix4x4.identity, profile.ToArray(), 48);
            // Bolt ring on the base plate + collar ring at the dome skirt.
            HexBoltRing(b, Matrix4x4.identity, 1.22f, 16, 0.035f, 0.10f, 0.17f);
            b.Torus(Matrix4x4.TRS(new Vector3(0f, 0.52f, 0f), Quaternion.identity, Vector3.one),
                    1.04f, 0.045f, 40, 6);
            // Two power cable runs draping from the drum to the ground.
            for (int s = -1; s <= 1; s += 2)
            {
                b.Tube(MeshBuilder.Bezier(
                    new Vector3(s * 0.55f, 0.42f, -1.02f),
                    new Vector3(s * 0.85f, 0.34f, -1.32f),
                    new Vector3(s * 1.15f, 0.10f, -1.55f),
                    new Vector3(s * 1.45f, 0.02f, -1.72f), 8), 0.045f, 8);
            }
            // Service hatches (recessed panel + frame strips) on both flanks.
            for (int s = -1; s <= 1; s += 2)
            {
                b.Box(new Vector3(s * 1.13f, 0.32f, 0f), new Vector3(0.05f, 0.24f, 0.55f));
                b.Box(new Vector3(s * 1.15f, 0.46f, 0f), new Vector3(0.04f, 0.04f, 0.62f));
                b.Box(new Vector3(s * 1.15f, 0.18f, 0f), new Vector3(0.04f, 0.04f, 0.62f));
                b.Box(new Vector3(s * 1.15f, 0.32f, 0.31f), new Vector3(0.04f, 0.26f, 0.04f));
                b.Box(new Vector3(s * 1.15f, 0.32f, -0.31f), new Vector3(0.04f, 0.26f, 0.04f));
            }
            // Cooling louvers on the rear drum face.
            for (int i = 0; i < 4; i++)
                b.Box(Matrix4x4.TRS(new Vector3(0f, 0.22f + i * 0.09f, -1.10f),
                    Quaternion.Euler(-24f, 0f, 0f), Vector3.one), new Vector3(0.62f, 0.03f, 0.10f));
            // Utility junction box + conduit on the front skirt.
            b.Box(new Vector3(0f, 0.30f, 1.10f), new Vector3(0.34f, 0.26f, 0.14f));
            b.Cylinder(Matrix4x4.TRS(new Vector3(0f, 0.10f, 1.12f), Quaternion.identity, Vector3.one),
                       0.035f, 0.22f, 8, true);
            return b;
        }

        static MeshBuilder TurretYoke()
        {
            var b = new MeshBuilder();
            // Cradle plate + thicker trunnion arms (pitch pivot stays at y=0.45).
            b.Box(new Vector3(0f, 0.08f, 0f), new Vector3(1.3f, 0.16f, 0.72f));
            b.Box(new Vector3(-0.56f, 0.42f, 0f), new Vector3(0.22f, 0.82f, 0.84f));
            b.Box(new Vector3(0.56f, 0.42f, 0f), new Vector3(0.22f, 0.82f, 0.84f));
            // Trunnion hub caps with bolt circles and rim rings.
            for (int s = -1; s <= 1; s += 2)
            {
                var side = Matrix4x4.TRS(new Vector3(s * 0.70f, 0.45f, 0f),
                    Quaternion.Euler(0f, 0f, s * -90f), Vector3.one);
                b.Cylinder(side, 0.28f, 0.09f, 24, true);
                b.Torus(side, 0.29f, 0.025f, 20, 6);
                HexBoltRing(b, side, 0.21f, 8, 0.022f, 0.06f, 0.045f);
            }
            // Elevation motor housing with cooling fins.
            b.Box(new Vector3(0f, 0.26f, -0.44f), new Vector3(0.6f, 0.4f, 0.26f));
            for (int i = 0; i < 6; i++)
                b.Box(new Vector3(-0.25f + i * 0.1f, 0.26f, -0.58f), new Vector3(0.03f, 0.34f, 0.05f));
            // Cable loop from the cradle down into the base dome.
            b.Tube(MeshBuilder.Bezier(
                new Vector3(0.30f, 0.16f, -0.40f),
                new Vector3(0.44f, 0.02f, -0.52f),
                new Vector3(0.34f, -0.18f, -0.40f),
                new Vector3(0.16f, -0.30f, -0.20f), 6), 0.035f, 8);
            return b;
        }

        static Matrix4x4 AlongZ(Vector3 pos) =>
            Matrix4x4.TRS(pos, Quaternion.Euler(90f, 0f, 0f), Vector3.one);

        static MeshBuilder TurretBarrelAa()
        {
            var b = new MeshBuilder();
            // Breech + recoil sleeve (nested cylinders that read as a slide).
            b.Box(new Vector3(0f, 0f, -0.05f), new Vector3(0.5f, 0.35f, 0.8f));
            b.Cylinder(AlongZ(new Vector3(0f, 0f, 0.50f)), 0.19f, 0.45f, 24, true);
            b.Cylinder(AlongZ(new Vector3(0f, 0f, 0.85f)), 0.14f, 0.35f, 20, true);
            // Twin lofted shrouds with muzzle brakes (muzzle stays at z ~= 2).
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * 0.14f;
                var spine = new[]
                {
                    new Vector3(x, 0f, 0.60f),
                    new Vector3(x, 0f, 0.95f),
                    new Vector3(x, 0f, 1.25f),
                    new Vector3(x, 0f, 1.55f),
                    new Vector3(x, 0f, 1.78f),
                    new Vector3(x, 0f, 1.92f),
                };
                float[] taper = { 1.25f, 1.0f, 0.95f, 0.90f, 0.86f, 1.05f };
                b.Loft(spine, MeshBuilder.CirclePoints(16, 0.085f), taper, taper);
                b.Cylinder(AlongZ(new Vector3(x, 0f, 1.98f)), 0.115f, 0.16f, 20, true);
                for (int i = 0; i < 4; i++)
                    b.Box(Matrix4x4.TRS(new Vector3(x, 0f, 1.98f),
                        Quaternion.Euler(0f, 0f, 45f + 90f * i), Vector3.one),
                        new Vector3(0.05f, 0.27f, 0.10f));
                // Perforated-jacket cooling rings along the shroud.
                for (int i = 0; i < 3; i++)
                    b.Cylinder(AlongZ(new Vector3(x, 0f, 0.85f + i * 0.30f)),
                               0.105f, 0.05f, 12, false);
            }
            // Ammo drum + feed chute on the right flank.
            b.Cylinder(Matrix4x4.TRS(new Vector3(0.33f, -0.02f, -0.08f),
                Quaternion.Euler(0f, 0f, 90f), Vector3.one), 0.16f, 0.14f, 20, true);
            b.Box(new Vector3(0.28f, 0.05f, 0.22f), new Vector3(0.10f, 0.16f, 0.34f));
            // Cooling fins over the breech + witness bolts on the face plate.
            for (int i = 0; i < 8; i++)
                b.Box(new Vector3(-0.21f + i * 0.06f, 0.20f, -0.05f), new Vector3(0.025f, 0.05f, 0.7f));
            HexBoltRing(b, AlongZ(new Vector3(0f, 0f, 0.32f)), 0.15f, 6, 0.020f, 0.05f, 0f);
            return b;
        }

        static MeshBuilder TurretBarrelPlasma()
        {
            var b = new MeshBuilder();
            b.Box(new Vector3(0f, 0f, -0.15f), new Vector3(0.55f, 0.5f, 0.7f));
            // Recoil sleeve + core barrel.
            b.Cylinder(AlongZ(new Vector3(0f, 0f, 0.35f)), 0.27f, 0.40f, 24, true);
            b.Cylinder(AlongZ(new Vector3(0f, 0f, 0.60f)), 0.22f, 0.30f, 20, true);
            b.Cylinder(AlongZ(new Vector3(0f, 0f, 1.05f)), 0.16f, 1.30f, 20, true);
            // Accelerator coils, tapering toward the emitter.
            for (int i = 0; i < 6; i++)
            {
                float z = 0.62f + i * 0.17f;
                float r = 0.31f - i * 0.014f;
                b.Torus(AlongZ(new Vector3(0f, 0f, z)), r, 0.05f, 24, 8);
            }
            // Twin conduits arcing over the coil stack.
            for (int s = -1; s <= 1; s += 2)
            {
                b.Tube(MeshBuilder.Bezier(
                    new Vector3(s * 0.20f, 0.16f, 0.12f),
                    new Vector3(s * 0.30f, 0.30f, 0.65f),
                    new Vector3(s * 0.30f, 0.30f, 1.15f),
                    new Vector3(s * 0.12f, 0.14f, 1.55f), 7), 0.035f, 8);
            }
            // Emitter head (muzzle stays at z ~= 2).
            b.Cylinder(AlongZ(new Vector3(0f, 0f, 1.72f)), 0.24f, 0.10f, 20, true);
            b.Lathe(AlongZ(new Vector3(0f, 0f, 1.78f)), new[]
            {
                new Vector2(0.21f, 0f),
                new Vector2(0.14f, 0.12f),
                new Vector2(0.16f, 0.16f),
                new Vector2(0.08f, 0.22f),
                new Vector2(0f, 0.22f),
            }, 20);
            return b;
        }

        static MeshBuilder TurretBarrelMortar()
        {
            var b = new MeshBuilder();
            // Breech block + drum with recuperator cylinders above the tube.
            b.Box(new Vector3(0f, 0f, -0.25f), new Vector3(0.7f, 0.6f, 0.5f));
            b.Cylinder(AlongZ(new Vector3(0f, 0f, -0.30f)), 0.36f, 0.40f, 28, true);
            for (int s = -1; s <= 1; s += 2)
                b.Cylinder(AlongZ(new Vector3(s * 0.20f, 0.30f, 0.30f)), 0.07f, 0.90f, 12, true);
            // Stubby reinforced lofted tube.
            var spine = new[]
            {
                new Vector3(0f, 0f, -0.05f),
                new Vector3(0f, 0f, 0.25f),
                new Vector3(0f, 0f, 0.55f),
                new Vector3(0f, 0f, 0.85f),
                new Vector3(0f, 0f, 1.10f),
                new Vector3(0f, 0f, 1.30f),
            };
            float[] taper = { 1.15f, 1.05f, 1.0f, 0.95f, 0.93f, 1.0f };
            b.Loft(spine, MeshBuilder.CirclePoints(18, 0.30f), taper, taper);
            // Reinforcing rings + muzzle collar.
            b.Torus(AlongZ(new Vector3(0f, 0f, 0.30f)), 0.33f, 0.035f, 32, 8);
            b.Torus(AlongZ(new Vector3(0f, 0f, 0.90f)), 0.31f, 0.035f, 32, 8);
            b.Cylinder(AlongZ(new Vector3(0f, 0f, 1.28f)), 0.335f, 0.12f, 24, true);
            HexBoltRing(b, AlongZ(new Vector3(0f, 0f, -0.09f)), 0.30f, 8, 0.025f, 0.05f, 0f);
            return b;
        }

        static MeshBuilder TurretBarrelMissile()
        {
            var b = new MeshBuilder();
            b.Box(new Vector3(0f, 0f, 0f), new Vector3(1.0f, 0.6f, 1.2f));
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    // Recessed launch cell mouth + chamfered lid plate.
                    b.Lathe(AlongZ(new Vector3(sx * 0.25f, sy * 0.15f, 0.58f)), new[]
                    {
                        new Vector2(0.08f, 0f),
                        new Vector2(0.13f, 0.02f),
                        new Vector2(0.13f, 0.11f),
                        new Vector2(0.115f, 0.13f),
                        new Vector2(0.10f, 0.05f),
                    }, 24);
                    b.TrapezoidPrism(Matrix4x4.TRS(
                        new Vector3(sx * 0.25f, sy * 0.15f, 0.60f),
                        Quaternion.Euler(90f, 0f, 0f), Vector3.one),
                        new Vector2(0.24f, 0.24f), new Vector2(0.18f, 0.18f), 0.05f);
                    // Lid hinges toward the pod edge.
                    b.Box(new Vector3(sx * 0.38f, sy * 0.15f, 0.56f), new Vector3(0.06f, 0.05f, 0.10f));
                    b.Box(new Vector3(sx * 0.25f, sy * 0.28f, 0.56f), new Vector3(0.05f, 0.06f, 0.10f));
                }
            }
            // Cable tubes from the pod roof down the back, side armor plates,
            // and a targeting sensor on top.
            for (int s = -1; s <= 1; s += 2)
            {
                b.Tube(MeshBuilder.Bezier(
                    new Vector3(s * 0.30f, 0.32f, -0.30f),
                    new Vector3(s * 0.34f, 0.30f, -0.62f),
                    new Vector3(s * 0.26f, 0.10f, -0.72f),
                    new Vector3(s * 0.16f, -0.06f, -0.66f), 6), 0.03f, 8);
                b.Box(new Vector3(s * 0.53f, 0f, -0.1f), new Vector3(0.06f, 0.5f, 0.9f));
                b.Box(new Vector3(s * 0.53f, 0f, 0.35f), new Vector3(0.05f, 0.44f, 0.06f));
            }
            b.Box(new Vector3(0f, 0.34f, 0.15f), new Vector3(0.16f, 0.10f, 0.22f));
            b.Cylinder(AlongZ(new Vector3(0f, 0.34f, 0.30f)), 0.045f, 0.10f, 10, true);
            HexBoltRing(b, Matrix4x4.TRS(new Vector3(0f, 0.30f, -0.2f),
                Quaternion.identity, Vector3.one), 0.36f, 8, 0.025f, 0.05f, 0f);
            return b;
        }

        static MeshBuilder SensorMast()
        {
            var b = new MeshBuilder();
            b.Cylinder(Matrix4x4.TRS(new Vector3(0f, 3f, 0f), Quaternion.identity, Vector3.one),
                       0.08f, 6f, 10, true);
            b.Box(new Vector3(0f, 6.0f, 0f), new Vector3(0.3f, 0.3f, 0.3f));
            // Tilted dish.
            b.Lathe(Matrix4x4.TRS(new Vector3(0f, 6.3f, 0.1f), Quaternion.Euler(-40f, 0f, 0f), Vector3.one),
                new[]
                {
                    new Vector2(0f, 0f),
                    new Vector2(0.45f, 0.10f),
                    new Vector2(0.70f, 0.30f),
                    new Vector2(0.62f, 0.32f),
                    new Vector2(0.1f, 0.16f),
                    new Vector2(0f, 0.16f),
                }, 20);
            return b;
        }

        static MeshBuilder ForcefieldFrame()
        {
            var b = new MeshBuilder();
            b.Box(new Vector3(-2.2f, 1.75f, 0f), new Vector3(0.4f, 3.5f, 0.4f));
            b.Box(new Vector3(2.2f, 1.75f, 0f), new Vector3(0.4f, 3.5f, 0.4f));
            b.Box(new Vector3(0f, 3.7f, 0f), new Vector3(4.8f, 0.4f, 0.4f));
            b.Box(new Vector3(0f, 0.08f, 0f), new Vector3(4.8f, 0.16f, 0.5f));
            return b;
        }

        // ------------------------------------------------------- v2 greeble helpers

        /// <summary>Ring of hex bolt heads around local Y of m, lifted to height y.</summary>
        static void HexBoltRing(MeshBuilder b, Matrix4x4 m, float ringRadius, int count,
                                float boltRadius, float boltHeight, float y)
        {
            for (int i = 0; i < count; i++)
            {
                float a = i / (float)count * Mathf.PI * 2f;
                var pos = new Vector3(Mathf.Cos(a) * ringRadius, y, Mathf.Sin(a) * ringRadius);
                b.Cylinder(m * Matrix4x4.TRS(pos, Quaternion.identity, Vector3.one),
                           boltRadius, boltHeight, 6, true);
            }
        }

        /// <summary>Radial vane boxes around local Y of m (intake stators, fan hubs).</summary>
        static void RadialVanes(MeshBuilder b, Matrix4x4 m, float radius, int count,
                                Vector3 size, float pitchDeg = 0f)
        {
            for (int i = 0; i < count; i++)
            {
                Quaternion rot = Quaternion.Euler(0f, i / (float)count * 360f, 0f) *
                                 Quaternion.Euler(pitchDeg, 0f, 0f);
                b.Box(m * Matrix4x4.TRS(rot * new Vector3(radius, 0f, 0f), rot, Vector3.one), size);
            }
        }

        /// <summary>Four-nozzle RCS thruster cluster (nozzles radiate in the rot plane).</summary>
        static void RcsCluster(MeshBuilder b, Vector3 pos, Quaternion rot)
        {
            b.Box(Matrix4x4.TRS(pos, rot, Vector3.one), new Vector3(0.16f, 0.06f, 0.16f));
            for (int i = 0; i < 4; i++)
            {
                Quaternion r = rot * Quaternion.Euler(0f, 90f * i, 0f);
                b.Lathe(Matrix4x4.TRS(pos + r * new Vector3(0.09f, 0f, 0f),
                    r * Quaternion.Euler(0f, 0f, -90f), Vector3.one),
                    new[] { new Vector2(0.016f, 0f), new Vector2(0.038f, 0.055f) }, 10);
            }
        }

        /// <summary>Semicircular arch polyline in the XY plane at center.z (frame hoops).</summary>
        static Vector3[] ArchPoints(Vector3 center, float halfWidth, float height, int points)
        {
            var pts = new Vector3[points];
            for (int i = 0; i < points; i++)
            {
                float t = i / (float)(points - 1) * Mathf.PI;
                pts[i] = center + new Vector3(Mathf.Cos(t) * halfWidth, Mathf.Sin(t) * height, 0f);
            }
            return pts;
        }

        // ------------------------------------------------------------- vehicles v2
        //
        // Lofted hulls with airfoil wings and greeble detail. Output mesh names,
        // pivots and physics silhouettes match v1 exactly, so the PrefabForge
        // colliders, muzzle/thrust/exit/seat anchors need no changes. Canopy,
        // cockpit and exhaust are separate meshes (one material slot each) that
        // are authored in hull-local coordinates: parent them at localPosition
        // zero under the vehicle root.

        static MeshBuilder ShrikeHull()
        {
            var b = new MeshBuilder();

            // --- Fuselage: lofted rounded-diamond section, nose +Z (fills the
            //     2 x 1.4 x 7.4 physics box; wings reach the 8.2 m collider span).
            float[] fz  = { 4.18f, 4.00f, 3.62f, 3.16f, 2.58f, 2.00f, 1.40f, 0.80f, 0.20f,
                            -0.40f, -1.00f, -1.60f, -2.20f, -2.70f, -3.10f, -3.40f, -3.65f };
            float[] fy  = { -0.34f, -0.33f, -0.32f, -0.30f, -0.27f, -0.24f, -0.22f, -0.21f, -0.21f,
                            -0.22f, -0.24f, -0.26f, -0.28f, -0.30f, -0.31f, -0.32f, -0.31f };
            float[] fsx = { 0.10f, 0.24f, 0.43f, 0.64f, 0.82f, 0.96f, 1.07f, 1.14f, 1.18f,
                            1.16f, 1.09f, 0.98f, 0.85f, 0.71f, 0.57f, 0.44f, 0.31f };
            float[] fsy = { 0.08f, 0.18f, 0.32f, 0.47f, 0.60f, 0.71f, 0.79f, 0.84f, 0.87f,
                            0.86f, 0.82f, 0.75f, 0.65f, 0.55f, 0.46f, 0.37f, 0.30f };
            var fuse = new Vector3[fz.Length];
            for (int i = 0; i < fz.Length; i++) fuse[i] = new Vector3(0f, fy[i], fz[i]);
            // A coarse, square-biased section is intentional. The previous 56-sided
            // rounded loft read like a smooth aerospace shell; Tribes vehicles want
            // visibly fabricated facets and hard chine breaks.
            b.Loft(fuse, MeshBuilder.SuperEllipsePoints(16, 1.05f, 0.82f, 4.8f), fsx, fsy);

            for (int s = -1; s <= 1; s += 2)
            {
                // --- Wings: swept airfoil inner + outer panels (tips at x = ±4.15).
                b.Airfoil(Matrix4x4.TRS(new Vector3(s * 0.85f, 0.05f, -0.15f),
                    Quaternion.identity, Vector3.one), 2.6f, 1.7f, s * 2.05f, 24f, 0.15f);
                b.Airfoil(Matrix4x4.TRS(new Vector3(s * 2.90f, 0.05f, -1.06f),
                    Quaternion.identity, Vector3.one), 1.7f, 0.85f, s * 1.25f, 30f, 0.12f);
                // Elevon + aileron slabs on the trailing edges.
                b.Box(Matrix4x4.TRS(new Vector3(s * 1.95f, 0.05f, -1.80f),
                    Quaternion.Euler(0f, -s * 24f, 0f), Vector3.one), new Vector3(1.7f, 0.08f, 0.45f));
                b.Box(Matrix4x4.TRS(new Vector3(s * 3.45f, 0.05f, -2.35f),
                    Quaternion.Euler(0f, -s * 30f, 0f), Vector3.one), new Vector3(1.0f, 0.065f, 0.35f));
                // Fence at the panel joint + wingtip pod + nav light.
                b.Box(new Vector3(s * 2.90f, 0.12f, -1.10f), new Vector3(0.04f, 0.18f, 1.3f));
                b.Lathe(AlongZ(new Vector3(s * 4.05f, 0.05f, -2.50f)), new[]
                {
                    new Vector2(0f, 0f),
                    new Vector2(0.10f, 0.12f),
                    new Vector2(0.14f, 0.55f),
                    new Vector2(0.14f, 1.00f),
                    new Vector2(0.08f, 1.32f),
                    new Vector2(0f, 1.42f),
                }, 16);
                b.Octahedron(new Vector3(s * 4.05f, 0.05f, -1.02f), 0.05f);
                // Underwing hardpoint pylon.
                b.TrapezoidPrism(Matrix4x4.TRS(new Vector3(s * 2.0f, -0.02f, -0.75f),
                    Quaternion.Euler(180f, 0f, 0f), Vector3.one),
                    new Vector2(0.16f, 0.85f), new Vector2(0.10f, 0.6f), 0.16f);

                // --- Intake nacelles (guns fire from their cores: muzzle anchors
                //     sit at (±1.4, -0.15, 2.3), thrust FX at (±1.4, -0.15, -2.2)).
                float nx = s * 1.4f;
                var nm = Matrix4x4.TRS(new Vector3(nx, -0.15f, -2.15f),
                    Quaternion.Euler(90f, 0f, 0f), Vector3.one);
                b.Lathe(nm, new[]
                {
                    new Vector2(0.12f, 0.00f),
                    new Vector2(0.30f, 0.06f),
                    new Vector2(0.40f, 0.28f),
                    new Vector2(0.45f, 0.80f),
                    new Vector2(0.46f, 1.35f),
                    new Vector2(0.46f, 1.85f),
                    new Vector2(0.48f, 2.15f),
                    new Vector2(0.50f, 2.40f),
                    new Vector2(0.46f, 2.55f),   // lip front
                    new Vector2(0.38f, 2.50f),   // inner lip
                    new Vector2(0.33f, 2.25f),
                    new Vector2(0.30f, 1.95f),
                    new Vector2(0.16f, 1.62f),   // duct bulkhead
                    new Vector2(0.00f, 1.60f),
                }, 16);
                // Intake lip ring, hub cone, stator vanes, strap rings, lip studs.
                b.Torus(AlongZ(new Vector3(nx, -0.15f, 0.42f)), 0.47f, 0.035f, 16, 4);
                b.Lathe(AlongZ(new Vector3(nx, -0.15f, -0.55f)), new[]
                {
                    new Vector2(0.16f, 0f),
                    new Vector2(0.13f, 0.28f),
                    new Vector2(0.075f, 0.50f),
                }, 20);
                RadialVanes(b, AlongZ(new Vector3(nx, -0.15f, -0.30f)), 0.27f, 6,
                            new Vector3(0.24f, 0.34f, 0.03f));
                b.Cylinder(AlongZ(new Vector3(nx, -0.15f, -0.70f)), 0.485f, 0.09f, 12, false);
                b.Cylinder(AlongZ(new Vector3(nx, -0.15f, -1.50f)), 0.485f, 0.09f, 12, false);
                HexBoltRing(b, AlongZ(new Vector3(nx, -0.15f, 0.30f)), 0.42f, 10, 0.022f, 0.05f, 0f);
                // Chin cannon running through the duct to the muzzle anchor.
                b.Cylinder(AlongZ(new Vector3(nx, -0.15f, 1.45f)), 0.06f, 1.70f, 12, true);
                b.Cylinder(AlongZ(new Vector3(nx, -0.15f, 2.22f)), 0.085f, 0.10f, 12, true);
                // Pylon strapping the nacelle to the fuselage.
                b.Box(new Vector3(s * 1.05f, -0.15f, -0.95f), new Vector3(0.75f, 0.22f, 1.25f));
                // Nacelle-to-hull cable pair.
                for (int c = 0; c < 2; c++)
                {
                    float cz = -1.35f - c * 0.35f;
                    b.Tube(MeshBuilder.Bezier(
                        new Vector3(s * 0.85f, 0.05f, cz),
                        new Vector3(s * 1.05f, 0.14f, cz),
                        new Vector3(s * 1.25f, 0.14f, cz),
                        new Vector3(nx, 0.28f, cz), 6), 0.032f, 8);
                }
            }

            // --- Tail group: swept fin + canted stabilizers, rudder slab.
            b.Airfoil(Matrix4x4.TRS(new Vector3(0f, 0.35f, -2.45f),
                Quaternion.Euler(0f, 0f, 90f), Vector3.one), 1.5f, 0.65f, 1.35f, 38f, 0.08f);
            b.Airfoil(Matrix4x4.TRS(new Vector3(0.25f, 0.20f, -2.65f),
                Quaternion.Euler(0f, 0f, 55f), Vector3.one), 1.1f, 0.5f, 1.15f, 35f, 0.09f);
            b.Airfoil(Matrix4x4.TRS(new Vector3(-0.25f, 0.20f, -2.65f),
                Quaternion.Euler(0f, 0f, 125f), Vector3.one), 1.1f, 0.5f, 1.15f, 35f, 0.09f);
            b.Box(Matrix4x4.TRS(new Vector3(0f, 1.35f, -3.70f),
                Quaternion.Euler(24f, 0f, 0f), Vector3.one), new Vector3(0.05f, 0.75f, 0.34f));

            // --- Landing skids: curved tubes + struts under the fuselage.
            for (int s = -1; s <= 1; s += 2)
            {
                b.Tube(MeshBuilder.Bezier(
                    new Vector3(s * 0.72f, -0.90f, 1.75f),
                    new Vector3(s * 0.72f, -1.25f, 1.05f),
                    new Vector3(s * 0.72f, -1.25f, -1.15f),
                    new Vector3(s * 0.72f, -0.92f, -2.05f), 9), 0.085f, 12);
                b.Cylinder(Matrix4x4.TRS(new Vector3(s * 0.70f, -0.85f, 0.85f),
                    Quaternion.Euler(14f * s, 0f, 0f), Vector3.one), 0.05f, 0.55f, 8, true);
                b.Cylinder(Matrix4x4.TRS(new Vector3(s * 0.70f, -0.85f, -1.05f),
                    Quaternion.Euler(-14f * s, 0f, 0f), Vector3.one), 0.05f, 0.55f, 8, true);
            }

            // --- Dorsal spine hump behind the canopy.
            b.Tube(MeshBuilder.Bezier(
                new Vector3(0f, 0.38f, 0.25f),
                new Vector3(0f, 0.52f, -0.75f),
                new Vector3(0f, 0.50f, -1.65f),
                new Vector3(0f, 0.28f, -2.45f), 8), 0.12f, 12);

            // --- Nose greebles: chin sensor dome + pitot.
            b.Lathe(Matrix4x4.TRS(new Vector3(0f, -0.62f, 3.05f), Quaternion.Euler(180f, 0f, 0f),
                Vector3.one), new[]
            {
                new Vector2(0.20f, 0f),
                new Vector2(0.17f, 0.10f),
                new Vector2(0.09f, 0.16f),
                new Vector2(0f, 0.18f),
            }, 20);
            b.Cylinder(AlongZ(new Vector3(0f, -0.28f, 4.24f)), 0.024f, 0.26f, 8, true);

            // --- RCS clusters, panel plates, antennas, formation lights.
            RcsCluster(b, new Vector3(0f, -0.05f, 3.60f), Quaternion.Euler(0f, 0f, 90f));
            RcsCluster(b, new Vector3(0.72f, -0.10f, -2.35f), Quaternion.Euler(0f, 0f, 90f));
            RcsCluster(b, new Vector3(-0.72f, -0.10f, -2.35f), Quaternion.Euler(0f, 0f, 90f));
            RcsCluster(b, new Vector3(0f, 0.30f, -3.05f), Quaternion.identity);
            for (int i = 0; i < 5; i++)
            {
                float z = 0.1f - i * 0.62f;
                b.Box(new Vector3(0f, 0.40f - i * 0.02f, z), new Vector3(0.55f, 0.02f, 0.5f));
                b.Box(new Vector3(1.02f - i * 0.05f, -0.35f, z), new Vector3(0.04f, 0.38f, 0.5f));
                b.Box(new Vector3(-1.02f + i * 0.05f, -0.35f, z), new Vector3(0.04f, 0.38f, 0.5f));
            }
            for (int i = 0; i < 2; i++)
            {
                float z = -1.4f - i * 0.5f;
                b.Cylinder(Matrix4x4.TRS(new Vector3(0.18f - i * 0.36f, 0.52f, z),
                    Quaternion.identity, Vector3.one), 0.015f, 0.42f, 8, true);
                b.Octahedron(new Vector3(0.18f - i * 0.36f, 0.76f, z), 0.03f);
            }
            b.Octahedron(new Vector3(0f, -0.42f, 4.30f), 0.04f);
            b.Octahedron(new Vector3(0f, 0.42f, -3.55f), 0.04f);
            return b;
        }

        /// <summary>
        /// Layered Shrike armour kept in a second mesh/material slot. Broad cheek
        /// plates, raised spine blocks and blade-like wing caps turn the underlying
        /// flyer into a visibly assembled war machine rather than a single smooth skin.
        /// </summary>


        static MeshBuilder ShrikeCanopy()
        {
            var b = new MeshBuilder();
            // Squashed teardrop bubble over the cockpit tub (rim sits on the
            // fuselage deck at y ~= 0.42, z 0.34..2.36). Outer + inner shells so
            // the glass reads from the pilot seat as well.
            var m = Matrix4x4.TRS(new Vector3(0f, 0.42f, 1.35f), Quaternion.identity,
                                  new Vector3(0.62f, 1.0f, 1.35f));
            var outer = new[]
            {
                new Vector2(0.75f, 0.00f),
                new Vector2(0.73f, 0.10f),
                new Vector2(0.66f, 0.28f),
                new Vector2(0.53f, 0.45f),
                new Vector2(0.35f, 0.58f),
                new Vector2(0.15f, 0.66f),
                new Vector2(0f, 0.68f),
            };
            b.Lathe(m, outer, 28);
            var inner = new Vector2[outer.Length];
            for (int i = 0; i < outer.Length; i++)
                inner[outer.Length - 1 - i] = new Vector2(
                    Mathf.Max(0f, outer[i].x - 0.045f), outer[i].y - 0.03f);
            b.Lathe(m, inner, 28);
            return b;
        }

        static MeshBuilder ShrikeCockpit()
        {
            var b = new MeshBuilder();
            // Open-topped tub so the fuselage interior never shows raw backfaces.
            b.Box(new Vector3(0f, 0.02f, 1.20f), new Vector3(1.00f, 0.06f, 2.10f));
            b.Box(new Vector3(-0.49f, 0.30f, 1.20f), new Vector3(0.05f, 0.52f, 2.10f));
            b.Box(new Vector3(0.49f, 0.30f, 1.20f), new Vector3(0.05f, 0.52f, 2.10f));
            b.Box(new Vector3(0f, 0.32f, 0.18f), new Vector3(1.00f, 0.60f, 0.06f));
            b.Box(new Vector3(0f, 0.30f, 2.22f), new Vector3(0.90f, 0.56f, 0.06f));
            // Dashboard + glare shield + raised instrument screens, all visible
            // from the SeatAnchor at (0, 0.5, 0.9).
            var dash = Matrix4x4.TRS(new Vector3(0f, 0.60f, 1.86f),
                Quaternion.Euler(-28f, 0f, 0f), Vector3.one);
            b.Box(dash, new Vector3(0.84f, 0.32f, 0.30f));
            b.Box(new Vector3(0f, 0.78f, 1.70f), new Vector3(0.72f, 0.05f, 0.42f));
            b.Box(dash * Matrix4x4.TRS(new Vector3(0f, 0.02f, -0.17f),
                Quaternion.identity, Vector3.one), new Vector3(0.34f, 0.22f, 0.03f));
            b.Box(dash * Matrix4x4.TRS(new Vector3(-0.27f, 0f, -0.17f),
                Quaternion.identity, Vector3.one), new Vector3(0.16f, 0.14f, 0.03f));
            b.Box(dash * Matrix4x4.TRS(new Vector3(0.27f, 0f, -0.17f),
                Quaternion.identity, Vector3.one), new Vector3(0.16f, 0.14f, 0.03f));
            // HUD combiner frame on the glare shield.
            b.Box(new Vector3(0f, 0.90f, 1.62f), new Vector3(0.30f, 0.02f, 0.03f));
            b.Box(Matrix4x4.TRS(new Vector3(0f, 0.98f, 1.60f),
                Quaternion.Euler(-15f, 0f, 0f), Vector3.one), new Vector3(0.28f, 0.16f, 0.015f));
            // Center console, stick, throttle, pedals.
            b.Box(new Vector3(0f, 0.28f, 1.32f), new Vector3(0.24f, 0.32f, 0.75f));
            b.Cylinder(Matrix4x4.TRS(new Vector3(0f, 0.56f, 1.30f),
                Quaternion.identity, Vector3.one), 0.025f, 0.28f, 8, true);
            b.Box(new Vector3(0f, 0.72f, 1.30f), new Vector3(0.05f, 0.11f, 0.05f));
            b.Box(new Vector3(-0.38f, 0.46f, 1.05f), new Vector3(0.10f, 0.07f, 0.26f));
            b.Box(new Vector3(-0.38f, 0.53f, 1.12f), new Vector3(0.06f, 0.07f, 0.06f));
            for (int s = -1; s <= 1; s += 2)
                b.Box(Matrix4x4.TRS(new Vector3(s * 0.15f, 0.16f, 2.02f),
                    Quaternion.Euler(-40f, 0f, 0f), Vector3.one), new Vector3(0.13f, 0.18f, 0.03f));
            // Pilot seat with bolsters, headrest, harness straps.
            b.Box(new Vector3(0f, 0.30f, 0.58f), new Vector3(0.54f, 0.10f, 0.58f));
            b.Box(new Vector3(0f, 0.37f, 0.58f), new Vector3(0.46f, 0.06f, 0.50f));
            b.Box(Matrix4x4.TRS(new Vector3(0f, 0.72f, 0.32f),
                Quaternion.Euler(12f, 0f, 0f), Vector3.one), new Vector3(0.54f, 0.85f, 0.10f));
            b.Box(new Vector3(0f, 1.16f, 0.26f), new Vector3(0.30f, 0.22f, 0.09f));
            b.Box(new Vector3(-0.25f, 0.44f, 0.58f), new Vector3(0.06f, 0.16f, 0.50f));
            b.Box(new Vector3(0.25f, 0.44f, 0.58f), new Vector3(0.06f, 0.16f, 0.50f));
            b.Box(Matrix4x4.TRS(new Vector3(-0.12f, 0.78f, 0.375f),
                Quaternion.Euler(12f, 0f, 0f), Vector3.one), new Vector3(0.07f, 0.70f, 0.02f));
            b.Box(Matrix4x4.TRS(new Vector3(0.12f, 0.78f, 0.375f),
                Quaternion.Euler(12f, 0f, 0f), Vector3.one), new Vector3(0.07f, 0.70f, 0.02f));
            // Canopy frame hoops + side rails (matches the canopy rim ellipse).
            b.Tube(ArchPoints(new Vector3(0f, 0.42f, 2.10f), 0.27f, 0.37f, 9), 0.035f, 8);
            b.Tube(ArchPoints(new Vector3(0f, 0.42f, 1.35f), 0.465f, 0.66f, 9), 0.035f, 8);
            b.Tube(ArchPoints(new Vector3(0f, 0.42f, 0.55f), 0.41f, 0.56f, 9), 0.035f, 8);
            for (int s = -1; s <= 1; s += 2)
                b.Tube(new[]
                {
                    new Vector3(s * 0.40f, 0.45f, 0.50f),
                    new Vector3(s * 0.46f, 0.44f, 1.35f),
                    new Vector3(s * 0.30f, 0.44f, 2.05f),
                }, 0.03f, 8);
            return b;
        }

        static MeshBuilder ShrikeExhaust()
        {
            var b = new MeshBuilder();
            // Emissive nozzle group behind each nacelle (thrust FX anchors sit at
            // (±1.4, -0.15, -2.2)). Assign an emissive material to the whole slot.
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * 1.4f;
                b.Cylinder(AlongZ(new Vector3(x, -0.15f, -2.16f)), 0.30f, 0.05f, 24, true);
                b.Lathe(AlongZ(new Vector3(x, -0.15f, -2.58f)), new[]
                {
                    new Vector2(0.32f, 0.00f),   // bell mouth (rear)
                    new Vector2(0.26f, 0.20f),
                    new Vector2(0.12f, 0.36f),   // meets the nacelle tail hub
                }, 24);
                b.Torus(AlongZ(new Vector3(x, -0.15f, -2.33f)), 0.325f, 0.022f, 20, 6);
            }
            return b;
        }

        static MeshBuilder HavocHull()
        {
            var b = new MeshBuilder();

            // --- Central hull: chamfered-slab loft, nose +Z (fills the
            //     7.4 x 3 x 13 physics box; sponson pods match the nacelle boxes).
            float[] hz  = { 6.90f, 6.50f, 5.90f, 5.10f, 4.20f, 3.20f, 2.20f, 1.10f, 0.00f,
                            -1.10f, -2.20f, -3.20f, -4.20f, -5.00f, -5.70f, -6.20f, -6.55f };
            float[] hy  = { 1.35f, 1.42f, 1.48f, 1.52f, 1.55f, 1.57f, 1.58f, 1.58f, 1.58f,
                            1.57f, 1.56f, 1.54f, 1.52f, 1.50f, 1.50f, 1.52f, 1.56f };
            float[] hsx = { 0.80f, 1.35f, 1.90f, 2.40f, 2.80f, 3.05f, 3.15f, 3.15f, 3.15f,
                            3.12f, 3.05f, 2.90f, 2.65f, 2.30f, 1.85f, 1.35f, 0.80f };
            float[] hsy = { 0.45f, 0.75f, 1.00f, 1.20f, 1.35f, 1.45f, 1.50f, 1.52f, 1.52f,
                            1.50f, 1.47f, 1.42f, 1.33f, 1.20f, 1.00f, 0.78f, 0.50f };
            var hull = new Vector3[hz.Length];
            for (int i = 0; i < hz.Length; i++) hull[i] = new Vector3(0f, hy[i], hz[i]);
            b.Loft(hull, MeshBuilder.SuperEllipsePoints(16, 1f, 1f, 5.2f), hsx, hsy);

            // --- Side sponson booms carrying the four lift pods.
            float[] sz = { 5.6f, 4.9f, 3.8f, 2.4f, 0.8f, -0.8f, -2.4f, -3.8f, -4.9f, -5.6f };
            float[] ss = { 0.50f, 0.80f, 0.95f, 1f, 1f, 1f, 1f, 0.95f, 0.80f, 0.50f };
            for (int s = -1; s <= 1; s += 2)
            {
                var boom = new Vector3[sz.Length];
                for (int i = 0; i < sz.Length; i++) boom[i] = new Vector3(s * 3.6f, 0.70f, sz[i]);
                b.Loft(boom, MeshBuilder.SuperEllipsePoints(24, 0.75f, 0.62f, 2.8f), ss, ss);
                // Cross-brace wing stubs tying the booms into the hull.
                b.Airfoil(Matrix4x4.TRS(new Vector3(s * 2.6f, 1.15f, 1.6f),
                    Quaternion.identity, Vector3.one), 1.6f, 1.3f, s * 1.1f, 6f, 0.16f);
                b.Airfoil(Matrix4x4.TRS(new Vector3(s * 2.6f, 1.15f, -2.6f),
                    Quaternion.identity, Vector3.one), 1.6f, 1.3f, s * 1.1f, 6f, 0.16f);
            }

            // --- Four ducted lift pods (over the v1 fan positions ±3.6, ±4.8).
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int szn = -1; szn <= 1; szn += 2)
                {
                    var pm = Matrix4x4.TRS(new Vector3(sx * 3.6f, 0.70f, szn * 4.8f),
                        Quaternion.identity, Vector3.one);
                    b.Lathe(pm, new[]
                    {
                        new Vector2(0.00f, 0.00f),
                        new Vector2(0.55f, 0.00f),
                        new Vector2(0.80f, 0.10f),
                        new Vector2(0.98f, 0.30f),
                        new Vector2(1.05f, 0.60f),
                        new Vector2(1.05f, 0.95f),
                        new Vector2(1.00f, 1.18f),
                        new Vector2(0.92f, 1.30f),
                        new Vector2(0.84f, 1.34f),   // outer rim
                        new Vector2(0.75f, 1.24f),   // inner lip
                        new Vector2(0.72f, 0.95f),
                        new Vector2(0.72f, 0.60f),
                        new Vector2(0.45f, 0.32f),
                        new Vector2(0.22f, 0.28f),
                        new Vector2(0.00f, 0.27f),
                    }, 20);
                    // Spinner cone, pitched fan blades, rim ring + bolt studs.
                    b.Lathe(pm, new[]
                    {
                        new Vector2(0.24f, 0.30f),
                        new Vector2(0.13f, 0.60f),
                        new Vector2(0f, 0.78f),
                    }, 32);
                    RadialVanes(b, pm * Matrix4x4.TRS(new Vector3(0f, 0.52f, 0f),
                        Quaternion.identity, Vector3.one), 0.44f, 12,
                        new Vector3(0.50f, 0.025f, 0.14f), 20f);
                    b.Torus(pm * Matrix4x4.TRS(new Vector3(0f, 1.34f, 0f),
                        Quaternion.identity, Vector3.one), 0.88f, 0.065f, 20, 4);
                    HexBoltRing(b, pm, 0.80f, 12, 0.03f, 0.05f, 1.34f);
                }
            }

            // --- Greenhouse cockpit frame over the crew deck (interior detail is
            //     the separate havoc_cockpit mesh; frames left open to show it).
            b.Box(new Vector3(0f, 3.10f, 4.40f), new Vector3(2.5f, 0.55f, 2.2f));   // sill deck
            for (int s = -1; s <= 1; s += 2)
            {
                b.Box(Matrix4x4.TRS(new Vector3(s * 1.18f, 3.70f, 5.30f),
                    Quaternion.Euler(32f, 0f, 0f), Vector3.one), new Vector3(0.09f, 0.95f, 0.09f));
                b.Box(new Vector3(s * 1.18f, 3.70f, 3.35f), new Vector3(0.09f, 0.85f, 0.09f));
                b.Box(new Vector3(s * 1.18f, 4.10f, 4.35f), new Vector3(0.08f, 0.08f, 1.65f));
            }
            b.Box(new Vector3(0f, 4.12f, 5.05f), new Vector3(2.42f, 0.08f, 0.08f)); // header
            b.Box(new Vector3(0f, 4.12f, 3.35f), new Vector3(2.42f, 0.08f, 0.08f)); // rear header
            b.Box(new Vector3(0f, 4.14f, 4.20f), new Vector3(2.35f, 0.06f, 1.60f)); // roof panel

            // --- Twin tail booms with fins + spanning stabilizer.
            for (int s = -1; s <= 1; s += 2)
            {
                b.Tube(MeshBuilder.Bezier(
                    new Vector3(s * 1.6f, 2.45f, -4.40f),
                    new Vector3(s * 1.6f, 2.70f, -5.30f),
                    new Vector3(s * 1.6f, 2.95f, -5.90f),
                    new Vector3(s * 1.6f, 3.10f, -6.45f), 6), 0.26f, 16);
                b.Airfoil(Matrix4x4.TRS(new Vector3(s * 1.6f, 3.05f, -5.90f),
                    Quaternion.Euler(0f, 0f, 90f), Vector3.one), 1.2f, 0.55f, 1.5f, 25f, 0.09f);
                b.Box(Matrix4x4.TRS(new Vector3(s * 1.6f, 4.15f, -6.85f),
                    Quaternion.Euler(14f, 0f, 0f), Vector3.one), new Vector3(0.05f, 0.8f, 0.3f));
            }
            b.Airfoil(Matrix4x4.TRS(new Vector3(-1.6f, 3.35f, -6.05f),
                Quaternion.identity, Vector3.one), 0.9f, 0.9f, 3.2f, 0f, 0.14f);
            b.Box(new Vector3(0f, 3.35f, -6.55f), new Vector3(2.9f, 0.05f, 0.28f)); // elevator

            // --- Belly bomb bay: recessed doors, rails, ribs (bay anchor at
            //     (0, -0.7, 0) in the prefab).
            b.Box(new Vector3(-1.32f, 0.02f, 0f), new Vector3(0.12f, 0.10f, 4.6f));
            b.Box(new Vector3(1.32f, 0.02f, 0f), new Vector3(0.12f, 0.10f, 4.6f));
            b.Box(new Vector3(-0.64f, 0.06f, 0f), new Vector3(1.22f, 0.07f, 4.45f));
            b.Box(new Vector3(0.64f, 0.06f, 0f), new Vector3(1.22f, 0.07f, 4.45f));
            for (int i = -1; i <= 1; i++)
                b.Box(new Vector3(0f, 0.03f, i * 2.05f), new Vector3(2.62f, 0.08f, 0.12f));
            for (int i = 0; i < 4; i++)
                b.Box(new Vector3(i < 2 ? -1.28f : 1.28f, 0.10f, (i % 2 == 0 ? 1f : -1f) * 1.2f),
                      new Vector3(0.08f, 0.06f, 0.30f));

            // --- Landing skids under the sponsons.
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int szn = -1; szn <= 1; szn += 2)
                {
                    float x = sx * 2.85f, z = szn * 3.4f;
                    b.Tube(MeshBuilder.Bezier(
                        new Vector3(x, 0.45f, z + 1.35f),
                        new Vector3(x, 0.02f, z + 0.75f),
                        new Vector3(x, 0.02f, z - 0.75f),
                        new Vector3(x, 0.45f, z - 1.35f), 8), 0.11f, 16);
                    b.Cylinder(Matrix4x4.TRS(new Vector3((sx * 3.1f + x) * 0.5f, 0.45f, z),
                        Quaternion.Euler(0f, 0f, sx * 35f), Vector3.one), 0.06f, 0.75f, 8, true);
                    b.Cylinder(Matrix4x4.TRS(new Vector3((sx * 3.1f + x) * 0.5f, 0.75f, z),
                        Quaternion.Euler(0f, 0f, sx * -25f), Vector3.one), 0.06f, 0.75f, 8, true);
                }
            }

            // --- Chin sensor/gun turret under the nose.
            b.Lathe(Matrix4x4.TRS(new Vector3(0f, 0.52f, 5.15f), Quaternion.Euler(180f, 0f, 0f),
                Vector3.one), new[]
            {
                new Vector2(0.42f, 0f),
                new Vector2(0.40f, 0.14f),
                new Vector2(0.30f, 0.26f),
                new Vector2(0.15f, 0.32f),
                new Vector2(0f, 0.34f),
            }, 24);
            for (int s = -1; s <= 1; s += 2)
                b.Cylinder(AlongZ(new Vector3(s * 0.11f, 0.30f, 5.55f)), 0.045f, 0.5f, 10, true);

            // --- Roof furniture: pipe runs, intake scoops, vents, winch, ramp.
            float[] px = { -0.85f, -0.30f, 0.30f, 0.85f };
            for (int i = 0; i < px.Length; i++)
            {
                b.Tube(MeshBuilder.Bezier(
                    new Vector3(px[i], 3.10f, 3.60f),
                    new Vector3(px[i], 3.22f, 1.40f),
                    new Vector3(px[i], 3.22f, -1.40f),
                    new Vector3(px[i], 3.06f, -3.60f), 12), 0.09f, 12);
            }
            for (int i = -1; i <= 1; i++)
                b.Box(new Vector3(0f, 3.16f, i * 2.2f), new Vector3(2.0f, 0.10f, 0.24f)); // saddles
            for (int s = -1; s <= 1; s += 2)
            {
                var scoop = new[]
                {
                    new Vector3(s * 1.75f, 2.95f, 2.9f),
                    new Vector3(s * 1.75f, 3.05f, 2.3f),
                    new Vector3(s * 1.75f, 3.08f, 1.6f),
                    new Vector3(s * 1.75f, 3.00f, 1.0f),
                };
                float[] scoopS = { 0.55f, 1f, 1f, 0.8f };
                b.Loft(scoop, MeshBuilder.SuperEllipsePoints(14, 0.34f, 0.22f, 2.6f), scoopS, scoopS);
                for (int i = 0; i < 4; i++)
                    b.Box(Matrix4x4.TRS(new Vector3(s * 2.6f, 2.35f + i * 0.12f, -2.6f),
                        Quaternion.Euler(0f, 0f, s * 24f), Vector3.one), new Vector3(0.42f, 0.03f, 0.5f));
            }
            b.Cylinder(Matrix4x4.TRS(new Vector3(0f, 3.30f, -4.3f),
                Quaternion.Euler(0f, 0f, 90f), Vector3.one), 0.16f, 0.6f, 16, true);
            b.Box(new Vector3(0f, 3.12f, -4.3f), new Vector3(0.8f, 0.16f, 0.5f));
            b.Box(Matrix4x4.TRS(new Vector3(0f, 1.35f, -6.55f),
                Quaternion.Euler(-38f, 0f, 0f), Vector3.one), new Vector3(2.4f, 2.2f, 0.10f));
            for (int i = 0; i < 4; i++)
                b.Box(Matrix4x4.TRS(new Vector3(-0.9f + i * 0.6f, 1.35f, -6.60f),
                    Quaternion.Euler(-38f, 0f, 0f), Vector3.one), new Vector3(0.28f, 2.0f, 0.04f));

            // --- Chine bolt rows, flank plates, antennas, formation lights.
            for (int s = -1; s <= 1; s += 2)
            {
                for (int i = 0; i < 14; i++)
                {
                    float z = 3.9f - i * 0.6f;
                    b.Cylinder(Matrix4x4.TRS(new Vector3(s * 2.99f, 2.42f, z),
                        Quaternion.Euler(0f, 0f, s * 90f), Vector3.one), 0.035f, 0.05f, 6, true);
                    b.Cylinder(Matrix4x4.TRS(new Vector3(s * 3.02f, 1.05f, z),
                        Quaternion.Euler(0f, 0f, s * 90f), Vector3.one), 0.035f, 0.05f, 6, true);
                }
                for (int i = 0; i < 6; i++)
                    b.Box(new Vector3(s * 3.12f, 1.75f, 3.2f - i * 1.25f),
                          new Vector3(0.05f, 0.7f, 0.9f));
            }
            for (int i = 0; i < 8; i++)
                b.Box(new Vector3(-1.4f + (i % 4) * 0.93f, 3.13f, i < 4 ? 2.9f : -2.9f),
                      new Vector3(0.6f, 0.02f, 0.7f));
            for (int i = 0; i < 2; i++)
            {
                float x = i == 0 ? -1.9f : 1.9f;
                b.Cylinder(Matrix4x4.TRS(new Vector3(x, 3.5f, -3.9f),
                    Quaternion.identity, Vector3.one), 0.03f, 0.85f, 8, true);
                b.Octahedron(new Vector3(x, 3.98f, -3.9f), 0.05f);
            }
            b.Octahedron(new Vector3(0f, 1.4f, 6.95f), 0.06f);
            b.Octahedron(new Vector3(-4.35f, 0.7f, 0f), 0.05f);
            b.Octahedron(new Vector3(4.35f, 0.7f, 0f), 0.05f);
            b.Octahedron(new Vector3(0f, 4.5f, -6.85f), 0.05f);
            return b;
        }

        /// <summary>
        /// Havoc applique armour and tribal silhouette kit: massive slab shoulders,
        /// asymmetric deck plates, exposed cage ribs and blunt prow/tail teeth.
        /// </summary>


        /// <summary>A reusable low-sided, gimballed jet bell with visible vanes.</summary>
        static MeshBuilder VehicleJetNozzle()
        {
            var b = new MeshBuilder();
            b.Lathe(AlongZ(new Vector3(0f, 0f, -0.48f)), new[]
            {
                new Vector2(0.46f, 0.00f),
                new Vector2(0.52f, 0.10f),
                new Vector2(0.45f, 0.24f),
                new Vector2(0.34f, 0.42f),
                new Vector2(0.28f, 0.56f),
            }, 12);
            b.Torus(AlongZ(new Vector3(0f, 0f, -0.44f)), 0.49f, 0.055f, 12, 4);
            b.Cylinder(AlongZ(new Vector3(0f, 0f, 0.04f)), 0.30f, 0.10f, 12, true);
            RadialVanes(b, AlongZ(new Vector3(0f, 0f, -0.06f)), 0.25f, 6,
                new Vector3(0.22f, 0.28f, 0.035f), 18f);
            HexBoltRing(b, AlongZ(new Vector3(0f, 0f, -0.44f)),
                0.45f, 8, 0.035f, 0.07f, 0f);
            return b;
        }

        static MeshBuilder HavocCockpit()
        {
            var b = new MeshBuilder();
            // Two-seat flight deck inside the greenhouse (SeatAnchor (0, 3.3, 4.4);
            // passenger seats sit further back at (±2.4, 3.1, 0)).
            b.Box(new Vector3(0f, 2.92f, 4.40f), new Vector3(2.30f, 0.08f, 2.10f)); // deck
            b.Box(new Vector3(0f, 3.30f, 3.38f), new Vector3(2.30f, 0.85f, 0.08f)); // rear bulkhead
            b.Box(new Vector3(-0.85f, 3.30f, 3.38f), new Vector3(0.10f, 0.85f, 0.14f));
            b.Box(new Vector3(0.85f, 3.30f, 3.38f), new Vector3(0.10f, 0.85f, 0.14f));
            // Wide dashboard + cowl + five screens.
            var dash = Matrix4x4.TRS(new Vector3(0f, 3.44f, 5.22f),
                Quaternion.Euler(-25f, 0f, 0f), Vector3.one);
            b.Box(dash, new Vector3(2.00f, 0.34f, 0.30f));
            b.Box(new Vector3(0f, 3.62f, 5.05f), new Vector3(2.05f, 0.05f, 0.45f));
            for (int i = -2; i <= 2; i++)
                b.Box(dash * Matrix4x4.TRS(new Vector3(i * 0.38f, 0.01f, -0.17f),
                    Quaternion.identity, Vector3.one),
                    new Vector3(i == 0 ? 0.30f : 0.24f, i == 0 ? 0.22f : 0.16f, 0.03f));
            // Center pedestal with throttle quadrant.
            b.Box(new Vector3(0f, 3.12f, 4.72f), new Vector3(0.30f, 0.34f, 0.62f));
            b.Box(new Vector3(0f, 3.32f, 4.60f), new Vector3(0.22f, 0.07f, 0.20f));
            b.Box(new Vector3(0f, 3.40f, 4.62f), new Vector3(0.05f, 0.10f, 0.05f));
            b.Box(new Vector3(0f, 3.40f, 4.54f), new Vector3(0.05f, 0.08f, 0.05f));
            // Pilot + copilot seats with rails, sticks and pedals.
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * 0.62f;
                b.Box(new Vector3(x, 3.06f, 4.10f), new Vector3(0.58f, 0.12f, 0.60f));
                b.Box(Matrix4x4.TRS(new Vector3(x, 3.50f, 3.80f),
                    Quaternion.Euler(10f, 0f, 0f), Vector3.one), new Vector3(0.58f, 0.80f, 0.10f));
                b.Box(new Vector3(x, 3.94f, 3.75f), new Vector3(0.32f, 0.20f, 0.09f));
                b.Box(new Vector3(x - 0.26f, 3.20f, 4.10f), new Vector3(0.06f, 0.16f, 0.52f));
                b.Box(new Vector3(x + 0.26f, 3.20f, 4.10f), new Vector3(0.06f, 0.16f, 0.52f));
                b.Box(new Vector3(x - 0.22f, 2.98f, 4.10f), new Vector3(0.05f, 0.05f, 0.72f));
                b.Box(new Vector3(x + 0.22f, 2.98f, 4.10f), new Vector3(0.05f, 0.05f, 0.72f));
                b.Cylinder(Matrix4x4.TRS(new Vector3(x, 3.22f, 4.62f),
                    Quaternion.identity, Vector3.one), 0.025f, 0.26f, 8, true);
                b.Box(new Vector3(x, 3.37f, 4.62f), new Vector3(0.05f, 0.10f, 0.05f));
                b.Box(Matrix4x4.TRS(new Vector3(x - 0.12f, 3.02f, 5.05f),
                    Quaternion.Euler(-40f, 0f, 0f), Vector3.one), new Vector3(0.11f, 0.16f, 0.03f));
                b.Box(Matrix4x4.TRS(new Vector3(x + 0.12f, 3.02f, 5.05f),
                    Quaternion.Euler(-40f, 0f, 0f), Vector3.one), new Vector3(0.11f, 0.16f, 0.03f));
            }
            // Overhead switch panel + grab handles + interior roll hoop.
            b.Box(new Vector3(0f, 4.05f, 4.55f), new Vector3(1.20f, 0.05f, 0.75f));
            for (int i = -1; i <= 1; i++)
                b.Box(new Vector3(i * 0.38f, 4.00f, 4.55f), new Vector3(0.28f, 0.04f, 0.55f));
            b.Tube(ArchPoints(new Vector3(0f, 2.95f, 3.55f), 1.12f, 1.10f, 9), 0.04f, 8);
            for (int s = -1; s <= 1; s += 2)
                b.Tube(new[]
                {
                    new Vector3(s * 1.05f, 4.02f, 4.05f),
                    new Vector3(s * 1.05f, 3.92f, 4.35f),
                    new Vector3(s * 1.05f, 4.02f, 4.65f),
                }, 0.022f, 8);
            return b;
        }

        static MeshBuilder DroneBody()
        {
            var b = new MeshBuilder();
            // Companion drone: squashed sci-fi orb (~0.45 m wide), sensor eye
            // forward (+Z), twin thruster pods aft.
            b.Lathe(Matrix4x4.identity, new[]
            {
                new Vector2(0f, -0.170f),
                new Vector2(0.100f, -0.145f),
                new Vector2(0.155f, -0.075f),
                new Vector2(0.175f, 0.010f),
                new Vector2(0.155f, 0.095f),
                new Vector2(0.095f, 0.160f),
                new Vector2(0f, 0.185f),
            }, 24);
            // Visor ring + lens.
            b.Torus(Matrix4x4.TRS(new Vector3(0f, 0.02f, 0f), Quaternion.identity, Vector3.one),
                    0.175f, 0.022f, 20, 6);
            b.Cylinder(AlongZ(new Vector3(0f, 0.01f, 0.16f)), 0.062f, 0.07f, 14, true);
            b.Torus(AlongZ(new Vector3(0f, 0.01f, 0.185f)), 0.068f, 0.014f, 14, 6);
            // Thruster pods.
            for (int s = -1; s <= 1; s += 2)
                b.Lathe(Matrix4x4.TRS(new Vector3(s * 0.21f, 0f, -0.16f),
                    Quaternion.Euler(90f, 0f, 0f), Vector3.one), new[]
                {
                    new Vector2(0.045f, 0f),
                    new Vector2(0.070f, 0.06f),
                    new Vector2(0.070f, 0.20f),
                    new Vector2(0.045f, 0.27f),
                    new Vector2(0f, 0.28f),
                }, 14);
            // Comms fins on top, repair/scan emitter below.
            b.Box(Matrix4x4.TRS(new Vector3(0f, 0.21f, -0.05f),
                Quaternion.Euler(-20f, 0f, 0f), Vector3.one), new Vector3(0.02f, 0.10f, 0.14f));
            b.Box(Matrix4x4.TRS(new Vector3(0f, 0.20f, -0.13f),
                Quaternion.Euler(-42f, 0f, 0f), Vector3.one), new Vector3(0.02f, 0.07f, 0.10f));
            b.Cylinder(Matrix4x4.TRS(new Vector3(0f, -0.185f, 0.02f),
                Quaternion.identity, Vector3.one), 0.035f, 0.06f, 10, true);
            b.Octahedron(new Vector3(0f, -0.24f, 0.02f), 0.035f);
            return b;
        }

        static MeshBuilder SupplyChute()
        {
            var b = new MeshBuilder();
            // Parachute for supply-drop crates. Harness point at the origin (the
            // crate hangs at/below y=0); canopy apex ~4.45 m up. Outer + inner
            // canopy shells so it reads from below.
            var outer = new[]
            {
                new Vector2(2.90f, 3.00f),
                new Vector2(2.55f, 3.55f),
                new Vector2(2.00f, 3.95f),
                new Vector2(1.35f, 4.22f),
                new Vector2(0.70f, 4.38f),
                new Vector2(0.25f, 4.435f),
                new Vector2(0f, 4.445f),
            };
            b.Lathe(Matrix4x4.identity, outer, 28);
            var inner = new Vector2[outer.Length];
            for (int i = 0; i < outer.Length; i++)
                inner[outer.Length - 1 - i] = new Vector2(
                    Mathf.Max(0f, outer[i].x - 0.06f), outer[i].y - 0.04f);
            b.Lathe(Matrix4x4.identity, inner, 28);
            // Apex vent cap.
            b.Cylinder(Matrix4x4.TRS(new Vector3(0f, 4.43f, 0f), Quaternion.identity, Vector3.one),
                       0.22f, 0.05f, 12, true);
            // Twelve shroud lines from the rim down to the harness ring.
            var ring = new Vector3(0f, 0.42f, 0f);
            for (int i = 0; i < 12; i++)
            {
                float a = i / 12f * Mathf.PI * 2f;
                var rim = new Vector3(Mathf.Cos(a) * 2.88f, 3.02f, Mathf.Sin(a) * 2.88f);
                Vector3 mid = (rim + ring) * 0.5f;
                Vector3 dir = (rim - ring).normalized;
                b.Cylinder(Matrix4x4.TRS(mid, Quaternion.FromToRotation(Vector3.up, dir), Vector3.one),
                           0.022f, (rim - ring).magnitude, 6, false);
            }
            // Harness ring + clevis block down to the crate attachment.
            b.Torus(Matrix4x4.TRS(new Vector3(0f, 0.38f, 0f), Quaternion.identity, Vector3.one),
                    0.16f, 0.03f, 16, 6);
            b.Box(new Vector3(0f, 0.16f, 0f), new Vector3(0.10f, 0.30f, 0.10f));
            return b;
        }

        static MeshBuilder DiscProjectile()
        {
            var b = new MeshBuilder();
            // Dished ring with a raised hub rather than a plain puck, so the disc in
            // flight reads as the same object that sits in the launcher's cradle.
            b.Lathe(Matrix4x4.identity, new[]
            {
                new Vector2(0.00f, 0.030f),
                new Vector2(0.07f, 0.045f),
                new Vector2(0.12f, 0.028f),
                new Vector2(0.25f, 0.048f),
                new Vector2(0.25f, -0.048f),
                new Vector2(0.12f, -0.028f),
                new Vector2(0.07f, -0.045f),
                new Vector2(0.00f, -0.030f),
            }, 24);
            return b;
        }

        static MeshBuilder MortarShell()
        {
            var b = new MeshBuilder();
            b.IcosphereRock(Matrix4x4.identity, 0.2f, seed: 5, noiseAmp: 0f, subdivisions: 1);
            return b;
        }

        static MeshBuilder Missile()
        {
            var b = new MeshBuilder();
            b.Cylinder(AlongZ(Vector3.zero), 0.15f, 1.0f, 12, true);
            // Nose cone.
            b.Lathe(Matrix4x4.TRS(new Vector3(0f, 0f, 0.5f), Quaternion.Euler(90f, 0f, 0f), Vector3.one),
                new[] { new Vector2(0.15f, 0f), new Vector2(0.08f, 0.2f), new Vector2(0f, 0.32f) }, 12);
            // Four fins at the tail.
            for (int i = 0; i < 4; i++)
            {
                Quaternion rot = Quaternion.AngleAxis(90f * i, Vector3.forward);
                b.Box(Matrix4x4.TRS(rot * new Vector3(0f, 0.22f, -0.38f), rot, Vector3.one),
                      new Vector3(0.02f, 0.22f, 0.28f));
            }
            return b;
        }

        static MeshBuilder FlareMesh()
        {
            var b = new MeshBuilder();
            b.Octahedron(Vector3.zero, 0.15f);
            return b;
        }

        static MeshBuilder Rock(int seed)
        {
            var b = new MeshBuilder();
            b.IcosphereRock(Matrix4x4.identity, 1f, seed, noiseAmp: 0.35f, subdivisions: 2);
            return b;
        }

        // ------------------------------------------------------------- base greebles

        static MeshBuilder Crate()
        {
            var b = new MeshBuilder();
            // Beveled supply crate ~1.2 m: skirt, body, tapered lid, latch strip.
            b.Box(new Vector3(0f, 0.06f, 0f), new Vector3(1.25f, 0.12f, 1.25f));
            b.Box(new Vector3(0f, 0.55f, 0f), new Vector3(1.15f, 0.9f, 1.15f));
            b.TrapezoidPrism(Matrix4x4.TRS(new Vector3(0f, 1.0f, 0f), Quaternion.identity, Vector3.one),
                new Vector2(1.2f, 1.2f), new Vector2(0.95f, 0.95f), 0.22f);
            b.Box(new Vector3(0f, 0.55f, 0f), new Vector3(1.19f, 0.18f, 1.19f)); // strap
            return b;
        }

        static MeshBuilder PipeRun()
        {
            var b = new MeshBuilder();
            // 6 m twin pipe run along X on saddle blocks, with end elbows down.
            for (int p = 0; p < 2; p++)
            {
                float z = p == 0 ? 0f : 0.42f;
                float r = p == 0 ? 0.16f : 0.11f;
                float y = 0.35f + (p == 0 ? 0f : -0.06f);
                b.Cylinder(Matrix4x4.TRS(new Vector3(0f, y, z), Quaternion.Euler(0f, 0f, 90f), Vector3.one),
                           r, 6f, 12, true);
                b.Cylinder(Matrix4x4.TRS(new Vector3(-3f, y * 0.5f, z), Quaternion.identity, Vector3.one),
                           r, y, 10, true);
                b.Cylinder(Matrix4x4.TRS(new Vector3(3f, y * 0.5f, z), Quaternion.identity, Vector3.one),
                           r, y, 10, true);
            }
            for (int i = -1; i <= 1; i++)
                b.Box(new Vector3(i * 2.2f, 0.14f, 0.2f), new Vector3(0.3f, 0.28f, 0.9f)); // saddles
            return b;
        }

        static MeshBuilder RoofVent()
        {
            var b = new MeshBuilder();
            b.Box(new Vector3(0f, 0.3f, 0f), new Vector3(1.3f, 0.6f, 1.3f));
            // Louver slats.
            for (int i = 0; i < 3; i++)
                b.Box(Matrix4x4.TRS(new Vector3(0f, 0.72f + i * 0.16f, 0f),
                    Quaternion.Euler(18f, 0f, 0f), Vector3.one), new Vector3(1.34f, 0.05f, 1.2f));
            b.Cylinder(Matrix4x4.TRS(new Vector3(0.35f, 1.25f, 0.3f), Quaternion.identity, Vector3.one),
                       0.14f, 0.7f, 10, true);
            return b;
        }

        static MeshBuilder AntennaMast()
        {
            var b = new MeshBuilder();
            b.Cylinder(Matrix4x4.TRS(new Vector3(0f, 2.6f, 0f), Quaternion.identity, Vector3.one),
                       0.06f, 5.2f, 8, true);
            b.Box(new Vector3(0f, 0.15f, 0f), new Vector3(0.5f, 0.3f, 0.5f)); // foot
            for (int i = 0; i < 3; i++)
            {
                float y = 3.2f + i * 0.7f;
                b.Box(new Vector3(0.22f * (i % 2 == 0 ? 1f : -1f), y, 0f),
                      new Vector3(0.55f, 0.04f, 0.04f));
            }
            return b;
        }

        static MeshBuilder AntennaTip()
        {
            var b = new MeshBuilder();
            b.Octahedron(Vector3.zero, 0.12f);
            return b;
        }

        static MeshBuilder Barrier()
        {
            var b = new MeshBuilder();
            // Jersey barrier 2.4 m.
            b.TrapezoidPrism(Matrix4x4.identity, new Vector2(2.4f, 0.8f), new Vector2(2.4f, 0.24f), 1.05f);
            b.Box(new Vector3(0f, 1.08f, 0f), new Vector3(2.4f, 0.07f, 0.3f)); // cap
            return b;
        }

        static MeshBuilder TrimStrip()
        {
            var b = new MeshBuilder();
            // Light strip matching the 6 m wall cap (sized against bloom-dot
            // aliasing at range without reading as a neon tube up close).
            b.Box(new Vector3(0f, 0.05f, 0f), new Vector3(5.6f, 0.1f, 0.11f));
            return b;
        }

        static MeshBuilder PadLight()
        {
            var b = new MeshBuilder();
            b.Cylinder(Matrix4x4.TRS(new Vector3(0f, 0.5f, 0f), Quaternion.identity, Vector3.one),
                       0.07f, 1.0f, 10, true);
            b.Box(new Vector3(0f, 1.05f, 0f), new Vector3(0.22f, 0.16f, 0.22f)); // head
            b.Box(new Vector3(0f, 0.06f, 0f), new Vector3(0.3f, 0.12f, 0.3f));   // foot
            return b;
        }

        // ==================================================== spinfusor (disc launcher)
        //
        // Twin-rail disc launcher: charcoal receiver, crimson flank armour, a bare
        // steel upper rail, a red glow strip down each side of the lower rail, a
        // violet holo sight, an angled magazine, and — the detail that makes it read
        // as a spinfusor rather than a rifle — a loaded disc sitting in an open
        // cradle on top of the receiver.
        //
        // Built along +Z (muzzle) / +Y up, origin at the receiver-grip junction, so
        // it drops into the existing viewmodel sockets unchanged. Envelope is roughly
        // 1.06 m long x 0.47 m tall x 0.15 m wide.
        //
        // Split across six meshes because MeshBuilder emits a single submesh;
        // CharacterForge.AddPartsViewmodel reassembles them under one root with one
        // material each. The cradle disc is its own node so SpinfusorDisc can spin it.

        const float CradleY = 0.163f;   // cradle/disc height above the receiver axis
        const float CradleZ = 0.055f;   // cradle station along the barrel
        const float CradleTilt = 8f;    // disc tips back slightly, as in reference
        const float DiscR = 0.084f;     // loaded-disc radius (cradle ring sits under it)

        /// <summary>Cradle-disc local pose — shared by the mesh and the viewmodel node.</summary>
        internal static Vector3 SpinfusorDiscPos => new Vector3(0f, CradleY, CradleZ);
        internal static Vector3 SpinfusorDiscEuler => new Vector3(CradleTilt, 0f, 0f);

        static Matrix4x4 CradleFrame =>
            Matrix4x4.TRS(SpinfusorDiscPos, Quaternion.Euler(CradleTilt, 0f, 0f), Vector3.one);

        /// <summary>Holo sight frame — housing, its crimson cheek and the screen share it.</summary>
        static Matrix4x4 SightFrame =>
            Matrix4x4.TRS(new Vector3(0f, 0.166f, -0.203f),
                          Quaternion.Euler(-25f, 0f, 0f), Vector3.one);

        /// <summary>Sight frame rotated so ChamferBox extrudes along the housing's depth.</summary>
        static Matrix4x4 SightDepth =>
            SightFrame * Matrix4x4.Rotate(Quaternion.Euler(90f, 0f, 0f));

        /// <summary>Charcoal structure: receiver, grip, trigger, sight housing, mag well.</summary>
        static MeshBuilder WeaponSpinfusor()
        {
            var b = new MeshBuilder();

            // Receiver: chamfered-rectangular tube, fattest under the cradle and
            // tapering into the rail root.
            b.Loft(
                new[]
                {
                    new Vector3(0f, 0f, -0.300f),
                    new Vector3(0f, 0f, -0.160f),
                    new Vector3(0f, 0f, 0.020f),
                    new Vector3(0f, 0f, 0.180f),
                    new Vector3(0f, 0.010f, 0.300f),
                },
                MeshBuilder.SuperEllipsePoints(16, 0.058f, 0.096f, 4f),
                new[] { 0.86f, 1.00f, 1.00f, 0.94f, 0.78f },
                new[] { 0.80f, 1.00f, 1.00f, 0.90f, 0.70f });

            // Rear housing (the capacitor can behind the receiver).
            b.Cylinder(AlongZ(new Vector3(0f, 0f, -0.334f)), 0.050f, 0.072f, 18, true);

            // Top deck the sight and cradle bolt onto. ChamferBox extrudes along its
            // local Y, so AlongZ runs it down the barrel with the chamfers on the four
            // long edges — the ones that actually catch a highlight.
            b.ChamferBox(AlongZ(new Vector3(0f, 0.100f, -0.070f)),
                         new Vector3(0.088f, 0.300f, 0.032f), 0.008f);

            // Holo sight: raked-back housing on a short mount block.
            b.ChamferBox(AlongZ(new Vector3(0f, 0.124f, -0.205f)),
                         new Vector3(0.058f, 0.068f, 0.040f), 0.008f);
            b.ChamferBox(SightDepth, new Vector3(0.070f, 0.052f, 0.074f), 0.010f);

            // Flank louvres. Sized to clear the crimson plate they sit on (its outer
            // face is at |x| 0.076) — narrower and they vanish inside it.
            for (int i = 0; i < 4; i++)
                b.Box(new Vector3(0f, 0.034f - i * 0.017f, -0.115f),
                      new Vector3(0.162f, 0.007f, 0.050f));

            // Pistol grip, raked back ~18 deg with a palm swell. The loft frame for
            // a near-vertical spine puts profile.x on world X (width) and profile.y
            // roughly on -Z (front-to-back depth). Kept short and chunky — a longer
            // one reads as a landing leg rather than a grip.
            b.Loft(
                new[]
                {
                    new Vector3(0f, -0.030f, -0.130f),
                    new Vector3(0f, -0.100f, -0.152f),
                    new Vector3(0f, -0.170f, -0.176f),
                    new Vector3(0f, -0.196f, -0.186f),
                },
                MeshBuilder.SuperEllipsePoints(12, 0.030f, 0.048f, 3f),
                new[] { 1.12f, 1.00f, 1.02f, 0.92f },
                new[] { 1.22f, 1.02f, 0.96f, 0.82f });

            // Trigger and guard hoop.
            b.Box(Matrix4x4.TRS(new Vector3(0f, -0.064f, -0.100f),
                    Quaternion.Euler(12f, 0f, 0f), Vector3.one),
                new Vector3(0.016f, 0.046f, 0.014f));
            b.Tube(MeshBuilder.Bezier(
                new Vector3(0f, -0.038f, -0.148f),
                new Vector3(0f, -0.112f, -0.148f),
                new Vector3(0f, -0.110f, -0.052f),
                new Vector3(0f, -0.032f, -0.046f), 10), 0.009f, 8);

            // Magazine well the red magazine clamps onto.
            b.ChamferBox(Matrix4x4.TRS(new Vector3(0f, -0.072f, 0.196f),
                    Quaternion.Euler(-12f, 0f, 0f), Vector3.one),
                new Vector3(0.058f, 0.062f, 0.088f), 0.008f);

            // Panel seams across the crimson flank plates (outer face at |x| 0.076).
            // Continuous painted surfaces read as moulded; seams read as assembled.
            for (int s = -1; s <= 1; s += 2)
                foreach (float z in new[] { -0.196f, -0.052f, 0.096f })
                    b.Box(new Vector3(s * 0.0775f, 0.004f, z), new Vector3(0.006f, 0.116f, 0.007f));

            // Channel rails boxing in the lower rail's glow strip, so it sits in a
            // recess instead of floating on a smooth tube.
            for (int s = -1; s <= 1; s += 2)
                foreach (float y in new[] { 0.052f, 0.018f })
                    b.Box(new Vector3(s * 0.0455f, y, 0.336f),
                          new Vector3(0.012f, 0.009f, 0.448f));

            // Rail root brace: the block both rails cantilever out of.
            b.ChamferBox(AlongZ(new Vector3(0f, 0.078f, 0.135f)),
                         new Vector3(0.072f, 0.110f, 0.150f), 0.012f);
            b.ChamferBox(AlongZ(new Vector3(0f, 0.100f, 0.185f)),
                         new Vector3(0.084f, 0.022f, 0.090f), 0.008f); // face plate

            return b;
        }

        /// <summary>Crimson armour: flank plates, shoulder, magazine, lower rail, collars.</summary>
        static MeshBuilder WeaponSpinfusorRed()
        {
            var b = new MeshBuilder();

            // Flank armour plates. For a +Z spine the loft frame maps profile.x to
            // world -X and profile.y to +Y, so rx is plate thickness, ry is height.
            for (int s = -1; s <= 1; s += 2)
            {
                b.Loft(
                    new[]
                    {
                        new Vector3(s * 0.062f, 0.006f, -0.288f),
                        new Vector3(s * 0.066f, 0.006f, -0.150f),
                        new Vector3(s * 0.066f, 0.000f, 0.060f),
                        new Vector3(s * 0.056f, -0.006f, 0.214f),
                    },
                    MeshBuilder.SuperEllipsePoints(10, 0.010f, 0.070f, 4f),
                    null,
                    new[] { 0.70f, 1.00f, 0.94f, 0.60f });
            }

            // Shoulder plate over the rear deck, plus the sight cheek.
            b.ChamferBox(AlongZ(new Vector3(0f, 0.120f, -0.108f)),
                         new Vector3(0.078f, 0.170f, 0.014f), 0.005f);
            b.ChamferBox(SightDepth, new Vector3(0.076f, 0.054f, 0.030f), 0.008f);

            // Grip front strap and heel plate.
            b.Loft(
                new[]
                {
                    new Vector3(0f, -0.052f, -0.100f),
                    new Vector3(0f, -0.120f, -0.124f),
                    new Vector3(0f, -0.190f, -0.150f),
                },
                MeshBuilder.SuperEllipsePoints(8, 0.028f, 0.010f, 4f),
                new[] { 1.05f, 1.00f, 0.88f },
                null);
            b.ChamferBox(Matrix4x4.TRS(new Vector3(0f, -0.202f, -0.188f),
                    Quaternion.Euler(-18f, 0f, 0f), Vector3.one),
                new Vector3(0.058f, 0.020f, 0.080f), 0.007f);

            // Magazine: stubby, raked forward 12 deg, with two rib slots. Deeper than
            // it is tall — a tall one reads as a leg, not a mag.
            var magM = Matrix4x4.TRS(new Vector3(0f, -0.118f, 0.208f),
                                     Quaternion.Euler(-12f, 0f, 0f), Vector3.one);
            b.ChamferBox(magM, new Vector3(0.072f, 0.104f, 0.100f), 0.012f);
            for (int i = 0; i < 2; i++)
                b.ChamferBox(magM * Matrix4x4.TRS(new Vector3(0f, -0.012f - i * 0.034f, 0f),
                        Quaternion.identity, Vector3.one),
                    new Vector3(0.080f, 0.014f, 0.092f), 0.004f);

            // Lower rail — the long crimson accelerator that carries the glow strip.
            // The last two stations are a short bevel onto a flat cap: tapering all
            // the way down turns the rail into a needle instead of a cut-off muzzle.
            b.Loft(
                new[]
                {
                    new Vector3(0f, 0.035f, 0.040f),
                    new Vector3(0f, 0.035f, 0.200f),
                    new Vector3(0f, 0.035f, 0.480f),
                    new Vector3(0f, 0.037f, 0.646f),
                    new Vector3(0f, 0.038f, 0.680f),
                },
                MeshBuilder.SuperEllipsePoints(12, 0.048f, 0.030f, 4f),
                new[] { 1.00f, 1.00f, 0.98f, 0.94f, 0.80f },
                new[] { 1.00f, 1.00f, 0.96f, 0.90f, 0.74f });

            // Segment collars banding the steel upper rail. Must be wider than the
            // rail's 0.030 half-width or the taper swallows the rear ones.
            for (int i = 0; i < 4; i++)
                b.ChamferBox(AlongZ(new Vector3(0f, 0.135f, 0.165f + i * 0.100f)),
                             new Vector3(0.070f, 0.020f, 0.054f), 0.009f);

            // Rear cap rim ring.
            b.Torus(AlongZ(new Vector3(0f, 0f, -0.360f)), 0.048f, 0.009f, 20, 8);

            return b;
        }

        /// <summary>Bare steel: upper rail, disc cradle, rear cap, bolt detail.</summary>
        static MeshBuilder WeaponSpinfusorSteel()
        {
            var b = new MeshBuilder();

            // Upper rail: thinner, flatter section than the crimson one below, with the
            // same short bevel-to-flat-cap muzzle treatment.
            b.Loft(
                new[]
                {
                    new Vector3(0f, 0.135f, 0.080f),
                    new Vector3(0f, 0.135f, 0.240f),
                    new Vector3(0f, 0.135f, 0.480f),
                    new Vector3(0f, 0.135f, 0.572f),
                    new Vector3(0f, 0.135f, 0.600f),
                },
                MeshBuilder.SuperEllipsePoints(10, 0.030f, 0.022f, 4f),
                new[] { 1.00f, 0.98f, 0.94f, 0.90f, 0.76f },
                new[] { 1.00f, 0.98f, 0.92f, 0.88f, 0.70f });

            // Disc cradle: open C-ring so the loaded disc shows through the gap, which
            // faces the muzzle. ArcLathe leaves the arc mouths open, so two end blocks
            // cap them — which is what real hardware looks like anyway.
            const float CradleRing = DiscR - 0.004f;
            // The ring is a BASE collar under the disc, not a surround. Ringing the
            // disc at its own radius (either level with it or slightly proud) hid it
            // completely from every side angle, which loses the one detail that
            // identifies this as a disc launcher rather than a rifle.
            Matrix4x4 ringM = CradleFrame * Matrix4x4.Translate(new Vector3(0f, -0.026f, 0f));
            ArcTorus(b, ringM, CradleRing, 0.012f, 26, 8, 120f, 300f);
            for (int i = 0; i < 2; i++)
            {
                float deg = i == 0 ? 120f : 60f;
                float a = deg * Mathf.Deg2Rad;
                b.Box(ringM * Matrix4x4.TRS(
                        new Vector3(Mathf.Cos(a) * CradleRing, 0f, Mathf.Sin(a) * CradleRing),
                        Quaternion.Euler(0f, -deg, 0f), Vector3.one),
                    new Vector3(0.022f, 0.044f, 0.030f));
            }
            // Hub plate (well inside the disc rim, not a platter) + spindle, plus a
            // bolt ring on the plate rim that shows under the open cradle.
            b.Cylinder(CradleFrame * Matrix4x4.TRS(new Vector3(0f, -0.040f, 0f),
                    Quaternion.identity, Vector3.one), 0.050f, 0.014f, 22, true);
            b.Cylinder(CradleFrame, 0.013f, 0.052f, 12, true);
            HexBoltRing(b, CradleFrame, 0.042f, 8, 0.005f, 0.010f, -0.052f);

            // Rear cap dome.
            b.Lathe(AlongZ(new Vector3(0f, 0f, -0.372f)), new[]
            {
                new Vector2(0.000f, 0.000f),
                new Vector2(0.042f, 0.000f),
                new Vector2(0.046f, 0.014f),
                new Vector2(0.038f, 0.026f),
                new Vector2(0.000f, 0.030f),
            }, 18);

            return b;
        }

        /// <summary>Emissive channel: the grille strips and the rear cap ring.</summary>
        static MeshBuilder WeaponSpinfusorGlow()
        {
            var b = new MeshBuilder();

            // Grille strip down each flank of the lower rail, sitting ~2 mm proud so
            // it never z-fights the rail skin it is recessed into.
            for (int s = -1; s <= 1; s += 2)
                for (int i = 0; i < 9; i++)
                    b.Box(new Vector3(s * 0.045f, 0.035f, 0.120f + i * 0.048f),
                          new Vector3(0.012f, 0.020f, 0.036f));

            // Accent line along the receiver flanks, riding just proud of the crimson
            // plate's outer face (|x| 0.076).
            for (int s = -1; s <= 1; s += 2)
                b.Box(new Vector3(s * 0.0765f, 0.048f, -0.070f),
                      new Vector3(0.007f, 0.020f, 0.240f));

            // Charge ring around the rear housing (radius 0.050) — the "powered" tell
            // from behind. Sits forward of the crimson collar so neither buries it.
            b.Torus(AlongZ(new Vector3(0f, 0f, -0.344f)), 0.050f, 0.006f, 20, 8);

            return b;
        }

        /// <summary>Violet holo screen, angled back on the sight housing face.</summary>
        static MeshBuilder WeaponSpinfusorScreen()
        {
            var b = new MeshBuilder();
            // Flush on the sight housing's rear face, in the housing's own frame — the
            // 25 deg rake is what tips the screen up toward the shooter's eye.
            b.Box(SightFrame * Matrix4x4.Translate(new Vector3(0f, 0f, -0.028f)),
                  new Vector3(0.050f, 0.046f, 0.008f));
            return b;
        }

        /// <summary>
        /// The loaded disc, built at its own origin so SpinfusorDisc can spin it about
        /// local Y. CharacterForge places the node at SpinfusorDiscPos/Euler.
        /// </summary>
        static MeshBuilder WeaponSpinfusorDisc()
        {
            var b = new MeshBuilder();
            b.Cylinder(Matrix4x4.identity, DiscR, 0.026f, 28, true);
            b.Cylinder(Matrix4x4.identity, DiscR * 0.30f, 0.036f, 16, true); // hub
            return b;
        }

        /// <summary>Four steel wedge inserts giving the loaded disc its checker read.</summary>
        static MeshBuilder WeaponSpinfusorDiscStripes()
        {
            var b = new MeshBuilder();
            for (int i = 0; i < 4; i++)
            {
                Quaternion rot = Quaternion.Euler(0f, i * 90f, 0f);
                b.Box(Matrix4x4.TRS(rot * new Vector3(DiscR * 0.64f, 0f, 0f), rot, Vector3.one),
                      new Vector3(DiscR * 0.62f, 0.030f, 0.034f));
            }
            return b;
        }

        /// <summary>Torus restricted to an arc — open cradle rings, partial collars.</summary>
        static void ArcTorus(MeshBuilder b, Matrix4x4 m, float ringRadius, float tubeRadius,
                             int segments, int sides, float startDeg, float sweepDeg)
        {
            var profile = new Vector2[sides + 1];
            for (int i = 0; i <= sides; i++)
            {
                float t = i / (float)sides * Mathf.PI * 2f;
                profile[i] = new Vector2(ringRadius + tubeRadius * Mathf.Cos(t),
                                         tubeRadius * Mathf.Sin(t));
            }
            b.ArcLathe(m, profile, segments, startDeg, sweepDeg);
        }

        static MeshBuilder WeaponChaingun()
        {
            var b = new MeshBuilder();
            b.Box(new Vector3(0f, 0f, -0.1f), new Vector3(0.18f, 0.24f, 0.6f));
            for (int i = 0; i < 6; i++)
            {
                float a = i / 6f * Mathf.PI * 2f;
                var pos = new Vector3(Mathf.Cos(a) * 0.07f, Mathf.Sin(a) * 0.07f, 0.55f);
                b.Cylinder(AlongZ(pos), 0.025f, 0.8f, 8, true);
            }
            b.Cylinder(AlongZ(new Vector3(0f, 0f, 0.9f)), 0.105f, 0.06f, 12, true); // front ring
            b.Box(new Vector3(0f, -0.2f, -0.25f), new Vector3(0.05f, 0.18f, 0.12f)); // grip
            return b;
        }

        static MeshBuilder WeaponGeneric()
        {
            var b = new MeshBuilder();
            b.Box(new Vector3(0f, 0f, 0f), new Vector3(0.10f, 0.16f, 0.45f));
            b.Cylinder(AlongZ(new Vector3(0f, 0.02f, 0.38f)), 0.04f, 0.35f, 10, true);
            b.Box(new Vector3(0f, -0.16f, -0.12f), new Vector3(0.04f, 0.16f, 0.1f)); // grip
            return b;
        }

        static MeshBuilder DummyTarget()
        {
            var b = new MeshBuilder();
            // Post.
            b.Cylinder(Matrix4x4.TRS(new Vector3(0f, 0.5f, 0f), Quaternion.identity, Vector3.one),
                       0.1f, 1.0f, 10, true);
            // Capsule (1 m wide, 2 m tall) on top of the post.
            var profile = new List<Vector2>();
            for (int i = 0; i <= 6; i++)
            {
                float a = i / 6f * Mathf.PI * 0.5f;
                profile.Add(new Vector2(0.5f * Mathf.Sin(a), 1f + 0.5f - 0.5f * Mathf.Cos(a)));
            }
            profile.Add(new Vector2(0.5f, 2.5f));
            for (int i = 0; i <= 6; i++)
            {
                float a = i / 6f * Mathf.PI * 0.5f;
                profile.Add(new Vector2(0.5f * Mathf.Cos(a), 2.5f + 0.5f * Mathf.Sin(a)));
            }
            b.Lathe(Matrix4x4.identity, profile.ToArray(), 18);
            return b;
        }

        // MeshBuilder lives in MeshBuilder.cs (shared with the other forges).
    }
}
