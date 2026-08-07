# R25 — THE D-PHASE CHARTER (binding ruling)

Delivered 2026-08-06 by the frontier adversarial-review seat under the user's standing
delegation, at tree `cde210d` (v6 frozen, all eight A2 rules zero). Committed to the tree
verbatim by the coordinator because a ruling nobody can open cannot be cited — an executor
correctly refused to transcribe it from paraphrase. This document is the resume point for
every D-phase executor; deviations route back through the review seat per the standing
delegation.

Provenance note: the ruling opens with the review seat's own self-report — the one-behind
slot figure (D-0 "6→7") passed through its freeze review; the v6 history row and the map's
third annotation were consistently wrong together. The row is append-only and stands; the
map is corrected per §6.2 below.

---

## 1. The sequencing contradiction — the demo-path text governs; one board edit reconciles all three

The three texts conflict only verbally once B2-2 is distinguished from prediction. **B2-2 is
an experiment, not a prediction bundle** — it produces the number the board's own constraint
(line 107) says no worker may choose without; it is therefore an *input to* the "experiment
gate," not gated by it. Map §7's "start B2-2 now, concurrently" is correct and stands. The
real tension is board queue item 5 reading as "all B2/D waits for C6" while the demo-path
re-sequencing (the newest user-directed document) already moved the divergence-harness half
of C6 to ride with prediction. Authority: the board and map are coordination and
decomposition — neither is contract; the demo-path re-sequencing is the user's standing
direction. **Ruling: the demo-path text wins.** The one edit: rewrite board queue item 5 to —

> "C6 analyzer graduation follows C5 on its own schedule; the divergence-harness half is a
> precondition for **D-3's evidence**, built with or immediately before D-3; B2-2 runs before
> and independently of D-3 per map §7; D-0/D-1 (diagnostics, ingress) are not gated on C6 at
> all — they contain no prediction."

That sentence makes all three documents agree without touching the other two.

## 2. Package disposition — modernize proposals-first (the C5 pattern); the nine-decision gate is SUPERSEDED by mechanism

