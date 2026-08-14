#!/usr/bin/env python3
"""Classify the execution environment a Linux player run actually happened on.

WHY THIS EXISTS
---------------
`Tools/smoke-linux-server.sh` applies a zero-`tick_overrun` cadence gate and, when it
fails, prints "native Linux run reported a simulation tick overrun". Whether the run was
native was never checked -- it was assumed from the absence of a hand-set
`TARSIEGE_TRANSLATED_FUNCTIONAL_ONLY=true`. `docs/MULTIPLAYER_A1_RUNBOOK.md` is explicit
that QEMU cadence must not be treated as native performance, but nothing enforced it.

On an Apple Silicon host, a Colima VM configured `arch: x86_64` is emulated by QEMU's TCG
(Tiny Code Generator) -- pure software instruction translation, no hardware acceleration.
The guest kernel and dockerd inside that VM honestly believe they are x86_64, so a host
architecture comparison does NOT catch it. The only decisive signal available is the guest
CPU model itself, which QEMU reports as "QEMU TCG CPU version 2.5+".

The failure mode is silent and runs both ways:
  * flag forgotten on an emulated host  -> emulation stalls are reported as a product
    cadence failure (this is what happened to D-10 K5);
  * flag set on a genuinely native host -> a real cadence failure is laundered into
    "functional evidence only".

This tool replaces the honour system with evidence. It classifies, it does not tune: it
never inspects overrun counts and never relaxes the zero-overrun rule.

SIGNALS
-------
Decisive emulation : CPU model contains "QEMU TCG"  (software emulation, perf-invalid)
Decisive native    : CPU model positively matches a hardware vendor part
Everything else    : unknown -> could-not-run, never silently assumed native

"QEMU Virtual CPU" is deliberately `unknown`, not `emulated`: that string appears under
hardware-accelerated QEMU (KVM/HVF) too, where cadence may well be valid. Guessing either
way would be dishonest, so it stops for a human.

EXIT CODES  (Tools/CLAUDE.md: 0 pass / 1 fail / 2 could-not-run -- 2 is never a skip)
  0  environment classified, and matches --require if given
  1  evidence CONTRADICTS the declared mode (integrity failure: a native environment
     declared translated-only, or a pre-run probe disagreeing with the player's own log)
  2  environment cannot support the requested gate, or the mode is unknown

USAGE
  exec-environment.py --cpuinfo /proc/cpuinfo [--require native|emulated] [--json]
  exec-environment.py --player-log Artifacts/.../server.log [--require ...]
  exec-environment.py --expect-mode native --player-log a.log --player-log b.log
  exec-environment.py --self-test
"""

import argparse
import json
import re
import sys

SCHEMA = 1

# Decisive software-emulation marker. TCG = QEMU's Tiny Code Generator: every guest
# instruction is JIT-translated on the host. Typically 10-30x slower than native, which
# is enough to turn a connect-time transient into a multi-second stall.
EMULATED_PATTERNS = [
    (re.compile(r"QEMU\s+TCG", re.I), "cpu model reports QEMU TCG software emulation"),
    (re.compile(r"\bTCG\s+CPU\b", re.I), "cpu model reports a TCG CPU"),
]

# Positive identification of real silicon. An allowlist is used rather than "anything not
# obviously emulated" so that an unrecognised string fails closed to `unknown` (exit 2)
# instead of being waved through as native.
NATIVE_PATTERNS = [
    re.compile(r"\bIntel\(R\)", re.I),
    re.compile(r"\bAMD\b", re.I),
    re.compile(r"\bXeon\b", re.I),
    re.compile(r"\bEPYC\b", re.I),
    re.compile(r"\bRyzen\b", re.I),
    re.compile(r"\bThreadripper\b", re.I),
    re.compile(r"\bOpteron\b", re.I),
    re.compile(r"\bCore\(TM\)", re.I),
    re.compile(r"\b(Pentium|Celeron|Atom)\b", re.I),
]

# Ambiguous: appears under both accelerated (KVM/HVF) and unaccelerated QEMU.
AMBIGUOUS_PATTERNS = [
    (re.compile(r"QEMU\s+Virtual\s+CPU", re.I), "QEMU virtual cpu without an accel marker"),
    (re.compile(r"\bqemu64\b", re.I), "generic qemu64 cpu model"),
]

