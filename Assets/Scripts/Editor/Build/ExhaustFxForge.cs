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

        sealed class FxProfile
        {
            public float rate = 1f;
            public float size = 1f;
            public float speed = 1f;
            public float plumeWidth = 1f;
            public float plumeSpread = 1f;
            public float plumeOffset = 0f;
            public bool rearFacingLight;
            public float trailTime = 0.14f;
            public float trailWidth = 0.34f;
            public Color coreCool;
            public Color plumeHot;
            public Color plumeCool;
            public Color lightColor;
            public float lightIntensity = 3.5f;
            public float lightRange = 5f;
        }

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
                    FxProfile profile = ProfileFor(vehicle);
                    var thrustNodes = new List<Transform>();
                    foreach (Transform tr in root.GetComponentsInChildren<Transform>(true))
                        if (tr.name.StartsWith("FX_Thrust")) thrustNodes.Add(tr);

                    ConfigureArticulatedMechanisms(root, vehicle);

                    foreach (Transform thrust in thrustNodes)
                    {
                        Transform payload = ConfigureThrustPayload(root, vehicle, thrust);
                        Transform old = payload.Find(OldPayloadName);
                        if (old != null) Object.DestroyImmediate(old.gameObject);

                        Retune(payload.Find("FlameCore"), additive,
                            new Color(3.2f, 3.25f, 3.4f, 1f),
                            profile.coreCool,
                            135f * profile.rate, 15f * profile.speed, 26f * profile.speed,
                            0.38f * profile.size, 0.72f * profile.size,
                            0.10f, 0.22f, 3.5f);
                        Transform firePlume = payload.Find("FirePlume");
                        Retune(firePlume, additive,
                            profile.plumeHot, profile.plumeCool,
                            82f * profile.rate, 10f * profile.speed, 18f * profile.speed,
                            0.86f * profile.size * profile.plumeWidth,
                            1.80f * profile.size * profile.plumeWidth,
                            0.22f, 0.52f, 8f * profile.plumeSpread);
                        if (firePlume != null)
                            firePlume.localPosition = Vector3.forward * profile.plumeOffset;
                        Retune(payload.Find("HeatSmoke"), smoke,
                            new Color(0.42f, 0.46f, 0.62f, 0.12f),
                            new Color(0.20f, 0.21f, 0.28f, 0.015f),
                            10f * profile.rate, 3f * profile.speed, 7f * profile.speed,
                            0.52f * profile.size, 1.44f * profile.size,
                            0.45f, 0.90f, 10f);

                        AddLayer(payload, "EngineHalo", additive,
                            profile.plumeHot, profile.plumeCool,
                            58f * profile.rate, 2f * profile.speed, 5f * profile.speed,
                            1.40f * profile.size, 2.55f * profile.size,
                            0.10f, 0.28f, 12f);
                        // A camera-facing ignition disc remains visible when the chase
                        // camera looks directly down the exhaust axis; stretched plume
                        // cards otherwise collapse end-on and appear to vanish.
                        AddLayer(payload, "NozzleBloom", additive,
                            new Color(3.0f, 3.1f, 3.4f, 0.92f),
                            profile.coreCool,
                            72f * profile.rate, 0.2f, 0.8f,
                            0.75f * profile.size, 1.35f * profile.size,
                            0.045f, 0.10f, 5f);
                        AddLayer(payload, "IonSmokeTrail", smoke,
                            new Color(0.55f, 0.62f, 0.82f, 0.10f),
                            new Color(0.25f, 0.26f, 0.34f, 0.01f),
                            28f * profile.rate, 5f * profile.speed, 10f * profile.speed,
                            0.60f * profile.size, 1.36f * profile.size,
                            0.42f, 0.82f, 6f);
                        Transform engineHalo = payload.Find("EngineHalo");
                        if (engineHalo != null)
                            engineHalo.localPosition = Vector3.forward * (profile.plumeOffset * 0.45f);
                        Transform heatSmoke = payload.Find("HeatSmoke");
                        if (heatSmoke != null)
                            heatSmoke.localPosition = Vector3.forward * (profile.plumeOffset * 0.65f);
                        Transform ionTrail = payload.Find("IonSmokeTrail");
                        if (ionTrail != null)
                            ionTrail.localPosition = Vector3.forward * (profile.plumeOffset * 0.75f);

                        AddEngineLight(payload, profile);
                        AddBoostTrail(payload, additive, profile);
                        if (vehicle == "Vehicle_R35")
                            SplitR35Payload(root, thrust, payload);
                        rebuilt++;
                    }

                    AddDamageRig(root, additive, smoke);
                    Transform oldDust = root.transform.Find("FX_GroundSkimmerDust");
                    if (oldDust != null) Object.DestroyImmediate(oldDust.gameObject);
                    if (vehicle == "Vehicle_Sparrow")
                        AddGroundSkimmerDust(root, smoke);

                    PrefabUtility.SaveAsPrefabAsset(root, path, out _);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }

            rebuilt += RebuildSupplyFlyover(additive, smoke);
            AssetDatabase.SaveAssets();
            Forge.Ok("ExhaustFx: " + rebuilt + " ion thrust stacks rebuilt");
        }

