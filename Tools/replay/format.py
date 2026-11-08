#!/usr/bin/env python3
"""Versioned, bounded Tarsiege replay container (G5a).

The container stores opaque records produced by the declared wire layer.  It does not
guess Netcode framing or deserialize simulation state.  Construction and parsing are
strict: corrupt, truncated, oversized, unordered, or internally contradictory input is
rejected instead of repaired.
"""

from __future__ import annotations

import argparse
import binascii
import hashlib
import json
import os
import re
import struct
import sys
import tempfile
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Iterable


MAGIC = b"TSRP"
INDEX_MAGIC = b"RIDX"
CONTAINER_VERSION = 1

FLAG_FINALIZED = 1 << 0
FLAG_SOURCE_TRUNCATED = 1 << 1
FLAG_HAS_GAPS = 1 << 2
FLAG_SHEDDING_OCCURRED = 1 << 3
KNOWN_FLAGS = (FLAG_FINALIZED | FLAG_SOURCE_TRUNCATED | FLAG_HAS_GAPS |
               FLAG_SHEDDING_OCCURRED)

KIND_WIRE = 1
KIND_GAP = 2

GAP_SHEDDING = 1
GAP_SOURCE_MISSING = 2
GAP_PROCESS_RESTART = 3
GAP_REASONS = {
    GAP_SHEDDING: "shedding",
    GAP_SOURCE_MISSING: "source-missing",
    GAP_PROCESS_RESTART: "process-restart",
}
GAP_REASON_IDS = {value: key for key, value in GAP_REASONS.items()}

MAX_FILE_BYTES = 256 * 1024 * 1024
MAX_RECORDS = 1_000_000
MAX_PAYLOAD_BYTES = 1024 * 1024
MAX_PATH_CHARS = 1024
MAX_SEQUENCE = (1 << 63) - 1
MAX_TICK = (1 << 64) - 1
UNKNOWN_COUNT = (1 << 64) - 1

# The final two words are CRC32(prefix) and reserved-zero.
HEADER_PREFIX = struct.Struct("<4sHHI32sIIQQQ")
HEADER = struct.Struct("<4sHHI32sIIQQQII")
RECORD_HEADER = struct.Struct("<BBHQQII")
GAP_PAYLOAD = struct.Struct("<QQQQB7x")
INDEX_HEADER = struct.Struct("<4sIII")
INDEX_ENTRY = struct.Struct("<QQQB7x")

_SHA256 = re.compile(r"\A[0-9a-f]{64}\Z")


class ReplayError(RuntimeError):
    """Replay input or requested output is not valid under this format."""


def _uint(value: Any, label: str, maximum: int) -> int:
    if isinstance(value, bool) or not isinstance(value, int):
        raise ReplayError(f"{label} must be an integer")
    if not 0 <= value <= maximum:
        raise ReplayError(f"{label} must be in [0, {maximum}]")
    return value


def _content_hash(value: Any) -> str:
    if not isinstance(value, str) or not _SHA256.match(value):
        raise ReplayError("content_hash must be a lowercase 64-hex SHA-256")
    return value


def _path(value: Path | str, label: str) -> Path:
    text = os.fspath(value)
    if not isinstance(text, str) or not text or "\x00" in text:
        raise ReplayError(f"{label} must be a non-empty filesystem path")
    if len(text) > MAX_PATH_CHARS:
        raise ReplayError(f"{label} exceeds {MAX_PATH_CHARS} characters")
    return Path(text)


def _crc(data: bytes) -> int:
    return binascii.crc32(data) & 0xFFFFFFFF


