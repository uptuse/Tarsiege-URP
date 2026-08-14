# Handoff — terrain look, session 3

Supersedes `TERRAIN_LOOK_HANDOFF_2.md`. Read §1 before trusting it: its headline premise for
§4.1 was wrong, and in an instructive way. Written at the end of the session after `4efa8317`
on `claude/hud-playtest-fixes`.

---

## 1. Corrections to handoff 2

| It said | Actually |
|---|---|
| Parallax costs **5–16% of frame** and dominant-layer-only is a **4× saving to fund §4.1** | That figure measured the **pre-array** four-mask march. The layer array made the whole pass **dead code**, the compiler deleted it, and close-range facets had been silently absent since `7cdf699b` — at zero cost. There was no budget to reclaim. |
| §4.1 is "spend the saving" | There was no saving. This session **spent** ~5–6.5% to make parallax real again, and got the anti-tiling for approximately free instead. |

**How it hid.** `TarsiegeParallaxOffset` wrote its result into `IN.uvSplat01/23`. Every consumer
of those UVs sits in the `#else` (four-texture) branch; the array path derives every layer UV from
`positionWS`. So the offset was written and never read — dead, eliminated, no error, no cost, no
pixels. It is the same failure family as the two already documented in `TERRAIN_SURFACE.md`
(`SetVectorArray` not serialising, an undeclared texture not binding): **produce a value nothing
consumes, get silence.** The first two were caught by looking at pixels. This one was invisible
even then, because "no parallax" looks like "flat-ish ground", not like an error.

**How it was caught, and how to catch the next one:** a same-session A/B. `HEAD` measured *faster*
than the fix on every terrain-facing bookmark. A march that samples 4 mask maps per step cannot be
faster than one that samples 1 — unless it never ran.

---

## 2. What is now true

**Parallax is live on the shipped path, and it is one fetch per step.** It marches in world XZ
metres (the space array layer UVs actually come from) and follows the **dominant role's slice**
rather than blending four mask heights. Pixel diff vs the dead arm: 34–38% of pixels move on
ground-heavy views; near ground gains visible relief. `_ParallaxDepthMetres` (metres) and
`_ParallaxAmplitude` (terrain UV) are both derived from one C# constant.

**Within-material tiling has two new mechanisms, both ~free** — details in
`TERRAIN_SURFACE.md` § *Within-material repeat*:
- `_TarsiegeTileWarp` (10 m): a long-wavelength displacement of the sampling position that bends
  the tiling lattice. ALU only. Amplitude is bounded by the ≤17% local stretch it implies.
- `_TarsiegeMacroStrength` (0.22): a baked non-repeating luminance field riding in the occlusion
  map's free **B** channel — zero extra sampler work, the third rider after AO and wetness.

**The grass lattice is broken up.** The per-cell instance count was near-constant (~2.2 → always
2 or 3), which is a grid by construction. It is now over-dispersed by a per-cell `Exp(1)`
multiplier, faded to 1 as the cell fills. Instance total moved 2,271,645 → 2,288,260 (+0.7%);
"carries grass" 52.5% → 51.9%. This was handoff 2 §4.2's first complaint.

**One fetch per pixel was also freed:** `TarsiegeRoleSlices` was being called three times per
pixel (`ComputeMasks`, `SplatmapMix`, `NormalMapMix`) with identical arguments. All layer sampling
now goes through one `TarsiegeSampleFrame` built once, which is also what carries the
base/warped/marched position distinction.

**Measured, same session, `night_sky` control-corrected** (`Artifacts/terrain-look/`,
`phase6-control-head` → `phase8-grass-clumped`): +5.0 to +6.5% on near-ground bookmarks
(`thirdperson`, `base_closeup`, `dusk`, `weapon_pov`, `turret_hero`), ≤+2% elsewhere.
**Harness spread is ±3–5%** — two distant bookmarks read *faster* than the control arm. Do not
report anything inside that band as a saving; the previous session's cross-session comparison is
exactly what this invalidates (the control bookmark itself moved 15% between sessions).

---

## 3. Traps that cost real time this session

1. **A dead shader pass measures as free, not as expensive.** If a change makes something cost
   *more* while doing strictly less work per step, the old arm was not running. Always A/B in one
   session with a control bookmark.
2. **A multiplicative burst on a clamped counter is not mean-preserving.** The first grass attempt
   lost 19% of instances to `min(n, MaxPerCell)`, all of it in the dense cores where the clamp
   binds. Fade the burst out as the mean approaches the ceiling.
3. **Summed Perlin does not have mean 0.5.** The macro field baked at 0.437, i.e. a silent 2.8%
   global darkening riding along with the variation. It is now re-centred on its own measured mean
   at bake time.
4. **A centred channel is not neutral at zero.** A pre-macro occlusion map (B = 0) reads as
   "darken by the full strength". The strength is only set when the map exists; the shader default
   is 0.
5. **`git show HEAD:<path> > <path>`** is the safe way to A/B against HEAD in the primary
   worktree — no `stash`, no `reset`, no branch switch, and it leaves the user's other WIP alone.

---

## 4. Outstanding work, in priority order

### 4.1 The repeat is bent, not removed *(the user's stated goal, still open)*