static int RebuildSupplyFlyover(Material additive, Material smoke)
        {
            const string path = "Assets/Resources/Prefabs/Sandbox/SupplyFlyover.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) return 0;

            var profile = new FxProfile
            {
                rate = 1.05f, size = 1.05f, speed = 1.10f,
                plumeWidth = 1.6f, plumeSpread = 1.5f, plumeOffset = 1.25f,
                rearFacingLight = true,
                coreCool = new Color(0.55f, 2.5f, 3.6f, 0.82f),
                plumeHot = new Color(0.35f, 2.1f, 3.8f, 0.9f),
                plumeCool = new Color(0.10f, 0.62f, 2.2f, 0.24f),
                lightColor = new Color(0.15f, 0.72f, 1f),
                lightIntensity = 4.2f, lightRange = 6.5f
            };

            int rebuilt = 0;
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                ConfigureSupplyThrustRoots(root);
                var thrustNodes = new List<Transform>();
                foreach (Transform tr in root.GetComponentsInChildren<Transform>(true))
                    if (tr.name.StartsWith("FX_Thrust")) thrustNodes.Add(tr);

                foreach (Transform payload in thrustNodes)
                {
                    Retune(payload.Find("FlameCore"), additive,
                        new Color(3.2f, 3.25f, 3.4f, 1f), profile.coreCool,
                        135f * profile.rate, 15f * profile.speed, 26f * profile.speed,
                        0.38f * profile.size, 0.72f * profile.size,
                        0.10f, 0.22f, 3.5f);

                    Transform firePlume = payload.Find("FirePlume");
                    Retune(firePlume, additive,
                        profile.plumeHot, profile.plumeCool,
                        82f * profile.rate, 10f * profile.speed, 18f * profile.speed,
                        0.86f * profile.size * profile.plumeWidth,
                        1.80f * profile.size * profile.plumeWidth,
                        0.22f, 0.52f, 8f * profile.plumeSpread);
                    if (firePlume != null)
                        firePlume.localPosition = Vector3.forward * profile.plumeOffset;

                    Retune(payload.Find("HeatSmoke"), smoke,
                        new Color(0.42f, 0.46f, 0.62f, 0.12f),
                        new Color(0.20f, 0.21f, 0.28f, 0.015f),
                        10f * profile.rate, 3f * profile.speed, 7f * profile.speed,
                        0.52f * profile.size, 1.44f * profile.size,
                        0.45f, 0.90f, 10f);

                    AddLayer(payload, "EngineHalo", additive,
                        profile.plumeHot, profile.plumeCool,
                        58f * profile.rate, 2f * profile.speed, 5f * profile.speed,
                        1.40f * profile.size, 2.55f * profile.size,
                        0.10f, 0.28f, 12f);
                    AddLayer(payload, "NozzleBloom", additive,
                        new Color(3.0f, 3.1f, 3.4f, 0.92f), profile.coreCool,
                        72f * profile.rate, 0.2f, 0.8f,
                        0.75f * profile.size, 1.35f * profile.size,
                        0.045f, 0.10f, 5f);
                    AddLayer(payload, "IonSmokeTrail", smoke,
                        new Color(0.55f, 0.62f, 0.82f, 0.10f),
                        new Color(0.25f, 0.26f, 0.34f, 0.01f),
                        28f * profile.rate, 5f * profile.speed, 10f * profile.speed,
                        0.60f * profile.size, 1.36f * profile.size,
                        0.42f, 0.82f, 6f);

                    Transform engineHalo = payload.Find("EngineHalo");
                    if (engineHalo != null)
                        engineHalo.localPosition = Vector3.forward * (profile.plumeOffset * 0.45f);
                    Transform heatSmoke = payload.Find("HeatSmoke");
                    if (heatSmoke != null)
                        heatSmoke.localPosition = Vector3.forward * (profile.plumeOffset * 0.65f);
                    Transform ionTrail = payload.Find("IonSmokeTrail");
                    if (ionTrail != null)
                        ionTrail.localPosition = Vector3.forward * (profile.plumeOffset * 0.75f);

                    AddEngineLight(payload, profile);
                    rebuilt++;
                }

                PrefabUtility.SaveAsPrefabAsset(root, path, out _);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            return rebuilt;
        }