MODE_NATIVE = "native"
MODE_EMULATED = "emulated"
MODE_UNKNOWN = "unknown"


def parse_cpuinfo(text):
    """Return (cpu_model, core_count) from a Linux /proc/cpuinfo dump."""
    model = None
    cores = 0
    for line in text.splitlines():
        if ":" not in line:
            continue
        key, _, value = line.partition(":")
        key = key.strip().lower()
        value = value.strip()
        if key == "model name":
            cores += 1
            if model is None and value:
                model = value
        elif key == "processor":
            # arm64 /proc/cpuinfo has `processor` but no `model name`; count anyway so
            # the caller can tell "no cpus parsed" from "cpus with no model string".
            cores = max(cores, 0)
    return model, cores


def parse_player_log(text):
    """Return (cpu_model, core_count, mhz) from a Unity player log's Processor: line.

    Unity writes this as line 1 of every player log, sourced from the guest's own
    /proc/cpuinfo model name, e.g.:
        Processor: QEMU TCG CPU version 2.5+, 4 core(s) @ 1000 MHz
    Reading the log makes an ARCHIVED run self-verifying: the mode cannot be relabelled
    after the fact, because the evidence travels inside the artifact.
    """
    for line in text.splitlines():
        if not line.startswith("Processor:"):
            continue
        body = line[len("Processor:"):].strip()
        cores = 0
        mhz = 0
        m = re.search(r"(\d+)\s*core", body, re.I)
        if m:
            cores = int(m.group(1))
        m = re.search(r"(\d+)\s*MHz", body, re.I)
        if m:
            mhz = int(m.group(1))
        # Trim the trailing ", N core(s) @ X MHz" so only the model string remains.
        model = re.sub(r",\s*\d+\s*core.*$", "", body, flags=re.I).strip()
        return (model or None), cores, mhz
    return None, 0, 0


def classify(cpu_model):
    """Map a CPU model string onto an execution mode plus the signals that decided it."""
    signals = []
    if not cpu_model:
        return MODE_UNKNOWN, ["no cpu model string could be read"]

    for pattern, why in EMULATED_PATTERNS:
        if pattern.search(cpu_model):
            signals.append(why)
            return MODE_EMULATED, signals

    for pattern, why in AMBIGUOUS_PATTERNS:
        if pattern.search(cpu_model):
            signals.append(why + " (accelerated and unaccelerated QEMU are indistinguishable here)")
            return MODE_UNKNOWN, signals

    for pattern in NATIVE_PATTERNS:
        if pattern.search(cpu_model):
            signals.append("cpu model positively matches a hardware vendor part")
            return MODE_NATIVE, signals

    signals.append("cpu model matches no known hardware vendor or emulation marker")
    return MODE_UNKNOWN, signals


def decide(mode, require):
    """Return (verdict, exit_code, reason) for a classification against a requirement.

    The split matters. An emulated environment is NOT a product failure -- it is an
    environment that cannot carry the measurement, so it is could-not-run (2). Exit 1 is
    reserved for evidence that CONTRADICTS what the operator declared, which is an
    integrity failure and must not be confused with either.
    """
    if require is None:
        if mode == MODE_UNKNOWN:
            return "could_not_run", 2, "execution mode could not be determined"
        return "pass", 0, "execution mode classified as %s" % mode

    if mode == MODE_UNKNOWN:
        return "could_not_run", 2, (
            "execution mode is unknown; refusing to assume %s" % require)

    if mode == require:
        return "pass", 0, "execution mode %s matches the required mode" % mode

    if require == MODE_NATIVE and mode == MODE_EMULATED:
        return "could_not_run", 2, (
            "a native cadence gate was requested but this environment is emulated; "
            "emulated timing is not native performance evidence")

    if require == MODE_EMULATED and mode == MODE_NATIVE:
        return "fail", 1, (
            "translated/functional-only was declared but this environment is native; "
            "a native cadence failure must not be relabelled as functional-only")

    return "fail", 1, "execution mode %s contradicts the required mode %s" % (mode, require)


