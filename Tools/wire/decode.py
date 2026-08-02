#!/usr/bin/env python3
#
# decode.py — turn a pcap into declared bytes and stated residuals (E2).
#
# The rule this file is written around, from § 7.3:
#
#     "every byte attributed by E2 to an E1-declared message type, and the unattributed
#      residual stated as a number, never as zero-by-omission."
#
# So there is exactly one thing decode.py may never do: lose a byte. Every byte of the
# file lands in one of three places —
#
#   overhead      a framing layer framing.tsv marks `proven`, decoded, not guessed
#   message       a payload whose message_id resolves to an E1-declared message
#   unattributed  everything else, under a stated reason code
#
# — and attribute.py asserts the three sum to the file size exactly. A decoder that
# skipped what it did not understand would produce per-type totals that look complete
# and are not, which is the §C11 failure of "an unattributed shared budget" wearing a
# different hat.
#
# WHAT A REAL CAPTURE DECODES TO TODAY. Everything down to and including the UDP header
# is attributed: those are published standards. The UDP payload of a real Netcode
# capture is attributed to NOTHING, under reason `netcode-framing-unproven`, and
# framing.tsv records why with citations into the vendored package source: the
# per-message header is bit-packed varints of data-dependent length, and MessageType
# numbering is registration-order dependent, so a captured type integer has no name
# without a type map the running process would have to emit. Inventing either would
# produce authoritative-looking bandwidth fiction. This lane states the residual
# instead. See docs/WIRE_SCHEMA.md § What Codex must change.
#
# Exit codes:  0  decoded, no findings
#              1  decoded, findings (truncation, unknown type, oversize, drift)
#              2  could not decode (unsupported format, malformed file)
#
# Usage:
#   Tools/wire/decode.py CAPTURE [--server-port N] [--root DIR] [--json]

from __future__ import annotations

import argparse
import struct
import sys
from pathlib import Path

if __package__ in (None, ""):
    sys.path.insert(0, str(Path(__file__).resolve().parent))

from schema import (  # noqa: E402
    CANNOT_RUN_MARKER, CannotRun, EXIT_CANNOT_RUN, EXIT_FINDINGS, EXIT_OK, Finding,
    REPO_ROOT, Registry,
)
from synth import (  # noqa: E402
    FRAME_HEADER, LINKTYPE_ETHERNET, LINKTYPE_IPV4, LINKTYPE_IPV6, LINKTYPE_LINUX_SLL,
    LINKTYPE_LINUX_SLL2, LINKTYPE_LOOP, LINKTYPE_NULL, LINKTYPE_RAW, LINKTYPE_RAW_12,
    PCAP_MAGIC_NG, PCAP_MAGIC_NS, PCAP_MAGIC_US, RECORD_HEADER,
)

PCAP_FILE_HEADER_BYTES = 24
PCAP_RECORD_HEADER_BYTES = 16

# Only layouts framing.tsv marks `proven`. An unlisted linktype is exit 2, not a
# best-effort parse: a link header guessed at the wrong width shifts every offset after
# it and still produces plausible-looking totals.
LINK_HEADER_BYTES = {
    LINKTYPE_NULL: 4,
    LINKTYPE_ETHERNET: 14,
    LINKTYPE_RAW_12: 0,
    LINKTYPE_RAW: 0,
    LINKTYPE_LOOP: 4,
    LINKTYPE_LINUX_SLL: 16,
    LINKTYPE_IPV4: 0,
    LINKTYPE_IPV6: 0,
    LINKTYPE_LINUX_SLL2: 20,
}

LINKTYPE_NAMES = {
    LINKTYPE_NULL: "null_loopback",
    LINKTYPE_ETHERNET: "ethernet",
    LINKTYPE_RAW_12: "raw_ip",
    LINKTYPE_RAW: "raw_ip",
    LINKTYPE_LOOP: "openbsd_loop",
    LINKTYPE_LINUX_SLL: "linux_sll",
    LINKTYPE_IPV4: "raw_ip",
    LINKTYPE_IPV6: "raw_ip",
    LINKTYPE_LINUX_SLL2: "linux_sll2",
}

ETHERTYPE_IPV4 = 0x0800
ETHERTYPE_IPV6 = 0x86DD
ETHERTYPE_VLAN = (0x8100, 0x88A8, 0x9100)
IPPROTO_UDP = 17

