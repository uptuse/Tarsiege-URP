#!/usr/bin/env python3
"""Build a read-only-source, temporary v11 transaction model.

This does not invoke the live v11 operator script and never writes to the repository.
It accepts either the exact staged-v10 predecessor or the exact frozen-v11 state and
normalizes the copied files to the one reviewed v11 predecessor used by the proposal.
"""

from __future__ import annotations

import argparse
import hashlib
import shutil
import subprocess
from pathlib import Path


HERE = Path(__file__).resolve().parent
PROPOSAL = HERE.parent
REPO = PROPOSAL.parents[2]

PRE_SURFACE_SHA = "ecd1edf1bf541ac5a3a94e678a3e16a1dcc453661215b56008664bb4fececb8c"
PRE_GOLDEN_SHA = "1d5a3098a6a8424db28e2cca888e59442c4c25b7ce37f83f8bbcb8435c56b8d7"
PRE_E1_FP = "c1476b95fa28e0c2"
V10_GOLDEN_SHA = "44dc8771a34bac67f18d1a7beeb5e4663227a120d122500e781d7350535671e7"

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


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def sha256_file(path: Path) -> str:
    return sha256_bytes(path.read_bytes())


def replace_once(text: str, old: str, new: str, label: str) -> str:
    count = text.count(old)
    if count != 1:
        raise RuntimeError(f"{label}: expected one occurrence, found {count}: {old!r}")
    return text.replace(old, new)


def copy(relative: str, root: Path) -> Path:
    source = REPO / relative
    target = root / relative
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(source, target)
    return target


def model_surface(root: Path) -> None:
    result = subprocess.run(
        [str(REPO / "Tools/check-simulation-boundary.sh"), "--print-surface"],
        cwd=REPO,
        check=True,
        stdout=subprocess.PIPE,
        text=True,
    )
    lines = result.stdout.splitlines()
    if sha256_bytes(result.stdout.encode()) == PRE_SURFACE_SHA:
        modeled = result.stdout
    else:
        output: list[str] = []
        for line in lines:
            if line == "const SimulationProtocol.Version=10":
                line = "const SimulationProtocol.Version=11"
            if line.startswith("msg id=- max=- rpc|NetworkPlayerOwnership.BaselineControlRpc"):
                line = line.replace("msg id=- max=-", "msg id=8 max=96", 1)
            if line.startswith("msg id=- max=- rpc|NetworkPlayerOwnership.BaselineFullRpc"):
                line = line.replace("msg id=- max=-", "msg id=6 max=768", 1)
            if line.startswith("msg id=- max=- rpc|NetworkPlayerOwnership.StateDeltaRpc"):
                line = line.replace("msg id=- max=-", "msg id=7 max=768", 1)
            if line.startswith("msg id=4 max=64 "):
                continue
            output.append(line)
        modeled = "\n".join(output) + "\n"

    if len(modeled.splitlines()) != 451 or sha256_bytes(modeled.encode()) != PRE_SURFACE_SHA:
        raise RuntimeError("live surface cannot be normalized to the reviewed v11 surface")
    target = root / "Model/a2-surface.txt"
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_text(modeled, encoding="utf-8")


def model_version_files(root: Path) -> None:
    source = copy("Assets/Scripts/Simulation/SimulationPrimitives.cs", root)
    text = source.read_text(encoding="utf-8")
    if "        public const ushort Version = 10;" in text:
        text = replace_once(
            text,
            "        public const ushort Version = 10;",
            "        public const ushort Version = 11;",
            str(source),
        )
    if text.count("        public const ushort Version = 11;") != 1:
        raise RuntimeError("SimulationProtocol.Version is not the modeled v11 value")
    source.write_text(text, encoding="utf-8")

    pin = copy("Assets/Tests/EditMode/Networking/TarsiegeProtocolTests.cs", root)
    text = pin.read_text(encoding="utf-8")
    if "Assert.That(TarsiegeProtocol.Version, Is.EqualTo(10));" in text:
        text = replace_once(
            text,
            "Assert.That(TarsiegeProtocol.Version, Is.EqualTo(10));",
            "Assert.That(TarsiegeProtocol.Version, Is.EqualTo(11));",
            str(pin),
        )
    if text.count("Assert.That(TarsiegeProtocol.Version, Is.EqualTo(11));") != 1:
        raise RuntimeError("TarsiegeProtocol test is not the modeled v11 pin")
    pin.write_text(text, encoding="utf-8")


