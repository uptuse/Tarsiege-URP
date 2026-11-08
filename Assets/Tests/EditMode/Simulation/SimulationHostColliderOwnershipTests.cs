using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class SimulationHostColliderOwnershipTests
    {
        [Test]
        public void RuntimeAvatarCollidersAreLifecycleOwnedNotSceneAdopted()
        {
            var avatarRoot = new GameObject("RuntimeAvatar");
            var sceneRoot = new GameObject("SceneFurniture");
            avatarRoot.SetActive(false);

            try
            {
                avatarRoot.AddComponent<PlayerAvatar>();
                var avatarChild = new GameObject("Collider");
                avatarChild.transform.SetParent(avatarRoot.transform, false);
                var avatarCollider = avatarChild.AddComponent<BoxCollider>();
                var sceneCollider = sceneRoot.AddComponent<BoxCollider>();

                Assert.That(
                    SimulationHostBootstrap.IsLifecycleOwnedAvatarCollider(avatarCollider),
                    Is.True,
                    "an inactive runtime avatar remains owned by the avatar lifecycle");
                Assert.That(
                    SimulationHostBootstrap.IsLifecycleOwnedAvatarCollider(sceneCollider),
                    Is.False,
                    "ordinary scene furniture remains eligible for scene adoption");
            }
            finally
            {
                Object.DestroyImmediate(avatarRoot);
                Object.DestroyImmediate(sceneRoot);
            }
        }
    }
}
