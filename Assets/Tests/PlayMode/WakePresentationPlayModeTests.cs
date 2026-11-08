using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    public sealed class WakePresentationPlayModeTests
    {
        const BindingFlags PrivateInstance =
            BindingFlags.Instance | BindingFlags.NonPublic;

        GameObject _player;
        GameObject _cameraObject;
        GameObject _surface;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (_surface != null) Object.Destroy(_surface);
            if (_cameraObject != null) Object.Destroy(_cameraObject);
            if (_player != null) Object.Destroy(_player);
            yield return null;
        }

        [UnityTest]
        public IEnumerator RouteStatesRemainContinuousAndDiscontinuitiesSegmentSafely()
        {
            Time.captureDeltaTime = 1f / 60f;
            GameObject prefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            Assert.IsNotNull(prefab);
            _player = Object.Instantiate(
                prefab, new Vector3(0f, 3000f, 0f), Quaternion.identity);
            GroundProbe probe = _player.GetComponent<GroundProbe>();
            if (probe != null && probe.WorldOrNull == null)
                probe.BindWorldQuery(new OfflineWorldQuery());

            PlayerMotor motor = _player.GetComponent<PlayerMotor>();
            JetpackMotionState motion = _player.GetComponent<JetpackMotionState>();
            JetpackVisualController controller =
                _player.GetComponent<JetpackVisualController>();
            Assert.IsNotNull(motor);
            Assert.IsNotNull(motion);
            Assert.IsNotNull(controller);

            var relay = _player.GetComponent<PlayerInputRelay>();
            if (relay != null) Object.Destroy(relay);
            motor.enabled = false;
            motion.enabled = false;
            controller.enabled = false;
            yield return null;

            _cameraObject = new GameObject("WakeRouteView");
            _cameraObject.transform.SetParent(_player.transform, false);
            _cameraObject.transform.localPosition = new Vector3(0f, 4f, -8f);
            Camera view = _cameraObject.AddComponent<Camera>();
            view.enabled = false;
            SetField(controller, "_viewCamera", view);

            RibbonTrail[] ribbons = controller.JetpackRoot
                .GetComponentsInChildren<RibbonTrail>(true);
            Assert.That(ribbons.Length, Is.GreaterThan(0));

            var snapshot = new JetpackMotionState.Snapshot
            {
                isAlive = true,
                team = Team.Alpha,
                speed01 = 0.55f,
                energy01 = 1f,
                health01 = 1f,
                worldPosition = _player.transform.position
            };

            yield return Drive(
                motion, controller, snapshot, WakeMovementState.Dive,
                new Vector3(0f, -8f, 24f), 24);
            Assert.AreEqual(WakeMovementState.Dive, controller.CurrentWakeState);
            int afterDive = TotalLive(ribbons);
            Assert.Greater(afterDive, 4);

            _surface = new GameObject("RegisteredDynamicDriftSurface");
            _surface.transform.position = _player.transform.position - Vector3.up;
            snapshot.driftSurfaceValid = true;
            snapshot.driftSurfacePoint = _surface.transform.position;
            snapshot.driftSurfaceNormal = Vector3.up;
            snapshot.driftSurfaceTransform = _surface.transform;
            yield return Drive(
                motion, controller, snapshot, WakeMovementState.Drift,
                new Vector3(0f, 0f, 28f), 24);
            Assert.AreEqual(WakeMovementState.Drift, controller.CurrentWakeState);
            Assert.That(TotalLive(ribbons), Is.GreaterThan(afterDive));
            Assert.IsTrue(AnySurfaceContact(ribbons));

            _surface.transform.position += new Vector3(3f, 2f, -1f);
            _surface.transform.rotation = Quaternion.Euler(0f, 0f, 20f);
            yield return null;
            Assert.IsTrue(AnyDynamicSurfacePoint(ribbons, _surface.transform));

            snapshot.driftSurfaceValid = false;
            snapshot.driftSurfaceTransform = null;
            yield return Drive(
                motion, controller, snapshot, WakeMovementState.Coast,
                new Vector3(0f, 1f, 22f), 24);
            Assert.AreEqual(WakeMovementState.Coast, controller.CurrentWakeState);
            int afterCoast = TotalLive(ribbons);
            Assert.Greater(afterCoast, afterDive);

            yield return Drive(
                motion, controller, snapshot, WakeMovementState.Fly,
                new Vector3(0f, 7f, 25f), 24);
            Assert.AreEqual(WakeMovementState.Fly, controller.CurrentWakeState);
            Assert.IsTrue(controller.WakeEmitting);

            // A direct Drift -> Fly transfer records a launch pulse while turn,
            // braking, energy and damage remain presentation-only expression.
            snapshot.localVelocity = Vector3.forward * 25f;
            snapshot.localAccel = new Vector3(9f, 0f, -14f);
            snapshot.energy01 = 0.18f;
            snapshot.health01 = 0.10f;
            yield return Drive(
                motion, controller, snapshot, WakeMovementState.Drift,
                new Vector3(0f, 0f, 25f), 1);
            snapshot.driftActive = false;
            snapshot.flyActive = true;
            snapshot.speed = 25f;
            snapshot.speed01 = 0.5f;
            snapshot.worldVelocity = Vector3.forward * 25f;
            snapshot.worldPosition = motion.transform.position;
            snapshot.frameDisplacement = Vector3.zero;
            SetSnapshot(motion, snapshot);
            InvokeSetEmission(controller);

            int activePhysicalStrands = 0;
            foreach (RibbonTrail ribbon in ribbons)
            {
                if (!ribbon.gameObject.activeInHierarchy || ribbon.VortexMode ||
                    !ribbon.Emitting) continue;
                activePhysicalStrands++;
                WakeExpression expression = ribbon.CurrentExpression;
                Assert.That(expression.signedTurn, Is.EqualTo(0.5f).Within(0.001f));
                Assert.That(expression.braking, Is.EqualTo(1f).Within(0.001f));
                Assert.That(expression.launch, Is.GreaterThanOrEqualTo(0.71f));
                Assert.That(expression.energy, Is.EqualTo(0.18f).Within(0.001f));
                Assert.That(expression.damage, Is.GreaterThan(0f));
            }
            Assert.AreEqual(4, activePhysicalStrands,
                "Near Medium must retain all four genuine wing emitters.");

            snapshot.frameDisplacement = Vector3.right *
                (controller.WakeProfile.discontinuityDistance + 2f);
            snapshot.worldPosition = _player.transform.position +
                snapshot.frameDisplacement;
            snapshot.worldVelocity = Vector3.forward * 25f;
            snapshot.speed = 25f;
            snapshot.flyActive = true;
            SetSnapshot(motion, snapshot);
            InvokeSetEmission(controller);
            Assert.AreEqual(0, TotalLive(ribbons),
                "A teleport/correction must clear history before another point is born.");

            snapshot.frameDisplacement = Vector3.forward * 0.4f;
            SetSnapshot(motion, snapshot);
            InvokeSetEmission(controller);
            yield return null;
            Assert.Greater(TotalLive(ribbons), 0);

            int beforeDeath = TotalLive(ribbons);
            snapshot.isAlive = false;
            SetSnapshot(motion, snapshot);
            InvokeSetEmission(controller);
            Assert.IsFalse(controller.WakeEmitting);
            Assert.AreEqual(beforeDeath, TotalLive(ribbons),
                "Death stops emission while existing history fades naturally.");

            snapshot.isAlive = true;
            SetSnapshot(motion, snapshot);
            InvokeSetEmission(controller);
            Assert.IsTrue(controller.WakeEmitting);
            Assert.AreEqual(0, TotalLive(ribbons),
                "Respawn/restart must not connect the old body to the new one.");

            Invoke(controller, "StopWakePresentation", false);
            Assert.IsFalse(controller.WakeEmitting);
            foreach (RibbonTrail ribbon in ribbons)
                Assert.IsFalse(ribbon.Emitting,
                    "Relevancy/component loss must stop new local history.");
        }


        [UnityTest]
        public IEnumerator TeamKeyAndCameraPoliciesUpdateWithoutMaterialLeaks()
        {
            Time.captureDeltaTime = 1f / 60f;
            GameObject prefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            Assert.IsNotNull(prefab);
            _player = Object.Instantiate(
                prefab, new Vector3(0f, 3600f, 0f), Quaternion.identity);

            GroundProbe probe = _player.GetComponent<GroundProbe>();
            if (probe != null && probe.WorldOrNull == null)
                probe.BindWorldQuery(new OfflineWorldQuery());
            PlayerMotor motor = _player.GetComponent<PlayerMotor>();
            JetpackMotionState motion = _player.GetComponent<JetpackMotionState>();
            JetpackVisualController controller =
                _player.GetComponent<JetpackVisualController>();
            PlayerAvatar avatar = _player.GetComponent<PlayerAvatar>();
            Assert.IsNotNull(motor);
            Assert.IsNotNull(motion);
            Assert.IsNotNull(controller);
            Assert.IsNotNull(avatar);

            PlayerInputRelay relay = _player.GetComponent<PlayerInputRelay>();
            if (relay != null) Object.Destroy(relay);
            motor.enabled = false;
            motion.enabled = false;
            controller.enabled = false;
            yield return null;

            _cameraObject = new GameObject("WakePolicyView");
            _cameraObject.transform.SetParent(_player.transform, false);
            _cameraObject.transform.localPosition = new Vector3(0f, 0f, -120f);
            Camera view = _cameraObject.AddComponent<Camera>();
            view.enabled = false;
            SetField(controller, "_viewCamera", view);

            RibbonTrail[] ribbons = controller.JetpackRoot
                .GetComponentsInChildren<RibbonTrail>(true);
            Renderer[] rigRenderers = controller.JetpackRoot
                .GetComponentsInChildren<Renderer>(true);
            Assert.That(ribbons.Length, Is.GreaterThan(0));

            var snapshot = new JetpackMotionState.Snapshot
            {
                isAlive = true,
                team = Team.Alpha,
                flyActive = true,
                speed = 28f,
                speed01 = 0.56f,
                energy01 = 1f,
                health01 = 1f,
                worldVelocity = Vector3.forward * 28f,
                frameDisplacement = Vector3.forward * (28f / 60f),
                worldPosition = _player.transform.position
            };
            SetSnapshot(motion, snapshot);
            avatar.SetTeam(Team.Alpha);
            controller.RefreshTeamMaterials();
            InvokeSetEmission(controller);
            Material[] materials = SharedMaterials(rigRenderers);
            int materialCount = Resources.FindObjectsOfTypeAll<Material>().Length;

            avatar.SetTeam(Team.Beta);
            controller.RefreshTeamMaterials();
            controller.RefreshTeamMaterials();
            InvokeSetEmission(controller);
            CollectionAssert.AreEqual(materials, SharedMaterials(rigRenderers),
                "team swaps must use property blocks/shared materials, not instances");
            Assert.AreEqual(materialCount,
                Resources.FindObjectsOfTypeAll<Material>().Length,
                "team swaps must not instantiate materials");
            Color expectedForge = NormalizedTeamColor(
                TeamUtil.AccentColor(Team.Beta));
            foreach (RibbonTrail ribbon in ribbons)
            {
                if (!ribbon.gameObject.activeInHierarchy) continue;
                Assert.That(Vector4.Distance(
                        GetPrivate<Color>(ribbon, "teamColor"), expectedForge),
                    Is.LessThan(0.001f),
                    "every live emitter must receive Forge authority");
            }

            snapshot.keyCarrier = true;
            SetSnapshot(motion, snapshot);
            InvokeSetEmission(controller);
            Assert.AreEqual(WakeQualityTier.Hero,
                controller.CurrentWakeQuality,
                "the authoritative Key carrier must receive Hero quality");
            RibbonTrail keyRibbon = null;
            foreach (RibbonTrail ribbon in ribbons)
            {
                if (!ribbon.gameObject.activeInHierarchy || ribbon.VortexMode)
                    continue;
                if (keyRibbon == null) keyRibbon = ribbon;
                Assert.IsTrue(GetPrivate<bool>(ribbon, "_keyCarrier"));
                Assert.Greater(GetPrivate<float>(ribbon, "_keyCoreBlend"), 0f);
                Assert.That(Vector4.Distance(
                        GetPrivate<Color>(ribbon, "teamColor"), expectedForge),
                    Is.LessThan(0.001f),
                    "Key treatment must preserve the Forge envelope");
            }
            Assert.IsNotNull(keyRibbon, "active main Wake ribbon missing");

            float firstBlend = GetPrivate<float>(keyRibbon, "_keyCoreBlend");
            InvokeSetEmission(controller);
            Assert.AreEqual(firstBlend,
                GetPrivate<float>(keyRibbon, "_keyCoreBlend"), 0.00001f,
                "reapplying the same Key snapshot must be idempotent");
            CollectionAssert.AreEqual(materials, SharedMaterials(rigRenderers));

            snapshot.keyCarrier = false;
            SetSnapshot(motion, snapshot);
            InvokeSetEmission(controller);
            AssertKeyCue(ribbons, false);

            // Score/reset are the same authoritative false state and must remain idempotent.
            InvokeSetEmission(controller);
            AssertKeyCue(ribbons, false);

            // Death must remove the cue even if Key authority lags by one snapshot.
            snapshot.keyCarrier = true;
            snapshot.isAlive = false;
            SetSnapshot(motion, snapshot);
            InvokeSetEmission(controller);
            Assert.IsFalse(controller.WakeEmitting);
            AssertKeyCue(ribbons, false);

            // Vehicle/passenger presentation is likewise ineligible.
            snapshot.isAlive = true;
            snapshot.inVehicle = true;
            SetSnapshot(motion, snapshot);
            InvokeSetEmission(controller);
            AssertKeyCue(ribbons, false);

            snapshot.keyCarrier = false;
            snapshot.inVehicle = false;
            SetSnapshot(motion, snapshot);
            InvokeSetEmission(controller);

            _cameraObject.transform.localPosition = Vector3.zero;
            foreach (RibbonTrail ribbon in ribbons)
                SetField(ribbon, "_viewCamera", view);
            yield return Drive(
                motion, controller, snapshot, WakeMovementState.Fly,
                Vector3.forward * 28f, 24);
            foreach (RibbonTrail ribbon in ribbons)
                ribbon.PresentationTick(Time.time + 0.05f, 1f / 60f);

            Assert.IsTrue(HasCameraFadedVertex(ribbons, view.transform.position),
                "the Wake head must fade before crossing the camera");
            Assert.IsTrue(_player.activeInHierarchy,
                "camera proximity must never hide the Rider");
            bool anyRiderRenderer = false;
            foreach (Renderer renderer in _player.GetComponentsInChildren<Renderer>(true))
                if (renderer.enabled && !renderer.GetComponentInParent<RibbonTrail>())
                {
                    anyRiderRenderer = true;
                    break;
                }
            Assert.IsTrue(anyRiderRenderer,
                "camera proximity fade must leave Rider geometry enabled");
        }

        [UnityTest]
        public IEnumerator RepeatedSessionsReleaseWakeMeshesPointsAndParticles()
        {
            GameObject prefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            Assert.IsNotNull(prefab);
            int baseline = Object.FindObjectsByType<RibbonTrail>(
                FindObjectsInactive.Exclude).Length;

            for (int cycle = 0; cycle < 3; cycle++)
            {
                _player = Object.Instantiate(
                    prefab, new Vector3(cycle * 20f, 4200f, 0f),
                    Quaternion.identity);
                GroundProbe sessionProbe = _player.GetComponent<GroundProbe>();
                if (sessionProbe != null && sessionProbe.WorldOrNull == null)
                    sessionProbe.BindWorldQuery(new OfflineWorldQuery());
                JetpackVisualController controller =
                    _player.GetComponent<JetpackVisualController>();
                Assert.IsNotNull(controller);
                yield return null;

                RibbonTrail[] ribbons =
                    _player.GetComponentsInChildren<RibbonTrail>(true);
                ParticleSystem[] particles =
                    _player.GetComponentsInChildren<ParticleSystem>(true);
                var meshes = new Mesh[ribbons.Length * 2];
                for (int i = 0; i < ribbons.Length; i++)
                {
                    Assert.AreEqual(0, ribbons[i].LivePointCount);
                    meshes[i * 2] = ribbons[i].EnvelopeMesh;
                    meshes[i * 2 + 1] = ribbons[i].CoreMesh;
                }

                GameObject session = _player;
                _player = null;
                Object.Destroy(session);
                yield return null;

                foreach (Mesh mesh in meshes)
                    Assert.IsTrue(mesh == null,
                        "session teardown must destroy runtime Wake meshes");
                foreach (ParticleSystem particle in particles)
                    Assert.IsTrue(particle == null,
                        "session teardown must destroy owned Wake particles");
                Assert.AreEqual(baseline,
                    Object.FindObjectsByType<RibbonTrail>(
                        FindObjectsInactive.Exclude).Length,
                    "repeated sessions must not retain RibbonTrail components");
            }
        }

        static void AssertKeyCue(RibbonTrail[] ribbons, bool expected)
        {
            foreach (RibbonTrail ribbon in ribbons)
            {
                if (!ribbon.gameObject.activeInHierarchy || ribbon.VortexMode)
                    continue;
                Assert.AreEqual(expected,
                    GetPrivate<bool>(ribbon, "_keyCarrier"));
                if (!expected)
                    Assert.AreEqual(0f,
                        GetPrivate<float>(ribbon, "_keyCoreBlend"), 0.00001f);
            }
        }

        static bool HasCameraFadedVertex(
            RibbonTrail[] ribbons, Vector3 cameraPosition)
        {
            foreach (RibbonTrail ribbon in ribbons)
            {
                if (!ribbon.gameObject.activeInHierarchy || ribbon.VortexMode)
                    continue;
                Mesh mesh = ribbon.CoreMesh;
                if (mesh == null) continue;
                Vector3[] vertices = mesh.vertices;
                Color[] colors = mesh.colors;
                int count = Mathf.Min(vertices.Length, colors.Length);
                for (int i = 0; i < count; i++)
                {
                    Vector3 world = ribbon.transform.TransformPoint(vertices[i]);
                    if ((world - cameraPosition).sqrMagnitude <= 10.5625f &&
                        colors[i].a <= 0.01f)
                        return true;
                }
            }
            return false;
        }

        static Material[] SharedMaterials(Renderer[] renderers)
        {
            var materials = new System.Collections.Generic.List<Material>();
            foreach (Renderer renderer in renderers)
                foreach (Material material in renderer.sharedMaterials)
                    if (material != null) materials.Add(material);
            return materials.ToArray();
        }


        static Color NormalizedTeamColor(Color color)
        {
            float max = Mathf.Max(color.r, Mathf.Max(color.g, color.b));
            Color normalized = max > 1f ? color / max : color;
            normalized.a = 1f;
            return normalized;
        }

        static T GetPrivate<T>(object target, string field)
        {
            FieldInfo info = target.GetType().GetField(field, PrivateInstance);
            Assert.IsNotNull(info, "Missing field " + field);
            return (T)info.GetValue(target);
        }

        static IEnumerator Drive(
            JetpackMotionState motion,
            JetpackVisualController controller,
            JetpackMotionState.Snapshot snapshot,
            WakeMovementState state,
            Vector3 velocity,
            int frames)
        {
            const float dt = 1f / 60f;
            snapshot.diveActive = state == WakeMovementState.Dive;
            snapshot.driftActive = state == WakeMovementState.Drift;
            snapshot.flyActive = state == WakeMovementState.Fly;
            snapshot.worldVelocity = velocity;
            snapshot.speed = velocity.magnitude;
            snapshot.speed01 = Mathf.Clamp01(snapshot.speed / 50f);
            snapshot.isAlive = true;
            snapshot.inVehicle = false;

            for (int i = 0; i < frames; i++)
            {
                Vector3 delta = velocity * dt;
                motion.transform.position += delta;
                snapshot.worldPosition = motion.transform.position;
                snapshot.frameDisplacement = delta;
                if (snapshot.driftActive &&
                    snapshot.driftSurfaceTransform != null)
                    snapshot.driftSurfacePoint =
                        snapshot.driftSurfaceTransform.position;
                SetSnapshot(motion, snapshot);
                InvokeSetEmission(controller);
                yield return null;
            }
        }

        static bool AnySurfaceContact(RibbonTrail[] ribbons)
        {
            foreach (RibbonTrail ribbon in ribbons)
                if (ribbon.SurfaceContact) return true;
            return false;
        }

        static bool AnyDynamicSurfacePoint(
            RibbonTrail[] ribbons, Transform surface)
        {
            FieldInfo pointsField = typeof(RibbonTrail).GetField(
                "_points", PrivateInstance);
            foreach (RibbonTrail ribbon in ribbons)
            {
                var points = pointsField.GetValue(ribbon) as RibbonTrail.Point[];
                if (points == null) continue;
                foreach (RibbonTrail.Point point in points)
                    if (point.surfaceContact &&
                        point.surfaceTransform == surface)
                        return true;
            }
            return false;
        }

        static int TotalLive(RibbonTrail[] ribbons)
        {
            int total = 0;
            foreach (RibbonTrail ribbon in ribbons)
                if (!ribbon.VortexMode && ribbon.gameObject.activeInHierarchy)
                    total += ribbon.LivePointCount;
            return total;
        }

        static void SetSnapshot(
            JetpackMotionState motion, JetpackMotionState.Snapshot snapshot)
        {
            FieldInfo state = typeof(JetpackMotionState).GetField(
                "state", PrivateInstance);
            Assert.IsNotNull(state);
            state.SetValue(motion, snapshot);
        }

        static void SetField(object target, string field, object value)
        {
            FieldInfo info = target.GetType().GetField(field, PrivateInstance);
            Assert.IsNotNull(info, "Missing field " + field);
            info.SetValue(target, value);
        }

        static void InvokeSetEmission(JetpackVisualController controller)
        {
            Invoke(controller, "SetEmission", false, false);
        }

        static void Invoke(object target, string method, params object[] arguments)
        {
            MethodInfo info = target.GetType().GetMethod(method, PrivateInstance);
            Assert.IsNotNull(info, "Missing method " + method);
            info.Invoke(target, arguments);
        }
    }
}
