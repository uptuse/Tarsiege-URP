using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// D-3b M4 — THE SERVER SEND SIDE.
    ///
    /// <para><b>WHAT THESE TESTS PROVE, AND WHAT THEY DELIBERATELY DO NOT.</b> They prove the
    /// SERVER's half in-process: that a correction is built at
    /// <see cref="SimStage.BuildSnapshots"/> and at no other stage, that it is built once per
    /// tick per owner (the cadence OQ-B1 ruled and the <c>bandwidth-budget.tsv</c> row now
    /// declares), that a source publishes its OWN state and never another owner's, that a
    /// session without <see cref="SimulationAuthority.Server"/> publishes nothing, and that a
    /// listen host publishes nothing to itself. They prove <b>nothing about delivery over a
    /// real transport</b>: "only the owner receives it" is a property of the RPC's
    /// <c>SendTo.Owner</c> DECLARATION, asserted here against the source and against
    /// <c>protocol-messages.tsv</c>, and MEASURED for the first time by M6's two-process
    /// matrix. Local host-mode evidence is developer convenience, never evidence for a
    /// server-authority claim.</para>
    ///
    /// <para>The fixture is doubles rather than <c>NetworkPlayerOwnership</c> for the reason
    /// <c>CommandIngressDisciplineTests</c> already gives: an EditMode test cannot spawn a
    /// <c>NetworkBehaviour</c>, so the discipline is proven in two halves that hold only
    /// together — the behavioural half over the seam, and the source-shape half over the
    /// callback that implements it.</para>
    ///
    /// <para>Zero protocol atoms: nothing in this milestone lives under
    /// <c>Assets/Scripts/Simulation/</c>.</para>
    /// </summary>
    public sealed class D3bOwnerCorrectionSendTests
    {
        // ------------------------------------------------------------------ fixture

        /// <summary>
        /// One owner, recorded rather than transmitted. <see cref="Refuse"/> is the
        /// host's-own-avatar arm and the no-motor arm at once: both are "nothing to publish".
        /// </summary>
        sealed class RecordingSource : IOwnerCorrectionSource
        {
            public bool Refuse;
            public PlayerMovementState State;
            public ushort Sequence;
            public readonly List<uint> BuiltTicks = new List<uint>();
            public readonly List<OwnerCorrection> Sent = new List<OwnerCorrection>();

            public bool TryBuildCorrection(uint authoritativeTick, out OwnerCorrection correction)
            {
                if (Refuse)
                {
                    correction = default;
                    return false;
                }

                BuiltTicks.Add(authoritativeTick);
                correction = new OwnerCorrection(authoritativeTick, Sequence, State);
                return true;
            }

            public void SendCorrection(in OwnerCorrection correction) => Sent.Add(correction);
        }

        static SimulationConfig Config() => new SimulationConfig(
            SimulationProtocol.Version,
            SimulationProtocol.AuthoritativeTickRate,
            SimulationProtocol.MovementSubsteps,
            1337UL,
            new SimulationContentManifestBuilder().Build().Hash,
            1);

        static SimContext Context(
            ulong tick,
            SimStage stage = SimStage.BuildSnapshots,
            SimulationAuthority authority = SimulationAuthority.Server,
            SimulationExecutionMode mode = SimulationExecutionMode.Live)
        {
            SimulationConfig config = Config();
            return new SimContext(
                new SimTime(new SimTick(tick), config.TickRate, config.MovementSubsteps),
                stage,
                authority,
                mode,
                new DeterministicRngStreams(config.MatchSeed),
                new C1UnavailableWorldQuery(),
                new C1UnavailableEntityLifecycle(),
                new C1UnavailableMutationSink(),
                new C1UnavailableEventSink(),
                config,
                new RuntimeSimDiagnostics("d3b-m4", 0));
        }

        static PlayerMovementState StateAt(float x)
        {
            var state = new PlayerMovementState
            {
                Position = new SimVec3(x, 10f, 0f),
                PreviousPosition = new SimVec3(x, 10f, 0f),
                Velocity = new SimVec3(0f, 0f, 0f),
                Acceleration = new SimVec3(0f, 0f, 0f),
                SimulationTick = 0u
            };
            Assert.That(state.Validate().IsValid, Is.True,
                "the fixture's own state must be restorable, or every assertion below is " +
                "about a payload the consumer would refuse");
            return state;
        }

        static string ProjectRoot() =>
            Path.GetDirectoryName(Application.dataPath) ?? ".";

        // ------------------------------------------------------- the §C3 scheduling claim

        /// <summary>
        /// The correction reports the AUTHORITATIVE state of a tick, so it is built after that
        /// tick's state is final: <c>BuildSnapshots</c> = 10, after <c>FinalizeStateHash</c> (9)
        /// and before <c>CommitConfirmedEffects</c> (11). Asserted in both directions — the
        /// declared stage AND the refusal of every other one — because a system that merely
        /// declares a stage and then runs wherever it is called is a system whose schedule is
        /// a comment.
        /// </summary>
        [Test]
        public void TheServerBuildsACorrectionAtBuildSnapshots()
        {
            var system = new OwnerCorrectionSendSystem();
            var source = new RecordingSource { State = StateAt(1f), Sequence = 7 };
            Assert.That(system.Register(source), Is.True);

            Assert.That(system.Stage, Is.EqualTo(SimStage.BuildSnapshots),
                "§C3: a correction is built after FinalizeStateHash and before " +
                "CommitConfirmedEffects. Building it from a Unity Update would sample a " +
                "mid-tick transform, which is the defect D-1 removed from command_accepted");
            Assert.That((byte)SimStage.BuildSnapshots, Is.EqualTo((byte)10));

            system.Tick(Context(41UL));

            Assert.That(source.BuiltTicks, Is.EqualTo(new List<uint> { 41u }),
                "the tick handed to the source is the tick the pipeline is building");
            Assert.That(source.Sent.Count, Is.EqualTo(1));
            Assert.That(source.Sent[0].AuthoritativeTick, Is.EqualTo(41u));
            Assert.That(source.Sent[0].LastAcceptedSequence, Is.EqualTo((ushort)7));
            Assert.That(system.SentCorrectionCount, Is.EqualTo(1L));

            // And it refuses every other stage BY NAME rather than quietly doing the work.
            foreach (SimStage stage in (SimStage[])System.Enum.GetValues(typeof(SimStage)))
            {
                if (stage == SimStage.BuildSnapshots) continue;
                SimStage captured = stage;
                Assert.Throws<System.InvalidOperationException>(
                    () => system.Tick(Context(42UL, captured)),
                    "stage " + captured + " must be refused: a correction built anywhere but " +
                    "stage 10 reports state that is not final");
            }

            Assert.That(source.BuiltTicks.Count, Is.EqualTo(1),
                "no refused stage may have built anything on its way to throwing");
        }

        // ------------------------------------------------------------- owner scoping

        /// <summary>
        /// <b>The delivery half of this claim is a DECLARATION, not a measurement.</b>
        /// <c>[Rpc(SendTo.Owner, …)]</c> is what makes the correction reach one client, and
        /// NGO consumes that argument at IL-post-processing time — it is not retained on the
        /// attribute instance, so reflection cannot recover it. So the claim is asserted where
        /// it actually lives: in the source, and in the governed message row. The same pairing
        /// <c>CommandIngressDisciplineTests</c> uses, and for the same reason.
        ///
        /// <para>Genuine per-peer delivery is M6's two-process matrix.</para>
        /// </summary>
        [Test]
        public void ACorrectionIsSentOnlyToTheOwner()
        {
            string source = File.ReadAllText(Path.Combine(
                ProjectRoot(), "Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs"));

            int declaration = source.IndexOf(
                "[Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]\n        void OwnerCorrectionRpc(",
                System.StringComparison.Ordinal);
            if (declaration < 0)
                declaration = source.IndexOf(
                    "[Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]\r\n        void OwnerCorrectionRpc(",
                    System.StringComparison.Ordinal);

            Assert.That(declaration, Is.GreaterThanOrEqualTo(0),
                "OwnerCorrectionRpc must carry [Rpc(SendTo.Owner, Delivery = " +
                "RpcDelivery.Reliable)] IMMEDIATELY — the send target is the whole of " +
                "\"owner only\", and NGO consumes the SendTo argument at ILPP so no runtime " +
                "assertion can recover it");

            // The governed row says the same thing, and A2-007 fails a message that does not
            // declare a delivery at all.
            string messages = File.ReadAllText(Path.Combine(
                ProjectRoot(), "Tools/boundary/a2/protocol-messages.tsv"));
            string[] row = null;
            foreach (string line in messages.Split('\n'))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] c = line.Split('\t');
                if (c.Length >= 4 && c[0] == "5") { row = c; break; }
            }

            Assert.That(row, Is.Not.Null, "protocol-messages.tsv has no row for message 5");
            Assert.That(row[1], Is.EqualTo("NetworkPlayerOwnership.OwnerCorrectionRpc"));
            Assert.That(row[3], Is.EqualTo("Reliable"),
                "OQ-B2: D-3b MEASURES retransmission cost and DEFERS any delivery change — " +
                "the delivery column is protocol surface and this bundle spends zero atoms");
        }

        /// <summary>
        /// The in-process half of the scoping claim, and it is the half a fixture CAN measure:
        /// each source publishes its own state through its own object and never another
        /// owner's. A send loop that built one correction and handed it to every source would
        /// satisfy every count in this file and fail exactly here.
        /// </summary>
        [Test]
        public void NonOwningClientsReceiveNoCorrection()
        {
            var system = new OwnerCorrectionSendSystem();
            var alpha = new RecordingSource { State = StateAt(-25f), Sequence = 11 };
            var bravo = new RecordingSource { State = StateAt(+25f), Sequence = 22 };
            system.Register(alpha);
            system.Register(bravo);

            system.Tick(Context(100UL));

            Assert.That(alpha.Sent.Count, Is.EqualTo(1));
            Assert.That(bravo.Sent.Count, Is.EqualTo(1));
            Assert.That(alpha.Sent[0].MovementState.Position.X, Is.EqualTo(-25f),
                "alpha's correction must carry ALPHA's state");
            Assert.That(bravo.Sent[0].MovementState.Position.X, Is.EqualTo(+25f),
                "and bravo's must carry bravo's — one correction fanned out to both owners " +
                "would teleport each of them onto the other");
            Assert.That(alpha.Sent[0].LastAcceptedSequence, Is.EqualTo((ushort)11));
            Assert.That(bravo.Sent[0].LastAcceptedSequence, Is.EqualTo((ushort)22));
        }

        // --------------------------------------------------------------- §C11, egress side

        /// <summary>
        /// M1's guard is the INGRESS direction of §C11 (an authoritative session may not
        /// register an <c>IOwnerPredictionPath</c>). This is the EGRESS direction: a listen
        /// host publishes no correction to its own avatar, because it has authority and
        /// therefore carries no prediction path for one to feed.
        /// </summary>
        [Test]
        public void AHostSendsItselfNoCorrection()
        {
            var system = new OwnerCorrectionSendSystem();
            var hostOwned = new RecordingSource { Refuse = true, State = StateAt(0f) };
            var remote = new RecordingSource { State = StateAt(5f), Sequence = 3 };
            system.Register(hostOwned);
            system.Register(remote);

            system.Tick(Context(7UL));

            Assert.That(hostOwned.Sent, Is.Empty,
                "§C11: a host has authority, so it must not also predict — a self-correction " +
                "would be paid for at 60 Hz to feed a path that cannot exist");
            Assert.That(hostOwned.BuiltTicks, Is.Empty,
                "and it is refused BEFORE anything is built, not built and then dropped");
            Assert.That(system.SkippedSourceCount, Is.EqualTo(1L),
                "the skip is COUNTED: \"the server sent nothing\" and \"the server had " +
                "nobody to send to\" are different facts and M6 has to tell them apart");

            Assert.That(remote.Sent.Count, Is.EqualTo(1),
                "and the refusal must be about the HOST's own avatar, not about the loop — a " +
                "system that skipped everything would satisfy the assertions above");
        }

        /// <summary>
        /// The composition-level twin: the send system refuses to publish under any authority
        /// but <see cref="SimulationAuthority.Server"/>, and fails CLOSED on the default value
        /// an unbound session carries. A predicting client that published corrections would be
        /// telling other peers what its own prediction thinks.
        /// </summary>
        [Test]
        public void OnlyAServerAuthoritySessionPublishesCorrections()
        {
            var system = new OwnerCorrectionSendSystem();
            var source = new RecordingSource { State = StateAt(1f) };
            system.Register(source);

            system.Tick(Context(1UL, SimStage.BuildSnapshots,
                SimulationAuthority.PredictingOwner));
            system.Tick(Context(2UL, SimStage.BuildSnapshots,
                SimulationAuthority.Observer));
            system.Tick(Context(3UL, SimStage.BuildSnapshots, default));

            Assert.That(source.Sent, Is.Empty,
                "only an explicit Server authority publishes; an unbound or unrecognised " +
                "value is treated as not-authoritative, which is the fail-closed direction");

            // A replayed tick republishes state already on the wire, which would make the
            // declared 60 Hz a floor rather than the rate.
            system.Tick(Context(4UL, SimStage.BuildSnapshots,
                SimulationAuthority.Server, SimulationExecutionMode.Replay));
            Assert.That(source.Sent, Is.Empty, "a replayed tick publishes nothing");

            system.Tick(Context(5UL));
            Assert.That(source.Sent.Count, Is.EqualTo(1),
                "and the Server/Live arm still publishes — a system that refused everything " +
                "would pass every assertion above");
        }

        // ------------------------------------------------------------------ §C15.2 converse

        /// <summary>
        /// §C15.2 is <i>"commands carry input — never displacement, never hit results"</i>, and
        /// the constraint is on the UPSTREAM direction. <see cref="OwnerCorrection"/> is
        /// server→owner and carries a complete <see cref="PlayerMovementState"/> BY DESIGN —
        /// that is what makes "escalate, never strand" possible. So M4 asserts the CONVERSE:
        /// the command's layout is unchanged and the client still sends no position.
        ///
        /// <para>Asserted over the codec's byte size AND over the struct's own field list,
        /// because a field swapped for another of the same width would keep the size and break
        /// the rule.</para>
        /// </summary>
        [Test]
        public void TheCommandLayoutIsUnchangedAndCarriesNoDisplacement()
        {
            Assert.That(PlayerCommandCodec.ByteSize, Is.EqualTo(14),
                "D-1's pin. M4 adds a server→owner channel and must not grow the upstream one");

            var fields = new List<string>();
            foreach (System.Reflection.FieldInfo field in
                     typeof(PlayerCommand).GetFields(
                         System.Reflection.BindingFlags.Public |
                         System.Reflection.BindingFlags.Instance))
                fields.Add(field.Name);
            fields.Sort(System.StringComparer.Ordinal);

            Assert.That(fields, Is.EqualTo(new List<string>
            {
                "Buttons", "MoveX", "MoveY", "Pitch", "Sequence", "Tick", "WeaponSlot", "Yaw"
            }), "PlayerCommand's instance fields are input and intent. Anything " +
                "displacement-shaped — a position, a velocity, a hit result — is §C15.2's " +
                "violation regardless of what it costs on the wire. Found: " +
                string.Join(",", fields.ToArray()));

            // And the correction really does carry the state the command does not, or the
            // assertion above would be about a channel that carries nothing either.
            Assert.That(OwnerCorrectionCodec.ByteSize, Is.EqualTo(85));
        }

        // -------------------------------------------------- the declared cadence, and the row

        /// <summary>
        /// OQ-B1: unconditional 60 Hz, owner only. The ledger row is filled FROM THE CONTRACT
        /// and this test is the two-way check that the sender agrees with it — one correction
        /// per owner per tick, and the row's own arithmetic closed against the declared payload
        /// and framing.
        ///
        /// <para><b>"Measured" here means measured against the TICK, not against a wall
        /// clock.</b> The rate the row declares is per authoritative tick at
        /// <c>SimulationProtocol.AuthoritativeTickRate</c>; what a real link delivers under
        /// impairment is <c>measured_bytes_per_s</c>, which stays <c>not-measured</c> until M6
        /// captures it.</para>
        /// </summary>
        [Test]
        public void TheDeclaredBandwidthRowMatchesTheMeasuredSendRate()
        {
            const int Ticks = 120;

            var system = new OwnerCorrectionSendSystem();
            var source = new RecordingSource { State = StateAt(0f), Sequence = 1 };
            system.Register(source);

            for (uint tick = 1; tick <= Ticks; tick++) system.Tick(Context(tick));

            Assert.That(source.Sent.Count, Is.EqualTo(Ticks),
                "unconditional: every tick publishes, with no divergence gate. A gated send " +
                "would spend less than the row declares and make silence ambiguous — OQ-B1 " +
                "rules that a future §C2 amendment, not a tuning knob");
            for (int i = 0; i < Ticks; i++)
                Assert.That(source.Sent[i].AuthoritativeTick, Is.EqualTo((uint)(i + 1)),
                    "one per tick, in tick order");

            string[] row = null;
            foreach (string line in File.ReadAllLines(Path.Combine(
                         ProjectRoot(), "Tools/boundary/a2/bandwidth-budget.tsv")))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] c = line.Split('\t');
                if (c.Length >= 7 && c[0] == "message_type" && c[1] == "5") { row = c; break; }
            }

            Assert.That(row, Is.Not.Null, "bandwidth-budget.tsv has no row for message 5");
            Assert.That(row[3], Is.EqualTo("per_client_downstream"),
                "a correction is ONE STREAM PER CLIENT; charging it to server_egress would " +
                "report a budget no link ever carries");

            int events = int.Parse(row[5]);
            int bytes = int.Parse(row[4]);

            Assert.That(events, Is.EqualTo(SimulationProtocol.AuthoritativeTickRate),
                "§C2's table: owner correction rate is 60 Hz, owner only — and the sender " +
                "above publishes exactly one per tick, so the two agree by arithmetic rather " +
                "than by coincidence");

            // 133 B = the 85-byte payload plus the 48-byte framing allowance the message row
            // declares, and it must still fit the row's max size.
            const int Framing = 48;
            int onWire = OwnerCorrectionCodec.ByteSize + Framing;
            Assert.That(bytes, Is.EqualTo(events * onWire),
                "allocation_bytes_per_s must be the declared rate times the declared wire " +
                "size — a cell filled from what the code happened to send is how a budget " +
                "stops being a budget");
            Assert.That(onWire, Is.LessThanOrEqualTo(192),
                "and the declared wire size must still fit protocol-messages.tsv's max_size " +
                "for message 5");
            Assert.That(row[6], Is.EqualTo("not-measured"),
                "OQ-B1: allocated by contract, MEASURED by M6. A measured cell filled from " +
                "this fixture would be the derived number MULTIPLAYER_PLAN forbids");
        }

        // ------------------------------------------- the sequence seam, verified not assumed

        /// <summary>
        /// <b>THE SEAM BUNDLE_PLAN §3.4 NAMED IS THE WRONG ONE, AND THIS IS THE MEASUREMENT
        /// THAT SAYS SO.</b> The plan pointed at
        /// <c>NetworkPlayerOwnership._lastServerCommandSequence</c> — the NEWEST sequence the
        /// ingress ACCEPTED. The consumer
        /// (<c>OwnerPredictionController.Reconcile</c>) compares the published value against
        /// the sequence the owner recorded FOR THE CORRECTION'S TICK, so what the correction
        /// has to carry is a PER-TICK pairing, and the applier is the only site that holds it.
        ///
        /// <para>The discrimination is the second half: after a LATER command is accepted for
        /// a future tick, the newest-accepted value has moved and the applied one has not.
        /// Publishing the former would report a sequence mismatch on a tick where the two
        /// peers agree perfectly — the ladder's rung 3, i.e. a hard snap, on a healthy
        /// link.</para>
        /// </summary>
        [Test]
        public void TheLastAcceptedSequenceIsThePerTickAppliedSequence()
        {
            var applier = new PlayerAvatarCommandApplier();
            var entity = new Tarsiege.Simulation.EntityId(4242UL);

            var go = new GameObject("D3bM4SequenceSeam");
            try
            {
                PlayerAvatar avatar = go.AddComponent<PlayerAvatar>();
                Assert.That(applier.Register(entity, avatar), Is.True);

                Assert.That(applier.TryGetLastAppliedSequence(entity, out _), Is.False,
                    "an avatar that has never been served a command reports NOTHING rather " +
                    "than sequence 0 — 0 is a legal sequence and would read to the owner as " +
                    "\"replay from your first command\"");

                applier.BeginApplyTick(10u);
                applier.ApplyCommand(new SimPlayerCommand(
                    entity, 10u, 501, 0f, 0f, 0f, 0f, false, false, false,
                    false, false, false, false, 0));
                applier.EndApplyTick(10u);

                Assert.That(applier.TryGetLastAppliedSequence(entity, out ushort applied),
                    Is.True);
                Assert.That(applied, Is.EqualTo((ushort)501),
                    "the correction for tick 10 must carry the sequence tick 10 APPLIED");

                // A missing tick: the applier serves a fill, and a fill carries the last
                // accepted sequence by construction — so the pairing is unchanged, which is
                // exactly what the owner recorded for that tick under §C16's hold arm.
                applier.BeginApplyTick(11u);
                applier.EndApplyTick(11u);

                Assert.That(applier.TryGetLastAppliedSequence(entity, out ushort held), Is.True);
                Assert.That(held, Is.EqualTo((ushort)501),
                    "a held tick reports the sequence of the tick it holds; inventing a new " +
                    "one would manufacture a mismatch the owner never observed");

                applier.BeginApplyTick(12u);
                applier.ApplyCommand(new SimPlayerCommand(
                    entity, 12u, 502, 0f, 0f, 0f, 0f, false, false, false,
                    false, false, false, false, 0));
                applier.EndApplyTick(12u);

                Assert.That(applier.TryGetLastAppliedSequence(entity, out ushort next), Is.True);
                Assert.That(next, Is.EqualTo((ushort)502),
                    "and it advances with the applied command, not with acceptance — an " +
                    "accepted-but-not-yet-applied command (the future acceptance window is " +
                    "12 ticks wide) must not move it");

                Assert.That(applier.Unregister(avatar), Is.True);
                Assert.That(applier.TryGetLastAppliedSequence(entity, out _), Is.False,
                    "the parallel lists must stay index-aligned across a removal, or one " +
                    "player's disconnect publishes another player's sequence");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
