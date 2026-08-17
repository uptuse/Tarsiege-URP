# Silent degradation audit — where the game substitutes a default and keeps going

**Status: PROPOSAL. No code changed by this document.** Per `docs/CLAUDE.md`, `proposed/` is not
code and a proposal is not an integrated phase. Every verdict below is a recommendation for the
owner, not a decision. Line numbers are as of 2026-08-17 on `claude/hud-playtest-fixes`.

A sibling lane is actively editing `SpawnPoint.cs` / `RespawnManager.cs` / `SpawnAllocator.cs`;
findings D1–D3 describe those files as they stood when this sweep ran and may already be fixed.

---

## The disease, stated once

The shipped build launched, connected, spawned a player, and exchanged thousands of network
messages — and was unplayable, because the player stood at a hardcoded fallback position outside
the map. The map file contained 8 valid, active spawn markers. The runtime registry was empty
when asked. 1,277 automated tests passed.

Nothing crashed. Nothing was null. Every subsystem reported success. That is the point: the
codebase is *unusually* good at describing its own degradations — `SpawnQuality` has five named
members and a paragraph of prose for each — and then continuing anyway. The vocabulary of failure
is excellent; the *consequence* of failure is a log line nobody reads in a player build.

Two structural facts generate most of what follows.

### Fact 1 — `RegistryOf<T>` is populated only by `OnEnable`, and "empty" is ambiguous

`Assets/Scripts/Runtime/Core/Registry.cs:62` — every gameplay lookup in this project reads a
static `RegistryOf<T>.Items` list that components add themselves to from `OnEnable`. **15 registry
types** are in use (`TargetableEntity`, `PlayerAvatar`, `Health`, `Waypoint`, `SpotMarker`,
`CarryableFlag`, `SpawnPoint`, `PingMarker`, `TurretBrain`, `PulseSensor`, `JammerField`, `Flare`,
`FlagStand`, …), populated by **15 registrar components**.

For every one of them, an empty list has two completely different causes that no consumer can
distinguish:

1. **The content genuinely does not exist.** A real authoring bug.
2. **You asked before the enable pass ran** — or in a process that loaded a different scene, or
   after `Registries.ResetStatics` cleared everything at `SubsystemRegistration`, or while a
   networked scene load was still in flight.

`SpawnAllocator` names cause (1) explicitly: `SpawnQuality.Fallback` is documented at
`SpawnAllocator.cs:30` as *"a content bug (a team with no markers)"*. It is not always a content
bug. It is byte-identical to "you asked too early", and the game acts on that misdiagnosis by
teleporting the player to the world origin.

This project already knows this disease — from the other side. `docs/MULTIPLAYER_STATE_HANDOFF.md`
§3.4 calls "**OnEnable never runs on `AddComponent`**" *"the highest-yield trap in this repo's test
suite"*, and records that 14 blessed `SpawnAllocation` reds were a fixture misdiagnosis because
spawn points never registered. The trap was diagnosed thoroughly **in tests** and the converse
question — *what if `OnEnable` has not run yet in the shipped build, at the moment we query?* — was
never asked. Same disease, production side, uncaught.

### Fact 2 — the fallback is a documented past failure that was renamed rather than removed

`SpawnAllocator.cs:154-159`:

```csharp
/// Where a team with no markers ends up. Documented rather than incidental: this
/// is the value the old picker returned silently, and returning it silently is how
/// Beta players ended up at the world origin without anyone noticing.
public static readonly Vector3 FallbackPosition = new Vector3(0f, 2f, 0f);
```

The comment describes *this exact bug*, in the past tense, as something that already happened. The
fix applied was to **document** the constant and add a `LogWarning` at one of its four call sites.
The behaviour — ship the player to the world origin and continue — was preserved. It then happened
again, for the same reason, at the same coordinates.

**This is the single most important finding in the audit.** The repair for a silent degradation is
not a better log message. A log line in a player build is not observed by anyone.

---

## Ranked findings

Blast radius scale:

| Rank | Meaning |
|---|---|
| **P0 — match-ending** | The match cannot be played. Everything reports success. |
| **P1 — player-visible** | The player sees something wrong and cannot explain it. |
| **P2 — quietly degraded** | Playable; a system is not doing its job. Only a designer notices. |
| **P3 — genuinely optional** | Graceful is correct. Listed so it is not "fixed" by mistake. |

