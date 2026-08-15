#!/usr/bin/env python3
#
# synth.py — build Tarsiege frames and pcap files from the registry.
#
# E2 calls its pcap fixtures "synthesized, not captured", and then says the thing that
# matters more than the fixtures:
#
#     "Synthetic pcaps are legitimate input for *decoder* tests and illegitimate as
#      *bandwidth evidence*. The tool must refuse to emit a gate verdict from a
#      fixture-tagged capture."
#
# So everything this module builds is TAGGED, in two independent places, and both tags
# are checked by attribute.py:
#
#   1. the frame header's synthetic flag (bit 0), inside the bytes themselves
#   2. a provenance sidecar written next to the file, `<name>.provenance.json`
#
# Two tags because either alone has a hole. A frame flag travels with a datagram that
# somebody replays into a real capture; a sidecar survives a frame format that changes
# under it. attribute.py refuses a verdict if EITHER says synthetic — and, separately,
# refuses a verdict when NO provenance sidecar exists at all, because an unlabelled
# capture is not evidence that it is real, it is evidence that nobody said.
#
# Nothing here is checked into the repository as a binary. The fixtures are built by
# the tests that use them, into a temporary directory, from the declarations in
# schema/. A checked-in .pcap is a fact about a byte layout that no longer has to agree
# with the registry; a generated one cannot drift.
#
# Usage:
#   Tools/wire/synth.py --out DIR [--linktype ethernet|sll|sll2|null|loop|raw]
#     writes the standard fixture set, for hand inspection or a one-off decode

from __future__ import annotations

import argparse
import hashlib
import json
import struct
import sys
from pathlib import Path

if __package__ in (None, ""):
    sys.path.insert(0, str(Path(__file__).resolve().parent))

from schema import Registry, REPO_ROOT  # noqa: E402

PCAP_MAGIC_US = 0xA1B2C3D4
PCAP_MAGIC_NS = 0xA1B23C4D
PCAP_MAGIC_NG = 0x0A0D0D0A

LINKTYPE_NULL = 0
LINKTYPE_ETHERNET = 1
LINKTYPE_RAW_12 = 12
LINKTYPE_RAW = 101
LINKTYPE_LOOP = 108
LINKTYPE_LINUX_SLL = 113
LINKTYPE_IPV4 = 228
LINKTYPE_IPV6 = 229
LINKTYPE_LINUX_SLL2 = 276

LINKTYPE_BY_NAME = {
    "null": LINKTYPE_NULL,
    "ethernet": LINKTYPE_ETHERNET,
    "raw": LINKTYPE_RAW,
    "loop": LINKTYPE_LOOP,
    "sll": LINKTYPE_LINUX_SLL,
    "sll2": LINKTYPE_LINUX_SLL2,
    "ipv4": LINKTYPE_IPV4,
}

DEFAULT_SNAPLEN = 262144
FRAME_HEADER = "TarsiegeFrameHeader"
RECORD_HEADER = "TarsiegeMessageRecord"


# ---------------------------------------------------------------------------
# Frames, built from the registry rather than from a struct literal here.
# ---------------------------------------------------------------------------

def build_frame(registry: Registry, payloads: list[tuple[int, bytes]], *,
                sequence: int = 1, synthetic: bool = True,
                protocol_version: int | None = None, magic: int | None = None,
                frame_size_override: int | None = None,
                count_override: int | None = None) -> bytes:
    """One Tarsiege frame: a header, then (message_id, payload) records.

    The overrides exist so tests can build the malformed frames the decoder has to
    reject. Nothing in normal use passes them.
    """
    body = bytearray()
    for message_id, payload in payloads:
        body.extend(registry.encode(RECORD_HEADER, {
            "message_id": message_id,
            "payload_size": len(payload),
        }))
        body.extend(payload)

    header_bytes = registry.layout_bytes(FRAME_HEADER)
    total = header_bytes + len(body)
    header = registry.encode(FRAME_HEADER, {
        "magic": registry.frame_magic if magic is None else magic,
        "protocol_version": (registry.protocol_version
                             if protocol_version is None else protocol_version),
        "flags": registry.frame_flag_synthetic if synthetic else 0,
        "frame_sequence": sequence,
        "message_count": len(payloads) if count_override is None else count_override,
        "frame_size": total if frame_size_override is None else frame_size_override,
    })
    return bytes(header) + bytes(body)


def encode_message_payload(registry: Registry, name: str, values: dict) -> bytes:
    return registry.encode(name, values)


