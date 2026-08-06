// C5 milestone 5. A projectile in flight is simulation state.
//
// Before this file, a projectile was a MonoBehaviour with an Update, a wall-clock lifetime
// and a Unity object identity — none of which survives a rollback, which is why a
// mispredicted rocket could not be un-fired.
//
// THE THREE THINGS THAT MAKE IT DETERMINISTIC, AND WHY EACH IS SHAPED THIS WAY:
//
//   1. TICK DEADLINES, NEVER WALL CLOCK. `Projectile.cs` counted down a float `life` in
//      Update. Two peers running at different frame rates burn it at different rates and
//      the projectile expires at different POSITIONS. ExpiryTick is an absolute tick, so
//      expiry is a comparison, not an accumulation, and a replayed tick re-derives it.
//   2. THE SAME QUANTIZATION EVERYTHING ELSE USES. Positions and velocities in
//      millimetres and millimetres-per-second, the encoding discipline
//      SimulationEventPayloads already states verbatim ("positions in millimetres, damage
//      and score in integer centi-units — so a payload digest never differs across
//      peers"). A float field would put a peer-dependent bit pattern straight into the
//      exact hash.
//   3. IDENTITY FROM DERIVATION, NOT ALLOCATION. The entity id is
//      ProjectileEventIdentity.DeriveProjectile(shooter, commandSequence, pelletIndex) —
//      bit-50 spawned namespace, replay-stable. SimulationSpawnedEntityIds' own doc
//      comment reserves this: "C4: pack deployables; C5 adopts the same discipline for
//      projectiles."
//
// WHAT THIS FILE IS NOT: the flight integrator, the sweep, or the impact resolution.
// `Projectile.cs` keeps its physics and is driven by `ProjectileSystem` at
// SimStage.ProjectilesAndCollisions. This is the state that survives the rollback it is
// driven through.
//
// ONE ExpiryTick, NOT A FUSE TICK AND A DIE TICK — and it is a preservation, not a
// simplification. The pre-C5 Update took the IDENTICAL action on both deadlines:
// `Detonate(transform.position, null, Vector3.up)` at Projectile.cs:113-121, for the fuse
// and for the lifetime alike. Whichever came first won, and the other was never reached.
// One absolute tick holding the earlier of the two reproduces that exactly, and adding a
// second tick field would put a value in the protocol surface that no branch reads.

