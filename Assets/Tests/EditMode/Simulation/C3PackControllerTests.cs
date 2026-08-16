using System;
using NUnit.Framework;
using System.Reflection;

using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class C3PackControllerTests
    {
        GameObject _owner;
        EnergyPool _energy;
        Health _health;
        TargetableEntity _targetable;
        PackController _packs;

        [SetUp]
        public void SetUp()
        {
            _owner = new GameObject("C3PackControllerTests");
            _energy = _owner.AddComponent<EnergyPool>();
            _health = _owner.AddComponent<Health>();
            _owner.AddComponent<AmmoInventory>();
            _targetable = _owner.AddComponent<TargetableEntity>();
            _packs = _owner.AddComponent<PackController>();

            InvokeAwake(_energy);
            InvokeAwake(_health);
            InvokeAwake(_packs);

        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_owner);
        }

        [Test]
        public void AdapterRoundTripRestoresPackIdentityAndActiveState()
        {
            PackDefinition repair = Load("RepairPack");
            _packs.Equip(repair);
            _packs.ToggleActive();

            var adapter = new PackControllerStateAdapter(_packs);
            byte[] captured = adapter.Capture();
            ulong before = Exact(adapter);
            int notifications = 0;
            _packs.PackChanged += (_, __) => notifications++;

            _packs.ToggleActive();
            Assert.That(_packs.IsActive, Is.False);

            notifications = 0;
            adapter.Restore(captured);

            Assert.That(_packs.IsActive, Is.True);
            Assert.That(_packs.Current.packId, Is.EqualTo("RepairPack"));
            Assert.That(Exact(adapter), Is.EqualTo(before));
            Assert.That(notifications, Is.Zero,
                "restore leaked a presentation notification");
        }

        [Test]
        public void ActiveRepairUsesOneAuthoritativeTickDelta()
        {
            PackDefinition repair = Load("RepairPack");
            _packs.Equip(repair);
            _packs.ToggleActive();

            _health.ApplyDamage(new DamageInfo
            {
                amount = 10f,
                type = DamageType.Energy,
                sourceTeam = Team.Beta
            });
            float healthBefore = _health.Current;
            float energyBefore = _energy.Value;

            _packs.StepPack(Time(1));

            Assert.That(_health.Current, Is.GreaterThan(healthBefore));
            Assert.That(_energy.Value, Is.LessThan(energyBefore));
            Assert.That(
                _health.Current - healthBefore,
                Is.EqualTo(repair.param1 / SimulationProtocol.AuthoritativeTickRate)
                    .Within(0.0001f));
        }

        [Test]
        public void ShieldDerivedModifierIsRebuiltByRestore()
        {
            PackDefinition shield = Load("ShieldPack");
            _packs.Equip(shield);
            byte[] captured = new PackControllerStateAdapter(_packs).Capture();

            _packs.Equip(null);
            Assert.That(_health.damageModifier, Is.Null);

            new PackControllerStateAdapter(_packs).Restore(captured);
            Assert.That(_health.damageModifier, Is.Not.Null);
        }

        [Test]
        public void PackTypeTableIsStable()
        {
            PackTypeIds.ValidateTable();
            Assert.That(
                PackTypeIds.TryFromLegacyPackId(
                    "SatchelPack", out StableContentId satchel),
                Is.True);
            Assert.That(
                (PackTypeIds.BehaviourOf(satchel) &
                 PackBehaviour.Satchel) != 0,
                Is.True);
        }

        [Test]
        public void CloakTargetabilityUsesRestorableSimulationTickDeadline()
        {
            PackDefinition cloak = Load("CloakPack");
            _packs.Equip(cloak);
            _packs.ToggleActive();
            _packs.StepPack(Time(10));

            Assert.That(_packs.IsActive, Is.True);
            Assert.That(_targetable.IsCloaked, Is.True);
            Assert.That(_targetable.FiredRecently, Is.False);

            _packs.NotifyWeaponFired(Time(10));
            var adapter = new PackControllerStateAdapter(_packs);
            byte[] captured = adapter.Capture();
            PackControllerState capturedState =
                PackControllerStateCodec.Deserialize(captured);

            Assert.That(capturedState.CloakBreakUntilTick, Is.EqualTo(130UL));
            Assert.That(_targetable.IsCloaked, Is.False);
            Assert.That(_targetable.FiredRecently, Is.True);

            _packs.StepPack(Time(129));
            Assert.That(_targetable.IsCloaked, Is.False);

            _targetable.LastFiredTime = UnityEngine.Time.time;
            _packs.StepPack(Time(130));
            Assert.That(_targetable.IsCloaked, Is.True);
            Assert.That(_targetable.FiredRecently, Is.False,
                "presentation time must not re-break authoritative cloak");

            adapter.Restore(captured);
            Assert.That(_targetable.IsCloaked, Is.False);
            Assert.That(_targetable.FiredRecently, Is.True);
            Assert.That(
                _packs.CaptureSimulationState().CloakBreakUntilTick,
                Is.EqualTo(130UL));
        }

        [Test]
        public void RestoreOnAPeerThatNeverToggledCreatesTheCloakPresentationComponent()
        {
            // D-9 packs sweep: SetActiveState is the only place this component used to be
            // created, and only the process that directly toggled the pack ever called it.
            // A remote peer restoring another avatar's baseline through the adapter alone
            // must still gain the fade component — otherwise TargetableEntity.IsCloaked is
            // correctly replicated with nothing anywhere subscribed to render it.
            PackDefinition cloak = Load("CloakPack");
            _packs.Equip(cloak);
            _packs.ToggleActive();
            Assert.That(_packs.IsActive, Is.True);

            byte[] captured = new PackControllerStateAdapter(_packs).Capture();

            var remoteOwner = new GameObject("RemotePeerCopy_Cloak");
            try
            {
                remoteOwner.AddComponent<EnergyPool>();
                remoteOwner.AddComponent<Health>();
                remoteOwner.AddComponent<AmmoInventory>();
                TargetableEntity remoteTargetable = remoteOwner.AddComponent<TargetableEntity>();
                PackController remotePacks = remoteOwner.AddComponent<PackController>();
                InvokeAwake(remotePacks);

                Assert.That(remotePacks.GetComponent<CloakState>(), Is.Null,
                    "precondition: a freshly-spawned remote copy carries no cloak component yet");

                new PackControllerStateAdapter(remotePacks).Restore(captured);

                CloakState cloakComponent = remotePacks.GetComponent<CloakState>();
                Assert.That(cloakComponent, Is.Not.Null,
                    "a remote peer restoring a cloaked baseline must gain the fade component");
                Assert.That(cloakComponent.enabled, Is.True);
                Assert.That(remoteTargetable.IsCloaked, Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(remoteOwner);
            }
        }

        [Test]
        public void RestoreOnAPeerThatNeverToggledCreatesTheJammerPresentationComponent()
        {
            // Same replicated-baseline gap as the cloak test above, for the jammer field
            // SensorNetwork queries against.
            PackDefinition jammer = Load("JammerPack");
            _packs.Equip(jammer);
            _packs.ToggleActive();
            Assert.That(_packs.IsActive, Is.True);

            byte[] captured = new PackControllerStateAdapter(_packs).Capture();

            var remoteOwner = new GameObject("RemotePeerCopy_Jammer");
            try
            {
                remoteOwner.AddComponent<EnergyPool>();
                remoteOwner.AddComponent<Health>();
                remoteOwner.AddComponent<AmmoInventory>();
                remoteOwner.AddComponent<TargetableEntity>();
                PackController remotePacks = remoteOwner.AddComponent<PackController>();
                InvokeAwake(remotePacks);

                Assert.That(remotePacks.GetComponentInChildren<JammerField>(true), Is.Null,
                    "precondition: a freshly-spawned remote copy carries no jammer field yet");

                new PackControllerStateAdapter(remotePacks).Restore(captured);

                JammerField field = remotePacks.GetComponentInChildren<JammerField>(true);
                Assert.That(field, Is.Not.Null,
                    "a remote peer restoring a jammed baseline must gain the JammerField");
                Assert.That(field.gameObject.activeSelf, Is.True);
                Assert.That(field.radius,
                    Is.EqualTo(jammer.param1 > 0f ? jammer.param1 : 40f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(remoteOwner);
            }
        }

        [Test]
        public void IdentityLessLiveDeployablesStillFailClosed()
        {
            // C4 item 6 narrowed this gate: BOUND deployables carry durable ids and
            // capture legally; a live deployable WITHOUT identity (the legacy unbound
            // path) must still refuse. The satchel field is that path's simplest shape.
            var adapter = new PackControllerStateAdapter(_packs);
            byte[] emptyCapture = adapter.Capture();

            FieldInfo field = typeof(PackController).GetField(
                "_satchel",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null);
            var marker = new GameObject("UnidentifiedDeployable");

            try
            {
                field.SetValue(_packs, marker);

                InvalidOperationException captureError =
                    Assert.Throws<InvalidOperationException>(
                        () => adapter.Capture());
                StringAssert.Contains("C4 lifecycle identity", captureError.Message);

                InvalidOperationException restoreError =
                    Assert.Throws<InvalidOperationException>(
                        () => adapter.Restore(emptyCapture));
                StringAssert.Contains("C4 lifecycle identity", restoreError.Message);
            }
            finally
            {
                field.SetValue(_packs, null);
                UnityEngine.Object.DestroyImmediate(marker);
            }
        }


        static PackDefinition Load(string id)
        {
            PackDefinition definition =
                Resources.Load<PackDefinition>(TarsiegePaths.PackDir + id);
            Assert.That(definition, Is.Not.Null, $"missing pack asset {id}");
            return definition;
        }

        static SimTime Time(ulong tick) =>
            new SimTime(
                new SimTick(tick),
                SimulationProtocol.AuthoritativeTickRate,
                SimulationProtocol.MovementSubsteps);

        static ulong Exact(IComponentStateAdapter adapter)
        {
            var builder = new StateHashBuilder();
            adapter.AppendExactState(ref builder);
            return builder.Value;
        }
    

static void InvokeAwake(MonoBehaviour behaviour)
        {
            MethodInfo awake = behaviour.GetType().GetMethod(
                "Awake",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(awake, Is.Not.Null);
            awake.Invoke(behaviour, null);
        }
}
}
