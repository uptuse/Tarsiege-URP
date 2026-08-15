#!/usr/bin/env python3
#
# schema.py — the Tarsiege wire schema registry (E1).
#
# docs/MULTIPLAYER_E_G_EXECUTION_MAP.md § E1 states the problem this file exists for:
# "Today's tables cover the *sizes* of a codec and the *declarations* of RPCs; they do
# not describe a wire format." Tools/boundary/a2 can tell you that SubmitInputRpc is
# allowed to be 96 bytes. It cannot tell you what any of those bytes mean, in what
# order, at what precision. Bandwidth measured against that is bandwidth derived, which
# the plan forbids.
#
# This is the format, written down as data:
#
#   schema/types.tsv          how wide a type is, under each packing model
#   schema/quantization.tsv   what a field's bits MEAN
#   schema/messages.tsv       every declared unit of layout
#   schema/fields.tsv         every field, in wire order, with a width and a rule
#   schema/vectors.tsv        machine-readable inputs for the golden vectors
#   schema/framing.tsv        every layer of a capture, and whether it can be proven
#   schema/registry-history.tsv  the fingerprint each protocol version shipped with
#   schema/config.tsv         where to look
#
# FAIL-CLOSED, in the sense Tools/check-simulation-boundary.sh established: a rule that
# cannot run is not a rule that passed. A missing table, a malformed header, a wrong
# column count, an unknown type, a field with no width — each is reported under the code
# of the rule it defeated, and the run exits 2. There is no path through this file where
# an absent input produces a green tick.
#
# Exit codes:  0  every rule ran and passed
#              1  every rule ran; findings
#              2  a rule could not run (missing input, malformed data)
#
# Usage:
#   Tools/wire/schema.py [options]
#     --root DIR            analyse this tree instead of the repository (fixtures)
#     --print-fingerprint   print the registry fingerprint and exit
#     --print-registry      print the exact canonical text the fingerprint covers
#     --emit-view NAME      print codec-sizes | protocol-messages as the registry
#                           would generate it, for the E1 switchover
#     --json                machine-readable findings

from __future__ import annotations

import argparse
import hashlib
import math
import struct
import sys
from pathlib import Path

TOOL_DIR = Path(__file__).resolve().parent
REPO_ROOT = TOOL_DIR.parents[1]

EXIT_OK = 0
EXIT_FINDINGS = 1
EXIT_CANNOT_RUN = 2

CANNOT_RUN_MARKER = "RULE COULD NOT RUN"


class CannotRun(Exception):
    """An input the registry needs is missing or malformed. Always exit 2."""

    def __init__(self, code: str, message: str):
        super().__init__(message)
        self.code = code
        self.message = message


class Finding:
    """A rule ran and something is wrong. Exit 1."""

    __slots__ = ("code", "message")

    def __init__(self, code: str, message: str):
        self.code = code
        self.message = message

    def __repr__(self) -> str:  # pragma: no cover - debugging aid
        return f"Finding({self.code!r}, {self.message!r})"


# ---------------------------------------------------------------------------
# TSV reading. Strict on purpose.
#
# The A2 gate's `unable-*` fixtures exist because the failure a table-driven gate is
# most exposed to is not a wrong answer, it is a rule that stopped running and kept
# reporting OK. Every reader below refuses rather than coping: a header that does not
# match exactly, a row with the wrong number of columns, a duplicate key.
# ---------------------------------------------------------------------------

def read_table(path: Path, header: list[str], code: str) -> list[dict]:
    if not path.is_file():
        raise CannotRun(code, f"{path}: missing")
    try:
        text = path.read_text(encoding="utf-8")
    except OSError as exc:
        raise CannotRun(code, f"{path}: unreadable ({exc})") from exc

    rows: list[dict] = []
    seen_header = False
    for lineno, raw in enumerate(text.splitlines(), start=1):
        if raw.startswith("#") or not raw.strip():
            continue
        cells = raw.split("\t")
        if not seen_header:
            if cells != header:
                raise CannotRun(
                    code,
                    f"{path}:{lineno}: header is {cells!r}, expected {header!r}",
                )
            seen_header = True
            continue
        if len(cells) != len(header):
            raise CannotRun(
                code,
                f"{path}:{lineno}: {len(cells)} columns, expected {len(header)}",
            )
        row = dict(zip(header, cells))
        row["_line"] = lineno
        row["_path"] = path
        rows.append(row)

    if not seen_header:
        raise CannotRun(code, f"{path}: no header row")
    if not rows:
        raise CannotRun(code, f"{path}: header only, no rows")
    return rows


def read_keyvalue(path: Path, code: str) -> dict:
    rows = read_table(path, ["key", "value"], code)
    out: dict[str, str] = {}
    for row in rows:
        key = row["key"]
        if key in out:
            raise CannotRun(code, f"{path}:{row['_line']}: duplicate key {key!r}")
        out[key] = row["value"]
    return out


def read_a2_config_keyvalues(path: Path, code: str) -> dict:
    """Read scalar values from A2's mixed scalar/repeatable config table.

    The A2 boundary checker owns this file.  Its first section is a key/value table,
    while later protocol-governance rows deliberately use five columns for the
    repeatable ``state_struct`` and ``state_array`` records.  E1 only consumes the
    scalar sizing keys, but must still reject an unknown row shape instead of silently
    treating a damaged config as valid.
    """
    if not path.is_file():
        raise CannotRun(code, f"{path}: missing")
    try:
        text = path.read_text(encoding="utf-8")
    except OSError as exc:
        raise CannotRun(code, f"{path}: unreadable ({exc})") from exc

    out: dict[str, str] = {}
    seen_header = False
    for lineno, raw in enumerate(text.splitlines(), start=1):
        if raw.startswith("#") or not raw.strip():
            continue
        cells = raw.split("\t")
        if not seen_header:
            if cells != ["key", "value"]:
                raise CannotRun(
                    code,
                    f"{path}:{lineno}: header is {cells!r}, expected ['key', 'value']",
                )
            seen_header = True
            continue

        key = cells[0]
        if key in {"state_struct", "state_array"}:
            expected_columns = 5 if key == "state_struct" else 4
            if len(cells) != expected_columns:
                raise CannotRun(
                    code,
                    f"{path}:{lineno}: {key} has {len(cells)} columns, "
                    f"expected {expected_columns}",
                )
            continue
        if len(cells) != 2:
            raise CannotRun(
                code,
                f"{path}:{lineno}: {len(cells)} columns, expected 2",
            )
        if key in out:
            raise CannotRun(code, f"{path}:{lineno}: duplicate key {key!r}")
        out[key] = cells[1]

    if not seen_header:
        raise CannotRun(code, f"{path}: no header row")
    if not out:
        raise CannotRun(code, f"{path}: header only, no scalar rows")
    return out


def require_key(config: dict, key: str, path: Path, code: str) -> str:
    if key not in config:
        raise CannotRun(code, f"{path}: missing required key {key!r}")
    return config[key]


def _is_int(text: str) -> bool:
    try:
        int(text, 0)
    except (TypeError, ValueError):
        return False
    return True


def parse_int(text: str, what: str, code: str) -> int:
    try:
        return int(text, 0)
    except ValueError as exc:
        raise CannotRun(code, f"{what}: {text!r} is not an integer") from exc


# ---------------------------------------------------------------------------
# Codecs. One place that knows how a declared type becomes bytes.
# ---------------------------------------------------------------------------