The warp bends the lattice and the macro field breaks its luminance signature, but the same texels
still recur every tile. The only thing that removes it is **stochastic (hex-grid) sampling**, at
3× the fetches on albedo/normal/mask. That is a real budget decision, not a free win — and the
funding story from handoff 2 does not exist.

**The warp is measured, not assumed** (`phase9-warp-off-control` vs `phase8-grass-clumped`,
`_TarsiegeTileWarp` 0 → 10, nothing else changed): frame cost **−1.2% to +0.3%, i.e. inside the
harness's own noise**, while **33–48% of pixels move** (mean |Δ| 2.0–7.9 per bookmark). It is
doing real work for free. Alignment was verified by diffing the sky strip — 0.000 on every
bookmark but `base_wide`, so the pixel deltas are the shader and not a camera that drifted.

Cheaper levers before hex-grid sampling: `_TarsiegeMacroStrength` is at 0.22 (±9% typical, ±22%
extreme) and has room; the warp is at 10 m of a ≤17%-stretch budget and could go further before
the stretch reads.

### 4.2 Grass, the rest of it

Placement is no longer a lattice, but two things remain from handoff 2 §4.2: blade normals are
still forced **+Y** (the residual over-brightness, which cannot be tuned out of the palette), and
Unity still places instances inside a 4 m cell, so there is a floor on how fine the structure can
get without raising `DRes`.

### 4.3 Enemy silhouette — rim light

Unchanged from handoff 2 §4.3. `SG_TarsiegeRobotArmor.shadergraph` has no fresnel/view/normal node
at all, is hand-authored (no forge writes `.shadergraph`), and carries three targets that must all
survive the edit. The bloom half is landed but **still not visually confirmed** — `thirdperson`
renders the player with no accent because `JetpackVisualController` drives it in `Update`, which an
editor capture never runs. Confirm in the build.

### 4.4 Trax / ski trails

Unstarted, unchanged from handoff 2 §4.4 — including that no scaffolding exists to reuse and that
a single-instance `ScriptableRendererFeature` design leaves three tiers with garbage uniforms.

### 4.5 Team assignment

Unchanged and still gating every cosmetic silhouette fix in multiplayer. A roster service is a
design act: bring a proposal, do not decide it.

---

## 5. Reported, deliberately NOT fixed

- **PlayMode carries 7 reds that are not in the ledger, and they are NOT from this session.**
  13 fail (95/82/13/0) against 6 recorded rows. **Proven inherited by control:** with this
  session's six source files reverted to `HEAD` (forge outputs left in place), the *identical* 13
  fail. Five are `System.InvalidOperationException : GroundProbe world query is already bound`
  in `D3bClientSessionPlayModeTests` — the bare-rig / `ISimWorldQuery` binding class the ledger
  header already names; the other two are `C4ShippingSceneBindPlayModeTests`
  ("bit-49 namespace") and `DemoLoopTests.MenuPlayDeathRespawnReturnReplay` ("Boot must hold for
  the menu"). The recorded baseline is 43 commits behind HEAD (`3c642021`). **Not blessed:** two
  of the seven have no root cause I can name, and the owner is the D-3b lane, not this one.
  `reddiff.py --bless` needs a cause, an owner and an expiry — someone who owns those tests should
  supply them.
- **The `DepthNormals` pass does not use the layer array.** It includes URP's own
  `TerrainLitPasses.hlsl`, so it samples `_Normal0..3` — the four *role* TerrainLayers — while
  ForwardLit samples the selected slices. Pre-existing, harmless while nothing reads
  `_CameraNormalsTexture` on terrain, and it would become visible the moment SSAO or decals do.
- **`TarsiegeSliceUV` and the `TARSIEGE_SAMPLE_SLICE` macro were dead** and are deleted (the macro
  would not have compiled against the new frame signature anyway).
- Everything in handoff 2 §5 that was not touched: `ForgeSky` degrading four sky materials,
  `Graphics.CopyTexture` + `Apply()` in `TerrainLayerArrayForge.Pack`, `ForgePrefabsInEditor`
  missing its `forge-graph.tsv` row, `tsv_lint.py`'s one pre-existing finding,
  `LayerAmplitude[0]` contributing 0.000 m.

---

## 6. Definition of done here

```bash
TARSIEGE_LEASE_OWNER=<you> Tools/run-tests.sh EditMode      # SAME or IMPROVED, assert nonzero
```

```bash
RG=Tools/session/rg-shim.sh Tools/boundary/boundary check   # exit 0, ≤ baseline
```

Plus: affected forge re-run — **verify the emitted asset, not the log** · `RunSmoke` → Ok ·
terrain pin green · captures archived to `Artifacts/terrain-look/<phase>/` · **look at the
frames** · build to `Builds/Mac/`.

State at handoff: EditMode **851/808/42/1, reddiff SAME, `new_red: []`** (all four
`TerrainLookTests` green, including the map pin) · PlayMode **95/82/13/0, REGRESSED against a
stale ledger, inherited — see §5** · boundary **exit 0, 15 below baseline** · terrain pin
`8daa330847f9e5706bccc9df62b41a4b` **unmoved across four `ForgeTerrain` runs** · smoke Ok ·
`disp_coverage.py` 4/4.
