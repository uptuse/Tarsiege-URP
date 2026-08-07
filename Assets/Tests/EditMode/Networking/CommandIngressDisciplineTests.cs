using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// D-1 — §C16 ingress discipline: "callbacks only validate, parse, and enqueue. No
    /// exceptions."
    ///
    /// <para>An EditMode test cannot spawn a <c>NetworkBehaviour</c> to observe what the real
    /// callback touches, so the discipline is proven in two halves that only hold TOGETHER:
    /// the behavioural half here, on <see cref="PlayerCommandIngress"/>, and the SOURCE-SHAPE
    /// half below, which asserts the callback delegates rather than doing the work itself. That
    /// second half is the same cheap guardrail D-0 shipped for its refusal sites, and it is
    /// deliberately a source read rather than a Roslyn rule.</para>
    /// </summary>
    public sealed class CommandIngressDisciplineTests
    {
        static readonly EntityId Owner = new EntityId(42);

        static PlayerCommandValidator NewValidator() =>
            new PlayerCommandValidator(
                60, CommandAcceptanceWindow.Default, CommandAcceptanceLimits.Default);

        static PlayerCommandPacketMessage Message(byte count, params PlayerCommand[] commands)
        {
            var slots = new PlayerCommand[PlayerCommandPacket.MaxCommands];
            for (int i = 0; i < commands.Length && i < slots.Length; i++) slots[i] = commands[i];
            return new PlayerCommandPacketMessage
            {
                Packet = new PlayerCommandPacket(count, 0, 0, slots[0], slots[1], slots[2], slots[3]),
                DecodeCode = SimDiagnosticCode.None
            };
        }

        static PlayerCommand Cmd(uint tick, ushort sequence, byte slot = 0) =>
            new PlayerCommand(tick, sequence, 0, 0, 0, 0, CommandButton.None, slot);

        sealed class Sink
        {
            public readonly List<SimPlayerCommand> Enqueued = new List<SimPlayerCommand>();
            public readonly List<(SimDiagnosticCode Code, ushort Sequence)> Reports =
                new List<(SimDiagnosticCode, ushort)>();

            public SimCommandEnqueueResult Enqueue(SimPlayerCommand command)
            {
                Enqueued.Add(command);
                return new SimCommandEnqueueResult(true, false, SimDiagnosticCode.None);
            }

            public void Report(SimDiagnosticCode code, ushort sequence) => Reports.Add((code, sequence));
        }

        [Test]
        public void ASenderMismatchIsRefusedBeforeAnythingIsParsedOrCharged()
        {
            // A packet from the wrong client is not this client's traffic and must not touch
            // this client's budget — otherwise a third party throttles a victim by spoofing
            // volume.
            var sink = new Sink();
            var ingress = new PlayerCommandIngress(NewValidator(), Owner);

            int enqueued = ingress.Submit(
                Message(1, Cmd(10, 10)), senderMatchesOwner: false, serverTick: 10,
                sink.Enqueue, sink.Report);

            Assert.That(enqueued, Is.Zero);
            Assert.That(sink.Enqueued, Is.Empty);
            Assert.That(sink.Reports.Count, Is.EqualTo(1));
            Assert.That(sink.Reports[0].Code, Is.EqualTo(SimDiagnosticCode.CommandSenderMismatch));
            Assert.That(ingress.HasTickBase, Is.False,
                "a refused sender must not establish this client's tick base either");
        }

        [Test]
        public void CommandsAreEnqueuedOldestFirst()
        {
            // The packet is newest-first on the wire; the queue must come out in tick order.
            // Enqueueing newest-first would put a recovery burst into the simulation in reverse
            // and every idempotence property would still hold — the kind of bug that survives a
            // test suite and shows up as jitter.
            var sink = new Sink();
            var ingress = new PlayerCommandIngress(NewValidator(), Owner);

            ingress.Submit(
                Message(3, Cmd(12, 12), Cmd(11, 11), Cmd(10, 10)),
                senderMatchesOwner: true, serverTick: 12, sink.Enqueue, sink.Report);

            Assert.That(sink.Enqueued.Count, Is.EqualTo(3));
            Assert.That(sink.Enqueued[0].Sequence, Is.EqualTo((ushort)10));
            Assert.That(sink.Enqueued[1].Sequence, Is.EqualTo((ushort)11));
            Assert.That(sink.Enqueued[2].Sequence, Is.EqualTo((ushort)12));
        }

        [Test]
        public void RedundantCopiesOfAlreadyAcceptedCommandsAreReportedAsDuplicatesAndNotEnqueued()
        {
            var sink = new Sink();
            var ingress = new PlayerCommandIngress(NewValidator(), Owner);

            ingress.Submit(Message(1, Cmd(10, 10)), true, 10, sink.Enqueue, sink.Report);
            sink.Enqueued.Clear();
            sink.Reports.Clear();

            // The next packet carries the new command plus the previous one, per §C2.
            ingress.Submit(Message(2, Cmd(11, 11), Cmd(10, 10)), true, 11, sink.Enqueue, sink.Report);

            Assert.That(sink.Enqueued.Count, Is.EqualTo(1), "only the NEW command is enqueued");
            Assert.That(sink.Enqueued[0].Sequence, Is.EqualTo((ushort)11));

            bool sawDuplicate = false;
            foreach (var report in sink.Reports)
                if (report.Code == SimDiagnosticCode.CommandDuplicate && report.Sequence == 10)
                    sawDuplicate = true;
            Assert.That(sawDuplicate, Is.True,
                "a duplicate is REPORTED, not silently swallowed: under §C2 redundancy its rate " +
                "is the health signal for how much of the redundancy is doing work");
        }

        [Test]
        public void TheTickBaseIsEstablishedOnceFromTheNewestCommandAndNeverSlews()
        {
            // The D-1 tick bridge, asserted as the interim shape it is: rebase once, never
            // slew. D-2's ClientTickEstimator replaces this.
            var sink = new Sink();
            var ingress = new PlayerCommandIngress(NewValidator(), Owner);

            ingress.Submit(Message(2, Cmd(100, 100), Cmd(99, 99)), true, 5000, sink.Enqueue, sink.Report);

            Assert.That(ingress.HasTickBase, Is.True);
            Assert.That(ingress.TickBase, Is.EqualTo(5000u - 100u));
            Assert.That(sink.Enqueued[1].Tick, Is.EqualTo(5000u),
                "the newest command lands on the server tick that established the base");
            Assert.That(sink.Enqueued[0].Tick, Is.EqualTo(4999u));

            uint before = ingress.TickBase;
            ingress.Submit(Message(1, Cmd(101, 101)), true, 5010, sink.Enqueue, sink.Report);
            Assert.That(ingress.TickBase, Is.EqualTo(before), "the base is established ONCE");
        }

        [Test]
        public void IngressBookkeepingIsStagedAndOnlyCommittedOnDemand()
        {
            // The §C16 residue: six fields the callback used to write straight onto the
            // MonoBehaviour. Staged here, committed at the tick boundary.
            var sink = new Sink();
            var ingress = new PlayerCommandIngress(NewValidator(), Owner);

            Assert.That(ingress.TryCommit(out _, out _, out _), Is.False,
                "nothing to commit before a packet arrives");

            ingress.Submit(Message(1, Cmd(10, 77)), true, 10, sink.Enqueue, sink.Report);

            Assert.That(ingress.HasPendingScenario, Is.True);
            Assert.That(ingress.TryCommit(out _, out _, out ushort newest), Is.True);
            Assert.That(newest, Is.EqualTo((ushort)77));
            Assert.That(ingress.TryCommit(out _, out _, out _), Is.False,
                "a commit consumes the staged state; committing twice would double-count");
        }

        [Test]
        public void ADecodeFailureIsReportedWithItsCodeAndNothingIsEnqueued()
        {
            var sink = new Sink();
            var ingress = new PlayerCommandIngress(NewValidator(), Owner);
            var message = new PlayerCommandPacketMessage
            {
                Packet = default,
                DecodeCode = SimDiagnosticCode.CommandByteLimit
            };

            Assert.That(ingress.Submit(message, true, 10, sink.Enqueue, sink.Report), Is.Zero);
            Assert.That(sink.Enqueued, Is.Empty);
            Assert.That(sink.Reports[sink.Reports.Count - 1].Code,
                        Is.EqualTo(SimDiagnosticCode.CommandByteLimit));
        }

        /// <summary>
        /// THE SOURCE-SHAPE HALF. It proves the RPC delegates rather than doing the work, which
        /// is what makes the behavioural half above a claim about the real callback. It is a
        /// source read on purpose: a Roslyn rule for one method is a gate nobody maintains, and
        /// D-0 already established this shape.
        /// </summary>
        [Test]
        public void TheTransportCallbackDelegatesAndDoesNotSimulate()
        {
            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string path = Path.Combine(
                root, "Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs");
            Assert.That(File.Exists(path), Is.True, path);
            string source = File.ReadAllText(path);

            int rpc = source.IndexOf(
                "void SubmitInputRpc(PlayerCommandPacketMessage message", StringComparison.Ordinal);
            Assert.That(rpc, Is.GreaterThan(0), "SubmitInputRpc no longer has the D-1 signature");

            int end = source.IndexOf("\n        void EnsureIngress()", rpc, StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(rpc), "could not bound the callback body");
            string body = source.Substring(rpc, end - rpc);

            Assert.That(body.Contains("_ingress.Submit("), Is.True,
                "the callback must delegate to PlayerCommandIngress.Submit");

            foreach (string forbidden in new[]
                     {
                         "transform.position", "transform.eulerAngles", "SetExternalInput",
                         "_lastServerCommandSequence =", "_hasServerCommand =",
                         "ServerScenarioPhase =", "ServerScenarioClientIndex ="
                     })
                Assert.That(body.Contains(forbidden), Is.False,
                    "§C16: the transport callback must not do '" + forbidden +
                    "' — it validates, parses and enqueues, and everything else is STAGED and " +
                    "committed at the tick boundary");
        }

        /// <summary>
        /// The retirement, observed in the source rather than asserted in prose:
        /// <c>duplicate_or_out_of_order</c> is written nowhere in the shipping tree, which is
        /// the precondition for flipping its registry row to `retired`.
        /// </summary>
        [Test]
        public void TheRetiredCodeIsWrittenNowhereInTheShippingTree()
        {
            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            foreach (string file in Directory.GetFiles(
                         Path.Combine(root, "Assets/Scripts"), "*.cs", SearchOption.AllDirectories))
                Assert.That(File.ReadAllText(file).Contains("\"duplicate_or_out_of_order\""),
                            Is.False,
                            file + " still writes the retired code duplicate_or_out_of_order");
        }
    }
}