SCALAR_FORMATS = {
    "u8": "<B",
    "i8": "<b",
    "u16": "<H",
    "i16": "<h",
    "u32": "<I",
    "i32": "<i",
    "u64": "<Q",
    "i64": "<q",
    "f32": "<f",
    "f64": "<d",
    "f32x3": "<3f",
    "u64x4": "<4Q",
}

CODEC_BITS = {name: struct.calcsize(fmt) * 8 for name, fmt in SCALAR_FORMATS.items()}
CODEC_BITS["bit"] = 1
CODEC_BITS["none"] = 0


def fixed_bytes_length(codec: str) -> int | None:
    if not codec.startswith("bytes") or not codec[5:].isdigit():
        return None
    length = int(codec[5:])
    return length if length > 0 else None


class Field:
    __slots__ = ("message", "order", "name", "type", "bits", "quantization",
                 "classification", "wire", "line", "path")

    def __init__(self, row: dict):
        self.message = row["message"]
        self.name = row["field"]
        self.type = row["type"]
        self.classification = row["classification"]
        self.quantization = row["quantization"]
        self.order = row["order"]
        self.bits = row["bits"]
        self.wire = row["wire"]
        self.line = row["_line"]
        self.path = row["_path"]

    @property
    def key(self) -> str:
        return f"{self.message}.{self.name}"


class Message:
    __slots__ = ("message_id", "name", "kind", "packing", "sendto", "delivery",
                 "max_size_bytes", "declared_size_bytes", "version_added", "note",
                 "line", "path")

    def __init__(self, row: dict):
        self.message_id = row["message_id"]
        self.name = row["name"]
        self.kind = row["kind"]
        self.packing = row["packing"]
        self.sendto = row["sendto"]
        self.delivery = row["delivery"]
        self.max_size_bytes = row["max_size_bytes"]
        self.declared_size_bytes = row["declared_size_bytes"]
        self.version_added = row["version_added"]
        self.note = row["note"]
        self.line = row["_line"]
        self.path = row["_path"]

    @property
    def wire_id(self) -> int | None:
        return None if self.message_id == "-" else int(self.message_id)


TYPES_HEADER = ["type", "codec", "bits_struct", "bits_rpc_param", "note"]
QUANT_HEADER = ["rule", "kind", "bits", "min", "max", "step", "note"]
MESSAGES_HEADER = ["message_id", "name", "kind", "packing", "sendto", "delivery",
                   "max_size_bytes", "declared_size_bytes", "version_added", "note"]
FIELDS_HEADER = ["message", "order", "field", "type", "bits", "quantization",
                 "classification", "wire", "note"]
VECTORS_HEADER = ["vector_id", "message", "field", "value"]
FRAMING_HEADER = ["layer", "bytes", "status", "reason_code", "evidence", "note"]
HISTORY_HEADER = ["protocol_version", "registry_fingerprint", "note"]

WIRE_KINDS = {"rpc", "netvar"}
# A config_layout has a canonical SIGNATURE and no byte layout. §C8 freezes
# SimulationConfig at match start and connection approval rejects a mismatched hash, so
# its field list is protocol — but nothing serializes the struct, and declaring a byte
# order for it would be inventing a format to make a table look complete. Its golden is
# a fingerprint row, like ProtocolMessageSchema, and it is treated as one.
SIGNATURE_ONLY_KINDS = {"config_layout"}
BYTE_LAYOUT_KINDS = {
    "rpc", "netvar", "state_codec", "connection_payload", "frame_header",
    "record_header"
}
LAYOUT_KINDS = BYTE_LAYOUT_KINDS | SIGNATURE_ONLY_KINDS
PACKINGS = {"struct_packed", "rpc_param"}


