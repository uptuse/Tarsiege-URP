#!/usr/bin/env python3
"""Guarded D9 v12 transaction, intentionally restricted to an isolated model.

This proposal cannot operate on the live repository. Build a model with
tests/model_v11.py, run --check, then run --apply. All target inputs are pinned and a
failed postcondition restores every modeled write.
"""

from __future__ import annotations

import argparse
import hashlib
import importlib.util
import json
import subprocess
import sys
from pathlib import Path


PROPOSAL = Path(__file__).resolve().parent
REPO = PROPOSAL.parents[2]
OVERLAYS = PROPOSAL / "overlays"
MARKER = ".d9-v12-transaction-model"

TRANSACTION_INPUTS = (
    "Model/a2-surface.txt",
    "Assets/Scripts/Simulation/SimulationPrimitives.cs",
    "Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs",
    "Tools/boundary/a2/golden/protocol-vectors.tsv",
    "Tools/boundary/a2/protocol-history.tsv",
    "Tools/boundary/a2/reason-codes.tsv",
    "Tools/boundary/a2/config.tsv",
    "Tools/boundary/a2/codec-sizes.tsv",
    "Tools/boundary/a2/protocol-messages.tsv",
    "Tools/wire/schema.py",
    "Tools/wire/schema/config.tsv",
    "Tools/wire/schema/types.tsv",
    "Tools/wire/schema/quantization.tsv",
    "Tools/wire/schema/messages.tsv",
    "Tools/wire/schema/fields.tsv",
    "Tools/wire/schema/vectors.tsv",
    "Tools/wire/schema/framing.tsv",
    "Tools/wire/schema/registry-history.tsv",
)


class Refusal(RuntimeError):
    pass


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def sha256_file(path: Path) -> str:
    return sha256_bytes(path.read_bytes())


def load_expected() -> dict[str, str]:
    rows = (OVERLAYS / "expected.tsv").read_text(encoding="utf-8").splitlines()
    if not rows or rows[0] != "key\tvalue":
        raise Refusal("expected.tsv has the wrong header")
    values: dict[str, str] = {}
    for row in rows[1:]:
        key, value = row.split("\t", 1)
        if key in values:
            raise Refusal(f"expected.tsv repeats {key}")
        values[key] = value
    return values


def replace_once(path: Path, old: str, new: str) -> None:
    text = path.read_text(encoding="utf-8")
    count = text.count(old)
    if count != 1:
        raise Refusal(f"{path}: expected one replacement source, found {count}: {old!r}")
    path.write_text(text.replace(old, new), encoding="utf-8")


def append_overlay(path: Path, overlay_name: str) -> None:
    addition = (OVERLAYS / overlay_name).read_text(encoding="utf-8")
    if not addition or not addition.endswith("\n"):
        raise Refusal(f"{overlay_name}: overlay must be nonempty and newline terminated")
    text = path.read_text(encoding="utf-8")
    for row in addition.splitlines():
        if row in text.splitlines():
            raise Refusal(f"{path}: overlay row already exists: {row[:80]}")
    if text and not text.endswith("\n"):
        raise Refusal(f"{path}: target is not newline terminated")
    path.write_text(text + addition, encoding="utf-8")


def schema_command(root: Path, *args: str) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        ["python3", str(root / "Tools/wire/schema.py"), "--root", str(root), *args],
        check=False,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        text=True,
    )


def last_data_row(path: Path) -> list[str]:
    rows = [
        row for row in path.read_text(encoding="utf-8").splitlines()
        if row and not row.startswith("#") and not row.startswith("protocol_version\t")
    ]
    if not rows:
        raise Refusal(f"{path}: no data rows")
    return rows[-1].split("\t")


def verify_pins(root: Path) -> None:
    expected_pins = (OVERLAYS / "model-v11-pins.sha256").read_text(encoding="utf-8")
    model_pins_path = root / "Model/v11-pins.sha256"
    if not model_pins_path.is_file() or model_pins_path.read_text(encoding="utf-8") != expected_pins:
        raise Refusal("model pin manifest is absent or differs from the reviewed proposal")
    listed: list[str] = []
    for row in expected_pins.splitlines():
        digest, relative = row.split("\t", 1)
        listed.append(relative)
        path = root / relative
        if not path.is_file():
            raise Refusal(f"pinned input missing: {relative}")
        if path.is_symlink() or not path.resolve().is_relative_to(root):
            raise Refusal(f"pinned input escapes the isolated model: {relative}")
        if path.stat().st_nlink != 1:
            raise Refusal(f"pinned input is hard-linked and unsafe to mutate: {relative}")
        actual = sha256_file(path)
        if actual != digest:
            raise Refusal(f"pinned input moved: {relative}: {actual}")
    if tuple(listed) != TRANSACTION_INPUTS:
        raise Refusal("pin manifest path set/order differs from transaction input set")


