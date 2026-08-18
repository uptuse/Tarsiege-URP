# Ski-Glue + Base Complex — Iteration Handoff

Written 2026-08-18 at commit `9caa1148`, for the session that picks this up after the
owner's live feel test. Read `docs/POSTURE.md` first as always; this doc does not
override it. Protocol v13 is FROZEN — nothing here touches
`Assets/Scripts/Simulation/`, and nothing you will be asked to tune should either
(every glue tunable is a Runtime-side `[SimField(SimFieldClass.SimConfig)]` field on
`PlayerMotor`).

The owner has a **Mac feel-test build** of exactly `9caa1148`:
`review/Tarsiege-Mac-feeltest.zip` in the GCS downloads bucket. Their feedback will
arrive as feel notes against THAT build. Everything below exists so you can turn a
feel note into a change, re-gate it, and hand back a new build without rediscovering
the system.

---

## 1. What is live at `9caa1148`

| Piece | State | Where |
|---|---|---|
| Ski-glue motor branch | Flag-gated, additive-only; **ships ON** in the Player prefab for the feel test | `Runtime/Movement/PlayerMotor.cs` — flag `experimentalSkiGlue` + 9 `glue*` tunables + `glueBoostSpeed/Cap` |
| Off-flag bit identity | Proven: `SkiGlueTests.OffFlag_BitIdentity_Replay`, 600 ticks, zero tolerance | `Assets/Tests/PlayMode/SkiGlueTests.cs` |
| Base complex "Forge Complex C" | Monolith exterior (9 swept masses), 10-route interior circuit, all traversal-gated | `Editor/Build/BaseComplexForge.cs` (+`SkiRouteBuilder.cs`) → `Assets/Prefabs/Buildings/ForgeComplex_C.prefab` |
| Boost pads | 9 amber strips on the lap, +12 m/s glued-only kick capped at 85 | `Runtime/Sandbox/Features/GlueBoostPad.cs`; emitted in `BaseComplexForge.Assemble` (`EmitBoostPad`) |
| Smoke traversal gate | **Now includes layer 16** — probes collide with route surfaces; both chains green | `Editor/Build/SmokeRunner.cs` `TraversalMask`; chains in `BaseComplexForge.TraversalComplexLocal/-SkiLoopLocal` |
| Live-feel harness | Reads the REAL latch (`glued`/`glueNormal` from the bridge), per-feature tilt bars | `Tools/playtest/baseglue-feel.py` |
| Reel recorder | Chase/tour modes, renders to RT (never `ScreenCapture` — see §6) | `Runtime/Playtest/BaseReelDirector.cs`, marker `Tools/playtest/BASE_REEL_ENABLE` (first line `chase` or `tour`) |
| PlayMode suite | 127 run / 10 failed, ALL matching ledger rows (glue flakes gone) | ledger `Tools/testledger/expected-failures.tsv` |