class Registry:
    """Every declaration, loaded and cross-referenced. Loading NEVER guesses."""

    def __init__(self, root: Path):
        self.root = root
        self.config_path = root / "Tools" / "wire" / "schema" / "config.tsv"
        self.config = read_keyvalue(self.config_path, "E1-001")

        registry_dir = require_key(self.config, "registry_dir", self.config_path,
                                   "E1-001")
        self.dir = root / registry_dir

        self.types_rows = read_table(self.dir / "types.tsv", TYPES_HEADER, "E1-001")
        self.quant_rows = read_table(self.dir / "quantization.tsv", QUANT_HEADER,
                                     "E1-001")
        self.message_rows = read_table(self.dir / "messages.tsv", MESSAGES_HEADER,
                                       "E1-001")
        self.field_rows = read_table(self.dir / "fields.tsv", FIELDS_HEADER, "E1-001")
        self.vector_rows = read_table(self.dir / "vectors.tsv", VECTORS_HEADER,
                                      "E1-001")
        self.framing_rows = read_table(self.dir / "framing.tsv", FRAMING_HEADER,
                                       "E1-001")
        self.history_rows = read_table(self.dir / "registry-history.tsv",
                                       HISTORY_HEADER, "E1-008")
        self.protocol_version = parse_int(
            self.history_rows[-1]["protocol_version"],
            f"{self.dir / 'registry-history.tsv'}: current protocol_version",
            "E1-008")

        self.types = self._index(self.types_rows, "type", "types.tsv")
        self.quantization = self._index(self.quant_rows, "rule", "quantization.tsv")

        self.messages: dict[str, Message] = {}
        for row in self.message_rows:
            message = Message(row)
            if message.name in self.messages:
                raise CannotRun(
                    "E1-001",
                    f"messages.tsv:{row['_line']}: duplicate message name "
                    f"{message.name!r}",
                )
            self.messages[message.name] = message

        self.fields: dict[str, list[Field]] = {}
        for row in self.field_rows:
            field = Field(row)
            if field.message not in self.messages:
                raise CannotRun(
                    "E1-001",
                    f"fields.tsv:{row['_line']}: field {field.name!r} names message "
                    f"{field.message!r}, which messages.tsv does not declare",
                )
            self.fields.setdefault(field.message, []).append(field)

        # A field with no parseable width is the most likely real edit — somebody adds
        # a field and forgets the column. It is a FINDING, reported by E1-002 against
        # that exact line, rather than an exception that takes the whole run to exit 2
        # under a rule code that says nothing about which field. Every size-computing
        # rule skips a message that contains one, so no arithmetic runs on a width
        # nobody declared.
        self.unsized: dict[str, list[Field]] = {}
        for name, fields in self.fields.items():
            broken = [f for f in fields if not _is_int(f.bits)]
            if broken:
                self.unsized[name] = broken

        # The A2 sizing model is READ from the A2 config, never restated here.
        a2_config_path = root / require_key(self.config, "a2_config", self.config_path,
                                            "E1-001")
        a2_config = read_a2_config_keyvalues(a2_config_path, "E1-006")
        self.framing_allowance = parse_int(
            require_key(a2_config, "rpc_framing_allowance_bytes", a2_config_path,
                        "E1-006"),
            f"{a2_config_path}: rpc_framing_allowance_bytes", "E1-006")
        self.size_ceiling = parse_int(
            require_key(a2_config, "message_max_size_ceiling_bytes", a2_config_path,
                        "E1-006"),
            f"{a2_config_path}: message_max_size_ceiling_bytes", "E1-006")

        self.frame_magic = parse_int(
            require_key(self.config, "frame_magic", self.config_path, "E1-001"),
            f"{self.config_path}: frame_magic", "E1-001")
        self.frame_flag_synthetic = parse_int(
            require_key(self.config, "frame_flag_synthetic", self.config_path,
                        "E1-001"),
            f"{self.config_path}: frame_flag_synthetic", "E1-001")

    # -- loading helpers ----------------------------------------------------

    @staticmethod
    def _index(rows: list[dict], key: str, label: str) -> dict:
        out: dict[str, dict] = {}
        for row in rows:
            value = row[key]
            if value in out:
                raise CannotRun(
                    "E1-001", f"{label}:{row['_line']}: duplicate {key} {value!r}")
            out[value] = row
        return out

    @classmethod
    def load(cls, root: Path) -> "Registry":
        return cls(root)

    def path(self, key: str, code: str) -> Path:
        return self.root / require_key(self.config, key, self.config_path, code)

    # -- widths -------------------------------------------------------------

    def type_bits(self, type_name: str, packing: str, code: str) -> int:
        """The width of a type under a packing model. An unknown type is an ERROR."""
        row = self.types.get(type_name)
        if row is None:
            raise CannotRun(
                code,
                f"types.tsv: no declared width for type {type_name!r}. An unknown type "
                f"is an error, not a zero — a gate that silently sized an unrecognised "
                f"field at nothing would pass exactly the change it exists to catch.",
            )
        column = "bits_struct" if packing == "struct_packed" else "bits_rpc_param"
        return parse_int(row[column], f"types.tsv:{row['_line']}: {column}", code)

    def codec_of(self, type_name: str, code: str) -> str:
        row = self.types.get(type_name)
        if row is None:
            raise CannotRun(code, f"types.tsv: no declared width for type "
                                  f"{type_name!r}")
        codec = row["codec"]
        if (codec not in CODEC_BITS and codec not in self.messages and
                fixed_bytes_length(codec) is None):
            raise CannotRun(
                code, f"types.tsv:{row['_line']}: unknown codec {codec!r}")
        return codec

    def sized(self, name: str) -> bool:
        return name not in self.unsized

    def encodable(self, name: str) -> bool:
        """Can this layout be encoded at all?

        A declared width that disagrees with its type, or a quantization rule that does
        not exist, makes the encoder undefined — not wrong, undefined. E1-002 and
        E1-003 report the declaration; E1-007 stays silent rather than crashing the run
        under a code that says nothing about which field is broken.
        """
        if not self.sized(name):
            return False
        message = self.messages[name]
        for field in self.wire_fields(name):
            if field.type not in self.types:
                return False
            if field.quantization not in self.quantization:
                return False
            row = self.types[field.type]
            column = ("bits_struct" if message.packing == "struct_packed"
                      else "bits_rpc_param")
            if not _is_int(row[column]) or int(row[column], 0) != int(field.bits, 0):
                return False
        return True

    def wire_fields(self, name: str) -> list[Field]:
        return [f for f in self.ordered_fields(name) if f.wire == "1"]

    def ordered_fields(self, name: str) -> list[Field]:
        # A non-integer order is a finding from E1-005, not a crash here.
        return sorted(self.fields.get(name, []),
                      key=lambda f: (0, int(f.order), "") if _is_int(f.order)
                      else (1, 0, f.order))

    def field_bits(self, field: Field, code: str = "E1-002") -> int:
        if field.bits.strip() == "" or field.bits == "-":
            raise CannotRun(
                code,
                f"fields.tsv:{field.line}: {field.key} has no declared bit width. "
                f"Every field has a bit width and a quantization rule.",
            )
        return parse_int(field.bits, f"fields.tsv:{field.line}: bits", code)

    # -- layout -------------------------------------------------------------

    def bit_groups(self, name: str, code: str = "E1-004") -> list[list[Field]]:
        """Maximal runs of sub-byte fields, in wire order.

        A run is packed LSB-first into ceil(sum/8) bytes: the first field of the run
        occupies the low bits of the first byte. PlayerMovementStateCodec.PackFlags is
        exactly one such run of five bools.
        """
        groups: list[list[Field]] = []
        current: list[Field] = []
        for field in self.wire_fields(name):
            bits = self.field_bits(field, code)
            if bits > 0 and bits % 8 != 0:
                current.append(field)
            elif current:
                groups.append(current)
                current = []
        if current:
            groups.append(current)
        return groups

    def layout_bytes(self, name: str, code: str = "E1-004") -> int:
        """Size under the run model: each bit group rounds to a byte boundary."""
        total = 0
        run = 0
        for field in self.wire_fields(name):
            bits = self.field_bits(field, code)
            if bits > 0 and bits % 8 != 0:
                run += bits
                continue
            if run:
                total += (run + 7) // 8
                run = 0
            total += bits // 8
        if run:
            total += (run + 7) // 8
        return total

    def round_once_bytes(self, name: str, code: str = "E1-004") -> int:
        """Size under A2's model: sum every bit, round once.

        codec-sizes.tsv documents this as what A2-006 does. It is the correct answer
        only when the layout has at most one bit group; E1-009 is the rule that says so.
        """
        total = sum(self.field_bits(f, code) for f in self.wire_fields(name))
        return (total + 7) // 8

    # -- fingerprints -------------------------------------------------------

    def signature(self, name: str, code: str = "E1-007") -> str:
        """The canonical wire signature A2-007 derives schema_fingerprint from."""
        message = self.messages[name]
        if message.kind in SIGNATURE_ONLY_KINDS:
            fields = "|".join(
                f"{f.order}:{f.classification}:{f.type}:{f.name}"
                for f in self.ordered_fields(name))
            return f"simconfig|{message.name}|{fields}"
        if message.kind not in WIRE_KINDS:
            raise CannotRun(
                code, f"{name}: kind {message.kind!r} has no wire signature")
        params = ";".join(f.type for f in self.ordered_fields(name))
        return (f"{message.kind}|{message.name}|sendto={message.sendto}"
                f"|delivery={message.delivery}|params={params}")

    def schema_fingerprint(self, name: str, code: str = "E1-007") -> str:
        digest = hashlib.sha256(self.signature(name, code).encode("utf-8"))
        return digest.hexdigest()[:16]

    def canonical_text(self) -> str:
        """The exact text the registry fingerprint is taken over.

        Notes are excluded, and so are file order and column order. A fingerprint that
        moved when somebody fixed a typo in a note would be bumped without being read,
        which is how a baseline becomes a ritual. framing.tsv and vectors.tsv are
        excluded too: framing describes what a DECODER can prove, and the goldens are
        already pinned by protocol-history.tsv's golden_sha256. Neither is wire layout.
        """
        lines: list[str] = []
        for row in sorted(self.types_rows, key=lambda r: r["type"]):
            lines.append("\t".join(["types", row["type"], row["codec"],
                                    row["bits_struct"], row["bits_rpc_param"]]))
        for row in sorted(self.quant_rows, key=lambda r: r["rule"]):
            lines.append("\t".join(["quantization", row["rule"], row["kind"],
                                    row["bits"], row["min"], row["max"], row["step"]]))
        for row in sorted(self.message_rows, key=lambda r: r["name"]):
            lines.append("\t".join(["messages", row["name"], row["message_id"],
                                    row["kind"], row["packing"], row["sendto"],
                                    row["delivery"], row["max_size_bytes"],
                                    row["declared_size_bytes"], row["version_added"]]))
        for row in sorted(self.field_rows,
                          key=lambda r: (r["message"], int(r["order"]))):
            lines.append("\t".join(["fields", row["message"], row["order"],
                                    row["field"], row["type"], row["bits"],
                                    row["quantization"], row["wire"]]))
        return "\n".join(lines) + "\n"

    def fingerprint(self) -> str:
        return hashlib.sha256(self.canonical_text().encode("utf-8")).hexdigest()[:16]

    # -- encode / decode ----------------------------------------------------

    def quantize(self, field: Field, value, code: str = "E1-003") -> int:
        """Value -> the unsigned integer that goes into a bit group."""
        rule = self.quantization.get(field.quantization)
        if rule is None:
            raise CannotRun(
                code,
                f"fields.tsv:{field.line}: {field.key} names quantization rule "
                f"{field.quantization!r}, which quantization.tsv does not declare",
            )
        bits = self.field_bits(field, code)
        if rule["kind"] == "identity":
            codec = self.codec_of(field.type, code)
            if codec == "bit":
                if not isinstance(value, bool):
                    raise CannotRun(
                        code, f"{field.key}: a boolean field requires true or false, "
                        f"got {value!r}")
                code_value = 1 if value else 0
            else:
                if isinstance(value, bool) or not isinstance(value, int):
                    raise CannotRun(
                        code, f"{field.key}: identity integer encoding requires an "
                        f"integer, got {value!r}")
                code_value = value
        elif rule["kind"] == "fixed_point":
            if isinstance(value, bool) or not isinstance(value, (int, float)):
                raise CannotRun(
                    code, f"{field.key}: fixed-point encoding requires a number, "
                    f"got {value!r}")
            numeric_value = float(value)
            minimum = float(rule["min"])
            maximum = float(rule["max"])
            if not math.isfinite(numeric_value) or not minimum <= numeric_value <= maximum:
                raise CannotRun(
                    code,
                    f"{field.key}: value {value!r} is outside the declared range "
                    f"[{rule['min']}, {rule['max']}] for {field.quantization!r}. "
                    f"Out of range is an error, not a wrap.",
                )
            step = float(rule["step"])
            code_value = int(round((numeric_value - minimum) / step))
        else:
            raise CannotRun(
                code, f"quantization.tsv:{rule['_line']}: unknown kind "
                      f"{rule['kind']!r}")
        if not 0 <= code_value < (1 << bits):
            raise CannotRun(
                code,
                f"{field.key}: value {value!r} quantizes to {code_value}, outside the "
                f"{bits}-bit range declared for {field.quantization!r}. Out of range is "
                f"an error, not a wrap.",
            )
        return code_value

    def dequantize(self, field: Field, code_value: int):
        rule = self.quantization[field.quantization]
        if rule["kind"] == "identity":
            return bool(code_value) if self.codec_of(field.type, "E1-003") == "bit" \
                else code_value
        return float(rule["min"]) + code_value * float(rule["step"])

    def encode(self, name: str, values: dict) -> bytes:
        """Bytes for one message, from declarations alone."""
        if name not in self.messages:
            raise CannotRun("E1-007", f"message {name!r} is not declared")
        if not isinstance(values, dict):
            raise CannotRun("E1-007", f"{name}: values must be a mapping")
        message = self.messages[name]
        out = bytearray()
        pending: list[Field] = []

        def flush() -> None:
            if not pending:
                return
            acc = 0
            offset = 0
            for field in pending:
                bits = self.field_bits(field)
                acc |= (self.quantize(field, values[field.name]) & ((1 << bits) - 1)) \
                    << offset
                offset += bits
            width = (offset + 7) // 8
            out.extend(acc.to_bytes(width, "little"))
            pending.clear()

        for field in self.wire_fields(name):
            if field.name not in values:
                raise CannotRun(
                    "E1-007",
                    f"{name}: no value supplied for wire field {field.name!r}. A vector "
                    f"that silently defaults a field proves nothing about that field.",
                )
            bits = self.field_bits(field)
            codec = self.codec_of(field.type, "E1-002")
            if bits > 0 and bits % 8 != 0:
                pending.append(field)
                continue
            flush()
            value = values[field.name]
            if codec == "none":
                continue
            if codec in self.messages:
                nested = self.encode(codec, value)
                expected_nested = bits // 8
                if bits % 8 != 0 or len(nested) != expected_nested:
                    raise CannotRun(
                        "E1-004", f"{field.key}: nested codec {codec} wrote "
                        f"{len(nested)} bytes; field declares {bits} bits")
                out.extend(nested)
                continue
            if codec == "bit":
                if not isinstance(value, bool):
                    raise CannotRun(
                        "E1-007", f"{field.key}: a boolean field requires true or "
                        f"false, got {value!r}")
                out.append(1 if value else 0)
                continue
            fixed_bytes = fixed_bytes_length(codec)
            if fixed_bytes is not None:
                if (not isinstance(value, (bytes, bytearray)) or
                        len(value) != fixed_bytes):
                    raise CannotRun(
                        "E1-007", f"{field.key}: {codec} requires exactly "
                        f"{fixed_bytes} bytes")
                out.extend(value)
                continue
            if codec in ("f32x3", "u64x4"):
                width = 3 if codec == "f32x3" else 4
                if (not isinstance(value, (list, tuple)) or len(value) != width
                        or any(isinstance(v, bool) or not isinstance(v, (int, float))
                               for v in value)):
                    raise CannotRun(
                        "E1-007", f"{field.key}: {codec} requires exactly {width} "
                        "numeric components")
                try:
                    out.extend(struct.pack(SCALAR_FORMATS[codec], *value))
                except (OverflowError, struct.error) as exc:
                    raise CannotRun(
                        "E1-007", f"{field.key}: value {value!r} does not fit "
                        f"{codec} ({exc})") from None
                continue
            rule = self.quantization.get(field.quantization)
            if rule is not None and rule["kind"] == "fixed_point":
                value = self.quantize(field, value)
            elif codec in ("f32", "f64"):
                if isinstance(value, bool) or not isinstance(value, (int, float)):
                    raise CannotRun(
                        "E1-007", f"{field.key}: {codec} requires a number")
            elif isinstance(value, bool) or not isinstance(value, int):
                raise CannotRun(
                    "E1-007", f"{field.key}: {codec} requires an integer")
            try:
                out.extend(struct.pack(SCALAR_FORMATS[codec], value))
            except (OverflowError, struct.error) as exc:
                raise CannotRun(
                    "E1-007", f"{field.key}: value {value!r} does not fit "
                    f"{codec} ({exc})") from None
        flush()

        expected = self.layout_bytes(name)
        if len(out) != expected:
            raise CannotRun(
                "E1-004",
                f"{name}: encoder wrote {len(out)} bytes, layout declares {expected}",
            )
        _ = message
        return bytes(out)

    def decode(self, name: str, data: bytes) -> dict:
        """The inverse of encode, over exactly the declared layout."""
        expected = self.layout_bytes(name)
        if len(data) != expected:
            raise CannotRun(
                "E1-004",
                f"{name}: {len(data)} bytes supplied, layout declares {expected}",
            )
        values: dict = {}
        offset = 0
        index = 0
        fields = self.wire_fields(name)
        while index < len(fields):
            field = fields[index]
            bits = self.field_bits(field)
            if bits > 0 and bits % 8 != 0:
                group: list[Field] = []
                total = 0
                while index < len(fields):
                    candidate = fields[index]
                    candidate_bits = self.field_bits(candidate)
                    if candidate_bits == 0 or candidate_bits % 8 == 0:
                        break
                    group.append(candidate)
                    total += candidate_bits
                    index += 1
                width = (total + 7) // 8
                acc = int.from_bytes(data[offset:offset + width], "little")
                offset += width
                if acc >> total:
                    raise CannotRun(
                        "E1-004", f"{name}: nonzero padding bits follow the "
                        f"{total}-bit field run. Padding is canonical zero, not "
                        "undeclared payload.")
                shift = 0
                for member in group:
                    member_bits = self.field_bits(member)
                    values[member.name] = self.dequantize(
                        member, (acc >> shift) & ((1 << member_bits) - 1))
                    shift += member_bits
                continue
            codec = self.codec_of(field.type, "E1-002")
            index += 1
            if codec == "none":
                continue
            if codec in self.messages:
                if bits % 8 != 0:
                    raise CannotRun(
                        "E1-004", f"{field.key}: nested codec {codec} is not "
                        "byte-aligned")
                size = bits // 8
                values[field.name] = self.decode(codec, data[offset:offset + size])
                offset += size
                continue
            if codec == "bit":
                raw_bool = data[offset]
                if raw_bool not in (0, 1):
                    raise CannotRun(
                        "E1-004", f"{field.key}: boolean byte is {raw_bool}; only "
                        "canonical 0 or 1 is declared")
                values[field.name] = bool(raw_bool)
                offset += 1
                continue
            fixed_bytes = fixed_bytes_length(codec)
            if fixed_bytes is not None:
                values[field.name] = bytes(data[offset:offset + fixed_bytes])
                offset += fixed_bytes
                continue
            size = struct.calcsize(SCALAR_FORMATS[codec])
            raw = struct.unpack_from(SCALAR_FORMATS[codec], data, offset)
            offset += size
            value = list(raw) if codec in ("f32x3", "u64x4") else raw[0]
            rule = self.quantization.get(field.quantization)
            if rule is not None and rule["kind"] == "fixed_point":
                value = self.dequantize(field, value)
            values[field.name] = value
        return values

    # -- vectors ------------------------------------------------------------

    def vectors(self) -> dict[str, tuple[str, dict]]:
        out: dict[str, tuple[str, dict]] = {}
        for row in self.vector_rows:
            vector_id = row["vector_id"]
            message = row["message"]
            if message not in self.messages:
                raise CannotRun(
                    "E1-007",
                    f"vectors.tsv:{row['_line']}: message {message!r} is not declared",
                )
            if vector_id not in out:
                out[vector_id] = (message, {})
            elif out[vector_id][0] != message:
                raise CannotRun(
                    "E1-007",
                    f"vectors.tsv:{row['_line']}: vector {vector_id!r} names two "
                    f"messages",
                )
            field_names = {f.name for f in self.ordered_fields(message)}
            if row["field"] not in field_names:
                raise CannotRun(
                    "E1-007",
                    f"vectors.tsv:{row['_line']}: {message} has no field "
                    f"{row['field']!r}",
                )
            out[vector_id][1][row["field"]] = parse_value(row["value"])
        return out


