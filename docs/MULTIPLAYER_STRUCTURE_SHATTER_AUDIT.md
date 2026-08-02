# `StructureShatter` — multiplayer durability audit

**Subject:** `Assets/Scripts/Runtime/Base/StructureShatter.cs` (366 lines, untracked, added 2026-08-01
20:55).
**Audited against:** `MULTIPLAYER_DESIGN.md` §C3, §C5, §C6, §C9 (also §C1, §C11, §C12, §C14) and
Phase C of `MULTIPLAYER_PLAN.md`.
**Tree:** `master` @ `32b2318`, working tree dirty (~100 modified, StructureShatter untracked).
**Scope of this document:** analysis and patch instructions only. Nothing under `Assets/`, `Tools/`,
`.github/`, or `Artifacts/` was modified, and no existing doc was edited. The one command run against
the repository was the read-only `Tools/boundary/boundary check`.

---

## 1. Verdict

The feature is worth keeping and the file is filed in the wrong place. The doc comment's claim —
"This is PRESENTATION ONLY and deliberately carries no networking" — is the right intent, is *nearly*
true today, and is not enforced by anything. The §C9 gate is red because the file sits in
`Runtime/Base/**`, which `Tools/boundary/boundary.json` classes as **simulation**.

Reproduced:

```
$ Tools/boundary/boundary check
  167 files scanned · semantic model from UnityEngine modules + Library/ScriptAssemblies
  SIM001   Wall-clock time in simulation              33      77       76
  SIM003   Direct Instantiate/Destroy in simulat…      9      17       13

  REGRESSION — 5 finding(s) above baseline:
    Assets/Scripts/Runtime/Base/StructureShatter.cs
      SIM003: 4 found, 0 allowed   (lines 274, 275, 276, 291)
      SIM001: 1 found, 0 allowed   (line 308)
```

All five findings are **role artifacts, not §C6 violations**:

| Line | Call | What §C6 forbids | What this actually is |
|---|---|---|---|
| 274 | `Object.Destroy(mr)` | entity despawn without a lifecycle service | removing a `MeshRenderer` component |
| 275 | `Object.Destroy(mf)` | ditto | removing a `MeshFilter` component |
| 276 | `Object.Destroy(p.bakedMesh)` | ditto | freeing a runtime-generated `Mesh` asset |
| 291 | `Destroy(p.body)` | ditto | removing a `Rigidbody` component |
| 308 | `Time.deltaTime` | frame-rate-dependent simulation | pacing a cosmetic lerp |

`Tools/boundary/README.md` states this limitation in writing: *"`SIM003` cannot see intent. Tearing
down a pooled effect and spawning a replicated entity look identical at this level; the rule flags
both."* No entity is created or destroyed anywhere in this file. **The correct fix is the
classification, not the code.**

But reclassifying only converts a red gate into a *silent* one unless the presentation claim is made
true, and today it is true by accident of asset authoring rather than by construction. Four
substantive defects (§4) must land with the move, or the move is a false statement about the
codebase. That bundle is still small — roughly 60 lines in one file, no new types, no new assembly.

---

## 2. What the feature does (preserved verbatim in intent)

Progressive part-shedding driven by health fraction. As a multi-part structure loses health it sheds
outer plating first, then rings, then rotators; repair flies every piece home. Stages are either
hand-authored (`ApplyShieldGeneratorDefaults`, `StructureShatter.cs:351`) or derived from geometry
(`AutoStage`, `:124`). Detach impulses come from an integer hash (`Hash01`, `:334`) rather than
`Random`, so every client launches debris along the same initial vector. Rigged parts are baked to
static geometry at the moment of detachment (`FreezeSkinning`, `:250`) so a 104-bone turret can shed
parts at all.

**Every one of these behaviours survives the migration below.** Nothing in §4 or §5 removes shedding,
reassembly, auto-staging, skinned-mesh baking, or the authored shield-generator order.

Current wiring: **none**. `rg` over the tree finds no reference to the type and no asset referencing
its GUID (`568944bab18414ceba1915da02764440`) other than its own `.meta`. `BaseStructureForge`
produces `ShieldGenerator.prefab` from the FBX with materials only — no `Health`, no colliders, no
`StructureShatter`. The component is authored and not yet attached to anything, which is the cheapest
possible moment to fix it.

---

## 3. Behaviour classification (§C5 layers, §C6 field classes)

This is the table the rest of the document is derived from. Each row states which of the four §C5
layers the behaviour belongs to, and — where it holds state — its §C6 field class.

| # | Behaviour | Code | §C5 layer | §C6 class |
|---|---|---|---|---|
| 1 | Health fraction crossing `stage.detachAt` | `OnHealthChanged:196-208` | **1 — deterministic mutation**, but *owned by `Health`, not by this component* | reads `Health.Current` (`SimState`) |
| 2 | `Piece.detached` — "part N is off" | `Piece.detached:76` | consequence of layer 1 | **`DerivedCache`** — a pure function of health fraction; never captured, never replicated, recomputed on restore |
| 3 | Detach *cue*: launch impulse, angular velocity, debris flight | `Detach:210-238` | **2b — speculative local cue**. Played at most once, never replayed, never re-fired on confirmation | `Presentation` |
| 4 | Debris rigidbody and its trajectory | `Detach:217-237` | **2b, not 2a.** It carries no prediction key, is never merged with an authoritative version, and cannot be cancelled once seen | `Presentation` |
| 5 | Skinned-mesh bake, `MeshFilter`/`MeshRenderer` add and destroy | `FreezeSkinning:250`, `RestoreSkinning:268` | presentation resource lifecycle — **not** §C6 entity lifecycle | `Presentation` |
| 6 | Reassembly lerp and `Time.deltaTime` | `Update:299-330` | presentation, frame-paced | `Presentation` (`returnT` is `Presentation`) |
| 7 | Reparenting a piece out of the structure hierarchy | `Detach:215` | **the one genuinely simulation-visible mutation** — see §4.1 | would be `SimState` if the piece carried a collider |
| 8 | `stages` derived at runtime from renderer bounds | `AutoStage:124-164` | **would be `SimConfig`** if it ever affected gameplay. Today `Presentation`, and therefore excluded from `SimulationContentHash` (§C8) | `SimConfig` if promoted |
| 9 | Structure despawn while pieces are detached | `Health.cs:97` → this component dies | **3 — committed effect**, owned by `Health`/the future lifecycle service. This component must not leak past it | lifecycle |

