# Local observability backend core (G4)

**Status:** provider-independent local ingest, validation, correlation, percentile
roll-up, and retention. This is not a hosted or production-ready service.

`Tools/services/observability/` accepts bounded NDJSON from multiplayer processes and
stores it in a local SQLite database. It does not mutate simulation state, contact a
cloud service, discover hosts, or send network traffic. The optional HTTP adapter is
disabled unless explicitly acknowledged.

## 1. Event schema

Every line is one strict JSON object with `schema: 1`. Duplicate JSON keys, unknown
fields, missing fields, non-finite numbers, booleans in numeric fields, invalid IDs, and
oversized labels are rejected. The batch is transactional: one conflicting event rolls
back the whole batch.

Required fields:

| Field | Contract |
|---|---|
| `observed_at_ms` | non-negative local UTC epoch milliseconds |
| `process_id` | stable process ID, 1–64 canonical characters |
| `match_id` | opaque match ID, 1–64 canonical characters |
| `event_type` | machine-readable §C13 type, 1–64 lowercase characters |
| `correlation_id` | stable cross-process correlation key, 1–64 characters |
| `sequence` | per-process integer `0..2^63-1` |
| `status` | `observed` or `gap` |
| `labels` | at most 16 bounded string-to-string labels |

An observed event may optionally contain a metric:

```json
{
  "name": "correction.latency",
  "value": 12.5,
  "unit": "ms",
  "coordinate": 8.25,
  "coordinate_unit": "wall_seconds",
  "kind": "generic"
}
```

`coordinate_unit` is one of the units understood by the evidence envelope. The explicit
coordinate prevents ingest time, wall time, scenario time, and tick time from being
silently substituted for one another. `kind` is passed to the envelope's hardware
policy; a co-tenanted client-render percentile is therefore still refused.

### Expected telemetry gaps

The terminal overrun path is allowed to shed telemetry (§C2), so absence is an expected
state with a required label, not a backend anomaly to hide. A gap event has
`event_type: telemetry.gap`, `status: gap`, no metric, and:

```json
{
  "reason": "batch-shed",
  "start_coordinate": 2.0,
  "end_coordinate": 3.0,
  "coordinate_unit": "wall_seconds",
  "dropped_events": null
}
```

Reasons are `terminal-overrun`, `batch-shed`, `process-restart`, and
`source-truncated`. `null` means the count is unknown; zero is a measured zero. If a
labelled gap intersects a measurement envelope, the roll-up is `unable`. If its unit
cannot be reconciled with the envelope, the roll-up is also `unable`. A gap proven to be
outside the envelope remains reported but does not contaminate that reduction.

## 2. Idempotency and correlation

`(process_id, sequence)` is the ingest identity. Repeating byte-semantically equivalent
JSON is idempotent and counted as a duplicate. Reusing the key for different canonical
content is a sequence collision and rolls back the batch. The store never picks a winner.

Correlation queries require `(match_id, correlation_id)` and return records ordered by
`observed_at_ms`, `process_id`, and `sequence`, capped at 1,000. This supports §C13's
component reasons and cross-process command/correction/event traces without making a
claim that wall-clock ties define simulation order. Game-tick and action-sequence fields
belong in declared labels or event-specific future schemas.

## 3. Evidence-envelope roll-ups

Percentiles use `Tools/evidence/envelope.py` directly. The backend never computes a
quotable percentile from a bare list.

- No envelope: `not-measured`.
- Missing samples, insufficient samples, mixed units/kinds, coordinate mismatch, a
  relevant gap, or an evidence-policy refusal: `unable` with a reason.
- Valid envelope and samples: `measured`, returning the complete `Reduction` including
  envelope identity, method, selection counts, unit, source, and sample count.

This local status says only whether the arithmetic could be produced under that
envelope. Quotability still depends on the run manifest, prerequisites, clean console,
preregistration, and the other rules in `EVIDENCE_ENVELOPE.md`. The backend does not
upgrade synthetic data or a local roll-up into evidence.

## 4. Input and retention bounds

Defaults and hard bounds are explicit:

- request/batch: 4 MiB;
- line: 64 KiB;
- batch: 10,000 events;
- path: 1,024 characters;
- labels: 16 per event;
- correlation result: 1,000 events;
- future timestamp allowance: five minutes; and
- caller-supplied retention by maximum age, row count, and disk bytes.

The clock is injected into `ObservabilityStore`, so future-admission and age eviction are
deterministically testable. Age and row-count limits delete oldest rows. The database is
vacuumed locally; if it remains above the byte cap, oldest rows are removed in bounded
chunks until the cap is met or no rows remain. A minimum 64 KiB byte cap accounts for
SQLite's empty-file overhead. The result always states whether the physical database is
within budget.

The store uses one fixed database filename beneath a bounded root, refuses a symlink as
the root or database, and does not accept caller-selected table names or SQL. These are
local guardrails, not multi-tenant isolation.

## 5. CLI and network boundary

One-shot commands perform no network activity:

```sh
python3 -m observability --store /tmp/tarsiege-observability ingest trace.ndjson
python3 -m observability --store /tmp/tarsiege-observability correlate match-1 shot-7
python3 -m observability --store /tmp/tarsiege-observability \
  rollup match-1 correction.latency --envelope envelope.json
python3 -m observability --store /tmp/tarsiege-observability retain
```

Run those commands with `Tools/services` on `PYTHONPATH`, or from that directory. The
HTTP adapter requires `serve --enable-http`, accepts only an IP literal, and defaults to
`127.0.0.1` with an ephemeral port. A non-loopback address is refused unless a second
`--allow-unsafe-public-bind` acknowledgement is present. Even with that switch it has no
authentication, authorization, TLS, rate-limiting proxy, durability SLA, or production
hardening.

The socket test is opt-in and binds only ephemeral loopback:

```sh
python3 -m unittest discover -s Tools/services/observability -t Tools/services -p 'test_*.py'
TARSIEGE_OBSERVABILITY_SOCKET_TESTS=1 \
  python3 -m unittest discover -s Tools/services/observability -t Tools/services -p 'test_*.py'
```

## 6. Honest limitations

1. No Unity process emits this strict schema yet, so there is no live G4 telemetry run.
2. SQLite is a local test/development store, not the undecided cloud authority. Hosting,
   credentials, transport security, backups, regional policy, and operational retention
   remain external decisions.
3. Wall clocks are recorded but not assumed synchronized. Correlation is a query aid;
   simulation causality still comes from protocol tick/sequence semantics (§C16).
4. Retention is destructive by design. It is applied automatically at ingest and can
   remove old observations; a retained aggregate must carry its own evidence envelope
   and run provenance.
5. This core provides one envelope-backed percentile roll-up and bounded raw correlation,
   not a dashboard, alerting product, or arbitrary query language.