def parse_value(text: str):
    if text.startswith("hex:"):
        try:
            return bytes.fromhex(text[4:])
        except ValueError:
            raise CannotRun("E1-007", "vector contains invalid hex bytes") from None
    if text == "true":
        return True
    if text == "false":
        return False
    if ";" in text:
        return [parse_value(part) for part in text.split(";")]
    if _is_int(text):
        return int(text, 0)
    if "." in text or "e" in text or "E" in text:
        return float(text)
    raise CannotRun("E1-007", f"vector scalar {text!r} is neither integer nor float")


# ---------------------------------------------------------------------------
# Rules.
#
# Each returns findings. Anything that stops a rule from running raises CannotRun,
# which the caller reports under that rule's code with the RULE COULD NOT RUN marker
# and exits 2.
# ---------------------------------------------------------------------------

def rule_widths(registry: Registry) -> list[Finding]:
    """E1-002 — every field has a bit width, and it agrees with its type."""
    findings: list[Finding] = []
    for name, message in registry.messages.items():
        if message.kind not in LAYOUT_KINDS:
            findings.append(Finding(
                "E1-002",
                f"messages.tsv:{message.line}: {name} declares unknown kind "
                f"{message.kind!r}"))
            continue
        if message.packing not in PACKINGS:
            findings.append(Finding(
                "E1-002",
                f"messages.tsv:{message.line}: {name} declares unknown packing "
                f"{message.packing!r}"))
            continue
        if not registry.fields.get(name):
            findings.append(Finding(
                "E1-002",
                f"messages.tsv:{message.line}: {name} declares no fields. A message "
                f"with no declared layout is not a declared message."))
            continue
        if message.kind in SIGNATURE_ONLY_KINDS and message.declared_size_bytes != "-":
            findings.append(Finding(
                "E1-002",
                f"messages.tsv:{message.line}: {name} is kind {message.kind} and "
                f"declares a byte size. Nothing serializes it; a size here would be a "
                f"format nobody writes. Its widths are still checked against their "
                f"types — those are facts about the C# struct — but they are not a "
                f"layout."))
        for field in registry.unsized.get(name, []):
            findings.append(Finding(
                "E1-002",
                f"fields.tsv:{field.line}: {field.key} declares bits={field.bits!r}, "
                f"which is not a width. Every field has a bit width and a quantization "
                f"rule; a field added without a width fails."))
        if not registry.sized(name):
            continue
        for field in registry.ordered_fields(name):
            declared = registry.field_bits(field)
            expected = registry.type_bits(field.type, message.packing, "E1-002")
            if field.wire == "0":
                if declared != 0:
                    findings.append(Finding(
                        "E1-002",
                        f"fields.tsv:{field.line}: {field.key} is marked wire=0 but "
                        f"declares {declared} bits"))
                continue
            if field.wire != "1":
                findings.append(Finding(
                    "E1-002",
                    f"fields.tsv:{field.line}: {field.key} declares wire="
                    f"{field.wire!r}; expected 0 or 1"))
                continue
            if declared != expected:
                findings.append(Finding(
                    "E1-002",
                    f"fields.tsv:{field.line}: {field.key} declares {declared} bits; "
                    f"{field.type} is {expected} bits under {message.packing} packing"))
            if declared == 0:
                findings.append(Finding(
                    "E1-002",
                    f"fields.tsv:{field.line}: {field.key} is on the wire and zero "
                    f"bits wide"))
            if message.packing == "rpc_param" and declared % 8 != 0:
                findings.append(Finding(
                    "E1-002",
                    f"fields.tsv:{field.line}: {field.key} is {declared} bits under "
                    f"rpc_param packing, which bills whole bytes per parameter"))
    return findings


