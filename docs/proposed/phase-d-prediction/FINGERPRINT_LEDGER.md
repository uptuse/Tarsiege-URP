# D-3 — FINGERPRINT LEDGER

Per charter §3: a per-bundle ledger with **pre-declared atoms**, seeded at the current all-green
state and one row per milestone. The C5 lesson this exists for: the leaner mechanism catches what
document review misses — an impossible pre-declaration, a salt collision, an ordinal contradiction
— because a milestone that cannot state its atoms *before* it lands does not understand its own
change.

**Rules, and they are not negotiable by an executor.**

1. A row is written **before** the milestone lands, with its atoms enumerated. Filling one in
   afterwards is the failure mode this file exists to prevent.
2. A milestone declaring **0 atoms** must prove it: `--print-surface | shasum -a 256` **byte-identical**
   to the seed, and the line count unchanged. Not "no findings" — identical.
3. The surface is `const` + protocol-visible `enumdecl`/`enumv` + governed-struct `field` rows +
   `SimulationConfig` layout + message rows (`protocol_surface()`,
   `Tools/check-simulation-boundary.sh`). A `sealed class`, a local struct, a static method and a
   literal inside a static property are **not** surface — each of those is load-bearing somewhere
   in this bundle and each is verified, not assumed.
4. **Only M6 appends history.** No milestone bumps `SimulationProtocol.Version`.
5. Goldens move **only** at M6, through the staged script, with the post-append round-trip test —
   which exists because a v6 golden turned out to be unreadable *after* it had been blessed.

---

## Seed — the state this bundle starts from

| | |
|---|---|
| Tree | `ba08d4f` |
| Protocol version | **9** |
| Surface fingerprint | **`647e6a6d9e040bfd`** |
| Surface lines | **397** |
| `golden_sha256` | `ec3e64fd5b35258278976011fb89d210a07202dc6e573bb1673c510e9a137088` |
| History row | **9** (of 9 — next free version is **10**) |
| A2 | all eight rules **ZERO** |
| Roslyn ratchet | 2 inherited findings (PlayerAvatar, SkyDirector), no third |
| EditMode / PlayMode | 652 / 621 / 30 · 65 / 62 / 3 |
| reddiff | REGRESSED on the 7 inherited user-WIP rows — reported, never blessed |

Row 9's own note names the defect that would have invalidated D-3's evidence
(`commit.victim_unresolved` latching the host); **D-2.5 fixed it and this stretch made its
tolerance countable in a trace**, so D-3 starts from an evidence source that works.

---

## Rows

| # | Milestone | Pre-declared atoms | Expected fingerprint | Landed | Verified |
|---|---|---|---|---|---|
| 0 | Seed | — | `647e6a6d9e040bfd` (397 lines) | ✅ `ba08d4f` | ✅ |
| 1 | `PredicateQuantizer` + `OwnerPredictionHistory` + `ReconciliationPlan` | **NONE** | `647e6a6d9e040bfd`, byte-identical | ☐ | ☐ |
| 2 | `FutureTicks` retune | **NONE** — the values are literals in a static property (`CommandAcceptanceWindow.Default`, PlayerCommandValidator.cs:48), not `const` declarations | `647e6a6d9e040bfd`, byte-identical | ☐ | ☐ |
| 3 | `OwnerPredictionTuning` + `CorrectionPolicy` | `enumdecl CorrectionKind:byte`; `enumv CorrectionKind.{None=1,SoftBlend=2,HardSnap=3}`; `const CorrectionThresholds.CurrentSchemaVersion=1`; `const CorrectionBudgets.{FrozenHardCorrectionMetres=2, SoftCorrectionsPerSecondCeiling=2, HardSnapsPerTenPlayerMinutesCeiling=1}`; **N** appended `SimDiagnosticCode` members (count fixed at row-write time — OQ-6) | MOVES | ☐ | ☐ |
| 4 | **F17 pair + R27 §2(c) ordering, one unit** | **NONE** — behavioural only | `647e6a6d9e040bfd`, byte-identical | ☐ | ☐ |
| 5 | `OwnerCorrection` + codec + `config.tsv` row + golden case | `const OwnerCorrection.CurrentSchemaVersion=1`; `const OwnerCorrectionCodec.ByteSize=85` (**literal**); `field OwnerCorrection[1..3]`; `message_id 5 NetworkPlayerOwnership.OwnerCorrectionRpc <=128 Reliable` | MOVES | ☐ | ☐ |
| 6 | **Staged v10 append** | version 9→10 in place | `<recorded at staging>` | ☐ | ☐ |

**Rows 1, 2 and 4 are the ones most likely to be wrong**, and that is why they are pre-declared as
zero rather than left unstated: a "small" change that turns out to touch a governed struct or add a
`const` is exactly the discovery this ledger is for, and it must be made by the fingerprint rather
than by an executor's recollection.

---

## Atom arithmetic — what B2-2's discharge saved

The pre-B2-2 shape of this bundle carried an attachment selector D-3 could not choose. Deleting it
removes, from the surface:

```
enumdecl AttachmentMitigation:byte                       1
enumv    AttachmentMitigation.AwaitingGridEvidence = 1   1
enumv    AttachmentMitigation.PredicateQuantization = 2  1
enumv    AttachmentMitigation.ServerConfirmedTransitions 1
const    AttachmentMitigationSettings.CurrentSchemaVersion = 1
const    AttachmentMitigationSettings.ContentPayloadBytes = 8
field    AttachmentMitigationSettings.{Mitigation, QuantumMetres, DisagreementGraceTicks}   3
                                                        ─────
                                                          ~9
```

**≈9 surface lines D-3 no longer spends**, because an experiment ran and answered. That is the
charter's proposals-first discipline paying for itself in the one currency the protocol counts —
and it is also why "keep the enum for later" was refused: enum members are permanent once archived,
so shipping a selector whose only admissible value is *do nothing* would freeze a decision that has
already been made.

---

## Staged append (M6) — the ritual, stated so it is not improvised

`Tools/session/apply-v10-history.sh`, written to the **amended** template (charter §3):

- **exact-line `ALLOWED_PATHS` matching** (nit b) — not a prefix match;
- **mtime checks against every governed source** (nit c);
- a **freshness pin**: it re-checks that the tree is still what the reviewer approved and exits
  `2 "void"` if it moved. *A script without the pin launders an unreviewed tree through a
  reviewed-looking wrapper and is worse than none.*
- **heredoc** for the appended rows;
- **golden REPLACE, not append**, for the one message-schema row that changes — the D-1 pattern,
  with first-match-wins lookup and the duplicate-id guard already in
  `check-simulation-boundary.sh`;
- the **post-append round-trip test** for every golden vector it writes.

It is handed to the user. **No executor runs it**, and no executor edits
`Tools/boundary/a2/golden/**`, `protocol-history.tsv`, `evidence-baseline.tsv` or
`Tools/boundary/baseline.json` — all deny-listed, and arguing with the hook means the executor is
wrong.