- **The 5 existing files survive as review input, none as-is.** Each is rewritten against the
  landed tree before its bundle: `PredicateQuantizer` (verify bit-agreement against the landed
  `StateHashBuilder.AppendQuantized`, promote-to-Simulation only in D-3 as designed);
  `OwnerPredictionTuning` (design intact — the attachment quantum stays required-and-unset
  until the B2-2 artifact); `OwnerPredictionHistory` (re-anchor against the landed command
  queue and §C2 constants); `OwnerCorrection` (**must be rewritten to the post-R19
  state-struct discipline**: literal ByteSize, declared header framing,
  `state_struct`/`state_array` rows, golden vectors at its bump — it predates the widening
  entirely); `CorrectionPolicy` (must consume C5's DeathTick/DespawnCommitTick semantics and
  emit §C13 codes from D-0's registry).
- **The 3 missing files are REDESIGNED, not recreated.** `ReplayEventGate`'s premise is
  falsified: C4's `CommittedEventLog` + C5's frontier-gated `Promote` ARE the layer×mode
  emission rules, landed and load-bearing. The redesign is precisely the **phantom-kill-feed
  eviction mechanism** (package-review finding 5): pending-event eviction over a rolled-back
  range (or authority-only recording), composed WITH the landed log — a parallel ledger is
  rejected on sight. `ReconciliationPlan` is redesigned against the landed host/rollback
  seams. `RemoteSnapshotBuffer` is assigned to **D-6** (it had no owning bundle; D-6's
  baseline/state channel is its natural home) — not built before.
- **INTEGRATION.md is not recreated.** The nine-decision consumption gate was a monolith
  designed before the ledger discipline existed. C5 proved the leaner mechanism catches what
  document review misses (entry 2's impossible pre-declaration, the salt collision, the
  ordinal contradiction). **Superseded by: this charter + per-bundle proposals ending in
  pre-declared atom lists + a per-bundle FINGERPRINT_LEDGER + per-bundle adversarial
  review.** The README is corrected to say so (§6.5).

## 3. Bundle structure — C5 shape ratified WHERE IT FITS; true version map; D-pre bundle created

- **Deferral is for multi-milestone bundles only.** D-0 and D-1 are single-append bundles:
  land + bump in one stretch, v5-pattern, no deferral, no ledger beyond the bundle record.
  **D-3 is C5-shaped** (multi-milestone: quantizer promotion, history, correction codec,
  policy, reconciliation, harness) and takes the full R17 pattern: declared deferral, ledger
  with pre-declared atoms, one staged bump at bundle end. Every apply-vN script from now on
  uses the amended template: **exact-line ALLOWED_PATHS matching** (nit b), **mtime checks
  against all governed sources** (nit c), and the post-append round-trip test obligation for
  any golden vectors it appends.
- **TRUE version map** (next free version is 7):

  | Bundle | Version | Carries |
  |---|---|---|
  | **D-pre** | **no spend** | F17 pair (delete `Health.Destroy` + `DeathStateCommitSystem` despawn execution, one change); phantom-kill-feed eviction mechanism; F20 damageModifier restore test; the §6 doc corrections. Runtime/Tools only — zero atoms; any atom appearing means the design is wrong, stop. |
  | **D-0** | **7→8** | `SimDiagnosticCode` registry. Still the right first versioned bundle: pure additive enum, and every later bundle's refusals consume it. |
  | **D-1** | **8→9** | `PlayerCommand` layout (+Tick, +Sequence), codec, message 1 signature — **this is also where networked weapon-switch intent lands** (R24 §5's deferral folds in here; the demo residual dies with it). |
  | **D-3** | **9→10** | Prediction: correction payload, policy, history, reconciliation; divergence harness rides here (§1); requires the B2-2 artifact number. |
  | **D-4** | **conditional** | Scope review FIRST: v2 shipped the discriminator, C5 spent the event machinery — if nothing survives, the slot is skipped (reserved, unspent) and D-6 takes the next number; a skipped slot is recorded, never renumbered. |
  | **D-6** | next | Baseline/state channel + `RemoteSnapshotBuffer` + **the TRIPLE deletion in one change**: `_replicatedHealth` NV (v5 row's named supersession), the R24 weapon mirror, the R24 armor derivation — all three triggers fire together, pre-declared in the bundle plan now so the single-budgeted deletion cannot ship alone. |
  | D-5, D-9 | follow | per the annotated table. |

- **The record note**: the v6 row's "D-0 6→7" and the map's newest annotation are both one
  behind; the row is append-only and stands; the map gains the corrective note (§6.2).

## 4. B2-2 — run recipe requirements

**Modernize before running** (in the b2-attachment package, proposals-first): regenerate
every `PlayerMotor` line anchor at the current 1271-line file; update the grid's test doubles
to the CURRENT `ISimWorldQuery` (three members including `OverlapSphere` — the compile break
the C5 conformance suite already mapped; reuse its implementor census method: regenerate at
landing, never copy); resolve the dead `AttachmentDeterminismTests` anchor to its current
equivalent or record its retirement. **Evidence procedure**: preregistration per
`MULTIPLAYER_E_PREREGISTRATION.md` updated BEFORE the run — hypothesis, the five typed
decisions verbatim including `instrument_inadequate_replica_fidelity`, and the acceptance
rule; the quantum is accepted **only from the emitted artifact after the transition and
fidelity gates pass** (board lines 107–112 are binding and unchanged); run in Unity through
MCP with the artifact under `Artifacts/`, repeated once for repeatability (two runs, same
decision); a refutation outcome is a valid deliverable — D-3's tuning stays unset and D-3
does not start. No worker — executor or reviewer — chooses a quantum any other way.

## 5. The seven preconditions — dispositions and owners

| # | Precondition | Disposition | Owner |
|---|---|---|---|
| 1 | Phantom-kill-feed eviction | **D-pre** (blocks D-3, built now while C5 context is fresh) | first post-freeze executor |
| 2 | Allocator unification (bit-48 vs NetworkObjectId) | **rides D-3** (matters when the client builds a registry; R23 §8 stands) — recorded in D-3's proposal | D-3 executor |
| 3 | D-6 triple deletion | **rides D-6**, one change, pre-declared now (§3) | D-6 executor |
| 4 | DespawnCommitTick vs correction gates | **rides D-3** — its correction-magnitude gates must expect one Health-component mismatch per death (the recorded PLAUSIBLE note becomes a gate parameter) | D-3 executor |
| 5 | IsPlayerSourced payload deviation | **gate-not-code** — rides whichever bundle next opens `DamageDealtPayload` (likely D-5); the call-site record stands | that bundle's executor |
| 6 | F17 pair | **D-pre** — it was owed to "the first bundle after the v6 append"; that bundle is D-pre by construction | first post-freeze executor |
| 7 | F20 damageModifier restore test | **D-pre** — a test, no protocol | first post-freeze executor |

## 6. Doc edits owed (all in D-pre, none protocol)

1. **Board** queue item 5 — the §1 rewrite (exact sentence above).
2. **Map §5** — a FOURTH annotation note (the table itself is never renumbered): TRUE figures
   D-0 7→8 … D-9 13→14 (with D-4's conditional-skip rule from §3), explicitly recording that
   the v6 history row and the third note print the one-behind 6→7 figure, that the row is
   append-only and stands, and that executors trust THIS note.
3. **Map §6.2 / §6.3** — annotate obsolete: §6.2's event-key items landed in v2/C4/C5;
   §6.3's lane-free premise was formally repudiated by the row-1 restatement text and is
   marked so in place (the map's own "trust the annotated table" convention).
4. **Handoff** — the eighteenth pass gains a dated CORRECTION line directly under its heading
   ("v6 APPENDED at `cde210d`, history row 6, fingerprint `f6927221b994d563` — see the freeze
   record"), per the mine-fatal correction precedent: append a correction, never rewrite a
   pass. A new pass records the freeze + this charter as the resume point, so nobody resuming
   from the handoff alone re-stages a completed ritual.
5. **phase-d-prediction README** — manifest corrected: 3 files marked redesign-owed with
   their §2 dispositions, INTEGRATION.md marked superseded by this charter (note: the file
   never existed in this package — the README's five sibling links are broken today; the
   correction records supersession-of-intent, not edit-in-place), the stale nine-decision
   citations pointed here.
6. **Line anchors** across the three D/B2 packages — regenerated per-file at modernization
   time (the C5 lesson: regenerate at landing; a standalone anchor-sweep goes stale again
   before it is used).

**Protocol surface**: this charter moves nothing. Each D bundle carries its own staged ritual
at its TRUE number, template-amended per §3. The charter is the resume point for every
D-phase executor; deviations route back through this seat per the standing delegation.

---

## Coordinator correction — 2026-08-06 (version figures in §3 and §6.2)

The table's version column and §6.2's figures carry a double-count inherited from the drift
audit: the audit treated the map's third annotation ("D-0 6→7") as pre-v6-append and added
one, but that annotation already described the post-v6 world. Re-derived from the ledger:
history row 6 = version 6, so **D-0 bumps 6→7, D-1 7→8, D-3 8→9**, D-4 conditional-skip as
written, D-6 next after D-4's disposition. The map's FIFTH annotation is the governing
correction; "next free version is 7" in §3 was already consistent with these corrected
figures. Everything else in this charter stands unchanged. (Recorded here rather than edited
in place — the ruling text above is verbatim as delivered, error included, per the same
discipline that keeps history rows append-only.)

---

## R26 — charter amendment, 2026-08-06 (trigger scope; D-6's row corrected)

Delivered by the frontier adversarial-review seat as the **APPROVE WITH CONDITIONS** verdict on
`docs/proposed/phase-d-1/BUNDLE_PLAN.md` (open question 1: the R24 split). Recorded here as a
dated amendment rather than edited into §3 or §5, for the same reason the coordinator correction
above is: the ruling text of R25 stands as delivered.

**The ruling: trigger-scoped deletion replaces fire-together.** R25 §3's D-6 row bundles three
deletions on the premise that "all three triggers fire together". They do not. The two trigger
KINDS are different in kind, not merely in date (BUNDLE_PLAN §3's closing note is adopted):

- `_replicatedHealth` carries a **supersession** trigger — *"superseded by D-6's baseline/state
  channel; delete with it"*. A supersession may wait for its successor, because the thing it
  supersedes is still correct until the successor exists.
- R24's mirror carries a **falsification** trigger — *"the moment loadout selection or
  weapon-switch intent rides the wire…"*. A falsification cannot wait: the code stops being
  true on the day the wire changes, and D-1 is that day.

**What D-1 does, and it is an EDIT, not a deletion.** D-1 edits
`MirrorServerLoadoutForPresentation` (`Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs`):

- **the one-slot truncation DIES** — it is the falsified half. With switch intent on the wire the
  owner asks for slot 2 of a list the client truncated to one entry, so the truncation is not
  merely redundant, it is wrong;
- **`ApplyLoadout(kit, armor)` STAYS** — the kit derivation and the armour application are not
  falsified. `NetworkSpawnLoadout()` is still a shared constant and loadout selection is still
  not on the wire, so both ends still derive the same kit from the same code;
- **the active slot is driven by the owner's own intent stream** — the same absolute slot the
  owner stamps into its command, applied locally for presentation and authoritatively by the
  server, rather than by a truncation that removed the choice.

**The comment is rewritten in the same change.** The controlling text at
`NetworkPlayerOwnership.cs:607-613` is a disjunction over two events; D-1 narrows it to the one
that actually fires here — **loadout selection deletes the remainder** — so the trigger that
survives is the one D-6 will honour. A trigger left overbroad after the event it named has
already occurred is a trigger nobody can act on.

**The named gap.** D-1 cannot supply the authoritative answer: *the client learns what it ASKED
FOR, not what the server GRANTED.* A switch refused for ammo, death or reload state has no return
path until authoritative weapon state reaches the client, which is the baseline/state channel —
**D-6**. This gap is named in D-1's bundle record and in the HOWTO, not left to be rediscovered.

**D-6's row is corrected.** It carries **two supersessions and one residual half**, not three
fire-together deletions:

| D-6 deletes | Kind |
|---|---|
| `_replicatedHealth` NV (v5 row's named supersession) | supersession — the state channel makes it redundant |
| the R24 **armour derivation** | supersession — authoritative armour reaches the client on the channel |
| the **residual half** of `MirrorServerLoadoutForPresentation` — the kit derivation and the method itself | residual: the falsified half already died at D-1 |

The single-budgeted deletion therefore still cannot ship alone: D-6 pre-declares all three, and
D-1's bundle record names which half it already spent.

*Authority: this amendment supersedes R25 §3's D-6 row and §5 precondition 3 on the question of
what fires when. Everything else in R25 stands.*

---

## R27 — `commit.victim_unresolved` (ruled 2026-08-07, appended verbatim per the R25 precedent)

**1. The design question answered: yes, requiring a victim to resolve at commit-drain time is
ordering-fragile BY CONSTRUCTION — and the fragility is not the B1 harness's, it is
structural.** On the server the death, the despawn, and the drain race within one frontier
advance; on a predicting client the frontier lags by RTT, so the gap between an entity's
removal and its event's drain is *designed to be nonzero*. §C16 already names this exact
problem — *"Despawn ordering is defined relative to final state and committed effects… or
kill feeds and scoring race each other"* — and assigned it to D-8. The latch fired on a
contract the design knew was incomplete.

**2. Ruled: (b) + (c) layered. (a) REJECTED.**
- **(a) — payload self-sufficiency — REJECTED.** Display/presentation data in a wire payload
  is presentation inside the protocol (§C8 excludes it by name), it spends atoms and moves a
  golden for data the commit layer shouldn't carry, and it still cannot distinguish a real
  victim from a fabricated one — which is the one thing the resolution check actually buys.
- **(c) — despawn ordering — ADOPTED as the discipline for lifecycle-owned entities.** The
  authoritative despawn is already frontier-gated (C5's `DespawnCommitTick`); the drain runs
  at the same frontier. The rule made concrete: **within a frontier advance, the commit drain
  precedes despawn execution** — `CommitAdapterSystem` before `DeathStateCommitSystem`'s
  despawn action in stage/system order, pinned by a test, so a lifecycle-owned victim always
  outlives its own death report by exactly the interval the design intends. This is a
  sequencing fix in the current tree, not a redesign.
- **(b) — scoped tolerance via tombstone — ADOPTED as the safety net for everything (c)
  cannot govern**, which includes the actual B1 dummy (removed by session/harness code, not
  by lifecycle despawn). Precisely scoped: **for `ObjectDestroyed` only**, an unresolved
  victim is tolerated **iff** the lifecycle journal or the session's unbind record answers
  *"this entity existed and is retired"* — C4's lifecycle already records despawn for late
  join/replay, and `Health.TryFindBound`'s unbind gains a bounded tombstone (id + team +
  display token, rollback-window retention). The handler then translates from the payload it
  already has (victim id, attacker, position, team, damage type — sufficient for the kill
  feed). **An entity the tombstone has never seen remains `commit.victim_unresolved`, loud
  and latching** — a fabricated kill-feed line is the plausible-result substitution the C2
  doctrine forbids, and the latch-on-handler-failure rule itself is untouched (never fix a
  latched fatal by catching; fix by making the legitimate case not a failure).

**3. Owner: a D-2.5 hotfix, immediately — not D-3, not the harness.** It blocks the B1
matrix P3 evidence *now*, and patching the harness (keeping dummies alive) would be
evidence-shaping around a production defect — any despawned victim (a mine's own kill, a
destroyed turret's last shot) fires the same latch in a real match. Surface cost: **ZERO
protocol atoms** — (c) is ordering, (b) is Runtime/Presentation + a lifecycle query method
(a method, not a const) + one new reason code (`commit.victim_retired`, registry TSV, not
protocol) + the tombstone (SimState-classified, bounded, its retention window pinned to the
rollback window). No version spend; if anyone later proposes (a)'s payload fields, that is a
version spend and fails this ruling's §C8 argument anyway. **D-3 inherits the
generalization**: on predicting clients the tombstone window must span the
correction/rollback envelope, and it should be designed against the same ledger the
phantom-kill-feed eviction mechanism (R25 §5, D-pre) already governs — committed narration
and entity lifetime are two halves of one contract, and D-8's despawn-ordering row consumes
both.

**4. Evidence bar for D-2.5:** the exact repro inverted — a B1 dummy death with the drain
arriving after removal produces a kill-feed line and **no latch**; a fabricated
ObjectDestroyed naming a never-existed entity still latches with `commit.victim_unresolved`;
the stage-ordering test for (c); then the B1 matrix P3 re-run unblocks with the frozen-clock
failure mode structurally impossible from this cause.

### Coordinator annex to R27 (2026-08-07): three contact-with-tree corrections pending R27bis

The D-2.5 executor's reconnaissance (correctly stopped, per the R25 citation discipline):
(i) §2(c)'s named target has no despawn action in the current tree — `DeathStateCommitSystem.TryCommitDespawn`
only stamps `_despawnCommitTick`; the actual removal sites are `Health.ApplyDamage`'s
`if (destroyOnDeath) Destroy(gameObject)` (Health.cs:277, in-tick, immediately after
`TryEmitObjectDestroyed`) and the lifecycle backend's synchronous `TryDespawn` →
`networkObject.Despawn(false)` (PooledEntityLifecycleBackend.cs:446). Which removal §2(c)
orders is R27bis's question; moving `DeathStateCommitSystem` across stages is
determinism-visible (stage-9 `FinalizeStateHash`) and will not be done on a paraphrase.
(ii) §2(b) under-specified the registry closure: no `commit.*` code is registered today, and
`registry.py` requires every reason code to name a registered carrier trace event — so
`commit.victim_retired` needs a new carrier event (the `command_missing` pattern), plus a
`GameEvents` channel carrying {id, team, category, displayName} because both kill-feed
consumers return on victim==null and the payload's team field is the ATTACKER's.
(iii) Retention pin settled at existing consts (`RollbackRetentionTicks` = `MaxRollbackTicks`
= 16), tombstone in Health.cs at zero atoms, both unbind sites writing it.
Independent corroboration: `Tools/b1-latency-matrix.sh:207` fails any run with exception
lines as "dirty application log" — the matrix has been structurally incapable of producing
P3 since C5, not merely contaminated.

### R27bis (2026-08-07): §2(c) is DORMANT until D-3; the tombstone governs everything today

Candidate (i) ruled correct in full. §2(c)'s discipline requires deferral machinery that IS
the withdrawn F17 pair — neither removal site can honor the ordering without it (the
lifecycle TryDespawn is synchronous from any stage; Health.Destroy's end-of-frame survival
of a same-tick drain is a Unity coincidence, not a contract; moving DeathStateCommitSystem
across stages is determinism-visible and stays refused). **§2(c) lands at D-3 as one unit
with the F17 pair** — despawn execution moves into the commit-window discipline, ordered
after the drain, with R27 §4's ordering test in the same change; no executor half-implements
the ordering against the wrong mechanism before then. Until then §2(b)'s tombstone governs
Destroy, TryDespawn, and session unbind alike. Annex additions CONFIRMED with one boundary:
every field in the retired-victim GameEvents channel ({id, team, category, displayName}) is
sourced from the TOMBSTONE cached at unbind — never from a wire payload (candidate (a)'s
rejection intact). Retention at RollbackRetentionTicks(=MaxRollbackTicks=16), zero atoms,
both unbind sites write it. Riding instruction: the B1 matrix's dirty-log gate
(b1-latency-matrix.sh:207) proved itself by structurally refusing contaminated P3 evidence
since C5 — it is NOT to be loosened; the fix makes the log clean, the gate stays.