@dataclass(frozen=True)
class Gap:
    start_tick: int
    end_tick: int
    dropped_records: int | None
    dropped_bytes: int | None
    reason: str

    def __post_init__(self) -> None:
        _uint(self.start_tick, "gap.start_tick", MAX_TICK)
        _uint(self.end_tick, "gap.end_tick", MAX_TICK)
        if self.end_tick < self.start_tick:
            raise ReplayError("gap.end_tick must not precede gap.start_tick")
        if self.reason not in GAP_REASON_IDS:
            raise ReplayError(f"gap.reason must be one of {sorted(GAP_REASON_IDS)}")
        for name in ("dropped_records", "dropped_bytes"):
            value = getattr(self, name)
            if value is not None:
                _uint(value, f"gap.{name}", UNKNOWN_COUNT - 1)

    def encode(self) -> bytes:
        return GAP_PAYLOAD.pack(
            self.start_tick, self.end_tick,
            UNKNOWN_COUNT if self.dropped_records is None else self.dropped_records,
            UNKNOWN_COUNT if self.dropped_bytes is None else self.dropped_bytes,
            GAP_REASON_IDS[self.reason],
        )

    @staticmethod
    def decode(payload: bytes) -> "Gap":
        if len(payload) != GAP_PAYLOAD.size:
            raise ReplayError(
                f"gap payload is {len(payload)} bytes, expected {GAP_PAYLOAD.size}")
        if payload[33:] != b"\0" * 7:
            raise ReplayError("gap payload reserved bytes are non-zero")
        start, end, records, byte_count, reason_id = GAP_PAYLOAD.unpack(payload)
        reason = GAP_REASONS.get(reason_id)
        if reason is None:
            raise ReplayError(f"unknown gap reason {reason_id}")
        return Gap(start, end,
                   None if records == UNKNOWN_COUNT else records,
                   None if byte_count == UNKNOWN_COUNT else byte_count,
                   reason)

    def to_dict(self) -> dict[str, Any]:
        return {
            "start_tick": self.start_tick,
            "end_tick": self.end_tick,
            "dropped_records": self.dropped_records,
            "dropped_bytes": self.dropped_bytes,
            "reason": self.reason,
        }


@dataclass(frozen=True)
class Record:
    kind: int
    tick: int
    sequence: int
    payload: bytes
    gap: Gap | None = None

    def to_dict(self, include_payload: bool = False) -> dict[str, Any]:
        record: dict[str, Any] = {
            "kind": "wire" if self.kind == KIND_WIRE else "gap",
            "tick": self.tick,
            "sequence": self.sequence,
            "payload_bytes": len(self.payload),
            "payload_sha256": hashlib.sha256(self.payload).hexdigest(),
        }
        if self.gap is not None:
            record["gap"] = self.gap.to_dict()
        if include_payload:
            record["payload_hex"] = self.payload.hex()
        return record


@dataclass(frozen=True)
class Replay:
    protocol_version: int
    content_hash: str
    source_truncated: bool
    records: tuple[Record, ...]
    raw_sha256: str

    @property
    def gaps(self) -> tuple[Gap, ...]:
        return tuple(r.gap for r in self.records if r.gap is not None)

    @property
    def shedding_occurred(self) -> bool:
        return any(g.reason == "shedding" for g in self.gaps)

    @property
    def start_tick(self) -> int:
        return self.records[0].tick

    @property
    def end_tick(self) -> int:
        last = self.records[-1]
        return last.gap.end_tick if last.gap is not None else last.tick

    def to_dict(self) -> dict[str, Any]:
        return {
            "schema": CONTAINER_VERSION,
            "protocol_version": self.protocol_version,
            "content_hash": self.content_hash,
            "source_truncated": self.source_truncated,
            "has_gaps": bool(self.gaps),
            "shedding_occurred": self.shedding_occurred,
            "record_count": len(self.records),
            "start_tick": self.start_tick,
            "end_tick": self.end_tick,
            "sha256": self.raw_sha256,
            "records": [record.to_dict() for record in self.records],
        }


