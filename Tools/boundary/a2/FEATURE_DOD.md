# §C14 feature record validator

`feature-dod.tsv` turns the fifteen questions in `docs/MULTIPLAYER_DESIGN.md` §C14 into a closed,
machine-checked record. It is local tooling: standard-library Python only, no Unity process and no
network access.

Run the repository record:

```bash
python3 -B Tools/boundary/a2/feature_dod_validator.py
```

Run its tests:

```bash
python3 -B -m unittest discover -s Tools/boundary/a2 -p 'test_feature_dod_validator.py'
```

The validator exits 0 for a structurally valid record, 1 for findings, and 2 when an authority
table is missing or its header/TSV shape is unreadable. `--format tsv` produces stable
`code<TAB>subject<TAB>detail` findings. `--root` points it at another repository; the three table
paths can also be overridden individually for fixtures.

## Closed schema

- `feature_key` is unique and matches `[a-z][a-z0-9_.:-]*`.
- `stable_id` is a positive decimal ID present in either `network-prefabs.tsv` or
  `content-manifest.tsv`, and is unique in the feature table.
- `status` is exactly `active`, `planned`, or `retired`.
- `classification` is exactly `Predicted`, `Interpolated`, `Server-only`,
  `Deterministic-spawned`, or `Local-only`.
- `answer_01_*` through `answer_15_*` are all nonblank. An honest answer may name an open gap; an
  empty cell may not disguise it as deferred debt.
- A `Local-only` row must substantively answer all five `local_*` columns. Every non-local row uses
  the exact marker `n/a:not-local-only` in those columns, keeping accidental partial exemptions
  visible.
- Every row in `network-prefabs.tsv` has exactly one `active` feature row with the same stable ID
  and source path.

`Tools/check-simulation-boundary.sh` invokes this validator as A2-009 and translates exit 1 to a
finding and exit 2 to `RULE COULD NOT RUN`; A2-008's evidence-log skip semantics are unchanged. The
validator proves table shape, inventory closure, and explicit answers; it cannot prove that prose is
truthful or that a cited test exercises the claim. Those remain review/evidence obligations.
