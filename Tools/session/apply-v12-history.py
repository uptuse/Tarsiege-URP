#!/usr/bin/env python3
"""Operator-owned, rollback-capable D9 protocol-v12 promotion.

The command intentionally has no root override.  It can promote only the repository
that physically contains this script, after every live-v11 input and every reviewed
overlay matches its recorded digest.  Import-only test hooks exercise the transaction
against a marked temporary model; the command-line path always refuses models.
"""

from __future__ import annotations

import argparse
import hashlib
import importlib.util
import json
import os
import secrets
import signal
import stat
import subprocess
import sys
import tempfile
from pathlib import Path
from typing import Callable


SCRIPT = Path(__file__).absolute()
REPO = SCRIPT.parents[2]
OVERLAYS = REPO / "Tools/session/v12"
PIN_MANIFEST = OVERLAYS / "live-v11-pins.tsv"
OVERLAY_MANIFEST = OVERLAYS / "overlay-pins.sha256"
SOURCE_REPLACEMENTS = OVERLAYS / "source-replacements.json"
MODEL_MARKER = ".d9-v12-transaction-model"
LOCK = REPO / "Tools/session/.apply-v12-history.lock"
JOURNAL_ROOT_REL = Path("Artifacts/session/v12-promotion")

# Updated only when the reviewed overlay bundle changes. This prevents replacing the
# overlay manifest together with the files it authenticates.
EXPECTED_OVERLAY_MANIFEST_SHA256 = "3cacb4a58ee859b2276016ab5eb1661a7405cd98f2028b1a91423fa9efe63af0"
EXPECTED_LIVE_PIN_MANIFEST_SHA256 = "2ec1bd49a137a85fc159107e687b2513ee637ab2d8a9ddbecc9eaac376c0cc8e"

STATIC_MUTATED = {
    "Assets/Scripts/Simulation/SimulationPrimitives.cs",
    "Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs",
    "Assets/Scripts/Networking/Bootstrap/ConnectionApprovalGate.cs",
    "Assets/Scripts/Networking/Bootstrap/NetworkSessionController.cs",
    "Assets/Tests/EditMode/Networking/ConnectionApprovalGateTests.cs",
    "Assets/Tests/EditMode/Networking/SessionContentSnapshotTests.cs",
    "Tools/boundary/a2/golden/protocol-vectors.tsv",
    "Tools/boundary/a2/protocol-history.tsv",
    "Tools/boundary/a2/reason-codes.tsv",
    "Tools/wire/schema.py",
    "Tools/wire/schema/types.tsv",
    "Tools/wire/schema/quantization.tsv",
    "Tools/wire/schema/messages.tsv",
    "Tools/wire/schema/fields.tsv",
    "Tools/wire/schema/vectors.tsv",
    "Tools/wire/schema/registry-history.tsv",
}


class Refusal(RuntimeError):
    pass


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def sha256_file(path: Path) -> str:
    return sha256_bytes(path.read_bytes())


def refuse_if_linked(path: Path, root: Path, *, require_file: bool = True) -> None:
    try:
        relative = path.absolute().relative_to(root.absolute())
    except ValueError as exc:
        raise Refusal(f"path escapes transaction root: {path}") from exc
    cursor = root.absolute()
    chain = [cursor]
    for part in relative.parts:
        cursor = cursor / part
        chain.append(cursor)
    for candidate in chain:
        try:
            info = candidate.lstat()
        except FileNotFoundError as exc:
            raise Refusal(f"required path is missing: {candidate}") from exc
        if stat.S_ISLNK(info.st_mode):
            raise Refusal(f"symlink/reparse path refused: {candidate}")
    info = path.lstat()
    if require_file and not stat.S_ISREG(info.st_mode):
        raise Refusal(f"regular file required: {path}")
    if require_file and info.st_nlink != 1:
        raise Refusal(f"hard-linked input refused: {path}")


def ensure_production_root(root: Path = REPO, script: Path = SCRIPT) -> None:
    root = root.absolute()
    script = script.absolute()
    if script.is_symlink():
        raise Refusal("symlinked transaction script refused")
    if root == Path(root.anchor) or not root.name or root.parent == Path(root.anchor):
        raise Refusal(f"filesystem root or root child refused: {root}")
    refuse_if_linked(script, root)
    marker = root / MODEL_MARKER
    if marker.exists() or marker.is_symlink():
        raise Refusal("isolated/model root refused by the production operator command")
    git_marker = root / ".git"
    if not git_marker.exists() or git_marker.is_symlink():
        raise Refusal("script is not inside the exact live repository")
    if (root / "docs/proposed/phase-d9-approval-v12/apply-v12-proposed.py").resolve() == script.resolve():
        raise Refusal("proposal/model transaction cannot promote the live repository")


