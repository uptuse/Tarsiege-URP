# `Tools/evidence/` — the evidence lane

One definition of what "measured" means, and the registries every Phase E/F/G gate
reports through. Portable Python 3, standard library only, no Unity, no network egress.

**Read `docs/EVIDENCE_ENVELOPE.md` first.** It carries the reasoning, what is
deliberately absent, and the exact integration changes that are *not* made here.

```sh
Tools/evidence/run-tests.sh                    # the suite + the registry check
Tools/evidence/run-tests.sh --require-archive  # and fail if the B1 matrix is missing
Tools/evidence/registry.py --root .            # validate the three registries; 0 or 2
Tools/evidence/scale_report.py RUN_DIR         # the plan's budget table from artifacts
```

| Module | Responsibility |
|---|---|
| `envelope.py` | window · warm-up · outlier rule · reference hardware · percentile · `Selection` → `Reduction` · `Cell` |
| `manifest.py` | run-manifest schema 1 (what the B1 driver writes) and 2 (adds the envelope), plus evidence grading |
| `registry.py` | fail-closed parsers and two-way closure for `reason-codes.tsv`, `trace-events.tsv`, `bandwidth-budget.tsv` |
| `scale_report.py` | `MULTIPLAYER_PLAN.md`'s budget table filled from artifacts, with the §C11 ledger and the unattributed residual |

The three registries live in `Tools/boundary/a2/`, not here, so
`check-simulation-boundary.sh` finds them where every other A2 inventory already is.
`registry.py` reads them in that directory's exact TSV dialect, so the shell gate and this
library cannot disagree about what a file says.

## Two invariants worth knowing before you extend anything

**A number cannot escape without its provenance.** `Envelope.reduce` takes a `Selection`,
never a list, and returns a `Reduction` carrying the sample count, the method, the
envelope identity and the source. If you find yourself wanting to return a bare float,
that is the design pushing back.

**A cell is measured with a named source, or it says `not measured` out loud.** There is
no arithmetic anywhere in `scale_report.py` that reads one cell to produce another, and
`test_no_cell_is_derived_from_another` is what keeps it that way.

## Fixtures

`fixtures/b1-mini/` is a committed 340 KB synthetic B1 matrix. `Artifacts/` is untracked,
so the reproduction tests against the real archived matrix skip on a fresh clone; this
fixture exercises the same extraction path unconditionally. It is legitimate as an
extraction test and illegitimate as evidence, and it never produces a gate verdict.

Regenerate deterministically with `python3 Tools/evidence/fixtures/make-b1-mini.py` —
byte-identical output, or the generator has a bug.