---

### D1 — P0 — `MatchWorldReset.cs:511` — every bot teleported to the origin, **with no log at all**

```csharp
SpawnAllocator.TryAllocate(avatar.team, NoClock, out SpawnPlacement placement);
avatar.transform.SetPositionAndRotation(placement.Position, placement.Rotation);
```

**Substitutes:** `(0, 2, 0)` + `Quaternion.identity`, for *every AI avatar in the match*.
**Trigger:** the `SpawnPoint` registry is empty for a team at match-reset time — i.e. between
rounds, which is exactly when a networked scene reload is most likely to be in flight.
**Would a player notice?** Catastrophically. Round two begins with every bot stacked in one corner
of the map. This is also the `NoClock` path, so reservations never expire and the without-
replacement guarantee is inert.

**Worse than the exemplar.** `RespawnManager` at least logs. This discards the `bool` return
entirely — the compiler permits it, no analyzer objects, and there is no console line to find
afterwards. This is the highest-blast-radius site in the sweep and it is completely silent.

**Verdict: LOUD DEV-BUILD FAILURE.** A match reset that cannot place bodies must abort the reset
and surface a match-level error, not scatter the roster at the origin. `MatchWorldReset.Run` was
also, per §3.4, a method that had **zero real coverage** for a period.

---

### D2 — P0 — `WorldBoundsSentinel.cs:150` — the void-rescue that can rescue you into the void

```csharp
// No stand in this scene: any spawn placement beats falling
// for ever (TryAllocate outs a fallback even when it fails).
SpawnAllocator.TryAllocate(avatar.team, now, out SpawnPlacement placement);
target = placement.Position;
```

**Substitutes:** `(0, 2, 0)`. **Trigger:** a player falls out of the world, *and* `FlagStand.For`
returns null. Note the compounding — `FlagStand.For` (`FlagStand.cs:83-88`) reads
`RegistryOf<FlagStand>.Items` and returns `null` on empty, the **same** registry disease. One
empty-registry event therefore knocks out both the primary and the backup path.

**Would a player notice?** Yes, and it is self-reinforcing. `(0, 2, 0)` is the corner of the 4096 m
terrain at y = 2. If the terrain surface there is above y = 2 the player is buried; if below, they
resume falling, trip the sentinel again, and are "rescued" to the same spot — a rescue loop with a
cheerful toast reading *"Recovered from the void — returned to base"* on every iteration.

