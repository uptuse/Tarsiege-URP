# Handoff — terrain look, session 2

Supersedes `TERRAIN_LOOK_HANDOFF.md`, which is now **stale in several load-bearing places** — see
§1. Read this instead. Written at the end of the session that produced `75949d97` → `93e70bb`
(11 commits) on `claude/hud-playtest-fixes`.

---

## 1. Corrections to the previous handoff — read before trusting it

| It said | Actually |
|---|---|
| `TerrainForge.cs`/`TerrainSurfaceForge.cs` carry an in-flight revert; any forge run re-rolls the map | **False.** That half landed in `d354e7fa`. The tree was already coherent. |
| `instantDayNight = true` is uncommitted in `SkyDirector` | **Committed and clean**, landed in `a8ac39a9`. |
| Bake wetness into the ecology map's alpha | **Wrong map.** Its alpha is the signed value term and RGB the palette — all four channels in use, and it is sRGB, the wrong encoding for a linear mask. |
| §4.1b "MicroSplat replacement" as top-4-of-N | Works, but breaks every existing consumer. Use **roles** — see `docs/TERRAIN_SURFACE.md`. |

**The real risk it never mentioned:** `AestheticForge` emitted `ArtDirection.asset` from a bare
`CreateInstance`, so the C# field initializers *are* what the forge writes. Five atmosphere values
had drifted, and the next `ForgeAesthetics` run would have deleted the entire look (fog mean free
path 650 → 2400). Fixed in `9b939f23`.

---

## 2. What is now true

**The map is locked.** `TerrainLookTests.TerrainMap_IsPinnedToTheApprovedShape` asserts
`md5(GetHeights)` = `8daa330847f9e5706bccc9df62b41a4b`, both plateau heights, a 60 m ring
deviation, the slope histogram and ski-line rock share. Proven to bite (a planted wrong hash fails
with "THE MAP MOVED"). `TerrainFingerprint` (step) writes the numbers to
`Artifacts/terrain/fingerprint.json` — read that when the pin goes red.

**The terrain renders 21 materials, not 4**, via role-based selection + `Texture2DArray`. Full
technique documented in `docs/TERRAIN_SURFACE.md` § *The material palette*. **Read that before
touching any of it.**

**Two new gates exist because the old ones lied:**
- `Tools/run-tests.sh [EditMode|PlayMode]` — Unity `-runTests` → NUnit XML → `ledger.py --nunit`
  → `reddiff.py`. The MCP path **cannot** produce a red-set verdict here (25-failure cap in
  memory, `job.Result` null on failure, `test_names`/`group_names` silently ignored). Use this.
- The capture harness now measures **GPU-synced** frame time. The old `warmup_ms_per_frame` was
  CPU submit time and was blind to a *full* parallax disable. Column renamed
  `gpu_synced_ms_per_frame`; **do not plot the two series together.**

---

## 3. Traps that cost real time this session

1. **"It compiled" proves nothing on the terrain shader.** Two separate bugs rendered flat average
   colour with no shader error and no magenta. Verify by looking at pixels.
2. **Bind-without-declare, twice.** `Material.SetVectorArray` does not serialize into a material;
   a texture not in the `Properties` block cannot be set on a material. Both silently fall back to
   defaults. This was the actual root cause of the "broken" array path, after two wrong diagnoses.
3. **Discard the first capture after any forge that touches a material or shader.** It pays shader
   compilation and texture upload. Every misleading frame-time number this session came from a
   post-forge first run — `vista` read 68 and 77 ms where its steady state is ~53.8.
4. **`forge.sh` topo-orders steps**, so `ForgeMaterials ForgeTerrainArrays` runs materials *first*
   and the binding silently degrades. Run the producer, then the consumer.
5. **`unity-batch.sh` takes a fully-qualified method** when it contains a dot —
   `Tarsiege.EditorBuild.PlayerBuilder.BuildMacClient`, not `BuildMacClient`.
6. **`TARSIEGE_LEASE_OWNER` must match your lease owner** or the batch wrappers refuse; their EXIT
   trap then releases the lease, so re-acquire between runs.

---

## 4. Outstanding work, in priority order

### 4.1 Within-material repeat — the rest of "no visible pattern" *(the user's stated goal)*

Clusters break the pattern **between** regions. A material still tiles at its own size wherever it
is selected — `rock_face_03` repeats every 112 m. This is the handoff-1 complaint ("36 repeats")
and it is **not** fixed.

Standard fix: sample the same slice at a second, much larger scale and overlay, or stochastic
(hex-grid) sampling. Costs fetches.

**Fund it from a measured saving:** `TERRAIN_SURFACE.md` names dominant-layer-only parallax as a
**4× saving**, and parallax is measured at **5–16% of frame**. The role/index encoding makes
dominant-layer parallax natural — you already know which slice dominates. Do that first, then
spend the saving.

### 4.2 Grass sits on a visible lattice *(near-field, arguably the most artificial thing left)*

