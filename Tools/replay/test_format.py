from __future__ import annotations

import hashlib
import struct
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

import format as replay_format
from format import (FLAG_HAS_GAPS, HEADER, HEADER_PREFIX, INDEX_ENTRY, INDEX_HEADER,
                    MAX_PAYLOAD_BYTES, ReplayError, ReplayWriter, golden_bytes,
                    load, parse_bytes)


HASH = "12" * 32


def basic_bytes() -> bytes:
    writer = ReplayWriter(3, HASH)
    writer.add_wire(10, 1, b"one")
    writer.add_wire(10, 2, b"two")
    writer.add_gap(11, 12, reason="source-missing")
    writer.add_wire(13, 3, b"three")
    return writer.to_bytes(source_truncated=True)


class WriterTests(unittest.TestCase):
    def test_round_trip_and_flags(self) -> None:
        replay = parse_bytes(basic_bytes())
        self.assertEqual(3, replay.protocol_version)
        self.assertEqual(HASH, replay.content_hash)
        self.assertTrue(replay.source_truncated)
        self.assertEqual((10, 13), (replay.start_tick, replay.end_tick))
        self.assertEqual("source-missing", replay.gaps[0].reason)

    def test_shedding_is_explicit(self) -> None:
        writer = ReplayWriter(1, HASH)
        writer.add_gap(7, 9, reason="shedding", dropped_records=4, dropped_bytes=None)
        replay = parse_bytes(writer.to_bytes())
        self.assertTrue(replay.shedding_occurred)
        self.assertEqual(4, replay.gaps[0].dropped_records)
        self.assertIsNone(replay.gaps[0].dropped_bytes)

    def test_calls_must_be_ordered(self) -> None:
        writer = ReplayWriter(1, HASH)
        writer.add_wire(2, 1, b"x")
        with self.assertRaisesRegex(ReplayError, "strictly ordered"):
            writer.add_wire(1, 1, b"y")

    def test_duplicate_order_key_refused(self) -> None:
        writer = ReplayWriter(1, HASH)
        writer.add_wire(2, 1, b"x")
        with self.assertRaises(ReplayError):
            writer.add_wire(2, 1, b"y")

    def test_record_inside_gap_refused(self) -> None:
        writer = ReplayWriter(1, HASH)
        writer.add_gap(2, 5, reason="process-restart")
        with self.assertRaisesRegex(ReplayError, "overlaps prior gap"):
            writer.add_wire(5, 1, b"x")

    def test_bad_hash_and_protocol_refused(self) -> None:
        with self.assertRaises(ReplayError):
            ReplayWriter(1, "ABC")
        with self.assertRaises(ReplayError):
            ReplayWriter(0, HASH)
        with self.assertRaises(ReplayError):
            ReplayWriter(True, HASH)

    def test_empty_and_oversized_payload_refused(self) -> None:
        writer = ReplayWriter(1, HASH)
        with self.assertRaises(ReplayError):
            writer.add_wire(1, 1, b"")
        with self.assertRaises(ReplayError):
            writer.add_wire(1, 1, b"x" * (MAX_PAYLOAD_BYTES + 1))

    def test_empty_replay_refused(self) -> None:
        with self.assertRaises(ReplayError):
            ReplayWriter(1, HASH).to_bytes()

    def test_write_is_no_clobber_by_default(self) -> None:
        writer = ReplayWriter(1, HASH)
        writer.add_wire(1, 1, b"x")
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary) / "test.tsrp"
            writer.write(path)
            with self.assertRaisesRegex(ReplayError, "overwrite"):
                writer.write(path)
            self.assertEqual(1, load(path).protocol_version)