static void ConfigureSupplyThrustRoots(GameObject root)
        {
            Transform rearLeft = root.transform.Find("FX_ThrustRL");
            if (rearLeft == null) rearLeft = root.transform.Find("FX_ThrustL");
            Transform rearRight = root.transform.Find("FX_ThrustRR");
            if (rearRight == null) rearRight = root.transform.Find("FX_ThrustR");
            if (rearLeft == null || rearRight == null) return;

            rearLeft.name = "FX_ThrustRL";
            rearRight.name = "FX_ThrustRR";
            rearLeft.localPosition = new Vector3(-3.6f, 0f, -4.8f);
            rearRight.localPosition = new Vector3(3.6f, 0f, -4.8f);
            rearLeft.localRotation = Quaternion.Euler(90f, 0f, 0f);
            rearRight.localRotation = Quaternion.Euler(90f, 0f, 0f);

            Transform frontLeft = root.transform.Find("FX_ThrustFL");
            if (frontLeft == null)
            {
                GameObject frontLeftGo = Object.Instantiate(rearLeft.gameObject, root.transform);
                frontLeftGo.name = "FX_ThrustFL";
                frontLeft = frontLeftGo.transform;
            }
            frontLeft.localPosition = new Vector3(-3.6f, 0f, 4.8f);
            frontLeft.localRotation = Quaternion.Euler(90f, 0f, 0f);

            Transform frontRight = root.transform.Find("FX_ThrustFR");
            if (frontRight == null)
            {
                GameObject frontRightGo = Object.Instantiate(rearRight.gameObject, root.transform);
                frontRightGo.name = "FX_ThrustFR";
                frontRight = frontRightGo.transform;
            }
            frontRight.localPosition = new Vector3(3.6f, 0f, 4.8f);
            frontRight.localRotation = Quaternion.Euler(90f, 0f, 0f);
        }



        static void ConfigureArticulatedMechanisms(GameObject root, string vehicle)
        {
            VehicleJetRig rig = root.GetComponent<VehicleJetRig>();
            if (rig == null) return;

            if (vehicle != "Vehicle_R35")
            {
                // Havoc's four visible articulators are generated directly below the
                // FX_Thrust roots, so rotating those roots already moves metal and fire
                // as one assembly. Imported mechanism bindings are only needed by R35.
                rig.articulatedMechanisms = System.Array.Empty<Transform>();
                return;
            }

            Transform left = root.transform.Find("ShipVisual/Dropship_R35-Engine1");
            Transform right = root.transform.Find("ShipVisual/Dropship_R35-Engine2");
            rig.articulatedMechanisms = left != null && right != null
                ? new[] { left, right }
                : System.Array.Empty<Transform>();
        }

