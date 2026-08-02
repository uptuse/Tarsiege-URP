namespace Tarsiege.Simulation
{
    /// <summary>
    /// The mutable state of one <c>EnergyPool</c>.
    ///
    /// <c>capacity</c> and <c>regenMultiplier</c> are captured even though both are authored public
    /// fields, because both are MUTATED AT RUNTIME by other components and neither is recoverable
    /// from anything else that is captured:
    ///
    /// * `PlayerMotor.ApplyArmor` (PlayerMotor.cs:241) writes `capacity` on every loadout change;
    /// * `PackController.ApplyPassive` (PackController.cs:99-101) writes `regenMultiplier` and adds
    ///   `_energyCapBonus` to `capacity`;
    /// * `PackController.Unequip` (PackController.cs:72-77) writes both back, and its fallback
    ///   branch subtracts the bonus rather than restoring the armor value — so after an
    ///   equip/unequip cycle `capacity` depends on the ORDER of the operations that produced it.
    ///
    /// A field whose value depends on the order of past events is by definition not configuration.
    /// Classifying it `SimConfig` would leave a rollback restoring a heavy-armor pool's value into
    /// a light-armor pool's capacity.
    ///
    /// <c>regenPerSecond</c>, <c>emptyRegenDelay</c> and <c>drainRegenDelay</c> ARE `SimConfig`:
    /// nothing in the tree writes them at runtime, and the two delays are converted to tick counts
    /// once at match start (see <c>EnergyPoolTuning</c> in ../components/EnergyPool.cs.proposed).
    /// </summary>
    public struct EnergyPoolState
    {
        public const ushort CurrentSchemaVersion = 1;

        /// <summary>Quantum for the §C6 DiagnosticStateDigest. 0.01 of one energy point.</summary>
        public const float DiagnosticQuantum = 0.01f;

        [SimField(SimFieldClass.SimState)] public float Value;
        [SimField(SimFieldClass.SimState)] public float Capacity;
        [SimField(SimFieldClass.SimState)] public float RegenMultiplier;

        /// <summary>
        /// Tick at which regen resumes. Replaces `_regenBlockedUntil`, a `Time.time`-based float
        /// (EnergyPool.cs:27,33,77,85 — all four §C9 SIM001 findings on the file).
        /// Zero means "not blocked": tick 0 is in the past for every tick that can observe it.
        /// </summary>




        [SimField(SimFieldClass.SimState)] public bool HasStepped;
        [SimField(SimFieldClass.SimState)] public ulong CurrentTick;

        [SimField(SimFieldClass.SimState)] public double UnmanagedAccumulatorSeconds;
        [SimField(SimFieldClass.SimState)] public ulong RegenBlockedUntilTick;

        /// <summary>
        /// Default construction is VALID and means "a drained, zero-capacity, regen-disabled pool".
        /// §C6 requires the behaviour to be defined; defining it as valid is the honest answer here
        /// because every field's zero is reachable in live play — a pool at zero energy on an armor
        /// whose `energyCapacity` is zero is inert, not corrupt. Contrast
        /// <c>GroundProbeState</c>, whose zero vector is not a normal and is rejected.
        /// </summary>
        public static EnergyPoolState Default => default;

        public StateValidationResult Validate()
        {
            if (!SimStateBytes.IsFinite(Value) ||
                !SimStateBytes.IsFinite(Capacity) ||
                !SimStateBytes.IsFinite(RegenMultiplier))
                return StateValidationResult.Invalid("energy.non_finite");
            if (Value < 0f) return StateValidationResult.Invalid("energy.negative_value");
            if (Capacity < 0f) return StateValidationResult.Invalid("energy.negative_capacity");
            if (RegenMultiplier < 0f)
                return StateValidationResult.Invalid("energy.negative_multiplier");
            if (!SimStateBytes.IsFinite(UnmanagedAccumulatorSeconds))
                return StateValidationResult.Invalid("energy.non_finite_accumulator");
            if (UnmanagedAccumulatorSeconds < 0.0)
                return StateValidationResult.Invalid("energy.negative_accumulator");

            // NOT enforced: Value <= Capacity. It looks like an invariant and is not one.
            // `PlayerMotor.ApplyArmor` lowers `capacity` without touching `Value`, so swapping from
            // heavy to light armor leaves a live, legitimate pool above capacity until the next
            // drain. Rejecting it here would make a real loadout change throw inside Restore.
            return StateValidationResult.Valid;
        }

        public void AppendExact(ref StateHashBuilder builder)
        {
            builder.AppendSingle(Value);
            builder.AppendSingle(Capacity);
            builder.AppendSingle(RegenMultiplier);
            builder.AppendUInt64(RegenBlockedUntilTick);
            builder.AppendUInt64(CurrentTick);
            builder.AppendByte(HasStepped ? (byte)1 : (byte)0);
            builder.AppendDouble(UnmanagedAccumulatorSeconds);
        }

        public void AppendDiagnostic(ref StateHashBuilder builder)
        {
            builder.AppendQuantized(Value, DiagnosticQuantum);
            builder.AppendQuantized(Capacity, DiagnosticQuantum);
            builder.AppendQuantized(RegenMultiplier, 0.001f);
            builder.AppendUInt64(RegenBlockedUntilTick);
            builder.AppendUInt64(CurrentTick);
            builder.AppendByte(HasStepped ? (byte)1 : (byte)0);
            builder.AppendQuantized(
                (float)UnmanagedAccumulatorSeconds, 0.000001f);
        }
    }

    public static class EnergyPoolStateCodec
    {
        public const string ComponentName = "EnergyPool";
        public const int ByteSize = SimStateBytes.HeaderSize + 4 + 4 + 4 + 8 + 8 + 1 + 8; // 39

public static byte[] Serialize(in EnergyPoolState state)
        {
            var bytes = new byte[ByteSize];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, EnergyPoolState.CurrentSchemaVersion);
            SimStateBytes.WriteSingle(bytes, ref offset, state.Value);
            SimStateBytes.WriteSingle(bytes, ref offset, state.Capacity);
            SimStateBytes.WriteSingle(bytes, ref offset, state.RegenMultiplier);
            SimStateBytes.WriteUInt64(bytes, ref offset, state.RegenBlockedUntilTick);

            SimStateBytes.WriteByte(
                bytes, ref offset, state.HasStepped ? (byte)1 : (byte)0);
            SimStateBytes.WriteUInt64(bytes, ref offset, state.CurrentTick);
            SimStateBytes.WriteDouble(
                bytes, ref offset, state.UnmanagedAccumulatorSeconds);
            SimStateBytes.RequireWritten(offset, ByteSize, ComponentName);
            return bytes;
        }

public static EnergyPoolState Deserialize(System.ReadOnlySpan<byte> bytes)
        {
            SimStateBytes.RequireLength(bytes, ByteSize, ComponentName);
            int offset = 0;
            SimStateBytes.ReadHeader(
                bytes, ref offset, EnergyPoolState.CurrentSchemaVersion, ComponentName);
            return new EnergyPoolState
            {
                Value = SimStateBytes.ReadSingle(bytes, ref offset),
                Capacity = SimStateBytes.ReadSingle(bytes, ref offset),
                RegenMultiplier = SimStateBytes.ReadSingle(bytes, ref offset),
                RegenBlockedUntilTick = SimStateBytes.ReadUInt64(bytes, ref offset),

                HasStepped = SimStateBytes.ReadByte(bytes, ref offset) != 0,
                CurrentTick = SimStateBytes.ReadUInt64(bytes, ref offset),
                UnmanagedAccumulatorSeconds =
                    SimStateBytes.ReadDouble(bytes, ref offset)
            };
        }
    }
}