class ReplayWriter:
    """Build one replay in call order; records are never silently sorted."""

    def __init__(self, protocol_version: int, content_hash: str) -> None:
        self.protocol_version = _uint(protocol_version, "protocol_version", 0xFFFFFFFF)
        if self.protocol_version == 0:
            raise ReplayError("protocol_version must be greater than zero")
        self.content_hash = _content_hash(content_hash)
        self._records: list[Record] = []
        self._blocked_through_tick: int | None = None

    def _append(self, record: Record) -> None:
        if len(self._records) >= MAX_RECORDS:
            raise ReplayError(f"record count exceeds {MAX_RECORDS}")
        if self._blocked_through_tick is not None and record.tick <= self._blocked_through_tick:
            raise ReplayError(
                f"record tick {record.tick} overlaps prior gap through "
                f"{self._blocked_through_tick}")
        if self._records:
            previous = self._records[-1]
            if (record.tick, record.sequence) <= (previous.tick, previous.sequence):
                raise ReplayError("records must be strictly ordered by (tick, sequence)")
        self._records.append(record)
        if record.gap is not None:
            self._blocked_through_tick = record.gap.end_tick

    def add_wire(self, tick: int, sequence: int, payload: bytes | bytearray) -> None:
        tick = _uint(tick, "record.tick", MAX_TICK)
        sequence = _uint(sequence, "record.sequence", MAX_SEQUENCE)
        if not isinstance(payload, (bytes, bytearray)):
            raise ReplayError("record.payload must be bytes")
        data = bytes(payload)
        if not data:
            raise ReplayError("wire payload must not be empty")
        if len(data) > MAX_PAYLOAD_BYTES:
            raise ReplayError(f"wire payload exceeds {MAX_PAYLOAD_BYTES} bytes")
        self._append(Record(KIND_WIRE, tick, sequence, data))

    def add_gap(self, start_tick: int, end_tick: int, *, reason: str,
                dropped_records: int | None = None,
                dropped_bytes: int | None = None) -> None:
        gap = Gap(start_tick, end_tick, dropped_records, dropped_bytes, reason)
        self._append(Record(KIND_GAP, gap.start_tick, 0, gap.encode(), gap))

    def to_bytes(self, *, source_truncated: bool = False) -> bytes:
        if not isinstance(source_truncated, bool):
            raise ReplayError("source_truncated must be a bool")
        if not self._records:
            raise ReplayError("a replay must contain at least one wire or gap record")

        body = bytearray()
        entries = bytearray()
        offsets: list[int] = []
        for record in self._records:
            offset = HEADER.size + len(body)
            offsets.append(offset)
            body.extend(RECORD_HEADER.pack(
                record.kind, 0, 0, record.tick, record.sequence,
                len(record.payload), _crc(record.payload)))
            body.extend(record.payload)
            entries.extend(INDEX_ENTRY.pack(offset, record.tick, record.sequence, record.kind))

        index_offset = HEADER.size + len(body)
        index = INDEX_HEADER.pack(INDEX_MAGIC, len(self._records), INDEX_ENTRY.size,
                                  _crc(bytes(entries))) + bytes(entries)
        gaps = [record.gap for record in self._records if record.gap is not None]
        flags = FLAG_FINALIZED
        if source_truncated:
            flags |= FLAG_SOURCE_TRUNCATED
        if gaps:
            flags |= FLAG_HAS_GAPS
        if any(gap.reason == "shedding" for gap in gaps):
            flags |= FLAG_SHEDDING_OCCURRED
        end_tick = (self._records[-1].gap.end_tick if self._records[-1].gap is not None
                    else self._records[-1].tick)
        prefix = HEADER_PREFIX.pack(
            MAGIC, CONTAINER_VERSION, HEADER.size, self.protocol_version,
            bytes.fromhex(self.content_hash), flags, len(self._records), index_offset,
            self._records[0].tick, end_tick)
        header = prefix + struct.pack("<II", _crc(prefix), 0)
        return header + bytes(body) + index

    def write(self, path: Path | str, *, source_truncated: bool = False,
              overwrite: bool = False) -> Path:
        destination = _path(path, "output path")
        if destination.exists() and not overwrite:
            raise ReplayError(f"refusing to overwrite {destination}")
        if not destination.parent.is_dir():
            raise ReplayError(f"output parent does not exist: {destination.parent}")
        data = self.to_bytes(source_truncated=source_truncated)
        fd, temporary = tempfile.mkstemp(prefix=f".{destination.name}.",
                                         dir=str(destination.parent))
        try:
            with os.fdopen(fd, "wb") as stream:
                stream.write(data)
                stream.flush()
                os.fsync(stream.fileno())
            os.replace(temporary, destination)
        except BaseException:
            try:
                os.unlink(temporary)
            except FileNotFoundError:
                pass
            raise
        return destination


