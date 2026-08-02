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
        public const ushort CurrentSchemaVersion = 1;
        public const float DiagnosticQuantum = 0.01f;

        [SimField(SimFieldClass.SimState)] public float Current;
        [SimField(SimFieldClass.SimState)] public byte Team;

        /// <summary>
        /// The `maxHealth` in force when this state was captured. Compared on restore, never
        /// written back — writing it back would let a rollback silently re-tune an armor.
        /// </summary>
        [SimField(SimFieldClass.SimConfig)] public float MaxHealthAtCapture;

        /// <summary>
        /// Default construction is VALID and means "a dead, zero-max, neutral-team object".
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
            return StateValidationResult.Valid;
        }

        public void AppendExact(ref StateHashBuilder builder)
        {
            builder.AppendSingle(Current);
            builder.AppendByte(Team);
        }

        public void AppendDiagnostic(ref StateHashBuilder builder)
        {
            builder.AppendQuantized(Current, DiagnosticQuantum);
            builder.AppendByte(Team);
        }
    }

    public static class HealthStateCodec
    {
        public const string ComponentName = "Health";
        public const int ByteSize = SimStateBytes.HeaderSize + 4 + 1 + 4; // 11

        public static byte[] Serialize(in HealthState state)
        {
            var bytes = new byte[ByteSize];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, HealthState.CurrentSchemaVersion);
            SimStateBytes.WriteSingle(bytes, ref offset, state.Current);
            SimStateBytes.WriteByte(bytes, ref offset, state.Team);
            SimStateBytes.WriteSingle(bytes, ref offset, state.MaxHealthAtCapture);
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
                MaxHealthAtCapture = SimStateBytes.ReadSingle(bytes, ref offset)
            };
        }
    }
}
