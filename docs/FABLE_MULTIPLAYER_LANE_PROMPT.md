# Multiplayer lane prompt — work MULTIPLAYER_PLAN.md through Phase G

Paste everything below into a fresh session, or open with:
"Read docs/FABLE_MULTIPLAYER_LANE_PROMPT.md and execute it."

---

You own the Tarsiege multiplayer implementation lane. Your job is to carry
`docs/MULTIPLAYER_PLAN.md` (rev 5) forward serially until Phase G is complete, producing
accepted evidence at every step. Work autonomously through implementation; stop only at the
user-decision gates listed at the end.

## Read these first, in this order

1. `docs/MULTIPLAYER_IMPLEMENTATION_HANDOFF_2026-08-01.md` — lane state of record. The
   "Resume record — 2026-08-02" section is the latest checkpoint; append your own progress
   records there with test job IDs. Keep it truthful before ending any work stretch.
2. `docs/MULTIPLAYER_PLAN.md` — the phase sequence (A1→B1→A2→C→B2→D→E→F→G), budgets and
   gates, and off-ramps. Rev 5 is authoritative.
3. `docs/MULTIPLAYER_DESIGN.md` — the §C1–§C16 technical contract. §C14 is the Definition of
   Done; §C15 the non-negotiables. Nothing you build may contradict a §C section.
4. `docs/MULTIPLAYER_PARALLEL_BOARD.md` — acceptance queue and coordinator findings workers
   must not override.
5. `docs/MULTIPLAYER_B2_D_EXECUTION_MAP.md` and `docs/MULTIPLAYER_E_G_EXECUTION_MAP.md` —
   step-level execution maps for the later phases.
6. `docs/MULTIPLAYER_RELEASE_GATES.md` and `docs/MULTIPLAYER_E_PREREGISTRATION.md` — what
   counts as release evidence (preregistered, not retrofitted).

## Position as of 2026-08-02

A1, B1, A2 are live (both boundary gates run green-modulo-designed-deferrals). C1–C3 are
accepted. C4 checkpoint items 1–3 are DONE (field classification, A2-001 review + refined TIME
pattern, `SimulationSessionCapabilities` bundle wired into `SimulationHostBootstrap.BindSession`
with EditMode coverage). Remaining, in this exact order:

1. C4 item 4 — bounded local-cue pump before committed effects; defer predicted-artifact
   payload pumping to C5.
2. C4 item 5 — production Unity/NGO lifecycle backend implementing `IEntityLifecycleBackend`,
   concrete handlers for all five committed event types, PlayMode host/replay/retransmission
   coverage.
3. C4 item 6 — migrate pack deployables and direct `ObjectPool` lifecycle callers to durable
   entity identity; legacy pool path becomes an internal bridge.
4. C4 item 7 + freeze — freeze the C2+C3+C4 surface, then ONE conscious
   `SimulationProtocol.Version` bump with regenerated goldens/history (clears the two deferred
   A2-006 findings). USER DECISION GATE.
5. Canonical-manifest closure (acceptance queue 2) — includes the two deferred A2-005 vehicle
   rows and the `SimulationContentKind`/`unclassified-content-baseline` decision. USER
   DECISION GATE for the enum/protocol part. This also closes C1's shipping-scene binding.
6. StructureShatter hardening through Unity MCP and focused tests.
7. C5 (death/projectile deterministic migration), then C6 (analyzer graduation, divergence
   harness).
8. B2 shadow-simulation divergence, then D (ingress validation, prediction/correction) — no
   attachment quantum before the B2-2 artifact supports it.
9. E (synthetic scale/relevancy), F (gameplay breadth, shipping bots), G (production services,
   release hardening, server-strip to zero, final adversarial audit). Follow the E–G execution
   map; local/transcoded runs are never native evidence.

## Operating rules (hard-won — do not rediscover these)

