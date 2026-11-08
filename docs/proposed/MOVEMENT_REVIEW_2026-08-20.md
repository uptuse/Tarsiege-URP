# Movement review — ski · dive · flight · glue (2026-08-20)

> **SUPERSEDED BY OWNER FEEL DECISION — 2026-08-23.** The owner play-tested the two runtime
> restorations proposed here and rejected them because movement felt slow and clunky. Current
> direction is: no enforcement of `jetForwardSoftCap` or `jetVerticalSoftCap`, no trimming of
> momentum earned from other sources, and no automatic `ApplyDiveSteer` call. The serialized
> fields and unused helper may remain for compatibility. Do not treat F0060/F0061, this review's
> old status, or the capped-glide PlayMode assertions as instructions to restore that behavior.
> The scoped working contract is `Assets/Scripts/Runtime/Movement/CLAUDE.md`.

Status: **review + two owner-ruled restorations applied.** No forge run and no editor touched —
the edits were verified by an offline Roslyn compile of the whole `Tarsiege.Runtime` assembly
(csc against the Unity-bundled .NET 8 SDK, exit 0), which is not a substitute for the real gates.
**Everything here is UNVERIFIED IN THE EDITOR.** See *What changed* at the foot of this file.
Every claim below
is from reading the tree at `HEAD 9bfd0342` **plus the uncommitted WIP** in
`Assets/Scripts/Runtime/Movement/PlayerMotor.cs` (the glue surface-thrust lane), which is the code
that actually runs today. Line numbers are against that working tree.

Scope: `PlayerMotor.cs`, `GroundProbe.cs`, `EnergyPool.cs`, `ArmorDefinition.cs`,
`GlueViewTilt.cs`, `GlueBoostPad.cs`, the armor rows in `AssetForge.cs`, and
`MovementTests` / `SkiGlueTests`.

**Headline: the motor is in good shape as a piece of engineering — the ski constraint, the
ballistic detach test, the excess-only surface snap and the glue frame are all carefully reasoned
and well argued in their own comments. The problem is not the design. It is that a whole-tree WIP
snapshot commit two days after the glide-jet pass deleted four behaviours, and everything that
documents those behaviours — tooltips, the AssetForge tuning rationale, a resolved row in the
playtest ledger — survived the deletion. The build no longer does what the tree says it does.**

---

## M1 — S1 — The glide-jet fix is gone from the code and still marked `resolved`

`Tools/playtest/findings.tsv` row **F0009 "Jetpack is a vertical rocket, not a glide assist"** is
marked `resolved`, resolution:

> Glide-jet pass: jetVerticalSoftCap 30->14, directional accel jetThrust\*jetDirectionalFactor
> (26\*0.75), jetForwardSoftCap 50 (PlayerMotor.cs:269-276,1075-1086). Jet glides forward now.

Lines 269–276 still hold the two fields. Lines 1075–1116 are the jet branch. **Neither cap is read
anywhere in the assembly.**

```
$ grep -n jetVerticalSoftCap Assets/Scripts/Runtime/Movement/PlayerMotor.cs
276:        public float jetVerticalSoftCap = 14f;  // glide-jet pass: was 30
$ grep -n jetForwardSoftCap Assets/Scripts/Runtime/Movement/PlayerMotor.cs
269:        public float jetForwardSoftCap = 50f;   // glide-jet pass: was 46
```

One declaration each, no use. `git log -S` finds exactly one commit that removed them:

```
$ git show 69da0065 -- Assets/Scripts/Runtime/Movement/PlayerMotor.cs
-                            float room = Mathf.Max(jetForwardSoftCap - along, 0f);
-                            _velocity += wishDir * Mathf.Min(dirAccel * fraction * dt, room);
+                            _velocity += wishDir * dirAccel * fraction * dt;
-                        if (_velocity.y > jetVerticalSoftCap)
-                            _velocity.y = jetVerticalSoftCap;
```

