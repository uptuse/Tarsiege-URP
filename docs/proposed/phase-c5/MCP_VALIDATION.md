# C5 — Unity MCP validation sequence

**Anchor:** [`MULTIPLAYER_C_EXECUTION_MAP.md`](../../MULTIPLAYER_C_EXECUTION_MAP.md) §3.
**Prerequisite (§3.1):** `com.coplaydev.unity-mcp` `v10.0.0` in `Packages/manifest.json`; the live
editor instance `Tarsiege-URP@47449e40` reporting `/Users/koshy/Tarsiege-URP` as its project root.
**Set that exact instance active after any bridge or domain reload**, before step 1 and again after
any step that triggers a recompile.

> **Not run here.** This document specifies the sequence; it has not been executed. The Unity MCP
> server is not connected to the session that wrote this directory, and in any case there is no C5
> code in `Assets/` to validate yet.

> **What this gate is and is not** (§3, verbatim): it runs one Editor on one machine. It is **not**
> the dedicated-server evidence §C11 requires — *"host mode is developer convenience, never
> evidence"* — and it is not the Linux CI gate. C5's real gate is the two boundary checks plus CI.
> MCP is the fast local loop that stops a broken bundle reaching CI.

---

## 1. Run order — the whole bundle, not one pass

C5 is the first bundle whose subject is *irreversibility*, so a single end-of-bundle MCP pass is the
wrong shape: a `Destroy` that should not have happened is not visible in a test count. Run the
sequence **three times**, at the three points where the tree changes character:

| Pass | After | Why here |
|---|---|---|
| **A** | the `simulation/` helpers + EditMode tests land (plan §6 step 1) | Pure code, no scene involvement. If pass A is not clean, nothing after it is diagnosable. |
| **B** | `Health.ApplyDamage` split + `Destroy` deleted (step 4) | The single highest-risk commit in Phase C. Seven `Died` subscribers change delivery path at once. |
| **C** | the full bundle (step 7) | The gate of record. |

Passes A and B may use a filtered test run. **Pass C must not** — see §4.

---

## 2. The standard sequence (§3.2), with C5's filters

Run in order. A failure at any step ends the gate; a later step's result from a stale assembly does
not count.

| # | Call | Pass condition |
|---|---|---|
| 1 | `read_console {action: "clear"}` | Clean slate. Without it, step 3 measures the previous run. |
| 2 | `refresh_unity` | Compilation completes. |
| 3 | `read_console {action: "get", types: ["error"], format: "detailed", includeStacktrace: true, count: 200}` | **Zero entries.** A compile error here ends the gate. |
| 4 | `run_tests {mode: "EditMode", groupNames: [<filter>], includeFailedTests: true, includeDetails: true}` → poll `get_test_job {job_id}` until `status != "running"` | Zero failed, zero errored, **and the expected count asserted** — see §2.1. |
| 5 | `run_tests {mode: "PlayMode", groupNames: [<filter>], …}` → poll `get_test_job` | Same. |
| 6 | `read_console {action: "get", types: ["error", "warning"], format: "json", count: 500}` | Zero errors. Warnings compared against `Tools/boundary/a2/evidence-baseline.tsv` — §C9's allowlist-and-count rule, **not literal silence**. New warning text, or a count above baseline, fails locally. |

If `run_tests` returns `tests_running`, retry after `retry_after_ms`. If a job is wedged,
`run_tests {clear_stuck: true}` then restart. **Never report a bundle green off a cleared job.**

### 2.1 Filters and expected counts

`groupNames` is a filter, and *"a filter that matches nothing returns 0 failed"* (§3.2, step 4).
So each pass declares its expected count and asserts it.

| Pass | EditMode `groupNames` | Expected | PlayMode `groupNames` | Expected |
|---|---|---|---|---|
| A | `["DamageOrderingTests", "DeathCommitmentTests", "HealthStateCodecTests", "ProjectileClockTests", "ProjectileEventIdentityTests", "ReplaySuppressionTests"]` | **≥ 6, and nonzero per group** | — | — |
| B | same | same | `["DeathIsReversibleTests"]` | ≥ 2 |
| C | *(unfiltered)* | — | `["DeathIsReversibleTests", "SplashOrderingTests", "ProjectileReplayTests", "WeaponSpreadTests", "DeathSubscriberTests"]` | ≥ 9 |

Assert **per group**, not only the total. A six-group filter where one group's assembly failed to
compile still reports a plausible total.

---

## 3. C5's extra step — and the two the map's one-liner does not cover

§3.3 gives C5 one row:

> `manage_editor` play + scripted lethal hit → *"The victim GameObject still exists after a predicted
> death, and is despawned after confirmation."*

That is necessary and not sufficient. Three steps, in order:

### 3a — the fixture precondition (finding F1)

**Before** the scripted hit, verify the victim is an entity that would have been destroyed
pre-migration:

```
manage_scene    {action: "load", name: "TarsiegeSandbox"}
find_gameobjects for the victim
```

Assert `Health.destroyOnDeath == true` on it.

**This is the whole point of the step.** `Assets/Resources/Prefabs/Player/Player.prefab:15996` ships
`destroyOnDeath: 0`, so a scripted lethal hit on the player proves nothing at all: the object
survived before C5 and survives after. Use an entity with `destroyOnDeath: 1` — `Drone.prefab`,
`Dep_Mine.prefab` or `Dep_Satchel.prefab` are the three in `Assets/Resources`. If the check reports
`false`, the observation is vacuous and **the gate must be recorded as not run**, not as passed.

### 3b — the map's step, both halves

```
manage_editor {action: "play"}
   → scripted lethal hit under SimulationExecutionMode.Prediction
   → find_gameobjects: the victim STILL EXISTS
   → advance the confirmation frontier past the death tick
   → find_gameobjects: the victim is GONE
manage_editor {action: "stop"}
```

