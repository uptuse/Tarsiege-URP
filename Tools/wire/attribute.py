#!/usr/bin/env python3
#
# attribute.py — the ledger, the reconciliation, and the refusal (E2).
#
# E2's gate, in full:
#
#     "Decoded totals reconcile with the pcap's own byte count to within framing
#      overhead, and the residual ('unattributed') bucket is reported, never silently
#      absorbed."
#
# and its note, which is the more load-bearing half:
#
#     "Synthetic pcaps are legitimate input for *decoder* tests and illegitimate as
#      *bandwidth evidence*. The tool must refuse to emit a gate verdict from a
#      fixture-tagged capture."
#
# THE RECONCILIATION IS EXACT, NOT APPROXIMATE. "to within framing overhead" is not a
# tolerance here: framing overhead is itemised per layer, so the identity closes on the
# nose —
#
#     overhead + attributed + unattributed == file size in bytes
#
# — and a mismatch is a finding under E2-005, not a rounding note. A ledger that
# balances to within a few percent is a ledger that will absorb a whole message type
# when one appears.
#
# THE REFUSAL IS FAIL-CLOSED IN BOTH DIRECTIONS. `--gate` needs a provenance sidecar
# that says the capture is real. No sidecar is not "probably real": it is nobody
# saying, and it refuses. A sidecar saying synthetic refuses. A frame with the synthetic
# flag set refuses even if the sidecar disagrees, because the tag inside the bytes
# outlives the file they were copied out of.
#
# Exit codes:  0  reconciled; with --gate, a verdict was emitted and passed
#              1  findings, or --gate verdict failed
#              2  could not run (undecodable capture, or --gate with no provenance)
#
# Usage:
#   Tools/wire/attribute.py CAPTURE [--server-port N] [--gate] [--json] [--root DIR]

from __future__ import annotations

import argparse
import hashlib
import json
import re
import sys
from pathlib import Path

if __package__ in (None, ""):
    sys.path.insert(0, str(Path(__file__).resolve().parent))

from schema import (  # noqa: E402
    CANNOT_RUN_MARKER, CannotRun, EXIT_CANNOT_RUN, EXIT_FINDINGS, EXIT_OK, Finding,
    REPO_ROOT, Registry,
)
from decode import MESSAGE, OVERHEAD, UNATTRIBUTED, Capture, decode_capture  # noqa: E402

PROVENANCE_SUFFIX = ".provenance.json"
_SHA256_RE = re.compile(r"\A[0-9a-f]{64}\Z")


