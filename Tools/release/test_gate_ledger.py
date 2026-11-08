#!/usr/bin/env python3
"""Tests for the release gate ledger (R1). No network, no Unity, no wall clock.

Run from `Tools`:

    python3 -m unittest discover -s Tools/release -t Tools/release -p 'test_*.py'

Two halves, and the second is the one that matters.

The first half plants a violation per rule and asserts the exact code it raises, in the
convention `Tools/check-simulation-boundary.sh --self-test` established: a rule that
fires on the wrong row fails as loudly as one that stays silent.

The second half asserts against the REAL ledger — that it parses, that it is closed, and
that specific rows say what the release process depends on them saying. That is what
stops the table from being edited into agreement with a convenient answer. The concrete
thing it refuses: a future change that reclassifies `registry.reachability` or
`identity.provider` out of `external` in order to make an audit go green.
"""

from __future__ import annotations

import unittest
from pathlib import Path
from tempfile import TemporaryDirectory

import gate_ledger as gl


HEADER_LINE = "\t".join(gl.HEADER)

#: A row that passes every rule. Tests mutate one cell of it, so a test that stops
#: exercising its rule shows up as an unexpected pass rather than as a silent no-op.
GOOD = {
    "gate_id": "demo.ok",
    "bundle": "R1",
    "title": "A gate that passes every rule",
    "evidence_class": gl.LOCAL_PROVABLE,
    "status": gl.READY,
    "runner": "Tools/release/gate_ledger.py",
    "verdict_source": gl.VERDICT_EXIT,
    "blocked_by": gl.NO_BLOCKER,
    "prereq": "-",
    "contract": "§C1",
    "note": "fixture",
}


def row(**overrides: str) -> str:
    cells = dict(GOOD, **overrides)
    return "\t".join(cells[column] for column in gl.HEADER)


def codes(findings) -> set[str]:
    return {f.rule for f in findings}


class LedgerFixture(unittest.TestCase):
    """A scratch directory per test, and one helper that writes a ledger into it.

    `Path` defines `__slots__`, so the tempting trick of hanging the TemporaryDirectory
    off the returned path does not work — it raises AttributeError rather than leaking,
    which is the better of the two failures and the reason this is a base class instead.
    """

    def setUp(self) -> None:
        self._tmp = TemporaryDirectory()
        self.addCleanup(self._tmp.cleanup)
        self.tmp_path = Path(self._tmp.name)

    def write(self, *rows: str, text: str | None = None) -> Path:
        path = self.tmp_path / "release-gates.tsv"
        path.write_text(
            text if text is not None
            else "# fixture\n" + HEADER_LINE + "\n" + "\n".join(rows) + "\n",
            encoding="utf-8")
        return path


class ParsingTests(LedgerFixture):
    """The fail-closed half. Every one of these is exit 2, never a finding.

    The distinction is the whole point of the convention: a finding means the rule ran
    and the tree is wrong; exit 2 means the rule did not run, and a rule that did not run
    has not passed.
    """

    def test_missing_file_cannot_run(self):
        with self.assertRaises(gl.CannotRun):
            gl.load(Path("/nonexistent/release-gates.tsv"))

    def test_drifted_header_cannot_run(self):
        path = self.write(text="gate_id\tbundle\n")
        with self.assertRaises(gl.CannotRun) as caught:
            gl.load(path)
        self.assertIn("header drifted", str(caught.exception))

    def test_short_row_cannot_run(self):
        path = self.write(text=HEADER_LINE + "\n" + "a\tb\tc\n")
        with self.assertRaises(gl.CannotRun):
            gl.load(path)

    def test_empty_cell_cannot_run(self):
        """An empty cell is indistinguishable from an unanswered one, and §C14 makes an
        unanswered applicable item a failing state rather than deferred debt."""
        path = self.write(row(prereq=""))
        with self.assertRaises(gl.CannotRun) as caught:
            gl.load(path)
        self.assertIn("empty", str(caught.exception))

    def test_header_only_cannot_run(self):
        path = self.write(text=HEADER_LINE + "\n")
        with self.assertRaises(gl.CannotRun):
            gl.load(path)

    def test_comments_and_blanks_are_skipped(self):
        path = self.write(text="# lead\n\n" + HEADER_LINE + "\n\n# mid\n" + row() + "\n")
        self.assertEqual(len(gl.load(path).gates), 1)


