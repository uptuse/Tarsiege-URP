#!/usr/bin/env python3
"""G10 dedicated-server cost model.

This tool combines two different kinds of input without pretending they are the same:

* native measurements from E9's ``scale-inputs.json``; and
* provider facts supplied by an operator in ``provider-costs.json``.

The result is always a model, never the external ``audit.cost`` release verdict.  That
gate requires a real deployment and autoscaling group; release-gates.tsv deliberately
keeps its verdict source as ``none``.

Exit 0: a complete model was produced.
Exit 1: inputs were readable but cannot support a complete model.
Exit 2: malformed input or invocation.
"""

from __future__ import annotations

import argparse
import json
import math
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Mapping


SCHEMA = 1
SCALE_INPUT_SCHEMA = 1
BYTES_PER_GIB = 1024 ** 3
SECONDS_PER_HOUR = 3600
REQUIRED_SCALE_CELLS = (
    "server_frame_ms_p99",
    "server_egress_bytes_per_s",
)
PROVIDER_FIELDS = frozenset({
    "schema", "provider", "region", "currency", "pricing_as_of",
    "source", "authoritative", "compute_per_instance_hour",
    "egress_per_gib", "certified_players_per_instance",
    "target_average_players_per_instance", "join_churn_headroom_fraction",
})


class CostModelError(ValueError):
    pass


def _object(path: Path) -> dict[str, Any]:
    try:
        value = json.loads(path.read_text(encoding="utf-8"))
    except OSError as exc:
        raise CostModelError(f"cannot read {path}: {exc}") from exc
    except json.JSONDecodeError as exc:
        raise CostModelError(f"invalid JSON in {path}: {exc}") from exc
    if not isinstance(value, dict):
        raise CostModelError(f"{path}: expected a JSON object")
    return value


def _number(record: Mapping[str, Any], key: str, *, minimum: float = 0.0,
            maximum: float | None = None) -> float:
    value = record.get(key)
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise CostModelError(f"{key} must be a number")
    result = float(value)
    if not math.isfinite(result) or result < minimum:
        raise CostModelError(f"{key} must be finite and >= {minimum}")
    if maximum is not None and result > maximum:
        raise CostModelError(f"{key} must be <= {maximum}")
    return result


def _text(record: Mapping[str, Any], key: str) -> str:
    value = record.get(key)
    if not isinstance(value, str) or not value.strip():
        raise CostModelError(f"{key} must be a non-empty string")
    return value.strip()


@dataclass(frozen=True)
class MeasuredScale:
    run: str
    players: int
    server_frame_ms_p99: float
    server_egress_bytes_per_s: float
    frame_source: str
    egress_source: str
    native_evidence: bool


@dataclass(frozen=True)
class ProviderCosts:
    provider: str
    region: str
    currency: str
    pricing_as_of: str
    source: str
    authoritative: bool
    compute_per_instance_hour: float
    egress_per_gib: float
    certified_players_per_instance: int
    target_average_players_per_instance: float
    join_churn_headroom_fraction: float


def load_scale(path: Path) -> MeasuredScale:
    raw = _object(path)
    if raw.get("schema") != SCALE_INPUT_SCHEMA:
        raise CostModelError(
            f"{path}: scale input schema must be {SCALE_INPUT_SCHEMA}")
    allowed = {"schema", "run", "players", "native_evidence", "cells"}
    unknown = sorted(set(raw) - allowed)
    if unknown:
        raise CostModelError(f"{path}: unknown field(s): {', '.join(unknown)}")

    run = _text(raw, "run")
    players_value = raw.get("players")
    if isinstance(players_value, bool) or not isinstance(players_value, int) or players_value < 1:
        raise CostModelError("players must be a positive integer")
    native = raw.get("native_evidence")
    if not isinstance(native, bool):
        raise CostModelError("native_evidence must be boolean")
    cells = raw.get("cells")
    if not isinstance(cells, dict):
        raise CostModelError("cells must be an object")

    values: dict[str, float] = {}
    sources: dict[str, str] = {}
    expected_units = {
        "server_frame_ms_p99": "ms",
        "server_egress_bytes_per_s": "B/s",
    }
    for key in REQUIRED_SCALE_CELLS:
        cell = cells.get(key)
        if not isinstance(cell, dict):
            raise CostModelError(f"missing measured scale cell {key}")
        if cell.get("unit") != expected_units[key]:
            raise CostModelError(
                f"{key} unit must be {expected_units[key]!r}, got {cell.get('unit')!r}")
        values[key] = _number(cell, "value")
        sources[key] = _text(cell, "source")

    return MeasuredScale(
        run=run,
        players=players_value,
        server_frame_ms_p99=values["server_frame_ms_p99"],
        server_egress_bytes_per_s=values["server_egress_bytes_per_s"],
        frame_source=sources["server_frame_ms_p99"],
        egress_source=sources["server_egress_bytes_per_s"],
        native_evidence=native,
    )


