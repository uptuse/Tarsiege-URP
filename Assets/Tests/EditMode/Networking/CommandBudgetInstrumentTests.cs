using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// D-2 review condition C-D2-1 — THE GRANT/SPEND INSTRUMENT, AND THE DEFECT IT LOCALIZED.
    ///
    /// <para><b>WHAT THIS FIXTURE REPRODUCES, AND WHY THE NUMBERS ARE NOT ROUND.</b> D-1 handed
    /// D-2 786 <c>command_byte_limit</c> rejections against an 8192 B/s ceiling and a 3660 B/s
    /// steady state, with the leading hypothesis that <c>GrantThrough</c> under-grants on bursty
    /// arrival. It does not — it grants exactly <c>elapsed</c> ticks and then advances its
    /// marker, so burstiness moves WHEN grants happen and never HOW MANY. Re-deriving the number
    /// from <c>Artifacts/d-1-b1-switch/runs/clean-20-01</c> found the real cause:</para>
    /// <list type="bullet">
    /// <item>the server's simulation host latched fatal at t ≈ 48.7126 s and the authoritative
    /// tick STOPPED;</item>
    /// <item>grants are metered by that tick, spends by packet arrival, so grants went to zero
    /// while spends continued at 60 × 61 B;</item>
    /// <item>the byte bucket holds <c>4096 × 60</c> credits and each packet costs <c>61 × 60</c>,
    /// so exhaustion is predicted at <c>245760 / 219600 = 1.1191 s</c> after the freeze —
    /// <b>49.8318 s predicted, 49.8376 s observed, a residual of 0.35 ticks.</b></item>
    /// </list>
    ///
    /// <para>The tests below are that arithmetic, deterministically. They are what makes the
    /// diagnosis a MECHANISM rather than an inference someone once made from a stack trace in a
    /// log — which was the whole of condition C-D2-1.</para>
    ///
    /// <para><b>THE BUDGET NUMBERS DO NOT MOVE.</b> A ceiling raise without a derivation is
    /// refused, and the derivation says the ceiling was never the constraint.</para>
    /// </summary>
    public sealed class CommandBudgetInstrumentTests
    {
        static readonly EntityId Owner = new EntityId(42);

        static PlayerCommandValidator NewValidator() =>
            new PlayerCommandValidator(
                60, CommandAcceptanceWindow.Default, CommandAcceptanceLimits.Default);

        static PlayerCommandPacketMessage Packet(uint tick, ushort sequence)
        {
            var command = new PlayerCommand(tick, sequence, 0, 0, 0, 0, CommandButton.None, 0);
            var empty = default(PlayerCommand);
            return new PlayerCommandPacketMessage
            {
                Packet = new PlayerCommandPacket(1, 0, 0, command, empty, empty, empty),
                DecodeCode = SimDiagnosticCode.None
            };
        }

        sealed class Sink
        {
            public readonly List<SimDiagnosticCode> Codes = new List<SimDiagnosticCode>();
            public readonly List<int> Deltas = new List<int>();

            public SimCommandEnqueueResult Enqueue(SimPlayerCommand command) =>
                new SimCommandEnqueueResult(true, false, SimDiagnosticCode.None);

            public void Report(SimDiagnosticCode code, ushort sequence, int delta)
            {
                Codes.Add(code);
                Deltas.Add(delta);
            }

            public int Count(SimDiagnosticCode code)
            {
                int n = 0;
                foreach (SimDiagnosticCode c in Codes) if (c == code) n++;
                return n;
            }
        }

        /// <summary>
        /// THE DERIVATION, asserted rather than described. On a HEALTHY authority the byte budget
        /// is never the constraint: grants outpace spends by 8192 / 3660 = 2.24×, so the bucket
        /// returns to capacity on every arrival and 3600 consecutive packets produce not one
        /// rejection.
        /// </summary>
        [Test]
        public void OnAnAdvancingAuthorityTheByteBudgetIsNeverTheConstraint()
        {
            var ingress = new PlayerCommandIngress(NewValidator(), Owner);
            var sink = new Sink();

            for (uint tick = 0; tick < 3600; tick++)
                ingress.Submit(Packet(tick, (ushort)(tick + 1)), true, tick,
                               sink.Enqueue, sink.Report);

            Assert.That(sink.Count(SimDiagnosticCode.CommandByteLimit), Is.Zero,
                "8192 B/s against 61 B x 60 Hz = 3660 B/s cannot trip; the 786 rejections D-1 " +
                "reported were never a budget shortfall");
            Assert.That(ingress.GrantedTicks, Is.EqualTo(3600L));
            Assert.That(ingress.SpentBytes, Is.EqualTo(3600L * PlayerCommandPacketCodec.ByteSize));

            // The bucket is pinned at capacity and stays there: every arrival grants FIRST
            // (clamped at capacity) and charges SECOND, so the steady-state resting level is
            // exactly one packet below capacity, forever. That one packet of separation, held
            // across 3600 arrivals, IS the 2.24x headroom — 8192 granted against 3660 spent.
            ulong costPerPacket = (ulong)PlayerCommandPacketCodec.ByteSize * 60UL;
            Assert.That(ingress.ByteBudgetCredits,
                Is.EqualTo(ingress.ByteBudgetCapacityCredits - costPerPacket),
                "the bucket rests one packet below capacity and never walks down from there");
            Assert.That(ingress.MaxConsecutiveStalledArrivals, Is.Zero);
        }

        /// <summary>
        /// THE DEFECT, REPRODUCED. Freeze the tick source and keep delivering; the bucket empties
        /// in the predicted number of packets and every packet after that is refused. This is the
        /// state the D-1 trace was in for its last 6.5 seconds, and nothing reported it.
        /// </summary>
        [Test]
        public void AFrozenAuthorityStarvesTheBucketInExactlyThePredictedNumberOfPackets()
        {
            var ingress = new PlayerCommandIngress(NewValidator(), Owner);
            var sink = new Sink();

            // Run healthy for a second so the bucket is provably at capacity.
            uint tick = 0;
            for (; tick < 60; tick++)
                ingress.Submit(Packet(tick, (ushort)(tick + 1)), true, tick, sink.Enqueue, sink.Report);
            Assert.That(sink.Count(SimDiagnosticCode.CommandByteLimit), Is.Zero);

            // THE DERIVATION, taken from the bucket's OWN state rather than from a formula
            // retyped beside it. Capacity is 4096 x 60 = 245760 credits and a packet costs
            // 61 x 60 = 3660, so a bucket resting one packet below capacity affords 66 more
            // arrivals with no grants at all — 1.10 s at 60 Hz, which is the interval the
            // re-derivation predicted between the freeze and the first rejection.
            ulong costPerPacket = (ulong)PlayerCommandPacketCodec.ByteSize * 60UL;
            Assert.That(ingress.ByteBudgetCapacityCredits, Is.EqualTo(245760UL));
            Assert.That(costPerPacket, Is.EqualTo(3660UL));
            ulong affordable = ingress.ByteBudgetCredits / costPerPacket;
            Assert.That(affordable, Is.EqualTo(66UL));
            Assert.That((double)affordable / 60d, Is.EqualTo(1.10d).Within(0.02d),
                "the predicted freeze-to-rejection interval, in seconds");

            // THE FREEZE, at the LAST TICK ALREADY GRANTED. Freezing at tick+1 would hand the
            // first frozen arrival one legitimate grant and blur the very boundary this test
            // measures; the authority stopping AT the tick it last reached is also the shape the
            // real incident had.
            uint frozen = tick - 1u;
            long grantsAtFreeze = ingress.GrantedTicks;
            int accepted = 0;
            int firstRejectionAtPacket = -1;

            for (int packet = 0; packet < 200; packet++)
            {
                sink.Codes.Clear();
                ingress.Submit(Packet(frozen, (ushort)(1000 + packet)), true, frozen,
                               sink.Enqueue, sink.Report);
                if (sink.Count(SimDiagnosticCode.CommandByteLimit) > 0)
                {
                    if (firstRejectionAtPacket < 0) firstRejectionAtPacket = packet;
                }
                else accepted++;
            }

            Assert.That(ingress.GrantedTicks, Is.EqualTo(grantsAtFreeze),
                "NOT ONE grant happened after the freeze — this is the defect, stated as a number");
            Assert.That(firstRejectionAtPacket, Is.EqualTo((int)affordable),
                "the bucket must empty after exactly the affordable number of packets");
            Assert.That(accepted, Is.EqualTo((int)affordable),
                "and every packet after that is refused, permanently, with no recovery path");
            Assert.That(ingress.MaxConsecutiveStalledArrivals, Is.GreaterThanOrEqualTo(200),
                "the stalled-arrival run is the discriminator a single sample cannot give: " +
                "'no tick has passed' and 'the authority stopped' differ only in run length");
        }

        /// <summary>
        /// THE SILENCE IS WHAT IS FIXED. The instrument reports the stall long before the bucket
        /// can empty — 30 arrivals is half a second, against the 1.12 s the bucket takes to drain
        /// — so the diagnosis arrives BEFORE the first rejection rather than after 786 of them.
        /// </summary>
        [Test]
        public void TheStallIsVisibleBeforeTheBucketCanPossiblyEmpty()
        {
            var ingress = new PlayerCommandIngress(NewValidator(), Owner);
            var sink = new Sink();

            for (int packet = 0; packet < 30; packet++)
                ingress.Submit(Packet(100, (ushort)(packet + 1)), true, 100,
                               sink.Enqueue, sink.Report);

            Assert.That(sink.Count(SimDiagnosticCode.CommandByteLimit), Is.Zero,
                "nothing has been refused yet");
            Assert.That(ingress.ConsecutiveStalledArrivals, Is.GreaterThanOrEqualTo(29),
                "but the stall is already countable — that is the whole repair");
        }

        /// <summary>
        /// A TICK-SOURCE REGRESSION IS REPAIRED, NOT LATCHED.
        ///
        /// <para>Before D-2, <c>elapsed &lt; 0</c> fell through the <c>elapsed &lt;= 0</c> guard
        /// WITHOUT updating the grant marker, so a source that restarted its counter — a rebind, a
        /// host migration, an unbound host answering 0 — left the grant path dead for the rest of
        /// the session while spends continued. The bucket then emptied in 1.12 s and never
        /// recovered. Re-seeding is the only outcome that is not a permanent lie.</para>
        /// </summary>
        [Test]
        public void ARegressingTickSourceIsReSeededRatherThanPoisoningGrantsForever()
        {
            var ingress = new PlayerCommandIngress(NewValidator(), Owner);
            var sink = new Sink();

            for (uint tick = 1000; tick < 1060; tick++)
                ingress.Submit(Packet(tick, (ushort)(tick - 999)), true, tick, sink.Enqueue, sink.Report);
            long grantsBefore = ingress.GrantedTicks;

            // The authority restarts its counter at 0.
            ingress.Submit(Packet(0, 5000), true, 0u, sink.Enqueue, sink.Report);
            Assert.That(ingress.TickSourceRegressions, Is.EqualTo(1L),
                "a backwards tick source is a fact worth counting, not swallowing");

            // Grants must resume IMMEDIATELY in the new space, not after 1060 ticks of catch-up.
            for (uint tick = 1; tick <= 100; tick++)
                ingress.Submit(Packet(tick, (ushort)(5000 + tick)), true, tick, sink.Enqueue, sink.Report);

            Assert.That(ingress.GrantedTicks, Is.EqualTo(grantsBefore + 100L),
                "the pre-D-2 arm would have granted NOTHING here, because the marker stayed at " +
                "1059 and Distance(tick, 1059) is negative for every tick in the new space");
            Assert.That(sink.Count(SimDiagnosticCode.CommandByteLimit), Is.Zero);
        }

        /// <summary>
        /// The Q7 instrument: every report carries the signed (commandTick − serverTick) the
        /// window test computed. Without it, a refused command cannot say whether the WINDOW was
        /// wrong or the CLOCK was, which is the question <c>FutureTicks = 8</c> has been open on
        /// since it was written.
        /// </summary>
        [Test]
        public void EveryReportCarriesTheSignedWindowDelta()
        {
            var ingress = new PlayerCommandIngress(NewValidator(), Owner);
            var sink = new Sink();

            // Seed the rebase at tick 100 == server 100, so client space and server space align.
            ingress.Submit(Packet(100, 1), true, 100, sink.Enqueue, sink.Report);
            Assert.That(sink.Deltas[0], Is.Zero);

            sink.Codes.Clear(); sink.Deltas.Clear();
            ingress.Submit(Packet(105, 2), true, 100, sink.Enqueue, sink.Report);
            Assert.That(sink.Deltas[0], Is.EqualTo(5), "five ticks ahead, accepted, and SAID SO");

            sink.Codes.Clear(); sink.Deltas.Clear();
            ingress.Submit(Packet(120, 3), true, 100, sink.Enqueue, sink.Report);
            Assert.That(sink.Codes[0], Is.EqualTo(SimDiagnosticCode.CommandFuture));
            Assert.That(sink.Deltas[0], Is.EqualTo(20),
                "the REFUSED tail is the whole point of measuring a window — a window is a choice " +
                "about which tail to discard");
        }
    }
}