`69da0065` is *"Multiplayer lane snapshot: manifest steps 2-3 + jet-FX/user WIP (aging-out
checkpoint)"* — a whole-tree snapshot of uncommitted work, dated two days after the glide-jet pass
that tuned these values. Nothing has reintroduced them since.

**The tree already knows, and blames the wrong commit.** `Tools/testledger/expected-failures.tsv`
row 30 blesses `MovementTests.Jetpack_GroundedHold_LiftsOffQuickly` as red because *"measured peak
climb 21.77 m/s vs jetVerticalSoftCap 14.0 — either the cap wiring or the test bound is owed a
reconcile"*, attributing it to the jetpack production pass `12a1a06`. `12a1a06` never touched
`PlayerMotor.cs` (it touched `AssetForge.cs` only). **It is the cap wiring, and it went in
`69da0065`.**

The arithmetic confirms it exactly. Medium: energy 90, drain 25 ⇒ a 3.60 s burn; net climb
acceleration `jetThrust 26 − gravity 20 = 6 m/s²`; unclamped burnout velocity `6 × 3.6 =
21.6 m/s`. Measured: **21.77**. The clamped build measured **14.00** — sitting exactly on the cap,
which is what the test's own comment calls *"the proof the clamp — not thrust — is what sets the
ceiling, which is the whole claim of the glide-jet pass."*

Consequences today:

- **Vertical.** Peak climb +55 %; climb energy ×2.4. F0009 is live again, and the AssetForge
  comment block still explains at length why the lever is *"the vertical clamp and the burn budget,
  not thrust"* — advice that is now inert. Anyone re-tuning `jetThrust` to fix the rocket is
  pulling the lever that pass 2 specifically ruled out.
- **Horizontal.** With `jetForwardSoftCap` unenforced, along-wish jet speed runs to the drag
  governor at `dragFreeSpeed = 75` instead of 50. The field's own tooltip says it *"sits just under
  dragFreeSpeed (50) so the jet is a strong way to travel but never a better one than a good ski
  line"* — the parenthetical is also stale (`dragFreeSpeed` is 75 now), and the design intent it
  states is no longer enforced.
- **F0057** ("Glide-jet apex measures 19.7 m, about half the pass-2 estimate", open) is asking the
  design lane to judge a number the build stopped producing.

**Not fixed here, deliberately.** The root contract says a change that clamps velocity is a design
regression to raise rather than quietly fix, and the red-set row says *"momentum-affecting, do NOT
quietly clamp"*. This is an owner decision, and it is a real fork:

- **Restore** the two clamps (3 lines) → the glide-jet feel that F0009 was resolved against, the
  ledgered red goes green, tooltips become true again.
- **Ratify the removal** → delete both fields and both tooltips, strike the AssetForge rationale,
  re-open F0009, and rewrite the test's assertion around whatever the new ceiling is. "No artificial
  caps" is a coherent position — the same commit wrote it down for `verticalTerminal` — but it has
  never been stated for the jet, and the tree currently argues both sides.

## M2 — S2 — The dive does not steer. `ApplyDiveSteer` is dead code

Same commit, no rationale left behind:

```
-                if (_diving) ApplyDiveSteer(wishDir, dt);
-                else ApplyAirControl(wishDir, armor.airAccel, dt);
+                ApplyAirControl(wishDir, armor.airAccel, dt);
```

`ApplyDiveSteer` (PlayerMotor.cs:1364) is now referenced by nothing, and takes `SampleDiveSlope`,
`SampleDown` and five tunables — `diveSteerRate`, `diveTraverse`, `diveLookahead`, `diveProbeUp`,
`diveProbeDown` — down with it. The class docstring still promises the feature:

> *"the dive maps your fall onto [the terrain] for you. diveTraverse leaves room to hold a line
> across the face instead."*