OVERHEAD = "overhead"
MESSAGE = "message"
UNATTRIBUTED = "unattributed"

REASON_NOT_TARSIEGE = "netcode-framing-unproven"
REASON_NON_IP = "non-ip-link-payload"
REASON_NON_UDP = "non-udp"
REASON_TRUNCATED = "snaplen-truncated"
REASON_FRAME_TRUNCATED = "frame-truncated"
REASON_FRAME_SLACK = "frame-slack"
REASON_TRAILING = "trailing-bytes-after-frame"
REASON_UNKNOWN_TYPE = "unknown-message-type"
REASON_OVERSIZE = "declared-size-over-ceiling"
REASON_FRAGMENT_INCOMPLETE = "fragment-incomplete"
REASON_PROTOCOL_DRIFT = "protocol-version-mismatch"
REASON_IP_LENGTH = "ip-length-invalid"
REASON_UDP_LENGTH = "udp-length-invalid"


class Segment:
    """One run of bytes, and where it went. The unit the ledger adds up."""

    __slots__ = ("kind", "key", "count", "packet", "retransmission")

    def __init__(self, kind: str, key: str, count: int, packet: int,
                 retransmission: bool = False):
        self.kind = kind
        self.key = key
        self.count = count
        self.packet = packet
        self.retransmission = retransmission

    def __repr__(self) -> str:  # pragma: no cover - debugging aid
        return f"Segment({self.kind}, {self.key}, {self.count})"


class FrameDecode:
    __slots__ = ("sequence", "protocol_version", "synthetic", "message_ids",
                 "retransmission", "peer", "direction")

    def __init__(self):
        self.sequence = None
        self.protocol_version = None
        self.synthetic = False
        self.message_ids: list[int] = []
        self.retransmission = False
        self.peer = None
        self.direction = None


class Capture:
    def __init__(self, path: Path):
        self.path = path
        self.file_bytes = 0
        self.linktype = None
        self.linktype_name = None
        self.endian = "<"
        self.nanosecond = False
        self.snaplen = 0
        self.packet_count = 0
        self.wire_bytes = 0          # sum of origlen: what was on the wire
        self.captured_bytes = 0      # sum of caplen: what is in the file
        self.segments: list[Segment] = []
        self.findings: list[Finding] = []
        self.frames: list[FrameDecode] = []
        self.fragment_datagrams = 0
        self.fragment_packets = 0
        self.first_timestamp = None
        self.last_timestamp = None
        self.saw_synthetic_frame = False
        # packet index -> (direction, peer). Set once the IP/UDP tuple is known, so
        # every byte of a packet — link header included — bills to the same client.
        self.packet_endpoints: dict[int, tuple[str, str]] = {}
        # Packets carrying a frame sequence already seen from the same peer in the same
        # direction. Their bytes were genuinely on the wire and are counted in the
        # totals; they are ALSO counted here, so the multiplier is visible instead of
        # inflating a per-type average nobody can explain.
        self.retransmitted_packets: set[int] = set()

    def add(self, kind: str, key: str, count: int, packet: int,
            retransmission: bool = False) -> None:
        if count:
            self.segments.append(Segment(kind, key, count, packet, retransmission))

    @property
    def duration_seconds(self) -> float:
        if self.first_timestamp is None or self.last_timestamp is None:
            return 0.0
        return max(0.0, self.last_timestamp - self.first_timestamp)


# ---------------------------------------------------------------------------
# pcap container.
# ---------------------------------------------------------------------------

def _read_file_header(data: bytes, path: Path) -> tuple[str, bool, int, int]:
    if len(data) < PCAP_FILE_HEADER_BYTES:
        raise CannotRun("E2-001", f"{path}: {len(data)} bytes is shorter than a "
                                  f"{PCAP_FILE_HEADER_BYTES}-byte pcap file header")
    raw_magic = struct.unpack("<I", data[:4])[0]
    if raw_magic == PCAP_MAGIC_NG or struct.unpack(">I", data[:4])[0] == PCAP_MAGIC_NG:
        raise CannotRun(
            "E2-001",
            f"{path}: this is a pcapng file. Tools/smoke-linux-server.sh captures with "
            f"`tcpdump -U -w`, which writes classic pcap; a pcapng here means the "
            f"capture path changed, and decoding it on the assumption it did not would "
            f"silently misread every record header.")
    for endian in ("<", ">"):
        magic = struct.unpack(f"{endian}I", data[:4])[0]
        if magic in (PCAP_MAGIC_US, PCAP_MAGIC_NS):
            _, _, _, _, snaplen, linktype = struct.unpack(
                f"{endian}HHiIII", data[4:PCAP_FILE_HEADER_BYTES])
            return endian, magic == PCAP_MAGIC_NS, snaplen, linktype
    raise CannotRun("E2-001",
                    f"{path}: magic {raw_magic:#010x} is not a classic pcap magic")