class Ledger:
    """Every byte of the file, in exactly one bucket."""

    def __init__(self, capture: Capture):
        self.capture = capture
        self.overhead: dict[str, int] = {}
        self.messages: dict[str, dict] = {}
        self.unattributed: dict[str, int] = {}
        self.peers: dict[str, dict] = {}
        self.findings: list[Finding] = list(capture.findings)

        for segment in capture.segments:
            if segment.kind == OVERHEAD:
                self.overhead[segment.key] = \
                    self.overhead.get(segment.key, 0) + segment.count
            elif segment.kind == MESSAGE:
                entry = self.messages.setdefault(
                    segment.key,
                    {"gross_bytes": 0, "retransmitted_bytes": 0, "net_bytes": 0,
                     "count": 0})
                entry["gross_bytes"] += segment.count
                entry["count"] += 1
                if segment.retransmission:
                    entry["retransmitted_bytes"] += segment.count
                else:
                    entry["net_bytes"] += segment.count
            else:
                self.unattributed[segment.key] = \
                    self.unattributed.get(segment.key, 0) + segment.count

            direction, peer = capture.packet_endpoints.get(
                segment.packet, ("unknown", "-"))
            bucket = self.peers.setdefault(
                peer, {"ingress_bytes": 0, "egress_bytes": 0, "unknown_bytes": 0,
                       "packets": set()})
            bucket[f"{direction}_bytes"] += segment.count
            if segment.packet >= 0:
                bucket["packets"].add(segment.packet)

        for bucket in self.peers.values():
            bucket["packets"] = len(bucket["packets"])

        self.overhead_total = sum(self.overhead.values())
        self.attributed_total = sum(m["gross_bytes"] for m in self.messages.values())
        self.unattributed_total = sum(self.unattributed.values())
        self.accounted = (self.overhead_total + self.attributed_total
                          + self.unattributed_total)

        if self.accounted != capture.file_bytes:
            self.findings.append(Finding(
                "E2-005",
                f"reconciliation failed: {self.accounted} bytes accounted, the file is "
                f"{capture.file_bytes}. Difference {capture.file_bytes - self.accounted}"
                f". Every byte lands in exactly one bucket or the per-type totals are "
                f"not totals."))

        self.retransmitted_wire_bytes = sum(
            s.count for s in capture.segments
            if s.packet in capture.retransmitted_packets)

    # -- derived reporting --------------------------------------------------

    @property
    def directions(self) -> dict[str, int]:
        out = {"ingress": 0, "egress": 0, "unknown": 0}
        for segment in self.capture.segments:
            direction, _ = self.capture.packet_endpoints.get(
                segment.packet, ("unknown", "-"))
            out[direction] += segment.count
        return out

    def as_dict(self) -> dict:
        capture = self.capture
        duration = capture.duration_seconds
        return {
            "schema": 1,
            "file": str(capture.path),
            "file_bytes": capture.file_bytes,
            "linktype": capture.linktype_name,
            "packets": capture.packet_count,
            "frames": len(capture.frames),
            "reconciliation": {
                "overhead_bytes": self.overhead_total,
                "attributed_bytes": self.attributed_total,
                "unattributed_bytes": self.unattributed_total,
                "accounted_bytes": self.accounted,
                "file_bytes": capture.file_bytes,
                "balanced": self.accounted == capture.file_bytes,
            },
            "overhead": dict(sorted(self.overhead.items())),
            "by_message_type": {
                name: {k: v for k, v in entry.items()}
                for name, entry in sorted(self.messages.items())
            },
            "unattributed": dict(sorted(self.unattributed.items())),
            "wire": {
                "origlen_bytes": capture.wire_bytes,
                "captured_bytes": capture.captured_bytes,
                "snaplen_missing_bytes": capture.wire_bytes - capture.captured_bytes,
            },
            "rates": {
                "duration_seconds": duration,
                "packets_per_second": (capture.packet_count / duration
                                       if duration > 0 else None),
                "mtu_fragmentation_rate": (capture.fragment_packets
                                           / capture.packet_count
                                           if capture.packet_count else 0.0),
                "fragmented_datagrams": capture.fragment_datagrams,
                "fragment_packets": capture.fragment_packets,
            },
            "directions": self.directions,
            "peers": dict(sorted(self.peers.items())),
            "retransmission": {
                "packets": len(capture.retransmitted_packets),
                "wire_bytes": self.retransmitted_wire_bytes,
                "multiplier": (capture.packet_count
                               / (capture.packet_count
                                  - len(capture.retransmitted_packets))
                               if capture.packet_count
                               > len(capture.retransmitted_packets) else None),
            },
            "findings": [{"code": f.code, "message": f.message}
                         for f in self.findings],
        }


# ---------------------------------------------------------------------------
# Provenance. The half of E2 that keeps a fixture out of an evidence table.
# ---------------------------------------------------------------------------

