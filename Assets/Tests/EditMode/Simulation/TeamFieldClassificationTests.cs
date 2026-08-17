using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// The four unclassified <c>team</c> fields the wave-1 breadth report found, and the
    /// two propagation seams that make two of those classifications TRUE rather than
    /// merely asserted.
    ///
    /// <para><b>What an A2-002 finding actually costs.</b> §C6 says every mutable field in
    /// a simulation component carries a classification, and the reason is not tidiness: the
    /// classification is what decides whether a field is captured for rollback, restored on
    /// a correction, hashed into the content fingerprint, or ignored. An unclassified
    /// <c>team</c> is a field nobody has decided whether a replay must reproduce — and team
    /// is the value that decides who a missile locks, whose sensors a jammer blinds, which
    /// stand scores and whose HUD draws a spot.</para>
    ///
    /// <para><b>Zero protocol atoms.</b> Nothing here adds a wire field. Three of the four
    /// are <c>SimConfig</c> copies of a value the authority already sends as
    /// <c>HealthState.Team</c>, and the fourth is <c>Presentation</c>. The two behavioural
    /// tests below pin the paths that keep the copies honest.</para>
    /// </summary>
    [TestFixture]
    public sealed class TeamFieldClassificationTests
    {
        readonly List<GameObject> _cleanup = new List<GameObject>();
        readonly List<Component> _enabled = new List<Component>();

        [TearDown]
        public void TearDown()
        {
            // Symmetry with EnableInEditMode: OnDisable does not run in EditMode either,
            // so a hand-enabled component has to be hand-disabled or it stays in
            // RegistryOf<T> after its GameObject is gone and poisons the next fixture.
            for (int i = _enabled.Count - 1; i >= 0; i--)
                if (_enabled[i] != null) Invoke(_enabled[i], "OnDisable");
            _enabled.Clear();

            for (int i = _cleanup.Count - 1; i >= 0; i--)
                if (_cleanup[i] != null) Object.DestroyImmediate(_cleanup[i]);
            _cleanup.Clear();
        }

        GameObject New(string name)
        {
            var go = new GameObject(name);
            _cleanup.Add(go);
            return go;
        }

        /// <summary>
        /// EDIT MODE DOES NOT RUN <c>Awake</c> OR <c>OnEnable</c>. Same fixture concession
        /// the neighbouring <c>L2SceneAuthoredBaseObjectBindingTests</c> documents at
        /// length: <c>AddComponent</c> in an EditMode fixture yields a component whose
        /// initialisation never ran, so a test built on it measures an empty rig. Driven
        /// explicitly, in the real order, and never claimed to be the production path.
        /// </summary>
        void EnableInEditMode(Component component)
        {
            Invoke(component, "Awake");
            Invoke(component, "OnEnable");
            _enabled.Add(component);
        }

        static void Invoke(Component component, string method)
        {
            MethodInfo info = component.GetType().GetMethod(
                method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (info != null && info.GetParameters().Length == 0)
                info.Invoke(component, null);
        }

        // ------------------------------------------------------- the classifications

        /// <summary>
        /// The declared table. The first four rows are the wave-1 findings; the last two are
        /// the fields those four were classified BY MIRRORING, and they are in the table so
        /// that moving a reference silently — reclassifying <c>Health.team</c>, say — fails
        /// here instead of leaving four copies quietly justified by a rule that changed.
        /// </summary>
        static IEnumerable<TestCaseData> ClassifiedTeamFields()
        {
            yield return Row(typeof(MissileLock), "team", SimFieldClass.SimConfig,
                "a per-match copy of the owner's team, rewritten by " +
                "WeaponController.Initialize; HealthState.Team is what actually travels");
            yield return Row(typeof(JammerField), "team", SimFieldClass.SimConfig,
                "re-derived from PackController.MyTeam, which reads the replicated " +
                "Health.team live");
            yield return Row(typeof(FlagStand), "team", SimFieldClass.SimConfig,
                "authored map content: SceneForge is the only writer and a CTF plinth " +
                "never changes hands");
            yield return Row(typeof(SpotMarker), "team", SimFieldClass.Presentation,
                "every reader is a HUD; nothing in the simulation can see a spot");
            yield return Row(typeof(TargetableEntity), "team", SimFieldClass.SimConfig,
                "the reference the three SimConfig rows above were mirrored from");
            yield return Row(typeof(Health), "team", SimFieldClass.SimState,
                "the one team on the wire, and the reason the copies may be SimConfig");
        }

        static TestCaseData Row(Type owner, string field, SimFieldClass expected, string why) =>
            new TestCaseData(owner, field, expected, why)
                .SetName($"{owner.Name}_{field}_is_{expected}");

        [TestCaseSource(nameof(ClassifiedTeamFields))]
        public void TheTeamFieldCarriesItsC6Classification(
            Type owner, string fieldName, SimFieldClass expected, string why)
        {
            FieldInfo field = owner.GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null,
                owner.FullName + "." + fieldName + " is gone or renamed — this row is " +
                "then asserting nothing at all, which is the vacuity a classification " +
                "gate exists to prevent");

            var attribute = (SimFieldAttribute)Attribute.GetCustomAttribute(
                field, typeof(SimFieldAttribute));
            Assert.That(attribute, Is.Not.Null,
                owner.FullName + "." + fieldName + " carries no [SimField] — an A2-002 " +
                "finding. §C6: an unclassified mutable field in a simulation component " +
                "fails the build. Expected " + expected + ", because " + why);
            Assert.That(attribute.Classification, Is.EqualTo(expected),
                owner.FullName + "." + fieldName + " is classified " +
                attribute.Classification + ". Expected " + expected + ", because " + why +
                ". Changing a classification changes whether the field is captured, " +
                "restored and hashed — say so in the milestone that changes it.");
        }

        /// <summary>
        /// The discrimination check, so the parameterised test above cannot be passing
        /// because the reflection returns the same answer for everything: two fields of the
        /// same name and the same type, on two components that sit on the same GameObject,
        /// carry two DIFFERENT classifications, and the reader tells them apart.
        /// </summary>
        [Test]
        public void TheClassificationReaderDistinguishesTwoFieldsOfTheSameName()
        {
            SimFieldClass onHealth = ClassOf(typeof(Health), "team");
            SimFieldClass onTargetable = ClassOf(typeof(TargetableEntity), "team");

            Assert.That(onHealth, Is.EqualTo(SimFieldClass.SimState));
            Assert.That(onTargetable, Is.EqualTo(SimFieldClass.SimConfig));
            Assert.That(onHealth, Is.Not.EqualTo(onTargetable),
                "Health.team and TargetableEntity.team are deliberately classified " +
                "differently — one is the replicated authority, the other is a local " +
                "copy. If the reader cannot tell them apart it is reading nothing.");
        }

        static SimFieldClass ClassOf(Type owner, string fieldName)
        {
            FieldInfo field = owner.GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, owner.FullName + "." + fieldName);
            var attribute = (SimFieldAttribute)Attribute.GetCustomAttribute(
                field, typeof(SimFieldAttribute));
            Assert.That(attribute, Is.Not.Null, owner.FullName + "." + fieldName);
            return attribute.Classification;
        }

        // ------------------------------------------ the copies stay reachable (1 of 2)

        /// <summary>
        /// <b>WHY <c>MissileLock.team</c> MAY BE <c>SimConfig</c>:</b> because the wave-1
        /// fan-out reaches it. <c>Health.team</c> arrives on a peer inside baseline
        /// component 3, <c>Health.RestoreSimulationState</c> raises <c>TeamChanged</c>,
        /// <c>NetworkPlayerOwnership</c> calls <c>PlayerAvatar.SetTeam</c>, and SetTeam
        /// pushes the value through <c>WeaponController.Initialize</c> into the lock.
        ///
        /// <para>This test pins the LAST TWO LINKS, which are the ones that break silently:
        /// a lock left on the prefab's authored team acquires its own side and refuses the
        /// enemy, with no error anywhere. The wire half is D-6's and is not re-asserted
        /// here.</para>
        /// </summary>
        [Test]
        public void TheAvatarTeamFanoutReachesTheMissileLock()
        {
            GameObject go = New("TeamFanoutRig");

            var health = go.AddComponent<Health>();
            health.maxHealth = 100f;
            health.team = Team.Alpha;
            EnableInEditMode(health);

            var targetable = go.AddComponent<TargetableEntity>();
            targetable.team = Team.Alpha;
            EnableInEditMode(targetable);

            var missileLock = go.AddComponent<MissileLock>();
            missileLock.team = Team.Alpha;

            // WeaponController.Awake is NOT driven here, and that is deliberate rather
            // than lazy: it builds a LineRenderer child and a runtime Material, which an
            // EditMode fixture would leak into the editor's object cleanup report for no
            // gain. The one thing Awake does that this test needs is caching the sibling
            // lock, so that single field is supplied directly. The link under test is
            // Initialize's, not Awake's.
            var weapons = go.AddComponent<WeaponController>();
            FieldInfo cachedLock = typeof(WeaponController).GetField(
                "_missileLock", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(cachedLock, Is.Not.Null,
                "WeaponController._missileLock is gone or renamed — the fan-out this " +
                "fixture pins runs through it, so the rig can no longer be built and the " +
                "test would pass by measuring nothing");
            cachedLock.SetValue(weapons, missileLock);

            var avatar = go.AddComponent<PlayerAvatar>();
            avatar.team = Team.Alpha;
            avatar.health = health;
            avatar.targetable = targetable;
            avatar.weapons = weapons;

            Assert.That(missileLock.team, Is.EqualTo(Team.Alpha),
                "the rig starts on Alpha, or the assertion below proves nothing");

            avatar.SetTeam(Team.Beta);

            Assert.That(avatar.team, Is.EqualTo(Team.Beta));
            Assert.That(health.team, Is.EqualTo(Team.Beta));
            Assert.That(targetable.team, Is.EqualTo(Team.Beta));
            Assert.That(missileLock.team, Is.EqualTo(Team.Beta),
                "MissileLock.team did not follow SetTeam. It is SimConfig — never " +
                "captured, never on the wire — so this fan-out is the ONLY way an " +
                "authoritative team reaches it. Left behind, the lock treats its own " +
                "side as hostile and the enemy as friendly, silently.");
        }

        // ------------------------------------------ the copies stay reachable (2 of 2)

        /// <summary>
        /// <b>WHY <c>JammerField.team</c> MAY BE <c>SimConfig</c>:</b> because it is
        /// re-derived on every call rather than pinned at creation.
        ///
        /// <para>The write used to sit inside <c>EnsureJammerComponent</c>'s create-once
        /// guard, so the first activation fixed the team for the life of the avatar's
        /// jammer object and a participant the authority moved went on hiding the side they
        /// had left from its own <c>SensorNetwork</c> queries. The method is private and is
        /// reached by reflection here — a fixture concession, stated: the production caller
        /// is <c>PackController.StepPack</c>, which passes <c>MyTeam</c> and therefore the
        /// live replicated <c>Health.team</c>.</para>
        /// </summary>
        [Test]
        public void TheJammerTeamIsRederivedRatherThanPinnedAtCreation()
        {
            GameObject go = New("JammerRig");
            var packs = go.AddComponent<PackController>();

            MethodInfo ensure = typeof(PackController).GetMethod(
                "EnsureJammerComponent",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(ensure, Is.Not.Null,
                "PackController.EnsureJammerComponent is gone or renamed; this fixture " +
                "was the only thing asserting that a jammer's team follows its wearer");

            var first = (JammerField)ensure.Invoke(packs, new object[] { 40f, Team.Alpha });
            Assert.That(first, Is.Not.Null);
            Assert.That(first.team, Is.EqualTo(Team.Alpha),
                "the first activation must file the jammer under the wearer's team");

            var second = (JammerField)ensure.Invoke(packs, new object[] { 40f, Team.Beta });

            Assert.That(second, Is.SameAs(first),
                "the component is created once — if a second one appeared, this test is " +
                "measuring a fresh object rather than the re-derivation it claims to");
            Assert.That(second.team, Is.EqualTo(Team.Beta),
                "the jammer kept the team it was created with. That is the create-once " +
                "guard swallowing the write, and it makes the SimConfig classification a " +
                "lie: a player the roster moved keeps jamming for their old side, and " +
                "SensorNetwork hides the wrong team from the wrong sensors.");
            Assert.That(second.radius, Is.EqualTo(40f),
                "radius is authored per pack and must stay inside the create-once guard; " +
                "moving it out would let a pack swap resize a live field");
        }
    }
}