def preflight(root: Path, expected: dict[str, str]) -> str:
    if root.resolve() == REPO.resolve() or REPO.resolve() in root.resolve().parents:
        raise Refusal("the proposed transaction refuses the live repository root or any child of it")
    marker = root / MARKER
    if not marker.is_file() or marker.read_text(encoding="utf-8") != "version=11\nsource=isolated-proposal\n":
        raise Refusal("root is not the exact isolated v11 model, or it was already applied")
    if marker.is_symlink() or marker.stat().st_nlink != 1:
        raise Refusal("model marker is linked and unsafe")
    verify_pins(root)

    surface = root / "Model/a2-surface.txt"
    if len(surface.read_text(encoding="utf-8").splitlines()) != int(expected["pre_surface_lines"]):
        raise Refusal("v11 surface line count moved")
    if sha256_file(surface) != expected["pre_surface_sha256"]:
        raise Refusal("v11 surface fingerprint moved")

    golden = root / "Tools/boundary/a2/golden/protocol-vectors.tsv"
    if sha256_file(golden) != expected["pre_golden_sha256"]:
        raise Refusal("v11 golden digest moved")

    e1 = schema_command(root, "--print-fingerprint")
    if e1.returncode != 0 or e1.stdout.strip() != expected["pre_e1_fingerprint"]:
        raise Refusal(f"v11 E1 fingerprint moved: {e1.stdout.strip()} {e1.stderr.strip()}")

    a2_tail = last_data_row(root / "Tools/boundary/a2/protocol-history.tsv")
    if a2_tail[:3] != ["11", expected["pre_a2_fingerprint"], expected["pre_golden_sha256"]]:
        raise Refusal(f"A2 history tail is not the exact v11 predecessor: {a2_tail[:3]}")
    e1_tail = last_data_row(root / "Tools/wire/schema/registry-history.tsv")
    if e1_tail[:2] != ["11", expected["pre_e1_fingerprint"]]:
        raise Refusal(f"E1 history tail is not the exact v11 predecessor: {e1_tail[:2]}")

    version_source = (root / "Assets/Scripts/Simulation/SimulationPrimitives.cs").read_text(encoding="utf-8")
    if version_source.count("        public const ushort Version = 11;") != 1:
        raise Refusal("source protocol version is not exactly 11")
    pin_test = (root / "Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs").read_text(encoding="utf-8")
    if pin_test.count("Assert.That(TarsiegeProtocol.Version, Is.EqualTo(11));") != 1:
        raise Refusal("test protocol pin is not exactly 11")

    before_reason = (OVERLAYS / "reason.before.tsv").read_text(encoding="utf-8").rstrip("\n")
    reason_rows = (root / "Tools/boundary/a2/reason-codes.tsv").read_text(encoding="utf-8").splitlines()
    if sum(row == before_reason for row in reason_rows) != 1:
        raise Refusal("content_hash_mismatch is not the exact planned predecessor row")

    for overlay_name, target_name in (
        ("messages.append.tsv", "Tools/wire/schema/messages.tsv"),
        ("fields.append.tsv", "Tools/wire/schema/fields.tsv"),
        ("vectors.append.tsv", "Tools/wire/schema/vectors.tsv"),
        ("golden.append.tsv", "Tools/boundary/a2/golden/protocol-vectors.tsv"),
        ("protocol-history.append.tsv", "Tools/boundary/a2/protocol-history.tsv"),
        ("registry-history.append.tsv", "Tools/wire/schema/registry-history.tsv"),
    ):
        target_rows = (root / target_name).read_text(encoding="utf-8").splitlines()
        for row in (OVERLAYS / overlay_name).read_text(encoding="utf-8").splitlines():
            if row in target_rows:
                raise Refusal(f"preflight found already-applied row in {target_name}")

    view = schema_command(root, "--emit-view", "protocol-messages")
    if view.returncode != 0:
        raise Refusal(f"v11 protocol-message view refused: {view.stderr.strip()}")
    return view.stdout


