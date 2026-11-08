using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Fits the imported base art (BaseStructureForge output) onto the forged gameplay
    /// prefabs: the Sci-Fi Shield Generator onto Generator, and the rocket / machine-gun
    /// turret rig onto BaseTurret.
    ///
    /// PRESENTATION ONLY, and deliberately so. Nothing here touches a collider, a Health,
    /// a BaseTurret field, a team or a barrel definition — the imported meshes are parented
    /// INTO the existing slots (Base, Yaw/Yoke, Pitch/Barrel_*) rather than replacing them.
    /// Three things fall out of that choice:
    ///   • BaseTurret's yaw/pitch/muzzle transforms keep their forged rest orientation, so
    ///     its identity-relative aim maths (localRotation = Euler(-elev, 0, 0)) still holds.
    ///     Driving the artist's IK bones directly would have needed their rest pose baked in.
    ///   • SceneForge's per-instance barrel selection keeps working untouched: it walks the
    ///     pitch pivot's children looking for "Barrel_*" and activates one. Those objects
    ///     still exist with the same names AND the same fileIDs, so the SetActive overrides
    ///     already saved in TarsiegeSandbox.unity still resolve. No scene re-forge needed.
    ///   • Reverting is deleting one child per slot.
    /// The procedural renderer it replaces is DISABLED, not deleted: it is the reference
    /// bounds every fit is computed against, so a second run with no intervening ForgePrefabs
    /// still has something to measure.
    ///
    /// Chained from the tail of PrefabForge.Run — that forge rebuilds BaseObjects from
    /// primitives, so anything applied here dies on every re-forge unless it re-applies
    /// there (the same rule that cost the FX payloads and the ship hulls).
    /// </summary>
    internal static class BaseVisualForge
    {
        const string BaseDir = "Assets/Resources/Prefabs/BaseObjects/";
        const string ArtDir = "Assets/Resources/Structures/";
        const string ArtChild = "ImportedArt";

        /// <summary>How an imported group is scaled against the mesh it replaces.</summary>
        enum Fit
        {
            /// <summary>Match the reference footprint (mounts, towers, the generator body).</summary>
            Footprint,
            /// <summary>Match the reference length along +Z (barrels, which fire that way).</summary>
            Length,
        }

        sealed class Slot
        {
            public string prefab;   // prefab file name under BaseDir
            public string path;     // "/"-separated child path to the slot GameObject
            public string art;      // art prefab under ArtDir
            public Fit fit;
            /// <summary>Applied before measuring, for art whose authored up-axis is not +Y.</summary>
            public Vector3 euler;
            /// <summary>Sibling renderers to hide as well (procedural trim the art supersedes).</summary>
            public string[] alsoHide;
            /// <summary>Keep the imported Animator running (art that is a live machine).</summary>
            public bool animated;
            /// <summary>Add the looping energy plume on top of the fitted art.</summary>
            public bool energyFx;
        }

        // Rocket rig onto the two arcing/lock-on barrels, machine gun onto the two
        // direct-fire ones. Mount and yoke are shared: both rigs ship the same ones.
        static readonly Slot[] Slots =
        {
            // Standing the generator up is BaseStructureForge's job (it derives the model's
            // up-axis from its own part names). The procedural emissive ring goes: at 2.05 m
            // it floats through the imported hull, which brings its own lit copper coils.
            new Slot { prefab = "Generator", path = "Core",
                art = "ShieldGenerator/ShieldGenerator", fit = Fit.Footprint,
                alsoHide = new[] { "Trim" }, animated = true, energyFx = true },

            new Slot { prefab = "BaseTurret", path = "Base",
                art = "Turrets/TurretMount", fit = Fit.Footprint },
            new Slot { prefab = "BaseTurret", path = "Yaw/Yoke",
                art = "Turrets/TurretYoke", fit = Fit.Footprint },
            new Slot { prefab = "BaseTurret", path = "Yaw/Pitch/Barrel_AA",
                art = "Turrets/TurretGun", fit = Fit.Length },
            new Slot { prefab = "BaseTurret", path = "Yaw/Pitch/Barrel_Plasma",
                art = "Turrets/TurretGun", fit = Fit.Length },
            new Slot { prefab = "BaseTurret", path = "Yaw/Pitch/Barrel_Mortar",
                art = "Turrets/TurretRocket", fit = Fit.Length },
            new Slot { prefab = "BaseTurret", path = "Yaw/Pitch/Barrel_Missile",
                art = "Turrets/TurretRocket", fit = Fit.Length },
        };

        [MenuItem("Let Gravity Wait/Structures/Forge Station Visuals")]
        internal static void RunFromMenu()
        {
            Run();
            AssetDatabase.SaveAssets();
        }

        internal static void Run()
        {
            BaseStructureForge.EnsureBuilt();

            // Group by prefab: LoadPrefabContents/SaveAsPrefabAsset is the expensive part,
            // and the turret takes six slots.
            var byPrefab = new Dictionary<string, List<Slot>>();
            foreach (Slot s in Slots)
            {
                if (!byPrefab.TryGetValue(s.prefab, out var list))
                    byPrefab[s.prefab] = list = new List<Slot>();
                list.Add(s);
            }

            int applied = 0;
            foreach (var pair in byPrefab) applied += ApplyTo(pair.Key, pair.Value);
            AssetDatabase.SaveAssets();
            Forge.Ok("BaseVisualForge: " + applied + "/" + Slots.Length + " slots wired");
        }

        static int ApplyTo(string prefabName, List<Slot> slots)
        {
            string path = BaseDir + prefabName + ".prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
            {
                Debug.LogWarning("[BaseVisual] missing prefab " + path + " — run ForgePrefabs first.");
                return 0;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(path);
            int applied = 0;
            try
            {
                foreach (Slot s in slots) if (Fill(root, s)) applied++;
                if (applied == 0) return 0;
                PrefabUtility.SaveAsPrefabAsset(root, path, out bool ok);
                if (!ok) Debug.LogWarning("[BaseVisual] save failed " + path);
                else Forge.Ok(path + " <- " + applied + " imported group(s)");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            return applied;
        }

        // The coil colour BaseStructureForge lights the copper with. The plume matching the
        // model's own emissives is what makes it read as this machine's output rather than
        // a generic effect bolted on top; the team trim it replaces was the other option and
        // it lost, because the base already states the team everywhere else.
        static readonly Color EnergyColor = new Color(0.92f, 0.44f, 0.16f);

        /// <summary>
        /// A slow upward plume of energy motes, sized from the art's own bounds so it
        /// survives a rescale. Presentation only: no collider, no gameplay hook, and no
        /// audio (PoweredObject already owns the generator hum).
        ///
        /// No Light component, deliberately. One point light per generator put the scene at
        /// 34 of a hard 32 and RunSmoke went red. The glow instead comes from the model's own
        /// emissive copper coils (BaseStructureForge lights them at 2400 nits) and from this
        /// additive plume, neither of which costs a light slot.
        /// </summary>
        static void AddEnergyFx(GameObject visual, Bounds b)
        {
            float radius = Mathf.Max(0.2f, Mathf.Min(b.size.x, b.size.z) * 0.35f);

            var go = new GameObject("EnergyFx");
            go.transform.SetParent(visual.transform, false);
            // Bounds are world-space; the parent may be scaled, so convert.
            go.transform.position = b.center;
            go.layer = visual.layer;

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 4f;
            main.loop = true;
            main.playOnAwake = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 2.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 1.1f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.16f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                EnergyColor, new Color(1f, 0.82f, 0.55f));
            main.gravityModifier = -0.05f;   // motes drift up, not fall
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 64;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 14f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Donut;
            shape.radius = radius;
            shape.donutRadius = radius * 0.25f;
            shape.rotation = new Vector3(-90f, 0f, 0f);  // ring lies flat, plume goes up

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial =
                AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_Particle_Add.mat");
            if (renderer.sharedMaterial == null)
                Debug.LogWarning("[BaseVisual] M_Particle_Add missing — the plume renders " +
                                 "with the error shader. Run ForgePrefabs (ForgeParticleMaterials).");
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        static bool Fill(GameObject root, Slot s)
        {
            Transform slot = root.transform.Find(s.path);
            if (slot == null)
            {
                Debug.LogWarning("[BaseVisual] " + s.prefab + ": no slot at '" + s.path +
                                 "' — PrefabForge's hierarchy changed; update BaseVisualForge.Slots.");
                return false;
            }

            var art = AssetDatabase.LoadAssetAtPath<GameObject>(ArtDir + s.art + ".prefab");
            if (art == null)
            {
                // Absent third-party source is a supported state: the procedural art stays.
                Debug.LogWarning("[BaseVisual] " + s.prefab + "/" + s.path + ": no imported art at " +
                                 ArtDir + s.art + ".prefab — keeping the forged mesh. " +
                                 "Run ForgeBaseStructures with the download staged.");
                return false;
            }

            // Reset a previous run: drop the old art and un-hide the reference renderer.
            Transform old = slot.Find(ArtChild);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var reference = slot.GetComponent<MeshRenderer>();
            if (reference == null)
            {
                Debug.LogWarning("[BaseVisual] " + s.prefab + "/" + s.path +
                                 ": slot carries no MeshRenderer to measure against.");
                return false;
            }
            reference.enabled = true;
            Bounds refBounds = reference.bounds;
            if (refBounds.size.x <= 1e-4f || refBounds.size.z <= 1e-4f)
            {
                Debug.LogWarning("[BaseVisual] " + s.prefab + "/" + s.path +
                                 ": degenerate reference bounds " + refBounds.size);
                return false;
            }

            var visual = (GameObject)PrefabUtility.InstantiatePrefab(art);
            PrefabUtility.UnpackPrefabInstance(visual, PrefabUnpackMode.Completely,
                InteractionMode.AutomatedAction);
            visual.name = ArtChild;
            visual.transform.SetParent(slot, false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.Euler(s.euler);
            visual.transform.localScale = Vector3.one;

            Bounds b = BaseStructureForge.RenderBounds(visual);
            if (b.size.sqrMagnitude < 1e-6f)
            {
                Debug.LogWarning("[BaseVisual] " + s.prefab + "/" + s.path + ": art '" + s.art +
                                 "' has no renderable geometry.");
                Object.DestroyImmediate(visual);
                return false;
            }

            // Footprint fits inside the reference box on ALL THREE axes, so the swap can
            // never grow a structure past the collider a player shoots and skis into.
            // Length matches +Z only: a barrel that fired short of its own muzzle would
            // be worse than one slightly fatter than the placeholder it replaces.
            float scale = s.fit == Fit.Length
                ? refBounds.size.z / Mathf.Max(b.size.z, 1e-4f)
                : Mathf.Min(refBounds.size.x / Mathf.Max(b.size.x, 1e-4f),
                            Mathf.Min(refBounds.size.y / Mathf.Max(b.size.y, 1e-4f),
                                      refBounds.size.z / Mathf.Max(b.size.z, 1e-4f)));
            visual.transform.localScale = Vector3.one * scale;

            b = BaseStructureForge.RenderBounds(visual);
            // Ground the visual: bottom-align to reference minY so the generator
            // never floats when the fit scales non-uniformly. XZ stays centered.
            Vector3 delta = refBounds.center - b.center;
            delta.y = refBounds.min.y - b.min.y;
            visual.transform.position += delta;

            foreach (var t in visual.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = slot.gameObject.layer;
            // A visual never brings collision, physics or its own animation: the forged
            // colliders are the gameplay shape and BaseTurret owns the motion.
            foreach (var c in visual.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(c);
            foreach (var rb in visual.GetComponentsInChildren<Rigidbody>(true))
                Object.DestroyImmediate(rb);
            foreach (var an in visual.GetComponentsInChildren<Animator>(true))
                an.enabled = s.animated;
            if (s.energyFx) AddEnergyFx(visual, BaseStructureForge.RenderBounds(visual));

            reference.enabled = false;
            if (s.alsoHide != null)
                foreach (string sibling in s.alsoHide)
                {
                    Transform t = slot.parent != null ? slot.parent.Find(sibling) : null;
                    var mr = t != null ? t.GetComponent<MeshRenderer>() : null;
                    if (mr != null) mr.enabled = false;
                    else Debug.LogWarning("[BaseVisual] " + s.prefab + ": no sibling '" + sibling +
                                          "' to hide beside " + s.path);
                }
            if (s.energyFx) Debug.Log("[BaseVisual] " + s.prefab + "/" + s.path + ": energy plume");
            Debug.Log("[BaseVisual] " + s.prefab + "/" + s.path + " <- " + s.art +
                      " (scale " + scale.ToString("F3") + ", " + s.fit + " fit, size " +
                      BaseStructureForge.RenderBounds(visual).size.ToString("F2") + ")");
            return true;
        }
    }
}
