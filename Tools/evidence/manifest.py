#!/usr/bin/env python3
"""Run-manifest schema and validation.

A manifest is the identity of a measurement run: what was built, from which commit,
against which frozen preregistration, on what machine, and how it ended. `Tools/b1-
latency-matrix.sh` writes one today (schema 1) and the archived B1 matrix carries it;
this module reads that shape, validates it, and adds schema 2, which additionally
carries the declared `envelope` block from `envelope.py`.

Two rules keep this honest:

**Schema 1 is readable, not upgradeable.** A schema-1 manifest has no envelope, so
`RunManifest.envelope` raises and `grade()` reports `envelope_declared: False`. The
library never invents an envelope for a run that did not declare one, because the whole
point of the envelope is that it was declared *before* the numbers existed.

**Grading is about quotability, not about overturning a verdict.** `grade()` answers one
question: may this lane quote this run's numbers as envelope-backed evidence? It does
not re-judge a run against its own preregistration. `Artifacts/multiplayer-b1-final-
20260801-r7` failed under a preregistration frozen by SHA-256 and that verdict stands
untouched; it grades as not-quotable *here* purely because it predates this envelope.
"""

from __future__ import annotations

import json
import re
from dataclasses import dataclass
from datetime import datetime, timezone
from pathlib import Path
from typing import Any, Mapping

from envelope import Envelope, EvidenceError, require_sha256, require_text


MANIFEST_SCHEMA_LEGACY = 1
MANIFEST_SCHEMA = 2

#: Every key `Tools/b1-latency-matrix.sh` writes, and therefore the floor for any
#: manifest this lane will read. A manifest missing one of these is malformed, not old.
REQUIRED_FIELDS = (
    "schema", "status", "started_at", "commit", "dirty", "unity",
    "executable_sha256", "prereg_sha256", "hardware", "os", "repetitions",
    "debug", "topology",
)

#: Schema 2 adds these. `reference_hardware` is the structured form of schema 1's
#: single `hardware` string, which named a CPU and a memory size and nothing else.
REQUIRED_FIELDS_V2 = REQUIRED_FIELDS + ("envelope", "reference_hardware", "ended_at")

#: A run that has not ended cannot be quoted. `collecting` is the value the matrix
#: driver writes at the start and overwrites at the end; seeing it means the run died.
TERMINAL_STATUSES = frozenset({"passed", "failed", "invalid"})
ALL_STATUSES = TERMINAL_STATUSES | {"collecting"}

_TIMESTAMP = re.compile(r"\A\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z\Z")


class ManifestError(EvidenceError):
    """A manifest could not be read, or does not say what a manifest must say."""


@dataclass(frozen=True)
class Grade:
    """Whether this lane may quote a run, and everything wrong with it if not."""

    quotable: bool
    envelope_declared: bool
    schema: int
    deficiencies: tuple[str, ...]

    def to_dict(self) -> dict[str, Any]:
        return {"quotable": self.quotable, "envelope_declared": self.envelope_declared,
                "schema": self.schema, "deficiencies": list(self.deficiencies)}