class RuleTests(LedgerFixture):
    """Each plants one violation and asserts the exact code."""

    def check(self, *rows: str) -> set[str]:
        return codes(gl.check(gl.load(self.write(*rows))))

    def test_baseline_row_is_clean(self):
        self.assertEqual(self.check(row()), set())

    def test_unknown_evidence_class(self):
        self.assertIn("R1-001", self.check(row(evidence_class="mostly-local")))

    def test_empty_report_field_is_not_a_verdict(self):
        self.assertIn("R1-001", self.check(row(verdict_source="report:")))

    def test_freehand_blocker_rejected(self):
        """A blocker nothing can group by shows the same obstruction up three times."""
        self.assertIn("R1-001", self.check(row(blocked_by="waiting on the cloud thing")))

    def test_duplicate_gate_id(self):
        self.assertIn("R1-002", self.check(row(), row(title="second")))

    def test_three_segment_id_is_allowed(self):
        self.assertEqual(self.check(row(gate_id="bw.capture.quiet")), set())

    def test_one_segment_id_rejected(self):
        self.assertIn("R1-002", self.check(row(gate_id="strip")))

    def test_unicode_gate_id_rejected(self):
        self.assertIn("R1-002", self.check(row(gate_id="démo.ok")))

    def test_provider_blocker_on_non_external_gate(self):
        """Deferring our own work under a provider's name is the failure this catches."""
        self.assertIn("R1-003", self.check(
            row(evidence_class=gl.LOCAL_PROVABLE, blocked_by="provider:hosting")))

    def test_external_gate_must_be_blocked(self):
        self.assertIn("R1-004", self.check(
            row(evidence_class=gl.EXTERNAL, blocked_by=gl.NO_BLOCKER,
                runner="-", verdict_source=gl.VERDICT_NONE, prereq="a real account")))

    def test_external_gate_blocked_by_our_own_code(self):
        """`external` is about third parties. A gate held by our unwritten decoder is
        local work, and calling it external is how it stops being scheduled."""
        found = self.check(row(evidence_class=gl.EXTERNAL, blocked_by="E2-decoder-absent",
                               runner="-", verdict_source=gl.VERDICT_NONE,
                               prereq="a real account"))
        self.assertIn("R1-004", found)

    def test_external_gate_may_not_claim_a_verdict_source(self):
        found = self.check(row(evidence_class=gl.EXTERNAL, blocked_by="provider:identity",
                               runner="-", verdict_source=gl.VERDICT_EXIT,
                               prereq="a Steamworks partner account"))
        self.assertIn("R1-004", found)

    def test_local_provable_may_not_carry_a_prereq(self):
        self.assertIn("R1-005", self.check(row(prereq="a Linux host")))

    def test_local_linux_must_carry_a_prereq(self):
        self.assertIn("R1-005", self.check(
            row(evidence_class=gl.LOCAL_LINUX, prereq="-")))

    def test_local_linux_prereq_must_name_the_linux_thing(self):
        """'Needs Linux' is not a procurement item. 'Linux ELF at Builds/Linux64' is."""
        self.assertIn("R1-005", self.check(
            row(evidence_class=gl.LOCAL_LINUX, prereq="a fast machine")))
        self.assertEqual(self.check(
            row(evidence_class=gl.LOCAL_LINUX,
                prereq="Linux ELF at Builds/Linux64/LetGravityWaitServer; readelf")), set())

    def test_runner_required_unless_external(self):
        self.assertIn("R1-006", self.check(row(runner="-")))

    def test_adopted_runner_path_must_exist(self):
        self.assertIn("R1-010", self.check(row(runner="Tools/release/absent-runner.sh")))

    def test_adopted_runner_output_paths_need_not_exist_before_the_run(self):
        self.assertNotIn("R1-010", self.check(row(
            runner="python3 --output Tools/release/future-output.json "
                   "--evidence=Tools/release/future-evidence.json")))

    def test_proposed_runner_path_may_be_future_work(self):
        self.assertNotIn("R1-010", self.check(
            row(status=gl.PROPOSED, runner="Tools/release/absent-runner.sh")))

    def test_reporting_gate_may_not_declare_a_verdict(self):
        """The live case: the a2-evidence console job carries continue-on-error against
        an uncalibrated baseline. A verdict_source there would let R9 count a print
        statement as a pass."""
        self.assertIn("R1-007", self.check(
            row(status=gl.REPORTING, verdict_source=gl.VERDICT_EXIT)))

    def test_verdictless_gate_must_say_it_is_reporting(self):
        self.assertIn("R1-007", self.check(
            row(status=gl.READY, verdict_source=gl.VERDICT_NONE)))

    def test_not_evidence_gate_is_never_claimable(self):
        found = self.check(row(evidence_class=gl.NOT_EVIDENCE,
                               verdict_source=gl.VERDICT_EXIT))
        self.assertNotIn("R1-008", found,
                         "not-evidence is excluded from CLAIMABLE_CLASSES, so the rule "
                         "should be structurally unfireable; if it fires, the class set "
                         "and the rule have drifted apart")

    def test_contract_must_be_an_anchor_not_a_phase(self):
        self.assertIn("R1-009", self.check(row(contract="Phase E")))
        self.assertEqual(self.check(row(contract="§C16, E2")), set())


