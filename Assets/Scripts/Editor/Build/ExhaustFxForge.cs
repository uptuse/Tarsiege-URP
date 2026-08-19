using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Rebuilds every generated flyer nozzle as a coherent Broadside propulsion
    /// stack: white-hot pin core, violet-blue mantle, soft bloom envelope, and a
    /// faint speed-driven vapor trail. This deliberately removes the old WarFX
    /// flamethrower payload; warm orange fire fought the vehicle's ion language
    /// and made the exhaust read as a pasted vendor effect.
    /// </summary>
    internal static class ExhaustFxForge
    {
        const string VehicleDir = "Assets/Resources/Prefabs/Vehicles/";
        const string OldPayloadName = "ExhaustFlame";
        const string AddMaterialPath = "Assets/Materials/M_Particle_Add.mat";
        const string SmokeMaterialPath = "Assets/Materials/M_Particle_Smoke.mat";

        static readonly string[] Vehicles =
            { "Vehicle_Shrike", "Vehicle_Havoc", "Vehicle_Sparrow", "Vehicle_R35" };

        internal static void Run()
        {
            Material additive = AssetDatabase.LoadAssetAtPath<Material>(AddMaterialPath);
            Material smoke = AssetDatabase.LoadAssetAtPath<Material>(SmokeMaterialPath);
            if (additive == null || smoke == null)
            {
                Debug.LogWarning("[ExhaustFxForge] particle materials missing; run particle material forge first.");
                return;
            }

            int rebuilt = 0;
            foreach (string vehicle in Vehicles)
            {
                string path = VehicleDir + vehicle + ".prefab";
                if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) continue;

                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var thrustNodes = new List<Transform>();
                    foreach (Transform tr in root.GetComponentsInChildren<Transform>(true))
                        if (tr.name.StartsWith("FX_Thrust")) thrustNodes.Add(tr);

                    foreach (Transform thrust in thrustNodes)
                    {
                        Transform old = thrust.Find(OldPayloadName);
                        if (old != null) Object.DestroyImmediate(old.gameObject);

                        Retune(thrust.Find("FlameCore"), additive,
                            new Color(3.2f, 3.25f, 3.4f, 1f),
                            new Color(1.0f, 1.65f, 3.2f, 0.75f),
                            110f, 15f, 24f, 0.20f, 0.38f, 0.08f, 0.16f, 2.5f);
                        Retune(thrust.Find("FirePlume"), additive,
                            new Color(1.25f, 1.4f, 3.2f, 0.72f),
                            new Color(0.35f, 0.18f, 1.7f, 0.16f),
                            62f, 9f, 16f, 0.48f, 1.00f, 0.16f, 0.34f, 7f);
                        Retune(thrust.Find("HeatSmoke"), smoke,
                            new Color(0.42f, 0.46f, 0.62f, 0.12f),
                            new Color(0.20f, 0.21f, 0.28f, 0.015f),
                            10f, 3f, 7f, 0.52f, 1.44f, 0.45f, 0.90f, 10f);

                        AddLayer(thrust, "EngineHalo", additive,
                            new Color(0.72f, 0.82f, 2.4f, 0.20f),
                            new Color(0.34f, 0.22f, 1.2f, 0.04f),
                            28f, 4f, 8f, 0.96f, 1.80f, 0.10f, 0.22f, 10f);
                        AddLayer(thrust, "IonSmokeTrail", smoke,
                            new Color(0.55f, 0.62f, 0.82f, 0.10f),
                            new Color(0.25f, 0.26f, 0.34f, 0.01f),
                            28f, 5f, 10f, 0.60f, 1.36f, 0.42f, 0.82f, 6f);
                        rebuilt++;
                    }

                    PrefabUtility.SaveAsPrefabAsset(root, path, out _);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }

            AssetDatabase.SaveAssets();
            Forge.Ok("ExhaustFx: " + rebuilt + " ion thrust stacks rebuilt");
        }

        static void AddLayer(Transform parent, string name, Material material,
            Color hot, Color cool, float rate, float speedMin, float speedMax,
            float sizeMin, float sizeMax, float lifeMin, float lifeMax, float coneAngle)
        {
            Transform old = parent.Find(name);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<ParticleSystem>();
            Retune(go.transform, material, hot, cool, rate, speedMin, speedMax,
                sizeMin, sizeMax, lifeMin, lifeMax, coneAngle);
        }

        static void Retune(Transform target, Material material, Color hot, Color cool,
            float rate, float speedMin, float speedMax, float sizeMin, float sizeMax,
            float lifeMin, float lifeMax, float coneAngle)
        {
            if (target == null) return;
            ParticleSystem ps = target.GetComponent<ParticleSystem>();
            if (ps == null) ps = target.gameObject.AddComponent<ParticleSystem>();

            var main = ps.main;
            main.duration = 1f;
            main.loop = true;
            main.playOnAwake = true;
            main.stopAction = ParticleSystemStopAction.None;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
            main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            main.startColor = new ParticleSystem.MinMaxGradient(hot, cool);
            main.gravityModifier = 0f;
            main.maxParticles = 256;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = rate;
            emission.SetBursts(new ParticleSystem.Burst[0]);

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = coneAngle;
            shape.radius = 0.07f;
            shape.radiusThickness = 1f;

            var color = ps.colorOverLifetime;
            color.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(Color.white, 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(1f, 0.08f),
                    new GradientAlphaKey(0.65f, 0.55f),
                    new GradientAlphaKey(0f, 1f)
                });
            color.color = new ParticleSystem.MinMaxGradient(gradient);

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.45f),
                new Keyframe(0.18f, 1f),
                new Keyframe(1f, 0.28f)));

            var noise = ps.noise;
            noise.enabled = target.name.IndexOf("Smoke") >= 0;
            if (noise.enabled)
            {
                noise.quality = ParticleSystemNoiseQuality.Medium;
                noise.strength = 0.22f;
                noise.frequency = 0.45f;
                noise.scrollSpeed = 0.55f;
                noise.damping = true;
            }

            var renderer = target.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            bool stretched = target.name.IndexOf("Core") >= 0 ||
                target.name.IndexOf("Plume") >= 0 ||
                target.name.IndexOf("Trail") >= 0;
            renderer.renderMode = stretched
                ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
            if (stretched)
            {
                renderer.velocityScale = target.name.IndexOf("Core") >= 0 ? 0.10f : 0.075f;
                renderer.lengthScale = target.name.IndexOf("Trail") >= 0 ? 3.2f : 2.5f;
            }
            renderer.sortMode = ParticleSystemSortMode.YoungestInFront;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.enableGPUInstancing = false;
        }
    }
}
