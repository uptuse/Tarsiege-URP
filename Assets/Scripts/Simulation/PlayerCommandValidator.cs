using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// How far either side of the server's current tick a command may claim to belong.
    ///
    /// <para>EXPRESSED IN TICKS. The pre-D-1 acceptance test was sequence ordering plus a 250 ms
    /// wall-clock timeout evaluated against <c>Time.realtimeSinceStartupAsDouble</c>. A window in
    /// wall-clock seconds is not merely imprecise here — it is circular, because the clock it
    /// measures is the thing under test, and it is unavailable to this assembly at all (A2-001
    /// forbids <c>Time.</c> inside Assets/Scripts/Simulation; Tools/boundary/a2/forbidden-apis.tsv,
    /// id TIME).</para>
    /// </summary>
    public readonly struct CommandAcceptanceWindow
    {
        /// <summary>
        /// Ticks AHEAD of the server a command may claim.
        ///
        /// <para><b>MEASURED AND RETUNED AT D-3 M2 (8 → 12).</b> This was PROPOSED-UNMEASURED
        /// through D-1 and D-2; the distribution D-1 made measurable and D-2 put a
        /// <c>delta</c> field on now exists, across two independent full B1 matrices.</para>
        ///
        /// <para><b>THE ACCEPTED-COMMAND p99 IS THE WRONG NUMBER, and reading it is how a window
        /// certifies itself.</b> Prereg P3 measured the positive delta of ACCEPTED commands. That
        /// population is RIGHT-CENSORED AT THIS VERY FIELD: a command past the window is rejected
        /// as <c>command_future</c> and never joins the accepted set, so the estimator cannot
        /// report a value above the bound it is measuring. Measured that way every condition of
        /// both matrices reads a reassuring 7–8 — the window, echoed back. The uncensored
        /// population is <i>accepted + the <c>command_future</c>-rejected tail</i>, and it says:
        /// p99 <b>9–10</b> under impairment, observed max <b>11</b>, with 23 719 commands refused
        /// as <c>command_future</c> across matrix 1 alone.</para>
        ///
        /// <para><b>12 IS THE FIRST VALUE STRICTLY ABOVE THE OBSERVED MAX</b> — measured with one
        /// tick of margin rather than rounded to a comfortable number, and it makes the window
        /// symmetric with <see cref="StaleTicks"/>. The cost is bounded and checked, not assumed:
        /// <see cref="SpanTicks"/> becomes 25, still far inside
        /// <see cref="PlayerCommandValidator.DedupWindowBits"/> = 64, and the constructor refuses
        /// a window it cannot cover. It does widen the window an attacker may sit in — by four
        /// ticks, 67 ms, against per-client rate and byte budgets that are unchanged and are what
        /// actually bound the abuse.</para>
        ///
        /// <para>Ruling: <c>docs/proposed/phase-d-prediction/BUNDLE_PLAN.md</c> §2 / OQ-3.
        /// Artifacts: <c>Artifacts/d-2-5-b1-matrix-full/p3-delta.json</c> and
        /// <c>Artifacts/d-2-5-b1-matrix-full-r2/analysis.json</c>. <b>The impaired-150 shutout is
        /// NOT what this fixes</b> — that is a <c>command_stale</c> population, and D-3's answer
        /// to it is the history's degraded state, not a wider future window.</para>
        /// </summary>
        [SimField(SimFieldClass.SimConfig)]
        public readonly byte FutureTicks;

        /// <summary>Ticks BEHIND. Derived: §C2 "Max accepted rewind | 12 ticks (200 ms)".</summary>
        [SimField(SimFieldClass.SimConfig)]
        public readonly byte StaleTicks;

        public CommandAcceptanceWindow(byte futureTicks, byte staleTicks)
        {
            FutureTicks = futureTicks;
            StaleTicks = staleTicks;
        }

        /// <summary>
        /// §C2-derived where §C2 speaks, PROPOSED-UNMEASURED where it does not.
        ///
        /// <para>StaleTicks is 12 and not 16: §C2 lists BOTH "Max rollback depth | 16" and "Max
        /// accepted rewind | 12", and they are different quantities. Rollback depth is how far
        /// the OWNER may replay its own prediction; accepted rewind is how far the SERVER will
        /// reach back to apply someone's input. Taking the larger would let a command land
        /// outside the window the rest of the design budgets for.</para>
        /// </summary>
        /// <para><b>ZERO PROTOCOL ATOMS, VERIFIED RATHER THAN ASSUMED.</b> These are literals in
        /// an expression inside a static PROPERTY, not <c>const</c> declarations, and
        /// <c>protocol_surface()</c> emits only CONST / ENUM / FIELD / message rows. D-3 M2
        /// changed 8 → 12 here and measured the surface byte-identical afterwards.</para>
        public static CommandAcceptanceWindow Default => new CommandAcceptanceWindow(12, 12);

        /// <summary>
        /// Total span including the current tick. The dedup window must strictly exceed this —
        /// see <see cref="PlayerCommandValidator.DedupWindowBits"/>, which is the invariant that
        /// makes bounded dedup memory sound rather than merely small.
        /// </summary>
        public int SpanTicks => FutureTicks + StaleTicks + 1;
    }

    /// <summary>
    /// Per-client ingress budget. §C16: "The server defines future and stale acceptance windows,
    /// a per-client rate and byte limit, and a missing-command policy."
    ///
    /// <para>These are VALUES passed at construction, not <c>public const</c> in this assembly:
    /// a const here IS an A2-006 surface atom, so re-tuning a window would spend a protocol
    /// version. The missing-command policy half of §C16's sentence is deliberately absent — it
    /// is D-2's, and D-2 acquires the protocol dependency that comes with it (map §5, sixth
    /// annotation).</para>
    /// </summary>
    public readonly struct CommandAcceptanceLimits
    {
        /// <summary>Derived: §C2 "Input sample + command send rate | 60 Hz".</summary>
        [SimField(SimFieldClass.SimConfig)]
        public readonly ushort MaxCommandsPerSecond;

        /// <summary>PROPOSED-UNMEASURED. Steady state is ~3900 B/s of payload at 60 Hz.</summary>
        [SimField(SimFieldClass.SimConfig)]
        public readonly uint MaxBytesPerSecond;

        /// <summary>
        /// Derived: §C2 "Command packet redundancy | current + previous 3" = 4. May be set LOWER
        /// than <see cref="PlayerCommandPacket.MaxCommands"/> to tighten the runtime rule without
        /// a wire change; may never be set higher, because the wire has four slots.
        /// </summary>
        [SimField(SimFieldClass.SimConfig)]
        public readonly byte MaxRedundantCopies;

        /// <summary>Commands the bucket may hold in reserve. PROPOSED-UNMEASURED.</summary>
        [SimField(SimFieldClass.SimConfig)]
        public readonly ushort BurstCommands;

        /// <summary>Bytes the bucket may hold in reserve. PROPOSED-UNMEASURED.</summary>
        [SimField(SimFieldClass.SimConfig)]
        public readonly uint BurstBytes;

        public CommandAcceptanceLimits(
            ushort maxCommandsPerSecond, uint maxBytesPerSecond, byte maxRedundantCopies,
            ushort burstCommands, uint burstBytes)
        {
            if (maxCommandsPerSecond == 0) throw new ArgumentOutOfRangeException(nameof(maxCommandsPerSecond));
            if (maxBytesPerSecond == 0) throw new ArgumentOutOfRangeException(nameof(maxBytesPerSecond));
            if (maxRedundantCopies == 0 || maxRedundantCopies > PlayerCommandPacket.MaxCommands)
                throw new ArgumentOutOfRangeException(nameof(maxRedundantCopies));
            if (burstCommands == 0) throw new ArgumentOutOfRangeException(nameof(burstCommands));
            if (burstBytes == 0) throw new ArgumentOutOfRangeException(nameof(burstBytes));

            MaxCommandsPerSecond = maxCommandsPerSecond;
            MaxBytesPerSecond = maxBytesPerSecond;
            MaxRedundantCopies = maxRedundantCopies;
            BurstCommands = burstCommands;
            BurstBytes = burstBytes;
        }

        /// <summary>
        /// The redundancy budget means four commands may arrive per tick from one client, so the
        /// COMMAND rate ceiling is four times the send rate; only NEW commands are charged, so a
        /// healthy client spends one per tick. The BYTE ceiling is ~2x the 61-byte-per-tick
        /// steady state (3660 B/s) — arbitrary headroom, marked as such.
        /// </summary>
        public static CommandAcceptanceLimits Default =>
            new CommandAcceptanceLimits(
                maxCommandsPerSecond: 60,
                maxBytesPerSecond: 8192,
                maxRedundantCopies: PlayerCommandPacket.MaxCommands,
                burstCommands: 16,
                burstBytes: 4096);
    }

    /// <summary>
    /// Wrap-safe tick-window test. Pure, static, no state — every caller passes the server tick
    /// in, so the same command and the same server tick always give the same answer, which is
    /// what makes the reason code reproducible from a trace.
    /// </summary>
    public static class TickWindow
    {
        /// <summary>
        /// Classifies <paramref name="commandTick"/> against <paramref name="serverTick"/>.
        /// Returns true and <see cref="SimDiagnosticCode.None"/> when inside the window.
        ///
        /// <para>WRAP. Every comparison goes through <see cref="TickMath.Distance"/>, which is
        /// unchecked uint subtraction reinterpreted as signed. The naive form,
        /// <c>commandTick &gt; serverTick + FutureTicks</c>, inverts across the uint boundary in
        /// the worst possible way: at serverTick = 0xFFFFFFFE every legitimate command from the
        /// next 12 ticks reads as ~4.3 billion ticks stale and is rejected, so a match that has
        /// been up for ~2.3 years disconnects every client at once rather than degrading.
        /// Distance() has no boundary because the subtraction wraps first and the sign is read
        /// second.</para>
        ///
        /// <para>BOUNDARIES ARE INCLUSIVE, EXACTLY ONCE. delta == +FutureTicks is accepted;
        /// +FutureTicks+1 is CommandFuture. delta == -StaleTicks is accepted; -StaleTicks-1 is
        /// CommandStale. delta == 0 is accepted by the single fall-through, so the current tick
        /// cannot be double-counted by both arms.</para>
        /// </summary>
        public static bool IsWithin(
            uint serverTick, uint commandTick, in CommandAcceptanceWindow window,
            out SimDiagnosticCode code)
        {
            int delta = TickMath.Distance(commandTick, serverTick);

            if (delta > window.FutureTicks)
            {
                code = SimDiagnosticCode.CommandFuture;
                return false;
            }

            if (delta < -window.StaleTicks)
            {
                code = SimDiagnosticCode.CommandStale;
                return false;
            }

            code = SimDiagnosticCode.None;
            return true;
        }
    }

    /// <summary>
    /// Integer token bucket over ticks. Two buckets — commands and bytes — with the same
    /// arithmetic and different units.
    ///
    /// <para>NO FLOATS, AND THE REASON IS NOT PERFORMANCE. A float bucket accumulates
    /// rate/tickRate per tick, and 60/60 is exact while 8192/60 is not; the residue makes the
    /// exact tick at which a client trips its limit depend on accumulated rounding, which is a
    /// §C10 determinism problem in the one subsystem whose output is a reason code somebody will
    /// diff between two runs. Everything below is integer, so the tripping tick is a function of
    /// the inputs alone.</para>
    ///
    /// <para>THE UNIT IS "credit", where one unit costs <c>TickRate</c> credits and each tick
    /// grants <c>RatePerSecond</c> credits. At 60 Hz and 60 commands/s that is 60 credits granted
    /// per tick and 60 spent per command — one per tick exactly, with no division and no
    /// remainder anywhere.</para>
    /// </summary>
    public struct CommandRateBudget
    {
        [SimField(SimFieldClass.SimConfig)] ushort _tickRate;
        [SimField(SimFieldClass.SimConfig)] uint _ratePerSecond;
        [SimField(SimFieldClass.SimConfig)] ulong _capacityCredits;

        // Temporally recursive: this tick's balance depends on last tick's. §C6 SimState rather
        // than TickScratch — a Shadow or Replay run that does not restore this reproduces a
        // DIFFERENT sequence of rate rejections from the same packets, which would make the §C10
        // shadow-divergence comparison lie about the ingress path.
        [SimField(SimFieldClass.SimState)] ulong _credits;

        public CommandRateBudget(ushort tickRate, uint ratePerSecond, uint burst)
        {
            if (tickRate == 0) throw new ArgumentOutOfRangeException(nameof(tickRate));
            if (ratePerSecond == 0) throw new ArgumentOutOfRangeException(nameof(ratePerSecond));
            if (burst == 0) throw new ArgumentOutOfRangeException(nameof(burst));

            _tickRate = tickRate;
            _ratePerSecond = ratePerSecond;
            _capacityCredits = (ulong)burst * tickRate;
            _credits = _capacityCredits; // start full: a joining client is not pre-throttled
        }

        /// <summary>Cost of one unit (one command, or one byte) in credits.</summary>
        public ulong UnitCost => _tickRate;

        public ulong Credits => _credits;
        public ulong CapacityCredits => _capacityCredits;

        /// <summary>
        /// Grant one tick of allowance. Clamped at capacity ON EVERY TICK, so an idle client
        /// accumulates nothing beyond its burst and <c>_credits</c> cannot approach ulong
        /// overflow no matter how long the match runs. Bounded memory in the arithmetic as well
        /// as in the allocation.
        /// </summary>
        public void GrantTick()
        {
            ulong granted = _credits + _ratePerSecond;
            _credits = granted > _capacityCredits || granted < _credits ? _capacityCredits : granted;
        }

        /// <summary>
        /// Spend <paramref name="units"/> if affordable. Returns false and spends NOTHING when it
        /// is not — a partial spend would let a client drain the bucket with oversized packets it
        /// knows will be refused.
        /// </summary>
        public bool TrySpend(uint units)
        {
            if (units == 0) return true;

            ulong cost = (ulong)units * _tickRate;
            if (cost > _credits) return false;

            _credits -= cost;
            return true;
        }
    }

    /// <summary>
    /// The outcome of offering one command to the validator. A struct, not an exception and not a
    /// bare bool: §C13 requires every rejection to carry a machine-readable reason, and a
    /// bool-returning validator forces the caller to reconstruct the reason from a second call.
    /// </summary>
    public readonly struct CommandValidationResult
    {
        public readonly bool Accepted;

        /// <summary>
        /// True when the command was recognised as one already seen. Separate from
        /// <see cref="Accepted"/> because a duplicate is a CORRECT outcome of §C2's redundancy —
        /// three of every four commands in a healthy stream are duplicates — and counting them as
        /// failures would make a working client look broken. reason-codes.tsv agrees:
        /// command_duplicate is severity `info`, command_stale is `warning`.
        /// </summary>
        public readonly bool WasDuplicate;

        public readonly SimDiagnosticCode Code;

        CommandValidationResult(bool accepted, bool wasDuplicate, SimDiagnosticCode code)
        {
            Accepted = accepted;
            WasDuplicate = wasDuplicate;
            Code = code;
        }

        public static CommandValidationResult Accept() =>
            new CommandValidationResult(true, false, SimDiagnosticCode.None);

        public static CommandValidationResult Duplicate() =>
            new CommandValidationResult(false, true, SimDiagnosticCode.CommandDuplicate);

        public static CommandValidationResult Reject(SimDiagnosticCode code) =>
            new CommandValidationResult(false, false, code);
    }

    /// <summary>
    /// Per-client command admission. One instance per connected client; the server owns the map
    /// from client to validator, and nothing here knows what a client id is.
    ///
    /// <para>TOTAL MEMORY: one ulong, one ushort, two bools, and two
    /// <see cref="CommandRateBudget"/> structs. Fixed at construction, identical whether the
    /// client is idle or flooding, and with no container in it at all — so "bounded memory" needs
    /// no eviction policy, no high-water mark and no test to confirm it, because there is nothing
    /// that can grow.</para>
    ///
    /// <para>NOT A <c>Dictionary&lt;ushort, bool&gt;</c> OF SEEN SEQUENCES, which is the obvious
    /// implementation and is an attack surface: entries are added by the sender, so bounding it
    /// means an eviction rule, and an eviction rule under adversarial input is a second protocol
    /// nobody specified. The 64-bit shift register below cannot be grown by anything a client
    /// sends.</para>
    /// </summary>
    public sealed class PlayerCommandValidator
    {
        /// <summary>
        /// Sequences of dedup history, counting the newest. 64 because that is the width of the
        /// ulong that holds it, and because of the invariant immediately below.
        ///
        /// <para>THE INVARIANT THAT MAKES BOUNDED DEDUP SOUND:</para>
        /// <para><c>DedupWindowBits (64) &gt; CommandAcceptanceWindow.SpanTicks (12 + 12 + 1 = 25)</c></para>
        /// <para>The tick window is checked BEFORE dedup, so any command reaching the dedup step
        /// is within 25 ticks of the server, and a client emitting at most one command per tick
        /// (§C16) cannot have produced more than 25 distinct sequences in that span. The shift
        /// register therefore never has to forget anything the window would still accept.
        /// Asserted, not assumed — the constructor refuses a window it cannot cover, and
        /// <c>DedupWindow_StrictlyContains_TheAcceptanceWindow</c> fails if anyone widens the
        /// window past the register.</para>
        /// </summary>
        public const int DedupWindowBits = 64;

        [SimField(SimFieldClass.SimConfig)] readonly CommandAcceptanceWindow _window;
        [SimField(SimFieldClass.SimConfig)] readonly CommandAcceptanceLimits _limits;

        // §C6 SimState, for the same §C10 reason as CommandRateBudget._credits: the ingress
        // path's rejections must be reproducible in a Shadow or Replay run.
        [SimField(SimFieldClass.SimState)] ushort _newestSequence;
        [SimField(SimFieldClass.SimState)] bool _hasAny;

        /// <summary>Bit i set = sequence (_newestSequence - i) has been accepted. Bit 0 is the newest.</summary>
        [SimField(SimFieldClass.SimState)] ulong _receivedMask;

        [SimField(SimFieldClass.SimState)] CommandRateBudget _commandBudget;
        [SimField(SimFieldClass.SimState)] CommandRateBudget _byteBudget;

        public PlayerCommandValidator(
            ushort tickRate, in CommandAcceptanceWindow window, in CommandAcceptanceLimits limits)
        {
            if (tickRate == 0) throw new ArgumentOutOfRangeException(nameof(tickRate));
            if (window.SpanTicks >= DedupWindowBits)
                throw new ArgumentOutOfRangeException(
                    nameof(window),
                    $"The acceptance window spans {window.SpanTicks} ticks, which the " +
                    $"{DedupWindowBits}-bit dedup register cannot cover.");

            _window = window;
            _limits = limits;
            _commandBudget = new CommandRateBudget(
                tickRate,
                (uint)limits.MaxCommandsPerSecond * limits.MaxRedundantCopies,
                limits.BurstCommands);
            _byteBudget = new CommandRateBudget(tickRate, limits.MaxBytesPerSecond, limits.BurstBytes);
        }

        public bool HasAcceptedAny => _hasAny;
        public ushort NewestAcceptedSequence => _newestSequence;

        /// <summary>
        /// Byte-budget credits remaining, and the capacity they are clamped to. D-2's grant/spend
        /// instrument reads them; nothing writes through here. Exposed because the 786
        /// <c>command_byte_limit</c> rejections D-1 handed forward could not be diagnosed from
        /// outside the type — a rejection count says the bucket was empty and says nothing about
        /// which side of the arithmetic emptied it.
        /// </summary>
        public ulong ByteBudgetCredits => _byteBudget.Credits;

        public ulong ByteBudgetCapacityCredits => _byteBudget.CapacityCredits;
        public CommandAcceptanceWindow Window => _window;
        public CommandAcceptanceLimits Limits => _limits;

        /// <summary>
        /// Called once per server tick, before any command for that tick is offered. Grants both
        /// buckets. Idempotence is the CALLER's responsibility — calling it twice for one tick
        /// doubles a client's allowance — so the drain site calls it exactly once at
        /// <see cref="SimStage.AcceptAndValidateCommands"/> and the transport callback never
        /// calls it at all.
        /// </summary>
        public void BeginTick()
        {
            _commandBudget.GrantTick();
            _byteBudget.GrantTick();
        }

        /// <summary>
        /// Charge a packet's bytes BEFORE parsing it. This is the denial-of-service edge: the
        /// bytes were spent by the transport whether or not the payload turns out to be
        /// well-formed, so a client that floods malformed packets must pay for them. A byte
        /// budget charged only on successful parse is a budget an attacker never touches.
        ///
        /// <para>Returns <see cref="SimDiagnosticCode.CommandByteLimit"/> when the packet must be
        /// dropped whole.</para>
        /// </summary>
        public SimDiagnosticCode ChargePacketBytes(uint byteCount)
        {
            return _byteBudget.TrySpend(byteCount)
                ? SimDiagnosticCode.None
                : SimDiagnosticCode.CommandByteLimit;
        }

        /// <summary>
        /// Admit or refuse one command. Pure with respect to everything except this validator's
        /// own counters — it reads no avatar, writes no simulation state, and raises no event,
        /// which is what lets §C16's "callbacks only validate, parse, and enqueue" be true of the
        /// call site.
        ///
        /// <para>CHECK ORDER IS PART OF THE CONTRACT, and two of the four positions are
        /// load-bearing:</para>
        /// <list type="number">
        /// <item>field range — pure function of the command; cheapest, independent of every other
        /// check, so it is first and always reported first.</item>
        /// <item>tick window — MUST precede dedup. It is what bounds the distance the dedup
        /// register has to span (see <see cref="DedupWindowBits"/>). Reversing these two makes
        /// the register's sufficiency unprovable.</item>
        /// <item>duplicate — MUST precede the rate budget. Under §C2 redundancy, three of every
        /// four commands in a HEALTHY stream are duplicates; charging them would consume the
        /// budget at 4x the real command rate and throttle a client doing exactly what the
        /// protocol asks. Only NEW commands cost.</item>
        /// <item>rate budget — last, so a client's allowance is spent only on work the server
        /// actually queued.</item>
        /// </list>
        /// </summary>
        public CommandValidationResult Accept(in PlayerCommand command, uint serverTick)
        {
            SimDiagnosticCode fieldCode = command.ValidateFields();
            if (fieldCode != SimDiagnosticCode.None)
                return CommandValidationResult.Reject(fieldCode);

            if (!TickWindow.IsWithin(serverTick, command.Tick, _window, out SimDiagnosticCode windowCode))
                return CommandValidationResult.Reject(windowCode);

            if (!TryMarkSequence(command.Sequence, out SimDiagnosticCode sequenceCode, out bool duplicate))
                return duplicate
                    ? CommandValidationResult.Duplicate()
                    : CommandValidationResult.Reject(sequenceCode);

            if (!_commandBudget.TrySpend(1))
            {
                // The sequence bit was already set above, so this command will read as a
                // duplicate if the client resends it. That is the correct outcome and the
                // alternative is worse: un-marking it would let a rate-limited client replay the
                // same sequence indefinitely, each attempt costing the server a fresh window
                // check. Rejected-but-remembered is what makes the rejection terminal.
                return CommandValidationResult.Reject(SimDiagnosticCode.CommandRateExcessive);
            }

            return CommandValidationResult.Accept();
        }

        /// <summary>
        /// Shift-register dedup. Returns false with <paramref name="duplicate"/> true when the
        /// sequence has been seen, false with a code when it is beyond memory.
        /// </summary>
        bool TryMarkSequence(ushort sequence, out SimDiagnosticCode code, out bool duplicate)
        {
            code = SimDiagnosticCode.None;
            duplicate = false;

            if (!_hasAny)
            {
                _hasAny = true;
                _newestSequence = sequence;
                _receivedMask = 1UL;
                return true;
            }

            int delta = SequenceMath.Distance(sequence, _newestSequence);

            if (delta > 0)
            {
                // Newer. Slide the register up by delta and set the new bit 0. A shift of 64 or
                // more is undefined in C# (the count is masked to 6 bits for ulong, so
                // `mask << 64` would be `mask << 0` — a silent no-op preserving 64 stale bits at
                // wrong offsets), so the wide case is handled explicitly.
                _receivedMask = delta >= DedupWindowBits ? 0UL : _receivedMask << delta;
                _receivedMask |= 1UL;
                _newestSequence = sequence;
                return true;
            }

            if (delta == 0)
            {
                duplicate = true;
                return false;
            }

            int age = -delta;
            if (age >= DedupWindowBits)
            {
                // Beyond the register. We cannot prove this is not a duplicate, so we do not
                // guess: it is coded stale and refused. Unreachable while the tick window is
                // narrower than the register — this is the arm that makes the bound explicit
                // rather than incidental.
                code = SimDiagnosticCode.CommandStale;
                return false;
            }

            ulong bit = 1UL << age;
            if ((_receivedMask & bit) != 0UL)
            {
                duplicate = true;
                return false;
            }

            _receivedMask |= bit;
            return true;
        }
    }
}
