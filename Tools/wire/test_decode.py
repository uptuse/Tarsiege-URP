#!/usr/bin/env python3
"""Decoder/attribution adversarial tests.

Every fixture is synthesized in a temporary directory and is therefore decoder input,
never bandwidth evidence. Tests that exercise the positive provenance path explicitly
write a non-synthetic frame and a hash-bound sidecar.
"""

from __future__ import annotations

import json
import struct
import sys
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
if str(HERE) not in sys.path:
    sys.path.insert(0, str(HERE))

import attribute  # noqa: E402
import decode  # noqa: E402
import schema  # noqa: E402
import synth  # noqa: E402


class DecoderCase(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory(prefix="tarsiege-wire-test-")
        self.directory = Path(self.temporary.name)
        self.registry = schema.Registry.load(schema.REPO_ROOT)

    def tearDown(self) -> None:
        self.temporary.cleanup()

    def write(self, name: str, data: bytes) -> Path:
        path = self.directory / name
        path.write_bytes(data)
        return path

    def one_packet(self, udp_payload: bytes, *, synthetic_frame: bool = False) -> bytes:
        packet = synth.udp_packet(
            synth.LINKTYPE_ETHERNET, "10.0.0.2", "10.0.0.1", 51000, 7777,
            udp_payload,
        )
        return synth.write_pcap([packet], linktype=synth.LINKTYPE_ETHERNET)

    def ledger(self, data: bytes, name: str = "capture.pcap") -> attribute.Ledger:
        path = self.write(name, data)
        return attribute.Ledger(
            decode.decode_capture(path, self.registry, server_port=7777))


class ReconciliationTests(DecoderCase):
    def test_every_standard_fixture_balances_for_every_supported_synth_linktype(self):
        linktypes = (
            synth.LINKTYPE_ETHERNET, synth.LINKTYPE_LINUX_SLL,
            synth.LINKTYPE_LINUX_SLL2, synth.LINKTYPE_NULL,
            synth.LINKTYPE_LOOP, synth.LINKTYPE_RAW, synth.LINKTYPE_IPV4,
        )
        for linktype in linktypes:
            for name, data in synth.standard_fixtures(
                    self.registry, linktype=linktype).items():
                with self.subTest(linktype=linktype, fixture=name):
                    ledger = self.ledger(data, f"{linktype}-{name}")
                    self.assertEqual(ledger.accounted, ledger.capture.file_bytes)
                    self.assertFalse(ledger.findings)

    def test_a_short_link_header_is_residual_not_invented_overhead(self):
        ledger = self.ledger(synth.write_pcap(
            [b"abc"], linktype=synth.LINKTYPE_ETHERNET))
        self.assertEqual(ledger.unattributed[decode.REASON_TRUNCATED], 3)
        self.assertNotIn("ethernet", ledger.overhead)
        self.assertEqual(ledger.accounted, ledger.capture.file_bytes)

    def test_an_incomplete_fragment_is_named_and_balanced(self):
        frame = synth.build_frame(
            self.registry, [(1, synth.sample_command(self.registry, 1))])
        packets = synth.udp_packet_fragments(
            synth.LINKTYPE_ETHERNET, "10.0.0.2", "10.0.0.1", 51000, 7777,
            frame, fragment_bytes=24, drop_last=True)
        ledger = self.ledger(synth.write_pcap(
            packets, linktype=synth.LINKTYPE_ETHERNET))
        self.assertIn(decode.REASON_FRAGMENT_INCOMPLETE, ledger.unattributed)
        self.assertTrue(any(f.code == "E2-005" for f in ledger.findings))
        self.assertEqual(ledger.accounted, ledger.capture.file_bytes)

    def test_unknown_real_framing_is_a_stated_residual_never_zero_by_omission(self):
        payload = b"real-netcode-framing-is-not-declared"
        ledger = self.ledger(self.one_packet(payload))
        self.assertEqual(ledger.attributed_total, 0)
        self.assertEqual(
            ledger.unattributed[decode.REASON_NOT_TARSIEGE], len(payload))
        self.assertEqual(ledger.accounted, ledger.capture.file_bytes)

    def test_a_duplicate_frame_is_counted_gross_and_named_as_retransmitted(self):
        frame = synth.build_frame(
            self.registry, [(1, synth.sample_command(self.registry, 7))], sequence=7)
        packet = synth.udp_packet(
            synth.LINKTYPE_ETHERNET, "10.0.0.2", "10.0.0.1", 51000, 7777,
            frame)
        ledger = self.ledger(synth.write_pcap(
            [packet, packet], linktype=synth.LINKTYPE_ETHERNET))
        row = ledger.messages["NetworkPlayerOwnership.SubmitInputRpc"]
        self.assertEqual(row["gross_bytes"], row["net_bytes"] * 2)
        self.assertEqual(row["retransmitted_bytes"], row["net_bytes"])
        self.assertEqual(len(ledger.capture.retransmitted_packets), 1)


class MalformedCaptureTests(DecoderCase):
    def _mutated_packet(self, payload: bytes = b"payload") -> bytearray:
        return bytearray(synth.udp_packet(
            synth.LINKTYPE_ETHERNET, "10.0.0.2", "10.0.0.1", 51000, 7777,
            payload))

    def test_an_ipv4_total_smaller_than_its_header_is_not_sliced_with_a_negative_index(self):
        packet = self._mutated_packet()
        struct.pack_into(">H", packet, 14 + 2, 10)
        ledger = self.ledger(synth.write_pcap(
            [bytes(packet)], linktype=synth.LINKTYPE_ETHERNET))
        self.assertIn(decode.REASON_IP_LENGTH, ledger.unattributed)
        self.assertTrue(ledger.findings)
        self.assertEqual(ledger.accounted, ledger.capture.file_bytes)

    def test_a_partial_ip_datagram_is_never_decoded_as_complete(self):
        packet = bytes(self._mutated_packet())[:-1]
        ledger = self.ledger(synth.write_pcap(
            [packet], linktype=synth.LINKTYPE_ETHERNET))
        self.assertIn(decode.REASON_TRUNCATED, ledger.unattributed)
        self.assertEqual(ledger.attributed_total, 0)
        self.assertEqual(ledger.accounted, ledger.capture.file_bytes)

    def test_udp_lengths_below_the_header_or_above_the_capture_are_residual(self):
        for declared in (7, 10_000):
            packet = self._mutated_packet()
            struct.pack_into(">H", packet, 14 + 20 + 4, declared)
            with self.subTest(length=declared):
                ledger = self.ledger(synth.write_pcap(
                    [bytes(packet)], linktype=synth.LINKTYPE_ETHERNET),
                    f"udp-{declared}.pcap")
                self.assertEqual(ledger.attributed_total, 0)
                self.assertTrue(ledger.findings)
                self.assertEqual(ledger.accounted, ledger.capture.file_bytes)

    def test_record_caplen_cannot_exceed_the_file_snaplen(self):
        packet = bytes(self._mutated_packet())
        path = self.write("snaplen.pcap", synth.write_pcap(
            [packet], linktype=synth.LINKTYPE_ETHERNET, snaplen=8))
        with self.assertRaises(schema.CannotRun) as caught:
            decode.decode_capture(path, self.registry)
        self.assertIn("above the file snaplen", caught.exception.message)

    def test_timestamp_fraction_must_fit_the_declared_pcap_resolution(self):
        data = bytearray(synth.write_pcap(
            [bytes(self._mutated_packet())], linktype=synth.LINKTYPE_ETHERNET))
        struct.pack_into("<I", data, 24 + 4, 1_000_000)
        path = self.write("timestamp.pcap", bytes(data))
        with self.assertRaises(schema.CannotRun) as caught:
            decode.decode_capture(path, self.registry)
        self.assertIn("timestamp fraction", caught.exception.message)

    def test_protocol_drift_and_unknown_types_are_residual_findings(self):
        cases = (
            synth.build_frame(
                self.registry, [(1, synth.sample_command(self.registry, 1))],
                protocol_version=2),
            synth.build_frame(self.registry, [(65535, b"unknown")]),
        )
        for index, frame in enumerate(cases):
            with self.subTest(case=index):
                ledger = self.ledger(self.one_packet(frame), f"drift-{index}.pcap")
                self.assertTrue(ledger.findings)
                self.assertGreater(ledger.unattributed_total, 0)
                self.assertEqual(ledger.accounted, ledger.capture.file_bytes)


class ProvenanceTests(DecoderCase):
    def _valid_real_capture(self) -> tuple[Path, attribute.Ledger]:
        frame = synth.build_frame(
            self.registry, [(1, synth.sample_command(self.registry, 1))],
            synthetic=False)
        path = self.write("real.pcap", self.one_packet(frame))
        synth.write_provenance(path, synthetic=False, note="test declaration")
        ledger = attribute.Ledger(
            decode.decode_capture(path, self.registry, server_port=7777))
        return path, ledger

    def test_a_hash_bound_real_sidecar_allows_a_clean_non_synthetic_capture(self):
        path, ledger = self._valid_real_capture()
        allowed, reason = attribute.verdict(ledger, attribute.read_provenance(path))
        self.assertTrue(allowed, reason)

    def test_missing_synthetic_and_malformed_provenance_all_refuse(self):
        path, ledger = self._valid_real_capture()
        sidecar = path.with_suffix(path.suffix + attribute.PROVENANCE_SUFFIX)
        sidecar.unlink()
        self.assertFalse(attribute.verdict(ledger, None)[0])

        for malformed in ([], {"schema": 1}, {"schema": 1, "synthetic": "false"}):
            with self.subTest(provenance=malformed):
                sidecar.write_text(json.dumps(malformed), encoding="utf-8")
                with self.assertRaises(schema.CannotRun):
                    attribute.read_provenance(path)

    def test_a_sidecar_for_different_or_changed_bytes_is_not_provenance(self):
        path, _ = self._valid_real_capture()
        sidecar = path.with_suffix(path.suffix + attribute.PROVENANCE_SUFFIX)
        document = json.loads(sidecar.read_text(encoding="utf-8"))

        document["capture_file"] = "someone-elses.pcap"
        sidecar.write_text(json.dumps(document), encoding="utf-8")
        with self.assertRaises(schema.CannotRun):
            attribute.read_provenance(path)

        synth.write_provenance(path, synthetic=False)
        path.write_bytes(path.read_bytes() + b"changed")
        with self.assertRaises(schema.CannotRun):
            attribute.read_provenance(path)

    def test_synthetic_bytes_refuse_even_when_the_sidecar_lies(self):
        frame = synth.build_frame(
            self.registry, [(1, synth.sample_command(self.registry, 1))],
            synthetic=True)
        path = self.write("lying-sidecar.pcap", self.one_packet(frame))
        synth.write_provenance(path, synthetic=False, note="deliberately false")
        ledger = attribute.Ledger(
            decode.decode_capture(path, self.registry, server_port=7777))
        self.assertFalse(attribute.verdict(
            ledger, attribute.read_provenance(path))[0])

    def test_a_balanced_capture_with_decoder_findings_still_refuses_a_gate_verdict(self):
        frame = synth.build_frame(
            self.registry, [(65535, b"unknown")], synthetic=False)
        path = self.write("finding.pcap", self.one_packet(frame))
        synth.write_provenance(path, synthetic=False)
        ledger = attribute.Ledger(
            decode.decode_capture(path, self.registry, server_port=7777))
        self.assertEqual(ledger.accounted, ledger.capture.file_bytes)
        allowed, reason = attribute.verdict(ledger, attribute.read_provenance(path))
        self.assertFalse(allowed)
        self.assertIn("findings", reason)


if __name__ == "__main__":
    unittest.main(verbosity=2)
