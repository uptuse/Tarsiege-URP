namespace Tarsiege.Simulation
{
    /// <summary>
    /// The mutable state of one <c>Health</c>.
    ///
    /// <c>maxHealth</c> is NOT captured. It is written only by `PlayerMotor.ApplyArmor`
    /// (PlayerMotor.cs:244), `VehicleRoot` (:41) and the B1 evidence coordinator — i.e. at loadout
    /// or spawn, which §C3's pipeline runs as a pre-simulation transaction, never inside the
    /// predicted window. It is `SimConfig`. <see cref="MaxHealthAtCapture"/> is carried anyway, as
    /// a *validation* value rather than restored state: restoring a 100 hp snapshot into a 1000 hp
    /// vehicle is a bug that should throw, not clamp.
    ///
    /// <c>team</c> IS captured. `PlayerAvatar.SetTeam` (PlayerAvatar.cs:240) writes it at runtime,
    /// and it decides friendly fire in `Explosion.Apply` and target acquisition — it is authoritative
    /// gameplay state that happens to live on an authored field.
    /// </summary>
    public struct HealthState
    {
        /// <summary>
        /// 1 -> 2 (C5 milestone 1a). Every codec here rejects an unknown schema by name
        /// rather than best-effort parsing, so a v5 peer handed a v6 health blob fails
        /// loudly — the intended behaviour across a protocol bump, and why the version
        /// moves with the layout.
        /// </summary>
        public const ushort CurrentSchemaVersion = 2;

        public const float DiagnosticQuantum = 0.01f;

        [SimField(SimFieldClass.SimState)] public float Current;
        [SimField(SimFieldClass.SimState)] public byte Team;

        /// <summary>
        /// The `maxHealth` in force when this state was captured. Compared on restore, never
        /// written back — writing it back would let a rollback silently re-tune an armor.
        /// </summary>
        [SimField(SimFieldClass.SimConfig)] public float MaxHealthAtCapture;

        /// <summary>
        /// The tick this object crossed to zero, or 0 for "alive". Latched by the death
        /// transition and CLEARED by revive — <c>Health.Repair</c> brings a
        /// dead-but-repairable object back, and a stale DeathTick would leave a live
        /// generator reading as a corpse.
        ///
        /// <para>PREDICTED FREELY. A mispredicted death rolls back like any other
        /// SimState field; that is the entire reason it is kept separate from the commit
        /// below, and it is what makes death reversible at all.</para>
        /// </summary>
        [SimField(SimFieldClass.SimState)] public ulong DeathTick;

        /// <summary>
        /// The tick authority committed the despawn, or 0 for "not committed". Written
        /// ONLY by authority and ONLY at or before the confirmation frontier.
        ///
        /// <para>SimState rather than SimConfig, and the classification is load-bearing:
        /// it is captured and restored, so a rollback that legitimately lands at a tick
        /// before the commit restores the zero. What cannot happen is a rollback to before
        /// a commit that already happened — the frontier makes that unreachable, and
        /// <c>DeathCommitment</c> asserts it rather than assuming it.</para>
        /// </summary>
        [SimField(SimFieldClass.SimState)] public ulong DespawnCommitTick;

        /// <summary>
        /// Default construction is VALID and means "a dead, zero-max, neutral-team object",
        /// and now also "never died, never committed" — the honest reading of two zero ticks.
        /// Zero current health is the single most ordinary state in the game and cannot be an
        /// error; `Team = 0` is `Team.Neutral`, an authored default (Team.cs:7).
        /// </summary>
        public static HealthState Default => default;

        public StateValidationResult Validate()
        {
            if (!SimStateBytes.IsFinite(Current) || !SimStateBytes.IsFinite(MaxHealthAtCapture))
                return StateValidationResult.Invalid("health.non_finite");
            if (Current < 0f) return StateValidationResult.Invalid("health.negative_current");
            if (MaxHealthAtCapture < 0f) return StateValidationResult.Invalid("health.negative_max");
            if (Team > 2) return StateValidationResult.Invalid("health.unknown_team");

            // Current > MaxHealthAtCapture is NOT rejected, for the same reason EnergyPoolState
            // does not reject Value > Capacity: `ApplyArmor` lowers `maxHealth` without touching
            // `Current`, so a heavy→light swap produces it legitimately.

            // A commit without a death is incoherent: the despawn commits the death, so
            // there is no ordering in which the commit exists and the death does not.
            if (DespawnCommitTick != 0UL && DeathTick == 0UL)
                return StateValidationResult.Invalid("health.commit_without_death");

            // The commit cannot precede the death it commits.
            if (DespawnCommitTick != 0UL && DespawnCommitTick < DeathTick)
                return StateValidationResult.Invalid("health.commit_before_death");

            // DELIBERATELY NOT CHECKED: DeathTick != 0 => Current == 0. `Repair` raises
            // Current above zero BEFORE the revive threshold clears the death, so a
            // partially repaired generator legitimately holds a latched death and positive
            // health at the same time; rejecting that would throw on the landed revive path
            // every repairable object uses. The coupling belongs to the transition, not to
            // a predicate over Current — see DeathCommitment.LatchDeath / ClearDeath.
            return StateValidationResult.Valid;
        }

        public void AppendExact(ref StateHashBuilder builder)
        {
            builder.AppendSingle(Current);
            builder.AppendByte(Team);
            builder.AppendUInt64(DeathTick);
            builder.AppendUInt64(DespawnCommitTick);
        }

        /// <summary>
        /// Takes DeathTick but NOT DespawnCommitTick. The diagnostic hash answers "are
        /// these two peers looking at the same world" cheaply and tolerantly: every peer
        /// should agree a thing is dead, but only authority has a commit tick at all, so
        /// including it would make every client-vs-server comparison differ by
        /// construction and turn a useful signal into noise.
        /// </summary>
        public void AppendDiagnostic(ref StateHashBuilder builder)
        {
            builder.AppendQuantized(Current, DiagnosticQuantum);
            builder.AppendByte(Team);
            builder.AppendUInt64(DeathTick);
        }
    }

    public static class HealthStateCodec
    {
        public const string ComponentName = "Health";
        /// <summary>
        /// 11 -> 27. A LITERAL, not the additive expression this shipped as in milestone
        /// 1a: the R19 size-arithmetic rule compares in shell arithmetic, so an expression
        /// made it abort with "integer expression expected" and the packed-size
        /// cross-check silently stopped governing this struct for four milestones. The
        /// arithmetic lives here instead, where it is still checkable by eye and cannot
        /// disable the gate that checks it (R23bis §3; the gate now refuses a non-literal
        /// by name, fixture rule-6s-state-struct-size-not-literal).
        ///
        /// <para>header 2 + Current 4 + Team 1 + MaxHealthAtCapture 4 + DeathTick 8 +
        /// DespawnCommitTick 8 = 27.</para>
        /// </summary>
        public const int ByteSize = 27;

        public static byte[] Serialize(in HealthState state)
        {
            var bytes = new byte[ByteSize];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, HealthState.CurrentSchemaVersion);
            SimStateBytes.WriteSingle(bytes, ref offset, state.Current);
            SimStateBytes.WriteByte(bytes, ref offset, state.Team);
            SimStateBytes.WriteSingle(bytes, ref offset, state.MaxHealthAtCapture);
            // APPENDED — the three writes above are byte-for-byte the v1 order.
            SimStateBytes.WriteUInt64(bytes, ref offset, state.DeathTick);
            SimStateBytes.WriteUInt64(bytes, ref offset, state.DespawnCommitTick);
            SimStateBytes.RequireWritten(offset, ByteSize, ComponentName);
            return bytes;
        }

        public static HealthState Deserialize(System.ReadOnlySpan<byte> bytes)
        {
            SimStateBytes.RequireLength(bytes, ByteSize, ComponentName);
            int offset = 0;
            SimStateBytes.ReadHeader(
                bytes, ref offset, HealthState.CurrentSchemaVersion, ComponentName);
            return new HealthState
            {
                Current = SimStateBytes.ReadSingle(bytes, ref offset),
                Team = SimStateBytes.ReadByte(bytes, ref offset),
                MaxHealthAtCapture = SimStateBytes.ReadSingle(bytes, ref offset),
                DeathTick = SimStateBytes.ReadUInt64(bytes, ref offset),
                DespawnCommitTick = SimStateBytes.ReadUInt64(bytes, ref offset)
            };
        }
    }
}
