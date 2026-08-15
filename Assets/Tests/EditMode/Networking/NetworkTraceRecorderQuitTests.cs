using System;
using System.IO;
using NUnit.Framework;
using Tarsiege.Networking;
using UnityEngine;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// Pins the rule that an evidence run whose session has ended quits itself.
    /// <para>
    /// A client refused at content approval records its rejection, tears down its session,
    /// and used to sit in an idle process forever: <c>End("session_shutdown")</c> latches
    /// <c>_ended</c>, and <c>Update()</c> returns on <c>if (_ended) return;</c> ABOVE the
    /// <c>AutoQuitSeconds</c> branch, so the auto-quit timer can never fire afterwards. The
    /// D-9 matrix requires a refused client to exit zero; run 31883724866 spent its whole
    /// AB budget waiting for one that could not.
    /// </para>
    /// </summary>
    public sealed class NetworkTraceRecorderQuitTests
    {
        static string RecorderSource() => File.ReadAllText(Path.Combine(
            Path.GetDirectoryName(Application.dataPath),
            "Assets/Scripts/Networking/Bootstrap/NetworkTraceRecorder.cs"));

        [Test]
        public void OnlyAnEvidenceRunQuitsWhenItsSessionEnds()
        {
            Assert.That(
                NetworkTraceRecorder.ShouldQuitAfterSessionShutdown(20), Is.True,
                "an -autoQuitSeconds run has nothing left to do once its session is over");
            Assert.That(
                NetworkTraceRecorder.ShouldQuitAfterSessionShutdown(1), Is.True);
            Assert.That(
                NetworkTraceRecorder.ShouldQuitAfterSessionShutdown(0), Is.False,
                "an interactive session must never be quit out from under a player");
            Assert.That(
                NetworkTraceRecorder.ShouldQuitAfterSessionShutdown(-1), Is.False);
        }

        [Test]
        public void TheSessionShutdownPathQuitsInsteadOfIdling()
        {
            string source = RecorderSource();
            int shutdown = source.IndexOf("End(\"session_shutdown\")", StringComparison.Ordinal);
            Assert.That(shutdown, Is.GreaterThan(-1),
                "the refused-session path must still record session_shutdown");

            int quit = source.IndexOf(
                "ShouldQuitAfterSessionShutdown", shutdown, StringComparison.Ordinal);
            Assert.That(quit, Is.GreaterThan(-1),
                "a session that has ended must decide whether to quit, or an evidence run idles");

            int guardedQuit = source.IndexOf("Application.Quit(0)", quit, StringComparison.Ordinal);
            Assert.That(guardedQuit, Is.GreaterThan(-1),
                "a refused client must exit zero — the matrix requires first_status == 0");
        }

        [Test]
        public void TheEndedLatchStillPrecedesAutoQuitSoTheShutdownPathStaysNecessary()
        {
            // This is why the fix lives in the shutdown path rather than in the timer: if the
            // latch ever moves below the AutoQuitSeconds branch, the timer could fire after a
            // session ends and this rule would deserve rewriting rather than silently doubling.
            string source = RecorderSource();
            int update = source.IndexOf("void Update()", StringComparison.Ordinal);
            Assert.That(update, Is.GreaterThan(-1));

            int latch = source.IndexOf("if (_ended) return;", update, StringComparison.Ordinal);
            int autoQuit = source.IndexOf(
                "_config.AutoQuitSeconds <= 0", update, StringComparison.Ordinal);
            Assert.That(latch, Is.GreaterThan(-1), "Update still latches on _ended");
            Assert.That(autoQuit, Is.GreaterThan(-1), "Update still owns the auto-quit timer");
            Assert.That(latch, Is.LessThan(autoQuit),
                "the _ended latch precedes auto-quit, so an ended session cannot self-quit " +
                "from the timer and the shutdown path must do it");
        }
    }
}
