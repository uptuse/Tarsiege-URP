using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class WakePresentationTests
    {
        const BindingFlags PrivateInstance =
            BindingFlags.Instance | BindingFlags.NonPublic;

        WakePresentationProfile _profile;

        [SetUp]
        public void SetUp()
        {
            _profile = Resources.Load<WakePresentationProfile>(
                "Data/Presentation/WakePresentation");
            Assert.IsNotNull(_profile,
                "Canonical Wake profile missing — run the targeted flight forge.");
        }

        [Test]
        public void CanonicalProfileCoversEveryMovementStateAndHysteresisBand()
        {
            Assert.AreEqual(WakeMovementState.Dive,
                _profile.ResolveState(true, false, false));
            Assert.AreEqual(WakeMovementState.Drift,
                _profile.ResolveState(true, true, true));
            Assert.AreEqual(WakeMovementState.Fly,
                _profile.ResolveState(false, false, true));
            Assert.AreEqual(WakeMovementState.Coast,
                _profile.ResolveState(false, false, false));

            Assert.IsFalse(_profile.ResolveEmission(
                false, _profile.coastStartSpeed - 0.01f,
                WakeMovementState.Coast));
            Assert.IsTrue(_profile.ResolveEmission(
                false, _profile.coastStartSpeed,
                WakeMovementState.Coast));
            Assert.IsTrue(_profile.ResolveEmission(
                true, _profile.stopSpeed,
                WakeMovementState.Coast));
            Assert.IsFalse(_profile.ResolveEmission(
                true, _profile.stopSpeed - 0.01f,
                WakeMovementState.Coast));
            Assert.IsTrue(_profile.ResolveEmission(
                false, _profile.movementStartSpeed,
                WakeMovementState.Dive));
            Assert.IsFalse(_profile.ResolveEmission(
                false, _profile.movementStartSpeed - 0.01f,
                WakeMovementState.Fly));
            Assert.IsFalse(_profile.ResolveEmission(
                true, float.NaN, WakeMovementState.Fly));

            Assert.That(_profile.GetStateStyle(WakeMovementState.Dive).coreWidth,
                Is.GreaterThan(_profile.GetStateStyle(WakeMovementState.Coast).coreWidth));
            Assert.That(_profile.GetStateStyle(WakeMovementState.Drift).envelopeWidth,
                Is.GreaterThan(_profile.GetStateStyle(WakeMovementState.Coast).envelopeWidth));
            Assert.That(_profile.GetStateStyle(WakeMovementState.Fly).heat,
                Is.GreaterThan(_profile.GetStateStyle(WakeMovementState.Drift).heat));
        }

        [Test]
        public void ImportancePrecedesDistanceAndFarTierExtendsBeyondLegacyCutoff()
        {
            Assert.AreEqual(WakeQualityTier.Hero,
                _profile.ResolveQuality(true, false, 10000f));
            Assert.AreEqual(WakeQualityTier.Hero,
                _profile.ResolveQuality(false, true, 10000f));
            Assert.AreEqual(WakeQualityTier.Near,
                _profile.ResolveQuality(false, false, 35f));
            Assert.AreEqual(WakeQualityTier.Mid,
                _profile.ResolveQuality(false, false, 90f));
            Assert.AreEqual(WakeQualityTier.Far,
                _profile.ResolveQuality(false, false, 180f));
            Assert.AreEqual(WakeQualityTier.Culled,
                _profile.ResolveQuality(false, false, 180.01f));
            Assert.AreEqual(WakeQualityTier.Culled,
                _profile.ResolveQuality(false, false, float.NaN));

            WakeQualitySettings hero = _profile.GetQuality(WakeQualityTier.Hero);
            WakeQualitySettings near = _profile.GetQuality(WakeQualityTier.Near);
            WakeQualitySettings mid = _profile.GetQuality(WakeQualityTier.Mid);
            WakeQualitySettings far = _profile.GetQuality(WakeQualityTier.Far);
            Assert.That(hero.subdivisions, Is.GreaterThan(near.subdivisions));
            Assert.That(near.subdivisions, Is.GreaterThan(mid.subdivisions));
            Assert.That(mid.subdivisions, Is.GreaterThan(far.subdivisions));
            Assert.IsTrue(hero.surfaceResponse);
            Assert.IsTrue(near.surfaceResponse);
            Assert.IsFalse(mid.surfaceResponse);
            Assert.IsFalse(far.surfaceResponse);
            Assert.IsFalse(far.particles);
            Assert.IsFalse(far.distortion);
            Assert.That(far.lifetimeScale, Is.LessThan(mid.lifetimeScale));
            Assert.That(far.widthScale, Is.LessThan(mid.widthScale));
            Assert.That(mid.widthScale, Is.LessThan(near.widthScale));
            Assert.That(far.braidScale, Is.LessThan(mid.braidScale));
        }

        [Test]
        public void EveryFrameHasDistinctFactionPaletteAndUniversalParticles()
        {
            foreach (Team team in new[] { Team.Alpha, Team.Beta })
            {
                Color light = _profile.ColorFor(team, JetpackArmorTier.Light);
                Color medium = _profile.ColorFor(team, JetpackArmorTier.Medium);
                Color heavy = _profile.ColorFor(team, JetpackArmorTier.Heavy);
                Assert.That(ColorDistance(light, medium), Is.GreaterThan(0.08f));
                Assert.That(ColorDistance(medium, heavy), Is.GreaterThan(0.08f));
                Assert.That(ColorDistance(
                    _profile.AccentFor(team, JetpackArmorTier.Light), light),
                    Is.GreaterThan(0.1f));
                Assert.That(ColorDistance(
                    _profile.AccentFor(team, JetpackArmorTier.Heavy), heavy),
                    Is.GreaterThan(0.1f));
            }

            Assert.That(ColorDistance(
                _profile.ColorFor(Team.Alpha, JetpackArmorTier.Medium),
                _profile.ColorFor(Team.Beta, JetpackArmorTier.Medium)),
                Is.GreaterThan(0.5f));
            AssertColorClose(_profile.particleSmoke,
                new Color32(0x7B, 0x83, 0x91, 0xFF));
            AssertColorClose(_profile.particleHeat,
                new Color32(0xE8, 0xE2, 0xFF, 0xFF));
            AssertColorClose(_profile.particleSurfaceWash,
                new Color32(0xB8, 0xD8, 0xE8, 0xFF));
        }

        [Test]
        public void PhysicalWingCountsAndLodBudgetsNeverInventStrands()
        {
            Assert.AreEqual(4,
                _profile.GetClassStyle(JetpackArmorTier.Light).physicalWingCount);
            Assert.AreEqual(4,
                _profile.GetClassStyle(JetpackArmorTier.Medium).physicalWingCount);
            Assert.AreEqual(2,
                _profile.GetClassStyle(JetpackArmorTier.Heavy).physicalWingCount);

            foreach (JetpackArmorTier tier in new[]
            {
                JetpackArmorTier.Light,
                JetpackArmorTier.Medium,
                JetpackArmorTier.Heavy
            })
            {
                int available = tier == JetpackArmorTier.Heavy ? 2 : 4;
                Assert.AreEqual(available,
                    _profile.StrandBudgetFor(tier, WakeQualityTier.Hero, available));
                Assert.AreEqual(available,
                    _profile.StrandBudgetFor(tier, WakeQualityTier.Near, available));
                Assert.AreEqual(2,
                    _profile.StrandBudgetFor(tier, WakeQualityTier.Mid, available));
                Assert.AreEqual(1,
                    _profile.StrandBudgetFor(tier, WakeQualityTier.Far, available));
                Assert.AreEqual(0,
                    _profile.StrandBudgetFor(tier, WakeQualityTier.Culled, available));
            }
        }

        [Test]
        public void WakeMemoryRecordsExpressionAtBirthAndClassChangesPersistence()
        {
            GameObject root = CreateRibbon(out RibbonTrail ribbon);
            try
            {
                WakeExpression maneuver = new WakeExpression
                {
                    signedTurn = -0.75f,
                    braking = 0.62f,
                    launch = 0.91f,
                    energy = 0.27f,
                    damage = 0.48f
                };
                ribbon.SetFrameCharacter(
                    _profile.GetClassStyle(JetpackArmorTier.Light));
                ribbon.SetEmitterSignature(3, 4, 1f);
                ribbon.SetExpression(maneuver,
                    _profile.interactionRadius, _profile.interactionStrength);
                Invoke(ribbon, "EnsureMeshes");
                Invoke(ribbon, "Append", Vector3.zero, 0f);

                ribbon.SetExpression(WakeExpression.Healthy,
                    _profile.interactionRadius, _profile.interactionStrength);
                RibbonTrail.Point stored = Points(ribbon)[0];
                Assert.AreEqual(maneuver.signedTurn,
                    stored.expression.signedTurn, 0.0001f);
                Assert.AreEqual(maneuver.braking,
                    stored.expression.braking, 0.0001f);
                Assert.AreEqual(maneuver.launch,
                    stored.expression.launch, 0.0001f);
                Assert.AreEqual(maneuver.energy,
                    stored.expression.energy, 0.0001f);
                Assert.AreEqual(maneuver.damage,
                    stored.expression.damage, 0.0001f);
                Assert.AreEqual(3, ribbon.EmitterIndex);
                Assert.AreEqual(4, ribbon.EmitterCount);

                ribbon.SetFrameCharacter(
                    _profile.GetClassStyle(JetpackArmorTier.Heavy));
                float heavyLifetime = ribbon.EffectiveLifetime;
                ribbon.SetFrameCharacter(
                    _profile.GetClassStyle(JetpackArmorTier.Medium));
                float mediumLifetime = ribbon.EffectiveLifetime;
                ribbon.SetFrameCharacter(
                    _profile.GetClassStyle(JetpackArmorTier.Light));
                float lightLifetime = ribbon.EffectiveLifetime;
                Assert.That(heavyLifetime, Is.GreaterThan(mediumLifetime));
                Assert.That(mediumLifetime, Is.GreaterThan(lightLifetime));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void DiscontinuityPolicyRejectsSnapsButAllowsExpectedFastTravel()
        {
            Assert.IsTrue(_profile.IsDiscontinuity(
                _profile.discontinuityDistance + 0.01f, 0f, 1f / 60f));
            Assert.IsFalse(_profile.IsDiscontinuity(
                _profile.discontinuityDistance - 0.01f, 0f, 1f / 60f));
            Assert.IsFalse(_profile.IsDiscontinuity(
                20f, 100f, 0.1f));
            Assert.IsTrue(_profile.IsDiscontinuity(
                30f, 100f, 0.1f));
            Assert.IsTrue(_profile.IsDiscontinuity(
                float.NaN, 10f, 1f / 60f));
        }

        [Test]
        public void TeamAuthorityAndKeyCuePreserveEnvelopeWhileChangingCore()
        {
            Color gale = _profile.ColorFor(
                Team.Alpha, JetpackArmorTier.Medium);
            Color forge = _profile.ColorFor(
                Team.Beta, JetpackArmorTier.Medium);
            AssertColorClose(gale, new Color32(0x25, 0xD9, 0x82, 0xFF));
            AssertColorClose(forge, new Color32(0xFF, 0x6B, 0x2C, 0xFF));

            GameObject root = CreateRibbon(out RibbonTrail ribbon);
            try
            {
                WakeStateStyle style = _profile.GetStateStyle(WakeMovementState.Fly);
                WakeQualitySettings quality =
                    _profile.GetQuality(WakeQualityTier.Hero);
                ribbon.SetWakePalette(gale,
                    _profile.AccentFor(Team.Alpha, JetpackArmorTier.Medium));
                ribbon.SetMotion(0.8f, new Vector3(0f, 0f, 20f));
                Invoke(ribbon, "EnsureMeshes");
                for (int i = 0; i < 4; i++)
                    Invoke(ribbon, "Append", new Vector3(0f, 2f, i), i * 0.2f);

                ribbon.SetPresentation(style, quality, 1f, false,
                    _profile.keyCoreColor, 0f);
                Invoke(ribbon, "BuildMeshes", 0.65f);
                Color[] normalEnvelope = (Color[])ribbon.EnvelopeMesh.colors.Clone();
                Color[] normalCore = (Color[])ribbon.CoreMesh.colors.Clone();

                ribbon.SetPresentation(style, quality, 1f, true,
                    _profile.keyCoreColor, _profile.keyCoreBlend);
                Invoke(ribbon, "BuildMeshes", 0.65f);
                Color[] keyEnvelope = ribbon.EnvelopeMesh.colors;
                Color[] keyCore = ribbon.CoreMesh.colors;

                Assert.AreEqual(normalEnvelope.Length, keyEnvelope.Length);
                for (int i = 0; i < normalEnvelope.Length; i++)
                    AssertColorClose(normalEnvelope[i], keyEnvelope[i], 0.0001f);
                Assert.That(ColorDistance(normalCore[normalCore.Length - 1],
                    keyCore[keyCore.Length - 1]), Is.GreaterThan(0.05f),
                    "Key cue must alter the inner filament.");
                Assert.That(ColorDistance(keyEnvelope[keyEnvelope.Length - 1], gale),
                    Is.LessThan(0.35f),
                    "The newest envelope must remain team-anchored.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [TestCase(1f, 0f, 0f)]
        [TestCase(0f, -1f, 0f)]
        [TestCase(0.2f, 0.7f, -0.4f)]
        public void SurfaceContactAcceptsWallsCeilingsAndCurvedNormals(
            float x, float y, float z)
        {
            GameObject root = CreateRibbon(out RibbonTrail ribbon);
            try
            {
                Vector3 normal = new Vector3(x, y, z).normalized;
                Vector3 point = new Vector3(3f, 4f, 5f);
                ribbon.SetPresentation(
                    _profile.GetStateStyle(WakeMovementState.Drift),
                    _profile.GetQuality(WakeQualityTier.Near),
                    1f, false, _profile.keyCoreColor, 0f);
                ribbon.SetSurfaceContact(true, point, normal);
                Assert.IsTrue(ribbon.SurfaceContact);
                Invoke(ribbon, "EnsureMeshes");
                Invoke(ribbon, "Append", point + normal * 0.3f, 0f);
                RibbonTrail.Point stored = Points(ribbon)[0];
                Assert.IsTrue(stored.surfaceContact);
                Assert.That(Vector3.Angle(stored.surfaceNormal, normal),
                    Is.LessThan(0.001f));
                Assert.That(Vector3.Distance(stored.surfacePoint, point),
                    Is.LessThan(0.0001f));

                ribbon.SetSurfaceContact(true, point,
                    new Vector3(float.NaN, 0f, 0f));
                Assert.IsFalse(ribbon.SurfaceContact);
                ribbon.SetSurfaceContact(true, point, Vector3.zero);
                Assert.IsFalse(ribbon.SurfaceContact);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void RibbonStorageAndTierComplexityRemainBounded()
        {
            GameObject root = CreateRibbon(out RibbonTrail ribbon);
            try
            {
                ribbon.SetPresentation(
                    _profile.GetStateStyle(WakeMovementState.Coast),
                    _profile.GetQuality(WakeQualityTier.Far),
                    _profile.WidthFor(JetpackArmorTier.Heavy),
                    false, _profile.keyCoreColor, 0f);
                Invoke(ribbon, "EnsureMeshes");
                for (int i = 0; i < ribbon.MaxPoints * 3; i++)
                    Invoke(ribbon, "Append", new Vector3(i * 0.5f, 20f, 0f),
                        i * 0.01f);
                Assert.That(ribbon.LivePointCount,
                    Is.LessThanOrEqualTo(ribbon.MaxPoints));
                Invoke(ribbon, "BuildMeshes", ribbon.MaxPoints * 0.01f);
                int farUpperBound =
                    ((ribbon.LivePointCount - 1) *
                     _profile.GetQuality(WakeQualityTier.Far).subdivisions + 1) * 2;
                Assert.That(ribbon.EnvelopeMesh.vertexCount,
                    Is.LessThanOrEqualTo(farUpperBound));
                Assert.That(ribbon.CoreMesh.vertexCount,
                    Is.EqualTo(ribbon.EnvelopeMesh.vertexCount));
                Assert.AreEqual(WakeQualityTier.Far, ribbon.QualityTier);
                Assert.IsFalse(ribbon.ParticlesAllowed);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ForgedPlayerOwnsCanonicalWakeProfileAndLayeredRibbons()
        {
            GameObject prefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            Assert.IsNotNull(prefab);
            JetpackVisualController controller =
                prefab.GetComponent<JetpackVisualController>();
            Assert.IsNotNull(controller);
            Assert.AreSame(_profile, controller.WakeProfile);
            Assert.That(controller.MaxRibbonDistance,
                Is.EqualTo(_profile.farDistance).Within(0.001f));
            RibbonTrail[] ribbons =
                prefab.GetComponentsInChildren<RibbonTrail>(true);
            Assert.That(ribbons.Length, Is.GreaterThanOrEqualTo(10));
            foreach (RibbonTrail ribbon in ribbons)
                Assert.That(ribbon.MaxPoints, Is.LessThanOrEqualTo(384));
        }

        [Test]
        public void ForgedPlayerUsesOnlyRealWingEmittersInFourFourTwoTopology()
        {
            GameObject prefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            Assert.IsNotNull(prefab);
            AssertTierTopology(prefab.transform, "JetRig_Light", 4);
            AssertTierTopology(prefab.transform, "JetRig_Medium", 4);
            AssertTierTopology(prefab.transform, "JetRig_Heavy", 2);

            foreach (Transform child in prefab.GetComponentsInChildren<Transform>(true))
            {
                Assert.IsFalse(child.name.StartsWith("JPW_", StringComparison.Ordinal),
                    "Donor rebuild hardware must not survive the canonical forge.");
                Assert.IsFalse(child.name.StartsWith("DonorShell_", StringComparison.Ordinal),
                    "Donor rebuild shells must not survive the canonical forge.");
            }
        }

        static void AssertTierTopology(
            Transform player, string rigName, int expectedEmitters)
        {
            Transform rig = null;
            foreach (Transform child in player.GetComponentsInChildren<Transform>(true))
                if (child.name == rigName)
                {
                    rig = child;
                    break;
                }
            Assert.IsNotNull(rig, "Missing forged rig " + rigName);

            int emitters = 0;
            int mainRibbons = 0;
            foreach (Transform child in rig.GetComponentsInChildren<Transform>(true))
                if (child.name.StartsWith("JetEmitter_", StringComparison.Ordinal))
                    emitters++;
            foreach (RibbonTrail ribbon in rig.GetComponentsInChildren<RibbonTrail>(true))
            {
                if (ribbon.VortexMode) continue;
                mainRibbons++;
                Assert.IsTrue(ribbon.transform.parent.name.StartsWith(
                    "JetEmitter_", StringComparison.Ordinal),
                    rigName + " has a Wake not parented to physical wing hardware.");
            }
            Assert.AreEqual(expectedEmitters, emitters, rigName + " emitter count");
            Assert.AreEqual(expectedEmitters, mainRibbons, rigName + " Wake count");
        }

        static GameObject CreateRibbon(out RibbonTrail ribbon)
        {
            var root = new GameObject("WakePresentationTestRibbon");
            var envelopeFilter = root.AddComponent<MeshFilter>();
            var envelopeRenderer = root.AddComponent<MeshRenderer>();
            var coreObject = new GameObject("Core");
            coreObject.transform.SetParent(root.transform, false);
            var coreFilter = coreObject.AddComponent<MeshFilter>();
            var coreRenderer = coreObject.AddComponent<MeshRenderer>();
            ribbon = root.AddComponent<RibbonTrail>();
            ribbon.Configure(
                envelopeFilter, envelopeRenderer, coreFilter, coreRenderer, 17u);
            ribbon.ConfigureMainExhaust();
            return root;
        }

        static RibbonTrail.Point[] Points(RibbonTrail ribbon)
        {
            return (RibbonTrail.Point[])typeof(RibbonTrail)
                .GetField("_points", PrivateInstance).GetValue(ribbon);
        }

        static void Invoke(object target, string method, params object[] arguments)
        {
            MethodInfo info = target.GetType().GetMethod(method, PrivateInstance);
            Assert.IsNotNull(info, "Missing test target method " + method);
            info.Invoke(target, arguments);
        }

        static void AssertColorClose(Color actual, Color expected,
            float tolerance = 0.001f)
        {
            Assert.That(ColorDistance(actual, expected), Is.LessThan(tolerance));
        }

        static float ColorDistance(Color a, Color b)
        {
            return Vector4.Distance(
                new Vector4(a.r, a.g, a.b, a.a),
                new Vector4(b.r, b.g, b.b, b.a));
        }
    

[Test]
        public void RegisteredDynamicSurfaceUpdatesStoredPlaneWithoutAnotherQuery()
        {
            GameObject root = CreateRibbon(out RibbonTrail ribbon);
            var surface = new GameObject("DynamicDriftSurface");
            try
            {
                surface.transform.SetPositionAndRotation(
                    new Vector3(4f, 6f, -2f),
                    Quaternion.Euler(15f, 25f, 10f));
                Vector3 localPoint = new Vector3(0.5f, 0.2f, -0.4f);
                Vector3 localNormal = new Vector3(0f, 1f, 0.2f).normalized;
                Vector3 point = surface.transform.TransformPoint(localPoint);
                Vector3 normal = surface.transform.TransformDirection(localNormal);

                ribbon.SetPresentation(
                    _profile.GetStateStyle(WakeMovementState.Drift),
                    _profile.GetQuality(WakeQualityTier.Near),
                    1f, false, _profile.keyCoreColor, 0f);
                ribbon.SetSurfaceContact(
                    true, point, normal, surface.transform);
                Invoke(ribbon, "EnsureMeshes");
                Invoke(ribbon, "Append", point + normal * 0.3f, 0f);

                surface.transform.SetPositionAndRotation(
                    new Vector3(8f, 3f, 5f),
                    Quaternion.Euler(-20f, 80f, 35f));
                Invoke(ribbon, "Advect", 0.1f, 0.1f);
                RibbonTrail.Point stored = Points(ribbon)[0];

                Assert.That(Vector3.Distance(stored.surfacePoint,
                    surface.transform.TransformPoint(localPoint)),
                    Is.LessThan(0.0001f));
                Assert.That(Vector3.Angle(stored.surfaceNormal,
                    surface.transform.TransformDirection(localNormal)),
                    Is.LessThan(0.001f));
                Assert.AreSame(surface.transform, stored.surfaceTransform);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(surface);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
}
}
