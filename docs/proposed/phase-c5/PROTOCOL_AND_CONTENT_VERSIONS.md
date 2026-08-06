# C5 — protocol and content version implications

**Against:** working tree at `32b2318` (dirty), 2026-08-01.
**AMENDED 2026-08-06 against `951fec9`** per frontier ruling R21. C1-C4 have LANDED and
protocol v5 is FROZEN since this was written; every version number below moved, the ritual
changed shape, and §1.1 was re-derived. Amendments are marked **[R21]**.
**Anchors:** §C7 (the RNG algorithm is part of the protocol) · §C8 (content and protocol
compatibility, canonical serialization) · §C9 (*"a protocol schema changes without a version bump and
golden-vector update"* fails the build) · §C11 (stable type ID, entity policy) · §C13 (reason codes).
**Mechanism:** `Tools/check-simulation-boundary.sh` rules A2-003 … A2-007 and the tables under
`Tools/boundary/a2/`. **None of those files is modified by this directory** — this is the list of
what C5 will have to do to them, so the version work is planned rather than discovered at the gate.

---

## 0. The answer up front

| Version | Today | After C5 | Forced by |
|---|---|---|---|
| `SimulationProtocol.Version` (`SimulationPrimitives.cs`) | ~~`1`~~ **[R21] `5`** | ~~`2`~~ **[R21] `6`** | §1 — surface change, and §4's RNG stream reassignment. Four bumps landed between this document and today: v2 (C2+C3+C4 freeze), v3 (content-kind widening), v4 (scene-entity/collider identity), v5 (health replication). |
| `TarsiegeProtocol.Version` (`Runtime/Net/TarsiegeProtocol.cs:12`) | `= SimulationProtocol.Version` | follows automatically | It is an alias. Nothing to do. |
| `TarsiegeProtocol.TraceSchemaVersion` (`:15`) | `1` | **unchanged** | §6 — per-event versioning in `trace-events.tsv` is the mechanism; the constant is the schema-1 marker `analyze-b1.py` checks. |
| `DeterministicRng.AlgorithmVersion` | `1` | **unchanged** | §4 — C5 changes *which stream* a decision draws from, not the algorithm. |
| `SimulationContentHash` | — | **changes** | §3 — new `SimulationConfig` fields and the `destroyOnDeath` reclassification. |
| `protocol-history.tsv` | ~~1 row~~ **[R21] 5 rows** | ~~2 rows~~ **[R21] 6 rows** | §2 — append-only; the new row pins the new fingerprint and golden digest. |

**[R21] The deferral, ratified.** R17 makes A2-006 *designed-non-zero* for the length of the
bundle, with the bump taken once at the end. Its price is
[`FINGERPRINT_LEDGER.md`](FINGERPRINT_LEDGER.md): every milestone appends the fingerprint,
the surface diff and a licensing citation per line, and **one unexplained line is a STOP**.
The other seven A2 rules stay ZERO throughout, and the deferral never licenses a golden or
history edit mid-bundle.

**[R21] The ritual has a shape now.** When this was written there was no worked example; v5
supplied one. The v6 package is a staged, git-scoped, **self-refusing** apply script with a
freshness pin (`Tools/session/apply-v5-history.sh` is the template): it re-checks that the
tree is still what the reviewer approved, exits `2 "void"` if it moved, performs only the
deny-listed act, post-verifies, and prints a JSON verdict. **Goldens MOVE at v6** — the
`HealthState` layout and codec size change, so unlike history rows 3 and 4 this is not a
byte-identical-golden bump. It is v5's shape, not v4's.

**[R21] Owed renumber.** `docs/MULTIPLAYER_B2_D_EXECUTION_MAP.md` §5 shifts **+1 again**
(D-0 6 -> 7 ... D-9 12 -> 13) when v6 lands. That edit belongs in the v6 package, not in a
C5 code commit.

**One version bump, taken once, at the end of the bundle.** Not per file: a mid-bundle bump strands a
fingerprint row against a surface that keeps moving, and `protocol-history.tsv` is append-only, so
every intermediate row is permanent. Bump when the last C5 commit lands, and confirm with
`Tools/check-simulation-boundary.sh --print-fingerprint` before writing the row.

---

## 1. The A2-006 surface fingerprint

The surface is defined in `Tools/boundary/a2/protocol-history.tsv`'s header as:

> every compile-time constant in `Assets/Scripts/Simulation`, every protocol-visible enum member and
> its value, and `PlayerMovementState`'s field layout in declaration order, each with its §C6
> classification … ALSO covered: every network message … and `SimulationConfig`'s instance-field
> layout.

### 1.1 What C5 adds that the fingerprint **does** see

| Addition | Where | Kind |
|---|---|---|
| ~~`HealthState.CurrentSchemaVersion`, `HealthStateCodec.ByteSize`~~ **[R21] both EXIST (C3); C5 CHANGES them** — schema 1->2, ByteSize 11->27 (F21 merge, ruling R18) | `Simulation/HealthState.cs` | changed compile-time consts |
| `ProjectileState.CurrentSchemaVersion`, `ProjectileStateCodec.ByteSize` | `Simulation/ProjectileState.cs` | compile-time consts |
| `SplashTargetSet.DefaultCapacity`, `DamageOrdering.*` consts | `Simulation/DamageResolution.cs` | compile-time consts |
| ~~`ProjectileEventIdentity.ServerStreamTag`, `MaxOrdinalsPerAction`, `SpawnOrdinalBits`~~ **[R21] all three already landed as C4 surface** (`SimulationEventStream`, `CommittedEventProtocol.MaxOrdinalPerAction`, `ActionStreamId.StreamShift`). C5 adds only `LowMask` and `ProjectileSalt` | `Simulation/ProjectileEventIdentity.cs` | compile-time consts |
| ~~`ReplaySuppression`'s admission constants~~ **[R21] the file DIES** — all four layers are already enforced by landed C4 code; see [`REPLAY_SUPPRESSION_VERDICT.md`](REPLAY_SUPPRESSION_VERDICT.md) | — | none |
| New `SimulationConfig` fields (§3.1) | `SimulationPrimitives.cs` | instance-field layout — **explicitly in the surface**. **[R21] `SimulationConfig` is now SIX fields** (the 6th, `DistanceQuantumMillimetres`, landed at v2 with layout fingerprint `6b86c1a414fac313`); §3.1's arithmetic must be re-derived against six, not four |
| `SimRaycastQuery.Radius`, or the new `SimSphereCastQuery` | `SimulationCapabilities.cs:13-38` | new/changed struct — **see 1.2** |
| New `SimulationEffectLayer` / `SimStage` members, if any | — | **C5 adds none.** Stages 6 and 7 already exist; the four effect layers already exist. |

### 1.2 What the fingerprint does **not** see — a hole C5 creates

The layout clause names **`PlayerMovementState` only**. `Tools/boundary/a2/config.tsv` encodes that
as three single-valued keys:

```
movement_state_type       PlayerMovementState
movement_codec_type       PlayerMovementStateCodec
movement_codec_size_const ByteSize
```

So after C5:

- `HealthState`'s and `ProjectileState`'s **field layouts are outside the fingerprint**. A field can
  be reordered or retyped with no version bump and no gate failure.
- `codec-sizes.tsv`'s A2-006 arithmetic — *"the packed size of `PlayerMovementState`'s fields must
  equal `PlayerMovementStateCodec.ByteSize`"* — is not applied to the new codecs. A codec can drift
  from its struct silently.
- `golden/protocol-vectors.tsv` has vectors for the movement codec only.

That is the same shape of hole G2 found in the Roslyn gate: a rule that is *correct* and *narrower
than its purpose*. **C5 must widen `config.tsv` to a list, or it ships two unversioned protocol
structs.** The `.cs.proposed` codecs in `simulation/` are written to make that widening mechanical —
same `ByteSize` const name, same `Serialize`/`Deserialize` shape, same offset-guard throw as
`PlayerMovementStateCodec.cs:123-125`, so a list-valued key needs no per-type special casing.

This is a `Tools/` edit and therefore **out of scope for this directory**. It belongs in C5's bundle
as a lint-delta line, and it should be stated in the PR as *"A2-006 does not cover the two new state
structs until this lands"* rather than left implicit.

---

## 2. `protocol-history.tsv` — the new row

Append-only. One row, written **after** the last C5 commit:

```
2   <surface_fingerprint>   <golden_sha256>   <note>
```

Both values come from `Tools/check-simulation-boundary.sh --print-fingerprint`; neither is
hand-computed. The note must record, in the style of the version-1 row:

- `SimulationProtocol.Version 2`;
- `HealthState` schema 1 at `HealthStateCodec.ByteSize` bytes;
- `ProjectileState` schema 1 at `ProjectileStateCodec.ByteSize` bytes;
- the new `SimulationConfig` layout digest and the fields added (§3.1);
- **`RngStream.WeaponSpread` and `RngStream.Ai` now carry hitscan spread and flare seduction** —
  §C7's *"existing uses … are explicitly assigned"*, and the reason a client on version 1 computes
  different combat outcomes;
- `DeterministicRng.AlgorithmVersion` **unchanged at 1** — say so explicitly, because a reader
  seeing "RNG" in a protocol bump will otherwise assume the algorithm moved.

The three failure shapes the header describes apply exactly:

| Mistake | What the gate says |
|---|---|
| Change the surface, leave `Version` at 1 | the pair is not the last row, and no edit to this file can make it one |
| Bump to 2, leave the goldens alone | goldens are byte-identical across a schema change |
| Regenerate goldens without a surface change | goldens are frozen unless the schema moves |

---

## 3. `SimulationContentHash` — §C8

### 3.1 New `SimulationConfig` fields

`SimulationConfig` (`SimulationPrimitives.cs:187-212`) is frozen at match start and is part of the
content hash. C5 needs three values in it, and each must be there rather than a `const`, because §C8
requires *tuning* to be a content-compatibility fact and not a code fact:

| Field | Why it must be config, not const |
|---|---|
| `SplashResultLimit` | The §C6 declared result limit. Two peers disagreeing on it resolve different splash sets — a divergence with no proximate cause. |
| `SplashDistanceQuantum` | The §C6 ordering quantum. Different quanta produce different tie sets, so different damage order. C2 owns the *function* (`SimQueryOrdering.QuantizeDistance`); the *value* belongs here. |
| `LosDistanceQuantum` | Finding F18's mitigation depends on it; a mismatched value flips a 4× damage factor. |

Each addition changes `SimulationConfig`'s instance-field layout, which the version-1 history row
explicitly records as part of the surface (`SimulationConfig layout c7ba221535d2a906`). So §1 and §3
are one bump, not two.

### 3.2 `destroyOnDeath` becomes content

Under finding F17's recommended decision — keep the field, redefine it as the **despawn-on-commit
policy** — it becomes `[SimField(SimFieldClass.SimConfig)]` on `Health` and therefore §C8 content.
It is serialized on 12 prefabs; the values must be identical on both peers or one side leaves a
corpse the other despawned.

Note the direction: this makes an *existing* serialized value newly protocol-relevant. `A2-005`
(content manifest) covers `Assets/Resources/Data/**` definitions, and the `Health` component's
`destroyOnDeath` lives on **prefabs**, which is `A2-003`'s territory. Neither rule currently reads it.
See §5.

### 3.3 Weapon definitions — already covered, and unchanged

All 22 weapon defs are already in `content-manifest.tsv` at `2001`–`2022` with `schema_version 1`.
C5 changes **no serialized field** on `ProjectileWeaponDef`, `HitscanWeaponDef`, `BeamWeaponDef` or
`DeployableWeaponDef` — `damage`, `splashRadius`, `fuseSeconds`, `bounces`, `spreadDegrees`,
`flareSeductionChance` and the rest keep their names, types and values. **No `schema_version` bump on
any weapon row.** The one deletion is `DeployableWeaponDef._liveByOwner` (finding F12), which is
`[NonSerialized]` and therefore outside the manifest entirely.

That is worth stating plainly in the PR, because "C5 touched every weapon file" reads like a content
change and is not one.

---

## 4. §C7 — randomness

Two `UnityEngine.Random` uses, both named by §C7 itself (*"hitscan spread, homing-flare seduction"*):

| Site | Today | After | Stream |
|---|---|---|---|
| `HitscanWeaponDef.cs:78` | `UnityEngine.Random.insideUnitCircle` | seeded draw | `RngStream.WeaponSpread` |
| `HomingMissile.cs:152` | `Random.value` | derived roll | `RngStream.Ai` |

**The algorithm does not change.** `DeterministicRng` stays PCG-XSH-RR 64/32 at
`AlgorithmVersion = 1`. §C7's *"changing the RNG algorithm is a protocol and content version change"*
is therefore not the reason for the bump — but the *outcomes* change, so a version-1 client and a
version-2 server would disagree on every spread pattern and every seduction. That is a compatibility
break by any reasonable reading, and §C8's remedy is an explicit rejection at approval rather than
mysterious correction spam. Hence version 2.

**Seed derivation, stated so it is reviewable:**

| Draw | `entity` | `actionSequence` |
|---|---|---|
| Hitscan spread, pellet *i* | shooter | the firing command's sequence; pellets advance the **same** stream sequentially |
| Flare seduction | the missile | `ProjectileEventIdentity.PairSequence(missileEntity, flareEntity)` |

Both are **derived, never allocated** — a counter is not rollback-safe (finding F15). §C7's *"counters
are captured when a stream participates in prediction or replay"* is satisfied by
`DeterministicRngStreams`' existing `Capture`/`Restore` (`DeterministicRngStreams.cs:53-70`), which
already round-trips per `(stream, entity, action)` key. C5 adds no new capture mechanism.

---

## 5. Registry tables C5 must extend

All under `Tools/boundary/a2/`. **Out of scope for this directory**; listed so none is discovered at
the gate.

### 5.1 `reason-codes.tsv` — §C13

`event_duplicate_suppressed` already exists (category `event_dedup`, status `planned`) and covers the
retransmission half. Three codes are new, and they exist because §C5's four layers have four
different rules and one code cannot diagnose all of them:

| Proposed code | Category | Severity | Why it is not `event_duplicate_suppressed` |
|---|---|---|---|
| `effect_suppressed_replay` | `event_dedup` | info | A layer-3 effect skipped because `ExecutionMode == Replay`. Nothing arrived twice; this is the *replay* half of "at-most-once locally", and conflating the two is precisely what §C5 warns produces duplicate or lost kill feeds. |
| `cue_suppressed_already_played` | `event_dedup` | info | A layer-2b cue refused because it already played for this local action key. Never a duplicate delivery — the cue is local-only and never arrives at all. |
| `splash_result_overflow` | `state_hash` *(or a new `world_query` category)* | warning | The §C6 declared overflow occurred: more damageable entities in one blast than `SplashResultLimit`. A number that must be countable, because a splash silently resolving 32 of 40 targets looks exactly like correct behaviour. |

`splash_result_overflow` does not fit any of §C13's nine categories cleanly. The registry rule is that
every §C13 category must have **at least one** code, not that every code must be in a §C13 category —
`session` and `harness` are already non-§C13 categories in the file. Adding `world_query` as a third
non-§C13 category is the honest option; forcing it into `state_hash` is not.

### 5.2 `trace-events.tsv` — per-event schema versions

`committed_event_suppressed` already exists at `schema_version 1`, `status planned`, with required
fields `ev,event_id,reason,t`. Two observations:

- Its `reason` field must accept the three new codes above. That is a **cross-check**, not a bump —
  the file cross-references `reason-codes.tsv` in both directions, so a new code with
  `trace_event committed_event_suppressed` is enough.
- `splash_result_overflow` needs an event to ride on. It does not fit `committed_event_suppressed`
  (nothing was suppressed) or `state_hash_mismatch` (nothing mismatched). A new
  `world_query_overflow` event at `schema_version 1`, emitter `both`, is the smallest addition.

**`TarsiegeProtocol.TraceSchemaVersion` stays at `1`.** That constant is the schema-1 compatibility
marker `analyze-b1.py` checks on `session_start`; `trace-events.tsv`'s per-event column is the
mechanism, exactly as the file's own header says. Bumping the constant would invalidate every
archived B1 trace for an additive change.

### 5.3 `network-prefabs.tsv` + `Assets/DefaultNetworkPrefabs.asset` — A2-003, §C11

**Today the list has exactly one entry: `Player.prefab`, stable ID `7001`.**

§C11 requires a projectile to declare *"deterministic spawn **and** sparse correction state **and** a
reliable impact event"* — the canonical example in the contract text. So once C5 routes projectile
spawn through `IEntityLifecycle`, every projectile prefab needs:

- a row in `network-prefabs.tsv` with all eight policy values;
- a `NetworkEntityPolicyAuthoring` component carrying the same values, or A2-003 fails — the rule
  resolves the script's GUID from its `.meta` and compares the serialized values against the table;
- an entry in `Assets/DefaultNetworkPrefabs.asset`;
- a `NetworkPrefab`-kind row in `content-manifest.tsv`.

Plus finding F6's consequence: **homing and non-homing must be different `StableContentId`s.**
`ProjectileWeaponDef.cs:78-87` `AddComponent`s `HomingMissile` or `Projectile` onto a *pooled*
instance at rent time, so one prefab currently yields two different component sets depending on which
weapon last used that pooled object. Under a lifecycle service that must *"integrate pooling without
changing network identity"* (§C6), that is a latent identity bug, not a style problem.

**All of this is `Assets/` work and is explicitly outside this directory.** It is also the largest
un-estimated piece of C5, and it is worth deciding early whether projectiles become network prefabs
in C5 at all — §C11 conformance for a projectile could reasonably be Phase D, with C5 limited to the
deterministic-spawn *identity* (which `simulation/ProjectileEventIdentity.cs.proposed` provides
without any prefab change).

### 5.4 `bandwidth-budget.tsv` — §C11

Every entity policy's budget *"counts against the per-client total, so later content cannot silently
consume an unattributed shared budget."* If §5.3 happens, each projectile `entity_type` needs a row
with `allocation_events_per_s` — the events-per-second half is the meaningful one for a reliable
impact event, exactly as `message_type 2 HitConfirmedRpc` already records.

### 5.5 `codec-sizes.tsv` — A2-006 / A2-007

`SimTick` (a `ulong` wrapper) is the new type C5 puts in a codec. If it is not in this table, A2-006's
arithmetic on the new state structs **errors rather than assuming zero** — which is the correct,
fail-closed behaviour the file's header describes, and it will be the first failure a C5 implementer
sees after §1.2's widening.

---

## 6. What C5 must **not** version

| Thing | Why not |
|---|---|
| `SimStage` | Stages 6 (`ProjectilesAndCollisions`) and 7 (`DamageImpulseAndDeathState`) already exist. The enum is append-only and never renumbered; C5 appends nothing. |
| `SimulationEffectLayer` | All four §C5 layers already exist (`SimulationCapabilities.cs:132-138`). |
| `SimulationEventKey` | Already `(Source, Tick, ActionSequence, PerActionOrdinal)` (`:140-178`) — §C5's key, verbatim. C5 *uses* it and must not redesign it (execution map §C4: *"already defined, do not redesign"*). |
| `PlayerMovementState` / its codec / its goldens | Untouched. Its 77-byte layout and golden vectors stay byte-identical, and that is a **C5 acceptance check**: if the movement goldens move, C5 has touched something it does not own. |
| `DeterministicRng.AlgorithmVersion` | §4. |
| `TarsiegeProtocol.TraceSchemaVersion` | §5.2. |

---

## 7. The version-bump checklist, in order

```bash
# 1. All C5 code landed; both gates green at the pre-bump surface.
Tools/boundary/boundary check
Tools/check-simulation-boundary.sh                       # A2-006 now FAILS: surface moved, version did not

# 2. Read the new surface. Do not hand-compute either value.
Tools/check-simulation-boundary.sh --print-surface
Tools/check-simulation-boundary.sh --print-fingerprint

# 3. Bump SimulationProtocol.Version 1 -> 2   (SimulationPrimitives.cs:216)
# 4. Regenerate golden/protocol-vectors.tsv   (movement rows must be byte-identical; only new rows appear)
# 5. Append ONE row to protocol-history.tsv with the printed pair and the §2 note.

Tools/check-simulation-boundary.sh                       # A2-006 green
Tools/boundary/boundary check                            # at or below baseline
```

Step 4's invariant is the one worth watching: **the `PlayerMovementState` rows in
`protocol-vectors.tsv` must not change.** If they do, C5 has modified movement state, which it does
not own, and the bump is hiding it.