def rule_quantization(registry: Registry) -> list[Finding]:
    """E1-003 — every field names a declared rule, and the rule's arithmetic closes."""
    findings: list[Finding] = []
    for row in registry.quant_rows:
        rule = row["rule"]
        bits = parse_int(row["bits"], f"quantization.tsv:{row['_line']}: bits",
                         "E1-003")
        kind = row["kind"]
        if kind == "identity":
            for column in ("min", "max", "step"):
                if row[column] != "-":
                    findings.append(Finding(
                        "E1-003",
                        f"quantization.tsv:{row['_line']}: identity rule {rule!r} "
                        f"declares {column}={row[column]!r}; identity rules have no "
                        f"{column}"))
        elif kind == "fixed_point":
            missing = [c for c in ("min", "max", "step") if row[c] == "-"]
            if missing:
                findings.append(Finding(
                    "E1-003",
                    f"quantization.tsv:{row['_line']}: fixed_point rule {rule!r} does "
                    f"not declare {', '.join(missing)}"))
                continue
            minimum, maximum, step = (float(row["min"]), float(row["max"]),
                                      float(row["step"]))
            if step <= 0 or maximum <= minimum:
                findings.append(Finding(
                    "E1-003",
                    f"quantization.tsv:{row['_line']}: rule {rule!r} has step={step} "
                    f"over [{minimum}, {maximum}]"))
                continue
            levels = int(math.floor((maximum - minimum) / step)) + 1
            needed = max(1, (levels - 1).bit_length())
            if needed > bits:
                findings.append(Finding(
                    "E1-003",
                    f"quantization.tsv:{row['_line']}: rule {rule!r} needs {needed} "
                    f"bits for {levels} levels over [{minimum}, {maximum}] at step "
                    f"{step}; declares {bits}"))
        else:
            findings.append(Finding(
                "E1-003",
                f"quantization.tsv:{row['_line']}: unknown kind {kind!r}"))

    for name in registry.messages:
        if not registry.sized(name):
            continue
        for field in registry.ordered_fields(name):
            rule_row = registry.quantization.get(field.quantization)
            if rule_row is None:
                findings.append(Finding(
                    "E1-003",
                    f"fields.tsv:{field.line}: {field.key} names quantization rule "
                    f"{field.quantization!r}, which quantization.tsv does not declare"))
                continue
            rule_bits = parse_int(rule_row["bits"],
                                  f"quantization.tsv:{rule_row['_line']}: bits",
                                  "E1-003")
            declared = registry.field_bits(field)
            if rule_bits != declared:
                findings.append(Finding(
                    "E1-003",
                    f"fields.tsv:{field.line}: {field.key} declares {declared} bits; "
                    f"rule {field.quantization!r} is {rule_bits} bits"))
    return findings


