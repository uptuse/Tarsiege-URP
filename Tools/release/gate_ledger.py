#!/usr/bin/env python3
#
# gate_ledger.py — the parser and the closure rules for release-gates.tsv (R1).
#
# docs/MULTIPLAYER_E_G_EXECUTION_MAP.md §9 ends with a rule that no code enforces:
#
#     "every gate in §7 is local. Every gate that requires the right column is a
#      RELEASE gate, recorded separately, and is never a precondition for the
#      engineering work below it."
#
# A rule stated in a document is a rule that holds until the week it is inconvenient.
# This module is that rule as a parser: a gate declares an evidence class, and the
# combination of class, status, blocked_by, prereq and verdict_source is checked for
# consistency. The specific lies it is built to refuse:
#
#   * an `external` gate that claims it is not blocked, which is how "we'll validate
#     that against the provider later" becomes "that gate passes";
#   * a `local-provable` gate carrying a prerequisite, which is how a gate that needs a
#     Linux host gets scheduled into a week with no Linux host — the map calls the
#     container smoke, the scale runs and the soak "local", and they are, on Linux;
#   * a `local-linux` gate that does not say WHICH Linux thing it needs, because
#     "needs Linux" is not a procurement item and "needs a Linux ELF player artifact and
#     a container runtime" is;
#   * a `blocked` gate with no blocker and a `ready` gate with one;
#   * a blocker spelled freehand, so that nothing can group by it and the same
#     obstruction appears three times under three names.
#
# FAIL-CLOSED, in the sense Tools/check-simulation-boundary.sh established and
# Tools/wire/schema.py inherited: a rule that cannot run is not a rule that passed. A
# missing table, a drifted header, a short row, an unknown enum value — each exits 2
# under the marker below, never 0.
#
# Exit codes:  0  every rule ran and passed
#              1  every rule ran; findings
#              2  a rule could not run (missing input, malformed data)
#
# Usage:
#   gate_ledger.py [--ledger PATH] [--format text|tsv|json]
#                  [--class CLASS ...]   restrict output to these evidence classes
#                  [--blocked-by TOKEN]  list gates held by one blocker
#                  [--summary]           counts per class and per status
#
# Portable Python 3, standard library only. No Unity, no network, no third-party
# packages — the same constraint every other tool in Tools/ holds itself to.

from __future__ import annotations

import argparse
import json
import re
import shlex
import shutil
import sys
from dataclasses import dataclass, field
from pathlib import Path
from typing import Iterable, Sequence


TOOL_DIR = Path(__file__).resolve().parent
PROJECT_ROOT = TOOL_DIR.parent.parent
DEFAULT_LEDGER = TOOL_DIR / "release-gates.tsv"

EXIT_OK = 0
EXIT_FINDINGS = 1
EXIT_CANNOT_RUN = 2

CANNOT_RUN_MARKER = "RULE COULD NOT RUN"

HEADER = (
    "gate_id", "bundle", "title", "evidence_class", "status", "runner",
    "verdict_source", "blocked_by", "prereq", "contract", "note",
)

# ---------------------------------------------------------------------------------
# The vocabularies. Every one of these is closed: an unlisted value is an error, not an
# extension, because the whole value of the table is that R8 and R9 can group by it.
# ---------------------------------------------------------------------------------

LOCAL_PROVABLE = "local-provable"
LOCAL_LINUX = "local-linux"
LOCAL_UNITY = "local-unity"
EXTERNAL = "external"
NOT_EVIDENCE = "not-evidence"

EVIDENCE_CLASSES = (LOCAL_PROVABLE, LOCAL_LINUX, LOCAL_UNITY, EXTERNAL, NOT_EVIDENCE)

#: Classes whose passing run may support a release claim. `not-evidence` is excluded by
#: construction — that is what the class means — and `external` is excluded here because
#: no external gate can be RUN from this tree; R9 counts it separately as an
#: acknowledged, named gap rather than folding it into either pass or fail.
CLAIMABLE_CLASSES = frozenset({LOCAL_PROVABLE, LOCAL_LINUX, LOCAL_UNITY})