**Diving today is exactly one thing: gravity × 2.5, eased in over 150 ms.** The skill-floor assist
that made the dive the *middle* of the loop rather than a fall is not running.

Unlike M1 this is not a clamp — it is an assist that rotates existing momentum without changing its
magnitude (`RotateHorizontalToward` preserves speed by construction). It does not collide with the
momentum rule. Cost is two raycasts per airborne-and-diving tick.

**Recommendation: restore.** One line. If the removal was deliberate, it needs the same treatment
as M1 — delete the method, the two helpers and the five knobs, and strike the promise from the
class docstring.

## M3 — S3 — Two knobs are wired to nothing, and a third changed job without telling anyone

| Field | Where | Status |
|---|---|---|
| `overspeedFriction` (PlayerMotor:61) | declared, commented `1/s decel when running overspeed without ski` | **never read anywhere** |
| `verticalTerminal` (PlayerMotor:67) | declared | **never read anywhere** |
| `armor.absoluteSpeedCap` | forged per armor: 120 / 110 / 100 | no longer a cap — see below |

The first two were removed in `69da0065`, and that removal *was* argued: the same diff replaced them
with `// Air drag — the only speed governor. No artificial caps.` The fields just never followed.
Delete them.

`absoluteSpeedCap` is the subtler one. It stopped being a speed cap in that same commit
(`if (speed > armor.absoluteSpeedCap) …` deleted), but it is still read — by
`HudScreen:1667` as the **speedometer's scale maximum**, by `JetpackMotionState:157` to normalise
`speed01` for the **jetpack visuals**, and by `CanonicalManifestSource:146`, which hashes it into
the content manifest. So it silently changed from a physics limit into a presentation
normaliser, while its declaration still reads `// m/s soft cap`.

Two consequences worth naming. The speedometer is scaled to 110 m/s in a build whose drag governor
stops you at 75, so the needle can never leave the bottom two thirds of its dial — which is
**exactly what F0012 ("Speed plateaus ~56 despite cap 110", open) is a report of**. And a value
that is both a visual scale and a manifest-hashed constant cannot simply be deleted; it needs
renaming to what it now is (`speedGaugeMax`, say) on a content bump, not a drive-by.

## M4 — S3 — The dive's energy contract is stated twice, oppositely

Class docstring (PlayerMotor:34):

> `LeftShift held + airborne  = dive (drains energy — you are jetting DOWN; …)`

The airborne branch (PlayerMotor:~1046):

> *"Firewolf's dive is an aerodynamic tuck, not powered thrust: it is available without fuel and
> does not drain the shared jet pool."*

The code, `ArmorDefinition.diveEnergyDrain = 0f` ("Legacy serialized value"), and
`MovementTests` (which asserts the pool does **not** drop while diving) all agree with the second.
The class header is simply wrong, and it is the first thing anyone reads. One-line fix.

## M5 — S3 — "EXPERIMENTAL (default OFF)" ships ON

`PrefabForge.cs:1514` sets `motor.experimentalSkiGlue = true` on the forged Player prefab
(`SkiGlueGauntletDirector.cs:109` too). Meanwhile the header reads `Ski glue — EXPERIMENTAL
(default OFF)` and the 25-line safety argument above it still says *"with the flag off the glue code
is not merely inert, it is not entered at all"*.

That argument is the reason glue was allowed to land beside a frozen v13, and it is still true of
the flag — but it is no longer true of the shipped build. The block should say so plainly: the
prefab has it on, so the live motor is the glue motor, and `OffFlag_BitIdentity_Replay` proves the
off-path, not the shipped path.

---

## Feel and fun

**F1 — the dive ramp eases; the visuals snap.** `DiveRamp` is public and documented for
*"visuals/audio [to] read the ramp, not just the flag"*, but nothing reads it —
`JetpackMotionState:194` and `JetpackVisualController:1017` both branch on the `Diving` bool. The
physics commits over 150 ms and the pose changes in one frame, at the apex, which is the single most
watched moment of the loop. Cheap, purely presentational win.

