#!/usr/bin/env python3
"""Validate the proposed post-freeze assembly DAG and companion compile closure."""

from __future__ import annotations

import argparse
import csv
from pathlib import Path
import sys


DAG_COLUMNS = ("assembly", "define_constraints", "references", "rationale")
CLOSURE_COLUMNS = (
    "trigger_root", "compile_blocker_path", "symbol", "resolution_kind",
    "required_destination_or_contract", "reason",
)
CLIENT_ASSEMBLIES = {
    "Tarsiege.Presentation", "Tarsiege.Presentation.Networking",
}
CORE_ASSEMBLIES = {
    "Tarsiege.Simulation", "Tarsiege.Simulation.Unity", "Tarsiege.Runtime",
    "Tarsiege.Networking",
}
VALID_RESOLUTIONS = {
    "additional-move", "core-contract", "covered-by-root-manifest",
}


class DagError(Exception):
    pass


def read_tsv(path: Path, columns: tuple[str, ...]) -> list[dict[str, str]]:
    if not path.is_file():
        raise DagError(f"missing TSV: {path}")
    with path.open(encoding="utf-8", newline="") as stream:
        reader = csv.DictReader(stream, delimiter="\t")
        if tuple(reader.fieldnames or ()) != columns:
            raise DagError(f"schema mismatch: {path}")
        rows = list(reader)
    if not rows or any(not all(row.get(column, "") for column in columns) for row in rows):
        raise DagError(f"empty TSV or blank cell: {path}")
    return rows


def split_references(value: str) -> set[str]:
    return set() if value == "-" else {item for item in value.split(";") if item}


def validate_dag(rows: list[dict[str, str]]) -> list[str]:
    names = [row["assembly"] for row in rows]
    if len(names) != len(set(names)):
        raise DagError("duplicate assembly row")
    internal = set(names)
    graph = {
        row["assembly"]: split_references(row["references"]) & internal
        for row in rows
    }
    for row in rows:
        name = row["assembly"]
        refs = split_references(row["references"])
        if name in refs:
            raise DagError(f"self-reference: {name}")
        if name in CLIENT_ASSEMBLIES and row["define_constraints"] != "!UNITY_SERVER":
            raise DagError(f"client assembly is not server-excluded: {name}")
        if name in CORE_ASSEMBLIES and refs & CLIENT_ASSEMBLIES:
            raise DagError(f"core assembly references client assembly: {name}")

    remaining = {name: set(deps) for name, deps in graph.items()}
    order: list[str] = []
    while remaining:
        ready = sorted(name for name, deps in remaining.items() if not deps)
        if not ready:
            cycle = ", ".join(sorted(remaining))
            raise DagError(f"internal assembly cycle: {cycle}")
        order.extend(ready)
        for name in ready:
            del remaining[name]
        for deps in remaining.values():
            deps.difference_update(ready)
    return order


def validate_closure(root: Path, rows: list[dict[str, str]]) -> None:
    keys = [(row["trigger_root"], row["compile_blocker_path"], row["symbol"])
            for row in rows]
    if len(keys) != len(set(keys)):
        raise DagError("duplicate companion-closure row")
    if not any(row["resolution_kind"] == "additional-move" for row in rows):
        raise DagError("closure omits additional presentation moves")
    if not any(row["resolution_kind"] == "core-contract" for row in rows):
        raise DagError("closure omits core contract retargets")
    for row in rows:
        if row["resolution_kind"] not in VALID_RESOLUTIONS:
            raise DagError(f"invalid closure resolution: {row['resolution_kind']}")
        for column in ("trigger_root", "compile_blocker_path"):
            if not (root / row[column]).is_file():
                raise DagError(f"closure source is missing: {row[column]}")
        destination = row["required_destination_or_contract"]
        if row["resolution_kind"] == "additional-move":
            if not destination.startswith("Assets/Scripts/Presentation/"):
                raise DagError(f"additional move is not Presentation-owned: {destination}")
        elif not destination.startswith(("Assets/Scripts/Runtime/", "Assets/Scripts/Networking/")):
            raise DagError(f"contract is not core-owned: {destination}")


def main(argv: list[str] | None = None) -> int:
    default_root = Path(__file__).resolve().parents[2]
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", type=Path, default=default_root)
    parser.add_argument("--dag", type=Path)
    parser.add_argument("--closure", type=Path)
    args = parser.parse_args(argv)
    root = args.root.resolve()
    dag_path = (args.dag or root / "Tools/release/docs/server-payload-assembly-dag.tsv").resolve()
    closure_path = (
        args.closure or root / "Tools/release/docs/server-payload-companion-closure.tsv"
    ).resolve()
    print("§C1 dedicated-server assembly feasibility")
    try:
        dag = read_tsv(dag_path, DAG_COLUMNS)
        closure = read_tsv(closure_path, CLOSURE_COLUMNS)
        order = validate_dag(dag)
        validate_closure(root, closure)
    except (OSError, DagError) as error:
        print(f"  FAIL — {error}", file=sys.stderr)
        return 1
    print(f"  assemblies:       {len(dag)}")
    print(f"  topological:      {' -> '.join(order)}")
    print(f"  companion moves:  {sum(r['resolution_kind'] == 'additional-move' for r in closure)}")
    print(f"  contract edits:   {sum(r['resolution_kind'] == 'core-contract' for r in closure)}")
    print("  PASS — graph is acyclic and core assemblies have no client edge")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