**Nothing here is a §C5 layer 2a reversible predicted artifact,** and nothing should become one. A
predicted artifact exists to be merged with or cancelled by an authoritative twin; debris has no
authoritative twin and must never acquire one. §C12: *"Cosmetic debris, trails, and decals are never
network objects."*

**Nothing here is a §C6 entity lifecycle event.** Row 5 destroys components and a generated mesh; row
4 adds a `Rigidbody`. No `GameObject` is created or destroyed by this file. The pieces already exist
as authored children of the structure prefab.

---

## 4. Findings

Ordered by consequence. Each is reproducible from the code as it stands.

### 4.1 The presentation classification is inherited from asset authoring, not asserted — HIGH

`Detach:215` unparents the piece and `:217-221` gives it a live `Rigidbody`. Whether that is
presentation depends entirely on whether the piece carries a `Collider`, and the component never
looks.

Verified for today's assets: `BaseStructureForge.Import` never sets `ModelImporter.addCollider`, and
`Generator.prefab` carries exactly one collider — a `BoxCollider` on the root
(`PrefabForge.cs:1713`), with children `Core` and `Trim` collider-free. So today the debris is not a
physics blocker.

The moment anyone adds per-part colliders — the obvious next step for a destructible structure, so
you can shoot individual plates — the identical code becomes a simulation mutation with no diff to
this file and no gate to catch it:

- a detached plate becomes a dynamic collider in the shared default scene, so it blocks shots
  (`GameLayers.ProjectileHitMask` includes `BaseObject`), blocks the player capsule, and lands
  permanently on the terrain;
- it is an undeclared §C6 dynamic collider class ("Deployables, doors, force fields — declared per
  entity policy"), so owner prediction and server authority disagree about the world;
- it diverges immediately, because PhysX gives no cross-process guarantee (§C10) and each client
  integrates at its own frame rate, so the divergence is not bounded by anything.

**A component that claims to be presentation-only must enforce that claim itself.** Fix in §5.2.

### 4.2 Debris has no bounded lifetime and leaks past structure death — HIGH

Two paths, both real today:

*Falling forever.* Because the shed parts carry no colliders (4.1), the detached `Rigidbody` has
gravity and nothing to hit. It accelerates indefinitely, never sleeps, and is never destroyed. Every
shed part is a permanent physics body.

*Orphaned on death.* `Health.ApplyDamage` fires `Changed` (`Health.cs:87`) *before* `Destroy(gameObject)`
(`:97`). On a `destroyOnDeath = true` structure, the final damage event detaches the remaining pieces —
unparenting them to scene root — and the structure is then destroyed, taking `StructureShatter` and its
`_pieces` list with it. The debris has no owner, no lifetime, and no path back. `MatchWorldReset` cannot
reclaim it either: it iterates `RegistryOf<Health>` and debris has no `Health`.

`p.bakedMesh` leaks with them. `RestoreSkinning:276` is the only `Destroy` for it, and it only runs on
repair.

This fails §C14 item 8 ("How does it spawn, despawn, pool, reconnect, survive scene changes?") and the
local-only clause "reconnect and scene teardown leave no static state behind" — no statics, but scene
teardown behaviour is simply undefined. Fix in §5.3.

### 4.3 The seed pass replays the cue instead of applying the state — HIGH

`OnEnable:102` calls `OnHealthChanged(health.Current, health.maxHealth)` to avoid presenting a pristine
structure that is actually at 20% health. Correct instinct, wrong mechanism: that call goes down the
full `Detach` path, so every already-shed piece is *launched* with a fresh impulse.

A late joiner therefore watches a generator that has been at 20% for ten minutes suddenly fling its
plating across the base. Same on any re-enable, and same after any future scene-streaming activation.

§C5 draws exactly this line: a state is re-derived, a 2b cue is *"keyed to a local action, played at
most once, never replayed during rollback, never repeated on confirmation."* The doc comment's claim
that "a late joiner reaches the correct visual state the first time Health reports a value" is true of
the classification and false of the presentation. Fix in §5.4.

### 4.4 A health correction produces a detach/reattach storm — HIGH

The threshold test at `:203` has no hysteresis and no confirmation gate:

```csharp
bool shouldBeOff = f <= p.stage.detachAt;
if (shouldBeOff && !p.detached) Detach(...);
else if (!shouldBeOff && p.detached) BeginReturn(p);
```

`Health.Changed` is a raw mutation notification, fired by `ApplyDamage`, `Repair`, and `SetHealth`
alike. Under Phase D reconciliation, a corrected health value crosses a threshold in both directions
within a few ticks, and each crossing costs a `BakeMesh`, an `AddComponent<Rigidbody>`, two
`AddComponent` calls, and four `Destroy` calls — plus a visible pop.

§C5 names this directly: *"Mutation notifications (`Health.Changed`; `EnergyPool.Changed`, which fires
on every mutation) must be suppressible, or presentation subscribes to a post-confirmation channel
instead."* Phase C will give `Health` a state adapter, and `Restore` will set `Current`; if it raises
`Changed`, every rollback replays every detach.