The comment is the tell: it **relies on** the degradation (*"TryAllocate outs a fallback even when
it fails"*). A caller has taken a dependency on the broken behaviour, which is how these become
load-bearing and hard to remove.

> This may already have been observed. The 2026-08 playtest notes record an "S1 void fall". I have
> **not** confirmed that this code path is that incident's cause — treat the connection as a
> hypothesis worth ten minutes, not a finding.

**Verdict: LOUD DEV-BUILD FAILURE**, plus a rescue-attempt counter. A second failed rescue for the
same avatar is a bug report, not a retry.

---

### D3 — P0 — `RespawnManager.cs:82` — the exemplar

```csharp
if (!SpawnAllocator.TryAllocate(playerTeam, Time.time, out SpawnPlacement placement))
    Debug.LogWarning($"[RespawnManager] No {playerTeam} spawn points in the scene — "
                     + "spawning at the fallback position. Run "
                     + "Pipeline.ForgeScene (or Pipeline.PatchSpawnPoints) to author them.");

var go = Instantiate(prefab, placement.Position, placement.Rotation);
```

**Substitutes:** `(0, 2, 0)`. **Would a player notice?** This is the reported bug: outside the map,
no objectives, no enemies, unplayable — while the session, the transport and every test reported
healthy.

The warning is well-written and names the exact remedy. It is also **advice to a developer at an
editor**, emitted into a shipped player's log file. Note too that the remedy it names is wrong for
the observed failure: the scene *was* correctly authored (verified — `content_invariants.py`
reports `clean`, 8 usable markers, well within bounds). Re-running `ForgeScene` would have changed
nothing and cost an hour.

**Verdict: LOUD DEV-BUILD FAILURE.** A spawn that cannot be placed must refuse and report, not
place at a sentinel. `SpawnExhaustionPolicy.Refuse` already exists and already returns `false`
without a placement — the machinery for "refuse" is built and simply is not used for the
no-markers case.

---

### D4 — P0/P1 — `RespawnManager.cs:74-80` — no player prefab, no avatar, match continues

```csharp
var prefab = Resources.Load<GameObject>(TarsiegePaths.PlayerPrefabDir + "Player");
if (prefab == null)
{
    Debug.LogError("[RespawnManager] Missing player prefab at Resources/…");
    return;
}
```

**Substitutes:** nothing — it returns, and the caller does not check. The match runs with **no local
avatar at all**: a black or frozen view, working menus, a live connection.
**Would a player notice?** Yes, immediately, and would report it as "the game doesn't start".

`Debug.LogError` in a shipped player is not a failure — it is a line in a file nobody opens. This
one is now covered statically by `content_invariants.py` (`player_prefab_missing`), which is the
right place for it: **a build-time content assertion, so the situation cannot reach a player.**

**Verdict: BUILD-TIME CONTENT ASSERTION** (done) **+ loud dev-build failure** for the residual
runtime case.

---

### D5 — P1 — `UrpShaders.cs:35-43` — logs an error, returns `null` anyway

```csharp
Shader shader = Shader.Find(name);
if (shader == null)
    Debug.LogError($"[UrpShaders] shader '{name}' not found — …");
return shader;   // ← the caller gets null regardless
```

**Substitutes:** `null`, which downstream becomes magenta error-shader geometry or a throw from
`new Material(null)`.
**Would a player notice?** A magenta world is the most visible failure in the list.

Structurally this is the purest form of the disease: **the check exists, the diagnosis is correct
and well-written, and then the bad value is returned anyway.** The error changes nothing about
control flow. Note the deliberate and correct carve-out immediately below it for dedicated-server
builds, which strip the shader payload — that part is good and should stay.

**Verdict: LOUD DEV-BUILD FAILURE** on the client path (throw in development builds; keep the
server carve-out). Consider a build-time assertion that every shader named here is in Always
Included Shaders — this is a known Unity stripping trap, not a hypothetical.

---

### D6 — P2 — `JetpackPoleSolver.cs:88-89` — `TryGetPosture` result discarded into `default`

```csharp
JetpackPostureSet.Posture stowed = default;
bool hasStowed = postures != null &&
    postures.TryGetPosture(tier, JetpackPosture.Stowed, out stowed);
```

**Substitutes:** a zeroed `Posture` when the tier has no stowed entry.
**Would a player notice?** Probably — as jetpack pods sitting at identity rotation/offset, read as
"the jetpack looks broken on this armor tier" rather than as missing data. `hasStowed` *is*
captured here, so this is better than D1; the risk is downstream use of `stowed` on the false path.

**Note the domain sensitivity.** `CLAUDE.md`: *"Momentum is the game… a change that adds input
latency, clamps velocity, or smooths the ski surface constraint is a design regression."* A missing
posture is presentation, not physics — but this is the file family where a "safe default" is most
likely to be a design regression in disguise. **Raise, don't quietly fix.**

**Verdict: STAY GRACEFUL, ADD A CONTENT ASSERTION.** Presentation should not hard-fail a match.
Assert at build time that every armor tier declares every posture it is asked for.

---

### D7 — P2 — the `missing++` counters: `MatchWorldReset.cs:305`, `PackController.cs:587`, `ProjectileCatalog.cs:79`

Three sites load content by name from `Resources` and handle absence differently:

| Site | On missing | Player sees |
|---|---|---|
| `MatchWorldReset.cs:305` | `missing++`, `LogWarning`, `continue` | vehicles absent from round two |
| `PackController.cs:587` | `LogWarning`, skip | a pack that deploys nothing |
| `ProjectileCatalog.cs:79` | **`throw new InvalidOperationException`** | fails loudly ✅ |

**`ProjectileCatalog` is the model.** It is the only one of the three that treats "a definition
names a prefab that does not exist" as what it is — an unshippable content error — and it fails at
catalog-construction time rather than at first fire. The other two continue.

A `missing` counter that is incremented and then only logged is a metric with no consumer. It is
worth noting that the counter *exists*, which means someone anticipated this — it just was not
wired to anything that can stop a build.

**Verdict: BUILD-TIME CONTENT ASSERTION.** Every `Resources` name referenced by a definition asset
should be proven resolvable before ship. Adopt `ProjectileCatalog`'s throw at runtime for the
others. This is a natural extension of `Tools/content/content_invariants.py`.

---

### D8 — P2 — `SimulationHostBootstrap.cs:1622,1625` / `NetworkPlayerOwnership.cs:361` — registration failures reported as text

Three sites where an avatar or motor **could not be registered with the serial host** and the
process continues. Diagnostics exist and are well-phrased; whether they *stop* anything was not
established in this sweep.

**Would a player notice?** If a real registration failure means an avatar the simulation does not
step, then yes — a body that does not move or take damage while the session looks healthy. That is
precisely the failure shape this audit is about.

**Verdict: NEEDS AN OWNER'S EYE — not mine.** This is the §C boundary and possibly protocol-
adjacent, and `docs/POSTURE.md` freezes v13. Flagging, not proposing.

---

### D9 — P3 — genuinely optional; **do not "fix" these**

Listed so a future sweep does not treat them as findings.

- **`LaunchArgs.cs:569,572`** — `"missing value; using default X"` / `"invalid value…; using
  default X"`. A CLI flag defaulting is correct behaviour and the message is explicit about what it
  did. **Stay graceful.**
- **`RespawnManager.cs:114`, `OfflineBotDirector.cs:307,568`** — `catch (InvalidOperationException)
  { /* already bound */ }`. Swallowing a *specific* exception whose meaning is "the desired state
  already holds" is idempotency, not degradation. **Stay graceful.**
- **`PlayBridge.cs:172,185,218,219`, `PlayObserver.cs:136`** — bare `catch (Exception) {}` around
  socket teardown in the playtest bridge. Dev tooling that must not take the editor down with it.
  **Stay graceful** — but these are the only *unqualified* `catch (Exception)` bodies found, so if
  `PlayBridge` ever ships in a player build, revisit.
- **`UrpShaders` dedicated-server carve-out** — correct and deliberate; server builds legitimately
  have no shaders.

---

## Cross-cutting proposals

**1. `TryAllocate`'s `bool` must not be ignorable.** Three of four call sites mishandle it; two
discard it entirely. Marking it `[MustUseReturnValue]`, or splitting into `Allocate()` (throws) and
`TryAllocate()` (no placement on false), converts a class of bug into a compile error. **This is
the single highest-leverage change proposed here.**

**2. `SpawnQuality.Fallback` should not exist as a *placement*.** Today it carries a usable-looking
`Position`, which is what lets callers accidentally depend on it (D2 explicitly does). If the
no-markers path returned no position at all, D1 and D2 could not have been written the way they
were.

**3. Distinguish "empty" from "not yet populated" at the registry level.** `RegistryOf<T>` cannot
today tell a consumer whether the enable pass has run. A one-bit `HasCompletedInitialPopulation`
would let every one of the 15 registries answer "the content is missing" separately from "you asked
too early" — turning the ambiguity at the root of this whole audit into a distinguishable state.
This is a design change and needs an owner and probably an ADR.

**4. Adopt a house rule: a degradation that a player can see must not be reported by `Debug.Log*`
alone.** `Debug.LogError` is developer-facing and does nothing in a shipped player. Loud means:
throw in development builds, refuse the operation, or assert at build time — the three verdict
categories used above.

---

## What this audit deliberately did not do

- **No code changed**, per the lane's file-ownership rules and `docs/CLAUDE.md`'s "propose, don't
  decide". No ADR drafted; several proposals above (especially #2 and #3) probably need one.
- **`Assets/Scripts/Simulation/**` was not swept for this.** It is under a v13 protocol freeze and
  has its own SIM001–007 rules; a sweep there should be a separate, owner-directed pass.
- **`Assets/Scripts/Editor/**` was excluded** except where it emits shipped content. Editor tooling
  degrading gracefully is usually correct.
- **`docs/proposed/**` and `.cs.proposed` twins were excluded** from all greps — a proposal is not
  shipped code.
- **No claim is made that this list is exhaustive.** It is a sweep of `Debug.LogWarning`/`LogError`
  message vocabulary, `Resources.Load` null handling, discarded `Try*` return values, and
  `catch` bodies across `Runtime/**` and `Networking/**`. Degradations expressed as a silent
  `?? defaultValue`, a clamp, or an early `return` with no log would not have been caught by any of
  those patterns, and are likely the larger remaining population.
