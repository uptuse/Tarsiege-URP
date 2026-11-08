using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Tarsiege.EditorBuild;

namespace Tarsiege.Tests.Runtime
{
    public sealed class PlayerBuilderSafetyTests
    {
        [DllImport("libc", SetLastError = true)]
        static extern int symlink(string target, string linkPath);

        [DllImport("libc", SetLastError = true)]
        static extern int unlink(string path);

        static MethodInfo CleanupMethod => typeof(PlayerBuilder).GetMethod(
            "DeleteExistingLinuxServerOutput",
            BindingFlags.Static | BindingFlags.NonPublic);

        [Test]
        public void ServerOutputCleanup_RefusesFilesystemRoot()
        {
            string root = Path.GetPathRoot(Path.GetFullPath(UnityEngine.Application.dataPath));
            TargetInvocationException error = Assert.Throws<TargetInvocationException>(
                () => CleanupMethod.Invoke(null, new object[] { root }));
            Assert.That(error.InnerException, Is.TypeOf<InvalidOperationException>());
        }

        [Test]
        public void ServerOutputCleanup_RefusesExistingDirectoryWithoutDeletingIt()
        {
            string parent = Path.Combine(Path.GetTempPath(),
                "tarsiege-playerbuilder-safety-" + Guid.NewGuid().ToString("N"));
            string target = Path.Combine(parent, "LetGravityWaitServer");
            Directory.CreateDirectory(target);
            string sentinel = Path.Combine(target, "must-survive.txt");
            File.WriteAllText(sentinel, "sentinel");

            try
            {
                TargetInvocationException error = Assert.Throws<TargetInvocationException>(
                    () => CleanupMethod.Invoke(null, new object[] { target }));
                Assert.That(error.InnerException, Is.TypeOf<InvalidOperationException>());
                Assert.That(File.Exists(sentinel), Is.True);
            }
            finally
            {
                Directory.Delete(parent, true);
            }
        }

        [Test]
        public void ServerOutputCleanup_RefusesSymlinkedAncestorWithoutDeletingSentinel()
        {
            if (UnityEngine.Application.platform == UnityEngine.RuntimePlatform.WindowsEditor)
                Assert.Ignore("Unix symlink regression uses libc.");

            string sandbox = Path.Combine(Path.GetTempPath(),
                "tarsiege-playerbuilder-symlink-" + Guid.NewGuid().ToString("N"));
            string realParent = Path.Combine(sandbox, "real-output");
            string linkedParent = Path.Combine(sandbox, "linked-output");
            Directory.CreateDirectory(realParent);
            string sentinel = Path.Combine(realParent, "must-survive.txt");
            File.WriteAllText(sentinel, "sentinel");
            if (symlink(realParent, linkedParent) != 0)
            {
                Directory.Delete(sandbox, true);
                Assert.Ignore("Host did not permit symlink creation.");
            }

            try
            {
                string target = Path.Combine(linkedParent, "LetGravityWaitServer");
                TargetInvocationException error = Assert.Throws<TargetInvocationException>(
                    () => CleanupMethod.Invoke(null, new object[] { target }));
                Assert.That(error.InnerException, Is.TypeOf<InvalidOperationException>());
                Assert.That(File.Exists(sentinel), Is.True);
            }
            finally
            {
                unlink(linkedParent);
                Directory.Delete(sandbox, true);
            }
        }
    }
}