def load_provider(path: Path) -> ProviderCosts:
    raw = _object(path)
    if raw.get("schema") != SCHEMA:
        raise CostModelError(f"{path}: provider schema must be {SCHEMA}")
    unknown = sorted(set(raw) - PROVIDER_FIELDS)
    if unknown:
        raise CostModelError(f"{path}: unknown field(s): {', '.join(unknown)}")
    missing = sorted(PROVIDER_FIELDS - set(raw))
    if missing:
        raise CostModelError(f"{path}: missing field(s): {', '.join(missing)}")
    authoritative = raw["authoritative"]
    if not isinstance(authoritative, bool):
        raise CostModelError("authoritative must be boolean")
    capacity_value = raw["certified_players_per_instance"]
    if isinstance(capacity_value, bool) or not isinstance(capacity_value, int) or capacity_value < 1:
        raise CostModelError("certified_players_per_instance must be a positive integer")
    target = _number(raw, "target_average_players_per_instance", minimum=1.0)
    if target > capacity_value:
        raise CostModelError(
            "target_average_players_per_instance exceeds certified capacity")
    return ProviderCosts(
        provider=_text(raw, "provider"),
        region=_text(raw, "region"),
        currency=_text(raw, "currency"),
        pricing_as_of=_text(raw, "pricing_as_of"),
        source=_text(raw, "source"),
        authoritative=authoritative,
        compute_per_instance_hour=_number(raw, "compute_per_instance_hour"),
        egress_per_gib=_number(raw, "egress_per_gib"),
        certified_players_per_instance=capacity_value,
        target_average_players_per_instance=target,
        join_churn_headroom_fraction=_number(
            raw, "join_churn_headroom_fraction", maximum=0.95),
    )


def build(scale: MeasuredScale, provider: ProviderCosts,
          concurrent_players: int) -> dict[str, Any]:
    if isinstance(concurrent_players, bool) or concurrent_players < 1:
        raise CostModelError("concurrent_players must be a positive integer")
    if scale.players > provider.certified_players_per_instance:
        raise CostModelError(
            "measured player count exceeds provider-certified instance capacity")

    # Headroom increases required fleet size; it may never be used to claim that a
    # single instance supports more players than the provider-certified native run.
    effective_target = provider.target_average_players_per_instance * (
        1.0 - provider.join_churn_headroom_fraction)
    if effective_target < 1.0:
        raise CostModelError("join-churn headroom leaves less than one usable player slot")
    instances = math.ceil(concurrent_players / effective_target)

    measured_egress_per_player = scale.server_egress_bytes_per_s / scale.players
    fleet_egress_gib_per_hour = (
        measured_egress_per_player * concurrent_players * SECONDS_PER_HOUR / BYTES_PER_GIB)
    compute_cost = instances * provider.compute_per_instance_hour
    egress_cost = fleet_egress_gib_per_hour * provider.egress_per_gib
    total_cost = compute_cost + egress_cost

    evidence_ready = scale.native_evidence and provider.authoritative
    limitations = []
    if not scale.native_evidence:
        limitations.append("scale input is fixture/model data, not native evidence")
    if not provider.authoritative:
        limitations.append("provider prices or capacity are illustrative, not authoritative")
    limitations.extend([
        "egress is linearly projected from the measured run",
        "instance count uses configured average occupancy and churn headroom",
        "the external audit.cost gate still requires a real autoscaling deployment",
    ])

    return {
        "schema": SCHEMA,
        "kind": "cost-model-not-release-evidence",
        "evidence_ready_inputs": evidence_ready,
        "release_gate_satisfied": False,
        "currency": provider.currency,
        "target": {
            "concurrent_players": concurrent_players,
            "instances": instances,
            "effective_average_players_per_instance": effective_target,
        },
        "measured_inputs": {
            "run": scale.run,
            "players": scale.players,
            "server_frame_ms_p99": scale.server_frame_ms_p99,
            "server_frame_source": scale.frame_source,
            "server_egress_bytes_per_s": scale.server_egress_bytes_per_s,
            "server_egress_source": scale.egress_source,
            "native_evidence": scale.native_evidence,
        },
        "provider_inputs": {
            "provider": provider.provider,
            "region": provider.region,
            "pricing_as_of": provider.pricing_as_of,
            "source": provider.source,
            "authoritative": provider.authoritative,
            "compute_per_instance_hour": provider.compute_per_instance_hour,
            "egress_per_gib": provider.egress_per_gib,
            "certified_players_per_instance": provider.certified_players_per_instance,
            "target_average_players_per_instance": provider.target_average_players_per_instance,
            "join_churn_headroom_fraction": provider.join_churn_headroom_fraction,
        },
        "model": {
            "measured_egress_bytes_per_player_second": measured_egress_per_player,
            "fleet_egress_gib_per_hour": fleet_egress_gib_per_hour,
            "compute_cost_per_hour": compute_cost,
            "egress_cost_per_hour": egress_cost,
            "total_cost_per_hour": total_cost,
            "cost_per_concurrent_player_hour": total_cost / concurrent_players,
        },
        "limitations": limitations,
    }


def _parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("scale_inputs", type=Path)
    parser.add_argument("provider_costs", type=Path)
    parser.add_argument("--concurrent-players", type=int, required=True)
    parser.add_argument("--output", type=Path)
    return parser


def main(argv: list[str] | None = None) -> int:
    args = _parser().parse_args(argv)
    try:
        report = build(
            load_scale(args.scale_inputs),
            load_provider(args.provider_costs),
            args.concurrent_players,
        )
    except CostModelError as exc:
        print(f"cost model unable: {exc}", file=sys.stderr)
        return 2
    rendered = json.dumps(report, indent=2, sort_keys=True) + "\n"
    if args.output is not None:
        try:
            args.output.write_text(rendered, encoding="utf-8")
        except OSError as exc:
            print(f"cost model unable: cannot write {args.output}: {exc}", file=sys.stderr)
            return 2
    else:
        print(rendered, end="")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