def parse_bytes(data: bytes | bytearray, *, max_file_bytes: int = MAX_FILE_BYTES,
                max_records: int = MAX_RECORDS,
                max_payload_bytes: int = MAX_PAYLOAD_BYTES) -> Replay:
    if not isinstance(data, (bytes, bytearray)):
        raise ReplayError("replay input must be bytes")
    raw = bytes(data)
    for value, label, ceiling in ((max_file_bytes, "max_file_bytes", MAX_FILE_BYTES),
                                  (max_records, "max_records", MAX_RECORDS),
                                  (max_payload_bytes, "max_payload_bytes", MAX_PAYLOAD_BYTES)):
        if isinstance(value, bool) or not isinstance(value, int) or not 1 <= value <= ceiling:
            raise ReplayError(f"{label} must be an integer in [1, {ceiling}]")
    if len(raw) > max_file_bytes:
        raise ReplayError(f"replay exceeds {max_file_bytes} bytes")
    if len(raw) < HEADER.size:
        raise ReplayError("truncated replay header")

    unpacked = HEADER.unpack_from(raw)
    (magic, version, header_size, protocol_version, content_hash_bytes, flags,
     record_count, index_offset, start_tick, end_tick, header_crc, reserved) = unpacked
    if magic != MAGIC:
        raise ReplayError("bad replay magic")
    if version != CONTAINER_VERSION:
        raise ReplayError(f"unsupported replay version {version}")
    if header_size != HEADER.size:
        raise ReplayError(f"unsupported header size {header_size}")
    if reserved != 0:
        raise ReplayError("replay header reserved bits are non-zero")
    if _crc(raw[:HEADER_PREFIX.size]) != header_crc:
        raise ReplayError("replay header checksum mismatch")
    if flags & ~KNOWN_FLAGS:
        raise ReplayError("replay header contains unknown flags")
    if not flags & FLAG_FINALIZED:
        raise ReplayError("replay is not finalized; physical truncation is not a valid container")
    if protocol_version == 0:
        raise ReplayError("protocol_version must be greater than zero")
    if not 1 <= record_count <= max_records:
        raise ReplayError(f"record_count must be in [1, {max_records}]")
    if not HEADER.size <= index_offset <= len(raw) - INDEX_HEADER.size:
        raise ReplayError("index offset is outside the file")

    cursor = HEADER.size
    records: list[Record] = []
    offsets: list[int] = []
    blocked_through: int | None = None
    while len(records) < record_count:
        offset = cursor
        if cursor + RECORD_HEADER.size > index_offset:
            raise ReplayError("truncated record header before index")
        kind, record_flags, record_reserved, tick, sequence, length, checksum = \
            RECORD_HEADER.unpack_from(raw, cursor)
        cursor += RECORD_HEADER.size
        if record_flags != 0 or record_reserved != 0:
            raise ReplayError("record reserved fields are non-zero")
        if kind not in (KIND_WIRE, KIND_GAP):
            raise ReplayError(f"unknown record kind {kind}")
        if sequence > MAX_SEQUENCE:
            raise ReplayError("record sequence exceeds signed comparison domain")
        limit = GAP_PAYLOAD.size if kind == KIND_GAP else max_payload_bytes
        if length > limit:
            raise ReplayError(f"record payload exceeds {limit} bytes")
        if kind == KIND_WIRE and length == 0:
            raise ReplayError("wire payload must not be empty")
        if cursor + length > index_offset:
            raise ReplayError("truncated record payload before index")
        payload = raw[cursor:cursor + length]
        cursor += length
        if _crc(payload) != checksum:
            raise ReplayError("record payload checksum mismatch")
        gap = Gap.decode(payload) if kind == KIND_GAP else None
        if gap is not None and (tick != gap.start_tick or sequence != 0):
            raise ReplayError("gap record header contradicts its payload")
        if blocked_through is not None and tick <= blocked_through:
            raise ReplayError("record overlaps a prior declared gap")
        if records and (tick, sequence) <= (records[-1].tick, records[-1].sequence):
            raise ReplayError("records are not strictly ordered by (tick, sequence)")
        records.append(Record(kind, tick, sequence, payload, gap))
        offsets.append(offset)
        if gap is not None:
            blocked_through = gap.end_tick

    if cursor != index_offset:
        raise ReplayError("unindexed bytes exist between records and index")
    if index_offset + INDEX_HEADER.size > len(raw):
        raise ReplayError("truncated replay index header")
    index_magic, index_count, entry_size, index_crc = INDEX_HEADER.unpack_from(raw, index_offset)
    if index_magic != INDEX_MAGIC:
        raise ReplayError("bad replay index magic")
    if index_count != record_count:
        raise ReplayError("index count contradicts replay header")
    if entry_size != INDEX_ENTRY.size:
        raise ReplayError(f"unsupported index entry size {entry_size}")
    entries_start = index_offset + INDEX_HEADER.size
    entries_length = record_count * INDEX_ENTRY.size
    if entries_start + entries_length != len(raw):
        raise ReplayError("replay index is truncated or has trailing bytes")
    entries = raw[entries_start:]
    if _crc(entries) != index_crc:
        raise ReplayError("replay index checksum mismatch")
    for position, record in enumerate(records):
        entry_offset = position * INDEX_ENTRY.size
        if entries[entry_offset + 25:entry_offset + 32] != b"\0" * 7:
            raise ReplayError(f"index entry {position} reserved bytes are non-zero")
        offset, tick, sequence, kind = INDEX_ENTRY.unpack_from(entries, entry_offset)
        if (offset, tick, sequence, kind) != (
                offsets[position], record.tick, record.sequence, record.kind):
            raise ReplayError(f"index entry {position} contradicts its record")

    computed_start = records[0].tick
    last = records[-1]
    computed_end = last.gap.end_tick if last.gap is not None else last.tick
    if (start_tick, end_tick) != (computed_start, computed_end):
        raise ReplayError("header tick range contradicts records")
    has_gaps = any(record.gap is not None for record in records)
    has_shedding = any(record.gap is not None and record.gap.reason == "shedding"
                       for record in records)
    if bool(flags & FLAG_HAS_GAPS) != has_gaps:
        raise ReplayError("HAS_GAPS flag contradicts records")
    if bool(flags & FLAG_SHEDDING_OCCURRED) != has_shedding:
        raise ReplayError("SHEDDING_OCCURRED flag contradicts records")

    return Replay(
        protocol_version=protocol_version,
        content_hash=content_hash_bytes.hex(),
        source_truncated=bool(flags & FLAG_SOURCE_TRUNCATED),
        records=tuple(records), raw_sha256=hashlib.sha256(raw).hexdigest())