def read_records(data: bytes, path: Path, endian: str, nanosecond: bool,
                 snaplen: int):
    offset = PCAP_FILE_HEADER_BYTES
    index = 0
    while offset < len(data):
        if offset + PCAP_RECORD_HEADER_BYTES > len(data):
            raise CannotRun(
                "E2-002",
                f"{path}: record {index} header is cut short — {len(data) - offset} "
                f"bytes remain, a record header is {PCAP_RECORD_HEADER_BYTES}. A "
                f"partially written capture is not a shorter capture.")
        seconds, fraction, caplen, origlen = struct.unpack_from(
            f"{endian}IIII", data, offset)
        offset += PCAP_RECORD_HEADER_BYTES
        scale = 1_000_000_000 if nanosecond else 1_000_000
        if fraction >= scale:
            raise CannotRun(
                "E2-002",
                f"{path}: record {index} timestamp fraction {fraction} is outside "
                f"the {'nanosecond' if nanosecond else 'microsecond'} range")
        if caplen > snaplen:
            raise CannotRun(
                "E2-002",
                f"{path}: record {index} declares caplen {caplen} above the file "
                f"snaplen {snaplen}")
        if caplen > origlen:
            raise CannotRun(
                "E2-002",
                f"{path}: record {index} declares caplen {caplen} > origlen {origlen}")
        if offset + caplen > len(data):
            raise CannotRun(
                "E2-002",
                f"{path}: record {index} declares {caplen} captured bytes and only "
                f"{len(data) - offset} remain in the file")
        payload = data[offset:offset + caplen]
        offset += caplen
        timestamp = seconds + fraction / scale
        yield index, timestamp, caplen, origlen, payload
        index += 1


# ---------------------------------------------------------------------------
# Link / IP / UDP.
# ---------------------------------------------------------------------------

def _link_payload(capture: Capture, data: bytes, index: int) -> tuple[bytes, int]:
    """Returns (payload, consumed). Consumed bytes are booked as link overhead."""
    linktype = capture.linktype
    fixed = LINK_HEADER_BYTES[linktype]
    if len(data) < fixed:
        capture.add(UNATTRIBUTED, REASON_TRUNCATED, len(data), index)
        return b"", 0

    if linktype == LINKTYPE_ETHERNET:
        consumed = 14
        ethertype = struct.unpack_from(">H", data, 12)[0]
        while ethertype in ETHERTYPE_VLAN:
            if len(data) < consumed + 4:
                capture.add(UNATTRIBUTED, REASON_TRUNCATED,
                            len(data) - consumed, index)
                return b"", consumed
            ethertype = struct.unpack_from(">H", data, consumed + 2)[0]
            consumed += 4
        if ethertype not in (ETHERTYPE_IPV4, ETHERTYPE_IPV6):
            capture.add(UNATTRIBUTED, REASON_NON_IP, len(data) - consumed, index)
            return b"", consumed
        return data[consumed:], consumed

    if linktype == LINKTYPE_LINUX_SLL:
        ethertype = struct.unpack_from(">H", data, 14)[0]
        if ethertype not in (ETHERTYPE_IPV4, ETHERTYPE_IPV6):
            capture.add(UNATTRIBUTED, REASON_NON_IP, len(data) - fixed, index)
            return b"", fixed
        return data[fixed:], fixed

    if linktype == LINKTYPE_LINUX_SLL2:
        ethertype = struct.unpack_from(">H", data, 0)[0]
        if ethertype not in (ETHERTYPE_IPV4, ETHERTYPE_IPV6):
            capture.add(UNATTRIBUTED, REASON_NON_IP, len(data) - fixed, index)
            return b"", fixed
        return data[fixed:], fixed

    return data[fixed:], fixed