def sample_command(registry: Registry, sequence: int) -> bytes:
    """A representative v8 SubmitInputRpc payload — one 61-byte command packet."""
    _, packet = registry.vectors()["commandpacket-single"]
    packet = dict(packet)
    packet["C0.Tick"] = sequence
    packet["C0.Sequence"] = sequence
    return registry.encode("NetworkPlayerOwnership.SubmitInputRpc", {
        "packet": packet,
    })


def sample_hit(registry: Registry, sequence: int) -> bytes:
    return registry.encode("NetworkPlayerOwnership.HitConfirmedRpc", {
        "commandSequence": sequence,
        "damage": 37.5,
    })


def sample_epoch(registry: Registry) -> bytes:
    return registry.encode("NetworkPlayerOwnership._scenarioStartServerTime",
                           {"value": 1234.5})


# ---------------------------------------------------------------------------
# Link, IP and UDP framing. Every layout here is a published standard; framing.tsv
# records each one as `proven` with its reference.
# ---------------------------------------------------------------------------

def link_header(linktype: int, *, vlan_tags: int = 0) -> bytes:
    if linktype == LINKTYPE_ETHERNET:
        header = bytes.fromhex("020000000001") + bytes.fromhex("020000000002")
        for _ in range(vlan_tags):
            header += struct.pack(">HH", 0x8100, 0x0064)
        return header + struct.pack(">H", 0x0800)
    if linktype == LINKTYPE_LINUX_SLL:
        return struct.pack(">HHH", 0, 1, 6) + b"\x02\x00\x00\x00\x00\x01\x00\x00" \
            + struct.pack(">H", 0x0800)
    if linktype == LINKTYPE_LINUX_SLL2:
        return struct.pack(">HHIHBB", 0x0800, 0, 2, 1, 0, 6) \
            + b"\x02\x00\x00\x00\x00\x01\x00\x00"
    if linktype == LINKTYPE_NULL:
        return struct.pack("<I", 2)
    if linktype == LINKTYPE_LOOP:
        return struct.pack(">I", 2)
    if linktype in (LINKTYPE_RAW, LINKTYPE_RAW_12, LINKTYPE_IPV4):
        return b""
    raise ValueError(f"synth does not build link headers for linktype {linktype}")


def ipv4_header(src: str, dst: str, payload_len: int, *, ident: int = 0x4242,
                flags_frag: int = 0, options: bytes = b"") -> bytes:
    if len(options) % 4:
        raise ValueError("IPv4 options must be a multiple of 4 bytes")
    ihl = 5 + len(options) // 4
    total = ihl * 4 + payload_len
    header = struct.pack(">BBHHHBBH4s4s",
                         0x40 | ihl, 0, total, ident, flags_frag, 64, 17, 0,
                         bytes(int(p) for p in src.split(".")),
                         bytes(int(p) for p in dst.split(".")))
    return header + options


def udp_datagram(sport: int, dport: int, payload: bytes) -> bytes:
    return struct.pack(">HHHH", sport, dport, 8 + len(payload), 0) + payload


def udp_packet(linktype: int, src: str, dst: str, sport: int, dport: int,
               payload: bytes, *, vlan_tags: int = 0, ip_options: bytes = b"") -> bytes:
    datagram = udp_datagram(sport, dport, payload)
    return (link_header(linktype, vlan_tags=vlan_tags)
            + ipv4_header(src, dst, len(datagram), options=ip_options)
            + datagram)


