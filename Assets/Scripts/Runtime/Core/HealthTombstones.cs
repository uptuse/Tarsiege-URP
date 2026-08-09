using UnityEngine;
using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// A retired identity: this entity EXISTED and is gone. Everything the kill feed needs
    /// about a victim that is no longer resolvable, and nothing else.
    ///
    /// <para><b>EVERY FIELD IS CACHED AT UNBIND, NEVER READ FROM A WIRE PAYLOAD</b> (R27bis
    /// boundary). That is not a style preference: R27 §2 REJECTED candidate (a) —
    /// payload self-sufficiency — because display data inside a wire payload is presentation
    /// inside the protocol (§C8 excludes it by name), it spends atoms and moves a golden, and
    /// it still cannot tell a real victim from a fabricated one. Sourcing these four fields
    /// from the tombstone keeps that rejection intact: a peer cannot name a victim it never
    /// had, because the name does not travel.</para>
    /// </summary>
    public readonly struct RetiredEntity
    {
        public readonly ulong Entity;
        public readonly Team Team;
        public readonly HealthCategory Category;
        public readonly string DisplayName;
        public readonly ulong RetiredAtTick;

        public RetiredEntity(
            ulong entity, Team team, HealthCategory category, string displayName, ulong retiredAtTick)
        {
            Entity = entity;
            Team = team;
            Category = category;
            DisplayName = displayName ?? "";
            RetiredAtTick = retiredAtTick;
        }

        public bool IsValid => Entity != 0UL;
    }

    /// <summary>
    /// THE SESSION'S UNBIND RECORD — a bounded tombstone ring answering exactly one question:
    /// <i>did this entity id exist, and is it retired?</i>
    ///
    /// <para><b>WHY THIS EXISTS, measured rather than argued.</b> At
    /// <c>Artifacts/d-1-b1-switch/runs/clean-20-01</c> t ≈ 48.71 s a B1 dummy died, its
    /// <c>ObjectDestroyed</c> event reached the commit drain after the victim had been removed,
    /// <c>ObjectDestroyedCommitHandler</c> could resolve neither seam, and
    /// <c>CommitAdapterSystem</c> latched the simulation host FATAL for the rest of the match —
    /// which is what produced D-1's 456 <c>command_future</c> and 786 <c>command_byte_limit</c>.
    /// R27 §1 ruled the underlying contract ordering-fragile BY CONSTRUCTION: on the server the
    /// death, the despawn and the drain race inside one frontier advance, and on a predicting
    /// client the gap is <i>designed</i> to be nonzero.</para>
    ///
    /// <para><b>WHAT IT DOES NOT DO.</b> It does not make an unresolved victim acceptable. An
    /// entity this ring has never seen still raises <c>commit.victim_unresolved</c> and still
    /// latches — a fabricated kill-feed line is the plausible-result substitution the C2
    /// doctrine forbids, and the latch-on-handler-failure rule is untouched. This ring makes the
    /// LEGITIMATE case stop being a failure; it does not catch the failure. (R27 §2(b).)</para>
    ///
    /// <para><b>ORDERING IS NOT FIXED HERE AND MUST NOT BE.</b> R27 §2(c) — drain before despawn
    /// execution — is <b>DORMANT UNTIL D-3</b> per R27bis: it needs the deferral machinery that
    /// IS the withdrawn F17 pair, and neither removal site can honour it without that (the
    /// lifecycle <c>TryDespawn</c> is synchronous from any stage, and <c>Destroy</c>'s
    /// end-of-frame survival of a same-tick drain is a Unity coincidence rather than a
    /// contract). Until then <b>this tombstone governs Destroy, TryDespawn and session unbind
    /// alike.</b></para>
    ///
    /// <para><b>BOUNDED TWICE, and both bounds COMPOSE existing constants so this costs ZERO
    /// protocol atoms.</b> Retention is <see cref="ServerRetentionTicks"/> —
    /// <see cref="CommittedEventProtocol.RollbackRetentionTicks"/>, the same window the
    /// committed-event log retains keys for — on a session that owns the simulation, and
    /// <see cref="PredictingOwnerRetentionTicks"/> on one that predicts. Capacity is the
    /// selected window times <see cref="CommittedEventProtocol.MaxCommittedEventsPerTick"/>, the
    /// log's own per-tick bound, so the ring cannot hold more retirements than the log can hold
    /// events about them. No number is declared here; all of them are read from the Simulation
    /// assembly, where they already are.</para>
    ///
    /// <para><b>D-3b M5 DISCHARGED R27 §3's GENERALIZATION</b> (ruling OQ-B8): on a predicting
    /// client this window spans the correction/rollback envelope rather than the rollback depth
    /// alone, because the client's frontier lags the authority by a round trip and the two
    /// questions above come apart there. It is designed against the SAME ledger that governs
    /// the phantom-kill-feed eviction — <c>CommittedEventLog</c>, whose
    /// <c>EvictPendingAfter</c> the owner's rollback now calls
    /// (<c>OwnerPredictionController.EvictPendingEventsAfterRestore</c>) — never a parallel
    /// one, which <c>EVICTION_NOTE.md</c> rejects on sight. Committed narration and entity
    /// lifetime are two halves of one contract, and D-8's despawn-ordering row consumes both.
    /// The value is PROVISIONAL-OVERPROVISIONED; see
    /// <see cref="PredictingOwnerRetentionTicks"/> for the derivation and the re-pin
    /// trigger.</para>
    /// </summary>
    public static class HealthTombstones
    {
        /// <summary>
        /// The registered §C13 reason code this tolerance reports under, and **the only place it
        /// is spelled in C#**.
        ///
        /// <para>It is a const string here rather than a <c>SimDiagnosticCode</c> member because
        /// adding an enum member under <c>Assets/Scripts/Simulation/</c> is a PROTOCOL ATOM, and
        /// R27 §2(b) budgeted zero. The registry
        /// (<c>Tools/boundary/a2/reason-codes.tsv</c>) already names
        /// <c>Runtime/Core/HealthTombstones.cs</c> as this code's source, so the spelling lives
        /// where the registry says it lives. The underscore is not a typo — <c>registry.py</c>
        /// enforces <c>[a-z][a-z0-9_]*</c> and forbids R27's dotted form (D-2.5 §3 (iv)).</para>
        /// </summary>
        public const string RetiredReasonCode = "commit_victim_retired";

        /// <summary>
        /// THE AUTHORITY'S WINDOW. Ticks a retirement stays answerable on a session that OWNS
        /// the simulation. Pinned to the rollback window, NOT declared:
        /// <c>RollbackRetentionTicks</c> is <c>SimulationProtocol.MaxRollbackTicks</c> = 16. A
        /// local literal here would be a second copy of a §C2-derived number that could drift
        /// away from the log it has to agree with.
        ///
        /// <para><b>D-3b M5 did not move this number and must not be read as having done so.</b>
        /// Retuning <c>RollbackRetentionTicks</c> or <c>MaxRollbackTicks</c> is a protocol atom
        /// AND a §C2 timebase change — the A2-006 surface prints const VALUES — and the D-3b
        /// ledger names it as row 5's trap by name. The client's window below is a SECOND
        /// property composed from the same const, which is trap 2's sanctioned safe form.</para>
        /// </summary>
        public static int ServerRetentionTicks => CommittedEventProtocol.RollbackRetentionTicks;

        /// <summary>
        /// THE PREDICTING CLIENT'S WINDOW — <b>2 × <c>RollbackRetentionTicks</c> = 32 ticks,
        /// ruling OQ-B8, and it is PROVISIONAL-OVERPROVISIONED rather than measured.</b>
        ///
        /// <para><b>Why the server's number is wrong on a client, which is R27 §3's
        /// generalization.</b> <see cref="ServerRetentionTicks"/> is pinned to the rollback
        /// window because on the AUTHORITY the two questions <i>"could an event for this entity
        /// still be in flight"</i> and <i>"how long must the identity survive"</i> are the same
        /// question — the authority's frontier is its own tick. On a predicting client they come
        /// apart: the client's frontier lags the authority by a round trip, so an event about an
        /// entity the client retired can still arrive an RTT after the rollback window has
        /// closed, and the retirement it needs would already be gone. The identity has to
        /// outlive BOTH the rollback depth and the correction latency, not just the deeper of
        /// them.</para>
        ///
        /// <para><b>The derivation, stated so a later bundle re-pins it from data instead of
        /// re-deriving it from scratch:</b> rollback depth (16 ticks) + an RTT allowance that
        /// the <c>impaired-150</c> envelope bounds at roughly 9–10 ticks at 60 Hz, rounded up to
        /// the doubling. The doubling is chosen over 26 because it composes from the const
        /// instead of adding a second number, so a retune of <c>RollbackRetentionTicks</c> moves
        /// the client window WITH it rather than silently diverging —
        /// <c>D3bEvictionTests.TheClientRetentionWindowSpansTheCorrectionEnvelope</c> pins that
        /// arithmetic rather than the literal 32.</para>
        ///
        /// <para><b>THE CIRCULARITY THE RULING BROKE, and the re-review trigger.</b> The
        /// measurement that would pin the RTT allowance is the D-3 matrix that D-3b's own M6
        /// builds, so the number could not be measured before it was needed. The review ruled
        /// bounded over-provision now, measured re-pin later: <b>M6 measures the true envelope
        /// and a later bundle re-pins this property from that data.</b> Over-provision is the
        /// safe direction — a window that is too LONG keeps an identity answerable slightly
        /// past its usefulness, while one that is too SHORT latches the simulation host fatal
        /// on the very failure R27 §2(b) exists to make survivable.</para>
        ///
        /// <para>This is R27 §3's assigned generalization and NOT a §C2 window redefinition: no
        /// const moves, nothing under <c>Assets/Scripts/Simulation/</c> is touched, and the
        /// value is a Runtime static property that composes.</para>
        /// </summary>
        public static int PredictingOwnerRetentionTicks =>
            2 * CommittedEventProtocol.RollbackRetentionTicks;

        /// <summary>
        /// Which of the two windows this process's session selected. <c>false</c> — the
        /// authority's — is the fail-safe default and the value <see cref="ResetStatics"/>
        /// restores, so a process that never bound a session behaves exactly as it did before
        /// M5.
        /// </summary>
        [SimField(SimFieldClass.SimConfig)]
        static bool s_predictingOwner;

        /// <summary>
        /// Ticks a retirement stays answerable in THIS session — the authority's window, or the
        /// predicting client's re-derivation of it. Selected by
        /// <see cref="BindSessionAuthority"/> at bind, never by a caller at a use site.
        /// </summary>
        public static int RetentionTicks =>
            s_predictingOwner ? PredictingOwnerRetentionTicks : ServerRetentionTicks;

        /// <summary>
        /// D-3b M5 — SELECT THE WINDOW FROM THE SESSION'S OWN AUTHORITY, at the one place a
        /// session's authority becomes a fact (<c>SimulationHostBootstrap.BindSessionCore</c>,
        /// the same assignment the §C11 host-never-predicts guard reads).
        ///
        /// <para><b>It is bound rather than configured, and that is the one-ledger discipline
        /// again.</b> A settable "retention ticks" knob would be a second place the window is
        /// decided and a way for it to disagree with the authority that justifies it. Taking the
        /// <see cref="SimulationAuthority"/> instead means the window cannot be set to a value
        /// the session's role does not imply, and a role added later maps to the authority's
        /// window — the same fail-closed totality <c>AuthorityForRole</c> has.</para>
        ///
        /// <para>Changing the window invalidates the ring, because <see cref="Capacity"/> is
        /// derived from it — so a real change clears the ring and the report queue. That is also
        /// correct on its own terms: retirements from a previous session answering lookups in
        /// this one is exactly the stale-identity failure <see cref="ResetStatics"/> exists to
        /// prevent.</para>
        /// </summary>
        public static void BindSessionAuthority(SimulationAuthority authority)
        {
            bool predicting = authority == SimulationAuthority.PredictingOwner;
            if (predicting == s_predictingOwner) return;

            s_predictingOwner = predicting;
            s_ring = null;
            s_count = 0;
            s_write = 0;
            s_reports = null;
            s_reportRead = 0;
            s_reportWrite = 0;
            s_reportCount = 0;
        }

        /// <summary>
        /// Ring capacity, derived the same way the log derives its own key bound — from THIS
        /// session's <see cref="RetentionTicks"/>, so a client's longer window cannot hold fewer
        /// retirements than the events it has to answer for.
        /// </summary>
        public static int Capacity =>
            RetentionTicks * CommittedEventProtocol.MaxCommittedEventsPerTick;

        [SimField(SimFieldClass.SimState)]
        static RetiredEntity[] s_ring;
        [SimField(SimFieldClass.SimState)]
        static int s_count;
        [SimField(SimFieldClass.SimState)]
        static int s_write;
        [SimField(SimFieldClass.SimState)]
        static ulong s_latestTick;
        [SimField(SimFieldClass.Presentation)]
        static long s_recorded;
        [SimField(SimFieldClass.Presentation)]
        static long s_answered;
        [SimField(SimFieldClass.Presentation)]
        static ToleratedReport[] s_reports;
        [SimField(SimFieldClass.Presentation)]
        static int s_reportRead;
        [SimField(SimFieldClass.Presentation)]
        static int s_reportWrite;
        [SimField(SimFieldClass.Presentation)]
        static int s_reportCount;
        [SimField(SimFieldClass.Presentation)]
        static long s_reportsDropped;

        readonly struct ToleratedReport
        {
            public readonly ulong Entity;
            public readonly ulong Tick;

            public ToleratedReport(ulong entity, ulong tick)
            {
                Entity = entity;
                Tick = tick;
            }
        }

        /// <summary>
        /// Domain reload is DISABLED on this project (EditorSettings
        /// <c>m_EnterPlayModeOptions: 1</c>), so a mutable static is a channel from one play
        /// session into the next — a retired id from last match answering a lookup in this one
        /// is precisely the stale-identity failure <see cref="Registries"/> exists to prevent.
        /// <c>StaticResetTests</c> requires this hook by name.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void ResetStatics()
        {
            s_ring = null;
            s_count = 0;
            s_write = 0;
            s_latestTick = 0UL;
            s_recorded = 0L;
            s_answered = 0L;
            s_reports = null;
            s_reportRead = 0;
            s_reportWrite = 0;
            s_reportCount = 0;
            s_reportsDropped = 0L;
            // The AUTHORITY's window is the fail-safe default: a process with no bound session
            // must behave exactly as it did before M5, and a client's longer window must not
            // survive into the next play session (domain reload is disabled on this project).
            s_predictingOwner = false;
        }

        /// <summary>Retirements currently answerable. Diagnostic; bounded by <see cref="Capacity"/>.</summary>
        public static int Count => s_count;

        /// <summary>Total retirements recorded since reset.</summary>
        public static long RecordedCount => s_recorded;

        /// <summary>Lookups this ring answered "existed and is retired". The tolerance's own counter.</summary>
        public static long AnsweredCount => s_answered;

        public static SimTick LatestTick => new SimTick(s_latestTick);

        /// <summary>
        /// Tolerance reports the ring accepted but nobody drained. **Nonzero means the trace is
        /// missing <c>commit_tolerated</c> lines** — not that a tolerance was mishandled — and the
        /// only way to reach it is a session with no trace reporter draining. Exposed so the gap
        /// is countable rather than silent, which is the same argument
        /// <see cref="AnsweredCount"/> exists for.
        /// </summary>
        public static long ReportsDroppedCount => s_reportsDropped;

        /// <summary>Undrained tolerance reports. Diagnostic; bounded by <see cref="Capacity"/>.</summary>
        public static int PendingReportCount => s_reportCount;

        /// <summary>
        /// THE TAKE-ONCE TOLERANCE REPORT, and it exists because a counter that never leaves the
        /// process is not evidence.
        ///
        /// <para><b>MEASURED GAP THIS CLOSES.</b> D-2.5 registered <c>commit_tolerated</c> in
        /// <c>Tools/boundary/a2/trace-events.tsv</c> as the carrier for
        /// <c>commit_victim_retired</c>, and registered a reason code that names it — but
        /// NOTHING EMITTED IT. Across 49 matrix runs the count was 0, and it would have been 0
        /// however many tolerances fired. That is the same defect class as the
        /// <c>protocol_version == 1</c> pin: a check-shaped thing that cannot report. §5 of the
        /// D-2.5 record claims "the tolerance is COUNTED… the difference between a scoped
        /// tolerance and a catch"; until this method existed that claim held in-process only.</para>
        ///
        /// <para><b>WHY IT IS A PULL AND NOT A CALLBACK.</b> The tolerance is decided in
        /// <c>Runtime/Presentation</c>, inside the commit window; the trace lives in
        /// <c>Assets/Scripts/Networking</c>, which is ABOVE it in the asmdef ladder and cannot be
        /// called from here. This is the <c>command_missing</c> shape exactly — decided where the
        /// fact is known, reported where the trace is — and it keeps the commit window free of
        /// I/O, which matters because a handler that throws latches the host.</para>
        /// </summary>
        public static void ReportTolerated(ulong entity, ulong tick)
        {
            if (entity == 0UL) return;
            EnsureReports();

            if (s_reportCount >= s_reports.Length)
            {
                // Refuse the NEW report rather than evicting an old one. The queue is sized to
                // the same bound as the ring, so reaching here means the drain stopped, and in
                // that state the oldest reports are the ones a reader still has a chance of
                // correlating. Counted, never silent.
                s_reportsDropped++;
                return;
            }

            s_reports[s_reportWrite] = new ToleratedReport(entity, tick);
            s_reportWrite = (s_reportWrite + 1) % s_reports.Length;
            s_reportCount++;
        }

        /// <summary>Take one pending report, oldest first. False when there is none.</summary>
        public static bool TryTakeToleratedReport(out ulong entity, out ulong tick)
        {
            entity = 0UL;
            tick = 0UL;
            if (s_reports == null || s_reportCount == 0) return false;

            ToleratedReport report = s_reports[s_reportRead];
            s_reports[s_reportRead] = default;
            s_reportRead = (s_reportRead + 1) % s_reports.Length;
            s_reportCount--;
            entity = report.Entity;
            tick = report.Tick;
            return true;
        }

        /// <summary>
        /// Advance the ring's clock. Called once per tick from the egress that opens the tick,
        /// because that is the only site here that has one — a tombstone stamped from a wall
        /// clock would be the §C16 circularity D-2 spent a bundle removing.
        /// </summary>
        public static void Advance(SimTick tick)
        {
            if (tick.Value > s_latestTick) s_latestTick = tick.Value;
        }

        /// <summary>
        /// Record that <paramref name="entity"/> is retired. Idempotent per id: a re-record
        /// refreshes the existing row rather than consuming a second slot, so an entity that
        /// unbinds twice (egress unbind, then <c>OnDisable</c>) cannot evict someone else.
        /// </summary>
        public static void Record(
            ulong entity, Team team, HealthCategory category, string displayName)
        {
            if (entity == 0UL) return;
            EnsureRing();

            var row = new RetiredEntity(entity, team, category, displayName, s_latestTick);

            for (int i = 0; i < s_count; i++)
            {
                if (s_ring[i].Entity != entity) continue;
                s_ring[i] = row;
                return;
            }

            if (s_count < s_ring.Length)
            {
                s_ring[s_count++] = row;
                s_write = s_count % s_ring.Length;
            }
            else
            {
                // Full: overwrite the oldest slot. The ring is sized to the log's own bound,
                // so reaching here means more retirements in one window than the log could
                // ever hold events about — the eviction is correct, not a loss.
                s_ring[s_write] = row;
                s_write = (s_write + 1) % s_ring.Length;
            }

            s_recorded++;
        }

        /// <summary>
        /// Answer "existed and is retired", as of <paramref name="asOf"/>.
        ///
        /// <para>Trims expired rows first, so the answer is a function of the window rather than
        /// of how long the process has been up. A row older than <see cref="RetentionTicks"/> is
        /// GONE, and an event arriving that late is genuinely unresolvable — tolerating it would
        /// widen the hole R27 §2(b) deliberately kept narrow.</para>
        /// </summary>
        public static bool TryFindRetired(ulong entity, SimTick asOf, out RetiredEntity retired)
        {
            retired = default;
            if (entity == 0UL || s_ring == null || s_count == 0) return false;

            Advance(asOf);
            Trim(asOf);

            for (int i = 0; i < s_count; i++)
            {
                if (s_ring[i].Entity != entity) continue;
                retired = s_ring[i];
                s_answered++;
                return true;
            }
            return false;
        }

        static void Trim(SimTick asOf)
        {
            if (s_ring == null) return;
            ulong horizon = asOf.Value;
            int write = 0;
            for (int read = 0; read < s_count; read++)
            {
                RetiredEntity row = s_ring[read];
                bool expired = horizon > row.RetiredAtTick &&
                               horizon - row.RetiredAtTick > (ulong)RetentionTicks;
                if (expired) continue;
                if (write != read) s_ring[write] = row;
                write++;
            }
            for (int i = write; i < s_count; i++) s_ring[i] = default;
            s_count = write;
            s_write = s_count % s_ring.Length;
        }

        static void EnsureReports()
        {
            if (s_reports != null) return;
            int capacity = Capacity;
            s_reports = new ToleratedReport[capacity < 1 ? 1 : capacity];
            s_reportRead = 0;
            s_reportWrite = 0;
            s_reportCount = 0;
        }

        static void EnsureRing()
        {
            if (s_ring != null) return;
            int capacity = Capacity;
            s_ring = new RetiredEntity[capacity < 1 ? 1 : capacity];
            s_count = 0;
            s_write = 0;
        }
    }
}