def load_two_column(path: Path, header: str) -> dict[str, str]:
    rows = path.read_text(encoding="utf-8").splitlines()
    if not rows or rows[0] != header:
        raise Refusal(f"{path}: wrong header")
    result: dict[str, str] = {}
    for row in rows[1:]:
        if not row:
            continue
        key, value = row.split("\t", 1)
        if key in result:
            raise Refusal(f"{path}: duplicate key {key}")
        result[key] = value
    return result


def load_expected(root: Path) -> dict[str, str]:
    return load_two_column(root / "Tools/session/v12/expected.tsv", "key\tvalue")


def load_replacements(root: Path) -> list[dict[str, str]]:
    raw = json.loads((root / "Tools/session/v12/source-replacements.json").read_text(encoding="utf-8"))
    if raw.get("schema") != 1 or not isinstance(raw.get("replacements"), list):
        raise Refusal("source-replacements.json has the wrong schema")
    replacements: list[dict[str, str]] = []
    for index, item in enumerate(raw["replacements"]):
        if set(item) != {"path", "old", "new"}:
            raise Refusal(f"source replacement {index} has unexpected keys")
        if item["path"] not in STATIC_MUTATED:
            raise Refusal(f"source replacement {index} targets an ungoverned path")
        if not item["old"] or item["old"] == item["new"]:
            raise Refusal(f"source replacement {index} is empty or inert")
        replacements.append(item)
    source_paths = {item["path"] for item in replacements}
    required = {"Assets/Scripts/Networking/Bootstrap/NetworkSessionController.cs"}
    if not required.issubset(source_paths):
        raise Refusal("controller/gate/test overlays are incomplete")
    return replacements


def load_source_overlays(root: Path) -> dict[str, str]:
    rows = (root / "Tools/session/v12/source-overlays.tsv").read_text(
        encoding="utf-8").splitlines()
    if not rows or rows[0] != "target\toverlay":
        raise Refusal("source-overlays.tsv has the wrong header")
    overlays: dict[str, str] = {}
    for row in rows[1:]:
        target, overlay = row.split("\t", 1)
        if target in overlays or target not in STATIC_MUTATED:
            raise Refusal(f"invalid or duplicate source overlay target: {target}")
        overlays[target] = overlay
    required = {
        "Assets/Scripts/Networking/Bootstrap/ConnectionApprovalGate.cs",
        "Assets/Tests/EditMode/Networking/ConnectionApprovalGateTests.cs",
    }
    if set(overlays) != required:
        raise Refusal("gate/test source overlay set is incomplete or oversized")
    return overlays


def load_pin_manifest(root: Path) -> dict[str, tuple[str, str]]:
    path = root / "Tools/session/v12/live-v11-pins.tsv"
    rows = path.read_text(encoding="utf-8").splitlines()
    if not rows or rows[0] != "sha256\trole\tpath":
        raise Refusal("live-v11-pins.tsv has the wrong header")
    pins: dict[str, tuple[str, str]] = {}
    for row in rows[1:]:
        digest, role, relative = row.split("\t", 2)
        if relative in pins or role not in {"mutate", "precondition"}:
            raise Refusal(f"invalid or duplicate pin row: {row}")
        if len(digest) != 64 or any(c not in "0123456789abcdef" for c in digest):
            raise Refusal(f"invalid pin digest: {relative}")
        pins[relative] = (digest, role)
    mutated = {path for path, (_, role) in pins.items() if role == "mutate"}
    if mutated != STATIC_MUTATED:
        missing = sorted(STATIC_MUTATED - mutated)
        extra = sorted(mutated - STATIC_MUTATED)
        raise Refusal(f"pin/mutation path set differs: missing={missing}, extra={extra}")
    return pins


def verify_overlay_bundle(root: Path, *, production: bool) -> None:
    manifest = root / "Tools/session/v12/overlay-pins.sha256"
    refuse_if_linked(manifest, root)
    if production and sha256_file(manifest) != EXPECTED_OVERLAY_MANIFEST_SHA256:
        raise Refusal("overlay pin manifest moved")
    listed: set[str] = set()
    for row in manifest.read_text(encoding="utf-8").splitlines():
        digest, relative = row.split("\t", 1)
        if relative in listed:
            raise Refusal(f"duplicate overlay pin: {relative}")
        listed.add(relative)
        path = root / relative
        refuse_if_linked(path, root)
        if sha256_file(path) != digest:
            raise Refusal(f"reviewed overlay moved: {relative}")
    required = {
        "Tools/session/v12/expected.tsv",
        "Tools/session/v12/source-replacements.json",
        "Tools/session/v12/messages.append.tsv",
        "Tools/session/v12/fields.append.tsv",
        "Tools/session/v12/vectors.append.tsv",
        "Tools/session/v12/golden.append.tsv",
        "Tools/session/v12/protocol-history.append.tsv",
        "Tools/session/v12/registry-history.append.tsv",
        "Tools/session/v12/reason.before.tsv",
        "Tools/session/v12/reason.after.tsv",
        "Tools/session/v12/source-overlays.tsv",
        "Tools/session/v12/source/ConnectionApprovalGate.cs.after",
        "Tools/session/v12/source/ConnectionApprovalGateTests.cs.after",
    }
    if listed != required:
        raise Refusal(f"overlay path set differs: missing={sorted(required-listed)}, extra={sorted(listed-required)}")


