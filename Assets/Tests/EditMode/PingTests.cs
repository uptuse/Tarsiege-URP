using NUnit.Framework;
using Tarsiege;
using UnityEngine;

namespace Tarsiege.Tests
{
    public class PingTests
    {
        GameObject _host;
        PingSystem _pings;

        [SetUp]
        public void SetUp()
        {
            RegistryOf<PingMarker>.Items.Clear();
            _host = new GameObject("PingSystemHost");
            _pings = _host.AddComponent<PingSystem>();
        }

        [TearDown]
        public void TearDown()
        {
            // Marker cleanup goes through the system so the registry stays coherent.
            _pings.Tick(1000f);
            Object.DestroyImmediate(_host);
            RegistryOf<PingMarker>.Items.Clear();
        }

        [Test]
        public void LocationPing_RegistersYellow_AndExpiresAt8s()
        {
            var marker = _pings.CreateLocationPing(new Vector3(10f, 0f, 20f));
            Assert.IsNotNull(marker);
            Assert.AreEqual(PingKind.Location, marker.kind);
            Assert.AreEqual(1, RegistryOf<PingMarker>.Items.Count);
            Assert.AreEqual(new Vector3(10f, 0f, 20f), marker.transform.position);

            // 7.9 s: still alive.
            for (int i = 0; i < 79; i++) _pings.Tick(0.1f);
            Assert.AreEqual(1, RegistryOf<PingMarker>.Items.Count);

            // Past 8 s: gone.
            _pings.Tick(0.2f);
            Assert.AreEqual(0, RegistryOf<PingMarker>.Items.Count);
        }

        [Test]
        public void EnemyPing_IsRed_FollowsTarget_AndExpiresAt4s()
        {
            var target = new GameObject("Hostile");
            try
            {
                target.transform.position = new Vector3(5f, 1f, 5f);
                var marker = _pings.CreateEnemyPing(target.transform, "HOSTILE");
                Assert.IsNotNull(marker);
                Assert.AreEqual(PingKind.Enemy, marker.kind);
                Assert.Greater(marker.Color.r, marker.Color.g); // red-dominant

                target.transform.position = new Vector3(50f, 2f, -8f);
                _pings.Tick(0.1f);
                Assert.AreEqual(target.transform.position, marker.transform.position);

                // 3.8 s total: alive. Past 4 s: expired.
                for (int i = 0; i < 37; i++) _pings.Tick(0.1f);
                Assert.AreEqual(1, RegistryOf<PingMarker>.Items.Count);
                _pings.Tick(0.3f);
                Assert.AreEqual(0, RegistryOf<PingMarker>.Items.Count);
            }
            finally
            {
                Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Cooldown_BlocksImmediateSecondPing()
        {
            Assert.IsNotNull(_pings.CreateLocationPing(Vector3.zero));
            Assert.IsNull(_pings.CreateLocationPing(Vector3.one), "0.5 s cooldown must block");

            _pings.Tick(0.6f);
            Assert.IsNotNull(_pings.CreateLocationPing(Vector3.one));
        }

        [Test]
        public void MaxThreeActive_OldestIsReplaced()
        {
            var first = _pings.CreateLocationPing(new Vector3(1f, 0f, 0f));
            _pings.Tick(0.6f);
            _pings.CreateLocationPing(new Vector3(2f, 0f, 0f));
            _pings.Tick(0.6f);
            _pings.CreateLocationPing(new Vector3(3f, 0f, 0f));
            _pings.Tick(0.6f);
            _pings.CreateLocationPing(new Vector3(4f, 0f, 0f));

            Assert.AreEqual(3, RegistryOf<PingMarker>.Items.Count);
            Assert.IsTrue(first == null, "oldest ping should have been destroyed");
        }
    }
}