# `status` is the ADOPTION state of the runner, and nothing else. Whether the gate can
# reach a verdict today is a separate question, answered by blocked_by, and the two are
# orthogonal: a runner may be adopted AND blocked on an unavailable artifact, both at
# once. An earlier cut of this table folded them into one column
# and could not express that row, which is the usual result of making a status field
# carry two axes.
READY, PROPOSED, REPORTING, RETIRED = "ready", "proposed", "reporting", "retired"
STATUSES = (READY, PROPOSED, REPORTING, RETIRED)

#: A status that asserts the runner is adopted and lives in Tools/. `proposed`
#: deliberately is not one: the candidate sits in docs/proposed/ and has not been
#: adopted, so it cannot be cited by a release however well it runs.
ADOPTED_STATUSES = frozenset({READY, REPORTING})

VERDICT_EXIT = "exit-code"
VERDICT_NONE = "none"
VERDICT_REPORT_PREFIX = "report:"

NO_BLOCKER = "none"

#: Blockers that name a third party. An `external` gate must be held by one of these or
#: by `real-players`; anything else means the gate is not actually external and the
#: class is wrong.
PROVIDER_PREFIX = "provider:"
REAL_PLAYERS = "real-players"

BLOCKER_TOKENS = frozenset({
    NO_BLOCKER,
    # Infrastructure this project does not have yet, all of it in the execution map's §10.
    "release-evidence-incomplete", "protocol-v11-operator-freeze",
    "server-payload-not-stripped", "no-macos-runner", "no-linux-host",
    "no-server-build", "no-recorded-fleet", "no-compressed-counter-build",
    "no-chaos-injection-build", "no-contenthash-emissions",
    "no-render-metric-producer", "no-netcode-framing-type-map",
    # Third parties.
    "provider:hosting", "provider:identity", "provider:anticheat",
    "provider:signing", "provider:registry-tls", "provider:observability",
    REAL_PLAYERS,
})

BUNDLES = tuple(f"R{n}" for n in range(1, 10))

NA = "-"

#: Substrings that make a `local-linux` prereq specific enough to act on. The rule is not
#: that one of these words appears; it is that the prereq names an artifact or a kernel,
#: because those are the two things a person has to go and obtain.
LINUX_PREREQ_HINTS = ("elf", "linux", "container", "kernel", "docker")


class CannotRun(Exception):
    """An input defeated a rule. Exit 2, never a finding, never a pass."""


@dataclass(frozen=True)
class Finding:
    rule: str
    gate_id: str
    message: str

    def render(self) -> str:
        return f"{self.rule}\t{self.gate_id}\t{self.message}"


@dataclass(frozen=True)
class Gate:
    gate_id: str
    bundle: str
    title: str
    evidence_class: str
    status: str
    runner: str
    verdict_source: str
    blocked_by: str
    prereq: str
    contract: str
    note: str
    line: int

    @property
    def is_blocked(self) -> bool:
        """Blockedness is a property of the inputs, never of the runner's adoption
        state. A `ready` gate with a blocker is an adopted tool waiting on an artifact —
        `Tools/evidence/scale_report.py` is exactly that — and a `proposed` gate with no
        blocker is a candidate that would run today if adopted."""
        return self.blocked_by != NO_BLOCKER

    @property
    def runnable_now(self) -> bool:
        """Adopted, unblocked, and decides something."""
        return (self.status in ADOPTED_STATUSES
                and not self.is_blocked
                and self.has_verdict)

    @property
    def has_verdict(self) -> bool:
        """Whether a run of this gate decides anything.

        `verdict_source: none` is the honest state of a reporting-only job — the
        a2-evidence console check is exactly this today, deliberately, against an
        uncalibrated baseline. R9 counts such a gate as an unfilled cell rather than as a
        pass, which is the only reading that does not quietly promote a print statement
        to a gate.
        """
        return self.verdict_source != VERDICT_NONE

    @property
    def claimable(self) -> bool:
        """Whether a passing run may support a release claim at all."""
        return self.evidence_class in CLAIMABLE_CLASSES and self.has_verdict

    def as_dict(self) -> dict:
        return {
            "gate_id": self.gate_id, "bundle": self.bundle, "title": self.title,
            "evidence_class": self.evidence_class, "status": self.status,
            "runner": self.runner, "verdict_source": self.verdict_source,
            "blocked_by": self.blocked_by, "prereq": self.prereq,
            "contract": self.contract, "note": self.note,
        }


