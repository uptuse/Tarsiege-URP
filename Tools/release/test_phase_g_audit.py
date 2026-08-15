from __future__ import annotations

import hashlib
import tempfile
import unittest
from pathlib import Path

import gate_ledger as gl
import phase_g_audit as audit


class PhaseGAuditTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        evidence = self.root / "proof.json"
        evidence.write_text("{}\n", encoding="utf-8")
        self.proof = evidence
        self.sha = hashlib.sha256(evidence.read_bytes()).hexdigest()

    def ledger(self, evidence_class="local-provable", blocked="none") -> gl.Ledger:
        return gl.Ledger([gl.Gate(
            "one.gate", "R9", "One", evidence_class, "ready", "python3",
            "exit-code" if evidence_class != "external" else "none", blocked,
            "-" if evidence_class == "local-provable" else "provider account",
            "R9", "note", 1)])

    def receipt(self, **changes) -> audit.Receipt:
        values = dict(gate_id="one.gate", outcome="pass", evidence="proof.json",
                      sha256=self.sha, recorded_at="2026-08-14T00:00:00Z",
                      provenance="local-run", note="focused gate output", line=2)
        values.update(changes)
        return audit.Receipt(**values)

    def test_local_receipt_digest_and_class_pass(self):
        ledger = self.ledger()
        self.assertEqual(audit.class_findings(ledger, [self.receipt()], self.root), [])
        self.assertEqual(audit.ship_findings(ledger, [self.receipt()]), [])

    def test_digest_drift_fails(self):
        findings = audit.class_findings(
            self.ledger(), [self.receipt(sha256="0" * 64)], self.root)
        self.assertTrue(any("digest mismatch" in item for item in findings))

    def test_external_receipt_cannot_claim_local_provenance(self):
        ledger = self.ledger("external", "provider:hosting")
        findings = audit.class_findings(ledger, [self.receipt()], self.root)
        self.assertTrue(any("external evidence" in item for item in findings))

    def test_ship_refuses_missing_and_blocked(self):
        ledger = self.ledger(blocked="no-server-build")
        findings = audit.ship_findings(ledger, [])
        self.assertTrue(any("blocked" in item for item in findings))
        self.assertTrue(any("no evidence" in item for item in findings))

    def test_real_receipt_ledger_is_valid(self):
        receipts = audit.load_receipts(audit.DEFAULT_EVIDENCE)
        self.assertTrue(receipts, "an adopted pass must remain registered")
        ledger = gl.load(gl.DEFAULT_LEDGER)
        self.assertEqual(audit.class_findings(ledger, receipts, audit.ROOT), [])


if __name__ == "__main__":
    unittest.main()