class RunManifest:
    """A validated run manifest. Construction validates; nothing is lazy."""

    def __init__(self, raw: Mapping[str, Any], path: Path | None = None) -> None:
        if not isinstance(raw, Mapping):
            raise ManifestError("manifest must be a JSON object")
        self.raw: dict[str, Any] = dict(raw)
        self.path = path
        try:
            self._parse(raw)
        except ManifestError:
            raise
        except EvidenceError as exc:
            # A field-level failure from the shared validators is still a manifest
            # failure. A caller catching ManifestError must not miss half of them.
            raise ManifestError(str(exc)) from exc

    def _parse(self, raw: Mapping[str, Any]) -> None:
        schema = raw.get("schema")
        if isinstance(schema, bool) or not isinstance(schema, int):
            raise ManifestError("manifest.schema must be an int")
        if schema not in (MANIFEST_SCHEMA_LEGACY, MANIFEST_SCHEMA):
            raise ManifestError(
                f"manifest.schema {schema} is not one of "
                f"{MANIFEST_SCHEMA_LEGACY} or {MANIFEST_SCHEMA}")
        self.schema = schema

        required = REQUIRED_FIELDS if schema == MANIFEST_SCHEMA_LEGACY else REQUIRED_FIELDS_V2
        missing = [name for name in required if name not in raw]
        if missing:
            raise ManifestError(f"manifest is missing: {', '.join(sorted(missing))}")

        self.status = require_text(raw["status"], "manifest.status")
        if self.status not in ALL_STATUSES:
            raise ManifestError(
                f"manifest.status {self.status!r} is not one of {sorted(ALL_STATUSES)}")
        self.commit = require_text(raw["commit"], "manifest.commit")
        self.unity = require_text(raw["unity"], "manifest.unity")
        self.os = require_text(raw["os"], "manifest.os")
        self.topology = require_text(raw["topology"], "manifest.topology")
        self.hardware_text = require_text(raw["hardware"], "manifest.hardware")
        self.executable_sha256 = require_sha256(raw["executable_sha256"],
                                                "manifest.executable_sha256")
        self.prereg_sha256 = require_sha256(raw["prereg_sha256"], "manifest.prereg_sha256")

        for name in ("dirty", "debug"):
            if not isinstance(raw[name], bool):
                raise ManifestError(f"manifest.{name} must be a bool")
        self.dirty = bool(raw["dirty"])
        self.debug = bool(raw["debug"])

        repetitions = raw["repetitions"]
        if isinstance(repetitions, bool) or not isinstance(repetitions, int) or repetitions < 1:
            raise ManifestError("manifest.repetitions must be a positive int")
        self.repetitions = repetitions

        self.started_at = self._timestamp(raw["started_at"], "started_at")
        self.ended_at = (self._timestamp(raw["ended_at"], "ended_at")
                         if raw.get("ended_at") is not None else None)
        if self.ended_at is not None and self._instant(self.ended_at) < self._instant(self.started_at):
            raise ManifestError("manifest.ended_at must not precede manifest.started_at")

        self._envelope: Envelope | None = None
        if schema >= MANIFEST_SCHEMA:
            self._envelope = Envelope.from_dict(self._merged_envelope(raw))
            if self._envelope.preregistration_sha256 != self.prereg_sha256:
                raise ManifestError(
                    "manifest.envelope.preregistration_sha256 must equal "
                    "manifest.prereg_sha256; one run cannot answer two preregistrations")

    @staticmethod
    def _timestamp(value: Any, label: str) -> str:
        text = require_text(value, f"manifest.{label}")
        if not _TIMESTAMP.match(text):
            raise ManifestError(
                f"manifest.{label} must be UTC ISO-8601 'YYYY-MM-DDTHH:MM:SSZ', got {text!r}")
        try:
            datetime.strptime(text, "%Y-%m-%dT%H:%M:%SZ")
        except ValueError as exc:
            raise ManifestError(f"manifest.{label} is not a real UTC timestamp: {exc}") from None
        return text

    @staticmethod
    def _instant(value: str) -> datetime:
        return datetime.strptime(value, "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=timezone.utc)

    @staticmethod
    def _merged_envelope(raw: Mapping[str, Any]) -> dict[str, Any]:
        """Schema 2 stores hardware once, at the top level, and the envelope points at it."""
        block = raw["envelope"]
        if not isinstance(block, Mapping):
            raise ManifestError("manifest.envelope must be an object")
        merged = dict(block)
        if "hardware" in merged and merged["hardware"] != raw["reference_hardware"]:
            raise ManifestError(
                "manifest.envelope.hardware contradicts manifest.reference_hardware")
        merged["hardware"] = raw["reference_hardware"]
        return merged

    @property
    def envelope(self) -> Envelope:
        if self._envelope is None:
            raise ManifestError(
                f"manifest schema {self.schema} declares no envelope; a percentile from "
                "this run is not envelope-backed and must be reported as such, never "
                "back-filled with today's conventions")
        return self._envelope

    @property
    def envelope_declared(self) -> bool:
        return self._envelope is not None

    def grade(self, *, require_clean_tree: bool = True) -> Grade:
        """May this lane quote this run's numbers as envelope-backed evidence?

        Not a re-judgement of the run against its own preregistration. See the module
        docstring: a run can be a valid, frozen, correctly-decided result and still be
        ungradeable here, because it predates the envelope this lane requires.
        """
        deficiencies: list[str] = []
        if not self.envelope_declared:
            deficiencies.append(
                f"schema {self.schema} declares no measurement envelope")
        if self.status not in TERMINAL_STATUSES:
            deficiencies.append(f"status {self.status!r} is not terminal")
        elif self.status == "invalid":
            deficiencies.append("status 'invalid'; the run declared itself unusable")
        if self.ended_at is None:
            deficiencies.append("no ended_at; the run did not finish")
        if self.debug:
            deficiencies.append("debug run; excluded from counted evidence")
        if self.dirty and require_clean_tree:
            deficiencies.append("built from a dirty tree")
        return Grade(quotable=not deficiencies, envelope_declared=self.envelope_declared,
                     schema=self.schema, deficiencies=tuple(deficiencies))

    def to_dict(self) -> dict[str, Any]:
        record = {
            "schema": self.schema, "status": self.status, "commit": self.commit,
            "dirty": self.dirty, "debug": self.debug, "unity": self.unity,
            "os": self.os, "topology": self.topology, "hardware": self.hardware_text,
            "executable_sha256": self.executable_sha256,
            "prereg_sha256": self.prereg_sha256, "repetitions": self.repetitions,
            "started_at": self.started_at, "ended_at": self.ended_at,
            "envelope_declared": self.envelope_declared,
        }
        if self._envelope is not None:
            record["envelope"] = self._envelope.to_dict()
            record["reference_hardware"] = self._envelope.hardware.to_dict()
        return record


def load_manifest(path: Path | str) -> RunManifest:
    """Read and validate a manifest. Unreadable, non-JSON and non-object all fail."""
    location = Path(path)
    try:
        text = location.read_text(encoding="utf-8")
    except OSError as exc:
        raise ManifestError(f"cannot read {location}: {exc}") from exc
    try:
        raw = json.loads(text)
    except json.JSONDecodeError as exc:
        raise ManifestError(f"invalid JSON in {location}: {exc}") from exc
    if not isinstance(raw, dict):
        raise ManifestError(f"expected a JSON object in {location}")
    try:
        return RunManifest(raw, path=location)
    except EvidenceError as exc:
        raise ManifestError(f"{location}: {exc}") from exc
