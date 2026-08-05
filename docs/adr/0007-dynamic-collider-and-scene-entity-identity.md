# ADR-0007 — Dynamic collider and scene-entity identity

**Status:** Decided (2026-08-05)
**Decided by:** frontier-tier adversarial design review, binding under the user's 2026-08-02
delegation, on the manifest-closure step 3 STOP.

## Context

C2 froze one rule for simulation world queries: every collider a query returns must resolve to a
stable identity, and an unknown collider is a named failure, never a substituted result
(`SimColliderRegistry.ResolveOrThrow`). Step 2 of manifest closure gave the STATIC map that
identity — forge-authored `SimColliderAuthoring` stamps, hashed as manifest row 6101.

That left the world's moving half without any identity at all, and the gap was not the small one
the execution map assumed. Three facts collided:

1. `GroundProbe` — the movement query every player runs every substep — queries
   `GameLayers.GroundMask`, which includes the **Deployable** layer. The scene's six target dummies
   sit on that layer, as does every pack deployable: turret, inventory/vehicle station, pulse and
   motion sensors, satchel, mine, drone.
2. The registry is built once at bind and sealed, so an object that spawns after bind can never be
   in it — and a ground query that touches it latches a fatal.
3. Nothing gave a scene-placed gameplay object an entity id. `LifecycleEntityTag` covers pooled
   spawns, `SimulationSpawnedEntityIds` reserves bit 50 for simulation-spawned entities, avatars
   allocate upward from bit 48. A scene-authored dummy had no id to be.

So no layer mask existed that let the shipping scene bind: include Deployable and the registry
fails closed on six unauthored colliders; exclude it and the first ski landing on a dummy is a
crash. Binding the sandbox would have converted a playable world into a guaranteed fatal.

## Decision

**R1 — Instance identity is not content.** Row 6101 stays `StaticLevel`-only and gains no sibling
row. A scene entity's instance id adds nothing the map revision does not already carry, and hashing
it would tie the content agreement to spawn bookkeeping. Whether a map spawn seed belongs in the
hash is a separate question, parked as acceptance-queue item 8 behind the per-entity late-join
policy and settled before step 4 gates connections.

**R2 — The registry gains exactly one controlled mutation door, owned by the lifecycle backend.**
Static bindings remain bind-time and forge-authored. `RegisterDynamic` / `UnregisterDynamic` are
reachable only through a `SimColliderRegistrationToken` that the registry issues **once**, at bind,
to the session composition, which hands it straight to the entity lifecycle backend. There is no
public register on the registry and gameplay code cannot mint collider identity mid-tick. Every
precondition fails closed: a static class, a zero entity id, a forge-half id, a duplicate id, an
already-bound collider. Everything else still resolves through `ResolveOrThrow` and latches fatal.

Because registration and unregistration hang off the authoritative spawn/despawn paths, the
registry's dynamic contents are a **pure function of the lifecycle journal** — rollback coherence
comes from having one mechanism rather than from reconciling two.

The scene's own dynamics are adopted at bind, the way offline avatars are: identified per R3,
registered through the same door, registered **once and kept**. A dummy dying disables its collider;
it does not stop being that dummy.

**R3 — Two derivations, no allocators.**

- Entity ids: `SceneAuthoredEntityIds`, namespace **bit 49** (avatars `1<<48`, scene-authored
  `1<<49`, sim-spawned `1<<50`), low bits FNV via `StateHashBuilder` over the object's stable scene
  key — the same hierarchy-path-with-`name#occurrence` derivation the collider forge uses, now
  shared from one place so the two sides cannot drift. Zero remaps to 1; a collision is a named bind
  failure.
- Collider ids partition at **bit 31**: clear = forge-authored, set = lifecycle-derived. The forge
  folds its FNV output into the low 31 bits; dynamic ids are FNV over (entity, collider ordinal
  within that entity) with bit 31 forced set, so a pooled re-rent for the same entity re-derives the
  same ids instead of minting a twin.

**R4 — The adopted scene dynamics are `ServerOnlyDynamic`.** No enum change:
`SimColliderClassMask.PredictorDefault` already excludes that class, so a predicting client does not
see them. Promoting any of them to `DeterministicDynamic` is C5/B2 prediction policy, not this
decision.

## Consequences

- **The 623 static collider ids changed once**, when the forge started masking to 31 bits, and row
  6101's payload and the manifest hash moved with them. Legal exactly because this landed
  pre-freeze, while the hash gates nothing.
- A sealed-but-for-one-door registry is a weaker invariant than a sealed one. The door is narrow by
  construction (one token, one holder, fail-closed preconditions) but it is a door, and a future
  backend that forgets to unregister leaks id space for the life of the session.
- A backend composed without a registry registers nothing and behaves as it did before. That is the
  focused-test composition; the shipping composition always binds one. A production path that forgot
  to bind the registry would silently register nothing — the residual this ADR is least happy about.
- A collider destroyed out from under a live registration (scene teardown) leaves an unreachable
  stale entry. Unreachable because PhysX cannot return a destroyed collider, and the registry dies
  with the session.
- Nothing here touches the wire. Adoption is a pure function of the loaded scene, so peers agree
  without exchanging a message. Whether an adopted entity's spawn/despawn should ever ride the wire
  as a lifecycle event is C5+ work and deliberately unanswered.

## Evidence

Falsified if: two peers loading the same scene derive different scene-authored entity ids or
different collider ids; a forge re-run renumbers ids that did not move; a lifecycle-derived id
collides with a forge-authored one; the registry's dynamic contents ever disagree with the lifecycle
journal after a rollback; or a simulation query resolves a hit onto the wrong entity.

Supersedes nothing. Extends the C2 world-query contract recorded in `MULTIPLAYER_DESIGN.md` §C6 and
the map/collider revision contract in §C8.