**F2 — glue thrust is the strongest accelerator in the game.** On a glued surface with the shipped
defaults (`glueGravityFactor = 0`, wall grip ≈ `skiGripSteep 0.5` ⇒ ~0.6 %/s bleed),
`glueThrustAcceleration = 24 m/s²` for a 3.6 s burn is **+86 m/s of Δv from one energy dump**,
truncated only by `glueThrustCap = 72`. Boost strips then add +12 each up to 85. A skier needs a
whole mountain and a good line for that; a glue rider needs a wall and one key. Not a bug — the
numbers are all deliberate — but worth a deliberate look before glue circuits become the fastest
route on any map that has one.

**F3 — the ski key silently changes how far "the ground" reaches.** `GroundProbe.GroundedReach`
derives its reach from `_controller.stepOffset`; `PlayerMotor` zeroes `stepOffset` while skiing
(the anti-hop fix at :1140). So the grounded window is:

| | walking | skiing |
|---|---|---|
| Light (step 0.40) | 0.61 m | 0.55 m |
| Medium (step 0.45) | 0.66 m | 0.55 m |
| Heavy (step 0.50) | 0.71 m | 0.55 m |

A skier therefore goes airborne over dips a walker stays grounded on, and armor no longer
differentiates it. This is the same coupling F0058 was about — *"a hand-tuned constant silently
falling behind the capsule it was tuned against"* — running in the other direction, and the fix is
symmetric: derive the reach from `armor.stepOffset` (a constant) rather than the live controller
value the motor mutates per state.

Related, one-shot: the first ski press after a spawn closes the CharacterController's stepOffset
float in a single tick (`SnapToSurface` excess ≈ 0.40 m for Medium). Velocity is untouched so it is
purely a camera drop, but it lands on the exact frame the player commits to a run.