def mutate(root: Path) -> None:
    replace_once(
        root / "Model/a2-surface.txt",
        "const SimulationProtocol.Version=11",
        "const SimulationProtocol.Version=12",
    )
    replace_once(
        root / "Assets/Scripts/Simulation/SimulationPrimitives.cs",
        "        public const ushort Version = 11;",
        "        public const ushort Version = 12;",
    )
    replace_once(
        root / "Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs",
        "Assert.That(TarsiegeProtocol.Version, Is.EqualTo(11));",
        "Assert.That(TarsiegeProtocol.Version, Is.EqualTo(12));",
    )

    schema = root / "Tools/wire/schema.py"
    replace_once(
        schema,
        'BYTE_LAYOUT_KINDS = {"rpc", "netvar", "state_codec", "frame_header", "record_header"}',
        'BYTE_LAYOUT_KINDS = {\n'
        '    "rpc", "netvar", "state_codec", "connection_payload", "frame_header",\n'
        '    "record_header"\n'
        '}',
    )
    replace_once(
        schema,
        '    if ";" in text:\n        return [float(part) for part in text.split(";")]\n'
        '    if "." in text or "e" in text or "E" in text:\n        return float(text)\n'
        '    return int(text, 0)',
        '    if ";" in text:\n        return [parse_value(part) for part in text.split(";")]\n'
        '    if _is_int(text):\n        return int(text, 0)\n'
        '    if "." in text or "e" in text or "E" in text:\n        return float(text)\n'
        '    raise CannotRun("E1-007", f"vector scalar {text!r} is neither integer nor float")',
    )
    replace_once(
        schema,
        '            value = list(raw) if codec == "f32x3" else raw[0]',
        '            value = list(raw) if codec in ("f32x3", "u64x4") else raw[0]',
    )

    replace_once(
        root / "Tools/wire/schema/types.tsv",
        "four ulongs, the §C8 SimulationContentHash. Not sized by codec-sizes.tsv because no wire message carries it — E1-010 only requires that of wire-message parameter types.",
        "four ulongs, the §C8 SimulationContentHash. Carried by the v12 ConnectionApprovalPayload and referenced by SimulationConfig.",
    )
    replace_once(
        root / "Tools/wire/schema/quantization.tsv",
        "Four raw_u64. The ContentHash256 layout; declared for completeness — nothing serializes it, see messages.tsv SimulationConfig.",
        "Four raw_u64. The ContentHash256 layout serialized by v12 ConnectionApprovalPayload and referenced by SimulationConfig.",
    )

    append_overlay(root / "Tools/wire/schema/messages.tsv", "messages.append.tsv")
    append_overlay(root / "Tools/wire/schema/fields.tsv", "fields.append.tsv")
    append_overlay(root / "Tools/wire/schema/vectors.tsv", "vectors.append.tsv")
    append_overlay(root / "Tools/boundary/a2/golden/protocol-vectors.tsv", "golden.append.tsv")
    append_overlay(root / "Tools/boundary/a2/protocol-history.tsv", "protocol-history.append.tsv")
    append_overlay(root / "Tools/wire/schema/registry-history.tsv", "registry-history.append.tsv")

    replace_once(
        root / "Tools/boundary/a2/reason-codes.tsv",
        (OVERLAYS / "reason.before.tsv").read_text(encoding="utf-8").rstrip("\n"),
        (OVERLAYS / "reason.after.tsv").read_text(encoding="utf-8").rstrip("\n"),
    )
    (root / MARKER).write_text("version=12\nsource=isolated-proposal\n", encoding="utf-8")


def load_registry(root: Path):
    path = root / "Tools/wire/schema.py"
    spec = importlib.util.spec_from_file_location("d9_v12_modeled_schema", path)
    if spec is None or spec.loader is None:
        raise Refusal("could not load modeled schema.py")
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module, module.Registry.load(root)