class Fragment:
    __slots__ = ("offset", "more", "data")

    def __init__(self, offset: int, more: bool, data: bytes):
        self.offset = offset
        self.more = more
        self.data = data


def decode_capture(path: Path, registry: Registry, *,
                   server_port: int | None = None) -> Capture:
    try:
        data = path.read_bytes()
    except OSError as exc:
        raise CannotRun("E2-001", f"{path}: unreadable ({exc})") from exc

    capture = Capture(path)
    capture.file_bytes = len(data)
    endian, nanosecond, snaplen, linktype = _read_file_header(data, path)
    capture.endian = endian
    capture.nanosecond = nanosecond
    capture.snaplen = snaplen
    capture.linktype = linktype
    if linktype not in LINK_HEADER_BYTES:
        raise CannotRun(
            "E2-001",
            f"{path}: linktype {linktype} is not one framing.tsv marks proven. "
            f"Supported: {sorted(LINK_HEADER_BYTES)}. Guessing a link header width "
            f"shifts every offset after it.")
    capture.linktype_name = LINKTYPE_NAMES[linktype]
    capture.add(OVERHEAD, "pcap_file_header", PCAP_FILE_HEADER_BYTES, -1)

    fragments: dict[tuple, list[Fragment]] = {}
    fragment_meta: dict[tuple, int] = {}
    fragment_packets: dict[tuple, list[int]] = {}
    seen_sequences: set[tuple] = set()

    for index, timestamp, caplen, origlen, packet in read_records(
            data, path, endian, nanosecond, snaplen):
        capture.packet_count += 1
        capture.captured_bytes += caplen
        capture.wire_bytes += origlen
        capture.first_timestamp = (timestamp if capture.first_timestamp is None
                                   else capture.first_timestamp)
        capture.last_timestamp = timestamp
        capture.add(OVERHEAD, "pcap_record_header", PCAP_RECORD_HEADER_BYTES, index)
        sibling_packets: list[int] = []

        if caplen < origlen:
            capture.findings.append(Finding(
                "E2-002",
                f"packet {index}: captured {caplen} of {origlen} wire bytes. A "
                f"snaplen-truncated capture cannot be fully attributed; its missing "
                f"bytes are reported, and it cannot carry a gate verdict."))

        payload, consumed = _link_payload(capture, packet, index)
        capture.add(OVERHEAD, capture.linktype_name, consumed, index)
        if not payload:
            continue

        version = payload[0] >> 4
        if version == 4:
            if len(payload) < 20:
                capture.add(UNATTRIBUTED, REASON_TRUNCATED, len(payload), index)
                continue
            ihl = (payload[0] & 0x0F) * 4
            if ihl < 20 or len(payload) < ihl:
                capture.add(UNATTRIBUTED, REASON_TRUNCATED, len(payload), index)
                continue
            total_length, ident, flags_frag = struct.unpack_from(">HHH", payload, 2)
            protocol = payload[9]
            src = ".".join(str(b) for b in payload[12:16])
            dst = ".".join(str(b) for b in payload[16:20])
            capture.add(OVERHEAD, "ipv4", ihl, index)
            body = payload[ihl:]
            if total_length < ihl:
                capture.add(UNATTRIBUTED, REASON_IP_LENGTH, len(body), index)
                capture.findings.append(Finding(
                    "E2-002",
                    f"packet {index}: IPv4 total_length {total_length} is smaller "
                    f"than its {ihl}-byte header"))
                continue
            if total_length > len(payload):
                capture.add(UNATTRIBUTED, REASON_TRUNCATED, len(body), index)
                capture.findings.append(Finding(
                    "E2-002",
                    f"packet {index}: IPv4 total_length is {total_length} and only "
                    f"{len(payload)} IP bytes were captured. The partial body is "
                    "unattributed, never decoded as a complete datagram."))
                continue
            # The IP total_length is what was on the wire; the file may hold less.
            if len(payload) > total_length:
                extra = len(payload) - total_length
                capture.add(UNATTRIBUTED, "link-padding", extra, index)
                body = body[:total_length - ihl]

            more_fragments = bool(flags_frag & 0x2000)
            fragment_offset = (flags_frag & 0x1FFF) * 8
            if more_fragments or fragment_offset:
                capture.fragment_packets += 1
                key = (src, dst, ident, protocol)
                fragments.setdefault(key, []).append(
                    Fragment(fragment_offset, more_fragments, body))
                fragment_meta[key] = index
                fragment_packets.setdefault(key, []).append(index)
                assembled = _try_reassemble(fragments[key])
                if assembled is None:
                    continue
                del fragments[key]
                # Every fragment of a reassembled datagram bills to the client the
                # reassembled datagram belongs to. Leaving the leading fragments
                # unclassified would put their link and IP headers in an "unknown"
                # column, and §7.3 asks for per-client upstream and downstream.
                sibling_packets = fragment_packets.pop(key)
                capture.fragment_datagrams += 1
                body = assembled
        elif version == 6:
            if len(payload) < 40:
                capture.add(UNATTRIBUTED, REASON_TRUNCATED, len(payload), index)
                continue
            next_header = payload[6]
            if next_header != IPPROTO_UDP:
                raise CannotRun(
                    "E2-001",
                    f"{path}: packet {index} is IPv6 with next header {next_header}. "
                    f"Extension headers are not decoded by this lane, and skipping the "
                    f"packet would stop the byte total adding up.")
            protocol = IPPROTO_UDP
            src, dst = "ipv6", "ipv6"
            capture.add(OVERHEAD, "ipv6", 40, index)
            payload_length = struct.unpack_from(">H", payload, 4)[0]
            declared_total = 40 + payload_length
            body = payload[40:]
            if declared_total > len(payload):
                capture.add(UNATTRIBUTED, REASON_TRUNCATED, len(body), index)
                capture.findings.append(Finding(
                    "E2-002",
                    f"packet {index}: IPv6 payload length is {payload_length} and "
                    f"only {len(body)} payload bytes were captured. The partial body "
                    "is unattributed."))
                continue
            if declared_total < len(payload):
                capture.add(UNATTRIBUTED, "link-padding",
                            len(payload) - declared_total, index)
                body = body[:payload_length]
        else:
            capture.add(UNATTRIBUTED, REASON_NON_IP, len(payload), index)
            continue

        if protocol != IPPROTO_UDP:
            capture.add(UNATTRIBUTED, REASON_NON_UDP, len(body), index)
            continue
        if len(body) < 8:
            capture.add(UNATTRIBUTED, REASON_TRUNCATED, len(body), index)
            continue

        sport, dport, udp_length = struct.unpack_from(">HHH", body, 0)
        capture.add(OVERHEAD, "udp", 8, index)
        udp_payload = body[8:]
        if udp_length < 8:
            capture.add(UNATTRIBUTED, REASON_UDP_LENGTH, len(udp_payload), index)
            capture.findings.append(Finding(
                "E2-002",
                f"packet {index}: UDP length {udp_length} is smaller than its "
                "8-byte header"))
            continue
        if udp_length > len(body):
            capture.add(UNATTRIBUTED, REASON_TRUNCATED, len(udp_payload), index)
            capture.findings.append(Finding(
                "E2-002",
                f"packet {index}: UDP length is {udp_length} and only {len(body)} "
                "datagram bytes were captured. The partial payload is unattributed."))
            continue
        if len(udp_payload) > udp_length - 8:
            extra = len(udp_payload) - (udp_length - 8)
            capture.add(UNATTRIBUTED, REASON_UDP_LENGTH, extra, index)
            udp_payload = udp_payload[:udp_length - 8]

        direction, peer = _classify(server_port, src, dst, sport, dport)
        capture.packet_endpoints[index] = (direction, peer)
        for sibling in sibling_packets:
            capture.packet_endpoints[sibling] = (direction, peer)
        _decode_payload(capture, registry, udp_payload, index, direction, peer,
                        seen_sequences)

    for key, held in fragments.items():
        held_bytes = sum(len(f.data) for f in held)
        capture.add(UNATTRIBUTED, REASON_FRAGMENT_INCOMPLETE, held_bytes,
                    fragment_meta[key])
        capture.findings.append(Finding(
            "E2-005",
            f"IPv4 datagram {key} never completed: {len(held)} fragments, "
            f"{held_bytes} bytes, reported under {REASON_FRAGMENT_INCOMPLETE} rather "
            f"than dropped."))

    return capture


