---
name: mcp-validation
description: Tarsiege Unity MCP validation sequence — the compile/test/console gate to run after any C# or content change, with test-ledger recording and red-set verdicts. Use whenever validating changes through the live Unity editor.
---

# Tarsiege MCP validation sequence

Source of truth: `docs/proposed/phase-c5/MCP_VALIDATION.md` (§2 standard sequence, §2.1
filter discipline). This skill is the generic, always-applicable form with the
test-ledger tools wired in. The MCP gate is the fast local loop — **the gate of record
remains the boundary checks + CI** (`Tools/boundary/boundary check`,
`Tools/check-simulation-boundary.sh`).

## Preconditions

- Editor lease held: `Tools/session/lease.sh status` (acquire before any mutating call).
- Correct instance pinned: after ANY domain reload, `set_active_instance` to the
  Tarsiege project instance before trusting results.
- Domain settled: `tarsiege_compile_settle` (MCP) until `settled: true`, then act on
  `compile_failed` / `first_error`. During a reload, MCP calls time out — that is
  normal; wait and re-poll rather than escalating.

## The sequence (a failure at any step ENDS the gate)

1. `read_console {action: "clear"}` — without it, step 3 measures the previous run.
2. `refresh_unity {compile: "request", wait_for_ready: true}`
3. `read_console {action: "get", types: ["error"], count: "200"}` — **zero entries**.
4. EditMode: `run_tests {mode: "EditMode", include_failed_tests: true, include_details: true}`
   → poll `get_test_job {job_id}` until `status != "running"`.
   - **Assert a nonzero test count** — a filter matching nothing reports "0 failed"
     (the most seductive false-green). When using `group_names`, assert the expected
     count **per group**, not just the total.
   - Record + verdict: save the job JSON, then
     `python3 Tools/testledger/ledger.py --mcp-json <file> --mode EditMode`
     and `python3 Tools/testledger/reddiff.py --mode EditMode`.
     Proceed only on `SAME` or `IMPROVED`. A new red requires a fix or an
     `expected-failures.tsv` row (reason + owner + expiry) in the same change.
5. PlayMode: same shape, `--mode PlayMode`.
6. `read_console {action: "get", types: ["error", "warning"], count: "500"}` —
   zero errors; warnings judged by **allowlist-and-count** against
   `Tools/boundary/a2/evidence-baseline.tsv`, not literal silence.
   "A test that passes while throwing is not a pass."

## Etiquette

- `run_tests` returning `tests_running` → retry after `retry_after_ms`.
- Wedged job → `run_tests {clear_stuck: true}` then restart. **Never report green off
  a cleared job.**
- `get_test_job` progress may report `blocked_reason: "editor_unfocused"` — a
  backgrounded editor is OS-throttled; surface that instead of calling it a hang.
- Batch fallback when no live editor: `Tools/unity-batch.sh` +
  `-runTests` XML → `ledger.py --nunit`.
