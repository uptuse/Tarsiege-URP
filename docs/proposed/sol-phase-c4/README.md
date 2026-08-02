# Sol C4 proposal — lifecycle and committed effects

This directory is the complete C4 proposal. It does not trust or depend on
`docs/proposed/phase-c4/**`, changes no `Assets/**` file, and is designed to compile against the
current C1 contracts. Each `.cs.proposed` header names its integration target.

## Delivered contract

| File | Contract |
|---|---|
| `SimulationEventProtocol.cs.proposed` | Identity v2, bounded 39-byte codec, trusted-only v1 migration, explicit authority epoch + origin stream + event type. |
| `CommittedEventLedger.cs.proposed` | Fixed-capacity dedup/pending/ready storage, bounded payloads, replay suppression, monotonic frontier, rollback + retransmit trimming, reconnect reset. |
| `PredictedArtifactRegistry.cs.proposed` | Fixed-capacity `PredictionId` registry with tick timeout, merge/cancel, stable-identity validation, and required backend capabilities. |
| `EntityLifecycleService.cs.proposed` | Real `IEntityLifecycle`; authority validation, bounded idempotence history/journal, stable active identity, predicted merge/cancel, pooled reuse checks, atomic session reset. |
| `LocalCuePolicy.cs.proposed` | Layer 2b at-most-once history, bounded payload/history, replay and confirmation suppression, irreversible sink failures consumed rather than retried. |
| `SimulationEventSink.cs.proposed` | Live replacement for `C1UnavailableEventSink`; explicit tick scope and event-type-to-stream classification; rejects mutation/artifact misuse. |
| `CommitAdapter.cs.proposed` | Required typed handlers, no unknown-type no-op, dequeue-before-apply at-most-once policy, and an `ISimSystem` fixed to `CommitConfirmedEffects`. |
| `C4DeterministicTests.cs.proposed` | EditMode deterministic coverage. |
| `CommittedEventPlayModeTests.cs.proposed` | PlayMode replay + reliable-retransmit coverage. |

All collections have construction-time bounds. Backend/handler constructors reject missing,
unready, zero-output, identity-unstable, non-pooling, or authority-blind capabilities. Rejections
carry stable machine-readable codes; there is no null, success-no-op, or plausible empty fallback.

## Identity-v2 protocol migration

The old tuple `(sourceEntity, gameTick, actionSequence, perActionOrdinal)` is insufficient: a
restarted authority can reuse it, and two protocol event types can alias. V2 identity is:

`(authorityEventStreamId, originStream, sourceEntity, gameTick, actionSequence, perActionOrdinal, eventType)`

- `authorityEventStreamId` is a nonzero authority-issued epoch. It stays stable while the same
  reliable stream survives a transient reconnect; a restarted/reseeded stream gets a new value.
- `originStream` is an append-only byte: player action, server, projectile, or environment. A server
  event still requires a nonzero server action sequence; zero is rejected by the identity constructor.
- `eventType` is part of equality, hashing, sorting, and the canonical wire encoding.
- Wire v2 is exactly 39 little-endian bytes and rejects wrong length, unknown stream, zero required
  fields, v1, and unknown versions before constructing an identity.
- Live v1/v2 mixed sessions fail the handshake. The integration changes
  `SimulationProtocol.Version` from 1 to 2 and advertises `CommittedEventProtocol.IdentityVersion`.
  There is no negotiated downgrade.
- `MigrateTrustedV1` is only for offline archives/replays where trusted metadata supplies the exact
  authority epoch, origin stream, and event type. Network ingress must call `AcceptWireVersion` /
  `CommittedEventIdentityCodec.TryRead`; it must never call the trusted migration.

## Required production bindings

`EntityLifecycleService` deliberately separates policy from Unity/NGO mechanics to preserve the
existing assembly direction (`Runtime → Simulation.Unity`, `Networking → Runtime`) and avoid a new
cycle. The production backend lives in `Tarsiege.Networking`, calls the now-internal `ObjectPool`,
owns NGO spawn/despawn/merge, and must advertise every `Required` capability. It must return an
`IEntityLifecycleInstance` whose stable `EntityId` is independent of pooled `GameObject` reuse; the
service throws if the returned identity/content/liveness is inconsistent. `NetworkSessionBridge`
constructs that backend and injects the completed capability bundle into `SimulationHostBootstrap`.