def verify_live_pins(root: Path) -> dict[str, tuple[str, str]]:
    refuse_if_linked(root / "Tools/session/v12/live-v11-pins.tsv", root)
    pins = load_pin_manifest(root)
    for relative, (digest, _) in pins.items():
        path = root / relative
        refuse_if_linked(path, root)
        actual = sha256_file(path)
        if actual != digest:
            raise Refusal(f"pinned live-v11 input moved: {relative}: expected {digest}, got {actual}")
    return pins


def ensure_journal_root(root: Path) -> Path:
    cursor = root
    for part in JOURNAL_ROOT_REL.parts:
        cursor = cursor / part
        if cursor.exists() or cursor.is_symlink():
            refuse_if_linked(cursor, root, require_file=False)
            if not cursor.is_dir():
                raise Refusal(f"journal ancestor is not a directory: {cursor}")
        else:
            cursor.mkdir(mode=0o700)
    return cursor


def pending_journals(root: Path) -> list[Path]:
    journal_root = ensure_journal_root(root)
    pending: list[Path] = []
    for candidate in sorted(journal_root.iterdir()):
        refuse_if_linked(candidate, root, require_file=False)
        if not candidate.is_dir():
            raise Refusal(f"unexpected object in journal root: {candidate}")
        state_path = candidate / "state"
        refuse_if_linked(state_path, root)
        if state_path.read_text(encoding="utf-8") == "pending\n":
            pending.append(candidate)
    return pending


def canonical_json(data: object) -> bytes:
    return (json.dumps(data, sort_keys=True, separators=(",", ":")) + "\n").encode("utf-8")


def create_journal(root: Path, backup: dict[str, tuple[bytes, int]],
                   postimages: dict[str, bytes], *, model: bool) -> tuple[str, Path]:
    journal_root = ensure_journal_root(root)
    if pending_journals(root):
        raise Refusal("an unfinalized v12 promotion journal already exists")
    entries = []
    nonce = secrets.token_hex(16)
    for index, relative in enumerate(sorted(backup)):
        before, mode = backup[relative]
        entries.append({
            "path": relative,
            "backup": f"files/{index:03d}.bin",
            "pre_sha256": sha256_bytes(before),
            "post_sha256": sha256_bytes(postimages[relative]),
            "mode": stat.S_IMODE(mode),
        })
    core = {
        "schema": 1,
        "operation": "tarsiege-v12-promotion",
        "nonce": nonce,
        "model": model,
        "pin_manifest_sha256": sha256_file(root / "Tools/session/v12/live-v11-pins.tsv"),
        "overlay_manifest_sha256": sha256_file(root / "Tools/session/v12/overlay-pins.sha256"),
        "entries": entries,
    }
    journal_bytes = canonical_json(core)
    token = sha256_bytes(journal_bytes)
    directory = journal_root / token
    if directory.exists() or directory.is_symlink():
        raise Refusal("journal token collision")
    directory.mkdir(mode=0o700)
    files = directory / "files"
    files.mkdir(mode=0o700)
    for entry in entries:
        data, mode = backup[entry["path"]]
        backup_path = directory / entry["backup"]
        atomic_write(backup_path, data, mode)
    atomic_write(directory / "journal.json", journal_bytes, 0o600)
    atomic_write(directory / "state", b"pending\n", 0o600)
    return token, directory


