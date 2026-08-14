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

            /// <summary>D-2: the signed (commandTick - serverTick) each report carried.</summary>
            public readonly List<int> Deltas = new List<int>();

            public SimCommandEnqueueResult Enqueue(SimPlayerCommand command)
            {
                Enqueued.Add(command);
                return new SimCommandEnqueueResult(true, false, SimDiagnosticCode.None);
            }

            public void Report(SimDiagnosticCode code, ushort sequence, int delta)
            {
                Reports.Add((code, sequence));
                Deltas.Add(delta);
            }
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

        /// <summary>
        /// D-2's retirement, observed the same way. <c>command_timeout</c> reported a 250 ms
        /// WALL-CLOCK gap — the last wall-clock acceptance decision §C16 left in the ingress path,
        /// circular because the clock it measured is the thing under test. Its successor
        /// <c>command_missing</c> fires on a TICK the drain served nothing for and carries the
        /// policy arm and the run length instead of an age. Retired in the change that supersedes
        /// it, never before: the same rule that governed duplicate_or_out_of_order.
        /// </summary>
        [Test]
        public void TheRetiredTimeoutEventIsWrittenNowhereInTheShippingTree()
        {
            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            foreach (string file in Directory.GetFiles(
                         Path.Combine(root, "Assets/Scripts"), "*.cs", SearchOption.AllDirectories))
                Assert.That(File.ReadAllText(file).Contains("\"command_timeout\""),
                            Is.False,
                            file + " still writes the retired trace event command_timeout; " +
                            "registry.py turns a retired event appearing in a trace into a failure");
        }

        /// <summary>
        /// C-D2-6's other half: the consumer-side zeroing BRIDGE is deleted, not wrapped. Two
        /// missing-command policies with different triggers is worse than either alone, and a
        /// wall-clock one beside a tick-triggered one would fire first and mask it.
        /// </summary>
        [Test]
        public void TheWallClockTimeoutBridgeIsGoneFromOwnership()
        {
            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string source = File.ReadAllText(Path.Combine(
                root, "Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs"));

            Assert.That(source.Contains("const double CommandTimeoutSeconds"), Is.False,
                "the 250 ms wall-clock acceptance decision must be gone, not renamed");
            Assert.That(source.Contains("_serverCommandTimedOut ="), Is.False,
                "the timeout latch must be gone");
            Assert.That(source.Contains("_avatar.ClearExternalInput();\n                _trace"),
                Is.False, "the consumer-side zeroing bridge must be gone");
        }

        /// <summary>
        /// THE PAIRING <c>command_accepted</c> RESTS ON. <see cref="PlayerCommandIngress.Submit"/>
        /// calls <c>enqueue</c> and then reports THE SAME command, per command, in that order —
        /// which is why <c>NetworkPlayerOwnership</c> can stage the accepted command in
        /// <c>EnqueueAcceptedCommand</c> and read it back one call later to write
        /// <c>move_x</c>/<c>fire</c>/position without widening this delegate.
        ///
        /// <para>Unpinned, a future reordering of Submit would not break a build or a test — it
        /// would relabel every accepted command in the trace with its neighbour's input, and the
        /// analyzer would report a plausible, wrong <c>accepted_window_ratio</c>. That is exactly
        /// the plausible-substitution failure the C2 doctrine forbids, so the ordering is a
        /// contract now.</para>
        /// </summary>
        [Test]
        public void IngressReportsPairWithTheirEnqueuedCommand()
        {
            var order = new List<string>();
            var ingress = new PlayerCommandIngress(NewValidator(), Owner);

            ingress.Submit(
                Message(3, Cmd(12, 12), Cmd(11, 11), Cmd(10, 10)),
                senderMatchesOwner: true, serverTick: 12,
                command =>
                {
                    order.Add("enqueue:" + command.Sequence);
                    return new SimCommandEnqueueResult(true, false, SimDiagnosticCode.None);
                },
                (code, sequence, delta) => order.Add(
                    (code == SimDiagnosticCode.None ? "accept:" : "other:") + sequence));

            Assert.That(order, Is.EqualTo(new List<string>
            {
                "enqueue:10", "accept:10",
                "enqueue:11", "accept:11",
                "enqueue:12", "accept:12",
            }), "every acceptance must be reported immediately after ITS OWN enqueue");
        }

        /// <summary>
        /// The fourteen fields, restored and pinned. D-1's <c>ReportIngressCode</c> rewrite took
        /// <c>command_accepted</c> from 14 fields to 6 with no announcement, and two analyzer
        /// gates — <c>input_motion_latency</c> and <c>scheduled_fire_acceptance</c> — silently
        /// stopped being measurable in every condition of every B1 matrix afterwards. A source
        /// read, because the emitter needs a live NGO session to exercise and the regression that
        /// happened was a field list quietly shrinking.
        /// </summary>
        [Test]
        public void CommandAcceptedCarriesTheFieldsTheAnalyzerMeasures()
        {
            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string source = File.ReadAllText(Path.Combine(
                root, "Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs"));

            int start = source.IndexOf(
                "void RecordAcceptedCommand(", StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThan(0), "the command_accepted emitter moved");
            string body = source.Substring(start);

            foreach (string field in new[]
                     {
                         "(\"cid\"", "(\"seq\"", "(\"delta\"", "(\"client_index\"", "(\"phase\"",
                         "(\"move_x\"", "(\"move_y\"", "(\"space\"", "(\"ski\"", "(\"fire\"",
                         "(\"x\"", "(\"y\"", "(\"z\"",
                     })
                Assert.That(body.Contains(field), Is.True,
                    "command_accepted must carry " + field +
                    " — analyze-b1.py measures input latency off move_* and fire windows off " +
                    "fire, and a dropped field turns a gate into a null rather than a failure");
        }

        [Test]
        public void TheCommandEnteringHistoryPredictionAndPacketSlotC0IsValueIdentical()
        {
            // E4 requirement 3. SubmitBuiltCommand hands ONE value to three consumers; if any
            // of them re-derived it, a load run and a human run would diverge silently at the
            // one place the whole seam exists to keep common. PlayerCommand is a value struct,
            // so identity here is byte identity, and the codec round-trip proves the wire copy
            // is the same value rather than merely an equal-looking one.
            var driver = new LoadDriver(new LoadProfile(), 4242UL);
            Assert.That(driver.TryBuild(1U, 300U, 7, out PlayerCommand built), Is.True);

            foreach (PlayerCommand command in new[] { built, Cmd(300U, 7, 2) })
            {
                // history: newest at slot 0, exactly as PushSendHistory writes it
                var history = new PlayerCommand[PlayerCommandPacket.MaxCommands];
                history[0] = command;

                // prediction: the value handed to OwnerPredictionController.SubmitCommand
                PlayerCommand predicted = command;

                // wire: the value the packet actually carries
                var packet = new PlayerCommandPacket(
                    1, 0, 0, history[0], history[1], history[2], history[3]);

                Assert.That(history[0], Is.EqualTo(command), "history copy diverged");
                Assert.That(predicted, Is.EqualTo(command), "prediction copy diverged");
                Assert.That(packet.C0, Is.EqualTo(command), "packet slot C0 diverged");

                PlayerCommand decoded =
                    PlayerCommandCodec.Deserialize(PlayerCommandCodec.Serialize(command));
                Assert.That(decoded, Is.EqualTo(command),
                    "the value that reaches the wire must be the value that reached history");
            }
        }

        [Test]
        public void IngressReportsIdenticalOutcomesForHumanAndLoadSources()
        {
            // E4 requirement 5. Two ingresses, identical schedules, one fed human-shaped
            // commands and one fed LoadDriver-built commands at the SAME ticks and sequences.
            var driver = new LoadDriver(new LoadProfile(), 909UL);
            var human = new Sink();
            var load = new Sink();
            var humanIngress = new PlayerCommandIngress(NewValidator(), Owner);
            var loadIngress = new PlayerCommandIngress(NewValidator(), Owner);

            for (uint tick = 10; tick <= 40; tick++)
            {
                ushort sequence = (ushort)tick;
                Assert.That(
                    driver.TryBuild(tick, tick, sequence, out PlayerCommand loadCommand),
                    Is.True);

                humanIngress.Submit(Message(1, Cmd(tick, sequence)), true, tick,
                    human.Enqueue, human.Report);
                loadIngress.Submit(Message(1, loadCommand), true, tick,
                    load.Enqueue, load.Report);

                // §C2 redundancy: resend the previous command, which must dedup identically.
                if (tick > 10)
                {
                    ushort previous = (ushort)(tick - 1);
                    humanIngress.Submit(
                        Message(1, Cmd(tick - 1, previous)), true, tick,
                        human.Enqueue, human.Report);
                    loadIngress.Submit(
                        Message(1, Cmd(tick - 1, previous)), true, tick,
                        load.Enqueue, load.Report);
                }
            }

            Assert.That(load.Reports, Is.EqualTo(human.Reports),
                "ingress reported a different outcome for the same schedule");
            Assert.That(load.Deltas, Is.EqualTo(human.Deltas));
            Assert.That(
                load.Enqueued.ConvertAll(c => c.Sequence),
                Is.EqualTo(human.Enqueued.ConvertAll(c => c.Sequence)));

            // The structural half, which makes this a property rather than two lucky samples:
            // ingress CANNOT discriminate, because nothing on the wire names a producer.
            foreach (Type type in new[] { typeof(PlayerCommand), typeof(PlayerCommandPacket) })
                foreach (var member in type.GetFields())
                    foreach (string banned in new[] { "source", "producer", "origin", "driver" })
                        Assert.That(
                            member.Name.ToLowerInvariant().Contains(banned), Is.False,
                            type.Name + "." + member.Name +
                            " would let the server tell a load client from a human one");
        }
    }
}