class CorruptionTests(unittest.TestCase):
    def assert_bad(self, data: bytes | bytearray, text: str | None = None) -> None:
        context = self.assertRaisesRegex(ReplayError, text) if text else self.assertRaises(ReplayError)
        with context:
            parse_bytes(data)

    def test_every_prefix_truncation_is_refused(self) -> None:
        data = basic_bytes()
        for length in range(len(data)):
            with self.subTest(length=length):
                self.assert_bad(data[:length])

    def test_bad_magic_version_header_crc_and_reserved(self) -> None:
        original = basic_bytes()
        for offset in (0, 4, HEADER_PREFIX.size, HEADER.size - 1):
            damaged = bytearray(original)
            damaged[offset] ^= 1
            with self.subTest(offset=offset):
                self.assert_bad(damaged)

    def test_record_crc_detects_payload_corruption(self) -> None:
        damaged = bytearray(basic_bytes())
        damaged[HEADER.size + replay_format.RECORD_HEADER.size] ^= 0x40
        self.assert_bad(damaged, "payload checksum")

    def test_index_crc_detects_corruption(self) -> None:
        damaged = bytearray(basic_bytes())
        fields = HEADER.unpack_from(damaged)
        index_offset = fields[7]
        damaged[index_offset + INDEX_HEADER.size + 1] ^= 1
        self.assert_bad(damaged, "index checksum")

    def test_trailing_bytes_refused(self) -> None:
        self.assert_bad(basic_bytes() + b"junk", "trailing")

    def test_unknown_header_flag_refused_with_valid_crc(self) -> None:
        damaged = bytearray(basic_bytes())
        values = list(HEADER.unpack_from(damaged))
        values[5] |= 1 << 20
        prefix = HEADER_PREFIX.pack(*values[:10])
        damaged[:HEADER.size] = prefix + struct.pack("<II", replay_format._crc(prefix), 0)
        self.assert_bad(damaged, "unknown flags")

    def test_contradictory_gap_flag_refused(self) -> None:
        damaged = bytearray(basic_bytes())
        values = list(HEADER.unpack_from(damaged))
        values[5] &= ~FLAG_HAS_GAPS
        prefix = HEADER_PREFIX.pack(*values[:10])
        damaged[:HEADER.size] = prefix + struct.pack("<II", replay_format._crc(prefix), 0)
        self.assert_bad(damaged, "HAS_GAPS")

    def test_gap_reserved_bytes_refused_even_with_repaired_crc(self) -> None:
        damaged = bytearray(basic_bytes())
        first_length = replay_format.RECORD_HEADER.unpack_from(damaged, HEADER.size)[5]
        second = HEADER.size + replay_format.RECORD_HEADER.size + first_length
        second_length = replay_format.RECORD_HEADER.unpack_from(damaged, second)[5]
        third = second + replay_format.RECORD_HEADER.size + second_length
        gap_payload = third + replay_format.RECORD_HEADER.size
        damaged[gap_payload + 39] = 1
        checksum_offset = third + 24
        checksum = replay_format._crc(bytes(damaged[gap_payload:gap_payload + 40]))
        struct.pack_into("<I", damaged, checksum_offset, checksum)
        self.assert_bad(damaged, "gap payload reserved")

    def test_index_reserved_bytes_refused_even_with_repaired_crc(self) -> None:
        damaged = bytearray(basic_bytes())
        index_offset = HEADER.unpack_from(damaged)[7]
        entries_start = index_offset + INDEX_HEADER.size
        damaged[entries_start + 31] = 1
        entries = bytes(damaged[entries_start:])
        struct.pack_into("<I", damaged, index_offset + 12, replay_format._crc(entries))
        self.assert_bad(damaged, "index entry 0 reserved")

    def test_unbounded_parser_configuration_refused(self) -> None:
        for kwargs in ({"max_file_bytes": True}, {"max_records": 0},
                       {"max_payload_bytes": MAX_PAYLOAD_BYTES + 1}):
            with self.subTest(kwargs=kwargs), self.assertRaises(ReplayError):
                parse_bytes(basic_bytes(), **kwargs)


class GoldenAndCliTests(unittest.TestCase):
    # A format edit must consciously update this fingerprint and the documentation.
    GOLDEN_SHA256 = "e5e861100675a18c2a796032523e5871392e02405bcff9b72e9288723e809db5"

    def test_golden_is_deterministic_and_valid(self) -> None:
        first = golden_bytes()
        second = golden_bytes()
        self.assertEqual(first, second)
        self.assertEqual(self.GOLDEN_SHA256, hashlib.sha256(first).hexdigest())
        replay = parse_bytes(first)
        self.assertEqual(3, len(replay.records))
        self.assertTrue(replay.source_truncated)
        self.assertTrue(replay.shedding_occurred)

    def test_cli_validate_json(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary) / "golden.tsrp"
            path.write_bytes(golden_bytes())
            result = subprocess.run(
                [sys.executable, str(Path(replay_format.__file__)), "validate", str(path), "--json"],
                check=False, text=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
            self.assertEqual(0, result.returncode, result.stderr)
            self.assertEqual(3, __import__("json").loads(result.stdout)["record_count"])

    def test_cli_invalid_returns_two(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary) / "bad.tsrp"
            path.write_bytes(b"bad")
            result = subprocess.run(
                [sys.executable, str(Path(replay_format.__file__)), "validate", str(path)],
                check=False, text=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
            self.assertEqual(2, result.returncode)


if __name__ == "__main__":
    unittest.main()