@dataclass
class Ledger:
    gates: list[Gate] = field(default_factory=list)
    path: Path | None = None

    def by_id(self, gate_id: str) -> Gate | None:
        for gate in self.gates:
            if gate.gate_id == gate_id:
                return gate
        return None

    def of_class(self, *classes: str) -> list[Gate]:
        wanted = set(classes)
        return [g for g in self.gates if g.evidence_class in wanted]

    def blocked_by(self, token: str) -> list[Gate]:
        return [g for g in self.gates if g.blocked_by == token]

    def blockers(self) -> dict[str, list[Gate]]:
        """Every blocker in use, with the gates it holds. Ordered by count, descending,
        because the useful question is which single obstruction frees the most work."""
        out: dict[str, list[Gate]] = {}
        for gate in self.gates:
            if gate.blocked_by == NO_BLOCKER:
                continue
            out.setdefault(gate.blocked_by, []).append(gate)
        return dict(sorted(out.items(), key=lambda kv: (-len(kv[1]), kv[0])))


# ---------------------------------------------------------------------------------
# Reading. The TSV dialect is byte-identical to Tools/check-simulation-boundary.sh and
# Tools/evidence/registry.py, so the shell gate and this library can never disagree
# about what a row says.
# ---------------------------------------------------------------------------------

def tsv_rows(path: Path, header: Sequence[str]) -> list[tuple[dict[str, str], int]]:
    try:
        text = path.read_text(encoding="utf-8")
    except FileNotFoundError as exc:
        raise CannotRun(f"ledger not found: {path}") from exc
    except OSError as exc:
        raise CannotRun(f"ledger unreadable: {path}: {exc}") from exc

    rows: list[tuple[dict[str, str], int]] = []
    seen_header = False
    for lineno, raw in enumerate(text.splitlines(), start=1):
        if not raw.strip() or raw.lstrip().startswith("#"):
            continue
        cells = raw.split("\t")
        if not seen_header:
            if tuple(cells) != tuple(header):
                raise CannotRun(
                    f"{path}:{lineno}: header drifted.\n"
                    f"  expected: {chr(9).join(header)}\n"
                    f"  found:    {chr(9).join(cells)}"
                )
            seen_header = True
            continue
        if len(cells) != len(header):
            raise CannotRun(
                f"{path}:{lineno}: expected {len(header)} columns, found {len(cells)}. "
                "A stray tab inside a note is the usual cause; the dialect has no "
                "quoting, so a note may not contain a tab."
            )
        rows.append((dict(zip(header, cells)), lineno))
    if not seen_header:
        raise CannotRun(f"{path}: no header row (the file is empty or all comments)")
    return rows


def load(path: Path) -> Ledger:
    ledger = Ledger(path=path)
    for row, lineno in tsv_rows(path, HEADER):
        for column, value in row.items():
            if value == "":
                raise CannotRun(
                    f"{path}:{lineno}: column '{column}' is empty. Use '-' for not "
                    "applicable; an empty cell is indistinguishable from an unanswered "
                    "one, and §C14 makes an unanswered item a failing state."
                )
        ledger.gates.append(Gate(line=lineno, **row))
    if not ledger.gates:
        raise CannotRun(f"{path}: header present, no data rows")
    return ledger


# ---------------------------------------------------------------------------------
# Rules. Each returns findings; none of them raise for a data problem that the parser
# has already accepted, so a findings run always checks every rule.
# ---------------------------------------------------------------------------------

def rule_vocabulary(ledger: Ledger) -> list[Finding]:
    """Every enum cell holds a declared value."""
    out: list[Finding] = []
    for g in ledger.gates:
        if g.evidence_class not in EVIDENCE_CLASSES:
            out.append(Finding("R1-001", g.gate_id,
                               f"unknown evidence_class '{g.evidence_class}'; "
                               f"declared: {', '.join(EVIDENCE_CLASSES)}"))
        if g.status not in STATUSES:
            out.append(Finding("R1-001", g.gate_id,
                               f"unknown status '{g.status}'; declared: {', '.join(STATUSES)}"))
        if g.bundle not in BUNDLES:
            out.append(Finding("R1-001", g.gate_id,
                               f"unknown bundle '{g.bundle}'; declared: {', '.join(BUNDLES)}"))
        if g.blocked_by not in BLOCKER_TOKENS:
            out.append(Finding("R1-001", g.gate_id,
                               f"blocker '{g.blocked_by}' is not a declared token. Add it to "
                               "BLOCKER_TOKENS deliberately, or reuse an existing one — a "
                               "freehand blocker cannot be grouped, so the same obstruction "
                               "shows up three times under three names."))
        if not (g.verdict_source == VERDICT_EXIT
                or g.verdict_source == VERDICT_NONE
                or (g.verdict_source.startswith(VERDICT_REPORT_PREFIX)
                    and len(g.verdict_source) > len(VERDICT_REPORT_PREFIX))):
            out.append(Finding("R1-001", g.gate_id,
                               f"verdict_source '{g.verdict_source}' is neither "
                               f"'{VERDICT_EXIT}', '{VERDICT_NONE}', nor "
                               f"'{VERDICT_REPORT_PREFIX}<field>'"))
    return out