There is a concrete latent bug in the same path. `BeginReturn:291` calls `Destroy(p.body)`, which is
deferred to end of frame. If health drops again before that frame ends, `Detach:217` finds the doomed
body via `GetComponent<Rigidbody>()`, sets `isKinematic = false` on it, and stores it in `p.body`. At
end of frame the body is destroyed. The piece is left `detached = true`, `returnT = 0`, no rigidbody,
no collider — **frozen in mid-air forever**, invisible to both the `Update` loop and any future
`BeginReturn`. Fix in §5.5.

### 4.5 `AutoStage` sheds every part on a two-part structure — MEDIUM

`:147`:

```csharp
int shed = Mathf.Max(1, Mathf.RoundToInt(scored.Count * (1f - keepCoreFraction)));
```

With `keepCoreFraction = 0.25` and `scored.Count == 2`: `RoundToInt(1.5) == 2` (banker's rounding to
even), so `shed == 2` and **nothing is kept**. `Generator.prefab` has exactly two child renderers
(`Core`, `Trim`), so the shipped generator would become fully invisible at low health.

That contradicts the method's own documented guarantee at `:120-122` — *"The largest, most central
`keepCoreFraction` never sheds, which guarantees a silhouette survives at 0 health — the
disabled-repairable pattern Health already documents depends on the object still being there"* — and
it breaks that pattern in practice: the root `BoxCollider` survives so the generator is still
shootable, but there is nothing to see and nothing to aim at. Fix in §5.6.

### 4.6 `AutoStage` can order parts differently on different clients — MEDIUM

The scoring at `:139-142` reads `Renderer.bounds`, a **world-space AABB derived from the current
pose**. `BaseStructureForge.ForgeShieldGenerator` imports with `importAnimation: true`, so on an
animated structure the pose at `Awake` differs between machines and the resulting sort order can
differ. `List<T>.Sort` is an unstable introsort, so near-ties are not protected either.

Consequence: part X detaches at 0.46 on one client and 0.34 on another. Cosmetic today; the moment
stages influence anything gameplay-visible it is a §C8 content mismatch that the content hash cannot
see, because runtime-derived stages are not content. Fix in §5.7.

### 4.7 The component is not inert on a dedicated server — MEDIUM

There is no authority or role gate anywhere in the file. On a dedicated server every structure would
run `BakeMesh` (`:256`), add a `Rigidbody` per shed part, and integrate all of them — at the exact
moment combat is heaviest, against a **≤ 8 ms p95 / ≤ 12 ms p99 server frame budget at 64 players**
(`MULTIPLAYER_PLAN.md`). Eight structures × ~20 parts is ~160 unnecessary dynamic bodies.

§C14's local-only clause is explicit: *"it is stripped or provably inert on the dedicated server."*
Note that `Tools/b1-latency-matrix.sh` launches the **player** binary with `-role=server`, so a
compile-time `#if UNITY_SERVER` guard alone would not cover the harness the evidence is collected on.
Fix in §5.8.

### 4.8 Identity is a name substring — LOW (today), blocking if ever promoted

`Collect:176` matches with `t.name.Contains(s.partName)`. §C8: *"Identity is never a path, a name, or
an incidental prefab hash. Stable IDs are explicit and registered."* Acceptable while the component is
local-only and its stages are outside the content hash; **it is a hard blocker** on any promotion of
stages to `SimConfig`. `AutoStage:155` already half-acknowledges this by writing the exact object name
to defeat prefix collisions. Recorded, not fixed here.

### 4.9 Runtime console noise — LOW

`AutoStage:162` logs once per structure at `Awake`; `Collect:190` raises a `Debug.LogWarning` for a
misconfigured structure. §C9's clean-console rule is *"zero unexpected errors or exceptions, plus an
allowlisted and count-bounded warning baseline. New warning text, or a count above baseline, fails the
run."*

Stated precisely, because it is easy to overclaim: A2-008 classifies lines with
`evidence_warning_pattern = (warning CS[0-9]+|\[Warning\]|\[Warn\]|WARNING:)`, and a bare
`Debug.LogWarning` body may match none of those — in which case it is classified as neither and passes
silently rather than failing. Either way a per-structure authoring error belongs in editor validation,
not in the shipping console. Fix in §5.9.

### 4.10 The determinism claim is narrower than the comment says — LOW

`:18-22` says the hashed impulses mean "every client produces the same debris without a byte of sync
traffic." Only the *initial* velocity is shared. Everything after tick zero is per-client PhysX
integration at a per-client frame rate against per-client dynamic neighbours, which §C10 explicitly
declines to promise. The conclusion (no sync traffic needed) is right; the reason is "debris is
cosmetic and nobody compares it", not "it matches". Worth correcting in the comment so a later reader
does not build on the stronger claim.

---

## 5. Migration

Two stages. **§5.1–§5.9 is the interim fix and lands as one commit** — it restores the gate, makes the
presentation classification true, and fixes the four defects that would otherwise become someone
else's netcode bug. **§5.10 is the Phase C target** and depends on machinery that does not exist yet.

Nothing in §5.1–§5.9 is disposable: every line of it is also present in the §5.10 shape.

### 5.1 Move the file — this is what restores the gate

```bash
mv Assets/Scripts/Runtime/Base/StructureShatter.cs      Assets/Scripts/Runtime/Presentation/
mv Assets/Scripts/Runtime/Base/StructureShatter.cs.meta Assets/Scripts/Runtime/Presentation/
git add Assets/Scripts/Runtime/Presentation/StructureShatter.cs{,.meta}
```

`git mv` will fail — the file is untracked. Move the `.meta` with it; the GUID is preserved, so any
future asset reference is unaffected.

- **No code change.** `Runtime/Presentation/ImpactPresentation.cs` already uses `namespace Tarsiege`,
  so the namespace is unchanged and nothing recompiles differently.
- **No `boundary.json` change.** `Assets/Scripts/Runtime/Presentation/**` is already a presentation
  pattern; `SIM001`/`SIM003` have `appliesTo: ["simulation"]`, so a presentation file records no
  findings at all.