static Transform ConfigureThrustPayload(GameObject root, string vehicle, Transform thrust)
        {
            if (vehicle != "Vehicle_R35") return thrust;

            bool left = thrust.name.EndsWith("L", System.StringComparison.Ordinal);
            string engineName = left ? "Dropship_R35-Engine1" : "Dropship_R35-Engine2";
            Transform engine = root.transform.Find("ShipVisual/" + engineName);
            if (engine == null)
            {
                Debug.LogWarning("[ExhaustFxForge] R35 engine mechanism missing: " + engineName);
                return thrust;
            }

            Renderer engineRenderer = engine.GetComponentInChildren<Renderer>(true);
            if (engineRenderer == null)
            {
                Debug.LogWarning("[ExhaustFxForge] R35 engine renderer missing: " + engineName);
                return thrust;
            }

            thrust.localPosition = root.transform.InverseTransformPoint(engine.position);
            thrust.localRotation = Quaternion.identity;

            Transform socket = thrust.Find("NozzleSocket");
            Transform oldOuter = thrust.Find("NozzleSocketOuter");
            Transform oldInner = thrust.Find("NozzleSocketInner");
            if (socket == null && oldOuter != null)
            {
                socket = oldOuter;
                socket.name = "NozzleSocket";
            }
            if (oldInner != null) Object.DestroyImmediate(oldInner.gameObject);

            if (socket == null)
            {
                var socketGo = new GameObject("NozzleSocket") { layer = thrust.gameObject.layer };
                socket = socketGo.transform;
                socket.SetParent(thrust, false);

                var directChildren = new List<Transform>();
                foreach (Transform child in thrust)
                    if (child != socket) directChildren.Add(child);
                foreach (Transform child in directChildren)
                    child.SetParent(socket, false);
            }

            Bounds bounds = engineRenderer.bounds;
            Vector3 outlet = new Vector3(bounds.center.x, bounds.center.y, bounds.min.z + 0.38f);
            socket.localPosition = thrust.InverseTransformPoint(outlet);
            socket.localRotation = Quaternion.Euler(0f, 180f, 0f);

            Transform generatedNozzle = socket.Find("GimballedNozzle");
            if (generatedNozzle != null)
                foreach (Renderer renderer in generatedNozzle.GetComponentsInChildren<Renderer>(true))
                    renderer.enabled = false;

            return socket;
        }