def rule_unique_ids(ledger: Ledger) -> list[Finding]:
    """No duplicated gate_id, and the id is a dotted lowercase token.

    Duplication matters more here than it looks: R8's runbook lint and R9's audit both
    resolve citations by id, and a duplicate silently makes one of the two rows
    unreachable.
    """
    out: list[Finding] = []
    seen: dict[str, int] = {}
    for g in ledger.gates:
        if g.gate_id in seen:
            out.append(Finding("R1-002", g.gate_id,
                               f"duplicate gate_id (first at line {seen[g.gate_id]})"))
        else:
            seen[g.gate_id] = g.line
        if not re.fullmatch(
                r"[a-z0-9]+(?:-[a-z0-9]+)*(?:\.[a-z0-9]+(?:-[a-z0-9]+)*){1,2}",
                g.gate_id):
            out.append(Finding("R1-002", g.gate_id,
                               "gate_id must be two or three lowercase dotted segments, "
                               "e.g. 'strip.elf' or 'bw.capture.quiet'"))
    return out


def rule_blocker_is_actionable(ledger: Ledger) -> list[Finding]:
    """A blocker names something a person could go and clear.

    The pairing this rule polices is blocked_by against evidence_class, not against
    status — status is adoption, and the two axes are independent. What it refuses is a
    blocker that describes our own unwritten code while the class claims a third party is
    at fault, and the reverse: a provider blocker on a gate that nothing external touches.
    """
    out: list[Finding] = []
    for g in ledger.gates:
        third_party = g.blocked_by.startswith(PROVIDER_PREFIX) or g.blocked_by == REAL_PLAYERS
        if third_party and g.evidence_class != EXTERNAL:
            out.append(Finding("R1-003", g.gate_id,
                               f"blocked by third party '{g.blocked_by}' but classed "
                               f"'{g.evidence_class}'. If a provider is genuinely in the "
                               "way the class is external; if it is not, the blocker is "
                               "wrong and the gate is being deferred for the wrong reason."))
        if g.status == RETIRED and g.is_blocked:
            out.append(Finding("R1-003", g.gate_id,
                               "retired gate still carries a blocker; nobody is clearing "
                               "a blocker for a gate that no longer exists"))
    return out


def rule_external_is_blocked(ledger: Ledger) -> list[Finding]:
    """An `external` gate is blocked by a third party, and has no local runner.

    This is the rule the whole table exists for. Execution-map §9: a gate needing live
    cloud authority "is never a precondition for the engineering work below it" — which
    only holds if it cannot be quietly marked ready and cited.
    """
    out: list[Finding] = []
    for g in ledger.gates:
        if g.evidence_class != EXTERNAL:
            continue
        if not g.is_blocked:
            out.append(Finding("R1-004", g.gate_id,
                               "evidence_class 'external' with no blocker. Nothing in "
                               "this tree can run an external gate; if it can run "
                               "unblocked, the class is wrong."))
        if not (g.blocked_by.startswith(PROVIDER_PREFIX) or g.blocked_by == REAL_PLAYERS):
            out.append(Finding("R1-004", g.gate_id,
                               f"external gate blocked by '{g.blocked_by}', which names no "
                               f"third party. Expected '{PROVIDER_PREFIX}…' or "
                               f"'{REAL_PLAYERS}'. A gate held by our own missing code is "
                               "local work, not an external dependency — and calling it "
                               "external is how it stops being scheduled."))
        if g.verdict_source != VERDICT_NONE:
            out.append(Finding("R1-004", g.gate_id,
                               f"external gate declares verdict_source "
                               f"'{g.verdict_source}'. There is no local verdict to read; "
                               "a provider's result is recorded by hand, under its own "
                               "evidence, never produced by this tree."))
    return out