def read_provenance(capture_path: Path) -> dict | None:
    sidecar = capture_path.with_suffix(capture_path.suffix + PROVENANCE_SUFFIX)
    if not sidecar.is_file():
        return None
    try:
        document = json.loads(sidecar.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        raise CannotRun("E2-006", f"{sidecar}: unreadable provenance ({exc})") from exc
    if not isinstance(document, dict):
        raise CannotRun("E2-006", f"{sidecar}: provenance must be a JSON object")
    if isinstance(document.get("schema"), bool) or document.get("schema") != 1:
        raise CannotRun("E2-006", f"{sidecar}: provenance schema must be integer 1")
    if not isinstance(document.get("synthetic"), bool):
        raise CannotRun("E2-006", f"{sidecar}: synthetic must be a declared boolean")
    if document.get("capture_file") != capture_path.name:
        raise CannotRun(
            "E2-006",
            f"{sidecar}: capture_file is {document.get('capture_file')!r}, expected "
            f"{capture_path.name!r}; a sidecar copied from another capture is not "
            "provenance for this one")
    declared_hash = document.get("capture_sha256")
    if not isinstance(declared_hash, str) or not _SHA256_RE.match(declared_hash):
        raise CannotRun(
            "E2-006", f"{sidecar}: capture_sha256 must be 64 lowercase hex digits")
    try:
        actual_hash = hashlib.sha256(capture_path.read_bytes()).hexdigest()
    except OSError as exc:
        raise CannotRun("E2-006", f"{capture_path}: cannot hash capture ({exc})") from exc
    if declared_hash != actual_hash:
        raise CannotRun(
            "E2-006",
            f"{sidecar}: capture_sha256 is {declared_hash}, actual capture is "
            f"{actual_hash}; the sidecar and capture are not a pair")
    note = document.get("note", "")
    if not isinstance(note, str):
        raise CannotRun("E2-006", f"{sidecar}: note must be a string")
    return document


def verdict(ledger: Ledger, provenance: dict | None) -> tuple[bool, str]:
    """(may a gate verdict be emitted, why not). Refuses by default."""
    capture = ledger.capture
    if provenance is None:
        return False, (
            f"no {capture.path.name}{PROVENANCE_SUFFIX} beside the capture. An "
            f"unlabelled capture is not evidence that it is real; it is evidence that "
            f"nobody said. Write the sidecar at capture time.")
    if provenance.get("synthetic") is not False:
        return False, (
            f"provenance declares synthetic={provenance.get('synthetic')!r}. Synthetic "
            f"pcaps are legitimate decoder input and illegitimate as bandwidth "
            f"evidence.")
    if capture.saw_synthetic_frame:
        return False, (
            "a frame in this capture carries the synthetic flag, whatever the "
            "provenance sidecar says. The tag inside the bytes outlives the file they "
            "were copied out of.")
    if capture.wire_bytes != capture.captured_bytes:
        return False, (
            f"{capture.wire_bytes - capture.captured_bytes} wire bytes were never "
            f"captured (snaplen truncation). A capture that did not record the packets "
            f"cannot measure them.")
    if ledger.accounted != capture.file_bytes:
        return False, "the ledger does not reconcile; see E2-005."
    if ledger.findings:
        codes = ", ".join(sorted({finding.code for finding in ledger.findings}))
        return False, (
            f"the decoder reported findings ({codes}). A malformed or incomplete "
            "capture may be inspected, but cannot emit an evidence verdict.")
    return True, "provenance declares a real capture and the ledger reconciles"


def build(capture_path: Path, root: Path, *, server_port: int | None = None) -> Ledger:
    registry = Registry.load(root)
    capture = decode_capture(capture_path, registry, server_port=server_port)
    return Ledger(capture)


def render_text(ledger: Ledger, allowed: bool, reason: str, gate: bool) -> str:
    document = ledger.as_dict()
    lines = [
        f"{document['file']}",
        f"  {document['file_bytes']} file bytes · {document['packets']} packets · "
        f"{document['frames']} frames · {document['linktype']}",
        "",
        "  overhead",
    ]
    for layer, count in document["overhead"].items():
        lines.append(f"    {layer:<28} {count:>10}")
    lines.append("")
    lines.append("  attributed by message type      gross       net   retransmitted")
    if not document["by_message_type"]:
        lines.append("    (none)")
    for name, entry in document["by_message_type"].items():
        lines.append(f"    {name:<28} {entry['gross_bytes']:>9} "
                     f"{entry['net_bytes']:>9} {entry['retransmitted_bytes']:>9}")
    lines.append("")
    lines.append("  unattributed")
    if not document["unattributed"]:
        lines.append("    (none)")
    for reason_code, count in document["unattributed"].items():
        lines.append(f"    {reason_code:<28} {count:>10}")
    reconciliation = document["reconciliation"]
    lines.extend([
        "",
        f"  overhead {reconciliation['overhead_bytes']} + attributed "
        f"{reconciliation['attributed_bytes']} + unattributed "
        f"{reconciliation['unattributed_bytes']} = "
        f"{reconciliation['accounted_bytes']} of {reconciliation['file_bytes']}"
        f"  [{'balanced' if reconciliation['balanced'] else 'UNBALANCED'}]",
        f"  fragmentation rate {document['rates']['mtu_fragmentation_rate']:.4f} · "
        f"retransmitted packets {document['retransmission']['packets']} "
        f"({document['retransmission']['wire_bytes']} bytes)",
        f"  ingress {document['directions']['ingress']} · egress "
        f"{document['directions']['egress']} · unclassified "
        f"{document['directions']['unknown']}",
    ])
    if gate:
        lines.append("")
        lines.append(f"  gate verdict: {'EMITTED' if allowed else 'REFUSED'} — {reason}")
    for finding in ledger.findings:
        lines.append(f"{finding.code}  {finding.message}")
    return "\n".join(lines) + "\n"


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("capture", type=Path)
    parser.add_argument("--root", default=str(REPO_ROOT), type=Path)
    parser.add_argument("--server-port", type=int)
    parser.add_argument("--gate", action="store_true",
                        help="emit a bandwidth-gate verdict, or refuse and exit 2")
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args(argv)

    try:
        ledger = build(args.capture, args.root, server_port=args.server_port)
        provenance = read_provenance(args.capture)
    except CannotRun as exc:
        print(f"{exc.code}  {CANNOT_RUN_MARKER}: {exc.message}", file=sys.stderr)
        return EXIT_CANNOT_RUN

    allowed, reason = verdict(ledger, provenance)

    if args.json:
        document = ledger.as_dict()
        document["gate"] = {"requested": args.gate, "emitted": bool(args.gate
                                                                   and allowed),
                            "reason": reason}
        print(json.dumps(document, indent=2))
    else:
        sys.stdout.write(render_text(ledger, allowed, reason, args.gate))

    if args.gate and not allowed:
        print(f"E2-006  {CANNOT_RUN_MARKER}: {reason}", file=sys.stderr)
        return EXIT_CANNOT_RUN
    return EXIT_FINDINGS if ledger.findings else EXIT_OK


if __name__ == "__main__":
    sys.exit(main())