Both halves. A test that only checks survival passes on a bundle that never despawns anything, which
is a different bug with the same symptom on step one.

### 3c — the console assertion the map assigns to C4, re-run for C5

C4's row is `read_console {filterText: "GameEvents"}` after a scripted death → *"Exactly one kill-feed
line per death, under a forced rollback."* **C5 is the bundle that makes that assertion meaningful**,
because until C5 the death event does not come from the commit adapter at all. Re-run it here:

```
read_console {action: "get", format: "json", filterText: "GameEvents", count: 200}
```

Expect exactly one kill-feed line per scripted death, under a forced 16-tick rollback across the
death tick. Two lines is finding F15 — an allocated rather than derived event ordinal. Zero lines is
C5 failure mode (a): a `Died` subscriber lost its delivery path.

### 3d — the splash-ordering observation

Not in §3.3, and it is the only way to see G7 working in a live scene rather than in a fixture:

```
manage_editor {action: "play"}
   → scripted splash with two damageable targets at equal distance and different health
   → repeat 20 times
read_console {action: "get", format: "json", filterText: "splash", count: 500}
manage_editor {action: "stop"}
```

Expect the same who-died-first in all 20. The EditMode `SplashOrderingTests` cover 200 repeats against
a deterministic fake; this covers the same claim against live PhysX, where the collider set arrives in
whatever order the broadphase produces. **That difference is the entire content of G7**, and no
EditMode test can observe it.

---

## 4. Pass C is unfiltered PlayMode

§3.3 assigns the unfiltered run to C6. C5 should do it too, for one specific reason rather than
thoroughness in general: C5 changes the delivery path of `Health.Died`, `Health.Damaged`,
`Health.Changed` and `GameEvents.ObjectDestroyed` — and those have subscribers in
`Generator`, `RepairableSwitch`, `VehicleRoot`, `PlayerAnimationDriver`, `RespawnManager`,
`TargetDummy`, `HudScreen`, `StructureShatter` and `BaseAlarmSystem`. Every one of those has tests
somewhere in the suite, and **none of them is in any C5 filter.** A filtered pass C would report green
while the base-alarm system had stopped firing.

```
run_tests {mode: "PlayMode", includeFailedTests: true, includeDetails: true}    # no groupNames
run_tests {mode: "EditMode", includeFailedTests: true, includeDetails: true}    # no groupNames
read_console {action: "get", types: ["error", "warning"], format: "json", count: 500}
```

---

## 5. The shell commands that run beside the MCP gate

MCP does not replace these; §3's closing paragraph is explicit that the real gate is the boundary
checks plus CI.

```bash
Tools/boundary/boundary check
#   SIM001 zero: Projectile.cs, HomingMissile.cs, MissileLock.cs, Flare.cs, DeployableMine.cs
#   SIM002 zero: project-wide
#   SIM003 zero: Health.cs, PackController.cs, DeployableMine.cs, DeployableWeaponDef.cs
#   SIM004 zero: Health.cs
#   SIM005 zero: the weapons set
#   Total must be BELOW baseline. A bundle that raises a count has failed.

Tools/check-simulation-boundary.sh --self-test && Tools/check-simulation-boundary.sh

# Phase C done-criterion 6 — the one-line proof the death path is reversible:
rg -n "Destroy\(gameObject\)" Assets/Scripts/Runtime/Core/Health.cs        # no match

# Finding F8 — the lifecycle migration has NO lint signal. This is its only evidence.
# Paste the output in the PR; expect only EntityLifecycleService and presentation-role files.
rg -n "ObjectPool\.(Rent|Return)" Assets/Scripts/Runtime

# Finding F7 — HomingMissile reaches PhysX through Projectile.cs's shared sweep.
rg -n "Physics\." Assets/Scripts/Runtime/Weapons                            # expect no match

# Phase C done-criterion 9 — B1 artifacts untouched.
git diff --stat -- Assets/Scripts/Networking/Evidence Tools/analyze-b1.py \
                   Tools/b1-latency-matrix.sh docs/MULTIPLAYER_B1_        # empty

# §1.3 ownership — C5 must not have touched these.
git diff --stat -- Assets/Scripts/Runtime/Movement/PlayerMotor.cs \
                   Assets/Scripts/Runtime/Core/GameEvents.cs \
                   Assets/Scripts/Runtime/Core/ObjectPool.cs \
                   Assets/Scripts/Networking/Players/NetworkPlayerOwnership.cs   # empty
```

Then the protocol bump, once, at the end —
[`PROTOCOL_AND_CONTENT_VERSIONS.md`](PROTOCOL_AND_CONTENT_VERSIONS.md) §7.

---

## 6. What the C5 MCP gate cannot prove

Stated so the PR does not imply it:

| Claim | Why MCP cannot support it |
|---|---|
| "Death is reversible under prediction." | The Editor is a listen host. §C11: a host has authority and must not also predict, and host latency is zero — *"host mode is developer convenience, never evidence."* The real proof is C3's capture/restore hash trace plus C6's divergence harness. |
| "Committed effects fire once under retransmission." | Retransmission needs two processes. The Editor has one. The EditMode `ReplaySuppressionTests` cover the *logic*; only a two-process run covers the *delivery*. |
| "Splash order agrees across machines." | §C10 does not offer cross-process bit identity and nothing may depend on it. What C5 proves is that the order is *canonical given the same hit set* — the hit set itself is C6's measurement. |
| "The lifecycle migration is complete." | Finding F8: no lint rule sees `ObjectPool`. The `rg` in §5 is the evidence, and it is a text search, not a semantic one. |