- **No `baseline.json` change.** The file has no baseline entry, so 0 found against 0 allowed passes.

Expected after the move:

```
$ Tools/boundary/boundary check
  SIM001 ... 32  76  76
  SIM003 ...  8  13  13
  No regression against baseline (144 recorded).
```

**Why this and not the alternatives:**

| Option | Verdict |
|---|---|
| `boundary baseline --update` | **Wrong.** The baseline is debt recorded *before the rule existed*; `Tools/boundary/README.md` scopes that argument explicitly ("It is not transferable"). This is code written after. Grandfathering it makes the ratchet advisory. |
| Add a `boundary.json` exemption | **Wrong shape.** Exemptions are "permanent reasoned carve-outs"; the reason here would be "the file is in the wrong directory", which is a fact to fix, not to argue for. |
| Reclassify `Runtime/Base/**` as presentation | **Wrong.** `Generator`, `PowerNetwork`, `ForceField`, `PulseSensor`, `InventoryStation` are simulation. |
| Add `Runtime/Base/StructureShatter.cs` to the presentation patterns, leave the file put | **Defensible but worse.** Precedent exists (`Runtime/Core/FxAutoReturn.cs` is carved out by filename), and it is the zero-move fallback if §6's concurrency risk materialises. But §C1 splits `Tarsiege.Presentation` into its own assembly, and directory *is* assembly at that point — a presentation file parked in `Runtime/Base/` becomes an assembly-split blocker, and per-file carve-outs accumulate into a second, informal role table. |

`RepairableSwitch.cs` is the instructive contrast and stays where it is: it does presentation work
(tint, sparks, `Instantiate`/`Destroy` — its 2 baselined SIM003) **and** simulation work (it disables
`TurretBrain`, `InventoryStation`, `VehicleStation`, `PulseSensor` on death). It is genuinely mixed and
cannot move until it is split. `StructureShatter`, once §5.2 and §5.8 land, is not mixed.

### 5.2 Assert the presentation claim: neutralise piece colliders (fixes 4.1)

`StructureShatter.Piece` — add:

```csharp
public Collider[] colliders;      // cached at Collect
public bool[] colliderWasEnabled; // restored on reattach
```

`Collect:178-186` — populate when building each `Piece`:

```csharp
colliders = t.GetComponents<Collider>(),
```

and size `colliderWasEnabled` to match.

`Detach:214` — immediately after `FreezeSkinning(p)` and **before** `p.tf.SetParent(null, true)`:

```csharp
for (int c = 0; c < p.colliders.Length; c++)
{
    if (p.colliders[c] == null) continue;
    p.colliderWasEnabled[c] = p.colliders[c].enabled;
    p.colliders[c].enabled = false;
}
```

`BeginReturn:284` — restore from `colliderWasEnabled` before the flight home begins.

Use `GetComponents`, not `GetComponentsInChildren`: a piece's own descendants travel with it and must
be neutralised too, so if any shed part is itself a subtree, widen to `GetComponentsInChildren<Collider>(true)`
and keep the same enable/restore bookkeeping.

This is a **no-op against today's assets** (verified: shed parts carry no colliders) and a permanent
guarantee afterwards. It converts an asset-authoring assumption into a component-enforced invariant,
which is the whole point of §4.1.

### 5.3 Bound the debris lifetime (fixes 4.2)

New serialized field, next to `reassembleSeconds:60`:

```csharp
[Tooltip("Seconds a detached piece is visible as debris before it is reclaimed. " +
         "Bounds the physics cost and guarantees nothing outlives the structure.")]
public float debrisSeconds = 6f;
```

New `Piece` field: `public float debrisT;` — set to `0f` in `Detach`, accumulated in the reassembly
step (§5.5).

New method:

```csharp
/// <summary>
/// Ends the debris CUE without changing the piece's STATE. The piece stays classified
/// detached — a pure function of health fraction — but stops being a physics body and
/// stops being an orphan: it returns to the hierarchy, hidden. Repair then re-shows it
/// instead of flying it home, which is also what a late joiner sees (§5.4).
/// </summary>
void ReclaimDebris(Piece p)
```

which, in order: destroys `p.body` (guarded), calls `RestoreSkinning(p)` so `p.bakedMesh` is freed,
reparents to `p.parent` and restores `localPos`/`localRot`, then disables every `Renderer` on the piece
and records that it did so. `BeginReturn` re-enables them.

Consequences, all of them wanted:

- no rigidbody falls forever;
- the piece is a child again, so `Health.destroyOnDeath` destroys it with the structure — the orphan
  path in 4.2 is closed structurally rather than by a cleanup pass;
- `p.bakedMesh` is freed on the debris timer instead of only on repair;
- `MatchWorldReset` keeps working unchanged: its `Health.Repair` still raises `Changed`, `BeginReturn`
  still runs, and it now re-shows a hidden piece rather than flying a body home.

### 5.4 Separate cue from state (fixes 4.3, and is the seam everything else hangs on)

Replace `OnHealthChanged:196` with an explicit two-argument evaluator:

```csharp
void OnHealthChanged(float current, float max) => Evaluate(current, max, playCues: true);

/// <summary>
/// Applies the §C5 layer-1 consequence (which pieces are off) always, and the §C5 layer-2b
/// cue (the launch, the debris, the flight home) only when this peer both owns presentation
/// and is seeing the transition happen for the first time. Seeding, late join and — when
/// Phase C arrives — replay all take playCues:false.
/// </summary>
void Evaluate(float current, float max, bool playCues)
{
    float f = max > 0f ? Mathf.Clamp01(current / max) : 0f;
    for (int i = 0; i < _pieces.Count; i++)
    {
        Piece p = _pieces[i];
        bool shouldBeOff = f <= p.stage.detachAt;
        if (shouldBeOff == p.detached) continue;

        if (shouldBeOff)
        {
            if (playCues && OwnsPresentation) Detach(p, i, p.stage.detachAt - f);
            else ApplyDetachedState(p);       // hidden, reparented, no body, no bake
        }
        else
        {
            if (playCues && OwnsPresentation) BeginReturn(p);
            else ApplyAttachedState(p);       // visible, home, no flight
        }
    }
}
```