The adapter handlers live in `Tarsiege.Runtime`. Each event type has exactly one ready handler that
owns all of its required `GameEvents`, VFX, audio, UI, telemetry, and progression outputs. Unknown
types stop the pump. No handler subscribes to `Health.Died`: C5 later changes predicted death to
state and routes confirmed despawn/death through this channel.

## Exact integration and Unity MCP order

1. Open this exact worktree in Unity 6000.5.3f1. The MCP package is already declared in
   `Packages/manifest.json`. Read `mcpforunity://instances`, call `set_active_instance`, then read
   `mcpforunity://project/info`. Stop unless `projectRoot` is exactly
   `/Users/koshy/.codex/worktrees/c015/Tarsiege-URP`.
2. Read `mcpforunity://editor/state`; wait until `advice.ready_for_tools=true`, not compiling, not
   updating, and not in Play mode. Read the Console errors/warnings and retain that baseline.
3. Through Unity MCP script creation, integrate in dependency order: event protocol, ledger;
   predicted registry, lifecycle service; local cue policy, event sink, commit adapter; then tests.
   Do not copy the interrupted `phase-c4` files.
4. In the same protocol change, bump the global handshake to v2, serialize the 39-byte identity,
   generate/replicate the authority stream epoch, reject v1 live peers, and reset ledger/cue/service
   baselines on reconnect or hard snap. Use `refresh_unity(scope="scripts", compile="request",
   wait_for_ready=true)`, reread editor state, then `read_console(types=["error","warning"])`.
5. Add the concrete `ObjectPool` + NGO backend in `Tarsiege.Networking`; add typed commit handlers in
   `Tarsiege.Runtime`. Use Unity MCP asset/script inspection to verify actual `NetworkObject`, prefab,
   and handler types. Make `ObjectPool` internal and preserve both existing
   `SubsystemRegistration` resets. Do not modify serialized YAML directly.
6. Add capability injection to `NetworkSessionBridge`/`SimulationHostBootstrap`. Construct and reset
   ledger, cues, predicted registry, lifecycle backend/service, event sink, handlers, adapter, and
   pump before binding `SimContextFactory`. Replace both C1 unavailable C4 capabilities in that same
   change; never install a temporary no-op. Bracket every pipeline tick with event-sink
   `BeginTick`/`EndTick` and register `CommitAdapterSystem` last at `CommitConfirmedEffects`.
7. Add the Editor tick-scope guard to every `GameEvents.Raise*`/`Notify` entry point. Simulation calls
   must throw; only commit handlers and presentation callers may raise. Do not migrate `Health`,
   projectile, or weapon callers in C4—C5 owns those caller changes, and `Health.Died` must not be a
   temporary commit source.
8. Refresh/compile again via MCP, wait for domain reload, and require zero new Console errors. Run
   MCP EditMode tests with group/name filter `Tarsiege.Tests.Lifecycle`; wait for the job and inspect
   every failure. Run MCP PlayMode tests with filter `CommittedEventTests`; wait for completion, exit
   Play mode, then read the Console again. Do not report green from a submitted job ID alone.
9. In Play mode, force a predicted death/replay, triple reliable retransmit, predicted merge,
   tick-timeout cancel, reconnect baseline reset, and a new authority stream epoch. Inspect Console
   codes/counters and the HUD: one committed line, one local cue, no replay line, no duplicate object,
   stale old-stream input rejected. Capture MCP screenshots only for the presentation/HUD evidence;
   code-only ledger assertions come from test results.
10. Final scope gate: `rg -n "ObjectPool\.(Rent|Return)" Assets/Scripts/Runtime` may retain only the
    lifecycle backend and presentation-role uses allowed by C4. Inspect the Unity hierarchy,
    compilation state, Console, test jobs, and `git diff` before committing.

## Validation performed in this proposal lane

- Unity MCP connected to `Tarsiege-URP@47449e40` on Unity 6000.5.3f1 and was responsive/ready.
  Its Editor was attached to `/Users/koshy/Tarsiege-URP`, not this worktree, so it was used only for
  project/package/console inspection; no import, test, scene, or mutation claim is made for this
  proposal snapshot.
- The proposal sources were compiled with Unity's bundled Roslyn toolchain against the current
  `SimulationPrimitives`, `SimulationCapabilities`, `SimulationState`, and `SimulationPipeline`.
- An isolated NUnit run using Unity's bundled .NET SDK passed all 16 deterministic tests. This is
  source-level evidence, not a substitute for the MCP integration gate above.