def load(path: Path | str, *, max_file_bytes: int = MAX_FILE_BYTES) -> Replay:
    location = _path(path, "input path")
    try:
        stat = location.stat()
    except OSError as exc:
        raise ReplayError(f"cannot stat {location}: {exc}") from exc
    if not location.is_file():
        raise ReplayError(f"input is not a regular file: {location}")
    if stat.st_size > max_file_bytes:
        raise ReplayError(f"replay exceeds {max_file_bytes} bytes")
    try:
        return parse_bytes(location.read_bytes(), max_file_bytes=max_file_bytes)
    except OSError as exc:
        raise ReplayError(f"cannot read {location}: {exc}") from exc


def golden_bytes() -> bytes:
    """Synthesize the stable schema-1 golden replay used by tests and reviewers."""
    writer = ReplayWriter(7, "ab" * 32)
    writer.add_wire(100, 1, b"\x54\x53\x01\x00command")
    writer.add_gap(101, 103, reason="shedding", dropped_records=3, dropped_bytes=144)
    writer.add_wire(104, 2, b"\x54\x53\x01\x00snapshot")
    return writer.to_bytes(source_truncated=True)


def _parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="validate or synthesize Let Gravity Wait replays")
    sub = parser.add_subparsers(dest="command", required=True)
    validate = sub.add_parser("validate", help="strictly validate a replay")
    validate.add_argument("path")
    validate.add_argument("--json", action="store_true")
    golden = sub.add_parser("synthesize-golden", help="write the deterministic test golden")
    golden.add_argument("path")
    golden.add_argument("--overwrite", action="store_true")
    return parser


def main(argv: Iterable[str] | None = None) -> int:
    args = _parser().parse_args(argv)
    try:
        if args.command == "validate":
            replay = load(args.path)
            if args.json:
                print(json.dumps(replay.to_dict(), sort_keys=True, separators=(",", ":")))
            else:
                print(f"OK schema={CONTAINER_VERSION} records={len(replay.records)} "
                      f"gaps={len(replay.gaps)} sha256={replay.raw_sha256}")
        else:
            destination = _path(args.path, "output path")
            if destination.exists() and not args.overwrite:
                raise ReplayError(f"refusing to overwrite {destination}")
            if not destination.parent.is_dir():
                raise ReplayError(f"output parent does not exist: {destination.parent}")
            data = golden_bytes()
            destination.write_bytes(data)
            print(f"wrote synthetic golden {destination} sha256={hashlib.sha256(data).hexdigest()}")
        return 0
    except ReplayError as exc:
        print(f"replay: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