def udp_packet_fragments(linktype: int, src: str, dst: str, sport: int, dport: int,
                         payload: bytes, *, fragment_bytes: int,
                         ident: int = 0x5151, drop_last: bool = False) -> list[bytes]:
    """Split one UDP datagram into IPv4 fragments.

    fragment_bytes must be a multiple of 8: the IPv4 fragment offset field counts
    8-byte units, so a fragment that is not a multiple of 8 is not expressible.
    """
    if fragment_bytes % 8:
        raise ValueError("IPv4 fragment payloads are counted in 8-byte units")
    datagram = udp_datagram(sport, dport, payload)
    packets = []
    offset = 0
    while offset < len(datagram):
        chunk = datagram[offset:offset + fragment_bytes]
        more = offset + len(chunk) < len(datagram)
        flags_frag = (0x2000 if more else 0) | (offset // 8)
        packets.append(link_header(linktype)
                       + ipv4_header(src, dst, len(chunk), ident=ident,
                                     flags_frag=flags_frag)
                       + chunk)
        offset += len(chunk)
    if drop_last:
        packets.pop()
    return packets


# ---------------------------------------------------------------------------
# pcap files.
# ---------------------------------------------------------------------------

def write_pcap(packets: list[bytes], *, linktype: int = LINKTYPE_ETHERNET,
               snaplen: int = DEFAULT_SNAPLEN, endian: str = "<",
               magic: int = PCAP_MAGIC_US, start_us: int = 0,
               step_us: int = 1000, caplens: list[int] | None = None) -> bytes:
    """A classic libpcap savefile. 24-byte global header, 16 bytes per record.

    caplens lets a test build a snaplen-truncated capture: the record still declares
    the original length, and fewer bytes follow it.
    """
    out = bytearray()
    out.extend(struct.pack(f"{endian}IHHiIII", magic, 2, 4, 0, 0, snaplen, linktype))
    for index, packet in enumerate(packets):
        timestamp = start_us + index * step_us
        caplen = len(packet) if caplens is None else caplens[index]
        out.extend(struct.pack(f"{endian}IIII", timestamp // 1_000_000,
                               timestamp % 1_000_000, caplen, len(packet)))
        out.extend(packet[:caplen])
    return bytes(out)


def write_provenance(path: Path, *, synthetic: bool = True, note: str = "",
                     capture: dict | None = None) -> Path:
    """The sidecar attribute.py requires before it will emit a gate verdict."""
    sidecar = path.with_suffix(path.suffix + ".provenance.json")
    document = {
        "schema": 1,
        "synthetic": synthetic,
        "capture_file": path.name,
        "capture_sha256": hashlib.sha256(path.read_bytes()).hexdigest(),
        "note": note,
    }
    if capture:
        document.update(capture)
    sidecar.write_text(json.dumps(document, indent=2) + "\n", encoding="utf-8")
    return sidecar


# ---------------------------------------------------------------------------
# The standard fixture set. Built by tests into a temporary directory; also
# writable to disk for hand inspection.
# ---------------------------------------------------------------------------

def standard_fixtures(registry: Registry, *,
                      linktype: int = LINKTYPE_ETHERNET) -> dict[str, bytes]:
    client, server = "10.0.0.2", "10.0.0.1"
    cport, sport = 51000, 7777

    def to_server(payload: bytes) -> bytes:
        return udp_packet(linktype, client, server, cport, sport, payload)

    def to_client(payload: bytes) -> bytes:
        return udp_packet(linktype, server, client, sport, cport, payload)

    commands = [to_server(build_frame(registry, [(1, sample_command(registry, n))],
                                      sequence=n)) for n in range(1, 6)]
    replies = [to_client(build_frame(registry, [(2, sample_hit(registry, n)),
                                                (3, sample_epoch(registry))],
                                     sequence=n)) for n in range(1, 4)]

    retransmit = to_server(build_frame(registry, [(1, sample_command(registry, 3))],
                                       sequence=3))

    big = build_frame(registry, [(1, sample_command(registry, n)) for n in range(60)],
                      sequence=99)
    fragments = udp_packet_fragments(linktype, client, server, cport, sport, big,
                                     fragment_bytes=1480)

    return {
        "quiet-movement.pcap": write_pcap(commands + replies, linktype=linktype),
        "retransmission.pcap": write_pcap(commands + [retransmit], linktype=linktype),
        "fragmented.pcap": write_pcap(fragments, linktype=linktype),
        "mixed.pcap": write_pcap(commands + fragments + replies + [retransmit],
                                 linktype=linktype),
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", default=str(REPO_ROOT), type=Path)
    parser.add_argument("--out", required=True, type=Path)
    parser.add_argument("--linktype", default="ethernet",
                        choices=sorted(LINKTYPE_BY_NAME))
    args = parser.parse_args(argv)

    registry = Registry.load(args.root)
    args.out.mkdir(parents=True, exist_ok=True)
    for name, data in standard_fixtures(
            registry, linktype=LINKTYPE_BY_NAME[args.linktype]).items():
        path = args.out / name
        path.write_bytes(data)
        write_provenance(path, synthetic=True,
                         note="Built by Tools/wire/synth.py. Decoder input only; "
                              "never bandwidth evidence.")
        print(f"{path}  {len(data)} bytes")
    return 0


if __name__ == "__main__":
    sys.exit(main())