using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// One projectile in flight. Mirrors <see cref="PlayerMovementState"/>'s shape
    /// deliberately — same header, same Validate/AppendExact/AppendDiagnostic trio, same
    /// codec conventions — so the layout clause added by the R19 widening needs no
    /// per-type special casing.
    /// </summary>
    public struct ProjectileState
    {
        public const ushort CurrentSchemaVersion = 1;

        /// <summary>
        /// 1 mm. Positions are integers of this unit, so two peers integrating the same
        /// flight cannot differ by a float's last bit — the difference either rounds away
        /// or is a real divergence worth reporting.
        /// </summary>
        public const int PositionQuantumMillimetres = 1;

        /// <summary>Diagnostic-hash tolerance for derived readouts. Matches the health/energy precedent.</summary>
        public const float DiagnosticQuantum = 0.01f;

        /// <summary>Who fired it. Damage attribution and friendly fire both read this, never the flight path.</summary>
        [SimField(SimFieldClass.SimState)] public ulong ShooterEntity;

        /// <summary>
        /// The firing command's sequence. It is NOT decoration: it is the action-stream
        /// sequence every event this projectile causes will carry
        /// (<see cref="ProjectileEventIdentity.ImpactStream"/>), so it must survive a
        /// rollback or the impact after a replay lands under a different key than the
        /// impact before it.
        /// </summary>
        [SimField(SimFieldClass.SimState)] public ulong LaunchSequence;

        /// <summary>Sub-munition index. Eight pellets from one command are eight entities and eight distinct ids.</summary>
        [SimField(SimFieldClass.SimState)] public ushort PelletIndex;

        /// <summary>The weapon's protocol id (<see cref="WeaponTypeIds"/>). Content, so damage/radius are looked up, never carried.</summary>
        [SimField(SimFieldClass.SimState)] public uint WeaponContentId;

        [SimField(SimFieldClass.SimState)] public int PositionXMillimetres;
        [SimField(SimFieldClass.SimState)] public int PositionYMillimetres;
        [SimField(SimFieldClass.SimState)] public int PositionZMillimetres;

        [SimField(SimFieldClass.SimState)] public int VelocityXMillimetresPerSecond;
        [SimField(SimFieldClass.SimState)] public int VelocityYMillimetresPerSecond;
        [SimField(SimFieldClass.SimState)] public int VelocityZMillimetresPerSecond;

        /// <summary>The tick it was created on. Its age is a subtraction, never a counter.</summary>
        [SimField(SimFieldClass.SimState)] public ulong SpawnTick;

        /// <summary>
        /// Absolute tick at which it expires unhit. Zero means "no timeout" (a satchel
        /// waiting for its detonator), which is a real state and not a missing value.
        /// </summary>
        [SimField(SimFieldClass.SimState)] public ulong ExpiryTick;

        /// <summary>
        /// Whether it has already resolved an impact. A projectile that sweeps into two
        /// colliders in one tick must damage once; without this, a replay that re-enters
        /// after the impact could resolve the second hit as if it were the first.
        /// </summary>
        [SimField(SimFieldClass.SimState)] public bool ImpactResolved;

        public static ProjectileState Default => default;

        /// <summary>
        /// [C6] The launch factory. The tick conversion happens ONCE, HERE, and never
        /// again — which is the whole reason this has a home instead of being a rule in a
        /// document nobody applies.
        ///
        /// <para>A weapon authors its lifetime in SECONDS (a float on the content asset).
        /// The simulation counts TICKS. Converting per-frame, or per-peer, is how two
        /// peers disagree about the tick a rocket expires on: the float is content, the
        /// tick is protocol, and the conversion is a rounding decision that must be made
        /// exactly once and then be part of the captured state.</para>
        ///
        /// <para><b>Round half away from zero</b>, not banker's rounding and not
        /// truncation. Truncation makes a 2.0 s fuse at 60 Hz expire one tick early after
        /// any float representation error; banker's rounding makes the result depend on
        /// whether the half-tick landed on an even boundary, which is a coin flip no
        /// reader expects. Half-away is the arithmetic a human predicts from the authored
        /// number, and predictability is the property that matters for content.</para>
        ///
        /// <para><paramref name="spawnTick"/> is the EXECUTING tick, which the caller reads
        /// from <c>SimContext.Time.Tick</c> and never from the host's committed
        /// <c>CurrentTick</c>: <c>SimulationHost.Advance</c> commits <c>_tick</c> only
        /// after the whole pipeline succeeds, so during execution the committed value is
        /// the PREVIOUS tick.</para>
        /// </summary>
        public static ProjectileState FromLaunch(
            EntityId shooter,
            ulong commandSequence,
            ushort pelletIndex,
            uint weaponContentId,
            SimVec3 origin,
            SimVec3 velocity,
            SimTick spawnTick,
            double lifetimeSeconds,
            ushort tickRate)
        {
            if (tickRate == 0) throw new ArgumentOutOfRangeException(nameof(tickRate));

            ulong expiry = 0UL;
            if (lifetimeSeconds > 0d)
            {
                double ticks = lifetimeSeconds * tickRate;
                // Round half away from zero, in integer arithmetic, with no Math.Round
                // dependency: floor(x + 0.5) for the non-negative domain this has.
                var whole = (ulong)(ticks + 0.5d);
                if (whole == 0UL) whole = 1UL;      // a positive lifetime is never zero ticks
                expiry = spawnTick.Value + whole;
            }

            return new ProjectileState
            {
                ShooterEntity = shooter.Value,
                LaunchSequence = commandSequence,
                PelletIndex = pelletIndex,
                WeaponContentId = weaponContentId,
                PositionXMillimetres = ToMillimetres(origin.X),
                PositionYMillimetres = ToMillimetres(origin.Y),
                PositionZMillimetres = ToMillimetres(origin.Z),
                VelocityXMillimetresPerSecond = ToMillimetres(velocity.X),
                VelocityYMillimetresPerSecond = ToMillimetres(velocity.Y),
                VelocityZMillimetresPerSecond = ToMillimetres(velocity.Z),
                SpawnTick = spawnTick.Value,
                ExpiryTick = expiry,
                ImpactResolved = false
            };
        }

        /// <summary>
        /// Metres to millimetres, round half away from zero. The one conversion used by
        /// launch, by the integrator's write-back and by every test, so a position can
        /// never be quantized two different ways on two peers.
        /// </summary>
        public static int ToMillimetres(float metres) =>
            (int)(metres * 1000f + (metres >= 0f ? 0.5f : -0.5f));

        /// <summary>Millimetres back to metres. Presentation and the sweep read through here.</summary>
        public static float ToMetres(int millimetres) => millimetres * 0.001f;

        /// <summary>
        /// Advance one authoritative tick of ballistic flight: gravity into velocity, then
        /// velocity into position, both in integer millimetres.
        ///
        /// <para>The order is the pre-C5 order (<c>Projectile.Update</c> applied gravity
        /// before the sweep step), and the arithmetic is done in <c>double</c> and rounded
        /// half away from zero, so two peers integrating the same state produce the same
        /// integers rather than two float bit patterns that agree to within an epsilon.</para>
        ///
        /// <para>Position is NOT written by the caller's transform. The transform mirrors
        /// this state for presentation and for the sweep query; the integers are the
        /// authority, which is what makes a restore total.</para>
        /// </summary>
        public void Integrate(double gravityMetresPerSecondSquared, double tickSeconds)
        {
            if (tickSeconds <= 0d) throw new ArgumentOutOfRangeException(nameof(tickSeconds));

            VelocityYMillimetresPerSecond -= RoundHalfAway(
                gravityMetresPerSecondSquared * tickSeconds * 1000d);

            PositionXMillimetres += RoundHalfAway(VelocityXMillimetresPerSecond * tickSeconds);
            PositionYMillimetres += RoundHalfAway(VelocityYMillimetresPerSecond * tickSeconds);
            PositionZMillimetres += RoundHalfAway(VelocityZMillimetresPerSecond * tickSeconds);
        }

        /// <summary>
        /// True when <paramref name="tick"/> has reached this projectile's absolute
        /// deadline. A comparison, never an accumulation — which is the whole reason
        /// <see cref="ExpiryTick"/> is absolute.
        /// </summary>
        public bool HasExpired(SimTick tick) =>
            ExpiryTick != 0UL && tick.Value >= ExpiryTick;

        static int RoundHalfAway(double value) =>
            value >= 0d ? (int)(value + 0.5d) : (int)(value - 0.5d);

        public StateValidationResult Validate()
        {
            if (ShooterEntity == 0UL)
                return StateValidationResult.Invalid("projectile.zero_shooter");
            if (LaunchSequence == 0UL)
                // Zero is the "every server event is one key" defect SimulationEventStream
                // exists to make unrepresentable; a projectile carrying it would produce
                // impact events that all collide.
                return StateValidationResult.Invalid("projectile.zero_launch_sequence");
            if (WeaponContentId == 0U)
                return StateValidationResult.Invalid("projectile.zero_weapon_content");
            if (ExpiryTick != 0UL && ExpiryTick < SpawnTick)
                return StateValidationResult.Invalid("projectile.expiry_before_spawn");
            return StateValidationResult.Valid;
        }

        public void AppendExact(ref StateHashBuilder builder)
        {
            builder.AppendUInt64(ShooterEntity);
            builder.AppendUInt64(LaunchSequence);
            builder.AppendUInt16(PelletIndex);
            builder.AppendUInt32(WeaponContentId);
            builder.AppendInt32(PositionXMillimetres);
            builder.AppendInt32(PositionYMillimetres);
            builder.AppendInt32(PositionZMillimetres);
            builder.AppendInt32(VelocityXMillimetresPerSecond);
            builder.AppendInt32(VelocityYMillimetresPerSecond);
            builder.AppendInt32(VelocityZMillimetresPerSecond);
            builder.AppendUInt64(SpawnTick);
            builder.AppendUInt64(ExpiryTick);
            builder.AppendByte(ImpactResolved ? (byte)1 : (byte)0);
        }

        /// <summary>
        /// Position and identity only. The diagnostic hash answers "are we looking at the
        /// same world" — velocity and the impact latch are exact-hash concerns, and
        /// including them would make a one-tick-stale comparison read as a divergence.
        /// </summary>
        public void AppendDiagnostic(ref StateHashBuilder builder)
        {
            builder.AppendUInt64(ShooterEntity);
            builder.AppendUInt64(LaunchSequence);
            builder.AppendInt32(PositionXMillimetres);
            builder.AppendInt32(PositionYMillimetres);
            builder.AppendInt32(PositionZMillimetres);
        }
    }

    public static class ProjectileStateCodec
    {
        public const string ComponentName = "Projectile";

        /// <summary>
        /// A LITERAL. header 2 + shooter 8 + launchSequence 8 + pellet 2 + weapon 4
        /// + position 12 + velocity 12 + spawnTick 8 + expiryTick 8 + impactResolved 1 = 65.
        ///
        /// <para>CORRECTED R23bis §3: this was pre-declared as the additive expression, on
        /// the reasoning that the arithmetic should be checkable by eye. It is — and an
        /// expression is also UNUSABLE by the rule that checks it, because R19's
        /// size-arithmetic comparison is shell arithmetic and aborts on a non-integer with
        /// "integer expression expected", silently ungoverning the struct. HealthState
        /// shipped that way in milestone 1a and went unchecked for four milestones. The
        /// gate now refuses a non-literal size const by name (fixture
        /// rule-6s-state-struct-size-not-literal), so this atom lands as 65.</para>
        /// </summary>
        public const int ByteSize = 65;

        public static byte[] Serialize(in ProjectileState state)
        {
            var bytes = new byte[ByteSize];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, ProjectileState.CurrentSchemaVersion);
            SimStateBytes.WriteUInt64(bytes, ref offset, state.ShooterEntity);
            SimStateBytes.WriteUInt64(bytes, ref offset, state.LaunchSequence);
            SimStateBytes.WriteUInt16(bytes, ref offset, state.PelletIndex);
            SimStateBytes.WriteUInt32(bytes, ref offset, state.WeaponContentId);
            SimStateBytes.WriteInt32(bytes, ref offset, state.PositionXMillimetres);
            SimStateBytes.WriteInt32(bytes, ref offset, state.PositionYMillimetres);
            SimStateBytes.WriteInt32(bytes, ref offset, state.PositionZMillimetres);
            SimStateBytes.WriteInt32(bytes, ref offset, state.VelocityXMillimetresPerSecond);
            SimStateBytes.WriteInt32(bytes, ref offset, state.VelocityYMillimetresPerSecond);
            SimStateBytes.WriteInt32(bytes, ref offset, state.VelocityZMillimetresPerSecond);
            SimStateBytes.WriteUInt64(bytes, ref offset, state.SpawnTick);
            SimStateBytes.WriteUInt64(bytes, ref offset, state.ExpiryTick);
            SimStateBytes.WriteByte(bytes, ref offset, state.ImpactResolved ? (byte)1 : (byte)0);
            SimStateBytes.RequireWritten(offset, ByteSize, ComponentName);
            return bytes;
        }

        public static ProjectileState Deserialize(System.ReadOnlySpan<byte> bytes)
        {
            SimStateBytes.RequireLength(bytes, ByteSize, ComponentName);
            int offset = 0;
            SimStateBytes.ReadHeader(
                bytes, ref offset, ProjectileState.CurrentSchemaVersion, ComponentName);
            return new ProjectileState
            {
                ShooterEntity = SimStateBytes.ReadUInt64(bytes, ref offset),
                LaunchSequence = SimStateBytes.ReadUInt64(bytes, ref offset),
                PelletIndex = SimStateBytes.ReadUInt16(bytes, ref offset),
                WeaponContentId = SimStateBytes.ReadUInt32(bytes, ref offset),
                PositionXMillimetres = SimStateBytes.ReadInt32(bytes, ref offset),
                PositionYMillimetres = SimStateBytes.ReadInt32(bytes, ref offset),
                PositionZMillimetres = SimStateBytes.ReadInt32(bytes, ref offset),
                VelocityXMillimetresPerSecond = SimStateBytes.ReadInt32(bytes, ref offset),
                VelocityYMillimetresPerSecond = SimStateBytes.ReadInt32(bytes, ref offset),
                VelocityZMillimetresPerSecond = SimStateBytes.ReadInt32(bytes, ref offset),
                SpawnTick = SimStateBytes.ReadUInt64(bytes, ref offset),
                ExpiryTick = SimStateBytes.ReadUInt64(bytes, ref offset),
                ImpactResolved = SimStateBytes.ReadByte(bytes, ref offset) == 1
            };
        }
    }
}