def build_result(cpu_model, cores, mhz, source, require):
    mode, signals = classify(cpu_model)
    verdict, code, reason = decide(mode, require)
    return {
        "schema": SCHEMA,
        "verdict": verdict,
        "execution_mode": mode,
        "required_mode": require,
        "cpu_model": cpu_model,
        "cpu_cores": cores,
        "cpu_mhz": mhz,
        "source": source,
        "signals": signals,
        "reason": reason,
    }, code


# --------------------------------------------------------------------------- self-test

# Planted fixtures. Per Tools/CLAUDE.md a new gate must ship a planted FAILING fixture --
# green is only trustworthy once red has been demonstrated. The first fixture is the exact
# string from the D-10 soak that this gate exists to catch.
SELF_TEST_CPUINFO_TCG = """processor\t: 0
vendor_id\t: AuthenticAMD
cpu family\t: 6
model\t\t: 6
model name\t: QEMU TCG CPU version 2.5+
stepping\t: 3
cpu MHz\t\t: 1000.000
flags\t\t: fpu de pse tsc msr pae mce cx8 apic sep mtrr pge mca cmov
processor\t: 1
model name\t: QEMU TCG CPU version 2.5+
"""

SELF_TEST_CPUINFO_NATIVE = """processor\t: 0
vendor_id\t: AuthenticAMD
model name\t: AMD EPYC 7763 64-Core Processor
cpu MHz\t\t: 2445.406
flags\t\t: fpu vme de pse tsc msr pae mce cx8 apic sep avx avx2
processor\t: 1
model name\t: AMD EPYC 7763 64-Core Processor
"""

SELF_TEST_CPUINFO_AMBIGUOUS = """processor\t: 0
model name\t: QEMU Virtual CPU version 2.5+
cpu MHz\t\t: 2400.000
"""

SELF_TEST_CPUINFO_ARM = """processor\t: 0
BogoMIPS\t: 48.00
Features\t: fp asimd evtstrm aes pmull sha1 sha2 crc32
CPU implementer\t: 0x41
"""

# Verbatim line 1 of the D-10 failing soak's server.log.
SELF_TEST_LOG_TCG = (
    "Processor: QEMU TCG CPU version 2.5+, 4 core(s) @ 1000 MHz \n"
    "Available Memory: 5919 MB \n"
)

SELF_TEST_LOG_NATIVE = (
    "Processor: AMD EPYC 7763 64-Core Processor, 4 core(s) @ 2445 MHz \n"
    "Available Memory: 15998 MB \n"
)