def load_journal(root: Path, token: str) -> tuple[dict[str, object], Path, str]:
    if len(token) != 64 or any(c not in "0123456789abcdef" for c in token):
        raise Refusal("rollback/finalize token must be exactly 64 lowercase hex characters")
    directory = root / JOURNAL_ROOT_REL / token
    refuse_if_linked(directory, root, require_file=False)
    if not directory.is_dir():
        raise Refusal("rollback/finalize journal is missing")
    journal_path = directory / "journal.json"
    state_path = directory / "state"
    refuse_if_linked(journal_path, root)
    refuse_if_linked(state_path, root)
    journal_bytes = journal_path.read_bytes()
    if sha256_bytes(journal_bytes) != token:
        raise Refusal("journal digest does not match its activation token")
    data = json.loads(journal_bytes)
    if data.get("schema") != 1 or data.get("operation") != "tarsiege-v12-promotion":
        raise Refusal("journal schema/operation is wrong")
    state = state_path.read_text(encoding="utf-8")
    if state not in {"pending\n", "finalized\n", "rolled-back\n", "rolled-back-internal\n"}:
        raise Refusal("journal state is invalid")
    entries = data.get("entries")
    if not isinstance(entries, list) or not entries:
        raise Refusal("journal has no entries")
    seen: set[str] = set()
    for entry in entries:
        if set(entry) != {"path", "backup", "pre_sha256", "post_sha256", "mode"}:
            raise Refusal("journal entry shape is wrong")
        relative = entry["path"]
        if relative in seen or relative.startswith("/") or ".." in Path(relative).parts:
            raise Refusal("journal contains a duplicate or unsafe target")
        seen.add(relative)
        target = root / relative
        backup_path = directory / entry["backup"]
        refuse_if_linked(target, root)
        refuse_if_linked(backup_path, root)
        if sha256_file(backup_path) != entry["pre_sha256"]:
            raise Refusal(f"journal backup digest moved: {relative}")
        if stat.S_IMODE(backup_path.lstat().st_mode) != entry["mode"]:
            raise Refusal(f"journal backup mode moved: {relative}")
    return data, directory, state


def resolve_journal(root: Path, token: str, *, finalize: bool) -> dict[str, object]:
    data, directory, state = load_journal(root, token)
    if state != "pending\n":
        raise Refusal(f"journal is already terminal: {state.strip()}")
    entries = data["entries"]
    assert isinstance(entries, list)
    if root.resolve() == REPO.resolve() and data.get("model") is not False:
        raise Refusal("production command refuses a model rollback journal")
    if finalize:
        if sha256_file(root / "Tools/session/v12/live-v11-pins.tsv") != data["pin_manifest_sha256"]:
            raise Refusal("pin manifest drifted after apply; finalize refused")
        if sha256_file(root / "Tools/session/v12/overlay-pins.sha256") != data["overlay_manifest_sha256"]:
            raise Refusal("overlay manifest drifted after apply; finalize refused")
    for entry in entries:
        target = root / entry["path"]
        current = sha256_file(target)
        allowed = {entry["post_sha256"]} if finalize else {
            entry["pre_sha256"], entry["post_sha256"]}
        if current not in allowed:
            raise Refusal(f"journal target drifted after apply: {entry['path']}: {current}")
        current_mode = stat.S_IMODE(target.lstat().st_mode)
        if current_mode != entry["mode"]:
            raise Refusal(f"journal target mode drifted after apply: {entry['path']}")
    if finalize:
        atomic_write(directory / "state", b"finalized\n", 0o600)
        return {"verdict": "finalized-v12", "token": token}
    for entry in entries:
        target = root / entry["path"]
        if sha256_file(target) == entry["pre_sha256"]:
            continue
        backup_path = directory / entry["backup"]
        atomic_write(target, backup_path.read_bytes(), entry["mode"])
    for entry in entries:
        target = root / entry["path"]
        if sha256_file(target) != entry["pre_sha256"]:
            raise Refusal(f"rollback postcondition failed: {entry['path']}")
    atomic_write(directory / "state", b"rolled-back\n", 0o600)
    return {"verdict": "rolled-back-v12", "token": token}


def run(root: Path, argv: list[str]) -> subprocess.CompletedProcess[str]:
    return subprocess.run(argv, cwd=root, check=False, stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE, text=True)


def schema_command(root: Path, *args: str) -> subprocess.CompletedProcess[str]:
    return run(root, ["python3", str(root / "Tools/wire/schema.py"), "--root", str(root), *args])


def a2_surface(root: Path, *, model: bool) -> bytes:
    if model:
        return (root / "Model/a2-surface.txt").read_bytes()
    result = run(root, [str(root / "Tools/check-simulation-boundary.sh"), "--print-surface"])
    if result.returncode != 0:
        raise Refusal(f"A2 surface printer refused: {result.stderr.strip()}")
    return result.stdout.encode("utf-8")


def last_data_row(path: Path) -> list[str]:
    rows = [row for row in path.read_text(encoding="utf-8").splitlines()
            if row and not row.startswith("#") and not row.startswith("protocol_version\t")]
    if not rows:
        raise Refusal(f"{path}: no data rows")
    return rows[-1].split("\t")