def rule_prereq_matches_class(ledger: Ledger) -> list[Finding]:
    """`local-provable` carries no prerequisite; `local-linux` names its Linux one.

    The precision demanded here is deliberate. "Needs Linux" is not something a person
    can act on. "Linux ELF at Builds/Linux64/LetGravityWaitServer; readelf or llvm-readelf" is.
    """
    out: list[Finding] = []
    for g in ledger.gates:
        if g.evidence_class == LOCAL_PROVABLE and g.prereq != NA:
            out.append(Finding("R1-005", g.gate_id,
                               f"local-provable gate declares prereq '{g.prereq}'. A gate "
                               "with a prerequisite is not provable on an ordinary "
                               "machine; move it to local-linux or local-unity, whichever "
                               "the prerequisite actually is."))
        if g.evidence_class == LOCAL_LINUX:
            if g.prereq == NA:
                out.append(Finding("R1-005", g.gate_id,
                                   "local-linux gate declares no prereq. Name the artifact "
                                   "or the kernel facility it needs — that is the "
                                   "procurement item, and 'needs Linux' is not one."))
            elif not any(h in g.prereq.lower() for h in LINUX_PREREQ_HINTS):
                out.append(Finding("R1-005", g.gate_id,
                                   f"local-linux prereq '{g.prereq}' names no Linux "
                                   "artifact, container or kernel facility. If the "
                                   "prerequisite is not actually Linux-shaped, the class "
                                   "is wrong."))
        if g.evidence_class == EXTERNAL and g.prereq == NA:
            out.append(Finding("R1-005", g.gate_id,
                               "external gate names no prerequisite. Say what would have "
                               "to exist — an account, a contract, a billing entity — or "
                               "it reads as unobtainable rather than unstarted."))
    return out


def rule_runner_presence(ledger: Ledger) -> list[Finding]:
    """A gate that is not external names a runner; an external gate does not."""
    out: list[Finding] = []
    for g in ledger.gates:
        if g.evidence_class == EXTERNAL:
            if g.runner != NA and not g.runner.startswith("Tools/release/cost_model"):
                out.append(Finding("R1-006", g.gate_id,
                                   f"external gate names runner '{g.runner}'. Nothing here "
                                   "runs it. The single allowance is the cost model, which "
                                   "runs locally and is wrong until a provider prices it — "
                                   "and its verdict_source is 'none' for that reason."))
        elif g.runner == NA:
            out.append(Finding("R1-006", g.gate_id,
                               "no runner named. A gate with no command is a wish; write "
                               "the command, even if its status is blocked."))
    return out


def rule_adopted_runner_resolves(ledger: Ledger) -> list[Finding]:
    """An adopted gate resolves to a command and repository inputs that exist."""
    out: list[Finding] = []
    for g in ledger.gates:
        if g.status not in ADOPTED_STATUSES or g.evidence_class == EXTERNAL:
            continue
        try:
            words = shlex.split(g.runner)
        except ValueError as exc:
            out.append(Finding("R1-010", g.gate_id,
                               f"runner is not valid shell-like text: {exc}"))
            continue
        if not words:
            out.append(Finding("R1-010", g.gate_id, "adopted runner is empty"))
            continue
        command = words[0]
        if "/" not in command:
            if shutil.which(command) is None:
                out.append(Finding("R1-010", g.gate_id,
                                   f"runner command '{command}' is not on PATH"))
        else:
            path = Path(command)
            if not path.is_absolute():
                path = PROJECT_ROOT / path
            if not path.exists():
                out.append(Finding("R1-010", g.gate_id,
                                   f"adopted runner path does not exist: {command}"))
        output_value = False
        for word in words[1:]:
            if output_value:
                output_value = False
                continue
            if word in {"--output", "--evidence", "--report"}:
                output_value = True
                continue
            if word.startswith(("--output=", "--evidence=", "--report=")):
                continue
            if not word.startswith(("Tools/", "docs/", ".github/")):
                continue
            path_text = word.rstrip(".,:;)")
            if not (PROJECT_ROOT / path_text).exists():
                out.append(Finding("R1-010", g.gate_id,
                                   f"adopted runner input path does not exist: {path_text}"))
    return out


