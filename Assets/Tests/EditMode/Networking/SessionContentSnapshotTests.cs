using System;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.Networking;
using UnityEditor;

namespace Tarsiege.Tests.Networking
{
    [TestFixture]
    public sealed class SessionContentSnapshotTests
    {
        const string SnapshotPath =
            "Assets/Scripts/Networking/Simulation/SessionContentSnapshot.cs";
        
        const string ControllerPath =
            "Assets/Scripts/Networking/Bootstrap/NetworkSessionController.cs";
const string InstallerPath =
            "Assets/Scripts/Networking/Simulation/SandboxSimulationSessionInstaller.cs";

        [SetUp]
        public void SetUp()
        {
            SandboxSimulationSessionInstaller.Teardown();
            SessionContentSnapshot.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            SandboxSimulationSessionInstaller.Teardown();
            SessionContentSnapshot.Reset();
        }

        [Test]
        public void GetOrFreezeReturnsOneIdentityAndInvokesItsFactoryOnce()
        {
            SimulationContentManifest canonical = CanonicalManifestSource.Build();
            int buildCount = 0;

            SimulationContentManifest first = SessionContentSnapshot.GetOrFreeze(() =>
            {
                buildCount++;
                return canonical;
            });
            SimulationContentManifest second = SessionContentSnapshot.GetOrFreeze(() =>
                throw new InvalidOperationException("a frozen snapshot rebuilt"));

            Assert.That(first, Is.SameAs(canonical));
            Assert.That(second, Is.SameAs(first));
            Assert.That(buildCount, Is.EqualTo(1));
        }

        [Test]
        public void ProductionGetOrFreezeReturnsTheSameCanonicalInstance()
        {
            SimulationContentManifest first = SessionContentSnapshot.GetOrFreeze();
            SimulationContentManifest second = SessionContentSnapshot.GetOrFreeze();

            Assert.That(first, Is.Not.Null);
            Assert.That(second, Is.SameAs(first));
        }

[Test]
        public void InstallerTeardownNeverReleasesTheControllerOwnedSnapshot()
        {
            SimulationContentManifest canonical = CanonicalManifestSource.Build();
            int buildCount = 0;
            SimulationContentManifest first = SessionContentSnapshot.GetOrFreeze(() =>
            {
                buildCount++;
                return canonical;
            });

            SandboxSimulationSessionInstaller.Teardown();

            SimulationContentManifest second = SessionContentSnapshot.GetOrFreeze(() =>
            {
                buildCount++;
                return CanonicalManifestSource.Build();
            });

            Assert.That(second, Is.SameAs(first));
            Assert.That(buildCount, Is.EqualTo(1));
        }

[Test]
        public void StaleOwnerCannotReleaseANewerLogicalSession()
        {
            SimulationContentManifest stale = CanonicalManifestSource.Build();
            SimulationContentManifest current = CanonicalManifestSource.Build();

            SessionContentSnapshot.GetOrFreeze(() => stale);
            Assert.That(SessionContentSnapshot.Release(stale), Is.True);
            SessionContentSnapshot.GetOrFreeze(() => current);

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
                () => SessionContentSnapshot.Release(stale));
            Assert.That(exception.Message, Does.Contain("stale"));
            Assert.That(SessionContentSnapshot.Current, Is.SameAs(current));
        }


[Test]
        public void ExpectedIdentityReleaseAllowsADistinctNextLogicalSession()
        {
            SimulationContentManifest first = CanonicalManifestSource.Build();
            SimulationContentManifest second = CanonicalManifestSource.Build();

            Assert.That(
                SessionContentSnapshot.GetOrFreeze(() => first), Is.SameAs(first));
            Assert.That(SessionContentSnapshot.Release(first), Is.True);
            Assert.That(SessionContentSnapshot.Release(first), Is.False);
            Assert.That(
                SessionContentSnapshot.GetOrFreeze(() => second), Is.SameAs(second));
            Assert.That(second, Is.Not.SameAs(first));
        }


        [Test]
        public void AFailedFactoryLeavesTheSnapshotUnfrozen()
        {
            Assert.Throws<InvalidOperationException>(() =>
                SessionContentSnapshot.GetOrFreeze(() =>
                    throw new InvalidOperationException("expected")));
            Assert.Throws<InvalidOperationException>(() =>
                SessionContentSnapshot.GetOrFreeze(() => null));

            SimulationContentManifest recovered = SessionContentSnapshot.GetOrFreeze();
            Assert.That(recovered, Is.Not.Null);
        }

[Test]
        public void ProductionHasOneBuildSiteOneReleaseOwnerAndConsumerOnlyInstaller()
        {
            string snapshot = LoadSource(SnapshotPath);
            string installer = LoadSource(InstallerPath);
            string controller = LoadSource(ControllerPath);

            Assert.That(Count(snapshot, "CanonicalManifestSource.Build"), Is.EqualTo(1));
            Assert.That(installer, Does.Not.Contain("CanonicalManifestSource.Build"));
            Assert.That(
                Count(installer, "SessionContentSnapshot.GetOrFreeze()"), Is.EqualTo(2));
            Assert.That(installer, Does.Not.Contain("SessionContentSnapshot.Reset"));
            Assert.That(installer, Does.Not.Contain("SessionContentSnapshot.Release"));
            Assert.That(
                Count(controller, "SessionContentSnapshot.Release(expected)"), Is.EqualTo(1));
            Assert.That(
                Count(controller,
                    "ConnectionApprovalGate.BuildLocalPayload(manifest.Hash)"), Is.EqualTo(1));
            Assert.That(snapshot,
                Does.Contain("RuntimeInitializeLoadType.SubsystemRegistration"));

            int owner = controller.IndexOf(
                "void CompleteLogicalSessionContent", StringComparison.Ordinal);
            int clear = controller.IndexOf(
                "ClearConnectionApprovalReferences();", owner, StringComparison.Ordinal);
            int teardown = controller.IndexOf(
                "SandboxSimulationSessionInstaller.Teardown();", clear, StringComparison.Ordinal);
            int release = controller.IndexOf(
                "SessionContentSnapshot.Release(expected);", teardown, StringComparison.Ordinal);
            Assert.That(clear, Is.GreaterThan(owner));
            Assert.That(teardown, Is.GreaterThan(clear));
            Assert.That(release, Is.GreaterThan(teardown),
                "approval refs must clear before host teardown and expected release");
        }

        static string LoadSource(string path)
        {
            MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
            Assert.That(script, Is.Not.Null, path);
            return script.text;
        }

        static int Count(string source, string needle)
        {
            int count = 0;
            int offset = 0;
            while ((offset = source.IndexOf(
                       needle, offset, StringComparison.Ordinal)) >= 0)
            {
                count++;
                offset += needle.Length;
            }

            return count;
        }
    }
}