def rule_sizes(registry: Registry) -> list[Finding]:
    """E1-004 — declared sizes are arithmetically consistent with the fields."""
    findings: list[Finding] = []
    for name, message in registry.messages.items():
        if (not registry.fields.get(name) or not registry.sized(name)
                or message.kind in SIGNATURE_ONLY_KINDS):
            continue
        derived = registry.layout_bytes(name)
        if message.declared_size_bytes != "-":
            declared = parse_int(message.declared_size_bytes,
                                 f"messages.tsv:{message.line}: declared_size_bytes",
                                 "E1-004")
            if declared != derived:
                findings.append(Finding(
                    "E1-004",
                    f"messages.tsv:{message.line}: {name} declares "
                    f"{declared} bytes; its fields sum to {derived}"))
    return findings


def rule_identity(registry: Registry) -> list[Finding]:
    """E1-005 — IDs are unique and present exactly where a wire message needs one."""
    findings: list[Finding] = []
    seen: dict[int, str] = {}
    for name, message in registry.messages.items():
        if message.message_id == "-":
            if message.kind in WIRE_KINDS:
                findings.append(Finding(
                    "E1-005",
                    f"messages.tsv:{message.line}: {name} is kind {message.kind} and "
                    f"has no message_id"))
            continue
        try:
            wire_id = int(message.message_id)
        except ValueError:
            findings.append(Finding(
                "E1-005",
                f"messages.tsv:{message.line}: message_id "
                f"{message.message_id!r} is not an integer"))
            continue
        if wire_id <= 0:
            findings.append(Finding(
                "E1-005",
                f"messages.tsv:{message.line}: {name} declares message_id {wire_id}; "
                f"IDs are positive"))
        if wire_id in seen:
            findings.append(Finding(
                "E1-005",
                f"messages.tsv:{message.line}: message_id {wire_id} is declared by "
                f"both {seen[wire_id]} and {name}"))
        seen[wire_id] = name
        if message.kind not in WIRE_KINDS:
            findings.append(Finding(
                "E1-005",
                f"messages.tsv:{message.line}: {name} is kind {message.kind} and "
                f"carries a wire message_id; only {sorted(WIRE_KINDS)} go on the wire "
                f"by themselves"))

    for name in registry.messages:
        orders: list[int] = []
        names: set[str] = set()
        for field in registry.ordered_fields(name):
            try:
                order = int(field.order)
            except ValueError:
                findings.append(Finding(
                    "E1-005",
                    f"fields.tsv:{field.line}: order {field.order!r} is not an "
                    f"integer"))
                continue
            orders.append(order)
            if field.name in names:
                findings.append(Finding(
                    "E1-005",
                    f"fields.tsv:{field.line}: {name} declares field {field.name!r} "
                    f"twice"))
            names.add(field.name)
        if orders and orders != list(range(1, len(orders) + 1)):
            findings.append(Finding(
                "E1-005",
                f"fields.tsv: {name} declares field orders {orders}; expected "
                f"1..{len(orders)} with no gaps — \"somewhere in the middle\" is not a "
                f"wire position"))
    return findings


def rule_declared_maximums(registry: Registry) -> list[Finding]:
    """E1-006 — §C9's maximum-size declaration, checked against the real payload."""
    findings: list[Finding] = []
    for name, message in registry.messages.items():
        if message.kind not in WIRE_KINDS or not registry.sized(name):
            continue
        if message.max_size_bytes == "-":
            findings.append(Finding(
                "E1-006",
                f"messages.tsv:{message.line}: {name} declares no max_size_bytes"))
            continue
        declared = parse_int(message.max_size_bytes,
                             f"messages.tsv:{message.line}: max_size_bytes", "E1-006")
        if declared <= 0:
            findings.append(Finding(
                "E1-006",
                f"messages.tsv:{message.line}: {name} declares max_size_bytes "
                f"{declared}; ProtocolMessageDescriptor throws on zero"))
            continue
        required = registry.layout_bytes(name) + registry.framing_allowance
        if declared < required:
            findings.append(Finding(
                "E1-006",
                f"messages.tsv:{message.line}: {name} declares max_size_bytes "
                f"{declared}; its {registry.layout_bytes(name)} payload bytes plus the "
                f"{registry.framing_allowance}-byte framing allowance need {required}"))
        if declared > registry.size_ceiling:
            findings.append(Finding(
                "E1-006",
                f"messages.tsv:{message.line}: {name} declares max_size_bytes "
                f"{declared}, above message_max_size_ceiling_bytes "
                f"{registry.size_ceiling}"))
        if not message.delivery or message.delivery == "-":
            findings.append(Finding(
                "E1-006",
                f"messages.tsv:{message.line}: {name} declares no delivery policy"))
    return findings


def rule_goldens(registry: Registry) -> list[Finding]:
    """E1-007 — the registry reproduces the A2 goldens from declarations alone."""
    findings: list[Finding] = []
    golden_path = registry.path("a2_golden_vectors", "E1-007")
    rows = read_table(golden_path, ["id", "type", "hex", "inputs"], "E1-007")
    vectors = registry.vectors()

    seen_ids: set[str] = set()
    for row in rows:
        seen_ids.add(row["id"])
        if row["type"] in ("ProtocolMessageSchema", "SimulationConfigLayout"):
            name = row["id"]
            if name not in registry.messages:
                findings.append(Finding(
                    "E1-007",
                    f"{golden_path.name}:{row['_line']}: golden declares message "
                    f"{name!r}, which the registry does not"))
                continue
            if not registry.sized(name):
                continue
            computed = registry.schema_fingerprint(name)
            if computed != row["hex"]:
                findings.append(Finding(
                    "E1-007",
                    f"{golden_path.name}:{row['_line']}: {name} golden fingerprint "
                    f"{row['hex']}; the registry derives {computed}"))
            if row["inputs"] != registry.signature(name):
                findings.append(Finding(
                    "E1-007",
                    f"{golden_path.name}:{row['_line']}: {name} golden signature does "
                    f"not match the registry's:\n    golden:   {row['inputs']}\n"
                    f"    registry: {registry.signature(name)}"))
            continue

        vector = vectors.get(row["id"])
        if vector is None:
            findings.append(Finding(
                "E1-007",
                f"{golden_path.name}:{row['_line']}: golden vector {row['id']!r} has no "
                f"machine-readable inputs in vectors.tsv, so it cannot be reproduced "
                f"from declarations"))
            continue
        message, values = vector
        if not registry.encodable(message):
            continue
        if message != row["type"]:
            findings.append(Finding(
                "E1-007",
                f"vectors.tsv: {row['id']} encodes {message}; the golden says "
                f"{row['type']}"))
            continue
        encoded = registry.encode(message, values).hex()
        if encoded != row["hex"]:
            findings.append(Finding(
                "E1-007",
                f"{golden_path.name}:{row['_line']}: {row['id']} does not reproduce.\n"
                f"    golden:   {row['hex']}\n    registry: {encoded}"))

    for vector_id in vectors:
        if vector_id not in seen_ids:
            findings.append(Finding(
                "E1-007",
                f"vectors.tsv: vector {vector_id!r} has no row in "
                f"{golden_path.name}; a vector nothing pins is not a golden"))
    return findings


