# Isolated v12 approval proposal

Everything in this directory is non-live. No file here is read by a player build,
Unity assembly, A2 gate, E1 gate, or operator history tool.

- `BUNDLE_PLAN.md` is the transaction design and stop conditions.
- `PROMOTION_CHECKLIST.md` is the read-only live-v11 audit, stale-assumption list, and
  exact promotion/evidence checklist after the D7 and snapshot changes.
- `overlays/` contains every exact registry, golden, reason, and history row plus the
  reviewed v11 input pins and expected candidate values.
- `tests/model_v11.py` copies the live inputs read-only into a temporary tree and
  normalizes that copy to the exact reviewed v11 predecessor. It never invokes the v11
  operator script.
- `apply-v12-proposed.py` accepts only that marked and pinned model. `--check` writes
  nothing; `--apply` rolls back every modeled write if any postcondition fails. It
  explicitly refuses the repository root.
- `tests/test_proposed_transaction.py` proves the candidate values, non-mutating check,
  pin-drift refusal, live-root refusal, repeat refusal, and byte-for-byte rollback.
- `matrix-cases.tsv`, `orchestrate-matrix-proposed.py`, and `MATRIX_RUNBOOK.md` define
  the A/A, A/B + recovery, B/A + recovery, and B/B native evidence transaction. Every
  cell keeps a matching incumbent visible, and every positive truth client must receive,
  apply, and current-ack a non-empty full baseline before D7 activation.

Run the isolated proof with:

```bash
bash docs/proposed/phase-d9-approval-v12/verify-proposal.sh
```

Expected result at this proposal revision: **14 tests passed**. Unity is not required
because the harness changes only temporary copies of text protocol inputs. Unity MCP is
required later for the actual runtime integration, content mutation, imports, builds,
and native evidence described by the runbook.

This is not a promotable operator script. It models the governed version, registry,
golden, reason, and history transaction after the runtime/controller implementation has
been reviewed. A real v12 script must additionally pin that final implementation and
its Unity evidence; copying this proposal to `Tools/session` would be an unsafe bypass.