def _try_reassemble(parts: list[Fragment]) -> bytes | None:
    """Contiguous from offset 0, and the last fragment seen. Otherwise not yet."""
    if not any(not part.more for part in parts):
        return None
    ordered = sorted(parts, key=lambda p: p.offset)
    out = bytearray()
    for part in ordered:
        if part.offset != len(out):
            return None
        out.extend(part.data)
    return bytes(out)


def _classify(server_port: int | None, src: str, dst: str, sport: int, dport: int):
    if server_port is None:
        return "unknown", f"{src}:{sport}->{dst}:{dport}"
    if dport == server_port:
        return "ingress", f"{src}:{sport}"
    if sport == server_port:
        return "egress", f"{dst}:{dport}"
    return "unknown", f"{src}:{sport}->{dst}:{dport}"


def _decode_payload(capture: Capture, registry: Registry, payload: bytes, index: int,
                    direction: str, peer: str, seen_sequences: set) -> None:
    """A UDP payload: either a declared Tarsiege frame, or a stated residual."""
    if not payload:
        return
    header_bytes = registry.layout_bytes(FRAME_HEADER)
    record_bytes = registry.layout_bytes(RECORD_HEADER)

    if len(payload) < 2 or struct.unpack_from("<H", payload, 0)[0] != \
            registry.frame_magic:
        # The whole point of framing.tsv. A real Netcode datagram lands here.
        capture.add(UNATTRIBUTED, REASON_NOT_TARSIEGE, len(payload), index)
        return

    if len(payload) < header_bytes:
        capture.add(UNATTRIBUTED, REASON_FRAME_TRUNCATED, len(payload), index)
        capture.findings.append(Finding(
            "E2-002",
            f"packet {index}: Tarsiege magic in a {len(payload)}-byte payload; the "
            f"frame header is {header_bytes} bytes"))
        return

    header = registry.decode(FRAME_HEADER, payload[:header_bytes])
    frame = FrameDecode()
    frame.sequence = header["frame_sequence"]
    frame.protocol_version = header["protocol_version"]
    frame.synthetic = bool(header["flags"] & registry.frame_flag_synthetic)
    frame.direction = direction
    frame.peer = peer
    capture.frames.append(frame)
    if frame.synthetic:
        capture.saw_synthetic_frame = True

    declared_version = _current_protocol_version(registry)
    if declared_version is not None and frame.protocol_version != declared_version:
        capture.add(UNATTRIBUTED, REASON_PROTOCOL_DRIFT, len(payload), index)
        capture.findings.append(Finding(
            "E2-007",
            f"packet {index}: frame declares protocol version "
            f"{frame.protocol_version}; the registry is at {declared_version}. Its "
            f"bytes are unattributed — a layout from another version decoded against "
            f"this one produces per-type totals for fields that may not exist."))
        return

    frame_size = header["frame_size"]
    if frame_size > len(payload):
        capture.add(UNATTRIBUTED, REASON_FRAME_TRUNCATED, len(payload), index)
        capture.findings.append(Finding(
            "E2-002",
            f"packet {index}: frame declares {frame_size} bytes, the datagram carries "
            f"{len(payload)}"))
        return
    if frame_size < header_bytes:
        capture.add(UNATTRIBUTED, REASON_FRAME_TRUNCATED, len(payload), index)
        capture.findings.append(Finding(
            "E2-002",
            f"packet {index}: frame declares {frame_size} bytes, less than its own "
            f"{header_bytes}-byte header"))
        return

    key = (direction, peer, frame.sequence)
    if key in seen_sequences:
        frame.retransmission = True
        capture.retransmitted_packets.add(index)
    else:
        seen_sequences.add(key)
    repeat = frame.retransmission

    capture.add(OVERHEAD, "tarsiege_frame_header", header_bytes, index, repeat)
    if frame_size < len(payload):
        capture.add(UNATTRIBUTED, REASON_TRAILING, len(payload) - frame_size, index,
                    repeat)

    offset = header_bytes
    decoded = 0
    while decoded < header["message_count"]:
        if offset + record_bytes > frame_size:
            remaining = frame_size - offset
            capture.add(UNATTRIBUTED, REASON_FRAME_TRUNCATED, remaining, index)
            capture.findings.append(Finding(
                "E2-002",
                f"packet {index}: frame declares {header['message_count']} messages "
                f"and runs out of bytes after {decoded}"))
            return
        record = registry.decode(RECORD_HEADER, payload[offset:offset + record_bytes])
        capture.add(OVERHEAD, "tarsiege_message_record", record_bytes, index, repeat)
        offset += record_bytes
        size = record["payload_size"]
        message_id = record["message_id"]
        decoded += 1

        if offset + size > frame_size:
            remaining = frame_size - offset
            capture.add(UNATTRIBUTED, REASON_FRAME_TRUNCATED, remaining, index)
            capture.findings.append(Finding(
                "E2-002",
                f"packet {index}: message {message_id} declares {size} payload bytes "
                f"and {remaining} remain in the frame"))
            return

        name = _message_by_id(registry, message_id)
        if name is None:
            capture.add(UNATTRIBUTED, REASON_UNKNOWN_TYPE, size, index)
            capture.findings.append(Finding(
                "E2-004",
                f"packet {index}: message_id {message_id} is not declared in "
                f"messages.tsv. Its {size} bytes are unattributed; an undeclared type "
                f"is a finding, never a skip."))
            offset += size
            continue

        message = registry.messages[name]
        if size + registry.framing_allowance > registry.size_ceiling:
            capture.add(UNATTRIBUTED, REASON_OVERSIZE, size, index)
            capture.findings.append(Finding(
                "E2-003",
                f"packet {index}: {name} declares {size} payload bytes, which with the "
                f"{registry.framing_allowance}-byte framing allowance exceeds "
                f"message_max_size_ceiling_bytes {registry.size_ceiling}. This is an "
                f"error, not a warning."))
            offset += size
            continue
        if message.max_size_bytes != "-" and size > int(message.max_size_bytes):
            capture.findings.append(Finding(
                "E2-003",
                f"packet {index}: {name} carries {size} bytes, above its declared "
                f"max_size_bytes {message.max_size_bytes}"))
        expected = registry.layout_bytes(name)
        if size != expected:
            capture.findings.append(Finding(
                "E2-008",
                f"packet {index}: {name} carries {size} bytes; its declared layout is "
                f"{expected}. Every message in the registry is fixed-length today; a "
                f"variable-length message needs a registry column before a decoder can "
                f"accept this."))

        frame.message_ids.append(message_id)
        capture.add(MESSAGE, name, size, index, repeat)
        offset += size

    if offset < frame_size:
        capture.add(UNATTRIBUTED, REASON_FRAME_SLACK, frame_size - offset, index)
        capture.findings.append(Finding(
            "E2-002",
            f"packet {index}: {frame_size - offset} bytes inside the frame follow the "
            f"last declared message"))