`primary_route` shows tufts in regular rows. `DRes = ARes = 1024` (4 m cells), `MaxPerCell = 8`,
2.27 M instances ≈ 2.2/cell — exactly the density at which per-cell scatter reads as a grid.
Measure instance positions before changing anything. `DRes = ARes` is deliberate (1:1 with the
alphamap, no resampling) and 2048 doubles the detail maps on an asset already at 783 MB, so weigh
jitter and prototype changes first. Blade normals are also still forced +Y — the residual
over-brightness the previous handoff named, which cannot be tuned out of the palette.

### 4.3 Enemy silhouette — rim light

`SG_TarsiegeRobotArmor.shadergraph` has **no fresnel, view-direction or normal-vector node at
all**. It is **hand-authored — no forge writes `.shadergraph`** — so the Shader Graph editor is
the tool. It carries three targets simultaneously (URP + HDRP + BuiltIn); anything added must
survive all three. Route: `Fresnel` → `Multiply` by a new HDR `_RimColor`/`_RimPower` → into the
existing `Add` on the emission chain, masked by `_ArmorControl` to keep it off the trim.

Context: at 200 m an enemy is a **7 × 3 pixel** full-resolution skinned mesh with **no LOD, no
impostor** (no character prefab has a `LODGroup`) and **no shadow** past 60/90/250 m by tier.

Bloom is already fixed (`ArtDirectionProfile.armorAccentEmissive`, pinned by
`SilhouetteReadabilityTests`), but **it is not visually confirmed** — `thirdperson` renders the
player with no accent because `JetpackVisualController` drives it in `Update`, which an editor
capture never runs. Confirm in a build or play session.

### 4.4 Trax / ski trails

Unstarted. World-space persistent RT, sliding window, players stamp, terrain shader samples.
Does **not** violate the temporal ban (that is scoped to screen-space reprojection). Visual-only,
cannot touch the ski constraint or D-3b.

**No scaffolding exists to reuse:** all three `ScriptableRendererFeature`s are transient
RenderGraph camera-colour blits, and there is **no `Shader.SetGlobal*` anywhere in the project**.
Must copy `TarsiegeAtmosphereFeature`'s static `Instances`/`DriveAll` pattern — features live in
four renderer assets and a tier swap replaces the whole pipeline asset, so a single-instance
design leaves three tiers with garbage uniforms.

### 4.5 Team assignment — gates all silhouette work in multiplayer

`NetworkPlayerOwnership.OnNetworkSpawn:215-217` is `OwnerClientId` parity. Zero wire cost, no
A2-006 bump, but not balancing: host always Alpha, no rebalance on disconnect, offline path has no
sorting at all. **Every cosmetic team fix is invisible in multiplayer until this is real.** A
roster service is a design act — bring a proposal, do not decide it.

---

## 5. Reported, deliberately NOT fixed

- **`ForgeSky` degrades four sky materials.** A forced run nulls `_MainTex` on
  `M_Moon`/`M_Moon_B`/`M_Contrail`/`M_SkyStreak` (the moon loses `moon_albedo_a.png`), changes
  render queue 3000→2940, clears `disabledShaderPasses` and alters blend state. Pre-existing. The
  four were restored with `git checkout` rather than committing a regression, so **the tree
  deliberately does not match fresh `ForgeSky` output for them**. A task chip was filed and the
  session that picked it up landed nothing.
- **`Graphics.CopyTexture` + `Apply()`** in `TerrainLayerArrayForge.Pack` — Unity's docs say do not
  do this (it can upload stale CPU data over the GPU copy) and these sources import
  `isReadable:0`, exactly the warned case. It demonstrably produces correct arrays, so it is
  documented at the site rather than "fixed" blind. **If arrays ever come back garbage or
  machine-dependent, delete that `Apply` first.**
- **`ForgePrefabsInEditor`** is in `PipelineSteps.Table` with no `forge-graph.tsv` row — the
  ungated Table→graph direction. Fails at invocation.
- **`tsv_lint.py`** reports 1 pre-existing finding (`content-manifest.tsv:59`, missing
  `SpinfusorBE.asset`).
- **`TerrainSurfaceForge.LayerAmplitude[0]` contributes 0.000 m** from a 20 m budget; layer 1 gives
  0.074 m from 2.5 m. `FeatureScale` shrinks the sampling scale, so `PickMip` picks a *coarser*
  mip, layers collapse to 4×4/8×8 texels and the surviving mean falls below `LiftBaseline`.
  **Fixing it moves the heightmap, which is the collider** — a gameplay change, and the shape is
  deliberately locked. Same for hydraulic erosion (`HydraulicDroplets = 0`).

---

## 6. Definition of done here

```bash
TARSIEGE_LEASE_OWNER=<you> Tools/run-tests.sh EditMode      # SAME or IMPROVED, assert nonzero
```

```bash
RG=Tools/session/rg-shim.sh Tools/boundary/boundary check   # exit 0, ≤ baseline
```

Plus: affected forge re-run — **verify the emitted asset, not the log** · `RunSmoke` → Ok ·
terrain pin green (or deliberately re-blessed with fresh numbers in the same commit) · captures
archived to `Artifacts/terrain-look/<phase>/` · **look at the frames** · build to `Builds/mac/`.

Current state: EditMode **851/808/42/1, `new_red: []`** · boundary **15 below baseline** ·
terrain pin `8daa330847f9e5706bccc9df62b41a4b` · smoke passing.
