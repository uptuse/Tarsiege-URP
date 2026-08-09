using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// D-3b row 4b — the two claims of the activation unit that are decidable WITHOUT a spawned
    /// <c>NetworkBehaviour</c>: the ingress's tick-base latch guard, and OQ-B3's two-writers
    /// suppression expressed as a pure total predicate.
    ///
    /// <para>Both follow the landed pattern this assembly already uses for exactly this reason
    /// (<c>PlayerCommandIngress</c>: <i>"the point of this type is the test, not the
    /// abstraction"</i>; <c>SandboxSimulationSessionInstaller.AuthorityForRole</c>: a mapping
    /// stated as a pure function so it can be asserted TOTALLY instead of inferred from a branch
    /// inside a spawn handler).</para>
    /// </summary>
    public sealed class D3bActivationWiringTests
    {
        static readonly EntityId Owner = new EntityId(42);

        static PlayerCommandValidator NewValidator() =>
            new PlayerCommandValidator(
                60, CommandAcceptanceWindow.Default, CommandAcceptanceLimits.Default);

        static PlayerCommand Cmd(uint tick, ushort sequence) =>
            new PlayerCommand(tick, sequence, 0, 0, 0, 0, CommandButton.None, 0);

        static PlayerCommandPacketMessage Message(byte count, params PlayerCommand[] commands)
        {
            var slots = new PlayerCommand[PlayerCommandPacket.MaxCommands];
            for (int i = 0; i < commands.Length && i < slots.Length; i++) slots[i] = commands[i];
            return new PlayerCommandPacketMessage
            {
                Packet = new PlayerCommandPacket(
                    count, 0, 0, slots[0], slots[1], slots[2], slots[3]),
                DecodeCode = SimDiagnosticCode.None
            };
        }

        sealed class Sink
        {
            public readonly List<SimPlayerCommand> Enqueued = new List<SimPlayerCommand>();

            public SimCommandEnqueueResult Enqueue(SimPlayerCommand command)
            {
                Enqueued.Add(command);
                return new SimCommandEnqueueResult(true, false, SimDiagnosticCode.None);
            }

            public void Report(SimDiagnosticCode code, ushort sequence, int delta) { }
        }

        // ------------------------------------------------------- the _tickBase latch guard

        [Test]
        public void AnUnboundTickSourceDoesNotLatchTheRebase()
        {
            // D-3b row 4b, OQ-B12bis §12(5) — a LATENT PRODUCTION BUG the (D′) premise recon
            // found. NetworkPlayerOwnership.ServerSimTick() answers 0 when no session is bound,
            // 0 is also a legal tick, and the rebase is REBASE-ONCE with nothing that re-rebases
            // on drift. So a packet arriving in the window before the host binds latched
            // `_tickBase = 0 - commandTick` and every acceptance decision for the rest of the
            // session was measured against a base taken from nothing — silently, permanently,
            // and in exactly the shape of the D-2 defect whose diagnosis cost a session.
            //
            // The same discipline the confirmation frontier already states: 0 is UNUSABLE, not
            // tick zero.
            var sink = new Sink();
            var ingress = new PlayerCommandIngress(NewValidator(), Owner);

            ingress.Submit(
                Message(1, Cmd(9000, 1)), senderMatchesOwner: true, serverTick: 0,
                sink.Enqueue, sink.Report, tickSourceBound: false);

            Assert.That(ingress.HasTickBase, Is.False,
                "a packet observed against an unbound tick source must establish NO base — " +
                "latching here is the bug, and it is unrecoverable because the rebase happens " +
                "once");

            // The host binds. The FIRST packet after that is the one whose serverTick means
            // something, and it is the one that establishes the base.
            ingress.Submit(
                Message(1, Cmd(9010, 2)), senderMatchesOwner: true, serverTick: 400,
                sink.Enqueue, sink.Report, tickSourceBound: true);

            Assert.That(ingress.HasTickBase, Is.True);
            Assert.That(ingress.TickBase, Is.EqualTo(unchecked(400u - 9010u)),
                "the base is (serverTick - commandTick) of the first packet observed against a " +
                "BOUND source, and of no other");
        }

        [Test]
        public void ABoundTickSourceStillLatchesOnTheFirstPacket()
        {
            // The guard must not become a refusal. Every landed caller passes a real tick, and
            // the ordinary path is unchanged — a guard that also stopped the normal case would
            // be a worse bug than the one it fixes.
            var sink = new Sink();
            var ingress = new PlayerCommandIngress(NewValidator(), Owner);

            Assert.That(ingress.HasTickBase, Is.False);

            ingress.Submit(
                Message(1, Cmd(100, 1)), senderMatchesOwner: true, serverTick: 700,
                sink.Enqueue, sink.Report);

            Assert.That(ingress.HasTickBase, Is.True,
                "the default is `bound`, because every other caller supplies a real tick and " +
                "the one production call site passes the answer explicitly");
            Assert.That(ingress.TickBase, Is.EqualTo(600u));
            Assert.That(sink.Enqueued.Count, Is.EqualTo(1),
                "and the command itself is still admitted — the guard touches the rebase and " +
                "nothing else");
        }

        [Test]
        public void ARefusedLatchDoesNotBlockTheRestOfTheIngressPath()
        {
            // Refusing the LATCH is not refusing the PACKET. With no bound host the enqueue
            // answers `simulation_host_unavailable` anyway, so nothing is lost that was not
            // already lost; what must not happen is the ingress developing a second, silent
            // rejection path of its own.
            var sink = new Sink();
            var ingress = new PlayerCommandIngress(NewValidator(), Owner);

            int enqueued = ingress.Submit(
                Message(1, Cmd(0, 1)), senderMatchesOwner: true, serverTick: 0,
                sink.Enqueue, sink.Report, tickSourceBound: false);

            Assert.That(ingress.HasTickBase, Is.False);
            Assert.That(ingress.Arrivals, Is.EqualTo(1L),
                "the arrival is still counted, or the budget instrument goes blind exactly " +
                "while the authority is unbound — which is the state it exists to make visible");
            Assert.That(enqueued, Is.EqualTo(1),
                "and the command still reaches the enqueue delegate; the ingress does not " +
                "acquire a new refusal");
        }

        // ------------------------------------------------------- OQ-B3, the two-writers rule

        [Test]
        public void OnlyThePredictingOwnerSuppressesItsTransformSync()
        {
            // OQ-B3: "owner-side runtime suppression, remotes untouched, deletion deferred to
            // D-6". Asserted TOTALLY over the predicate's whole truth table rather than through
            // the one path a spawn fixture would exercise, because the failure that matters is
            // the case nobody wrote a scenario for — a remote proxy, or a host, losing the
            // interpolator and freezing.
            var suppressed = new List<string>();
            for (int bits = 0; bits < 16; bits++)
            {
                bool isOwner = (bits & 1) != 0;
                bool isClient = (bits & 2) != 0;
                bool isServer = (bits & 4) != 0;
                bool bound = (bits & 8) != 0;

                if (PredictedOwnerTransformPolicy.Suppresses(
                        isOwner, isClient, isServer, bound))
                    suppressed.Add(
                        $"owner={isOwner} client={isClient} server={isServer} bound={bound}");
            }

            Assert.That(suppressed,
                Is.EqualTo(new[] { "owner=True client=True server=False bound=True" }),
                "EXACTLY ONE of the sixteen combinations suppresses: the owner, on a pure " +
                "client, with a prediction path actually bound. A host is excluded by §C11; a " +
                "remote proxy keeps the interpolator because nothing else can move it, and its " +
                "replacement (RemoteSnapshotBuffer, §C15.3) is D-6's. Found:\n  " +
                string.Join("\n  ", suppressed.ToArray()));
        }

        [Test]
        public void AnUnboundPredictionPathNeverSuppresses()
        {
            // FAIL CLOSED, stated as its own claim because it is the one that keeps a
            // misconfigured client from being frozen rather than merely laggy: if the session
            // composed no prediction path, the owner does not predict, so the interpolator is
            // the ONLY writer and must stay.
            Assert.That(
                PredictedOwnerTransformPolicy.Suppresses(
                    isOwner: true, isClient: true, isServer: false, predictionPathBound: false),
                Is.False);
        }
    }
}