static void SplitR35Payload(GameObject root, Transform thrust, Transform payload)
        {
            if (payload == null || !thrust.name.StartsWith("FX_Thrust"))
                return;

            bool left = thrust.name.EndsWith("L", System.StringComparison.Ordinal);
            string engineName = left ? "Dropship_R35-Engine1" : "Dropship_R35-Engine2";
            Transform engine = root.transform.Find("ShipVisual/" + engineName);
            Renderer engineRenderer = engine != null
                ? engine.GetComponentInChildren<Renderer>(true)
                : null;
            if (engineRenderer == null) return;

            Transform staleInner = thrust.Find("NozzleSocketInner");
            if (staleInner != null) Object.DestroyImmediate(staleInner.gameObject);

            Bounds bounds = engineRenderer.bounds;
            float lateral = bounds.extents.x * 0.63f;
            float outletY = bounds.center.y + bounds.extents.y * 0.057f;
            float outletZ = bounds.min.z + 0.38f;
            float outerX = bounds.center.x + (left ? -lateral : lateral);
            float innerX = bounds.center.x + (left ? lateral : -lateral);

            payload.name = "NozzleSocketOuter";
            payload.localPosition = thrust.InverseTransformPoint(
                new Vector3(outerX, outletY, outletZ));
            payload.localRotation = Quaternion.Euler(0f, 180f, 0f);

            GameObject innerGo = Object.Instantiate(payload.gameObject, thrust);
            innerGo.name = "NozzleSocketInner";
            Transform inner = innerGo.transform;
            inner.localPosition = thrust.InverseTransformPoint(
                new Vector3(innerX, outletY, outletZ));
            inner.localRotation = Quaternion.Euler(0f, 180f, 0f);
        }


        static FxProfile ProfileFor(string vehicle)
        {
            if (vehicle == "Vehicle_Sparrow")
                return new FxProfile
                {
                    rate = 1.18f, size = 0.72f, speed = 1.34f,
                    plumeWidth = 1.8f, plumeSpread = 1.5f, plumeOffset = 1.1f,
                    rearFacingLight = true,
                    trailTime = 0.25f, trailWidth = 0.24f,
                    coreCool = new Color(0.55f, 2.5f, 3.6f, 0.82f),
                    plumeHot = new Color(0.35f, 2.1f, 3.8f, 0.9f),
                    plumeCool = new Color(0.10f, 0.62f, 2.2f, 0.24f),
                    lightColor = new Color(0.15f, 0.72f, 1f),
                    lightIntensity = 3.2f, lightRange = 4.2f
                };
            if (vehicle == "Vehicle_Havoc")
                return new FxProfile
                {
                    // Four nozzles already sell the Havoc's weight; keeping each plume
                    // compact avoids merging them into one overexposed white curtain.
                    rate = 0.78f, size = 0.86f, speed = 0.66f,
                    plumeWidth = 1.55f, plumeSpread = 1.4f, plumeOffset = 1.1f,
                    rearFacingLight = true,
                    trailTime = 0.10f, trailWidth = 0.58f,
                    coreCool = new Color(1.35f, 1.85f, 3.1f, 0.8f),
                    plumeHot = new Color(1.2f, 1.45f, 3.2f, 0.9f),
                    plumeCool = new Color(0.38f, 0.22f, 1.5f, 0.25f),
                    lightColor = new Color(0.38f, 0.52f, 1f),
                    lightIntensity = 4.8f, lightRange = 7.5f
                };
            if (vehicle == "Vehicle_R35")
                return new FxProfile
                {
                    rate = 1.04f, size = 1.24f, speed = 0.88f,
                    plumeWidth = 1.35f, plumeSpread = 1.5f, plumeOffset = 1.35f,
                    rearFacingLight = true,
                    trailTime = 0.15f, trailWidth = 0.48f,
                    coreCool = new Color(0.55f, 2.2f, 2.85f, 0.8f),
                    plumeHot = new Color(0.38f, 1.65f, 2.8f, 0.9f),
                    plumeCool = new Color(0.08f, 0.58f, 1.25f, 0.25f),
                    lightColor = new Color(0.12f, 0.72f, 0.9f),
                    lightIntensity = 5.2f, lightRange = 8f
                };
            return new FxProfile
            {
                rate = 1f, size = 1f, speed = 1f,
                plumeWidth = 1.7f, plumeSpread = 1.5f, plumeOffset = 1.3f,
                rearFacingLight = true,
                trailTime = 0.17f, trailWidth = 0.34f,
                coreCool = new Color(1f, 1.65f, 3.2f, 0.75f),
                plumeHot = new Color(1.45f, 1.7f, 3.6f, 0.9f),
                plumeCool = new Color(0.42f, 0.20f, 1.9f, 0.28f),
                lightColor = new Color(0.28f, 0.48f, 1f),
                lightIntensity = 3.8f, lightRange = 5.5f
            };
        }

        static void AddEngineLight(Transform thrust, FxProfile profile)
        {
            Transform old = thrust.Find("EngineLight");
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var go = new GameObject("EngineLight") { layer = thrust.gameObject.layer };
            go.transform.SetParent(thrust, false);
            var light = go.AddComponent<Light>();
            light.type = profile.rearFacingLight ? LightType.Spot : LightType.Point;
            if (profile.rearFacingLight)
            {
                go.transform.localPosition = Vector3.forward * 0.35f;
                light.spotAngle = 72f;
                light.innerSpotAngle = 38f;
            }
            light.color = profile.lightColor;
            light.intensity = profile.lightIntensity;
            light.range = profile.lightRange;
            light.shadows = LightShadows.None;
            // Authored OFF: a parked, empty vehicle must not beam (24 always-on engine
            // lights were most of the scene light-budget overage). VehicleJetRig enables
            // the light while a pilot is aboard.
            light.enabled = false;
        }

        static void AddBoostTrail(Transform thrust, Material material, FxProfile profile)
        {
            Transform old = thrust.Find("BoostTrail");
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var go = new GameObject("BoostTrail") { layer = thrust.gameObject.layer };
            go.transform.SetParent(thrust, false);
            var trail = go.AddComponent<TrailRenderer>();
            trail.sharedMaterial = material;
            trail.time = profile.trailTime;
            trail.startWidth = profile.trailWidth;
            trail.endWidth = 0f;
            trail.minVertexDistance = 0.12f;
            trail.alignment = LineAlignment.View;
            trail.textureMode = LineTextureMode.Stretch;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.receiveShadows = false;
            trail.emitting = false;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(profile.lightColor * 2.2f, 0f),
                    new GradientColorKey(profile.lightColor, 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0.78f, 0f),
                    new GradientAlphaKey(0f, 1f)
                });
            trail.colorGradient = gradient;
        }

        static void AddDamageRig(GameObject root, Material additive, Material smoke)
        {
            Transform old = root.transform.Find("FX_VehicleDamage");
            if (old != null) Object.DestroyImmediate(old.gameObject);

            Bounds bounds = MeshBounds(root);
            float scale = Mathf.Clamp(bounds.extents.magnitude / 5f, 0.65f, 2.1f);
            var rig = new GameObject("FX_VehicleDamage") { layer = root.layer };
            rig.transform.SetParent(root.transform, false);
            rig.transform.localPosition = root.transform.InverseTransformPoint(bounds.center) +
                                          Vector3.up * (bounds.extents.y * 0.25f);

            var smokeGo = new GameObject("DamageSmoke") { layer = root.layer };
            smokeGo.transform.SetParent(rig.transform, false);
            smokeGo.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            var smokePs = smokeGo.AddComponent<ParticleSystem>();
            var smokeMain = smokePs.main;
            smokeMain.duration = 2f;
            smokeMain.loop = true;
            smokeMain.playOnAwake = false;
            smokeMain.simulationSpace = ParticleSystemSimulationSpace.World;
            smokeMain.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.8f);
            smokeMain.startSpeed = new ParticleSystem.MinMaxCurve(0.7f, 1.7f);
            smokeMain.startSize = new ParticleSystem.MinMaxCurve(0.45f * scale, 1.2f * scale);
            smokeMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.18f, 0.19f, 0.22f, 0.52f),
                new Color(0.04f, 0.045f, 0.05f, 0.18f));
            smokeMain.maxParticles = 96;
            var smokeEmission = smokePs.emission;
            smokeEmission.enabled = false;
            smokeEmission.rateOverTime = 12f;
            var smokeShape = smokePs.shape;
            smokeShape.enabled = true;
            smokeShape.shapeType = ParticleSystemShapeType.Cone;
            smokeShape.angle = 18f;
            smokeShape.radius = Mathf.Clamp(bounds.extents.x * 0.18f, 0.25f, 1.8f);
            var smokeNoise = smokePs.noise;
            smokeNoise.enabled = true;
            smokeNoise.quality = ParticleSystemNoiseQuality.Medium;
            smokeNoise.strength = 0.45f;
            smokeNoise.frequency = 0.35f;
            var smokeRenderer = smokeGo.GetComponent<ParticleSystemRenderer>();
            smokeRenderer.sharedMaterial = smoke;
            smokeRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var sparkGo = new GameObject("DamageSparks") { layer = root.layer };
            sparkGo.transform.SetParent(rig.transform, false);
            var sparkPs = sparkGo.AddComponent<ParticleSystem>();
            var sparkMain = sparkPs.main;
            sparkMain.duration = 1f;
            sparkMain.loop = false;
            sparkMain.playOnAwake = false;
            sparkMain.simulationSpace = ParticleSystemSimulationSpace.World;
            sparkMain.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.55f);
            sparkMain.startSpeed = new ParticleSystem.MinMaxCurve(4f, 11f);
            sparkMain.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.12f);
            sparkMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(3.5f, 2.3f, 0.6f, 1f), Color.white);
            sparkMain.gravityModifier = 0.65f;
            sparkMain.maxParticles = 96;
            var sparkEmission = sparkPs.emission;
            sparkEmission.enabled = false;
            var sparkShape = sparkPs.shape;
            sparkShape.enabled = true;
            sparkShape.shapeType = ParticleSystemShapeType.Sphere;
            sparkShape.radius = Mathf.Clamp(bounds.extents.x * 0.22f, 0.3f, 2f);
            var sparkRenderer = sparkGo.GetComponent<ParticleSystemRenderer>();
            sparkRenderer.sharedMaterial = additive;
            sparkRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            sparkRenderer.velocityScale = 0.08f;
            sparkRenderer.lengthScale = 2.5f;
            sparkRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        static void AddGroundSkimmerDust(GameObject root, Material smoke)
        {
            Bounds bounds = MeshBounds(root);
            var go = new GameObject("FX_GroundSkimmerDust") { layer = root.layer };
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = root.transform.InverseTransformPoint(
                new Vector3(bounds.center.x, bounds.min.y + 0.12f, bounds.center.z - 0.4f));
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 1f;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.85f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 1.1f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 1.25f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.46f, 0.42f, 0.34f, 0.22f),
                new Color(0.20f, 0.22f, 0.24f, 0.04f));
            main.gravityModifier = 0.12f;
            main.maxParticles = 128;
            var emission = ps.emission;
            emission.enabled = false;
            emission.rateOverTime = 42f;
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(
                Mathf.Max(1f, bounds.size.x * 0.55f), 0.1f,
                Mathf.Max(0.6f, bounds.size.z * 0.22f));
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.38f;
            noise.frequency = 0.65f;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = smoke;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        static Bounds MeshBounds(GameObject root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            bool initialized = false;
            Bounds bounds = new Bounds(root.transform.position, Vector3.one);
            foreach (Renderer renderer in renderers)
            {
                if (renderer is ParticleSystemRenderer || renderer is TrailRenderer)
                    continue;
                if (!initialized) { bounds = renderer.bounds; initialized = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            return bounds;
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