`ApplyDetachedState(p)` sets `p.detached = true`, disables the piece's renderers, and does nothing
else — no `SetParent`, no `BakeMesh`, no `Rigidbody`, no impulse. `ApplyAttachedState(p)` is its
inverse. Both are idempotent.

`OnEnable:102` becomes:

```csharp
Evaluate(health.Current, health.maxHealth, playCues: false);
```

This single predicate is the seam that serves **four** requirements at once, which is why it is worth
introducing now rather than later: late-join correctness (4.3), server inertness (4.7, via
`OwnsPresentation`), replay suppression when Phase C lands (§5.10), and the §C5 layer boundary made
legible in the code rather than in a comment.

### 5.5 Make reassembly steppable and fix the mid-air freeze (fixes 4.4's latent bug, isolates 4.5's `Time.deltaTime`)

Split `Update:299`:

```csharp
void Update() => StepReassembly(Time.deltaTime);

/// <summary>
/// Advances the return lerp and the debris timer by <paramref name="deltaTime"/>. Public and
/// dt-taking for the same reason PlayerMotor.Tick is: the caller supplies the clock, so an
/// EditMode test can drive it and the wall-clock read stays in the one-line adapter above.
/// </summary>
public void StepReassembly(float deltaTime)
```

The body is today's loop, plus: advance `debrisT` for pieces with `p.detached && p.body != null` and
call `ReclaimDebris(p)` past `debrisSeconds`.

`Detach:217` — replace `GetComponent<Rigidbody>()` with an explicit reuse of `p.body` when it is still
live, and otherwise `AddComponent`. Never adopt a body found by `GetComponent` after a `Destroy` has
been issued against it:

```csharp
Rigidbody rb = p.body;                       // may be fake-null if Destroy already ran
if (rb == null) rb = p.tf.gameObject.AddComponent<Rigidbody>();
```

Then in `BeginReturn:286-293`, null `p.body` **before** issuing the `Destroy`, so a same-frame
`Detach` cannot adopt the doomed instance:

```csharp
if (p.body != null)
{
    Rigidbody doomed = p.body;
    p.body = null;
    doomed.isKinematic = true;
    Destroy(doomed);
}
```

