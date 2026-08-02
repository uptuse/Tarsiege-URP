# StructureShatter hardening proposal

This directory is an isolated handoff package. Nothing under `Assets/` was changed or imported.

## Contents

- `StructureShatter.cs.proposed` — full replacement for
  `Assets/Scripts/Runtime/Presentation/StructureShatter.cs`.
- `StructureShatterEditModeTests.cs.proposed` — focused EditMode contract tests.
- `StructureShatterPlayModeTests.cs.proposed` — bounded-lifetime, same-frame reuse, and teardown tests.
- `ROLLOUT.md` — sole-writer application and Unity MCP validation checklist.

## Contract coverage

| Requirement | Proposed mechanism |
|---|---|
| Server compile/runtime inert | `UNITY_SERVER` compiles only serialized fields plus no-op public seams; ordinary `-role=server` is rejected from immutable `LaunchConfigProvider` before `Awake`, and server roles never bind `Health.Changed`. |
| No server visual/physics work | No server callbacks are compiled; runtime server-role guards precede collection, subscription, proxy creation, renderer/collider changes, or stepping. |
| Collider safety | The authored source never moves or receives a Rigidbody. Its entire collider subtree is disabled before the colliderless proxy launches and restored only after the proxy reaches the authored source pose. |
| Bounded debris | `maxActiveDebris` caps live proxies. Non-positive, NaN, or infinite lifetime fails closed to hidden-at-home; expiry reclaims immediately. |
| Late join / replay | `SeedHealthState` applies hidden/attached state without allocating a proxy. Strictly increasing confirmed revisions suppress duplicates, retained history, stale snapshots, and reordered cues. |
| Hysteresis | Repair must exceed the detach threshold by the clamped `healthHysteresis` dead band. |
| Destroy/re-detach race | One persistent colliderless proxy/body per piece is reused. Normal detach, return, reclaim, and re-detach never call `Destroy` or add/remove generated components. |
| Reclaim/teardown | Disabled components settle every active proxy; reclaimed proxies are inactive children; owner teardown reparents any active proxy before owner destruction. |
| Stable AutoStage | Direct-child piece roots are unique. Ordering uses pose-independent mesh-local bulk then ordinal sibling-index path, with at least one un-staged core. |
| No nested duplicates | Every matched descendant canonicalizes to its direct child under the structure; a `HashSet<Transform>` makes the first stage the sole owner of that subtree. |

## Integration boundary

Offline compatibility may consume `Health.Changed`. Multiplayer must not: its snapshot adapter calls
`SeedHealthState(current, max, revision)`, and its post-confirmation adapter calls
`ApplyConfirmedHealthState(current, max, revision)`. Revision `0` is seed-only; confirmed revisions
start at `1` and increase monotonically for the structure lifetime. Cosmetic debris remains local-only,
has zero bandwidth, and must not enter network prefab, entity lifecycle, rollback, or content-hash tables.

## Exact limitations

- This worker did not apply or compile the proposal in Unity, because the main checkout is the sole
  Unity MCP writer.
- No scene, prefab, material, asmdef, script, `.meta`, or project setting under `Assets/` was changed.
- The multiplayer snapshot/commit caller does not yet exist in this package; rollout must wire it
  before enabling the component in a networked scene.
- AutoStage intentionally groups all renderers below one direct structure child into one piece. A
  prefab that needs finer artistic staging must author stable `partPath` entries explicitly.
- Proxy visuals cover `MeshRenderer` + `MeshFilter` and `SkinnedMeshRenderer`. Other renderer types
  fail closed to hidden-at-home without a flying cue.