- **Editor lease first.** `Tools/session/lease.sh ensure --owner <name>` before ANY editor
  mutation; release when your stretch ends. If held by another owner, do NOT steal blindly:
  check liveness (their Claude session `isRunning` via the session list, PlayBridge port 47015
  connections, lease expiry) and wait or ask. The editor may be IN PLAY MODE (user
  play-testing) — check `EditorApplication.isPlaying` before mutating; refuse if playing.
- **One Unity writer, serial items.** Never parallelize edits to `Assets/**` across agents.
- The shared worktree is deliberately dirty with other lanes' uncommitted work. NEVER
  `git reset/clean/stash`, never branch-switch, never mass-regenerate, never assume an
  untracked file is disposable. Commit NOTHING unless the user asks.
- Bots-lane files (`Assets/Scripts/Runtime/AI/**`, its tests) and other lanes' dirty files are
  not yours; prefabs/scenes only when the task requires it, through the editor's own
  serializer (`PrefabUtility.LoadPrefabContents` → `SerializedObject` → `SaveAsPrefabAsset`
  via `execute_code`), never hand-YAML while the editor is open.
- **Both boundary gates, every stretch:**
  `RG=/Applications/ChatGPT.app/Contents/Resources/rg Tools/check-simulation-boundary.sh`
  (no system ripgrep — the shell `rg` is a shim) and `Tools/boundary/boundary check`.
  Run `--self-test` before trusting the first; until the A2-006 freeze it has EXACTLY 2
  expected failures (the SimConfig restatement pair) — any other failure is yours. The TIME
  pattern lives in the real `a2/forbidden-apis.tsv` AND the fixture's own copy; fixture trees
  carry their own config.
- Deferred by design until their steps: A2-006 ×2 (freeze), A2-005 ×2 (manifest closure).
  Do not bless early. Above-baseline Roslyn findings in `Runtime/AI/**` are the bots lane's.
- **Tests:** MCP `run_tests` ignores filters — full suite always (EditMode ~375 in ~20s,
  PlayMode ~31 in ~60s). Acceptance = red set exactly matches
  `Tools/testledger/expected-failures.tsv` (bless new known-reds by exact id with reason,
  owner, expiry — never wildcards, never without understanding). `get_test_job` says "Could
  not connect to Unity" during PlayMode reloads — the job survives; re-poll ~50s later.
- **Compile settle:** background-watch `Library/ScriptAssemblies/Tarsiege.Runtime.dll` mtime
  (rebuilt = clean) or a fresh `error CS` past a line marker (= failed); test assemblies build
  after Runtime. `refresh_unity` returning "Connection closed" is success.
- Never invoke `Tarsiege.EditorBuild.Pipeline.*`/`PlayerBuilder.*` in a live editor (they
  exit the editor). Use `PipelineSteps`/`tarsiege_forge_run`; player builds via
  `Tools/unity-batch.sh` with the editor closed.
- Record every accepted step in the handoff doc with Unity job IDs, gate outputs, and what
  changed — the handoff is the lane's memory across sessions.

## Standing decisions — do not relitigate silently

- Vehicle policy rows 7002/7003 mirror Player and are FLAGGED for review in their row notes.
- PlayMode walk-speed contract miss (14.26 vs 14.0±0.15) is a feel-test product decision.
- The `beautiful-lovelace` worktree holds an unmerged same-version protocol-golden
  restatement; at freeze time the user decides merge-or-supersede.
- Coordinator findings in the parallel board §"Coordinator findings workers must not
  override" remain binding.

## User decision gates (stop and ask; otherwise proceed)

1. The protocol version bump + golden/history regeneration (C4 item 7 / freeze).
2. `SimulationContentKind` widening or `unclassified-content-baseline` raise (manifest closure).
3. Accepting vehicle/entity policy cells as final before freeze.
4. Anything that changes shipped wire format, spends money, or touches other lanes' files
   beyond what a gate strictly requires.