That closes the "frozen in mid-air forever" path. `Time.deltaTime` moves to line 1 of `Update` and
stays there; it does not need removing, because a presentation component is where wall-clock belongs
(`boundary.json`: *"presentation — reads state and draws it, owns nothing; wall-clock and effects are
fine"*).

### 5.6 Keep a core (fixes 4.5)

`AutoStage:147`:

```csharp
// Clamp, not Max: with two parts, RoundToInt(2 * 0.75) is 2 and the structure would shed
// everything — including on Generator.prefab, which has exactly two child renderers.
int shed = Mathf.Clamp(Mathf.RoundToInt(scored.Count * (1f - keepCoreFraction)),
                       1, Mathf.Max(1, scored.Count - 1));
```

### 5.7 Make the derived order machine-independent (fixes 4.6)

Two changes in `AutoStage`:

- score from `Renderer.localBounds` (mesh-space, pose-independent) transformed by the piece's
  **bind/rest** transform rather than `Renderer.bounds` at `:139-142`; failing that, score from
  `sharedMesh.bounds` and `transform.localPosition`. Either removes the animated-pose dependency.
- give `Sort:146` a total order so unstable introsort cannot decide near-ties differently:

```csharp
scored.Sort((a, b) =>
{
    int byScore = b.Key.CompareTo(a.Key);
    return byScore != 0 ? byScore
        : string.CompareOrdinal(a.Value.gameObject.name, b.Value.gameObject.name);
});
```

Ordinal, not culture-aware: `CompareTo` on strings is culture-sensitive and is precisely the
platform-dependent comparison §C7 rules out for anything reproducible.

### 5.8 Be inert where presentation is not owned (fixes 4.7)

Add, using the existing Runtime-side seam — `SessionControl` lives in `Runtime/Net`, needs no
`Tarsiege.Networking` reference, and is the same shape `IMatchAuthority` uses:

```csharp
/// <summary>
/// §C11: a dedicated server does not own presentation. Runtime must not reference NGO
/// (§C1), so the role comes from the SessionControl seam the networking assembly installs.
/// The compile-time guard covers the UNITY_SERVER player; the runtime check covers
/// Tools/b1-latency-matrix.sh, which runs the ordinary player binary with -role=server.
/// </summary>
static bool OwnsPresentation
{
    get
    {
#if UNITY_SERVER
        return false;
#else
        return SessionControl.Role != SessionRoleKind.Server;
#endif
    }
}
```

Consumed by `Evaluate` (§5.4) and as the first line of `StepReassembly`. Because it gates only the cue
and never the state, a role change mid-session degrades correctly: a server still classifies pieces as
shed, it just never bakes, never adds a body, and never integrates one.

`GameBootstrap.Start:63` is the precedent for the `#if UNITY_SERVER` half.

### 5.9 Move authoring diagnostics out of the runtime console (fixes 4.9)

`AutoStage:162` — wrap the informational log in `#if UNITY_EDITOR`.
`Collect:190` — same, and add the equivalent assertion to `SmokeRunner` (which already walks the scene
and collects `Failures`) so a structure whose part names stopped matching fails the smoke gate loudly
instead of whispering once per instance at runtime. Do not add a row to
`Tools/boundary/a2/evidence-baseline.tsv` for it: that file's own header says *"Fix the call sites and
lower this number; do not raise it."*

Also correct the comment at `:18-22` per finding 4.10 — the impulses are shared, the trajectories are
not, and the reason no sync is needed is that debris is cosmetic.

### 5.10 The Phase C target

Once Phase C's committed-event and lifecycle paths exist — `MULTIPLAYER_PLAN.md` sequences them
**before** migrating death behaviour, for the reason §C5 gives: *"Restoring a float health value
cannot resurrect a destroyed object"* — three things change and nothing else:

1. **`Health` gains an `IComponentStateAdapter`** (§C6 typed adapters). Its `Restore` **must not raise
   `Changed`**. Add a suppression scope on `Health` mirroring `GameEvents.SuppressNotifications`
   (`GameEvents.cs:96`), which `MatchWorldReset.Run` already uses for exactly this class of problem, and
   wrap the restore path in it. Without this, every rollback replays every detach (4.4).
2. **`StructureShatter` binds to a post-confirmation channel**, not to the raw mutation. §C5: *"Mutation
   notifications must be suppressible, or presentation subscribes to a post-confirmation channel
   instead."* Concretely: `Health` exposes `ConfirmedChanged`, raised by the commit adapter at §C3
   stage `commit confirmed effects` (`SimStage.CommitConfirmedEffects = 11`), and `OnEnable:98`
   subscribes to that. `Changed` stays the layer-1 mutation notification for anything that genuinely
   wants every mutation.
3. **`Evaluate(..., playCues:)` takes `!context.IsReplay` from the commit adapter** rather than a bare
   `true`. `SimContext.IsReplay` already exists (`SimulationCapabilities.cs:264`). This is why §5.4 is
   worth doing now: the seam is already the right shape, and Phase C only supplies a better argument.

**Explicitly out of scope, permanently:** debris does not route through `IEntityLifecycle`, does not
receive an `EntityId` or a `PredictionId`, does not appear in `DefaultNetworkPrefabs.asset`, and does
not get an entity policy row in `Tools/boundary/a2/network-prefabs.tsv`. §C12: cosmetic debris is never
a network object.

**The one thing that would change all of this:** if per-part damage is ever wanted — shoot a specific
plate off — the piece becomes a simulation entity with a stable content ID, an entity policy, and a
declared §C6 dynamic collider class, and `StructureShatter` becomes the presentation half of a
two-component pair. That is a new feature with a §C14 review of its own, not an extension of this one,
and finding 4.8 (name-substring identity) is its first blocker.

---

## 6. §C14 Definition of Done

`StructureShatter` is **Local-only**. §C14 is clear that this is not a blanket exemption: items 1–3
plus the five local-only clauses are answered here, and the remainder is marked not-applicable only
after them. Answers describe the state **after §5.1–§5.9**; where they differ today, that is stated.

**The five local-only clauses**

| Clause | Answer |
|---|---|
| Cannot mutate or query authoritative state except through read-only presentation views | ✅ after §5.2. Today: **conditional** — see 4.1. It reads `Health.Current` read-only and writes nothing back. |
| Stripped or provably inert on the dedicated server | ✅ after §5.8. Today: ❌ (4.7). Proven by the PlayMode test in §7. |
| Assets excluded from `SimulationContentHash` | ✅. No ScriptableObject, no entry in `Tools/boundary/a2/content-manifest.tsv`, and none required while `stages` stay presentation. A2-005 would demand one on promotion (4.8). |
| No network lifecycle, zero bandwidth | ✅. No `NetworkBehaviour`, no `NetworkVariable`, no RPC, not in `DefaultNetworkPrefabs.asset`. |
| Reconnect and scene teardown leave no static state behind | ✅ after §5.3. No statics exist (nothing for `StaticResetTests` to catch), but today detached pieces outlive their structure (4.2). |

**Items 1–3**

1. **Who is authoritative?** `Health`, server-side. This component is authoritative over nothing.
2. **Which clock advances it?** The render frame, via `Time.deltaTime` at `Update` (§5.5). Deliberate:
   the reassembly lerp is presentation and must be smooth, not tick-quantized.
3. **Predicted / interpolated / server-only / deterministic-spawned / local-only?** **Local-only.**

**Items 4–15**

4. **Captured / restored / hashed / replicated / late-joined?** None. `Piece.detached` is
   `DerivedCache` — recomputed from health fraction on the next `Evaluate`. Late join is covered by the
   `playCues:false` seed (§5.4).
5. **Immutable configuration?** `stages`, `keepCoreFraction`, `firstDetachAt`, `lastDetachAt`,
   `reassembleSeconds`, `debrisSeconds` — all presentation, all outside the content manifest (§C8).
6. **Which commands cause it?** None. It observes a health value; no command reaches it.
7. **Randomness?** `Hash01` (`:334`) — a pure integer hash, no `UnityEngine.Random`, no `System.Random`,
   no `GetHashCode`, no string hashing. Compliant with §C7's algorithm clause. §7 pins it with a golden
   vector.
8. **Spawn / despawn / pool / reconnect / scene change?** No entity lifecycle. Debris is bounded by
   `debrisSeconds` and reparented on reclaim, so it cannot outlive the structure (§5.3).
9. **Reversible vs committed?** See the §3 table. Nothing here is a committed effect; the structure's
   own death is, and belongs to `Health`.
10. **Relevance class and bandwidth budget?** N/A — consumes zero bandwidth (§C12).
11. **Rollback / loss / jitter / reorder / duplication / wrap?** `Evaluate` is idempotent and derives
    from a fraction, so duplication and reordering are inert. Rollback is handled by §5.10 item 3;
    until then, a correction that crosses a threshold twice produces a visible pop and no state damage.
12. **What does a late joiner receive?** Nothing over the wire. It computes the correct classification
    from the first `Health` value it sees, without cues (§5.4).
13. **What dedicated-server test proves it?** `Headless_PerformsNoPhysicsWorkOrBake` (§7).
14. **What telemetry identifies its failures?** None today, and none proposed: adding a §C13 diagnostic
    channel to a local-only cosmetic would be the wrong precedent. Its failure modes are visual and are
    covered by the smoke assertion in §5.9 and the tests in §7.
15. **What compatibility or schema version changes?** None. No protocol surface, no message, no golden
    vector — `Tools/boundary/a2/protocol-messages.tsv` and `golden/protocol-vectors.tsv` are untouched,
    so A2-006 cannot trip.

---

## 7. Tests

The project has no test for this component. These are the ones that would have caught the findings
above, named for what they pin rather than what they call.

**EditMode** — new `Assets/Tests/EditMode/StructureShatterTests.cs`. `Tarsiege.Tests.EditMode` already
references `Tarsiege.Runtime`, so no asmdef change. Use `Object.DestroyImmediate` for teardown
(`Destroy` is play-mode only — `MatchWorldReset.Despawn`'s doc comment states the same constraint), and
drive the lerp with `StepReassembly(dt)` from §5.5 rather than waiting for `Update`.

| Test | Pins | Catches |
|---|---|---|
| `AutoStage_KeepsACore_AtEveryPartCount` — 2, 3, 5, 20 renderers | `shed <= count - 1` always | 4.5 |
| `AutoStage_OrderIsOutermostAndSmallestFirst` | the documented shed story | regression |
| `AutoStage_OrderIsIndependentOfPose` — same fixture, two rig poses | identical `partName` sequence | 4.6 |
| `Seed_AtLowHealth_ClassifiesWithoutCue` | after `Evaluate(20, 100, playCues:false)`: pieces hidden and reparented, **zero `Rigidbody` on any piece** | 4.3 |
| `Detach_DisablesPieceColliders_ReattachRestoresThem` — fixture with an explicit `BoxCollider` per piece | the invariant asset authoring currently supplies by luck | 4.1 |
| `ThresholdOscillation_LeavesNoDuplicateComponents` — 20 alternating `Evaluate` calls across one threshold | one `MeshFilter`, one `MeshRenderer`, ≤ one `Rigidbody` per piece throughout | 4.4 |
| `Hash01_MatchesGoldenVector` — indices 0..7 pinned as literals | §C7's "the algorithm is part of the protocol" | silent drift |
| `DebrisTimer_ReclaimsPiece_AndFreesBakedMesh` | `StepReassembly(debrisSeconds + ε)` → reparented, hidden, `bakedMesh == null` | 4.2 |

**PlayMode** — new `Assets/Tests/PlayMode/StructureShatterPlayModeTests.cs`, alongside
`AttachmentDeterminismTests` / `MotorPerfTests`.

| Test | Pins |
|---|---|
| `DetachedPiece_FliesAndReturnsHome` | the feature itself: shed at 0.5, repair, piece is back at its authored local pose within `reassembleSeconds` |
| `StructureDeath_LeavesNoOrphanDebris` | `destroyOnDeath: true` structure killed while shed → zero root-level debris objects and zero surviving `Rigidbody` after one frame — **the 4.2 regression test** |
| `Headless_PerformsNoPhysicsWorkOrBake` | install a stub `ISessionControl` returning `SessionRoleKind.Server` via `SessionControl.Set`, damage to 0, assert zero `Rigidbody` added and zero `Mesh` created — **the §C14 "provably inert" evidence, item 13** |
| `RiggedPiece_BakesOnceAndRestoresSkinning` | `SkinnedMeshRenderer` re-enabled and no `MeshFilter`/`MeshRenderer` residue after a detach/repair cycle |

`SessionControl.ResetStatics` runs on `SubsystemRegistration` and `Set(null)` restores the null
implementation, so the stub cannot leak between tests — but restore it in `[TearDown]` anyway, matching
`MatchWorldReset._despawn`'s convention.

**Gates to re-run, in this order:**

```bash
Tools/boundary/boundary check            # expect: No regression against baseline (144 recorded)
Tools/check-simulation-boundary.sh       # expect: A2-001..A2-008 unchanged; this change touches none
```

The second is listed for completeness, not because it should move: its scope is
`Assets/Scripts/Simulation` plus asset-YAML rules, and `README.md` states the two gates do not overlap.
If A2-003/004/005/006 change, something unintended reached the assets.

---

## 8. Unity MCP validation

**Connection status, stated plainly:** no Unity MCP server is attached to this session. `~/.claude.json`
registers a `UnityMCP` server for the project directory `/Users/koshy/Tarsiege`, not for
`/Users/koshy/Tarsiege-URP`, and this project's `.claude/settings.local.json` allowlists exactly one of
its tools, `mcp__unityMCP__read_console`. **None of the steps below were executed.** They are the
procedure for whoever applies the patch with the Editor attached; the batchmode fallback beneath them
needs no MCP at all.

**With the Editor attached (`mcp__unityMCP__*`):**

1. Apply §5.1 (the move) alone. Let the Editor pick up the change and recompile.
2. `mcp__unityMCP__read_console` — the one tool this project has already allowlisted. Expect **zero
   `error CS`**. A moved `.cs` + `.meta` pair with an unchanged namespace should produce no diagnostic
   at all; anything here means the `.meta` did not travel with the file.
3. Apply §5.2–§5.9. Recompile. `read_console` again — expect zero errors and, per §5.9, no new
   `StructureShatter` warning text.
4. Open `Assets/Scenes/TarsiegeSandbox.unity`, enter play mode, and drive a generator's health down in
   steps (0.9 → 0.5 → 0.1 → repair to full) using whatever the attached server exposes for play-mode
   control and component inspection. What to look for, mapped to the findings:
   - plating sheds progressively, a core survives at 0 health (**4.5**);
   - debris disappears after `debrisSeconds` and no rigidbody is left falling (**4.2**);
   - repair returns every piece to its authored local pose (feature preserved);
   - disabling and re-enabling the component mid-damage produces **no second launch** (**4.3**).
5. `read_console` once more after leaving play mode. §C9: *"No build counts as evidence unless console,
   build, test, and artifact prerequisites pass."*

Do not infer tool names beyond `read_console` — it is the only one confirmed present here. Use whatever
the attached server actually advertises for scene loading, play-mode control, and test running.

**Without MCP — the deterministic path, and the one CI can run:**

```bash
# §C9 gates — no Unity, no licence, seconds
Tools/boundary/boundary check
Tools/check-simulation-boundary.sh

# Editor smoke, batchmode (pattern from Tools/build-multiplayer.sh:66)
"$unity_editor" -batchmode -nographics -quit -projectPath "$PWD" \
  -executeMethod Tarsiege.EditorBuild.Pipeline.RunSmoke -logFile Artifacts/evidence/console.log

# Tests
"$unity_editor" -batchmode -runTests -testPlatform EditMode -projectPath "$PWD" \
  -testFilter Tarsiege.Tests.StructureShatterTests -logFile -
"$unity_editor" -batchmode -runTests -testPlatform PlayMode -projectPath "$PWD" \
  -testFilter Tarsiege.Tests.StructureShatterPlayModeTests -logFile -

# Console evidence against the §C9 allowlist
Tools/check-simulation-boundary.sh --evidence-log Artifacts/evidence/console.log
```

`SmokeRunner` is non-playmode by design — its own comment says batchmode PlayMode is unreliable under
this render pipeline — so the PlayMode tests above are the ones that actually exercise detachment, and
`-nographics` is deliberately absent from that invocation.

---

## 9. Concurrent-edit risk

This tree is being worked on by more than one agent right now, and the single most likely way this
audit gets wasted is a race.

**Highest risk — the baseline gets updated instead of the file getting moved.** If anyone runs
`Tools/boundary/boundary baseline --update` while `StructureShatter.cs` is still in `Runtime/Base/`,
all five findings are recorded as permitted debt, the gate goes green, and the problem becomes
invisible — with `Total` at 149 and no record of why. `baseline.json` was last recorded
`2026-08-01T23:22:48Z`, minutes before this file appeared. **Check `git diff --stat
Tools/boundary/baseline.json` before and after applying §5.1.** If it has already happened: revert that
file, do the move, and re-run `check` — expect `144 recorded` again.

**The file is untracked.** `git mv` will fail; use plain `mv` for both `.cs` and `.meta`, then
`git add` both new paths. Do not `git add` the old path first and move afterwards in a second commit —
a half-applied move in a shared tree is worse than either end state.

**Adjacent files were edited in the same minutes.** `StructureShatter.cs` 20:55,
`Tools/boundary/a2/` 20:55, `Tools/boundary/README.md` 20:50, `BaseStructureForge.cs` 20:48. Someone
is plausibly mid-way through wiring this component into the shield generator right now. Two specific
collisions:

- **An in-flight edit to `StructureShatter.cs` itself.** Moving a file another session has open loses
  their work or resurrects the old path on their next save. Re-check `git status --short
  Assets/Scripts/Runtime/Base/` immediately before the `mv`, and prefer the §5.1 fallback (a
  `boundary.json` presentation pattern, no move) if a concurrent edit is in progress. The fallback
  restores the gate identically; only the assembly-split cleanliness is deferred.
- **In-flight wiring in `BaseStructureForge` / `PrefabForge`.** A forge that does
  `go.AddComponent<StructureShatter>()` is a *type* reference in the same `Tarsiege` namespace and the
  same assembly, so the move does not break it. Asset references go through the `.meta` GUID, which
  travels with the file. Neither breaks — but if wiring lands first, §5.2's collider neutralisation
  stops being a no-op, so **land §5.2 before or with the wiring**, not after.

**Do not apply §5.1 and §5.2–§5.9 in separate commits.** Between them the file is classified as
presentation while still failing to be presentation — the exact silent state §4.1 warns about.

**Sequencing against Phase C.** §5.10 item 1 changes `Health`, which is simulation, baselined
(`SIM003: 1, SIM004: 2`), and on the critical path for Phase C's state adapter. If someone is already
building that adapter, hand them §5.10 rather than editing `Health` from this workstream — the
`Changed`-suppression requirement is theirs to satisfy, and two implementations of it will conflict.

---

## 10. What this audit did not verify

Stated so nobody treats an inference as a measurement.

- **Nothing was compiled or run in Unity.** No Editor, no play mode, no test run. The only command
  executed against the repository was `Tools/boundary/boundary check` (read-only; the analyser binary
  was already current, so nothing was rebuilt).
- **The collider claim in 4.1 is asset-state, not a guarantee.** Verified: `BaseStructureForge.Import`
  never sets `ModelImporter.addCollider`; `Generator.prefab` carries one root `BoxCollider` and no
  child colliders. Not verified: every other structure this component might be attached to, and the
  imported FBX hierarchies under `ThirdPartyStaging`.
- **4.5's arithmetic is derived, not observed.** `Mathf.RoundToInt(1.5f) == 2` follows from Unity's
  round-half-to-even; the EditMode test in §7 is what turns it into evidence.
- **The `boundary.json` role table is itself a proposal.** Its own header says so: *"THE ROLE TABLE
  BELOW IS A PROPOSAL, NOT AN OBSERVATION… Review it before trusting a single number this gate
  prints."* This audit accepts one entry of it (`Runtime/Presentation/**` = presentation) and argues
  against applying another (`Runtime/Base/**` = simulation) to this one file. It does not review the
  rest.
- **Whether the feature is wanted at all** is a design question, untouched here. This document assumes
  it ships and asks only what it must satisfy to ship durably.