def replace_once(data: bytes, old: str, new: str, label: str) -> bytes:
    before = old.encode("utf-8")
    count = data.count(before)
    if count != 1:
        raise Refusal(f"{label}: expected one replacement source, found {count}: {old[:100]!r}")
    return data.replace(before, new.encode("utf-8"), 1)


def append_overlay(data: bytes, addition: bytes, label: str) -> bytes:
    if not addition or not addition.endswith(b"\n"):
        raise Refusal(f"{label}: overlay must be nonempty and newline terminated")
    if data and not data.endswith(b"\n"):
        raise Refusal(f"{label}: target is not newline terminated")
    rows = data.splitlines()
    for row in addition.splitlines():
        if row in rows:
            raise Refusal(f"{label}: overlay row already exists")
    return data + addition


def build_postimages(root: Path, pins: dict[str, tuple[str, str]], *, model: bool) -> dict[str, bytes]:
    images = {relative: (root / relative).read_bytes()
              for relative, (_, role) in pins.items() if role == "mutate"}
    def repl(relative: str, old: str, new: str) -> None:
        images[relative] = replace_once(images[relative], old, new, relative)
    for target, overlay in load_source_overlays(root).items():
        images[target] = (root / overlay).read_bytes()
    repl("Assets/Scripts/Simulation/SimulationPrimitives.cs",
         "        public const ushort Version = 11;",
         "        public const ushort Version = 12;")
    repl("Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs",
         "Assert.That(TarsiegeProtocol.Version, Is.EqualTo(11));",
         "Assert.That(TarsiegeProtocol.Version, Is.EqualTo(12));")
    for item in load_replacements(root):
        repl(item["path"], item["old"], item["new"])

    schema = "Tools/wire/schema.py"
    repl(schema,
         'BYTE_LAYOUT_KINDS = {"rpc", "netvar", "state_codec", "frame_header", "record_header"}',
         'BYTE_LAYOUT_KINDS = {\n    "rpc", "netvar", "state_codec", "connection_payload", "frame_header",\n    "record_header"\n}')
    repl(schema,
         '    if ";" in text:\n        return [float(part) for part in text.split(";")]\n'
         '    if "." in text or "e" in text or "E" in text:\n        return float(text)\n'
         '    return int(text, 0)',
         '    if ";" in text:\n        return [parse_value(part) for part in text.split(";")]\n'
         '    if _is_int(text):\n        return int(text, 0)\n'
         '    if "." in text or "e" in text or "E" in text:\n        return float(text)\n'
         '    raise CannotRun("E1-007", f"vector scalar {text!r} is neither integer nor float")')
    repl(schema,
         '            value = list(raw) if codec == "f32x3" else raw[0]',
         '            value = list(raw) if codec in ("f32x3", "u64x4") else raw[0]')
    repl("Tools/wire/schema/types.tsv",
         "four ulongs, the §C8 SimulationContentHash. Not sized by codec-sizes.tsv because no wire message carries it — E1-010 only requires that of wire-message parameter types.",
         "four ulongs, the §C8 SimulationContentHash. Carried by the v12 ConnectionApprovalPayload and referenced by SimulationConfig.")
    repl("Tools/wire/schema/quantization.tsv",
         "Four raw_u64. The ContentHash256 layout; declared for completeness — nothing serializes it, see messages.tsv SimulationConfig.",
         "Four raw_u64. The ContentHash256 layout serialized by v12 ConnectionApprovalPayload and referenced by SimulationConfig.")

    overlay_targets = {
        "Tools/wire/schema/messages.tsv": "messages.append.tsv",
        "Tools/wire/schema/fields.tsv": "fields.append.tsv",
        "Tools/wire/schema/vectors.tsv": "vectors.append.tsv",
        "Tools/boundary/a2/golden/protocol-vectors.tsv": "golden.append.tsv",
        "Tools/boundary/a2/protocol-history.tsv": "protocol-history.append.tsv",
        "Tools/wire/schema/registry-history.tsv": "registry-history.append.tsv",
    }
    for relative, overlay in overlay_targets.items():
        images[relative] = append_overlay(
            images[relative], (root / "Tools/session/v12" / overlay).read_bytes(), relative)
    repl("Tools/boundary/a2/reason-codes.tsv",
         (root / "Tools/session/v12/reason.before.tsv").read_text(encoding="utf-8").rstrip("\n"),
         (root / "Tools/session/v12/reason.after.tsv").read_text(encoding="utf-8").rstrip("\n"))
    if model:
        surface = (root / "Model/a2-surface.txt").read_bytes()
        images["Model/a2-surface.txt"] = replace_once(
            surface, "const SimulationProtocol.Version=11",
            "const SimulationProtocol.Version=12", "Model/a2-surface.txt")
    return images


