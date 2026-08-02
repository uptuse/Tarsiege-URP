using System.Reflection;
using NUnit.Framework;
using Tarsiege.Networking;

namespace Tarsiege.Tests.Networking
{
    public sealed class NetworkSessionRetryPolicyTests
    {
        static MethodInfo RetryPolicy =>
            typeof(NetworkSessionController).GetMethod(
                "IsInitialCommandLineRetryEligible",
                BindingFlags.NonPublic | BindingFlags.Static);

        static bool Eligible(
            LaunchRole role,
            bool hasEverConnected,
            bool explicitShutdown,
            int retryCount,
            string reason)
        {
            Assert.That(RetryPolicy, Is.Not.Null);
            return (bool)RetryPolicy.Invoke(
                null,
                new object[] { role, hasEverConnected, explicitShutdown, retryCount, reason });
        }

        [Test]
        public void InitialCommandLineTransportFailure_IsEligibleWithinBound()
        {
            const string reason =
                "[Disconnect Event][MaxConnectionAttempts] Connection closed.";

            Assert.That(
                Eligible(LaunchRole.Client, false, false, 0, reason),
                Is.True);
            Assert.That(
                Eligible(LaunchRole.Client, false, false, 1, reason),
                Is.True);
            Assert.That(
                Eligible(LaunchRole.Client, false, false, 2, reason),
                Is.False);
        }

        [Test]
        public void RetryPolicy_RejectsNonInitialOrUserDrivenDisconnects()
        {
            const string retryable =
                "[Disconnect Event][MaxConnectionAttempts] Connection closed.";

            Assert.That(
                Eligible(LaunchRole.None, false, false, 0, retryable),
                Is.False,
                "UI-started clients must not surprise-reconnect.");
            Assert.That(
                Eligible(LaunchRole.Client, true, false, 0, retryable),
                Is.False,
                "A later disconnect after a successful session is not an initial failure.");
            Assert.That(
                Eligible(LaunchRole.Client, false, true, 0, retryable),
                Is.False,
                "Explicit shutdown must always win.");
            Assert.That(
                Eligible(LaunchRole.Client, false, false, 0, "ClosedByRemote"),
                Is.False,
                "Only transport connection exhaustion is eligible.");
        }
    }
}
