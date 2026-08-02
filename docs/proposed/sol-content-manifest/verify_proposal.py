#!/usr/bin/env python3
"""Fast structural checks for this proposal; Unity tests remain required for payload truth."""
from __future__ import annotations

import csv
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parents[3]
HERE = pathlib.Path(__file__).resolve().parent


def rows(path: pathlib.Path, header: list[str]) -> list[dict[str, str]]:
    lines = [line for line in path.read_text(encoding="utf-8").splitlines()
             if line.strip() and not line.startswith("#")]
    reader = csv.DictReader(lines, delimiter="\t")
    assert reader.fieldnames == header, (path, reader.fieldnames)
    return list(reader)


def main() -> int:
    inventory = rows(ROOT / "Tools/boundary/a2/content-manifest.tsv",
                     ["stable_id", "kind", "schema_version", "source_path"])
    network = rows(ROOT / "Tools/boundary/a2/network-prefabs.tsv",
                   ["prefab_path", "stable_id", "authority", "simulation", "replication",
                    "persistence", "visibility", "lifecycle", "relevance", "note"])
    fields = rows(HERE / "canonical-fields.tsv.proposed",
                  ["owner_type", "property_path", "class", "encoding", "note"])
    settings = rows(HERE / "project-settings-fields.tsv.proposed",
                    ["source_path", "property_path", "class", "encoding", "note"])
    refs = rows(HERE / "stable-references.tsv.proposed",
                ["stable_id", "class", "key", "source_path"])
    blockers = rows(HERE / "blockers.tsv",
                    ["id", "severity", "surface", "reason", "closure"])

    assert len(inventory) == 46
    assert len(network) == 1
    assert sum(r["kind"] == "Unclassified" for r in inventory) == 7
    ids = [int(r["stable_id"]) for r in inventory + network + refs]
    assert all(i > 0 for i in ids) and len(ids) == len(set(ids))
    for row in inventory:
        assert (ROOT / row["source_path"]).exists(), row
    for row in network:
        assert (ROOT / row["prefab_path"]).exists(), row
    for row in refs:
        if row["source_path"] != "-":
            assert (ROOT / row["source_path"]).exists(), row

    assert all(r["class"] in {"sim", "presentation", "inert"} for r in fields + settings)
    assert len({(r["owner_type"], r["property_path"]) for r in fields}) == len(fields)
    assert len({(r["source_path"], r["property_path"]) for r in settings}) == len(settings)
    assert {r["id"] for r in blockers} == {f"CM-{i:03d}" for i in range(1, 9)}

    forge = (HERE / "Editor/ContentManifestForge.cs.proposed").read_text(encoding="utf-8")
    assert "File.ReadAllBytes" not in forge
    assert "ComputeHash(File" not in forge
    assert "LoadMainAssetAtPath" in forge and "SerializedObject" in (
        HERE / "Editor/CanonicalSchemaRegistry.cs.proposed").read_text(encoding="utf-8")
    writer = (HERE / "Runtime/CanonicalContentWriter.cs.proposed").read_text(encoding="utf-8")
    assert "float.IsNaN" in writer and "float.IsInfinity" in writer
    generated = (HERE / "Runtime/GeneratedSimulationContentData.cs.proposed").read_text()
    assert "IsComplete = false" in generated
    print(f"PASS: 46 inventory + 1 network rows; {len(fields)} field classifications; "
          f"{len(settings)} settings classifications; {len(refs)} stable references; "
          "8 explicit blockers; no raw-file hashing API")
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except (AssertionError, OSError, ValueError) as exc:
        print(f"FAIL: {exc}", file=sys.stderr)
        raise SystemExit(1)