def rule_history(registry: Registry) -> list[Finding]:
    """E1-008 — the registry cannot move without a protocol version bump."""
    findings: list[Finding] = []
    rows = registry.history_rows
    versions = []
    for row in rows:
        versions.append(parse_int(
            row["protocol_version"],
            f"registry-history.tsv:{row['_line']}: protocol_version", "E1-008"))
    if versions != sorted(versions) or len(set(versions)) != len(versions):
        findings.append(Finding(
            "E1-008",
            "registry-history.tsv: protocol_version must increase, one row each"))
        return findings

    last = rows[-1]
    computed = registry.fingerprint()
    if last["registry_fingerprint"] != computed:
        findings.append(Finding(
            "E1-008",
            f"registry-history.tsv:{last['_line']}: the last row records "
            f"{last['registry_fingerprint']} for protocol version "
            f"{last['protocol_version']}; the registry now fingerprints as {computed}. "
            f"A width, an order or a quantization step moved without a version bump."))

    history_path = registry.path("a2_protocol_history", "E1-008")
    a2_rows = read_table(
        history_path,
        ["protocol_version", "surface_fingerprint", "golden_sha256", "note"],
        "E1-008")
    a2_version = a2_rows[-1]["protocol_version"]
    if a2_version != last["protocol_version"]:
        findings.append(Finding(
            "E1-008",
            f"registry-history.tsv records protocol version {last['protocol_version']}; "
            f"{history_path.name} records {a2_version}. Two histories cannot disagree "
            f"about which protocol is current."))
    return findings


def rule_bit_layout(registry: Registry) -> list[Finding]:
    """E1-009 — the layout must be one where "sum the bits and round once" is right.

    codec-sizes.tsv documents A2-006 as summing bits and rounding once. That is the
    correct size only when a message has at most one run of sub-byte fields. Interleave
    two runs and the two models diverge by a byte per extra run — silently, and in the
    direction that under-reports bandwidth.
    """
    findings: list[Finding] = []
    for name, message in registry.messages.items():
        if (not registry.fields.get(name) or not registry.sized(name)
                or message.kind in SIGNATURE_ONLY_KINDS):
            continue
        run_model = registry.layout_bytes(name)
        round_once = registry.round_once_bytes(name)
        if run_model != round_once:
            groups = registry.bit_groups(name)
            findings.append(Finding(
                "E1-009",
                f"messages.tsv:{message.line}: {name} has {len(groups)} runs of "
                f"sub-byte fields, so its layout is {run_model} bytes but A2's "
                f"sum-and-round-once model gives {round_once}. Group the bit fields "
                f"into one run, or the two gates will disagree about its size."))
    return findings


def rule_generated_views(registry: Registry) -> list[Finding]:
    """E1-010 — the registry reproduces the A2 tables it is to become the source of."""
    findings: list[Finding] = []

    # The A2 table has two columns — a byte count and a one-bit flag — so it can
    # represent a type that is one bit wide or a whole number of bytes, and nothing
    # else. A 12-bit quantized angle would render as "1 byte", which is not a rounding
    # error, it is a wrong number that the A2 arithmetic would then propagate. Refuse
    # while the registry is still the only place the width exists.
    for row in registry.types_rows:
        bits = parse_int(row["bits_struct"], "types.tsv: bits_struct", "E1-010")
        if bits not in (0, 1) and bits % 8 != 0:
            findings.append(Finding(
                "E1-010",
                f"types.tsv:{row['_line']}: {row['type']} is {bits} bits, which the "
                f"two-column codec-sizes view cannot represent — it has a byte count "
                f"and a one-bit flag, and nothing for a sub-byte width that is not 1. "
                f"Give codec-sizes.tsv a bits column before declaring this type."))

    codec_path = registry.path("a2_codec_sizes", "E1-010")
    codec_rows = read_table(codec_path, ["type", "bytes", "bitpacked", "note"],
                            "E1-010")
    generated = {row[0]: row for row in emit_codec_sizes(registry)}
    for row in codec_rows:
        gen = generated.get(row["type"])
        if gen is None:
            findings.append(Finding(
                "E1-010",
                f"{codec_path.name}:{row['_line']}: type {row['type']!r} has no row in "
                f"types.tsv"))
            continue
        if (gen[1], gen[2]) != (row["bytes"], row["bitpacked"]):
            findings.append(Finding(
                "E1-010",
                f"{codec_path.name}:{row['_line']}: {row['type']} is "
                f"bytes={row['bytes']} bitpacked={row['bitpacked']}; the registry "
                f"generates bytes={gen[1]} bitpacked={gen[2]}"))
    # Only the types A2-007 has to size — the parameters of wire messages — must reach
    # codec-sizes.tsv, because "an unknown type is an ERROR" is that rule's contract. A
    # type used solely by a state or config layout is the registry's business alone.
    wire_types = {f.type for name, message in registry.messages.items()
                  if message.kind in WIRE_KINDS
                  for f in registry.ordered_fields(name)}
    declared_in_view = {row["type"] for row in codec_rows}
    for type_name in sorted(wire_types - declared_in_view):
        findings.append(Finding(
            "E1-010",
            f"types.tsv declares {type_name!r} as a wire-message parameter, which "
            f"{codec_path.name} does not size"))

    messages_path = registry.path("a2_protocol_messages", "E1-010")
    message_rows = read_table(
        messages_path,
        ["message_id", "member", "max_size_bytes", "delivery", "schema_fingerprint",
         "note"],
        "E1-010")
    generated_messages = {row[1]: row for row in emit_protocol_messages(registry)}
    for row in message_rows:
        gen = generated_messages.get(row["member"])
        if gen is None:
            findings.append(Finding(
                "E1-010",
                f"{messages_path.name}:{row['_line']}: message {row['member']!r} is not "
                f"in the registry"))
            continue
        actual = (row["message_id"], row["max_size_bytes"], row["delivery"],
                  row["schema_fingerprint"])
        expected = (gen[0], gen[2], gen[3], gen[4])
        if actual != expected:
            findings.append(Finding(
                "E1-010",
                f"{messages_path.name}:{row['_line']}: {row['member']} is {actual}; "
                f"the registry generates {expected}"))
    for member in generated_messages:
        if member not in {row["member"] for row in message_rows}:
            findings.append(Finding(
                "E1-010",
                f"messages.tsv declares wire message {member!r}, which "
                f"{messages_path.name} does not"))
    return findings