def rule_reporting_has_no_verdict(ledger: Ledger) -> list[Finding]:
    """A `reporting` gate declares verdict_source 'none', and vice versa.

    §C9's console prerequisite is the live example: the a2-evidence job carries
    continue-on-error against an uncalibrated baseline and its own comment says so. A
    reporting job that claimed a verdict_source would be counted as a pass by R9, which
    is precisely the promotion this rule refuses.
    """
    out: list[Finding] = []
    for g in ledger.gates:
        if g.status == REPORTING and g.has_verdict:
            out.append(Finding("R1-007", g.gate_id,
                               f"status 'reporting' but verdict_source "
                               f"'{g.verdict_source}'. Reporting-only means nothing fails; "
                               "declare 'none' so the audit counts it unfilled."))
        if g.status != REPORTING and not g.has_verdict and g.evidence_class != EXTERNAL:
            out.append(Finding("R1-007", g.gate_id,
                               f"verdict_source 'none' with status '{g.status}'. A gate "
                               "that decides nothing is reporting-only; say so."))
    return out


def rule_not_evidence_never_claims(ledger: Ledger) -> list[Finding]:
    """A `not-evidence` gate is never claimable, whatever else it declares.

    Tools/wire/synth.py already enforces the concrete case in code — a synthetic pcap is
    tagged twice and attribute.py refuses a verdict from either tag. This generalises it
    to the ledger, so a dry run against a stub cannot be cited as a scale result.
    """
    return [
        Finding("R1-008", g.gate_id,
                "not-evidence gate would be claimable. This class exists to withhold a "
                "verdict; if it can support a release claim, it is not this class.")
        for g in ledger.gates
        if g.evidence_class == NOT_EVIDENCE and g.claimable
    ]


def rule_contract_cited(ledger: Ledger) -> list[Finding]:
    """Every gate cites a §C anchor or a bundle id, never a phase number.

    MULTIPLAYER_DESIGN.md's own rule: "Cite this document by section anchor (§C3, §C7) —
    never by phase number. Phase numbers have moved twice, and four code comments already
    cite phases that no longer exist."
    """
    out: list[Finding] = []
    for g in ledger.gates:
        if g.contract == NA:
            out.append(Finding("R1-009", g.gate_id, "no contract cited"))
            continue
        tokens = [t.strip() for t in g.contract.split(",")]
        for token in tokens:
            ok = (token.startswith("§C")
                  or token.startswith("§")          # §7.1, §9, §11.9 — execution-map sections
                  or token in BUNDLES
                  or (len(token) >= 2 and token[0] in "EFG" and token[1].isdigit())
                  or token.startswith("ADR-")
                  or token.startswith("A2-"))
            if not ok:
                out.append(Finding("R1-009", g.gate_id,
                                   f"contract '{token}' is neither a §C anchor, an "
                                   "execution-map section, a bundle id, nor an ADR"))
    return out


RULES = (
    ("R1-001", "declared vocabularies", rule_vocabulary),
    ("R1-002", "unique, well-formed gate ids", rule_unique_ids),
    ("R1-003", "blockers name something clearable", rule_blocker_is_actionable),
    ("R1-004", "external gates are blocked by a third party", rule_external_is_blocked),
    ("R1-005", "prerequisites match the evidence class", rule_prereq_matches_class),
    ("R1-006", "every runnable gate names its runner", rule_runner_presence),
    ("R1-007", "reporting-only gates decide nothing", rule_reporting_has_no_verdict),
    ("R1-008", "not-evidence gates are never claimable", rule_not_evidence_never_claims),
    ("R1-009", "every gate cites a contract", rule_contract_cited),
    ("R1-010", "adopted runner commands resolve", rule_adopted_runner_resolves),
)


def check(ledger: Ledger) -> list[Finding]:
    out: list[Finding] = []
    for _code, _title, rule in RULES:
        out.extend(rule(ledger))
    return out


# ---------------------------------------------------------------------------------
# Rendering
# ---------------------------------------------------------------------------------