Site: world root `(3480, 286.67, 1830)`, yaw `240°`. All coordinates below are
**complex-local** (the prefab's frame): +Z deep, deck y=0.

## 2. The three root causes this lane found (do not re-derive)

Full detail in auto-memory `physics-sync-and-gate-masks`; short form:

1. **Runtime-spawned colliders on any simulation-query layer latch the host.**
   The registry is fail-closed; one `GroundProbe` spherecast hit on an
   unattributable collider → `SimWorldQueryException` → `SimulationHost` latches
   fatal → every avatar freezes AND the per-frame error log fails whatever PlayMode
   test happens to be running. This is why `Tools/playtest/SKI_GLUE_ENABLE` (the
   six-piece gauntlet) is **left disarmed**: `SkiGlueGauntletDirector` still spawns
   raw meshes on layer 16 at runtime. Open fix in §5.
2. **`m_AutoSyncTransforms: 0` project-wide** — staged tests that query physics the
   same frame they move transforms flake nondeterministically. Fix pattern:
   `Physics.SyncTransforms()` after staging (see `SkiGlueTests.ArmGlue`).
3. **A gate's layer mask must cover every layer its subject occupies.** The
   traversal gate was blind to layer 16 for weeks and certified a blocked pipe.
   If you add a layer to gameplay, grep every gate mask the same day.

## 3. The repeatable forge (memorize this block)

```
# geometry/material/chain change → full re-gate, ONE command (batch, editor closed):
Tools/forge.sh --force ForgeBaseComplex ForgeScene ForgeMapInitialPopulation RunSmoke

# Player-prefab change (e.g. glue defaults):  add ForgePrefabs BEFORE ForgeScene.
# ForgeScene already CHAINS ColliderIdentityForge.Run internally, but run
# ForgeMapInitialPopulation explicitly — it stamps + regenerates manifest 6101
# (MapColliderRevision.g.cs). Skipping it after a collider-count change is the
# drift latch of §2.1 at next play.
```

With the editor OPEN (it holds the project; `forge.sh` refuses), run steps in-editor:
```csharp
// execute_code — RunOne returns a StepResult whose fields you must reflect to read:
var r = Tarsiege.EditorBuild.PipelineSteps.RunOne("ForgeBaseComplex");
```
then `tarsiege_compile_settle` (the manifest is a .g.cs — it recompiles) and
`tarsiege_smoke`. **Verify the artifact, not the log**: check
`ForgeComplex_C.prefab` / `TarsiegeSandbox.unity` mtimes moved. Editor lease first,
always (`Tools/session/lease.sh ensure`); the owner's own GUI outranks yours.

Graph wiring is already correct: `ForgeBaseComplex` declares
`BaseComplexForge.cs;SkiRouteBuilder.cs;MeshBuilder.cs;MaterialForge.cs` as inputs,
`ForgeScene` carries it as an after-edge, and `scene-inventory.tsv` has rows
`complex_c` + `waypoint_complex_c`. Behaviour changes that don't touch a declared
input silently skip — that is what `--force` is for.

## 4. Measured geometry (hard-won numbers — trust these over intuition)

- **Rollers** (corridor x −88 ride line): three waves, crests at z **16-19 / 41-45 /
  65-71**, crest height ~2.6 at x −88, **banking upward to the west** (x −94 reads
  4.5). Flat shoulder x −78..−72 (walkable).
- **Ceiling run**: ascent foot x 28 (floor 0.5) → curl inner faces 31.8 @ x30,
  30.3 @ x33, 27.8 @ x36 → inverted ribbon underside **33.0** on the straights,
  dipping to **32.0** on the banked curve (z 58–80) → descent is a **serpentine of
  three shells at z 80 / 60 / 44** (tops ~7.5) delivering into the z-52 pipe corridor.
- **Exit tube**: straight leg (−14,7,52)→(38,7,52), then a 90° C-curve about centre
  (38,32) r 20, exiting south at x 58 through the cross-wall portal. **Do not
  reintroduce a loop here** — any barrel sweep in this room exits across its own
  entry leg (two designs proved it).
- **Wall room lanes**: south corridor z −28, west walkway x −96, north corridor
  z −1..4. The wall loop's tubes cross z −21 and z −6 for x −92..−50.
- **Terrain at the site**: grade falls to y 216 (world) at the SE quarter — 70 m
  below deck. The foundation flare reaches local −94 for exactly this reason.

The traversal chains in `BaseComplexForge` encode all of this; `traversals.json`
(regenerated to `Artifacts/basecomplex/` each forge) feeds the harness. **If you
move geometry, re-measure — don't hand-tweak chain Ys by feel.** The measuring
pattern is cheap: editor `execute_code`, `Physics.Raycast` down (or up, for
inverted surfaces) at the chain x/z, mask `1|1<<9|1<<11|1<<16`.

## 5. Open items, in likely feel-test-feedback order

1. **Ceiling inversion peels at ~130–142°** (bar: 150). Ride telemetry says the
   latch holds 90 %+ through the full chain; the reported tilt comes from
   `GlueVisualUp` (smoothed), so first check whether the RAW glue normal actually
   reaches 180 (add a debug read of the internal `_glueNormal`) before touching
   geometry. If it's real, candidates: steepen `glueNormalTurnRate` need is NOT it
  (720°/s ≫ required ~360); more likely the curl's inner radius vs
  `glueLookahead` (0.06 s at 50 m/s = 3 m lookahead vs ~8 m curl radius).
2. **Launch-gap autopilot dies mid-flight** (harness artifact — smoke and earlier
   live runs prove the corridor). If the owner's own jump also falls short, widen
   the gap's landing or raise the lip kick; the ramp lip is at local (−72, 2.6, 88),
   landing runout (−46, 0.7, 88).
3. **`FloorToWall_QuarterTransition` ledgered red** (0.634 vs 0.70, deterministic,
   expiry 2026-09-15): synthetic coarse-panel rig, not the real base's smooth lofts.
   Tuning lever: `glueSnapMaxGap` / panel count in the test, not the motor.
4. **Gauntlet scene-authoring fix** (§2.1): move the six pieces from runtime spawns
   to forge-authored INACTIVE scene children (stamped by ColliderIdentityForge,
   hashed into 6101, activated by the director). Until then never arm
   `Tools/playtest/SKI_GLUE_ENABLE` in a live session.
5. **Interior light bake (APV)**: interiors are emissive-flat. The reel used a
   session-only rig (8 point lights via execute_code — see the baseglue session
   pattern in this session's log). Real fix: `BakeApv` after seating the complex,
   plus possibly dimming the interior emissive wash (`MaterialForge`, interior 1300 /
   floor 950 nits) once bounced light exists. Scene punctual budget is FULL (32) —
   the complex must stay at zero.
6. **Exterior polish** (owner's "carved marble" bar): the crowns' flat overhang
   plates still read tray-ish from the entry side; the foundation's flat top face
   shows on the downhill side. Both are in the exterior section of
   `BaseComplexForge.PlanV1` — the swept-solid toolkit (`SweptSection`,
   `TaperedMass`, `LoftMass`, `FilletClosed/Open`) is there to round them.
7. **C3 boundary wall + C4 mountain ring** — unstarted; plan is in the plan file
   (`BoundaryForge` hex energy wall at `WorldBounds.WallInset = 48`,
   `MountainRingForge` mixed bands, farClip 6000→12000).
8. **v14 graduation** (later, owner-gated): one `Glued` flag bit rides the
   preregistered v14 bump; never alone, never from this lane.

## 6. Traps that cost this session real hours (small-model checklist)

- **`ScreenCapture.CaptureScreenshot` lies in an unfocused editor** — it dumps a
  stale swapchain (2 700 identical reel frames once; identical "screenshots"
  twice). Always render explicitly: camera → `RenderTexture` → `ReadPixels` →
  `EncodeToPNG` (pattern in `BaseReelDirector.LateUpdate` and this session's
  execute_code stills).
- **The sandbox boots to a MENU** — nothing spawns until
  `MenuScreen.StartPlay()` (find it with `FindObjectsInactive.Include`).
- **PlayBridge**: arm with `Tools/playtest/ENABLE`; observe payload key is
  **`self`** (`pos`, `speed`, `glued`, `glueNormal`, `alive`); `teleport` takes
  `vx/vy/vz`; `intent yaw=… move=0,1 ski=1`. `Tools/playtest/play.py` wraps it.
- **Reel recording slows game time** (captureFramerate 30): wall-clock scripts need
  `--wall-scale ~2` on the harness.
- **GUI editor launch**: `open -a` can die silently after licensing. Launch the
  binary directly:
  `/Applications/Unity/Hub/Editor/6000.5.3f1/Unity.app/Contents/MacOS/Unity
  -projectPath <proj> -logFile <log>`. A long quiet log during a build is usually
  shader-variant crunch, not a wedge — `sample <pid>` and look for
  `BuildPlayerStep` before killing anything.
- **Mac build**: MCP `manage_build` (`target=osx`, output `Builds/Mac/Tarsiege.app`);
  the first status poll ALWAYS times out; watch the binary mtime instead. Zip with
  `ditto -c -k --sequesterRsrc --keepParent`, upload to the downloads bucket
  `review/` path. Full release packaging (`Tools/release/package-clients.sh`)
  refuses dirty `Assets/Scripts` and wants both platforms — fine for launch, wrong
  tool for a feel-test zip.
- **Committing**: the primary tree carries the owner's staged art WIP. `git commit
  --only -- <paths>` (a bare `git commit` after `git add` swept user files once
  this session and had to be amended out).
- **Boost pads** must stay on layer 2 (Ignore Raycast) — §2.1. `GlueBoostPad.Awake`
  re-asserts it, the forge authors it; keep both.
- **Iterating chains**: chains are C# constants → edit, compile-settle, re-run
  `tarsiege_smoke` (~0.4 s). Scene colliders only change when a FORGE runs — chain
  edits alone don't need a re-forge, but `traversals.json` (harness input) only
  regenerates on `ForgeBaseComplex`.

## 7. The iteration loop, end to end

```
feel note from owner
 → change (motor tunable | route spec | chain | material) in the FORGE/RUNTIME source
 → forge (§3) → smoke green → PlayMode SkiGlueTests ×2 identical
 → live check: play, StartPlay, arm bridge, run
     python3 Tools/playtest/baseglue-feel.py --root 3480,286.67,1830 --yaw 240
 → reel if owner-visible: echo chase > Tools/playtest/BASE_REEL_ENABLE, play,
     run the harness (--wall-scale 2), ffmpeg Artifacts/basereel/f_%05d.png,
     upload to the bucket review/ path
 → commit (explicit --only pathspec, evidence in body) → build → zip → upload
```

Verdicts to refuse: any "pass" from a zero-count test filter, any green while the
console throws, any claim about the live game made from a latched session (if all
avatars have `vel≈const` and `drivenExt=True`, read the console FIRST — §2.1).