def _message_by_id(registry: Registry, message_id: int) -> str | None:
    for name, message in registry.messages.items():
        if message.wire_id == message_id:
            return name
    return None


def _current_protocol_version(registry: Registry) -> int | None:
    try:
        return int(registry.history_rows[-1]["protocol_version"])
    except (IndexError, KeyError, ValueError):
        return None


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("capture", type=Path)
    parser.add_argument("--root", default=str(REPO_ROOT), type=Path)
    parser.add_argument("--server-port", type=int)
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args(argv)

    try:
        registry = Registry.load(args.root)
        capture = decode_capture(args.capture, registry, server_port=args.server_port)
    except CannotRun as exc:
        print(f"{exc.code}  {CANNOT_RUN_MARKER}: {exc.message}", file=sys.stderr)
        return EXIT_CANNOT_RUN

    totals: dict[tuple[str, str], int] = {}
    for segment in capture.segments:
        totals[(segment.kind, segment.key)] = \
            totals.get((segment.kind, segment.key), 0) + segment.count

    if args.json:
        import json
        print(json.dumps({
            "file": str(capture.path),
            "file_bytes": capture.file_bytes,
            "linktype": capture.linktype_name,
            "packets": capture.packet_count,
            "frames": len(capture.frames),
            "totals": [{"kind": k, "key": v, "bytes": n}
                       for (k, v), n in sorted(totals.items())],
            "findings": [{"code": f.code, "message": f.message}
                         for f in capture.findings],
        }, indent=2))
    else:
        print(f"{capture.path}  {capture.file_bytes} bytes  "
              f"{capture.linktype_name}  {capture.packet_count} packets  "
              f"{len(capture.frames)} frames")
        for (kind, key), count in sorted(totals.items()):
            print(f"  {kind:<12} {key:<32} {count:>10}")
        for finding in capture.findings:
            print(f"{finding.code}  {finding.message}")

    return EXIT_FINDINGS if capture.findings else EXIT_OK


if __name__ == "__main__":
    sys.exit(main())
