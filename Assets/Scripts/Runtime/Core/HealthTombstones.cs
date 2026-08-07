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
    /// <para><b>BOUNDED TWICE, and both bounds are pinned to existing constants so this costs
    /// ZERO protocol atoms.</b> Retention is
    /// <see cref="CommittedEventProtocol.RollbackRetentionTicks"/> ticks — the same window the
    /// committed-event log retains keys for, which is the correct pin because the question
    /// "could an event for this entity still be in flight" and the question "how long must the
    /// identity survive" are the same question. Capacity is that window times
    /// <see cref="CommittedEventProtocol.MaxCommittedEventsPerTick"/>, the log's own per-tick
    /// bound, so the ring cannot hold more retirements than the log can hold events about them.
    /// Neither number is declared here; both are read from the Simulation assembly, where they
    /// already are.</para>
    ///
    /// <para>D-3 INHERITS THE GENERALIZATION (R27 §2): on predicting clients this window must
    /// span the correction/rollback envelope, and it should be designed against the same ledger
    /// that governs the phantom-kill-feed eviction mechanism (R25 §5, D-pre) — committed
    /// narration and entity lifetime are two halves of one contract, and D-8's despawn-ordering
    /// row consumes both.</para>
    /// </summary>
    public static class HealthTombstones
    {
        /// <summary>
        /// Ticks a retirement stays answerable. Pinned to the rollback window, NOT declared:
        /// <c>RollbackRetentionTicks</c> is <c>SimulationProtocol.MaxRollbackTicks</c> = 16. A
        /// local literal here would be a second copy of a §C2-derived number that could drift
        /// away from the log it has to agree with.
        /// </summary>
        public static int RetentionTicks => CommittedEventProtocol.RollbackRetentionTicks;

        /// <summary>Ring capacity, derived the same way the log derives its own key bound.</summary>
        public static int Capacity =>
            CommittedEventProtocol.RollbackRetentionTicks *
            CommittedEventProtocol.MaxCommittedEventsPerTick;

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
        }

        /// <summary>Retirements currently answerable. Diagnostic; bounded by <see cref="Capacity"/>.</summary>
        public static int Count => s_count;

        /// <summary>Total retirements recorded since reset.</summary>
        public static long RecordedCount => s_recorded;

        /// <summary>Lookups this ring answered "existed and is retired". The tolerance's own counter.</summary>
        public static long AnsweredCount => s_answered;

        public static SimTick LatestTick => new SimTick(s_latestTick);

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