def summarise(ledger: Ledger) -> dict:
    per_class: dict[str, int] = {c: 0 for c in EVIDENCE_CLASSES}
    per_status: dict[str, int] = {s: 0 for s in STATUSES}
    for g in ledger.gates:
        per_class[g.evidence_class] = per_class.get(g.evidence_class, 0) + 1
        per_status[g.status] = per_status.get(g.status, 0) + 1
    return {
        "gates": len(ledger.gates),
        "per_class": per_class,
        "per_status": per_status,
        "blocked": sum(1 for g in ledger.gates if g.is_blocked),
        # Adopted, unblocked, decides something, and in a class that may support a
        # release claim. This is the only number in the summary that answers "what could
        # actually gate a release today", and it is deliberately the smallest one.
        "claimable_now": sum(1 for g in ledger.gates if g.runnable_now and g.claimable),
        # Adopted-or-not, unblocked, claimable: what adopting every candidate in
        # docs/proposed/phase-efg-release/ would buy, with no other change.
        "claimable_if_adopted": sum(1 for g in ledger.gates
                                    if g.claimable and not g.is_blocked and g.has_verdict),
        "blockers": {k: len(v) for k, v in ledger.blockers().items()},
    }


def render_text(ledger: Ledger, findings: Iterable[Finding], show_summary: bool) -> str:
    lines: list[str] = []
    findings = list(findings)
    if show_summary:
        s = summarise(ledger)
        lines.append(f"release gate ledger — {s['gates']} gates")
        lines.append("")
        lines.append("  by evidence class")
        for cls in EVIDENCE_CLASSES:
            lines.append(f"    {cls:<16} {s['per_class'].get(cls, 0):>3}")
        lines.append("")
        lines.append("  by status")
        for st in STATUSES:
            lines.append(f"    {st:<16} {s['per_status'].get(st, 0):>3}")
        lines.append("")
        lines.append(f"  blocked on something                          {s['blocked']:>3}")
        lines.append(f"  runnable claim-capable gates (not pass evidence) {s['claimable_now']:>3}")
        lines.append(f"  claim-capable if every candidate were adopted   "
                     f"{s['claimable_if_adopted']:>3}")
        lines.append("")
        lines.append("  blockers, by how many gates each holds")
        for token, count in s["blockers"].items():
            lines.append(f"    {token:<28} {count:>3}")
        lines.append("")
    if findings:
        lines.append(f"{len(findings)} finding(s)")
        for f in findings:
            lines.append(f"  {f.render()}")
    else:
        lines.append("OK — every rule ran and passed")
    return "\n".join(lines)


def render_tsv(gates: Sequence[Gate]) -> str:
    out = ["\t".join(HEADER[:-1])]
    for g in gates:
        out.append("\t".join((g.gate_id, g.bundle, g.title, g.evidence_class, g.status,
                              g.runner, g.verdict_source, g.blocked_by, g.prereq,
                              g.contract)))
    return "\n".join(out)


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(add_help=True, description=__doc__)
    parser.add_argument("--ledger", type=Path, default=DEFAULT_LEDGER)
    parser.add_argument("--format", choices=("text", "tsv", "json"), default="text")
    parser.add_argument("--class", dest="classes", action="append", default=[],
                        choices=list(EVIDENCE_CLASSES))
    parser.add_argument("--blocked-by", default=None)
    parser.add_argument("--summary", action="store_true")
    args = parser.parse_args(argv)

    try:
        ledger = load(args.ledger)
    except CannotRun as exc:
        print(f"{CANNOT_RUN_MARKER}: {exc}", file=sys.stderr)
        return EXIT_CANNOT_RUN

    findings = check(ledger)

    selected = ledger.gates
    if args.classes:
        selected = [g for g in selected if g.evidence_class in set(args.classes)]
    if args.blocked_by is not None:
        selected = [g for g in selected if g.blocked_by == args.blocked_by]

    if args.format == "json":
        print(json.dumps({
            "ledger": str(args.ledger),
            "summary": summarise(ledger),
            "gates": [g.as_dict() for g in selected],
            "findings": [{"rule": f.rule, "gate_id": f.gate_id, "message": f.message}
                         for f in findings],
        }, indent=2, sort_keys=True))
    elif args.format == "tsv":
        print(render_tsv(selected))
        for f in findings:
            print(f.render(), file=sys.stderr)
    else:
        print(render_text(ledger, findings,
                          show_summary=args.summary or not (args.classes or args.blocked_by)))
        if args.classes or args.blocked_by:
            print()
            print(render_tsv(selected))

    return EXIT_FINDINGS if findings else EXIT_OK


if __name__ == "__main__":
    sys.exit(main())