def preflight(root: Path, *, model: bool, production: bool) -> tuple[dict[str, str], dict[str, tuple[str, str]], str]:
    if model:
        marker = root / MODEL_MARKER
        refuse_if_linked(marker, root)
        if marker.read_text(encoding="utf-8") != "version=11\nsource=transaction-test\n":
            raise Refusal("test model marker is absent, wrong, or already applied")
    verify_overlay_bundle(root, production=production)
    pin_manifest = root / "Tools/session/v12/live-v11-pins.tsv"
    refuse_if_linked(pin_manifest, root)
    if production and sha256_file(pin_manifest) != EXPECTED_LIVE_PIN_MANIFEST_SHA256:
        raise Refusal("live-v11 pin manifest moved")
    version_path = root / "Assets/Scripts/Simulation/SimulationPrimitives.cs"
    history_path = root / "Tools/boundary/a2/protocol-history.tsv"
    refuse_if_linked(version_path, root)
    refuse_if_linked(history_path, root)
    version = version_path.read_text(encoding="utf-8")
    history = history_path.read_text(encoding="utf-8")
    if "public const ushort Version = 12;" in version or any(
            line.startswith("12\t") for line in history.splitlines()):
        raise Refusal("v12 is already applied or partially present")
    pins = verify_live_pins(root)
    expected = load_expected(root)
    if version.count("        public const ushort Version = 11;") != 1:
        raise Refusal("source protocol version is not exactly live v11")
    pin_test = (root / "Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs").read_text(encoding="utf-8")
    if pin_test.count("Assert.That(TarsiegeProtocol.Version, Is.EqualTo(11));") != 1:
        raise Refusal("protocol test pin is not exactly live v11")

    surface = a2_surface(root, model=model)
    if len(surface.splitlines()) != int(expected["pre_surface_lines"]):
        raise Refusal("live-v11 A2 surface line count moved")
    if sha256_bytes(surface) != expected["pre_surface_sha256"]:
        raise Refusal("live-v11 A2 surface SHA moved")
    golden = root / "Tools/boundary/a2/golden/protocol-vectors.tsv"
    if sha256_file(golden) != expected["pre_golden_sha256"]:
        raise Refusal("live-v11 golden digest moved")
    e1 = schema_command(root, "--print-fingerprint")
    if e1.returncode != 0 or e1.stdout.strip() != expected["pre_e1_fingerprint"]:
        raise Refusal(f"live-v11 E1 fingerprint moved: {e1.stdout.strip()} {e1.stderr.strip()}")
    if last_data_row(root / "Tools/boundary/a2/protocol-history.tsv")[:3] != [
            "11", expected["pre_a2_fingerprint"], expected["pre_golden_sha256"]]:
        raise Refusal("A2 history tail is not the exact frozen v11 predecessor")
    if last_data_row(root / "Tools/wire/schema/registry-history.tsv")[:2] != [
            "11", expected["pre_e1_fingerprint"]]:
        raise Refusal("E1 history tail is not the exact frozen v11 predecessor")
    reason = (root / "Tools/session/v12/reason.before.tsv").read_text(encoding="utf-8").rstrip("\n")
    if (root / "Tools/boundary/a2/reason-codes.tsv").read_text(encoding="utf-8").splitlines().count(reason) != 1:
        raise Refusal("content_hash_mismatch is not the exact planned v11 row")
    view = schema_command(root, "--emit-view", "protocol-messages")
    if view.returncode != 0:
        raise Refusal(f"live-v11 protocol-message view refused: {view.stderr.strip()}")
    generated = run(root, [
        "python3", str(root / "Tools/content/gen_manifest_ids.py"), "--check"])
    if generated.returncode != 0:
        raise Refusal(
            f"ContentManifestIds generated source is stale: {generated.stdout} {generated.stderr}")
    heavy = (root / "Assets/Resources/Data/Armors/Heavy.asset").read_text(encoding="utf-8")
    if heavy.splitlines().count("  mass: 130") != 1:
        raise Refusal("Heavy armor negative-control predecessor is not exactly mass 130")
    build_postimages(root, pins, model=model)
    return expected, pins, view.stdout


def atomic_write(path: Path, data: bytes, mode: int) -> None:
    fd, temporary = tempfile.mkstemp(prefix=f".{path.name}.v12-", dir=path.parent)
    temporary_path = Path(temporary)
    try:
        with os.fdopen(fd, "wb") as stream:
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())
        os.chmod(temporary_path, stat.S_IMODE(mode))
        os.replace(temporary_path, path)
    finally:
        if temporary_path.exists():
            temporary_path.unlink()


