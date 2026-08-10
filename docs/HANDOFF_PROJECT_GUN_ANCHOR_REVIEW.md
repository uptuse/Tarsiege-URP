# Handoff: Project Gun Phase 1 framing (2026-08-09)

## Current state — supersedes the shared-anchor review below

The user rejected the shared-anchor result: hands were wrong, and the guns read
too far away, thin, and stretched. Phase 1 is now weapon framing only. Arm meshes
are intentionally hidden; hand work starts only after the seven core guns are
approved.

One shared grip depth was the geometric error: because the seven models have very
different grip-to-muzzle distances, it made short guns balloon while long guns
looked narrow. Each core gun now owns a camera-space `Grip_R` anchor; all meshes
remain uniformly scaled and all three armor tiers solve to the same per-gun frame.
The measured fourth pass keeps uniform 1P scale `0.68`, uses a shared −40° yaw to
expose roughly the forward half of each weapon, and gives each model a calibrated
pitch and Grip_R anchor. At 1920×1200 / FOV 75, the persisted muzzle points land
within 19 px horizontally and 22 px vertically of the fitted reference point
(950, 660); stocks remain clipped beyond the lower-right edge.

| Gun | Camera-space Grip_R anchor | Pitch / yaw |
|---|---|---|
| Spinfusor | `(0.267, -0.221, 0.080)` | `-18 / -40` |
| Grenade Launcher | `(0.292, -0.211, 0.080)` | `-15.5 / -40` |
| Plasma | `(0.224, -0.242, 0.090)` | `-23 / -40` |
| Laser Rifle | `(0.313, -0.248, 0.090)` | `-17 / -40` |
| Mortar | `(0.330, -0.257, 0.090)` | `-16.5 / -40` |
| Chaingun | `(0.341, -0.2595, 0.070)` | `-17.5 / -40` |
| Blaster | `(0.168, -0.196, 0.140)` | `-18 / -40` |

The runtime driver reads the active weapon's anchor, rigidly pins the socket there,
and stops before provisional IK while `weaponOnlyPhase` is true. The forge emits 30
unit-scale poses. Validation: gate self-test PASS, emitted-prefab gate PASS (30/30),
Project Gun EditMode tests 3/3 PASS, dedicated Phase 1 PlayMode test 1/1 PASS.
Fresh transparent 16:10 captures and measured overlays are in
`Artifacts/project-gun-overlay/final-persisted/`.

Audience: Codex, as an adversarial reviewer. Nothing here is committed; the primary
worktree is dirty with the user's own work — **do not commit, reset, stash, or format
anything**. Standard etiquette applies: editor lease via `Tools/session/lease.sh`
(lease must be checked), user's GUI editor outranks everything.

## Historical shared-anchor claim — rejected and superseded

The user approved a single first-person weapon framing in the Project Gun web reviewer
(`Tools/project-gun-reviewer/`, untracked user work) and asked for it to be "locked into
the game". The claim under review:

> Every 1P viewmodel (7 weapons + 3 utility, × 3 armor tiers) now shares ONE
> camera-space anchor: the arms rig is posed per tier so `ViewmodelSocket` lands at
> camera-space position **(0.2831, −0.1786, 0.1631)** with rotation **(356, 354, 0)**
> euler, rig scale 1. The gun therefore cannot drift on screen between weapons or
> armors. The grip is intentionally OFF-frame (viewport x ≈ 1.14, bottom-right corner,
> Tribes-style); the gun's forward half is what shows. Muzzle viewport ≈ (0.674, 0.357)
> at 16:9 FOV 75.

## Changed surfaces (all uncommitted)

| File | Change |
|---|---|
| `Assets/Scripts/Editor/Build/LockedGunForge.cs` | New authored constants `FirstPersonAnchorPosition/Euler/Scale`; `SolveFirstPersonPoses` REPLACED (was per-weapon viewport fitting, now one rigid solve per tier: `rig = anchor × socket⁻¹`); 1P weapon `localScale` now divides by new `SocketScaleUnderRig` and multiplies by the anchor scale; `ViewportBounds` deleted. |
| `Tools/content/verify_1p_anchor.py` | NEW gate. Parses `TerraformerArms_1P.prefab` text for `firstPersonRig*` triples; asserts 3 distinct tier poses, ≥7 shared viewmodels each, unit scale, pinned expected values. Stdlib-only, verdict JSON, exit 0/1/2, `--self-test` with planted failures. |
| `Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab` | Forge OUTPUT (do not hand-edit) — re-emitted by `ForgeLockedGuns` in the live editor. |
| `Tools/project-gun-reviewer/**` (untracked) | Reviewer default anchor synced to the locked values; earlier session work (shared-anchor editing, IK, finger curls) — out of scope here except where noted. |

Conversion contract (reviewer → Unity): reviewer is glTF-space, camera at origin looking
+Z, screen-right = −X. Unity mirrors X: position negates x; rotation conjugates so yaw
and roll invert → reviewer euler (−4, +6, 0) becomes Unity (−4, −6, 0) = (356, 354, 0).
Source export: user's `project-gun-all-tuning (1).json` → `sharedAnchor1P`
{pos (−0.2831, −0.1786, 0.1631), euler (−4, 6, 0), scale 0.521837}.

