# Runtime/Net — wire & trace contracts (loaded only when working here)

This folder is launch config, protocol constants, and NDJSON tracing — NOT the
NGO session layer (that's `Assets/Scripts/Networking/`, which has its own `CLAUDE.md`).

- `NdjsonTrace` field order and event names are CONTRACT: every event must have a
  row in `Tools/boundary/a2/trace-events.tsv` (schema column lists required fields; events are
  versioned per event). Rejection paths carry reason codes from
  `Tools/boundary/a2/reason-codes.tsv` — never invent inline strings.
- `python3 Tools/evidence/registry.py` is the gate over both tables plus
  `bandwidth-budget.tsv`. It is **fail-closed**: a missing file, drifted header, short row, unknown
  enum, or dangling cross-reference is `RegistryError`, exit 2. Run it after adding an event or a
  reason code. Its TSV dialect is byte-identical to `Tools/check-simulation-boundary.sh`, so the
  shell gate and the python library never disagree — keep it that way.
- `NdjsonTraceTests` pin field order and well-formedness; `LaunchArgsTests` assert that
  `LaunchArgs` parsing **never throws** and always yields defaults. Run both after any edit here.
- `TarsiegeProtocol` compatibility versions are pinned by tests; changing them is
  a protocol event (see `Assets/Scripts/Simulation/CLAUDE.md` — human-blessed goldens, and the
  staged-apply ritual in the root contract).