def model_a2_tables(root: Path) -> None:
    for relative in (
        "Tools/boundary/a2/config.tsv",
        "Tools/boundary/a2/codec-sizes.tsv",
        "Tools/boundary/a2/protocol-messages.tsv",
        "Tools/boundary/a2/protocol-history.tsv",
        "Tools/boundary/a2/reason-codes.tsv",
        "Tools/boundary/a2/golden/protocol-vectors.tsv",
    ):
        copy(relative, root)

    messages = root / "Tools/boundary/a2/protocol-messages.tsv"
    rows = messages.read_text(encoding="utf-8").splitlines()
    if any(row.startswith("4\t") for row in rows):
        rows = [row for row in rows if not row.startswith("4\t")]
        rows.extend(
            [
                "6\tNetworkPlayerOwnership.BaselineFullRpc\t768\tReliable\tab9038d44b174151\tD-6 reliable full baseline, fixed 667-byte body; first relevance, config change and bounded recovery only.",
                "7\tNetworkPlayerOwnership.StateDeltaRpc\t768\tUnreliable\t7c313b753b9e1396\tD-6 replaceable sparse state delta, 37-byte header plus at most 615 component bytes.",
                "8\tNetworkPlayerOwnership.BaselineControlRpc\t96\tReliable\t76686b9faaecf78a\tD-6 bounded full-recovery request or applied acknowledgement, fixed 19-byte body.",
            ]
        )
        messages.write_text("\n".join(rows) + "\n", encoding="utf-8")
    if not all(sum(row.startswith(f"{message_id}\t") for row in rows) == 1 for message_id in ("6", "7", "8")):
        raise RuntimeError("modeled protocol message table is not v11")

    golden = root / "Tools/boundary/a2/golden/protocol-vectors.tsv"
    digest = sha256_file(golden)
    if digest == V10_GOLDEN_SHA:
        rows = [
            row for row in golden.read_text(encoding="utf-8").splitlines()
            if not row.startswith("NetworkPlayerOwnership._replicatedHealth\t")
        ]
        candidates = [
            row for row in (REPO / "Artifacts/protocol-goldens/state-vectors.tsv")
            .read_text(encoding="utf-8").splitlines()
            if row.startswith("baseline-")
        ]
        if len(candidates) != 6:
            raise RuntimeError("D6 candidate does not contain exactly six baseline rows")
        rows.extend(candidates)
        rows.extend(
            [
                "NetworkPlayerOwnership.BaselineFullRpc\tProtocolMessageSchema\tab9038d44b174151\trpc|NetworkPlayerOwnership.BaselineFullRpc|sendto=SpecifiedInParams|delivery=Reliable|params=BaselineFullMessage;RpcParams",
                "NetworkPlayerOwnership.StateDeltaRpc\tProtocolMessageSchema\t7c313b753b9e1396\trpc|NetworkPlayerOwnership.StateDeltaRpc|sendto=SpecifiedInParams|delivery=Unreliable|params=StateDeltaMessage;RpcParams",
                "NetworkPlayerOwnership.BaselineControlRpc\tProtocolMessageSchema\t76686b9faaecf78a\trpc|NetworkPlayerOwnership.BaselineControlRpc|sendto=Server|delivery=Reliable|params=BaselineControlMessage;RpcParams",
            ]
        )
        golden.write_text("\n".join(rows) + "\n", encoding="utf-8")
    if sha256_file(golden) != PRE_GOLDEN_SHA:
        raise RuntimeError("golden file cannot be normalized to the reviewed v11 digest")

    history = root / "Tools/boundary/a2/protocol-history.tsv"
    rows = history.read_text(encoding="utf-8").splitlines()
    modeled_row = (
        "11\tecd1edf1bf541ac5\t1d5a3098a6a8424db28e2cca888e59442c4c25b7ce37f83f8bbcb8435c56b8d7\t"
        "MODELED v11 predecessor for the isolated D9 v12 proposal test; the live operator row is not rewritten."
    )
    rows = [row for row in rows if not row.startswith("11\t")]
    rows.append(modeled_row)
    history.write_text("\n".join(rows) + "\n", encoding="utf-8")
    row11 = [row for row in history.read_text(encoding="utf-8").splitlines() if row.startswith("11\t")]
    if len(row11) != 1 or row11[0].split("\t")[:3] != ["11", "ecd1edf1bf541ac5", PRE_GOLDEN_SHA]:
        raise RuntimeError("modeled A2 history tail is not the reviewed v11 triple")


def model_e1(root: Path) -> None:
    copy("Tools/wire/schema.py", root)
    source_dir = REPO / "Tools/wire/schema"
    target_dir = root / "Tools/wire/schema"
    target_dir.mkdir(parents=True, exist_ok=True)
    for source in source_dir.iterdir():
        if source.is_file():
            shutil.copy2(source, target_dir / source.name)

    result = subprocess.run(
        ["python3", str(root / "Tools/wire/schema.py"), "--root", str(root), "--print-fingerprint"],
        check=True,
        stdout=subprocess.PIPE,
        text=True,
    )
    if result.stdout.strip() != PRE_E1_FP:
        raise RuntimeError(f"E1 predecessor moved: {result.stdout.strip()}")
    history = root / "Tools/wire/schema/registry-history.tsv"
    row11 = [row for row in history.read_text(encoding="utf-8").splitlines() if row.startswith("11\t")]
    if len(row11) != 1 or row11[0].split("\t")[:2] != ["11", PRE_E1_FP]:
        raise RuntimeError("E1 history does not contain the exact v11 predecessor")


def write_pins(root: Path) -> None:
    pins = root / "Model/v11-pins.sha256"
    lines = []
    for relative in TRANSACTION_INPUTS:
        path = root / relative
        if not path.is_file():
            raise RuntimeError(f"transaction input is missing: {relative}")
        lines.append(f"{sha256_file(path)}\t{relative}")
    pins.write_text("\n".join(lines) + "\n", encoding="utf-8")
    expected = (PROPOSAL / "overlays/model-v11-pins.sha256").read_text(encoding="utf-8")
    if pins.read_text(encoding="utf-8") != expected:
        raise RuntimeError(
            "modeled v11 input pins moved; this proposal must be reviewed and re-derived"
        )


def build(root: Path) -> None:
    if root.resolve() == REPO.resolve():
        raise RuntimeError("the model root may not be the live repository")
    if root.exists() and any(root.iterdir()):
        raise RuntimeError("model root must be absent or empty")
    root.mkdir(parents=True, exist_ok=True)
    model_surface(root)
    model_version_files(root)
    model_a2_tables(root)
    model_e1(root)
    marker = root / ".d9-v12-transaction-model"
    marker.write_text("version=11\nsource=isolated-proposal\n", encoding="utf-8")
    write_pins(root)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", required=True, type=Path)
    args = parser.parse_args()
    build(args.root)
    print(f"modeled-v11\t{args.root.resolve()}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