class DerivedStateTests(LedgerFixture):
    """Adoption and blockedness are orthogonal; the summary must not conflate them."""

    def load(self, *rows: str) -> gl.Ledger:
        return gl.load(self.write(*rows))

    def test_adopted_and_blocked_is_expressible(self):
        """Tools/evidence/scale_report.py is exactly this: adopted, and waiting on a
        Linux host that does not exist. A one-axis status column cannot say it."""
        gate = self.load(row(status=gl.READY, blocked_by="no-server-build",
                             evidence_class=gl.LOCAL_LINUX,
                             prereq="Linux ELF server build")).gates[0]
        self.assertTrue(gate.is_blocked)
        self.assertFalse(gate.runnable_now)
        self.assertTrue(gate.claimable, "class and verdict allow a claim; the inputs do not")

    def test_proposed_and_unblocked_is_expressible(self):
        gate = self.load(row(status=gl.PROPOSED)).gates[0]
        self.assertFalse(gate.is_blocked)
        self.assertFalse(gate.runnable_now, "a candidate may not be cited by a release")

    def test_claimable_now_excludes_reporting_only(self):
        ledger = self.load(row(gate_id="a.one"),
                           row(gate_id="a.two", status=gl.REPORTING,
                               verdict_source=gl.VERDICT_NONE))
        self.assertEqual(gl.summarise(ledger)["claimable_now"], 1)

    def test_blockers_ordered_by_how_much_they_hold(self):
        ledger = self.load(
            row(gate_id="a.one", blocked_by="no-server-build",
                evidence_class=gl.LOCAL_LINUX, prereq="Linux ELF"),
            row(gate_id="a.two", blocked_by="no-server-build",
                evidence_class=gl.LOCAL_LINUX, prereq="Linux ELF"),
            row(gate_id="a.three", blocked_by="no-git-remote"))
        self.assertEqual(list(ledger.blockers()), ["no-server-build", "no-git-remote"])


