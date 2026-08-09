using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Networking
{
    /// <summary>
    /// One tick of the divergence record: the three hashes' worth of identity plus the typed
    /// values §C13 needs to make a mismatch diagnosable.
    /// </summary>
    /// <remarks>
    /// Typed values, not just digests. §C13 requires a correction to carry <i>"state-hash
    /// mismatch <b>by component</b>"</i> and §C6 requires <i>"the first differing component
    /// and its typed error values"</i>. A file of bare hashes tells you the run diverged and
    /// nothing you can act on.
    /// </remarks>
    public readonly struct DivergenceTickRecord
    {
        public readonly int Tick;
        public readonly ulong ExactStateHash;
        public readonly ulong DiagnosticStateDigest;
        public readonly ulong[] ComponentDigests;
        public readonly ulong[] ComponentExactDigests;
        public readonly Vector3 Position;
        public readonly Vector3 Velocity;
        public readonly bool Attached;
        public readonly bool Skiing;
        public readonly bool Jetting;
        public readonly bool Grounded;
        public readonly float GroundAngle;

        public DivergenceTickRecord(
            int tick, ulong exactStateHash, ulong diagnosticStateDigest,
            ulong[] componentDigests, ulong[] componentExactDigests,
            Vector3 position, Vector3 velocity,
            bool attached, bool skiing, bool jetting, bool grounded, float groundAngle)
        {
            Tick = tick;
            ExactStateHash = exactStateHash;
            DiagnosticStateDigest = diagnosticStateDigest;
            ComponentDigests = componentDigests;
            ComponentExactDigests = componentExactDigests;
            Position = position;
            Velocity = velocity;
            Attached = attached;
            Skiing = skiing;
            Jetting = jetting;
            Grounded = grounded;
            GroundAngle = groundAngle;
        }
    }

    /// <summary>The outcome of one golden-course run.</summary>
    public sealed class DivergenceRun
    {
        public IReadOnlyList<DivergenceTickRecord> Records { get; }
        public ComponentTypeId[] ComponentTypes { get; }
        public ushort[] SchemaVersions { get; }
        public ulong LayoutFingerprint { get; }
        public byte[] State0Blob { get; }
        public string State0Sha256 { get; }
        public bool State0WasRestored { get; }
        public int SkiTicks { get; }

        public DivergenceRun(
            IReadOnlyList<DivergenceTickRecord> records,
            ComponentTypeId[] componentTypes,
            ushort[] schemaVersions,
            ulong layoutFingerprint,
            byte[] state0Blob,
            string state0Sha256,
            bool state0WasRestored,
            int skiTicks)
        {
            Records = records;
            ComponentTypes = componentTypes;
            SchemaVersions = schemaVersions;
            LayoutFingerprint = layoutFingerprint;
            State0Blob = state0Blob;
            State0Sha256 = state0Sha256;
            State0WasRestored = state0WasRestored;
            SkiTicks = skiTicks;
        }
    }

    /// <summary>
    /// Drives <see cref="GoldenCourse"/> down the reference ramp and records the per-tick
    /// state. The same object is used by both divergence processes and by the in-process
    /// self-reproducibility gate, which is the point: a harness whose two processes run
    /// different code measures the harness.
    /// </summary>
    /// <remarks>
    /// <para>
    /// SCOPE, STATED HONESTLY. This is one avatar on static geometry. §C10 says isolated
    /// <c>PhysicsScene</c> fixtures are scaffolding and that shared-scene scenarios with
    /// multiple avatars and projectiles are required — this runner is neither an isolated
    /// <c>PhysicsScene</c> (it uses the default scene, because <c>GroundProbe</c> issues
    /// static <c>Physics</c> casts that only ever hit that one) nor a shared-scene scenario.
    /// It is the contract-2 <i>machinery</i> and its first measurement, which is exactly what
    /// the C6 mandate asks for; widening the scenario is B2's job and is where the number
    /// gets its second, harder reading.
    /// </para>
    /// <para>
    /// WHY IT BUILDS ITS OWN RAMP. Scripted rather than recorded, so the harness carries no
    /// asset dependency beyond the real Light armour, and so the geometry is the attachment
    /// sensitivity probe's — §4.2's whole reason for unifying the course is that the
    /// divergence envelope must be comparable to that probe. That equality holds exactly at
    /// ONE LAP (960 ticks); a longer run gets a bigger hill and is its own experiment, within
    /// a measured 0.0001 m of the probe's over the first lap. See
    /// <see cref="GoldenCourse.RampLengthFor"/>.
    /// </para>
    /// </remarks>
    public sealed class DivergenceCourseRunner : IDisposable
    {
        GameObject _ramp;
        GameObject _avatar;

        /// <summary>Creates the reference ramp. The caller must let one frame pass before running.</summary>
        /// <remarks>
        /// One frame, not zero. A collider created this frame is not yet in the broadphase, and
        /// a <c>SphereCast</c> against it returns nothing — which reads as "the avatar
        /// free-fell the whole course", the false green <see cref="GoldenCourse.SurfaceY"/>'s
        /// remarks describe from the other direction.
        /// </remarks>
        public void BuildRamp() => BuildRamp(GoldenCourse.TickCount);

        /// <summary>Creates a ramp long enough to hold <paramref name="tickCount"/> ticks of skiing.</summary>
        public void BuildRamp(int tickCount)
        {
            if (_ramp != null) return;
            _ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _ramp.name = "DivergenceRamp";
            _ramp.transform.localScale =
                new Vector3(GoldenCourse.RampWidthFor(tickCount), GoldenCourse.RampThickness,
                            GoldenCourse.RampLengthFor(tickCount));
            _ramp.transform.rotation = Quaternion.Euler(GoldenCourse.RampAngleDegrees, 0f, 0f);
            _ramp.transform.position = Vector3.zero;
            _ramp.layer = GameLayers.Terrain;
        }

        public static Vector3 StartPosition() =>
            new Vector3(0f, GoldenCourse.StartY, GoldenCourse.StartZ);

        /// <summary>
        /// Runs the whole course and returns the per-tick record.
        /// </summary>
        /// <param name="state0">
        /// When non-null, the tick-0 aggregate to restore before the first tick — the other
        /// process's <c>CaptureAll</c>. When null, this process captures its own and reports
        /// it on <see cref="DivergenceRun.State0Blob"/>.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// The ramp was never built, the armour asset is missing, the adapter layout does not
        /// match the supplied blob, or the course never entered the ski state. The last one is
        /// the probe's own false-green guard, promoted to a refusal: a course that never
        /// attaches produces a clean sweep of zeroes that reads exactly like robustness.
        /// </exception>
        public DivergenceRun Execute(byte[] state0) => Execute(state0, GoldenCourse.TickCount);

        /// <summary>Runs <paramref name="tickCount"/> ticks, repeating the course when it is longer than one lap.</summary>
        public DivergenceRun Execute(byte[] state0, int tickCount)
        {
            if (tickCount <= 0)
                throw new ArgumentOutOfRangeException(nameof(tickCount), tickCount, "a run of no ticks measures nothing");
            if (_ramp == null)
                throw new InvalidOperationException(
                    "BuildRamp() was never called, so the avatar would free-fall for the whole course.");

            ArmorDefinition armor = Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + "Light");
            if (armor == null)
                throw new InvalidOperationException(
                    "Light armour asset missing at " + TarsiegePaths.ArmorDir + "Light — run ForgeGameAssets.");

            Vector3 start = StartPosition();
            _avatar = new GameObject("DivergenceAvatar") { layer = GameLayers.Player };
            _avatar.transform.position = start;
            _avatar.AddComponent<CharacterController>();
            GroundProbe probe = _avatar.AddComponent<GroundProbe>();
            probe.BindWorldQuery(new OfflineWorldQuery());
            EnergyPool energy = _avatar.AddComponent<EnergyPool>();
            _avatar.AddComponent<Health>();
            _avatar.AddComponent<AmmoInventory>();
            _avatar.AddComponent<WeaponController>();
            _avatar.AddComponent<PackController>();
            PlayerMotor motor = _avatar.AddComponent<PlayerMotor>();
            motor.ApplyArmor(armor);
            motor.enableRenderInterpolation = false;
            energy.SetFull(); // capacity changed after Awake

            AvatarStateAdapterSet adapters = AvatarStateAdapterSet.Build(_avatar);
            ComposedStateAdapterRegistry registry = adapters.Registry;
            ComponentTypeId[] componentTypes = registry.ComponentTypes();
            var schemaVersions = new ushort[adapters.Adapters.Count];
            for (int i = 0; i < schemaVersions.Length; i++)
                schemaVersions[i] = adapters.Adapters[i].SchemaVersion;

            motor.Teleport(start, Vector3.zero); // clears _attached and _reattachTimer
            Physics.SyncTransforms();

            bool restored = false;
            byte[] blob;
            if (state0 != null)
            {
                DivergenceState0 decoded;
                string error;
                if (!DivergenceState0Codec.TryDecode(state0, out decoded, out error))
                    throw new InvalidOperationException("state0 blob refused: " + error);
                if (!DivergenceState0Codec.Matches(decoded, componentTypes, schemaVersions, out error))
                    throw new InvalidOperationException("state0 layout refused: " + error + ". " +
                                                        adapters.DescribeLayout());
                registry.RestoreAll(DivergenceState0Codec.Payloads(decoded));
                Physics.SyncTransforms();
                restored = true;
                blob = state0;
            }
            else
            {
                blob = DivergenceState0Codec.Encode(
                    componentTypes, schemaVersions, registry.CaptureAll(),
                    registry.ExactStateHash(), SimulationProtocol.Version);
            }

            var records = new List<DivergenceTickRecord>(tickCount);
            int skiTicks = 0;
            float dt = GoldenCourse.TickDeltaSeconds;

            // A tight loop with no yields: the course must not straddle a frame, or
            // PlayerMotor.Update would insert accumulator ticks nobody scripted.
            for (int tick = 0; tick < tickCount; tick++)
            {
                GoldenCourseCommand command = GoldenCourse.CommandAtRepeating(tick);
                motor.moveInput = new Vector2(command.MoveX, command.MoveZ);
                motor.spaceHeld = command.Space;
                motor.skiHeld = command.Ski;
                motor.Tick(dt);

                if (motor.Skiing) skiTicks++;
                records.Add(new DivergenceTickRecord(
                    tick,
                    registry.ExactStateHash(),
                    registry.DiagnosticStateDigest(),
                    registry.PerComponentDiagnosticDigests(),
                    registry.PerComponentExactDigests(),
                    motor.transform.position,
                    motor.Velocity,
                    motor.Attached,
                    motor.Skiing,
                    motor.Jetting,
                    probe.Grounded,
                    probe.GroundAngle));
            }

            if (skiTicks == 0)
                throw new InvalidOperationException(
                    "the course never entered the ski state, so this run exercised nothing. " +
                    "Two identical free-falls match trivially and would read as a clean divergence result.");

            return new DivergenceRun(
                records, componentTypes, schemaVersions, adapters.LayoutFingerprint,
                blob, DivergenceState0File.Sha256Hex(blob), restored, skiTicks);
        }

        public void Dispose()
        {
            if (_avatar != null) UnityEngine.Object.DestroyImmediate(_avatar);
            _avatar = null;
            if (_ramp != null) UnityEngine.Object.DestroyImmediate(_ramp);
            _ramp = null;
        }

        // ── the on-disk record ─────────────────────────────────────────────────────

        /// <summary>
        /// Formats the run as NDJSON, one line per tick plus a header and a footer.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is a SEPARATE file from the session trace, and that is a deliberate deviation
        /// from the execution map's §4.2 sentence <i>"emitted through the existing NdjsonTrace
        /// (schema version bump required — TarsiegeProtocol.TraceSchemaVersion)"</i>. The
        /// formatter is reused — every line below goes through <see cref="NdjsonTrace.Line"/>,
        /// so the invariant-culture and field-order guarantees hold — but the stream is its
        /// own. Bumping <c>TraceSchemaVersion</c> would break <c>smoke-two-process.sh</c>'s
        /// <c>.trace_schema == 1</c> assertion and the B1 validators, i.e. it would spend
        /// three landed, passing gates on a diagnostic file that never crosses the wire. The
        /// map is decomposition, never authority; §C10 and §C13 say nothing about which file
        /// the record lands in.
        /// </para>
        /// <para>
        /// Fixed field order, invariant culture, one object per line: two runs that agree
        /// produce byte-identical lines, which is what makes <c>diff</c> a first-order
        /// diagnostic before the analyzer runs at all.
        /// </para>
        /// </remarks>
        public static string FormatNdjson(DivergenceRun run, string processLabel)
        {
            if (run == null) throw new ArgumentNullException(nameof(run));

            var text = new StringBuilder(run.Records.Count * 220);
            var componentIds = new StringBuilder();
            for (int i = 0; i < run.ComponentTypes.Length; i++)
            {
                if (i > 0) componentIds.Append(',');
                componentIds.Append(run.ComponentTypes[i].Value.ToString(CultureInfo.InvariantCulture));
            }

            text.Append(NdjsonTrace.Line(0d, "div_run_start",
                ("format", 1),
                ("process", processLabel),
                ("protocol_version", (int)SimulationProtocol.Version),
                ("course_ticks", run.Records.Count),
                ("course_lap_ticks", GoldenCourse.TickCount),
                ("course_dt", GoldenCourse.TickDeltaSeconds),
                ("layout_fingerprint", run.LayoutFingerprint.ToString("x16", CultureInfo.InvariantCulture)),
                ("component_count", run.ComponentTypes.Length),
                ("component_ids", componentIds.ToString()),
                ("state0_sha256", run.State0Sha256),
                ("state0_restored", run.State0WasRestored)));
            text.Append('\n');

            for (int i = 0; i < run.Records.Count; i++)
            {
                DivergenceTickRecord r = run.Records[i];
                var digests = new StringBuilder();
                for (int c = 0; c < r.ComponentDigests.Length; c++)
                {
                    if (c > 0) digests.Append(',');
                    digests.Append(r.ComponentDigests[c].ToString("x16", CultureInfo.InvariantCulture));
                }
                var exactDigests = new StringBuilder();
                for (int c = 0; c < r.ComponentExactDigests.Length; c++)
                {
                    if (c > 0) exactDigests.Append(',');
                    exactDigests.Append(r.ComponentExactDigests[c].ToString("x16", CultureInfo.InvariantCulture));
                }

                text.Append(NdjsonTrace.Line(r.Tick * (double)GoldenCourse.TickDeltaSeconds, "div_tick",
                    ("tick", r.Tick),
                    ("exact", r.ExactStateHash.ToString("x16", CultureInfo.InvariantCulture)),
                    ("digest", r.DiagnosticStateDigest.ToString("x16", CultureInfo.InvariantCulture)),
                    ("components", digests.ToString()),
                    ("components_exact", exactDigests.ToString()),
                    ("px", r.Position.x), ("py", r.Position.y), ("pz", r.Position.z),
                    ("vx", r.Velocity.x), ("vy", r.Velocity.y), ("vz", r.Velocity.z),
                    ("attached", r.Attached),
                    ("skiing", r.Skiing),
                    ("jetting", r.Jetting),
                    ("grounded", r.Grounded),
                    ("ground_angle", r.GroundAngle)));
                text.Append('\n');
            }

            text.Append(NdjsonTrace.Line(
                run.Records.Count * (double)GoldenCourse.TickDeltaSeconds, "div_run_end",
                ("process", processLabel),
                ("ticks", run.Records.Count),
                ("ski_ticks", run.SkiTicks),
                ("dt", GoldenCourse.TickDeltaSeconds)));
            text.Append('\n');
            return text.ToString();
        }
    }
}
