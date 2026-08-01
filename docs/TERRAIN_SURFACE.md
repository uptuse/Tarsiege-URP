# Terrain surface: rock and cliffs

How Tarsiege gets cliff relief, and how to reproduce or change it.

Status: working, **not tuned**. Rock amplitude is a diagnostic value and frame time
has never been measured. See [Open questions](#open-questions).

---

## The idea

A tiling material already describes its own surface at every scale: the **depth map**
holds metres, the **normal map** holds centimetres, the **albedo** holds colour. Drive
the heightmap from that same depth map and the ground agrees with the paint by
construction — instead of being an unrelated noise field the texture happens to sit on.

That is the whole technique. Everything below is consequence.

---

## Pipeline

All of it runs inside `TerrainForge.Run()`. Order is load-bearing:

```
BuildHeightmap → ThermalErosion → CreateTerrainData → SetHeights
  ↓
PaintSplats                    ← pass 1: tells the surface pass which material is where
  ↓
TerrainSurfaceForge.Run        ← displaces heights, returns a cavity field
  ↓
PaintSplats                    ← pass 2: slopes changed, so the paint must be re-derived
TerrainSurfaceForge.BiasSplat  ← vegetation into hollows, rock onto ridges
  ↓
TerrainSurfaceForge.BakeOcclusion → Assets/Settings/TarsiegeTerrainAO.png
  ↓
PaintDetails → WriteRockScatter
```

**Why splats are painted twice.** The surface pass needs a painted map to know which
material is where. But displacing changes the slopes the paint is derived from. Paint,
displace, re-derive. `PaintSplats` builds a fresh map each call, so the second pass
replaces rather than accumulates.

### Reproducing

```bash
# Editor must be CLOSED (batch mode needs the project lock).
Unity -batchmode -quit -projectPath . -executeMethod Tarsiege.EditorBuild.Pipeline.ForgeTerrain
Unity -batchmode -quit -projectPath . -executeMethod Tarsiege.EditorBuild.Pipeline.ForgeMaterials
Unity -batchmode -quit -projectPath . -executeMethod Tarsiege.EditorBuild.Pipeline.ForgeScene
```

`ForgeMaterials` must follow `ForgeTerrain` — it attaches the AO map that `ForgeTerrain`
bakes. On a clean project the first `ForgeMaterials` runs before any AO exists, logs that
it skipped, and the shader falls back to white (no shadowing). Run it again afterwards.

Deterministic: seed 1337. Same inputs give the same terrain every time.

---

## The three outputs

### 1. Displacement — `TerrainSurfaceForge.Run`

For every heightmap point, sum each layer's depth map weighted by that layer's **splat
share**, centred on zero so ground moves both up and down.

```csharp
LayerAmplitude = { 1.2f, 2.0f, 62f, 2.5f }   // forest, grass macro, ROCK, mud-scree
ScaleRatios    = { 1.0f, 0.42f, 1.9f }       // each layer's tile size × these
ScaleWeights   = { 0.50f, 0.30f, 0.20f }
```

**Splat weighting replaced a slope gate**, and it is strictly better: the splat already
knows rock lives on cliffs and grass on flats, so each layer's displacement lands exactly
where that material is painted. No slope check needed.

It also costs amplitude — rock is rarely 100% of a mix, usually 0.6–0.8 — which is why
rock reads 62 here but was 40 under the old gate. Same visual result.

**Three scales, not one.** A single 112 m tile repeats visibly across a 250 m cliff.
Three patterns at different rates don't realign for a very long way.

**Mip selection is mandatory.** Sampling a small tile on a 2 m grid steps hundreds of
texels per point and aliases into noise. `PickMip` picks the smallest mip whose texels
are no finer than a terrain sample.

**Bases are protected.** `SiteProtectRadius` 190 m + 90 m feather around SiteA/SiteB.
SceneForge seats buildings on the terrain afterwards; an undulating plateau puts a base
hall on a slope.

### 2. Splat bias — `TerrainSurfaceForge.BiasSplat`

Green layers gain weight where the surface is concave; rock and scree gain on ridges.
`SplatBiasStrength` 0.35, `HollowLayers {0,1}`, `RidgeLayers {2,3}`.

This is how "grass in the crevices" is expressed. **Geometry grass is disabled in this
project** — `PaintDetails` clears `detailPrototypes` and keeps a material meadow — so
there are no detail instances to bias. Doing it in the splat gets the same read for free.

### 3. Baked occlusion — `TerrainSurfaceForge.BakeOcclusion`

Horizon sampling: from each point, look out in 8 directions and record how high the land
rises. Writes `Assets/Settings/TarsiegeTerrainAO.png` (1024², single channel, linear).

```csharp
AoResolution = 1024;  AoDirections = 8;  AoSteps = 12;
AoReachMetres = 35f;  AoStrength = 0.3f;
```

**Keep the reach short.** A first pass used 90 m at 0.75 strength; inside a cliff bowl
every point saw rising land in most directions and the whole face went muddy. Long-range
darkening also duplicates work the sun already does with real shadows. This wants to
catch gullies and the foot of a wall, nothing bigger.

---

## The shader — `Tarsiege/TerrainTriplanar`

A fork of URP's `TerrainLit` in `Assets/Shaders/Terrain/`, three files. Two changes:

**Triplanar rock.** Terrain UVs are a top-down projection of world XZ, so on a vertical
face the UV barely advances and the texture smears into vertical streaks. On steep ground
the rock layer (index 2) is sampled projected on all three world planes and blended by
the face normal. Only layer 2 — it is what gets painted on cliffs, and doing all four
would quadruple the sample count for surfaces that are never steep.

**Baked occlusion.** One texture read with the main terrain UV, multiplied into occlusion.

Material defaults (`MaterialForge.CreateTerrainTriplanar`):

| property | value | note |
|---|---|---|
| `_TriplanarScale` | `1/112` | **must match** the rock TerrainLayer's tileSize |
| `_TriplanarStrength` | 1.0 | |
| `_TriplanarSlopeStart` / `End` | 0.25 / 0.55 | where world-projection fades in |
| `_TriplanarSharpness` | 5.0 | plane blend hardness |

Shipped as a **separate** material from `M_Terrain`. `SceneForge` prefers it but checks
`ShaderUtil.ShaderHasError` first — a shader that fails to compile still produces a
perfectly valid material asset, and assigning it renders all 4 km of terrain magenta.

**Normals are NOT triplanar.** See rejected approaches.

### Diagnosing shader errors

Batch mode reports only `All subshaders removed`, which is useless, and it also emits
that warning spuriously when running without a graphics device. Use:

```bash
Unity -batchmode -quit -projectPath . -executeMethod Tarsiege.EditorBuild.Pipeline.ReportShaderErrors
```

That dumps `ShaderUtil.GetShaderMessages` for everything under `Assets/Shaders`.

---

## Hard limit

**The heightmap has a point every 2 m** (2049 across 4096 m). Nothing finer than roughly
4 m can exist as shape, at any amplitude. Close-range rock detail is the normal map's
job, not this pass's.

An attempt at 13 m and 31 m bump sizes proved it: those resolved to 4×4 and 8×8 pixels of
source data — no information — while still consuming half the height budget, so the
result came out **flatter** than larger sizes despite a higher amplitude ceiling.

Raising the heightmap to 4097 (1 m) is the only way to get finer geometry. That is 4× the
heightmap data and more terrain rendering work, and it has not been costed.

---

## Rejected approaches

Both are still in the repo, intact and uncalled, because a height field cannot do
overhangs and these are the fallbacks if that ever matters.

**Mesh ribbons** — `CliffRibbonForge.Build`. Placed 438 Poly Haven scans along contour
chains. Retired because it bought silhouette only where meshes stood, cost draw calls,
and added 252 MB to the build. Re-enable by uncommenting the call in `TerrainForge`.

**Contour-course sculpting** — `CliffRibbonForge.Sculpt`. Cut stepped terraces into the
heightmap along the same chains. Retired because evenly spaced benches read as an
**open-pit quarry**, not a cliff.

**Rock-only roughing** — `CliffRoughForge`. The direct ancestor of `TerrainSurfaceForge`:
same idea, rock layer only, slope-gated. Superseded.

**Triplanar normals** — attempted, reverted. World-space normals were combined with a
whiteout blend and returned to tangent space by swizzling components. That is not a valid
transform. Every steep pixel got a wrong normal, lighting went dark and flat, and the
cliff looked worse than the stock shader. Doing it properly needs the terrain's actual
tangent frame plumbed into `SplatmapMix`.

---

## Gotchas

**Layer slugs must be fetched.** `AssetFetcher.TerrainSlugs` and `TerrainForge.LayerDefs`
drifted apart historically — the fetcher pulled six slugs, only one of which the terrain
actually paints. Three layers had **no depth map at all**, so displacement silently ran
on one layer. If `[TerrainSurface] Displaced from N/4` reads less than 4/4, that is the
cause; run `Pipeline.FetchAssets`.

**Two texture roots.** Layers are built from `Assets/ThirdParty/Textures/Terrain/`, but
`AssetFetcher` writes to `Assets/Textures/Terrain/`. `TerrainSurfaceForge` tries both.

**Textures are gitignored.** Both roots are excluded (re-fetchable, ~2.8 GB), as is
`TarsiegeTerrain.asset` (179 MB, rewritten every forge). A fresh clone needs fetch +
forge before the scene is usable.

---

## Open questions

**Frame time is unmeasured.** Since the last real reading — 40 FPS / 26.0 ms / gpu
26.1 ms, taken in-game facing the cliff — this has added triplanar sampling, four-layer
displacement, a splat bias pass, and a per-pixel occlusion lookup across the whole
terrain. Nobody has re-measured. Read the in-game HUD at that same cliff; a headless
benchmark measures the spawn point instead, which is not the interesting case.

If it is slow, the cheap A/B is: swap the terrain to stock `M_Terrain`, rebuild, re-read.
Same geometry, no triplanar, no AO — the gap is exactly the shader cost, which separates
"shader too expensive" from "craggy geometry too expensive".

**Rock amplitude 62 is not a settled value.** It was reached by cranking to an absurd
setting to prove the mechanism was working at all, then partially backing off. It has
never been judged on foot, and craggy terrain changes how skiing plays.

**Ground layers are unjudged.** Forest floor, grass macro and mud displace at 1.2–2.5 m,
which is invisible from any distance. Only a walk will show whether they help.