def postflight(root: Path, expected: dict[str, str], pre_view: str) -> dict[str, object]:
    surface = root / "Model/a2-surface.txt"
    if len(surface.read_text(encoding="utf-8").splitlines()) != int(expected["post_surface_lines"]):
        raise Refusal("post-v12 surface line count is wrong")
    if sha256_file(surface) != expected["post_surface_sha256"]:
        raise Refusal("post-v12 surface SHA is wrong")

    golden = root / "Tools/boundary/a2/golden/protocol-vectors.tsv"
    if sha256_file(golden) != expected["post_golden_sha256"]:
        raise Refusal("post-v12 golden SHA is wrong")

    e1 = schema_command(root, "--print-fingerprint")
    if e1.returncode != 0 or e1.stdout.strip() != expected["post_e1_fingerprint"]:
        raise Refusal(f"post-v12 E1 fingerprint is wrong: {e1.stdout.strip()} {e1.stderr.strip()}")
    post_view = schema_command(root, "--emit-view", "protocol-messages")
    if post_view.returncode != 0 or post_view.stdout != pre_view:
        raise Refusal("Tarsiege protocol-message view moved for NGO handshake data")
    if "ConnectionApprovalPayload" in post_view.stdout:
        raise Refusal("connection payload leaked into the Tarsiege message-ID view")

    gate = schema_command(root, "--json")
    if gate.returncode != 0:
        raise Refusal(f"post-v12 E1 gate is not green: {gate.stdout} {gate.stderr}")

    module, registry = load_registry(root)
    message, values = registry.vectors()["approval-version-content-sentinel"]
    encoded = registry.encode(message, values)
    if encoded.hex() != expected["sentinel_hex"] or len(encoded) != 34:
        raise Refusal("approval sentinel did not encode to the exact 34 bytes")
    decoded = registry.decode(message, encoded)
    if decoded != {
        "ProtocolVersion": 0x1234,
        "ContentHash": [
            0x0807060504030201,
            0x100F0E0D0C0B0A09,
            0x1817161514131211,
            0x201F1E1D1C1B1A19,
        ],
    }:
        raise Refusal(f"approval sentinel decode is wrong: {decoded}")
    del module

    a2_tail = last_data_row(root / "Tools/boundary/a2/protocol-history.tsv")
    e1_tail = last_data_row(root / "Tools/wire/schema/registry-history.tsv")
    if a2_tail[:3] != ["12", expected["post_a2_fingerprint"], expected["post_golden_sha256"]]:
        raise Refusal("post-v12 A2 history tail is wrong")
    if e1_tail[:2] != ["12", expected["post_e1_fingerprint"]]:
        raise Refusal("post-v12 E1 history tail is wrong")

    after_reason = (OVERLAYS / "reason.after.tsv").read_text(encoding="utf-8").rstrip("\n")
    reason_rows = (root / "Tools/boundary/a2/reason-codes.tsv").read_text(encoding="utf-8").splitlines()
    if sum(row == after_reason for row in reason_rows) != 1:
        raise Refusal("content_hash_mismatch did not flip to the exact emitted row")

    return {
        "verdict": "modeled-v12",
        "surface_lines": int(expected["post_surface_lines"]),
        "a2_fingerprint": expected["post_a2_fingerprint"],
        "surface_sha256": expected["post_surface_sha256"],
        "e1_fingerprint": expected["post_e1_fingerprint"],
        "golden_sha256": expected["post_golden_sha256"],
        "sentinel_hex": encoded.hex(),
        "e1_findings": json.loads(gate.stdout)["findings"],
    }


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", required=True, type=Path)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--check", action="store_true")
    mode.add_argument("--apply", action="store_true")
    parser.add_argument(
        "--simulate-postcondition-failure",
        action="store_true",
        help="test-only: fail after mutation to prove byte-for-byte rollback",
    )
    args = parser.parse_args()

    root = args.root.resolve()
    expected = load_expected()
    try:
        pre_view = preflight(root, expected)
        if args.check:
            print(json.dumps({
                "verdict": "ready",
                "model": str(root),
                "pre_a2_fingerprint": expected["pre_a2_fingerprint"],
                "pre_e1_fingerprint": expected["pre_e1_fingerprint"],
                "pre_golden_sha256": expected["pre_golden_sha256"],
            }, sort_keys=True))
            return 0

        paths = [root / relative for relative in TRANSACTION_INPUTS]
        paths.append(root / MARKER)
        backup = {path: path.read_bytes() for path in paths}
        try:
            mutate(root)
            if args.simulate_postcondition_failure:
                raise Refusal("simulated postcondition failure")
            verdict = postflight(root, expected, pre_view)
        except Exception:
            for path, data in backup.items():
                path.write_bytes(data)
            raise
        print(json.dumps(verdict, sort_keys=True))
        return 0
    except Exception as exc:
        print(json.dumps({"verdict": "refused", "message": str(exc)}, sort_keys=True), file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