## How to check it (each check is independent of my numbers)

1. **Gate self-test, then gate.** Red-capability first, green second:
   ```
   python3 Tools/content/verify_1p_anchor.py --self-test
   python3 Tools/content/verify_1p_anchor.py
   ```
   Expect 5/5 planted failures caught, then `{"verdict": "pass", "poses_examined": 30}`.

2. **The invariant itself, in the editor (needs the lease).** The gate pins emitted
   numbers; the real claim is socket-lands-on-anchor. Load
   `TerraformerArms_1P.prefab` contents; per tier: activate that tier only, sample
   `Firstperson--Idle.anim.fbx` frame 0 (find it via AssetDatabase — it lives under
   `Assets/ThirdParty/FPSSample/Anim/FP/Clips/`), apply any one viewmodel's
   `WeaponPresentation.firstPersonRig*` to the prefab root, then read
   `ViewmodelSocket` world pos/rot. All three tiers must give
   (0.2831, −0.1786, 0.1631) / (356, 354, 0) to ≤1e−3. If you write this probe
   yourself rather than trusting mine, the review is worth more.

3. **No per-weapon drift.** In the prefab text, every `firstPersonRigPosition` within a
   tier must be identical (30 triples, exactly 3 distinct values, all
   `firstPersonRigScale` = 1). The pre-change state for contrast: 27 distinct poses,
   scales 0.60–1.89.

4. **Screen-size parity across tiers.** The tier roots scale 0.94 / 1.00 / 1.18; the 1P
   weapon nodes must compensate (`SocketScaleUnderRig`). Check: for one weapon id,
   `VM_<id>.localScale × socket-chain-scale` should be equal across tiers to ~1%.

5. **Renders.** `Artifacts/project-gun/*.png` (regenerate via menu
   `Tarsiege/Weapons/Capture Project Gun Matrix`, needs lease + graphics). Compare
   against the user-approved side-by-side:
   https://claude.ai/code/artifact/5d23a8e2-5b40-4294-9d51-9dfc390a1b32
   Judge framing only at 16:9 — the reviewer stage crops at narrow aspects.

## Specific things I would probe if reviewing me

- **Euler-order assumption.** `SolveFirstPersonPoses` composes
  `Quaternion.Euler(FirstPersonAnchorEuler) * Inverse(socket.rotation)` and stores
  `rigRotation.eulerAngles`. `ApplyFirstPersonRigPose` reconstructs via
  `Quaternion.Euler(...)`. Round-trip is exact only if consumers use the same order —
  they do (both Unity ZXY), but check no other consumer of `firstPersonRigEuler`
  assumes the old solver's near-identity-yaw values (grep for `firstPersonRigEuler`).
- **The idle-sample dependency.** The solve bakes the socket chain at idle frame 0. If
  the runtime plays a different first frame (or the clip changes), the socket drifts
  off-anchor by the animation delta. That was equally true pre-change, but the anchor
  is now load-bearing; consider whether a runtime socket-pin would be more robust.
- **`FirstPersonTierOffset` and `choice.rigPosition` are now dead weight** — the solver
  overwrites every seeded pose. I left them as fallback for solver-skip paths (missing
  socket). Confirm you agree they're unreachable in practice, or flag for cleanup.
- **The gate pins measured output, not first principles.** `EXPECTED` in
  `verify_1p_anchor.py` was measured from the forged prefab after the invariant check
  passed. If someone re-forges after editing the idle clip or rig meshes, the gate
  fails "correctly" but the pinned numbers need re-blessing via the in-editor probe.
- **3P is untouched** by design; W3P scale math kept the old `ParentUniformScale` path.

## Known issues observed, deliberately not fixed (report-only)

- `mcp__unityMCP__tarsiege_forge_run` drops its `step` argument (server-side arg bug);
  I ran the step via `PipelineSteps.RunOne` reflection through `execute_code`.
- `ProjectGunScreenshotTool` spams "Can't call Animator.Update on inactive object"
  console errors from its own `SampleIdle` (pre-existing, unchanged code).
- The reviewer's rig GLBs (`Tools/project-gun-reviewer/public/models/rig-1p-*.glb`) are
  stale exports — the light rig's skeleton differs from the current prefab (my
  GLB-derived light prediction was wrong; the in-editor measurement is authoritative).
  A re-export via `Tarsiege/Weapons/Export Project Gun Web Viewer` would refresh them.
- Gates run: ForgeLockedGuns OK, `verify_1p_anchor.py` pass, `tarsiege_smoke` pass
  (2541 ms). NOT run: full EditMode/PlayMode suites (change is editor-forge scoped);
  the known-red ledger was not touched.

## Out of scope / still owed elsewhere

- In-game finger posing (reviewer's curls are preview-only; needs animation authoring).
- Arm idle-sway review in the reviewer (needs an idle-curve export from Unity).
- Deploying the updated reviewer bundle `Tools/project-gun-reviewer/work/project-gun-v11.tar.gz`
  (user-run, ChatGPT site-creator).
