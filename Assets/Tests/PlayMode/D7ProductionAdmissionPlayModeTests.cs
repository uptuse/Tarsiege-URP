using System.Collections;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using Tarsiege.Networking;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests.Networking
{
    public sealed class D7ProductionAdmissionPlayModeTests
    {
        [UnityTest]
        public IEnumerator ApprovedConnectionRemainsPlayerlessUntilAuthoritativeAdmission()
        {
            GameObject sessionRoot = null;
            GameObject playerPrefab = null;
            NetworkManager manager = null;
            try
            {
                playerPrefab = new GameObject("D7PlayerPrefab");
                playerPrefab.AddComponent<NetworkObject>();

                sessionRoot = new GameObject("D7NetworkSession");
                manager = sessionRoot.AddComponent<NetworkManager>();
                UnityTransport transport = sessionRoot.AddComponent<UnityTransport>();
                manager.NetworkConfig = new NetworkConfig
                {
                    NetworkTransport = transport,
                    EnableSceneManagement = false,
                    PlayerPrefab = playerPrefab
                };
                NetworkSessionController session =
                    sessionRoot.AddComponent<NetworkSessionController>();
                session.ConfigureDirectConnection("127.0.0.1", FreeLoopbackPort());

                Assert.That(session.StartHost(), Is.True);
                int frames = 0;
                while (frames++ < 120 &&
                       session.State != NetworkSessionController.SessionState.Connected)
                    yield return null;

                Assert.That(session.State,
                    Is.EqualTo(NetworkSessionController.SessionState.Connected));
                Assert.That(manager.LocalClient, Is.Not.Null);
                Assert.That(manager.LocalClient.PlayerObject, Is.Null,
                    "connection approval must not auto-spawn before D7's three facts");
            }
            finally
            {
                if (manager != null &&
                    (manager.IsListening || manager.ShutdownInProgress))
                    manager.Shutdown(true);
                if (sessionRoot != null)
                    Object.DestroyImmediate(sessionRoot);
                if (playerPrefab != null)
                    Object.DestroyImmediate(playerPrefab);
            }
        }

        static ushort FreeLoopbackPort()
        {
            using (var socket = new UdpClient(
                       new IPEndPoint(IPAddress.Loopback, 0)))
                return checked((ushort)
                    ((IPEndPoint)socket.Client.LocalEndPoint).Port);
        }
    }
}
