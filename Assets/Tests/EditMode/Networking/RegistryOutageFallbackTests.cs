using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using Tarsiege.Networking;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests.Networking
{
    [TestFixture]
    public sealed class RegistryOutageFallbackTests
    {
        const string DirectAddress = "203.0.113.77";
        const ushort DirectPort = 7979;

        [UnityTest]
        public IEnumerator RegistryOutagePreservesPersistedDirectConnectBookmark()
        {
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(), "tarsiege-registry-outage-" + Guid.NewGuid().ToString("N"));
            string bookmarkPath = Path.Combine(temporaryDirectory, "servers.json");
            RegistryBrowserClient client = null;

            Directory.CreateDirectory(temporaryDirectory);
            ServerBookmarkStore.OverridePath = bookmarkPath;
            ServerBookmarkStore.ResetCache();

            try
            {
                ServerBookmarkStore.Remember(DirectAddress, DirectPort, "Known direct server");
                ServerBookmarkStore.RecordResult(DirectAddress, DirectPort, true);

                int refusedPort;
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                try
                {
                    refusedPort = ((IPEndPoint)listener.LocalEndpoint).Port;
                }
                finally
                {
                    listener.Stop();
                }

                string unavailableRegistry = "http://127.0.0.1:" + refusedPort;
                ServerBookmarkStore.RegistryUrl = unavailableRegistry;
                byte[] persistedBeforeFetch = File.ReadAllBytes(bookmarkPath);

                bool completed = false;
                List<DiscoveryServerRow> receivedRows = null;
                string receivedError = null;
                client = new GameObject("RegistryBrowserClient.TestHost")
                    .AddComponent<RegistryBrowserClient>();
                client.FetchServers(
                    unavailableRegistry,
                    TarsiegeProtocol.Version,
                    new string('0', DiscoveryProtocol.ContentHashHexLength),
                    (rows, error) =>
                    {
                        receivedRows = rows;
                        receivedError = error;
                        completed = true;
                    });

                float deadline = Time.realtimeSinceStartup + RegistryBrowserClient.TimeoutSeconds + 2f;
                while (!completed && Time.realtimeSinceStartup < deadline)
                    yield return null;

                Assert.That(completed, Is.True, "registry outage callback did not complete before timeout");
                Assert.That(receivedRows, Is.Empty, "an unavailable registry must not invent server rows");
                Assert.That(receivedError, Is.Not.Null.And.Not.Empty,
                    "an unavailable registry must report an actionable failure");
                CollectionAssert.AreEqual(
                    persistedBeforeFetch,
                    File.ReadAllBytes(bookmarkPath),
                    "querying a failed registry must not rewrite the direct-connect store");

                ServerBookmarkStore.ResetCache();
                ServerBookmarkBook reloaded = ServerBookmarkStore.Current;
                Assert.That(reloaded.registryUrl, Is.EqualTo(unavailableRegistry));
                Assert.That(reloaded.entries, Has.Count.EqualTo(1));

                ServerBookmark direct = reloaded.entries[0];
                Assert.That(direct.Endpoint, Is.EqualTo(DirectAddress + ":" + DirectPort));
                Assert.That(direct.PortValue, Is.EqualTo(DirectPort));
                Assert.That(direct.lastJoinSucceeded, Is.True);
                Assert.That(direct.DisplayLabel, Is.EqualTo("Known direct server"));
            }
            finally
            {
                if (client != null)
                    UnityEngine.Object.DestroyImmediate(client.gameObject);

                ServerBookmarkStore.OverridePath = null;
                ServerBookmarkStore.ResetCache();
                if (Directory.Exists(temporaryDirectory))
                    Directory.Delete(temporaryDirectory, true);
            }
        }
    }
}
