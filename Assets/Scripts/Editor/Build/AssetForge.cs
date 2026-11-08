using System;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Creates every gameplay ScriptableObject under Assets/Resources/Data/ from the
    /// locked tuning tables: armors, weapons (incl. vehicle + turret projectiles),
    /// packs, turret barrels, vehicles. Asset NAME == Resources load key.
    /// Idempotent via Forge.CreateAsset (delete-then-create).
    /// </summary>
    internal static class AssetForge
    {
        const string Res = "Assets/Resources/";
        const string AudioDir = "Assets/Audio/Generated/";

        [MenuItem("Let Gravity Wait/Pipeline/Forge Game Assets")]
        static void RunFromMenu()
        {
            Run();
            AssetDatabase.SaveAssets();
        }

        internal static void Run()
        {
            ForgeJetpackPostures();
            ForgeArmors();
            ForgeWeapons();
            ForgeTurretProjectilesAndBarrels();
            ForgePacks();
            ForgeVehicles();
        }

        // =================================================================== helpers

        static AudioClip Clip(string clipName)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioDir + clipName + ".wav");
            if (clip == null)
                Debug.LogWarning("[Forge] AudioClip missing (fireSound left null): " + AudioDir + clipName + ".wav");
            return clip;
        }

        static T Save<T>(T so, string resourcesDir, string assetName) where T : ScriptableObject
        {
            // Central, not per-weapon: fireSoundVariants derive from the fireSound
            // asset path here so weapongen-regenerated stat blocks can't drop them.
            if (so is WeaponDefinition weapon && weapon.fireSound is AudioClip baseClip)
                weapon.fireSoundVariants = LoadFireVariants(baseClip);
            so.name = assetName;
            return Forge.CreateAsset(so, Res + resourcesDir + assetName + ".asset");
        }

        /// <summary>Base clip plus any AudioForge _v1.._v3 siblings (missing ones skipped).</summary>
        static UnityEngine.Object[] LoadFireVariants(AudioClip baseClip)
        {
            string path = AssetDatabase.GetAssetPath(baseClip);
            var list = new System.Collections.Generic.List<UnityEngine.Object> { baseClip };
            if (path.EndsWith(".wav"))
            {
                string stem = path.Substring(0, path.Length - 4);
                for (int i = 1; i <= 3; i++)
                {
                    var v = AssetDatabase.LoadAssetAtPath<AudioClip>(stem + "_v" + i + ".wav");
                    if (v != null) list.Add(v);
                }
            }
            return list.ToArray();
        }

        // ==================================================================== armors

        static void ForgeArmors()
        {
            // Movement is shared across armor classes, matching Firewolf's live gameplay
            // contract (WalkSpeed 14, fuel 100/15/25).
            //
            // Physics pass 2026-08 (first live playtest, SESSION-20260802):
            // - jetThrust 40 → 34 (gravity 20): a full hold is a strong climb, not a
            //   moon-launch — 4 s of hold used to buy +100 m of altitude and a full
            //   energy dump, turning cross-country into pogo.
            // - jetDirectionalFactor 0.28 → 0.5, and PlayerMotor now actually consumes
            //   it (directional accel = thrust * factor = 17 m/s², was a fixed 9):
            //   more horizontal glide authority for the same energy.
            // - landingSoftCap 22/20/18 → 40/40/35: ordinary ski-route landings
            //   (~45 m/s, shallow angle) stop shredding hp; steep 60+ m/s pancakes
            //   still pay. Traversal alone once took a player 150 → 19 hp.
            // - Energy economy unchanged: jetDrain 25, regen untouched.
            //
            // Physics pass 2 — "glide-jet" (direction A, 2026-08-03). Pass 1 did NOT
            // fix F0009: vertical velocity is hard-clamped to PlayerMotor's
            // jetVerticalSoftCap, which pass 1 left at 30 m/s, so thrust only set how
            // FAST you reached the ceiling, never the ceiling itself. A full 4 s dump
            // still bought ~110 m of apex (32 m of burn-climb + 56 m at the clamp +
            // 22.5 m of ballistic coast) against ~120 m before the pass — an 8 % cut
            // for a 15 % thrust cut. Meanwhile the directional fix nearly doubled
            // horizontal authority, so the jet became a stronger rocket on BOTH axes
            // than the build that was actually played.
            //
            // The lever is the vertical clamp and the burn budget, not thrust. This
            // pass makes the jet a glide/sustain verb: altitude comes from terrain and
            // ski speed, the jet carries you across it.
            // - jetThrust 34 → 26 (net +6 m/s² over gravity 20, was +14).
            // - PlayerMotor jetVerticalSoftCap 30 → 14, jetForwardSoftCap 46 → 50.
            // - jetDirectionalFactor 0.5 → 0.75 (directional accel 26 * 0.75 =
            //   19.5 m/s², up from 17): the jet trades climb for reach.
            // Net effect, full energy dump from a standstill: Light apex ~45 m (was
            // ~110), Heavy ~36 m (was ~86); horizontal 0 → 50 m/s in ~2.6 s, which is
            // what finally gives Heavy an exit from a flat flag yard (F0031: 2 m of
            // horizontal progress per 48 s of jet-hopping).
            // - Energy economy still unchanged: jetDrain 25, regen untouched, so the
            //   jet does not compete differently with energy weapons than it did.
            Armor("Light", mass: 75f, hp: 100f, energy: 100f, regen: 22f,
                jetThrust: 26f /* 40 → 34 → 26 */, jetDrain: 25f,
                jetDirectional: 0.75f /* 0.28 → 0.5 → 0.75 */,
                runSpeed: 14f, groundAccel: 120f, airAccel: 31.5f,
                skiFriction: 0.010f, speedCap: 120f, radius: 0.40f, height: 1.90f, eye: 1.70f,
                step: 0.40f, slots: 3, landingSoftCap: 40f /* was 22f */,
                forbidden: new[] { "Mortar", "MissileLauncher" });

            Armor("Medium", mass: 100f, hp: 150f, energy: 90f, regen: 18f,
                jetThrust: 26f /* 40 → 34 → 26 */, jetDrain: 25f,
                jetDirectional: 0.75f /* 0.28 → 0.5 → 0.75 */,
                runSpeed: 14f, groundAccel: 120f, airAccel: 31.5f,
                skiFriction: 0.012f, speedCap: 110f, radius: 0.45f, height: 2.00f, eye: 1.80f,
                step: 0.45f, slots: 4, landingSoftCap: 40f /* was 20f */,
                forbidden: new[] { "Mortar" });

            Armor("Heavy", mass: 130f, hp: 220f, energy: 80f, regen: 15f,
                jetThrust: 26f /* 40 → 34 → 26 */, jetDrain: 25f,
                jetDirectional: 0.75f /* 0.28 → 0.5 → 0.75 */,
                runSpeed: 14f, groundAccel: 120f, airAccel: 31.5f,
                skiFriction: 0.015f, speedCap: 100f, radius: 0.55f, height: 2.20f, eye: 1.95f,
                step: 0.50f, slots: 5, landingSoftCap: 35f /* was 18f */,
                forbidden: new string[0]);
        }

        static void Armor(string armorName, float mass, float hp, float energy, float regen,
            float jetThrust, float jetDrain, float jetDirectional, float runSpeed,
            float groundAccel, float airAccel,
            float skiFriction, float speedCap, float radius, float height, float eye,
            float step, int slots, float landingSoftCap, string[] forbidden)
        {
            var a = ScriptableObject.CreateInstance<ArmorDefinition>();
            a.displayName = armorName == "Light" ? "Light — Kite" :
                            armorName == "Heavy" ? "Heavy — Breaker" : "Medium — Roamer";
            a.mass = mass;
            a.maxHealth = hp;
            a.capsuleRadius = radius;
            a.capsuleHeight = height;
            a.eyeHeight = eye;
            a.stepOffset = step;
            a.energyCapacity = energy;
            a.energyRegen = regen;
            a.jetThrust = jetThrust;
            a.jetEnergyDrain = jetDrain;
            a.jetDirectionalFactor = jetDirectional; // was a hardcoded 0.28f
            a.diveEnergyDrain = 0f; // Firewolf dive is aerodynamic, not powered.
            a.runSpeed = runSpeed;
            a.groundAccel = groundAccel;
            a.groundFriction = 8f;
            a.airAccel = airAccel;
            a.skiFriction = skiFriction;
            a.absoluteSpeedCap = speedCap;
            a.landingSoftCap = landingSoftCap;
            a.weaponSlots = slots;
            a.forbiddenWeapons = forbidden;
            Save(a, TarsiegePaths.ArmorDir, armorName);
        }

        // =================================================================== weapons

        static void ForgeWeapons()
        {
            // ---- Spinfusor: the signature disc launcher.
            var spin = ScriptableObject.CreateInstance<ProjectileWeaponDef>();
            spin.displayName = "Disc Launcher";
            spin.weaponId = "Spinfusor";
            spin.reticleId = "disc";
            spin.fireInterval = 1.0f;
            spin.energyCostPerShot = 0f;
            spin.ammoType = "disc";
            spin.maxAmmo = 20;
            spin.ammoPerShot = 1;
            spin.inheritFactor = 0.75f;
            spin.fireSound = Clip("disc_fire");
            spin.damage = 90f;
            spin.splashRadius = 6f;
            spin.impulseNs = 1900f;
            spin.muzzleSpeed = 80f;
            spin.projectileGravity = 0f;
            spin.lifetime = 8f;
            spin.bounces = 0;
            spin.bounciness = 1f;
            spin.fuseSeconds = 0f;
            spin.projectileRadius = 0.15f;
            spin.sticky = false;
            spin.damageType = DamageType.Explosive;
            spin.projectilePrefabName = "Proj_Disc";
            spin.automatic = false;
            spin.homing = false;
            // Locked from the feel-test gauntlet (LockedGunForge owns the models).
            spin.viewmodelId = "gun_spinfusor";
            Save(spin, TarsiegePaths.WeaponDir, "Spinfusor");

            // ---- Chaingun: spinup + blooming spread hitscan.
            var chain = ScriptableObject.CreateInstance<HitscanWeaponDef>();
            chain.displayName = "Chain Cannon";
            chain.weaponId = "Chaingun";
            chain.reticleId = "chain";
            chain.fireInterval = 1f / 12f;
            chain.energyCostPerShot = 0f;
            chain.ammoType = "bullet";
            chain.maxAmmo = 200;
            chain.ammoPerShot = 1;
            chain.inheritFactor = 0f;
            chain.fireSound = Clip("chaingun_shot");
            chain.damage = 11f;
            chain.damageType = DamageType.Kinetic;
            chain.impulseNs = 30f;
            chain.range = 1000f;
            chain.pelletCount = 1;
            chain.automatic = true;
            chain.spinupSeconds = 0.75f;
            chain.spreadDegrees = 0.4f;
            chain.spreadBloomPerSecond = 1.5f;
            chain.spreadDecayPerSecond = 4f;
            chain.maxSpreadDegrees = 3f;
            chain.energyScaled = false;
            chain.minEnergyToFire = 0f;
            chain.backstab = false;
            // The old full-range blue slab made twelve rounds/second read as one
            // continuous laser. Chaingun cadence is carried by its warm muzzle flash
            // and impacts; individual kinetic rounds do not draw a beam.
            chain.tracerFxName = "";
            chain.impactFxName = "FX_Impact";
            chain.viewmodelId = "gun_chaingun";
            Save(chain, TarsiegePaths.WeaponDir, "Chaingun");

            // ---- Blaster: bouncing energy bolt.
            var blaster = ScriptableObject.CreateInstance<ProjectileWeaponDef>();
            blaster.displayName = "Blaster";
            blaster.weaponId = "Blaster";
            blaster.reticleId = "default";
            blaster.fireInterval = 0.25f;
            blaster.energyCostPerShot = 6f;
            blaster.ammoType = "";
            blaster.maxAmmo = 0;
            blaster.ammoPerShot = 1;
            blaster.inheritFactor = 0.5f;
            blaster.fireSound = Clip("blaster_fire");
            blaster.damage = 22f;
            blaster.splashRadius = 0f;
            blaster.impulseNs = 300f;
            blaster.muzzleSpeed = 100f;
            blaster.projectileGravity = 0f;
            blaster.lifetime = 5f;
            blaster.bounces = 3;
            blaster.bounciness = 1f;
            blaster.fuseSeconds = 0f;
            blaster.projectileRadius = 0.1f;
            blaster.sticky = false;
            blaster.damageType = DamageType.Energy;
            blaster.projectilePrefabName = "Proj_Blaster";
            blaster.automatic = true;
            blaster.viewmodelId = "gun_blaster";
            Save(blaster, TarsiegePaths.WeaponDir, "Blaster");

            // ---- Plasma: fat slow brawler bolt.
            var plasma = ScriptableObject.CreateInstance<ProjectileWeaponDef>();
            plasma.displayName = "Plasma Rifle";
            plasma.weaponId = "Plasma";
            plasma.reticleId = "default";
            plasma.fireInterval = 0.45f;
            plasma.energyCostPerShot = 0f;
            plasma.ammoType = "plasma";
            plasma.maxAmmo = 30;
            plasma.ammoPerShot = 1;
            plasma.inheritFactor = 0.75f;
            plasma.fireSound = Clip("plasma_fire");
            plasma.damage = 60f;
            plasma.splashRadius = 3f;
            plasma.impulseNs = 600f;
            // 45 -> 35. NOT a presentation change: muzzleSpeed feeds
            // ProjectileWeaponDef velocity, which is quantised into ProjectileState and
            // hashed, and it is canonically serialised into the content manifest
            // (CanonicalManifestSource, Plasma = row 2016). Lead and effective range
            // move with it. It does NOT touch the frozen protocol vectors, so no
            // version bump — but this belongs to the content gate, not the polish pass.
            plasma.muzzleSpeed = 35f;
            plasma.projectileGravity = 0f;
            plasma.lifetime = 4f;
            plasma.bounces = 0;
            plasma.bounciness = 1f;
            plasma.fuseSeconds = 0f;
            plasma.projectileRadius = 0.3f;
            plasma.sticky = false;
            plasma.damageType = DamageType.Plasma;
            plasma.projectilePrefabName = "Proj_Plasma";
            plasma.automatic = true;
            plasma.viewmodelId = "gun_plasma";
            Save(plasma, TarsiegePaths.WeaponDir, "Plasma");

            // ---- Grenade Launcher: arcing timed bouncer.
            var gl = ScriptableObject.CreateInstance<ProjectileWeaponDef>();
            gl.displayName = "Grenade Launcher";
            gl.weaponId = "GrenadeLauncher";
            gl.reticleId = "default";
            gl.fireInterval = 0.7f;
            gl.energyCostPerShot = 0f;
            gl.ammoType = "grenade";
            gl.maxAmmo = 15;
            gl.ammoPerShot = 1;
            gl.inheritFactor = 0.75f;
            gl.fireSound = Clip("mortar_fire");
            gl.damage = 80f;
            gl.splashRadius = 7f;
            gl.impulseNs = 1400f;
            gl.muzzleSpeed = 40f;
            gl.projectileGravity = 20f;
            gl.lifetime = 8f;
            gl.bounces = 10;
            gl.bounciness = 0.45f;
            gl.fuseSeconds = 2f;
            gl.projectileRadius = 0.12f;
            gl.sticky = false;
            gl.damageType = DamageType.Explosive;
            gl.projectilePrefabName = "Proj_Grenade";
            gl.automatic = false;
            gl.viewmodelId = "gun_grenade";
            Save(gl, TarsiegePaths.WeaponDir, "GrenadeLauncher");

            // ---- Laser Rifle: energy-scaled hitscan sniper (dmg = 20 + 0.8 × energy).
            var laser = ScriptableObject.CreateInstance<HitscanWeaponDef>();
            laser.displayName = "Laser Rifle";
            laser.weaponId = "LaserRifle";
            laser.reticleId = "sniper";
            laser.fireInterval = 1.0f;
            laser.energyCostPerShot = 0f; // drains ALL energy via energyScaled path
            laser.ammoType = "";
            laser.maxAmmo = 0;
            laser.ammoPerShot = 1;
            laser.inheritFactor = 0f;
            laser.fireSound = Clip("laser_fire");
            laser.damage = 20f;
            laser.damageType = DamageType.Energy;
            laser.impulseNs = 100f;
            laser.range = 2000f;
            laser.pelletCount = 1;
            laser.automatic = false;
            laser.spinupSeconds = 0f;
            laser.spreadDegrees = 0f;
            laser.spreadBloomPerSecond = 0f;
            laser.spreadDecayPerSecond = 4f;
            laser.maxSpreadDegrees = 0f;
            laser.energyScaled = true;
            laser.minEnergyToFire = 15f;
            laser.backstab = false;
            laser.tracerFxName = "FX_Tracer";
            laser.impactFxName = "FX_Impact";
            laser.viewmodelId = "gun_laser";
            Save(laser, TarsiegePaths.WeaponDir, "LaserRifle");

            // ---- Mortar: heavy-only long lob, first-bounce armed detonation.
            var mortar = ScriptableObject.CreateInstance<ProjectileWeaponDef>();
            mortar.displayName = "Siege Mortar";
            mortar.weaponId = "Mortar";
            mortar.reticleId = "default";
            mortar.fireInterval = 2.5f;
            mortar.energyCostPerShot = 0f;
            mortar.ammoType = "mortar";
            mortar.maxAmmo = 10;
            mortar.ammoPerShot = 1;
            mortar.inheritFactor = 0.75f;
            mortar.fireSound = Clip("mortar_fire");
            mortar.damage = 140f;
            mortar.splashRadius = 10f;
            mortar.impulseNs = 2500f;
            mortar.muzzleSpeed = 52f;
            mortar.projectileGravity = 20f;
            mortar.lifetime = 12f;
            mortar.bounces = 1;
            mortar.bounciness = 0.42f;
            mortar.fuseSeconds = 2.6f;
            mortar.fuseStartsOnFirstImpact = true;
            mortar.projectileRadius = 0.2f;
            mortar.sticky = false;
            mortar.damageType = DamageType.Explosive;
            // Siege role: ×3 vs BaseObject structures (F0047 matrix measured ~14.5/shell
            // of occluded splash vs a 300 hp generator → ~43.5 → dead in ~7 shells).
            // Anti-infantry damage is untouched: the bonus only applies to BaseObject.
            mortar.bonusVsStructures = 2f;
            mortar.projectilePrefabName = "Proj_Mortar";
            mortar.automatic = false;
            mortar.viewmodelId = "gun_mortar";
            Save(mortar, TarsiegePaths.WeaponDir, "Mortar");

            // ---- Missile Launcher: homing when MissileLock has a target
            // (vehicles/flyers/structures), straight dumbfire otherwise.
            var missile = ScriptableObject.CreateInstance<ProjectileWeaponDef>();
            missile.displayName = "Missile Launcher";
            missile.weaponId = "MissileLauncher";
            missile.reticleId = "missile";
            missile.fireInterval = 1.5f;
            missile.energyCostPerShot = 0f;
            missile.ammoType = "missile";
            missile.maxAmmo = 6;
            missile.ammoPerShot = 1;
            missile.inheritFactor = 0.5f;
            missile.fireSound = Clip("mortar_fire");
            missile.damage = 120f;
            missile.splashRadius = 5f;
            missile.impulseNs = 2000f;
            missile.muzzleSpeed = 40f;
            missile.projectileGravity = 0f;
            missile.lifetime = 10f;
            missile.bounces = 0;
            missile.bounciness = 1f;
            missile.fuseSeconds = 0f;
            missile.projectileRadius = 0.15f;
            missile.sticky = false;
            missile.damageType = DamageType.Explosive;
            missile.projectilePrefabName = "Proj_Missile";
            missile.automatic = false;
            missile.homing = true;
            missile.homingTurnRate = 120f;
            missile.homingAccel = 40f;
            missile.maxSpeed = 110f;
            missile.viewmodelId = "weapon_generic";
            Save(missile, TarsiegePaths.WeaponDir, "MissileLauncher");

            // ---- ELF: energy-drain beam (works on turrets).
            var elf = ScriptableObject.CreateInstance<BeamWeaponDef>();
            elf.displayName = "Drain Beam";
            elf.weaponId = "Elf";
            elf.reticleId = "beam";
            elf.fireInterval = 0.1f;
            elf.energyCostPerShot = 0f;
            elf.ammoType = "";
            elf.maxAmmo = 0;
            elf.ammoPerShot = 1;
            elf.inheritFactor = 0f;
            elf.fireSound = Clip("elf_loop");
            elf.mode = BeamMode.Elf;
            elf.range = 18f;
            elf.energyDrainPerSecond = 3f;
            elf.beamRadius = 0.4f;
            elf.beamColor = new Color(0.35f, 1f, 0.6f);
            elf.healPerSecond = 0f;
            elf.selfHealPerSecond = 0f;
            elf.targetEnergyDrainPerSecond = 30f;
            elf.viewmodelId = "gun_elf";
            Save(elf, TarsiegePaths.WeaponDir, "Elf");

            // ---- Shocklance: short-range energy stab, ×2 from behind.
            var lance = ScriptableObject.CreateInstance<HitscanWeaponDef>();
            lance.displayName = "Shock Lance";
            lance.weaponId = "Shocklance";
            lance.reticleId = "default";
            lance.fireInterval = 1.0f;
            lance.energyCostPerShot = 15f;
            lance.ammoType = "";
            lance.maxAmmo = 0;
            lance.ammoPerShot = 1;
            lance.inheritFactor = 0f;
            lance.fireSound = Clip("blaster_fire");
            lance.damage = 60f;
            lance.damageType = DamageType.Energy;
            lance.impulseNs = 800f;
            // 8 m, not 6: the ray starts at the muzzle and must cover the advertised
            // ~6 m engagement envelope including muzzle offset and aim slant (F0047
            // tested at 6.1 m and the 6 m ray sat exactly on the miss boundary).
            lance.range = 8f;
            lance.pelletCount = 1;
            lance.automatic = false;
            lance.spinupSeconds = 0f;
            lance.spreadDegrees = 0f;
            lance.spreadBloomPerSecond = 0f;
            lance.spreadDecayPerSecond = 4f;
            lance.maxSpreadDegrees = 0f;
            lance.energyScaled = false;
            lance.minEnergyToFire = 0f;
            lance.backstab = true;
            lance.tracerFxName = "FX_Tracer";
            lance.impactFxName = "FX_Impact";
            lance.viewmodelId = "weapon_generic";
            Save(lance, TarsiegePaths.WeaponDir, "Shocklance");

            // ---- Hand Grenade: thrown via G; muzzleSpeed 20 + inherit 1.0 per WeaponController.
            var nade = ScriptableObject.CreateInstance<ProjectileWeaponDef>();
            nade.displayName = "Burst Grenade";
            nade.weaponId = "HandGrenade";
            nade.reticleId = "default";
            nade.fireInterval = 0.8f;
            nade.energyCostPerShot = 0f;
            nade.ammoType = ""; // grenade count handled by AmmoInventory.TryUseGrenade
            nade.maxAmmo = 0;
            nade.ammoPerShot = 1;
            nade.inheritFactor = 1.0f;
            nade.fireSound = null;
            nade.damage = 85f;
            nade.splashRadius = 7f;
            nade.impulseNs = 1600f;
            nade.muzzleSpeed = 20f;
            nade.projectileGravity = 20f;
            nade.lifetime = 8f;
            nade.bounces = 3;
            nade.bounciness = 0.4f;
            nade.fuseSeconds = 2.5f;
            nade.projectileRadius = 0.12f;
            nade.sticky = false;
            nade.damageType = DamageType.Explosive;
            nade.projectilePrefabName = "Proj_Grenade";
            nade.automatic = false;
            nade.viewmodelId = ""; // thrown, no held viewmodel
            Save(nade, TarsiegePaths.WeaponDir, "HandGrenade");

            // ---- Mine: proximity deployable (B key; DeployableMine handles arming).
            var mine = ScriptableObject.CreateInstance<DeployableWeaponDef>();
            mine.displayName = "Grip Mine";
            mine.weaponId = "Mine";
            mine.reticleId = "default";
            mine.fireInterval = 0.5f;
            mine.energyCostPerShot = 0f;
            mine.ammoType = ""; // mine count handled by AmmoInventory.TryUseMine
            mine.maxAmmo = 0;
            mine.ammoPerShot = 1;
            mine.inheritFactor = 0f;
            mine.fireSound = null;
            mine.deployPrefabName = "Dep_Mine";
            mine.placeRange = 3f;
            mine.maxSlopeAngle = 40f;
            mine.maxLive = 3;
            mine.clearanceRadius = 0.5f;
            mine.viewmodelId = ""; // dropped, no held viewmodel
            Save(mine, TarsiegePaths.WeaponDir, "Mine");

            // ---- Repair Tool: heal beam, revives base objects past 20%.
            var repair = ScriptableObject.CreateInstance<BeamWeaponDef>();
            repair.displayName = "Mender";
            repair.weaponId = "RepairTool";
            repair.reticleId = "beam";
            repair.fireInterval = 0.1f;
            repair.energyCostPerShot = 0f;
            repair.ammoType = "";
            repair.maxAmmo = 0;
            repair.ammoPerShot = 1;
            repair.inheritFactor = 0f;
            repair.fireSound = Clip("repair_loop");
            repair.mode = BeamMode.Repair;
            repair.range = 15f;
            repair.energyDrainPerSecond = 8f;
            repair.beamRadius = 0.4f;
            // RED. Repair and Targeting share one source model and now share one
            // first-person placement, so colour is the only thing telling them apart in
            // the hand: repair reads red, targeting reads green.
            repair.beamColor = new Color(1f, 0.22f, 0.18f);
            repair.healPerSecond = 25f;
            repair.selfHealPerSecond = 10f;
            repair.targetEnergyDrainPerSecond = 0f;
            repair.viewmodelId = "gun_repair";
            Save(repair, TarsiegePaths.WeaponDir, "RepairTool");

            // ---- Targeting Laser: paints a point for the HUD / future fire support.
            var tl = ScriptableObject.CreateInstance<BeamWeaponDef>();
            tl.displayName = "Marker";
            tl.weaponId = "TargetingLaser";
            tl.reticleId = "beam";
            tl.fireInterval = 0.1f;
            tl.energyCostPerShot = 0f;
            tl.ammoType = "";
            tl.maxAmmo = 0;
            tl.ammoPerShot = 1;
            tl.inheritFactor = 0f;
            // Was null — which made a remotely-held targeting laser entirely
            // imperceptible (no line without aim pitch, and no sound at all).
            // The loop is the beam cue's only remote leg until the spot atom lands.
            tl.fireSound = Clip("targeting_loop");
            tl.mode = BeamMode.TargetingLaser;
            tl.range = 300f;
            // Nonzero so firing has an observable cost signature (F0047 read the free
            // beam as inert); it also gates painting behind the energy economy.
            tl.energyDrainPerSecond = 10f;
            tl.beamRadius = 0.2f;
            // GREEN — see the repair note above. Red now belongs to the repair gun.
            tl.beamColor = new Color(0.24f, 1f, 0.42f);
            tl.healPerSecond = 0f;
            tl.selfHealPerSecond = 0f;
            tl.targetEnergyDrainPerSecond = 0f;
            tl.viewmodelId = "gun_targeting";
            Save(tl, TarsiegePaths.WeaponDir, "TargetingLaser");

            // ---- Vehicle weapons.
            var vb = ScriptableObject.CreateInstance<ProjectileWeaponDef>();
            vb.displayName = "Pulse Cannon";
            vb.weaponId = "VehicleBlaster";
            vb.reticleId = "default";
            vb.fireInterval = 0.125f;
            vb.energyCostPerShot = 3f;
            vb.ammoType = "";
            vb.maxAmmo = 0;
            vb.ammoPerShot = 1;
            vb.inheritFactor = 1.0f;
            vb.fireSound = Clip("blaster_fire");
            vb.damage = 14f;
            vb.splashRadius = 0f;
            vb.impulseNs = 200f;
            vb.muzzleSpeed = 120f;
            vb.projectileGravity = 0f;
            vb.lifetime = 4f;
            vb.bounces = 0;
            vb.bounciness = 1f;
            vb.fuseSeconds = 0f;
            vb.projectileRadius = 0.1f;
            vb.sticky = false;
            vb.damageType = DamageType.Energy;
            vb.projectilePrefabName = "Proj_Blaster";
            vb.automatic = true;
            vb.viewmodelId = ""; // vehicle-mounted, no held viewmodel
            Save(vb, TarsiegePaths.WeaponDir, "VehicleBlaster");

            var bomb = ScriptableObject.CreateInstance<ProjectileWeaponDef>();
            bomb.displayName = "Drop Bomb";
            bomb.weaponId = "HavocBomb";
            bomb.reticleId = "default";
            bomb.fireInterval = 0.6f;
            bomb.energyCostPerShot = 0f;
            bomb.ammoType = "";
            bomb.maxAmmo = 0;
            bomb.ammoPerShot = 1;
            bomb.inheritFactor = 1.0f;
            bomb.fireSound = Clip("mortar_fire");
            bomb.damage = 200f;
            bomb.splashRadius = 12f;
            bomb.impulseNs = 3000f;
            bomb.muzzleSpeed = 0f;
            bomb.projectileGravity = 20f;
            bomb.lifetime = 15f;
            bomb.bounces = 0;
            bomb.bounciness = 1f;
            bomb.fuseSeconds = 0f;
            bomb.projectileRadius = 0.3f;
            bomb.sticky = false;
            bomb.damageType = DamageType.Explosive;
            bomb.projectilePrefabName = "Proj_Bomb";
            bomb.automatic = false;
            bomb.viewmodelId = ""; // vehicle-mounted, no held viewmodel
            Save(bomb, TarsiegePaths.WeaponDir, "HavocBomb");
        }

        // ========================================================== turret weaponry

        static void ForgeTurretProjectilesAndBarrels()
        {
            // Turret-only projectile defs live beside the barrels in Data/Turrets/ so
            // they never appear in player loadout lookups (which key on Data/Weapons/).
            ProjectileWeaponDef aaShot = TurretShot("TurretAAShot", damage: 25f, splash: 0f,
                impulse: 300f, speed: 150f, gravity: 0f, lifetime: 3f, radius: 0.12f,
                type: DamageType.Kinetic, prefab: "Proj_TurretAA");
            ProjectileWeaponDef plasmaShot = TurretShot("TurretPlasmaShot", damage: 60f, splash: 4f,
                impulse: 800f, speed: 55f, gravity: 0f, lifetime: 5f, radius: 0.3f,
                type: DamageType.Plasma, prefab: "Proj_TurretPlasma");
            ProjectileWeaponDef mortarShot = TurretShot("TurretMortarShot", damage: 140f, splash: 10f,
                impulse: 2500f, speed: 65f, gravity: 20f, lifetime: 14f, radius: 0.2f,
                type: DamageType.Explosive, prefab: "Proj_TurretMortar");
            ProjectileWeaponDef turretMissile = TurretShot("TurretMissile", damage: 110f, splash: 5f,
                impulse: 2000f, speed: 70f, gravity: 0f, lifetime: 10f, radius: 0.15f,
                type: DamageType.Explosive, prefab: "Proj_Missile");
            turretMissile.homing = true;
            turretMissile.homingTurnRate = 120f;
            turretMissile.homingAccel = 40f;
            turretMissile.maxSpeed = 110f;
            EditorUtility.SetDirty(turretMissile);
            ProjectileWeaponDef clampShot = TurretShot("ClampShot", damage: 12f, splash: 0f,
                impulse: 100f, speed: 120f, gravity: 0f, lifetime: 1.5f, radius: 0.08f,
                type: DamageType.Energy, prefab: "Proj_Blaster");

            Barrel("AABarrel", "AA Sentry", aaShot, range: 350f, interval: 0.67f, energy: 2f,
                yawSpeed: 120f, pitchSpeed: 90f, minPitch: -10f, maxPitch: 85f, tolerance: 3f,
                pref: TargetPreference.PreferFlyers, prefMult: 3f, ballistic: false, minRange: 0f);
            Barrel("PlasmaBarrel", "Plasma Sentry", plasmaShot, range: 200f, interval: 1.1f, energy: 6f,
                yawSpeed: 100f, pitchSpeed: 70f, minPitch: -15f, maxPitch: 60f, tolerance: 3f,
                pref: TargetPreference.Any, prefMult: 1f, ballistic: false, minRange: 0f);
            Barrel("MortarBarrel", "Mortar Sentry", mortarShot, range: 300f, interval: 4f, energy: 10f,
                yawSpeed: 60f, pitchSpeed: 50f, minPitch: 10f, maxPitch: 85f, tolerance: 4f,
                pref: TargetPreference.Any, prefMult: 1f, ballistic: true, minRange: 40f);
            Barrel("MissileBarrel", "Missile Sentry", turretMissile, range: 350f, interval: 3f, energy: 8f,
                yawSpeed: 90f, pitchSpeed: 80f, minPitch: -5f, maxPitch: 85f, tolerance: 5f,
                pref: TargetPreference.VehiclesOnly, prefMult: 1f, ballistic: false, minRange: 0f);
            Barrel("ClampBarrel", "Clamp Sentry", clampShot, range: 75f, interval: 0.25f, energy: 1f,
                yawSpeed: 180f, pitchSpeed: 120f, minPitch: -30f, maxPitch: 85f, tolerance: 4f,
                pref: TargetPreference.Any, prefMult: 1f, ballistic: false, minRange: 0f);
        }

        static ProjectileWeaponDef TurretShot(string shotName, float damage, float splash,
            float impulse, float speed, float gravity, float lifetime, float radius,
            DamageType type, string prefab)
        {
            var p = ScriptableObject.CreateInstance<ProjectileWeaponDef>();
            p.displayName = shotName switch
            {
                "TurretAAShot" => "AA Sentry Shot",
                "TurretPlasmaShot" => "Plasma Sentry Shot",
                "TurretMortarShot" => "Mortar Sentry Shot",
                "TurretMissile" => "Missile Sentry Shot",
                "ClampShot" => "Clamp Sentry Shot",
                _ => shotName
            };
            p.weaponId = shotName;
            p.reticleId = "default";
            p.fireInterval = 1f; // pacing lives on the barrel def
            p.energyCostPerShot = 0f; // energy drained by BaseTurret via barrel.energyPerShot
            p.ammoType = "";
            p.maxAmmo = 0;
            p.ammoPerShot = 1;
            p.inheritFactor = 0f;
            p.fireSound = null;
            p.damage = damage;
            p.splashRadius = splash;
            p.impulseNs = impulse;
            p.muzzleSpeed = speed;
            p.projectileGravity = gravity;
            p.lifetime = lifetime;
            p.bounces = 0;
            p.bounciness = 1f;
            p.fuseSeconds = 0f;
            p.projectileRadius = radius;
            p.sticky = false;
            p.damageType = type;
            p.projectilePrefabName = prefab;
            p.automatic = false;
            p.homing = false;
            return Save(p, TarsiegePaths.TurretDir, shotName);
        }

        static void Barrel(string barrelName, string display, ProjectileWeaponDef projectile,
            float range, float interval, float energy, float yawSpeed, float pitchSpeed,
            float minPitch, float maxPitch, float tolerance, TargetPreference pref,
            float prefMult, bool ballistic, float minRange)
        {
            var b = ScriptableObject.CreateInstance<TurretBarrelDef>();
            b.displayName = display;
            b.barrelId = barrelName;
            b.projectile = projectile;
            b.range = range;
            b.fireInterval = interval;
            b.energyPerShot = energy;
            b.traverseYawSpeed = yawSpeed;
            b.pitchSpeed = pitchSpeed;
            b.minPitch = minPitch;
            b.maxPitch = maxPitch;
            b.aimToleranceDegrees = tolerance;
            b.preference = pref;
            b.preferenceMultiplier = prefMult;
            b.useBallisticArc = ballistic;
            b.minRange = minRange;
            Save(b, TarsiegePaths.TurretDir, barrelName);
        }

        // ===================================================================== packs

        static void ForgePacks()
        {
            // Passives.
            Pack("EnergyPack", "Surge Rig", PackKind.Passive, PassiveEffect.EnergyBoost,
                param1: 1.35f, param2: 15f);
            Pack("ShieldPack", "Aegis Rig", PackKind.Passive, PassiveEffect.Shield);
            Pack("AmmoPack", "Reserve Rig", PackKind.Passive, PassiveEffect.AmmoBoost, param1: 1.5f);

            // Active toggles. PackController keys behaviour off the packId substring
            // (Repair / Jammer / Cloak) — param1 = heal rate for Repair, radius for Jammer.
            Pack("RepairPack", "Mend Rig", PackKind.ActiveToggle, drain: 9f, param1: 12f);
            Pack("JammerPack", "Hush Rig", PackKind.ActiveToggle, drain: 7f, param1: 40f);
            Pack("CloakPack", "Veil Rig", PackKind.ActiveToggle, drain: 12f);

            // Deployables ("Satchel" in the id triggers the two-press satchel flow).
            Pack("DeployInvStation", "Field Cache", PackKind.Deployable,
                deploy: "Dep_InvStation", maxDeployed: 1);
            Pack("DeployTurret", "Field Sentry", PackKind.Deployable,
                deploy: "Dep_Turret", maxDeployed: 2);
            Pack("DeployPulseSensor", "Pulse Beacon", PackKind.Deployable,
                deploy: "Dep_PulseSensor", maxDeployed: 2);
            Pack("DeployMotionSensor", "Trip Sensor", PackKind.Deployable,
                deploy: "Dep_MotionSensor", maxDeployed: 2);
            Pack("SatchelPack", "Breach Charge", PackKind.Deployable,
                deploy: "Dep_Satchel", maxDeployed: 1);
        }

        static void Pack(string packId, string display, PackKind kind,
            PassiveEffect passive = PassiveEffect.None, float drain = 0f,
            string deploy = "", int maxDeployed = 1, float param1 = 0f, float param2 = 0f)
        {
            var p = ScriptableObject.CreateInstance<PackDefinition>();
            p.displayName = display;
            p.packId = packId;
            p.kind = kind;
            p.energyDrainPerSecond = drain;
            p.deployPrefabName = deploy;
            p.maxDeployed = maxDeployed;
            p.passiveEffect = passive;
            p.param1 = param1;
            p.param2 = param2;
            Save(p, TarsiegePaths.PackDir, packId);
        }

        // ================================================================== vehicles

        static void ForgeVehicles()
        {
            var shrike = ScriptableObject.CreateInstance<VehicleDefinition>();
            shrike.displayName = "Dart";
            shrike.vehicleId = "Shrike";
            shrike.prefabName = "Vehicle_Shrike";
            shrike.maxHealth = 300f;
            shrike.mass = 900f;
            shrike.maxSpeed = 85f;
            shrike.boostMaxSpeed = 120f;
            shrike.thrustAccel = 35f;
            shrike.strafeFactor = 0.6f;
            shrike.vertUpAccel = 25f;
            shrike.vertDownAccel = 15f;
            shrike.boostAccel = 70f;
            shrike.boostEnergyPerSecond = 25f;
            shrike.energyCapacity = 100f;
            shrike.energyRegen = 20f;
            shrike.pitchYawSpeed = 120f;
            shrike.maxBank = 60f;
            shrike.hoverAssistFullHeight = 3f;
            shrike.hoverAssistFadeHeight = 6f;
            shrike.flares = 6;
            shrike.flareCooldown = 2f;
            shrike.crashDamageK = 0.04f;
            shrike.crashMinSpeed = 12f;
            shrike.explosionDamage = 120f;
            shrike.explosionRadius = 8f;
            Save(shrike, TarsiegePaths.VehicleDir, "Shrike");

            var havoc = ScriptableObject.CreateInstance<VehicleDefinition>();
            havoc.displayName = "Rook";
            havoc.vehicleId = "Havoc";
            havoc.prefabName = "Vehicle_Havoc";
            havoc.maxHealth = 900f;
            havoc.mass = 3500f;
            havoc.maxSpeed = 45f;
            havoc.boostMaxSpeed = 45f;
            havoc.thrustAccel = 25f;
            havoc.strafeFactor = 0.5f;
            havoc.vertUpAccel = 20f;
            havoc.vertDownAccel = 12f;
            havoc.boostAccel = 0f; // no boost
            havoc.boostEnergyPerSecond = 0f;
            havoc.energyCapacity = 100f;
            havoc.energyRegen = 20f;
            havoc.pitchYawSpeed = 60f;
            havoc.maxBank = 30f;
            havoc.hoverAssistFullHeight = 4f;
            havoc.hoverAssistFadeHeight = 8f;
            havoc.flares = 8;
            havoc.flareCooldown = 2f;
            havoc.crashDamageK = 0.022f;
            havoc.crashMinSpeed = 18f;
            havoc.explosionDamage = 200f;
            havoc.explosionRadius = 12f;
            Save(havoc, TarsiegePaths.VehicleDir, "Havoc");
        }

        internal static void ForgeJetpackPostures()
        {
            var set = ScriptableObject.CreateInstance<JetpackPostureSet>();
            set.Configure(new[]
            {
                JetpackTierPostures(
                    JetpackArmorTier.Light,
                    new[]
                    {
                        JetpackRole("UL", JetpackPodSide.Left, 0,
                            JetpackPodFunction.BackAuthority, 0.02f),
                        JetpackRole("UR", JetpackPodSide.Right, 0,
                            JetpackPodFunction.BackAuthority, 0.03f),
                        JetpackRole("LL", JetpackPodSide.Left, 1,
                            JetpackPodFunction.SkiRotor, 0.04f),
                        JetpackRole("LR", JetpackPodSide.Right, 1,
                            JetpackPodFunction.SkiRotor, 0.05f),
                    },
                    // Light now follows Medium's readable four-pack topology while
                    // retaining the cylindrical turbine silhouette.
                    //
                    // Convention: pods thrust along local -Y, so Quaternion.Euler(_,0,z)
                    // maps that to (sin z, -cos z, 0). |z| = 90 is straight out to the
                    // side; ABOVE 90 is out-and-UP, BELOW 90 is out-and-DOWN.
                    //
                    new[] { 5f, -5f, -8f, 8f },
                    new[] { -124f, 124f, -30f, 30f },
                    new[] { -128f, 128f, -34f, 34f },
                    new[] { -108f, 108f, -62f, 62f },
                    new[] { -138f, 138f, -18f, 18f }),
                JetpackTierPostures(
                    JetpackArmorTier.Medium,
                    new[]
                    {
                        JetpackRole("UL", JetpackPodSide.Left, 0,
                            JetpackPodFunction.BackAuthority, 0.055f),
                        JetpackRole("UR", JetpackPodSide.Right, 0,
                            JetpackPodFunction.BackAuthority, 0.070f),
                        JetpackRole("LL", JetpackPodSide.Left, 1,
                            JetpackPodFunction.SkiRotor, 0f),
                        JetpackRole("LR", JetpackPodSide.Right, 1,
                            JetpackPodFunction.SkiRotor, 0.015f),
                    },
                    new[] { 1f, -1f, -8f, 8f },
                    new[] { -118f, 118f, -40f, 40f },
                    new[] { -122f, 122f, -44f, 44f },
                    new[] { -108f, 108f, -62f, 62f },
                    new[] { -135f, 135f, -24f, 24f }),
                JetpackTierPostures(
                    JetpackArmorTier.Heavy,
                    new[]
                    {
                        JetpackRole("L", JetpackPodSide.Left, 0,
                            JetpackPodFunction.InnerSkiRail, 0f),
                        JetpackRole("R", JetpackPodSide.Right, 0,
                            JetpackPodFunction.InnerSkiRail, 0.015f),
                    },
                    new[] { -7f, 7f },
                    new[] { -40f, 40f },
                    new[] { -44f, 44f },
                    new[] { -18f, 18f },
                    new[] { -58f, 58f }),
            });
            Save(set, "Data/Presentation/", "JetpackPostures");
        }

        static JetpackPostureSet.PodRole JetpackRole(
            string id,
            JetpackPodSide side,
            int layer,
            JetpackPodFunction function,
            float delay)
        {
            return new JetpackPostureSet.PodRole
            {
                id = id,
                side = side,
                layer = layer,
                function = function,
                deploymentDelay = delay,
            };
        }

        static JetpackPostureSet.TierSet JetpackTierPostures(
            JetpackArmorTier tier,
            JetpackPostureSet.PodRole[] roles,
            float[] stowed,
            float[] armed,
            float[] thrust,
            float[] ski,
            float[] airbrake)
        {
            return new JetpackPostureSet.TierSet
            {
                tier = tier,
                roles = roles,
                postures = new[]
                {
                    JetpackPosture(Tarsiege.JetpackPosture.Stowed, stowed,
                        0f, 4.2f, 0.84f, 0.06f),
                    JetpackPosture(Tarsiege.JetpackPosture.Armed, armed,
                        -0.004f, 5.0f, 0.78f, 0.18f),
                    JetpackPosture(Tarsiege.JetpackPosture.Thrust, thrust,
                        -0.012f, 7.0f, 0.74f, 1f),
                    JetpackPosture(Tarsiege.JetpackPosture.Ski, ski,
                        -0.025f, 5.8f, 0.80f, 0.64f),
                    JetpackPosture(Tarsiege.JetpackPosture.Airbrake, airbrake,
                        0.016f, 6.2f, 0.76f, 0.88f, 28f),
                },
            };
        }

        static JetpackPostureSet.Posture JetpackPosture(
            Tarsiege.JetpackPosture posture,
            float[] zAngles,
            float socketRail,
            float frequency,
            float zeta,
            float authority,
            float pitch = 0f)
        {
            var pods = new JetpackPostureSet.PolePose[zAngles.Length];
            for (int i = 0; i < pods.Length; i++)
            {
                float sidePitch = (i & 1) == 0 ? pitch : -pitch;
                pods[i] = new JetpackPostureSet.PolePose
                {
                    restRotation = Quaternion.Euler(
                        sidePitch, 0f, zAngles[i]),
                    socketOffset = new Vector3(0f, socketRail, 0f),
                    springFrequency = frequency,
                    springZeta = zeta,
                    authorityScale = authority,
                };
            }

            return new JetpackPostureSet.Posture
            {
                posture = posture,
                pods = pods,
            };
        }
    }
}