def self_test():
    """Prove the gate red before anyone trusts it green."""
    failures = []

    def check(name, got, want):
        if got != want:
            failures.append("%s: expected %r, got %r" % (name, want, got))

    # --- classification -----------------------------------------------------
    model, cores = parse_cpuinfo(SELF_TEST_CPUINFO_TCG)
    check("tcg cpuinfo model", model, "QEMU TCG CPU version 2.5+")
    check("tcg cpuinfo cores", cores, 2)
    check("tcg cpuinfo mode", classify(model)[0], MODE_EMULATED)

    model, cores = parse_cpuinfo(SELF_TEST_CPUINFO_NATIVE)
    check("native cpuinfo mode", classify(model)[0], MODE_NATIVE)
    check("native cpuinfo cores", cores, 2)

    model, _ = parse_cpuinfo(SELF_TEST_CPUINFO_AMBIGUOUS)
    check("ambiguous cpuinfo mode", classify(model)[0], MODE_UNKNOWN)

    model, _ = parse_cpuinfo(SELF_TEST_CPUINFO_ARM)
    check("arm cpuinfo model", model, None)
    check("arm cpuinfo mode", classify(model)[0], MODE_UNKNOWN)

    # --- player-log parsing -------------------------------------------------
    model, cores, mhz = parse_player_log(SELF_TEST_LOG_TCG)
    check("tcg log model", model, "QEMU TCG CPU version 2.5+")
    check("tcg log cores", cores, 4)
    check("tcg log mhz", mhz, 1000)
    check("tcg log mode", classify(model)[0], MODE_EMULATED)

    model, cores, mhz = parse_player_log(SELF_TEST_LOG_NATIVE)
    check("native log mode", classify(model)[0], MODE_NATIVE)
    check("native log mhz", mhz, 2445)

    model, _, _ = parse_player_log("no processor line here\n")
    check("absent processor line", model, None)

    # --- PLANTED FAILING FIXTURES: the reason this gate exists --------------
    # 1. The D-10 case: a native cadence gate demanded on an emulated host must be
    #    could-not-run (2), never a product failure (1) and never a pass (0).
    _, code = build_result("QEMU TCG CPU version 2.5+", 4, 1000, "planted", MODE_NATIVE)
    check("planted emulated-under-native-gate exit", code, 2)

    # 2. The laundering case: declaring translated-only on real silicon must fail hard,
    #    so the flag cannot be used to excuse a genuine native cadence failure.
    _, code = build_result("AMD EPYC 7763 64-Core Processor", 4, 2445, "planted", MODE_EMULATED)
    check("planted native-declared-translated exit", code, 1)

    # 3. Unknown must never be waved through as native.
    _, code = build_result(None, 0, 0, "planted", MODE_NATIVE)
    check("planted unknown-under-native-gate exit", code, 2)

    # 4. The honest green: real silicon under a native gate passes.
    _, code = build_result("AMD EPYC 7763 64-Core Processor", 4, 2445, "planted", MODE_NATIVE)
    check("planted native-under-native-gate exit", code, 0)

    result = {
        "schema": SCHEMA,
        "verdict": "pass" if not failures else "fail",
        "checks_run": 18,
        "failures": failures,
    }
    print(json.dumps(result, indent=2))
    return 0 if not failures else 1


# --------------------------------------------------------------------------------- main

def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__,
                                 formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--cpuinfo", help="path to a /proc/cpuinfo dump ('-' for stdin)")
    ap.add_argument("--player-log", action="append", default=[],
                    help="Unity player log; repeatable, all must agree")
    ap.add_argument("--require", choices=[MODE_NATIVE, MODE_EMULATED],
                    help="assert the environment is this mode")
    ap.add_argument("--json", action="store_true", help="emit JSON only")
    ap.add_argument("--self-test", action="store_true", help="run planted fixtures and exit")
    args = ap.parse_args(argv)

    if args.self_test:
        return self_test()

    if not args.cpuinfo and not args.player_log:
        ap.error("one of --cpuinfo or --player-log is required")

    observations = []

    if args.cpuinfo:
        try:
            text = sys.stdin.read() if args.cpuinfo == "-" else open(args.cpuinfo).read()
        except OSError as exc:
            print(json.dumps({"schema": SCHEMA, "verdict": "could_not_run",
                              "reason": "cannot read cpuinfo: %s" % exc}))
            return 2
        model, cores = parse_cpuinfo(text)
        observations.append((model, cores, 0, args.cpuinfo))

    for path in args.player_log:
        try:
            text = open(path, errors="replace").read()
        except OSError as exc:
            print(json.dumps({"schema": SCHEMA, "verdict": "could_not_run",
                              "reason": "cannot read player log: %s" % exc}))
            return 2
        model, cores, mhz = parse_player_log(text)
        observations.append((model, cores, mhz, path))

    # Every observation must agree. A pre-run probe that disagrees with the player's own
    # log means the artifact is mislabelled, which is an integrity failure (1), not a
    # capability problem (2).
    modes = {}
    for model, _, _, source in observations:
        modes.setdefault(classify(model)[0], []).append(source)
    if len(modes) > 1:
        result = {
            "schema": SCHEMA,
            "verdict": "fail",
            "execution_mode": "contradictory",
            "reason": "execution-mode evidence disagrees across sources",
            "by_mode": modes,
        }
        print(json.dumps(result, indent=2))
        return 1

    model, cores, mhz, source = observations[0]
    if len(observations) > 1:
        source = "%d sources in agreement" % len(observations)
    result, code = build_result(model, cores, mhz, source, args.require)
    print(json.dumps(result, indent=2))
    return code


if __name__ == "__main__":
    sys.exit(main())