def load_registry(root: Path):
    path = root / "Tools/wire/schema.py"
    name = f"tarsiege_v12_schema_{os.getpid()}_{id(root)}"
    spec = importlib.util.spec_from_file_location(name, path)
    if spec is None or spec.loader is None:
        raise Refusal("could not load promoted schema.py")
    module = importlib.util.module_from_spec(spec)
    sys.modules[name] = module
    spec.loader.exec_module(module)
    return module, module.Registry.load(root)


def postflight(root: Path, expected: dict[str, str], pre_view: str, *, model: bool,
               pre_a2_history: bytes, pre_e1_history: bytes) -> dict[str, object]:
    surface = a2_surface(root, model=model)
    if len(surface.splitlines()) != int(expected["post_surface_lines"]):
        raise Refusal("post-v12 A2 surface line count is wrong")
    if sha256_bytes(surface) != expected["post_surface_sha256"]:
        raise Refusal("post-v12 A2 surface SHA is wrong")
    golden = root / "Tools/boundary/a2/golden/protocol-vectors.tsv"
    if sha256_file(golden) != expected["post_golden_sha256"]:
        raise Refusal("post-v12 golden digest is wrong")
    e1 = schema_command(root, "--print-fingerprint")
    if e1.returncode != 0 or e1.stdout.strip() != expected["post_e1_fingerprint"]:
        raise Refusal(f"post-v12 E1 fingerprint is wrong: {e1.stdout.strip()} {e1.stderr.strip()}")
    view = schema_command(root, "--emit-view", "protocol-messages")
    if view.returncode != 0 or view.stdout != pre_view or "ConnectionApprovalPayload" in view.stdout:
        raise Refusal("NGO connection payload moved/leaked into the Tarsiege message-ID view")
    gate = schema_command(root, "--json")
    if gate.returncode != 0 or json.loads(gate.stdout).get("findings"):
        raise Refusal(f"post-v12 E1 gate is not green: {gate.stdout} {gate.stderr}")
    if not model:
        a2_gate = run(root, [str(root / "Tools/check-simulation-boundary.sh")])
        if a2_gate.returncode != 0:
            raise Refusal(f"post-v12 A2 gate is not green: {a2_gate.stdout} {a2_gate.stderr}")
        schema_tests = run(root, ["python3", str(root / "Tools/wire/test_schema.py")])
        if schema_tests.returncode != 0:
            raise Refusal(
                f"post-v12 E1 unit tests are not green: {schema_tests.stdout} {schema_tests.stderr}")

    module, registry = load_registry(root)
    message, values = registry.vectors()["approval-version-content-sentinel"]
    encoded = registry.encode(message, values)
    decoded = registry.decode(message, encoded)
    del module
    if encoded.hex() != expected["sentinel_hex"] or len(encoded) != 34:
        raise Refusal("approval sentinel is not the exact reviewed 34 bytes")
    if decoded != {"ProtocolVersion": 0x1234, "ContentHash": [
            0x0807060504030201, 0x100F0E0D0C0B0A09,
            0x1817161514131211, 0x201F1E1D1C1B1A19]}:
        raise Refusal(f"approval sentinel decode is wrong: {decoded}")
    if last_data_row(root / "Tools/boundary/a2/protocol-history.tsv")[:3] != [
            "12", expected["post_a2_fingerprint"], expected["post_golden_sha256"]]:
        raise Refusal("post-v12 A2 history tail is wrong")
    if last_data_row(root / "Tools/wire/schema/registry-history.tsv")[:2] != [
            "12", expected["post_e1_fingerprint"]]:
        raise Refusal("post-v12 E1 history tail is wrong")
    a2_now = (root / "Tools/boundary/a2/protocol-history.tsv").read_bytes()
    e1_now = (root / "Tools/wire/schema/registry-history.tsv").read_bytes()
    if not a2_now.startswith(pre_a2_history) or not e1_now.startswith(pre_e1_history):
        raise Refusal("v11 history bytes were rewritten instead of preserved")
    if a2_now.count(b"\n12\t") != 1 or e1_now.count(b"\n12\t") != 1:
        raise Refusal("v12 history rows are absent or duplicated")

    gate_source = (root / "Assets/Scripts/Networking/Bootstrap/ConnectionApprovalGate.cs").read_text(encoding="utf-8")
    controller = (root / "Assets/Scripts/Networking/Bootstrap/NetworkSessionController.cs").read_text(encoding="utf-8")
    if "public const int PayloadBytes = HashOffset + 32;" not in gate_source:
        raise Refusal("approval gate did not make 34 bytes the live payload")
    if "BuildLocalPayload(manifest.Hash)" not in controller:
        raise Refusal("controller did not bind outgoing payload to its frozen hash")
    if "request.Payload, _sessionContentManifest.Hash" not in controller:
        raise Refusal("controller did not bind approval to its frozen hash")
    if "ConnectionApprovalGate.BuildLocalPayload();" in controller or "ConnectionApprovalGate.Decide(request.Payload);" in controller:
        raise Refusal("controller retains a version-only production call")
    return {
        "verdict": "promoted-v12" if not model else "modeled-v12",
        "a2_fingerprint": expected["post_a2_fingerprint"],
        "e1_fingerprint": expected["post_e1_fingerprint"],
        "golden_sha256": expected["post_golden_sha256"],
        "surface_sha256": expected["post_surface_sha256"],
        "surface_lines": int(expected["post_surface_lines"]),
        "sentinel_hex": encoded.hex(),
    }