class RealLedgerTests(unittest.TestCase):
    """Against the shipped table, not a fixture.

    These are the rows the release process leans on. A change that makes an audit go
    green by editing one of them fails here instead.
    """

    @classmethod
    def setUpClass(cls):
        cls.ledger = gl.load(gl.DEFAULT_LEDGER)

    def test_real_ledger_is_closed(self):
        findings = gl.check(self.ledger)
        self.assertEqual(findings, [],
                         "\n".join(f.render() for f in findings))

    def test_provider_gates_stay_external(self):
        """Provider rows still selected by the launch posture remain external."""
        expected = {
            "registry.reachability", "identity.provider", "scale.realnetwork",
            "sec.signing", "stage.deploy", "audit.publicsoak", "audit.cost",
        }
        self.assertEqual(
            {gate.gate_id for gate in self.ledger.of_class(gl.EXTERNAL)}, expected)
        for gate_id in sorted(expected):
            with self.subTest(gate_id=gate_id):
                gate = self.ledger.by_id(gate_id)
                self.assertIsNotNone(gate, f"{gate_id} left the ledger")
                self.assertEqual(gate.evidence_class, gl.EXTERNAL)
                self.assertFalse(gate.claimable)

    def test_commercial_anticheat_gate_is_retired_by_adr0009_launch_posture(self):
        gate = self.ledger.by_id("sec.anticheat")
        self.assertIsNotNone(gate)
        self.assertEqual(gate.status, gl.RETIRED)
        self.assertEqual(gate.evidence_class, gl.NOT_EVIDENCE)
        self.assertEqual(gate.blocked_by, gl.NO_BLOCKER)
        self.assertIn("ADR-0009", gate.contract)
        self.assertFalse(gate.claimable)

    def test_scale_cpu_gates_are_unblocked_after_strip_clean_candidate(self):
        """E8 drives the production controller and the current native candidate has
        matching green managed-payload and ELF receipts. The proposed scale gates are
        therefore missing Linux runs, not still blocked on server stripping."""
        for gate_id in ("scale.serverframe", "scale.overrun"):
            with self.subTest(gate_id=gate_id):
                self.assertEqual(self.ledger.by_id(gate_id).blocked_by,
                                 gl.NO_BLOCKER)

    def test_existing_native_artifact_removes_generic_no_server_build_blocker(self):
        self.assertEqual(self.ledger.blocked_by("no-server-build"), [])
        self.assertEqual(self.ledger.by_id("strip.elf").blocked_by, "none")
        for gate_id in ("version.fleet", "version.rollback", "version.compat"):
            with self.subTest(gate_id=gate_id):
                self.assertEqual(self.ledger.by_id(gate_id).blocked_by,
                                 "no-recorded-fleet")
        self.assertEqual(self.ledger.by_id("chaos.wrap").blocked_by,
                         "no-compressed-counter-build")
        self.assertEqual(self.ledger.by_id("chaos.overrun").blocked_by,
                         "no-chaos-injection-build")

    def test_console_evidence_is_reporting_only(self):
        """It carries continue-on-error against an uncalibrated baseline, and the job's
        own comment says so. Promoting it to a verdict without calibrating first is how
        §C9's own warning — training people to clear the console — comes true."""
        gate = self.ledger.by_id("ci.consoleevidence")
        self.assertEqual(gate.status, gl.REPORTING)
        self.assertFalse(gate.has_verdict)

    def test_contenthash_tools_verifier_is_adopted_but_waits_for_unity_emissions(self):
        gate = self.ledger.by_id("version.contenthash")
        self.assertEqual(gate.status, gl.READY)
        self.assertEqual(gate.blocked_by, "no-contenthash-emissions")
        self.assertIn("Tools/release/verify-contenthash-repro.py", gate.runner)
        self.assertNotIn("--recompute", gate.runner)

    def test_traversal_capture_is_adopted_but_waits_for_netcode_type_map(self):
        gate = self.ledger.by_id("bw.capture.traversal")
        self.assertEqual(gate.status, gl.READY)
        self.assertEqual(gate.blocked_by, "no-netcode-framing-type-map")
        self.assertIn("--gate bw.capture.traversal", gate.runner)
        self.assertIn("runtime profile and echo are implemented", gate.note)
        self.assertIn("framing.tsv", gate.note)

    def test_every_linux_only_gate_names_its_artifact(self):
        for gate in self.ledger.of_class(gl.LOCAL_LINUX):
            with self.subTest(gate_id=gate.gate_id):
                self.assertNotEqual(gate.prereq, "-")
                self.assertTrue(
                    any(h in gate.prereq.lower() for h in gl.LINUX_PREREQ_HINTS),
                    f"{gate.gate_id} prereq '{gate.prereq}' names no Linux artifact")

    def test_synthetic_capture_gate_is_not_evidence(self):
        """Tools/wire/synth.py enforces this in code with two independent tags. The
        ledger must agree, or the two disagree about the same fact."""
        self.assertEqual(self.ledger.by_id("bw.synthetic").evidence_class,
                         gl.NOT_EVIDENCE)
        self.assertEqual(self.ledger.by_id("scale.dryrun").evidence_class,
                         gl.NOT_EVIDENCE)

    def test_no_gate_is_claimable_while_blocked(self):
        for gate in self.ledger.gates:
            if gate.is_blocked:
                self.assertFalse(gate.runnable_now, gate.gate_id)


if __name__ == "__main__":
    unittest.main()