**F4 — trivia.** `SteepFactor`'s docstring says it *"ramp[s] to 1 by ~52°"*; `(1 − |n.y| − 0.10) /
0.22` reaches 1 at `acos(0.68) = 47.2°`.

---

## Perf notes (carried into the FPS pass)

- `GroundProbe.Probe` fires **1 spherecast + 4 raycasts per tick**, at 120 Hz, per avatar — 600
  queries/s each. `PlayerMotor` adds 2 more while attached (`SampleGroundAt` + the ballistic
  look-ahead) and glue adds up to 4. At a 16v16 roster that is north of 20 000 sim queries/s before
  bots or projectiles.
- `GroundProbe.NoteDynamicGroundContact` builds a concatenated string and calls `Debug.Log` on a
  per-tick gameplay path. It dedupes against the last collider id, so a rider alternating between
  two dynamic colliders logs every tick.
- `GlueBoostPad.LastBoost` is a static `Dictionary<PlayerMotor, float>` with no eviction inside a
  session (only a `RuntimeInitializeOnLoadMethod` reset between sessions).

## What was checked and found sound

The ski constraint itself. Hard normal cancellation while attached, the ballistic detach test
comparing **gaps** rather than absolute heights, the excess-only surface snap with its resting-gap
derivation, the lossless carve and its lateral-accel budget, the landing redirect's
`landingRedirectMinImpact` guard against the micro-bounce ratchet, the low-speed assist band as a
continuous ramp rather than a latch, `DrainUpTo`'s zero-drain regen guard, and the glue frame's
three-source normal recovery (cast along −normal, cast along travel, most-deviating contact) with
its shared `RotateTowards` cap. All of these are correct as written and, unusually, correctly
argued in their own comments.


---

## What changed, and what is still owed

Ruled by the owner on 2026-08-20 and applied:

| | Change | File |
|---|---|---|
| **M1** | `jetVerticalSoftCap` and `jetForwardSoftCap` enforcement restored in the jet branch, with a comment naming `69da0065` so the next whole-tree snapshot cannot eat them silently | `PlayerMotor.cs` jet branch |
| **M2** | `if (_diving) ApplyDiveSteer(wishDir, dt); else ApplyAirControl(…)` restored; `ApplyDiveSteer`, `SampleDiveSlope`, `SampleDown` and five tunables are reachable again | `PlayerMotor.cs` airborne branch |
| **M4** | Class docstring's dive line corrected — the dive is free, and it steers | `PlayerMotor.cs:34` |
| **M5** | The glue block now says the flag ships **ON** in the forged prefab, so the off-path safety argument cannot be misread as a statement about the shipped build | `PlayerMotor.cs` glue header |
| **F4** | `SteepFactor` docstring: ~52° → ~47° | `PlayerMotor.cs` |
| — | `jetForwardSoftCap` tooltip no longer cites a `dragFreeSpeed` of 50 (it is 75) | `PlayerMotor.cs:269` |

Filed in `Tools/playtest/findings.tsv`: **F0060** (jet clamps, resolved), **F0061** (dive steer,
resolved), **F0062** (probe reach coupled to the ski key), **F0063** (`DiveRamp` unread by visuals),
**F0064** (glue thrust balance), **F0065** (presentation raycasts).

### A new gate, because the tree should not be able to lose a behaviour this quietly again

`Tools/movement/unused_tunables.py` (`--self-test` first, as the conventions require). It reads the
public fields of `PlayerMotor`, `ArmorDefinition` and `GroundProbe` and asks who consumes them,
separating **product** readers from **test** readers. Two verdict classes:

- `dead-knob` — nobody reads it. Someone will tune it, re-forge, play, and measure nothing.
- `regression` — **only a test reads it.** That is the precise fingerprint of this whole review: a
  test asserting a ceiling the motor stopped enforcing, then blessed into the red set.

Its planted fixture is history itself. Against `HEAD 9bfd0342` — the build before this pass — it
reports:

    regression  jetVerticalSoftCap   read ONLY by tests
    dead-knob   jetForwardSoftCap    declared and never referenced at all
    dead-knob   overspeedFriction, verticalTerminal, diveEnergyDrain, groundFriction

Against the tree now: **0 regressions**, four dead knobs left. It also found one I had missed by
hand — `armor.groundFriction`, forged per armor at 8 and read by nothing.

### Still owed, and it needs the editor

1. **PlayMode run + reddiff.** `MovementTests.Jetpack_GroundedHold_LiftsOffQuickly` should return to
   peak climb 14.00 and its `expected-failures.tsv` row (which blames `12a1a06` — the wrong commit)
   should be **retired**. Red-set policy says that row is not touched until a run proves it green.
2. **Roslyn ratchet** (`Tools/boundary/boundary check`) — `Runtime/**` was touched.
3. **A live feel pass on the dive.** `diveSteerRate 6.5` and `diveTraverse 0.5` have never been
   judged in a played build, because the call site was deleted before anyone flew it.
4. **A ruling on the vertical clamp's sharp edge.** As restored (faithfully), it clamps the *whole*
   upward velocity while thrusting, so tapping jet at the top of a big ski launch trims the climb
   the terrain gave you. The momentum-preserving variant is one line — stop *adding* up-thrust above
   the cap instead of *setting* velocity to it — and behaves identically for the from-standstill
   dump the test measures, to within a 0.05 m/s sawtooth. It is the tighter reading of the tooltip's
   own claim ("sets how high a full energy dump goes"). Not applied: the ruling was "restore", and
   the hard clamp is what the tuned build had.
5. **The four dead knobs.** `overspeedFriction` and `verticalTerminal` are safe deletions but they
   are serialized fields on a forged prefab, so they want a re-forge in the same change.
   `diveEnergyDrain` and `groundFriction` are armor rows and go through `CanonicalManifestSource`.