def transact(root: Path, *, apply: bool, model: bool = False,
             simulate_failure: bool = False) -> dict[str, object]:
    expected, pins, pre_view = preflight(root, model=model, production=not model)
    if not apply:
        return {
            "verdict": "ready",
            "version": 11,
            "a2_fingerprint": expected["pre_a2_fingerprint"],
            "e1_fingerprint": expected["pre_e1_fingerprint"],
            "golden_sha256": expected["pre_golden_sha256"],
            "pinned_inputs": len(pins),
        }
    postimages = build_postimages(root, pins, model=model)
    pre_a2_history = (root / "Tools/boundary/a2/protocol-history.tsv").read_bytes()
    pre_e1_history = (root / "Tools/wire/schema/registry-history.tsv").read_bytes()
    paths = {relative: root / relative for relative in postimages}
    backup = {relative: (path.read_bytes(), path.lstat().st_mode)
              for relative, path in paths.items()}
    token, journal_directory = create_journal(
        root, backup, postimages, model=model)
    previous_handlers: dict[int, object] = {}

    def interrupted(signum: int, _frame: object) -> None:
        raise Refusal(f"interrupted by signal {signum}")

    try:
        for signum in (signal.SIGINT, signal.SIGTERM, signal.SIGHUP):
            previous_handlers[signum] = signal.signal(signum, interrupted)
        for relative in sorted(postimages):
            atomic_write(paths[relative], postimages[relative], backup[relative][1])
        if simulate_failure:
            raise Refusal("simulated postcondition failure")
        verdict = postflight(root, expected, pre_view, model=model,
                             pre_a2_history=pre_a2_history,
                             pre_e1_history=pre_e1_history)
        verdict["verdict"] = "pending-external-validation"
        verdict["token"] = token
        verdict["journal"] = str(journal_directory.relative_to(root))
        return verdict
    except BaseException:
        for relative in sorted(backup):
            data, mode = backup[relative]
            atomic_write(paths[relative], data, mode)
        atomic_write(journal_directory / "state", b"rolled-back-internal\n", 0o600)
        raise
    finally:
        for signum, handler in previous_handlers.items():
            signal.signal(signum, handler)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--check", action="store_true", help="verify exact live-v11 readiness; write nothing")
    mode.add_argument("--apply", action="store_true", help="perform the guarded v12 promotion")
    mode.add_argument("--rollback", metavar="TOKEN", help="restore exact v11 bytes for a pending token")
    mode.add_argument("--finalize", metavar="TOKEN", help="seal a pending token after external validation")
    args = parser.parse_args()
    lock_fd: int | None = None
    try:
        ensure_production_root()
        if args.apply or args.rollback or args.finalize:
            refuse_if_linked(LOCK.parent, REPO, require_file=False)
            try:
                lock_fd = os.open(LOCK, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
            except FileExistsError as exc:
                raise Refusal("another v12 promotion lock exists") from exc
            os.write(lock_fd, f"pid={os.getpid()}\n".encode("ascii"))
            os.fsync(lock_fd)
        if args.rollback:
            verdict = resolve_journal(REPO, args.rollback, finalize=False)
        elif args.finalize:
            verdict = resolve_journal(REPO, args.finalize, finalize=True)
        else:
            verdict = transact(REPO, apply=args.apply)
        print(json.dumps(verdict, sort_keys=True))
        return 0
    except Exception as exc:
        print(json.dumps({"verdict": "refused", "message": str(exc)}, sort_keys=True), file=sys.stderr)
        return 2
    finally:
        if lock_fd is not None:
            os.close(lock_fd)
            try:
                LOCK.unlink()
            except FileNotFoundError:
                pass


if __name__ == "__main__":
    raise SystemExit(main())