RULES = [
    ("E1-002", rule_widths),
    ("E1-003", rule_quantization),
    ("E1-004", rule_sizes),
    ("E1-005", rule_identity),
    ("E1-006", rule_declared_maximums),
    ("E1-007", rule_goldens),
    ("E1-008", rule_history),
    ("E1-009", rule_bit_layout),
    ("E1-010", rule_generated_views),
]


# ---------------------------------------------------------------------------
# Generated views. E1: codec-sizes.tsv and protocol-messages.tsv "become generated
# views of the registry, not independent tables".
# ---------------------------------------------------------------------------

def emit_codec_sizes(registry: Registry) -> list[tuple[str, str, str, str]]:
    out = []
    for row in registry.types_rows:
        bits = parse_int(row["bits_struct"], "types.tsv: bits_struct", "E1-010")
        out.append((row["type"], str(bits // 8), "1" if 0 < bits < 8 else "0",
                    row["note"]))
    return out


def emit_protocol_messages(registry: Registry) -> list[tuple[str, ...]]:
    out = []
    for name, message in registry.messages.items():
        if message.kind not in WIRE_KINDS:
            continue
        out.append((message.message_id, name, message.max_size_bytes,
                    message.delivery, registry.schema_fingerprint(name), message.note))
    return out


def render_view(registry: Registry, view: str) -> str:
    if view == "codec-sizes":
        header = ["type", "bytes", "bitpacked", "note"]
        rows = emit_codec_sizes(registry)
    elif view == "protocol-messages":
        header = ["message_id", "member", "max_size_bytes", "delivery",
                  "schema_fingerprint", "note"]
        rows = emit_protocol_messages(registry)
    else:
        raise CannotRun("E1-010", f"unknown view {view!r}")
    lines = [
        f"# GENERATED by Tools/wire/schema.py --emit-view {view}. Do not hand-edit.",
        "\t".join(header),
        "",
    ]
    lines.extend("\t".join(row) for row in rows)
    return "\n".join(lines) + "\n"


# ---------------------------------------------------------------------------
# Entry point.
# ---------------------------------------------------------------------------

def run(root: Path) -> tuple[int, list[Finding], list[tuple[str, str]]]:
    """(exit code, findings, cannot-run reports)."""
    try:
        registry = Registry.load(root)
    except CannotRun as exc:
        return EXIT_CANNOT_RUN, [], [(exc.code, exc.message)]

    findings: list[Finding] = []
    unable: list[tuple[str, str]] = []
    for code, rule in RULES:
        try:
            findings.extend(rule(registry))
        except CannotRun as exc:
            unable.append((exc.code or code, exc.message))
        except (KeyError, ValueError, struct.error) as exc:
            unable.append((code, f"{type(exc).__name__}: {exc}"))

    if unable:
        return EXIT_CANNOT_RUN, findings, unable
    return (EXIT_FINDINGS if findings else EXIT_OK), findings, unable


# ---------------------------------------------------------------------------
# Fixture self-test. Same shape as `check-simulation-boundary.sh --self-test`:
# `valid/` is a complete miniature tree; every other directory is an OVERLAY copied
# over a fresh copy of it. The comparison is SET EQUALITY, not membership — a fixture
# fails if its rule stays silent AND if any other rule speaks up. A gate that fires on
# everything proves as little as one that fires on nothing.
# ---------------------------------------------------------------------------

def apply_overlay(overlay: Path, destination: Path) -> None:
    import shutil
    shutil.copytree(overlay.parent / "valid", destination, dirs_exist_ok=True)
    delete_list = overlay / "DELETE"
    if delete_list.is_file():
        for line in delete_list.read_text(encoding="utf-8").split("\n"):
            if line.strip():
                target = destination / line.strip()
                if target.is_file():
                    target.unlink()
    for source in overlay.rglob("*"):
        if source.is_file() and source.name not in ("EXPECT", "DELETE"):
            target = destination / source.relative_to(overlay)
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(source, target)


def self_test(fixtures: Path) -> list[str]:
    """Failure descriptions; empty means every fixture behaved as it declares."""
    import shutil
    import tempfile

    failures: list[str] = []
    overlays = sorted(p for p in fixtures.iterdir()
                      if p.is_dir() and p.name not in ("valid", "pcap"))
    if not overlays:
        return [f"{fixtures}: no overlays found"]

    for overlay in overlays:
        expect_file = overlay / "EXPECT"
        if not expect_file.is_file():
            failures.append(f"{overlay.name}: no EXPECT")
            continue
        expected = {line.strip() for line in
                    expect_file.read_text(encoding="utf-8").split("\n") if line.strip()}
        temporary = Path(tempfile.mkdtemp(prefix="wire-fixture-"))
        try:
            apply_overlay(overlay, temporary)
            status, findings, unable = run(temporary)
            actual = {f.code for f in findings} | {code for code, _ in unable}
            if actual != expected:
                failures.append(
                    f"{overlay.name}: expected {sorted(expected)}, got "
                    f"{sorted(actual)}")
            wants_cannot_run = overlay.name.startswith("unable-")
            if wants_cannot_run and status != EXIT_CANNOT_RUN:
                failures.append(
                    f"{overlay.name}: an unable-* fixture must exit "
                    f"{EXIT_CANNOT_RUN}, got {status}")
            if wants_cannot_run and not unable:
                failures.append(
                    f"{overlay.name}: exited {status} with no {CANNOT_RUN_MARKER} "
                    f"report — an ordinary finding carries the same code, so matching "
                    f"the code alone would not prove the rule stopped running")
            if not wants_cannot_run and status != EXIT_FINDINGS:
                failures.append(
                    f"{overlay.name}: a rule-* fixture must exit {EXIT_FINDINGS}, got "
                    f"{status}")
        finally:
            shutil.rmtree(temporary, ignore_errors=True)
    return failures


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", default=str(REPO_ROOT), type=Path)
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("--print-fingerprint", action="store_true")
    parser.add_argument("--print-registry", action="store_true")
    parser.add_argument("--emit-view", choices=["codec-sizes", "protocol-messages"])
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args(argv)

    if args.self_test:
        failures = self_test(TOOL_DIR / "fixtures")
        for failure in failures:
            print(f"E1  fixture {failure}")
        if failures:
            return EXIT_FINDINGS
        print("E1  every fixture behaved as it declares")
        return EXIT_OK

    if args.print_fingerprint or args.print_registry or args.emit_view:
        try:
            registry = Registry.load(args.root)
            if args.print_registry:
                sys.stdout.write(registry.canonical_text())
            if args.print_fingerprint:
                print(registry.fingerprint())
            if args.emit_view:
                sys.stdout.write(render_view(registry, args.emit_view))
        except CannotRun as exc:
            print(f"{exc.code}  {CANNOT_RUN_MARKER}: {exc.message}", file=sys.stderr)
            return EXIT_CANNOT_RUN
        return EXIT_OK

    status, findings, unable = run(args.root)

    if args.json:
        import json
        print(json.dumps({
            "exit": status,
            "findings": [{"code": f.code, "message": f.message} for f in findings],
            "unable": [{"code": c, "message": m} for c, m in unable],
        }, indent=2))
        return status

    for code, message in unable:
        print(f"{code}  {CANNOT_RUN_MARKER}: {message}")
    for finding in findings:
        print(f"{finding.code}  {finding.message}")
    if status == EXIT_OK:
        print("E1  wire schema registry OK")
    return status


if __name__ == "__main__":
    sys.exit(main())
