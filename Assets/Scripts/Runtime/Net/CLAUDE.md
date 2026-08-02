# Runtime/Net — wire & trace contracts (loaded only when working here)

This folder is launch config, protocol constants, and NDJSON tracing — NOT the
NGO session layer (that's `Assets/Scripts/Networking/`).

- `NdjsonTrace` field order and event names are CONTRACT: every event must have a
  row in `Tools/boundary/a2/trace-events.tsv` (schema column lists required
  fields). New event = allocate via `python3 Tools/content/id_alloc.py` trace-event
  flow + tsv row + emitter; `Tools/trace/query.py --lint` must stay clean.
- `NdjsonTraceTests` pin field order/well-formedness (37 tests) — run them.
- `TarsiegeProtocol` compatibility versions are pinned by tests; changing them is
  a protocol event (see Simulation CLAUDE.md — human-blessed goldens).
- `LaunchArgs` parsing must never throw (60 tests assert defaults + never-throw).
- Rejection paths carry reason codes from `Tools/boundary/a2/reason-codes.tsv` —
  never invent inline strings; `Tools/trace/approval_audit.py` enforces.
