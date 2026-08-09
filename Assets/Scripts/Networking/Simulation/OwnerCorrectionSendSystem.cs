using System;
using System.Collections.Generic;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>
    /// D-3b M4 — one owner whose authoritative movement state the server publishes.
    ///
    /// <para><b>Why an interface rather than a list of <c>NetworkPlayerOwnership</c>.</b> The
    /// send system's subject is a §C3 SCHEDULING claim — <i>a correction is built after the
    /// tick's state is final and at no other moment</i> — and that claim must be assertable
    /// without spawning a <c>NetworkBehaviour</c>. <see cref="PlayerCommandIngress"/> is the
    /// landed precedent and its own header states the reasoning: <i>"the point of this type is
    /// the test, not the abstraction"</i>. The production implementor is
    /// <c>NetworkPlayerOwnership</c> and there is exactly one.</para>
    ///
    /// <para><b>The build and the send are separate calls on purpose.</b> A source that has
    /// nothing to publish this tick answers <c>false</c> and the system never reaches the
    /// transport — which is how <i>"a host sends itself no correction"</i> (§C11's send-side
    /// twin) is a property of the SOURCE, testable on its own, rather than a filter buried in
    /// the loop below.</para>
    /// </summary>
    public interface IOwnerCorrectionSource
    {
        /// <summary>
        /// Build this source's correction for <paramref name="authoritativeTick"/>, or answer
        /// <c>false</c> when there is nothing to publish.
        ///
        /// <para><c>false</c> means one of exactly three things, all of them ordinary: this
        /// process is not the authority, the avatar carries no motor to capture, or the owner
        /// IS this process (a listen host's own player — §C11 marks a host ❌ for prediction,
        /// so there is no owner-side prediction path for a self-correction to feed).</para>
        /// </summary>
        bool TryBuildCorrection(uint authoritativeTick, out OwnerCorrection correction);

        /// <summary>
        /// Put the built correction on the wire. Separate from the build so the §C3 claim
        /// above is about WHEN the state was captured and this is only about delivery.
        /// </summary>
        void SendCorrection(in OwnerCorrection correction);
    }

    /// <summary>
    /// D-3b M4 — THE SERVER SEND SIDE. §C16's server-to-owner correction channel, built at
    /// <see cref="SimStage.BuildSnapshots"/> and sent over the landed message id 5.
    ///
    /// <para><b>WHY STAGE 10 AND NOT A UNITY <c>Update</c>.</b> A correction reports the
    /// AUTHORITATIVE state of a tick, so it is built after that tick's state is final:
    /// <c>BuildSnapshots</c> = 10 runs after <c>FinalizeStateHash</c> (9) and before
    /// <c>CommitConfirmedEffects</c> (11). Building it from <c>Update</c> would sample a
    /// mid-tick transform — the precise defect D-1's schema-2 note removed from
    /// <c>command_accepted</c>, and the one §C16's ingress discipline forbids on the other
    /// side of the same channel.</para>
    ///
    /// <para><b>UNCONDITIONAL 60 Hz, OWNER ONLY — ruling OQ-B1, and this system does not
    /// choose it.</b> §C2's table says <i>"Owner correction rate — 60 Hz, owner only"</i>, and
    /// the ruling is explicit that this is the contract rather than a starting point: silence
    /// becomes unambiguous and the reconciliation ladder's echo rung is fed by design. There is
    /// NO divergence gate here, and adding one would be a §C2 amendment — a design act, not a
    /// tuning knob. The <c>bandwidth-budget.tsv</c> <c>message_type 5</c> row is filled FROM
    /// THAT CONTRACT in the same change (60 events/s per owner, 133 B each), never from what
    /// this loop happens to do.</para>
    ///
    /// <para><b>§C11's send-side twin.</b> The system refuses to run for any authority other
    /// than <see cref="SimulationAuthority.Server"/>, and each source refuses its own
    /// host-owned avatar. Both matter: the first keeps a predicting client from publishing
    /// corrections to itself, and the second keeps a listen host from looping a correction back
    /// into its own process. The M1 guard covers the ingress direction
    /// (<c>IOwnerPredictionPath</c> may not register into an authoritative session); this is
    /// the egress direction of the same rule.</para>
    ///
    /// <para><b>Zero protocol atoms.</b> A <c>sealed class</c> and an interface in
    /// <c>Tarsiege.Networking</c>, an <see cref="ISimSystem"/> registration, and a
    /// <see cref="SystemId"/> <c>const</c> that lives OUTSIDE
    /// <c>Assets/Scripts/Simulation/</c> — the A2-006 surface prints every <c>const</c>'s name
    /// and value but is rooted at that directory, so the same literal one rung down would be an
    /// atom. No new message row, no new field on <see cref="OwnerCorrection"/>, no change to
    /// message 5's delivery or max size (that would be surface — OQ-B2).</para>
    /// </summary>
    public sealed class OwnerCorrectionSendSystem : ISimSystem
    {
        /// <summary>
        /// The stable id. 32 is the next free value after
        /// <c>DespawnExecutionSystem.SystemId</c> = 31; ids are append-only and never
        /// renumbered, exactly like the pipeline stages they sort within.
        /// </summary>
        public const uint SystemId = 32;

        [SimField(SimFieldClass.SimConfig)]
        readonly List<IOwnerCorrectionSource> _sources = new List<IOwnerCorrectionSource>(16);

        [SimField(SimFieldClass.Presentation)]
        long _sentCorrections;

        [SimField(SimFieldClass.Presentation)]
        long _skippedSources;

        public uint StableSystemId => SystemId;

        public SimStage Stage => SimStage.BuildSnapshots;

        /// <summary>
        /// Nothing else is registered in stage 10 today, so the order is a declaration rather
        /// than a negotiation: 0, the same neutral value the ingest system takes in stage 1.
        /// </summary>
        public short OrderWithinStage => 0;

        /// <summary>Owners currently published by this session.</summary>
        public int SourceCount => _sources.Count;

        /// <summary>Corrections handed to the transport since this system was composed.</summary>
        public long SentCorrectionCount => _sentCorrections;

        /// <summary>
        /// Source-ticks that produced nothing — a host's own avatar, an avatar with no motor,
        /// or a source that has gone away. Counted rather than silent: "the server sent no
        /// corrections" and "the server has no owners to correct" are different facts, and
        /// M6's matrix has to be able to tell them apart.
        /// </summary>
        public long SkippedSourceCount => _skippedSources;

        /// <summary>
        /// Registration is idempotent and by reference. The seam is the ownership lifecycle
        /// (<c>OnNetworkSpawn</c> / <c>OnNetworkDespawn</c>), which can run twice for a
        /// recycled object.
        /// </summary>
        public bool Register(IOwnerCorrectionSource source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            for (int i = 0; i < _sources.Count; i++)
                if (ReferenceEquals(_sources[i], source)) return false;
            _sources.Add(source);
            return true;
        }

        public bool Unregister(IOwnerCorrectionSource source)
        {
            for (int i = 0; i < _sources.Count; i++)
            {
                if (!ReferenceEquals(_sources[i], source)) continue;
                _sources.RemoveAt(i);
                return true;
            }
            return false;
        }

        public void Tick(in SimContext context)
        {
            if (context.Stage != Stage)
                throw new InvalidOperationException(
                    "The owner-correction send system received the wrong pipeline stage.");

            // §C11's send-side twin, fail-closed in the same direction the M1 guard is: only
            // an explicit Server authority publishes. An unbound or unrecognised value
            // publishes nothing.
            if (context.Authority != SimulationAuthority.Server) return;

            // A replayed tick re-runs state that has already been published; publishing it
            // again would put two corrections for one tick on the wire and make the declared
            // 60 Hz a floor rather than the rate. The authoritative session is Live today, so
            // this arm is unreachable in the shipping composition and is here because the
            // capability seam exists (every D-3a system that can be replayed gates on it).
            if (context.IsReplay) return;

            uint tick = unchecked((uint)context.Time.Tick.Value);

            for (int i = 0; i < _sources.Count; i++)
            {
                IOwnerCorrectionSource source = _sources[i];
                if (source == null)
                {
                    _skippedSources++;
                    continue;
                }

                if (!source.TryBuildCorrection(tick, out OwnerCorrection correction))
                {
                    _skippedSources++;
                    continue;
                }

                source.SendCorrection(correction);
                _sentCorrections++;
            }
        }
    }
}
