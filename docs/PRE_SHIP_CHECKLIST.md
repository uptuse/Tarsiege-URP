# Pre-ship checklist — Let Gravity Wait community playtest

**Purpose: stop shipping a build that passes every gate and cannot be played.**

Not a generic listicle. Every item below exists because this repo has been burned by that exact
thing, or because a gap was found while writing this document. Sources: `docs/MULTIPLAYER_STATE_HANDOFF.md`
§3 (defect archaeology) and §7 (false-green catalog), `Tools/testledger/expected-failures.tsv`, the
git log's "deliberately NOT in this commit" paragraphs, and a direct audit of the spawn failure.

Read `docs/POSTURE.md` first — it outranks this document on "may I work on this today?".
Exact gate invocations live in the **`gate-runbook` skill**; commands here are the entry points.

---

## The framing this document exists to fix

The shipped build **launched, connected to the dedicated server, spawned a player, and exchanged
thousands of network messages** — 1,178 baselines, 2,346 corrections, a clean session — and was
completely unplayable. The player stood at a hardcoded fallback position outside the map.
**1,277 automated tests passed.** The owner found it in five minutes of real play.

Three lessons, and every section below is organised around them:

1. **"The transport works" is not evidence of playability.** A healthy session is a statement about
   bytes, not about whether a human can play. The networking layer was *provably* healthy while the
   game was unplayable. No count of baselines, corrections, or accepted commands can substitute for
   an assertion about game state.
2. **A green gate proves only what it measures.** Three separate checks covered the spawn markers.
   All three passed. None of them asked the question that mattered.
3. **Ask the player's question, not the system's question.** Not "did the spawn subsystem return?"
   but "is the player standing somewhere they can play from?"

### Coverage legend

| Mark | Meaning |
|---|---|
| **[A]** | **Automated today.** A command exists, is wired to a gate, and fails loudly. |
| **[M]** | **Manual — a human must look.** No automation is planned or possible; budget the time. |
| **[G]** | **GAP — not yet covered by anything.** Nothing will catch this. The most valuable rows. |

**Exit codes everywhere: `0` pass · `1` fail · `2` could-not-run.** **`2` is a failure, never a
skip** (`unity-batch.sh` exits `64` on bad usage). A gate that could not run has told you nothing.

---

## §0 — The gap that produced this document

**A static content gate and a runtime playable-state gate are different gates, and this repo had
only the first.**

The scene file on disk was *correct*: 8 spawn markers, all active, all enabled, all inside the
terrain, all well separated, correct teams, unique ordinals. Verified —
`Tools/content/content_invariants.py` reports `clean` against it today. The failure was entirely in
**runtime registration**: `SpawnPoint` enters `RegistryOf<SpawnPoint>` from `OnEnable`, so any query
that runs before the scene's enable pass sees an empty registry and is handed the same
`SpawnQuality.Fallback` as a scene with no markers at all.

**No static gate can ever close this.** It is not a content bug, so no amount of content checking
finds it. Three checks looked at this content and all three passed:

| Check | What it actually asserts | Why it passed |
|---|---|---|
| `Tools/forge/scene_durability.py` | counts YAML lines matching `^  m_Name: SpawnPoint_Alpha_\d+$` (`spawn_alpha`, min 4) | the names were all present |
| `SmokeRunner.cs:115-129` (`RunSmoke`) | counts `SpawnPoint` **components**, ≥4 per team, unique ordinals | the components were all present |
| `Tools/content/content_invariants.py` (new) | resolves objects: hierarchy-active, enabled, in-bounds, unstacked | the content is genuinely fine |

A demonstration worth keeping: deactivate the Alpha `SpawnPoints` parent in the shipped scene and
`scene_durability.py` still reports **`clean`, `spawn_alpha: 4`**, while `content_invariants.py`
reports **0 usable markers** and names the four dead ones. `SmokeRunner` also stays green there — it
enumerates with `FindObjectsInactive.Include` and counts on `sp.team` alone, so **a scene in which
every marker is deactivated satisfies "≥4 Alpha spawn points"**. That is an uncaught sibling of the
shipped bug, live in the repo today.

> This repo already diagnosed this disease — from the other side. §3.4 calls "**`OnEnable` never
> runs on `AddComponent`**" *the highest-yield trap in this repo's test suite*, and records 14
> blessed spawn reds that were a fixture misdiagnosis because spawn points never registered. The
> trap was understood thoroughly **in tests**. The converse — *what if `OnEnable` has not run yet in
> the shipped build, at the moment we query?* — was never asked.

**Owner of the missing half: `Tools/qa/playable_gate.py`** (sibling lane, in progress). It asserts
**live game state** — a real player, really spawned, really standing somewhere playable — which is
the only thing that could have caught this. **Every `[G]` in §2 below is waiting on that gate.**

---

## §1 — Does it launch on a clean machine?

The most common failure to *discover late*: the build works on the machine that built it.
`CLAUDE.md`: *"A fresh clone looks broken and is not"* — heavy content is regenerated, not cloned.
That is the developer-side mirror of the same hazard.

| # | Check | What it proves | How | Cov |
|---|---|---|---|---|
| 1.1 | Client zip launches on a machine that has never had Unity or this repo | No dependence on a local Unity install, editor-only asset, or absolute dev path | **manual** — a second physical machine or a fresh VM. Nothing in `Tools/` simulates a clean machine. | **[G]** |
| 1.2 | macOS Gatekeeper does not silently quarantine the .app | An unsigned .app downloaded via browser is quarantined; the player sees "damaged and can't be opened" and gives up | **manual** — download *through a browser* (not `curl`, not AirDrop), then double-click. Have the unquarantine incantation ready for the playtest instructions. | **[G]** |
| 1.3 | Windows SmartScreen path is survivable | Same class; unsigned binaries get an interstitial most players will not click through | **manual** — a real Windows machine | **[G]** |
| 1.4 | The build actually contains the scene it should | `EditorBuildSettings` lists exactly `Assets/Scenes/TarsiegeSandbox.unity`, enabled | `python3 Tools/content/content_invariants.py` → rule `scene_not_in_build` | **[A]** |
| 1.5 | Server ELF is a real Linux binary with the expected strip level | Server builds have twice stranded the editor or shipped unstripped | `Tools/release/verify-server-elf.sh`; `Tools/release/check-server-strip.sh` (R2 ratchet, 13 accepted) | **[A]** |
| 1.6 | The Linux server build has a render pipeline assigned | Known: server builds leave URP unassigned; `PlayerBuilder` restores stripping but **not** URP | **manual** — no gate. Build servers via `PlayerBuilder.Build`, never MCP `manage_build` (§7.2 — strands the editor in Server subtarget behind an unclickable Safe Mode modal). | **[G]** |
| 1.7 | First-run with no config/prefs works | Devs always have prefs; players never do | **manual** — delete `~/Library/Preferences/unity.*Tarsiege*` (the current legacy application identifier, plus the Windows registry equivalent) before the clean-machine test | **[G]** |

> **1.1–1.3 and 1.7 are the least-covered cluster in this document and the cheapest to fix:** one
> borrowed laptop, one browser download, thirty minutes. For a *community* playtest, a Gatekeeper
> interstitial is indistinguishable from a broken build and you will get no bug report — just
> silence and a lower turnout.

---

## §2 — Can a new player reach playable state?

**This is the section the shipped bug lived in, and it is the least automated in the document.**

| # | Check | What it proves | How | Cov |
|---|---|---|---|---|
| 2.1 | Client connects to the live server and is accepted | Handshake, identity payload, capacity admission | `Tools/infra/deploy-live.sh health` (503 = down); `Tools/infra/deploy-live.sh udp-probe --host H --port 7979` | **[A]** |
| 2.2 | A player object spawns and is owned by the connecting client | Ownership assignment | covered by session/soak artifacts | **[A]** |
| 2.3 | **The spawned player is at a real spawn marker, not a fallback** | **THE BUG.** `SpawnQuality` is `Clear`/`Contested`/`Occupied` — never `Fallback` | `Tools/qa/playable_gate.py` (sibling lane, in progress) | **[G]** |
| 2.4 | **The spawned player is inside the map** | Position within terrain bounds and on/near the surface, not at `(0, 2, 0)` | `Tools/qa/playable_gate.py` | **[G]** |
| 2.5 | **The spawn registry is non-empty at the moment it is queried** | Distinguishes "no content" from "asked too early" — the actual root cause class | `Tools/qa/playable_gate.py`. **Static gates structurally cannot do this.** | **[G]** |
| 2.6 | Scene content supports spawning at all | ≥4 *usable* markers per team, in bounds, unstacked, unique ordinals, not at the fallback position | `python3 Tools/content/content_invariants.py` (exit 1 on findings) | **[A]** |
| 2.7 | Scene survived the last re-forge | A re-forge silently eats anything not chained from `SceneForge.Run` | `python3 Tools/forge/scene_durability.py` | **[A]** |
| 2.8 | Scene wiring is intact in the editor | Managers, player rig, practice course, feature systems | `Tools/unity-batch.sh RunSmoke` | **[A]** |
| 2.9 | The player can see, move and shoot within 10 seconds of joining | The composite a human actually cares about | **manual — a human must look.** Irreplaceable. | **[M]** |
| 2.10 | Two clients see each other in the right places | Replication is not just flowing but *correct* | **manual** — two machines. Local host mode is **never evidence** (`POSTURE.md`). | **[M]** |

> **Do not accept §2 evidence from host mode.** `docs/POSTURE.md`: *"Host mode is never evidence."*
> A host-mode client shares process memory with the server, so registries are populated by the
> server's own scene load — **the exact bug that shipped is invisible in host mode.**

---

## §3 — Is the game playable once reached?

Placement is necessary and nowhere near sufficient.

| # | Check | What it proves | How | Cov |
|---|---|---|---|---|
| 3.1 | Ski and jetpack produce expected speed off a slope | **Momentum is the game.** A change that clamps velocity is a design regression, not a bug fix (`CLAUDE.md`) | **manual — a human must look.** No automated feel test. `GunGauntletForge` / `GunFeelTestDirector` cover guns, not movement. | **[M]** |
| 3.2 | Weapons fire, hit, and damage; the server agrees | Server-authoritative damage round-trip | Simulation EditMode suite + `sync_doctor` | **[A]** |
| 3.3 | Weapon touchpoints are consistent across the SSOT | A weapon defined in one place and missing in another | `python3 Tools/content/sync_doctor.py` | **[A]** |
| 3.4 | Both team bases and flag stands exist, exactly one each | CTF with a missing flag runs its full clock and ends 0-0 | `python3 Tools/content/content_invariants.py` → `objective_missing` | **[A]** |
| 3.5 | A flag can be taken, carried, dropped, returned, capped | The objective loop end to end | **manual** — no automated CTF playthrough exists | **[G]** |
| 3.6 | Armor tiers behave per design (light caps, heavy cannot) | A rule regression here silently changes the game | **manual** | **[M]** |
| 3.7 | HUD shows health, ammo, score, and the flag state | An invisible HUD is indistinguishable from a broken game | **manual — a human must look** | **[M]** |
| 3.8 | No magenta geometry | Shader stripping (see audit D5: `UrpShaders.Find` logs an error and returns `null` anyway) | **manual** — or `tarsiege_screenshot` for a spot check | **[G]** |
| 3.9 | Audio plays | Silence reads as "broken" to a playtester | **manual — a human must look** (listen) | **[M]** |
| 3.10 | Bots move, aim and fight | A frozen roster looks like a dead server | **manual**; if frozen, **check `timeScale` first** (known trap) | **[M]** |

---

## §4 — Does a full match complete unattended?

| # | Check | What it proves | How | Cov |
|---|---|---|---|---|
| 4.1 | A full match runs start to finish with no human input | The loop terminates and scores | unattended match loop (§1.6) — artifacts via the `artifacts-and-evidence` skill | **[A]** |
| 4.2 | **Match 2 places bodies correctly** | Round transitions re-run spawn allocation. **Audit D1: `MatchWorldReset.cs:511` discards `TryAllocate`'s return with no log at all** — every bot can be teleported to the origin on reset, silently | `Tools/qa/playable_gate.py` should assert *per match*, not once at join | **[G]** |
| 4.3 | Scores, timers and the win condition are right at match end | 0-0 is a valid score and also the signature of a missing flag | **manual** | **[M]** |
| 4.4 | No unbounded growth over a full match | Leaks show up at minute 40, not minute 4 | soak artifacts | **[A]** |
| 4.5 | The overrun ladder does not latch | A latched fatal was a real defect; **never "fix" one by catching it** | `Tools/release/gate_ledger.py`; do not re-tune (ADR-0010) | **[A]** |
| 4.6 | A player who dies respawns correctly, repeatedly | Respawn is the spawn path again — every death re-runs the code that shipped broken | **manual** + `playable_gate` if it can assert across a death | **[G]** |
| 4.7 | Nobody gets stuck in the void | **Audit D2: `WorldBoundsSentinel.cs:150`** can "rescue" a player to the fallback position, which may itself be unplayable — a rescue loop with a cheerful toast on every iteration | **manual** — watch for the repeated "Recovered from the void" notification | **[G]** |

---

## §5 — Does it survive a restart?

| # | Check | What it proves | How | Cov |
|---|---|---|---|---|
| 5.1 | The server comes back after a process restart | systemd unit, watchdog timer | `Tools/infra/deploy-live.sh status`, `… logs` | **[A]** |
| 5.2 | The server comes back after a **VM reboot** | Units are enabled, not just started | **manual** — reboot the VM once before the playtest | **[G]** |
| 5.3 | Clients reconnect after a server restart | Reconnect path, not just first connect | **manual** | **[G]** |
| 5.4 | **A second match on a restarted server is still playable** | The registry-population race is a *timing* bug, so it may reproduce only on a cold or a warm start — not both | **manual + `playable_gate`.** Test **both** orderings: server settled first, and clients racing the scene load. §1.6/`098efd57` ("let the server settle before clients arrive") shows this ordering has already bitten once. | **[G]** |
| 5.5 | Logs rotate; the disk does not fill | A full disk mid-playtest ends the playtest | logrotate is rendered by `deploy-live.sh render` | **[A]** |

> **5.4 is the highest-value untested scenario in this document.** The shipped bug was a race
> between scene load and registry query. Races reproduce under *some* orderings. Testing one
> ordering and shipping is how it got through.

---

## §6 — Does it refuse mismatched clients cleanly?

A 64-player community playtest guarantees someone runs yesterday's build.

| # | Check | What it proves | How | Cov |
|---|---|---|---|---|
| 6.1 | A client on a different protocol version is refused with a readable reason | Not a hang, not a silent desync | `Tools/release/version-gate.sh` (R3 candidate-vs-fleet) | **[A]** |
| 6.2 | Protocol surface has not drifted from the frozen v13 | v13 is FROZEN; a new const/enum/field fails A2-006 | `Tools/check-simulation-boundary.sh` (all nine A2 rules must be 0) | **[A]** |
| 6.3 | Fleet and candidate versions agree | Deploying a server the clients cannot talk to | `Tools/release/compat_matrix.py`, `fleet-versions.tsv` | **[A]** |
| 6.4 | The refusal message tells a human what to do | "Connection failed" produces 40 identical Discord messages | **manual — a human must read the actual string** | **[G]** |
| 6.5 | Capacity refusal at 65+ is clean | Two capacity constants were **silently eating players** (§1.8) | late-join/refusal coverage (§1.7) | **[A]** |
| 6.6 | A refused client can retry without restarting | Otherwise every mismatch costs a player | **manual** | **[G]** |

---

## §7 — Are the downloads the artifacts we tested?

The gap between "the build passed" and "the file players downloaded".

| # | Check | What it proves | How | Cov |
|---|---|---|---|---|
| 7.1 | The zips are built from the commit that passed the gates | `BUILD_INFO.txt` carries commit, commit date, packaging date, protocol version | `Tools/release/package-clients.sh` → `Artifacts/dist/<sha>/` | **[A]** |
| 7.2 | Content hashes reproduce | The artifact is the artifact | `python3 Tools/release/verify-contenthash-repro.py` | **[A]** |
| 7.3 | No stray dev/debug files in the shipped zip | Artifact hygiene, with an allowlist | `python3 Tools/release/artifact_hygiene.py` (+ `artifact-hygiene-allowlist.tsv`) | **[A]** |
| 7.4 | The hosted download is the zip we just hashed | **Stale binaries burned two runs; §7.3 says hash-verify the exact binary before every run** | `Tools/infra/host-downloads.sh push --dry-run`, then `… urls`, then **download and re-hash** | **[A]** ¹ |
| 7.5 | Release gate rollup is green | The 63-gate release ledger | `python3 Tools/release/gate_ledger.py` | **[A]** |
| 7.6 | Remaining ship gaps are known and accepted | Ships with eyes open | `python3 Tools/release/ship_gap_report.py` | **[A]** |
| 7.7 | The client zip actually points at the live server | A perfect build aimed at localhost | **manual** — check the launch config / `PUBLIC_ADDRESS` in `Tools/infra/live.env` | **[G]** |

¹ The tooling exists; **re-downloading and re-hashing is a manual discipline** and the step most
likely to be skipped when everyone is tired.

> **7.7 has the same shape as the shipped bug.** Every gate passes, the artifact is verified, the
> hashes match — and the game connects to nothing because one string points somewhere else.

---

## §8 — Gate hygiene: is the green real?

Before trusting anything above. All from §7 of the state handoff, all with a real prior incident.

| # | Check | Trap it defends against | How | Cov |
|---|---|---|---|---|
| 8.1 | Test run has a **nonzero** total | A filter matching nothing reports "0 failed"; `reddiff` prints `SAME` and exits 0 — **and overwrites `latest-<mode>.json`, destroying the next run's comparison point** | assert the total, and that it is not materially below the previous run | **[M]** |
| 8.2 | Red-set verdict is `SAME` or `IMPROVED` | A new red needs a row (reason + owner + expiry) in the same change | `python3 Tools/testledger/reddiff.py --mode EditMode` (24 non-comment rows as of 2026-08-17) | **[A]** |
| 8.3 | Tests run **headless**, not through the MCP bridge | MCP caps failures at 25 and returns `result: null` at full-suite size — neither a red list nor a failed count | `TARSIEGE_LEASE_OWNER=<me> Tools/run-tests.sh EditMode` / `PlayMode` | **[A]** |
| 8.4 | No test passed **while throwing** | A test that passes while throwing is not a pass | **manual — read the console** | **[M]** |
| 8.5 | No verdict from a `clear_stuck` job | Never green | **manual** | **[M]** |
| 8.6 | Forge actually ran (no dirty-tracking false skip) | Changing a forge's *behaviour* without touching a declared input **silently skips and reports OK** | `Tools/forge.sh <steps> --force`, then **grep the emitted asset, not the log** | **[M]** |
| 8.7 | Blessed reds are still real | 23 reds across two commits were cured by fixing **fixtures**, not production code | treat old ledger rows as suspects; retire in the change that cures them | **[M]** |
| 8.8 | Governed TSVs are well-formed | Schema drift | `python3 Tools/content/tsv_lint.py`, `python3 Tools/evidence/registry.py`, `python3 Tools/boundary/a2/feature_dod_validator.py` ² | **[A]** |
| 8.9 | Roslyn ratchet has not regressed | Boundary erosion | `Tools/boundary/boundary check` (vs the 144 baseline) | **[A]** |
| 8.10 | Status doc is not stale | Generated numbers drifting from reality | `Tools/generate-status.sh --check` (it embeds HEAD — leave it regenerated-and-dirty) | **[A]** |
| 8.11 | **Every new gate has been seen RED** | A gate never proven red is decorative | each ships a planted failing fixture; `--self-test` | **[A]** |
| 8.12 | The lease is held, and by you | Sibling sessions take it mid-session; `run-tests.sh` re-acquires it and will refuse **your own** lease under a different name | `Tools/session/lease.sh ensure --owner <me> --ttl 7200` + `ps aux \| grep '[U]nity.app'` | **[A]** |

² **Corrected while writing this document.** `docs/MULTIPLAYER_STATE_HANDOFF.md` §8.2 — the
"exact recipe the launch campaign used" — cites `Tools/boundary/a2/registry.py` and
`Tools/boundary/a2/feature_dod.py`. **Neither path exists.** The real tools are
`Tools/evidence/registry.py` and `Tools/boundary/a2/feature_dod_validator.py`. A copy-pasted
verification recipe therefore fails with "No such file or directory" — which is an exit `2`,
*could-not-run*, and per this repo's own rule is **a failure, never a skip**. Anyone who ran the
recipe and skimmed past two of eight lines got a weaker verification than they recorded. Worth an
owner fixing at the source; this document cites the working paths.

> **8.1 is the false green that most resembles the shipped bug**: a system reporting success about
> a question it never asked.

---

## §9 — What no automation covers (the honest summary)

Consolidated `[G]` and `[M]` rows — where a human must look, or nobody is looking.

**Nothing covers these at all (`[G]`) — highest risk first:**

1. **Runtime playable-state assertion** (2.3, 2.4, 2.5, 4.2, 4.6) — *the shipped bug*. Owner:
   `Tools/qa/playable_gate.py`, in progress. Until it lands, **§2 rests entirely on a human playing
   the game.**
2. **Restart/race orderings** (5.2, 5.3, 5.4) — the bug was a timing race; only one ordering is
   ever tested.
3. **Clean-machine install** (1.1, 1.2, 1.3, 1.7) — cheapest to close, one borrowed laptop.
4. **The objective loop end to end** (3.5) — no automated CTF playthrough exists.
5. **Void-rescue loop** (4.7) — audit D2; a fallback that rescues into the fallback.
6. **Client points at the live server** (7.7) — one string, total failure, every gate green.
7. **Readable refusal messages** (6.4, 6.6) — pure player experience.
8. **Magenta geometry / shader stripping** (3.8) — audit D5.
9. **Server URP pipeline assignment** (1.6) — known defect with no gate.

**A human must look, and always will (`[M]`):** ski/jetpack feel (3.1) — *momentum is the game*,
and no metric substitutes; armor tier rules (3.6); HUD legibility (3.7); audio (3.9); bots looking
alive (3.10); two clients agreeing (2.10); match-end correctness (4.3); and the gate-hygiene
judgement calls in §8.

**The single highest-leverage addition** is `Tools/qa/playable_gate.py` asserting **per match and
after every death**, not once at join. It closes five `[G]` rows at once (2.3, 2.4, 2.5, 4.2, 4.6).

---

## §10 — Industry practice this maps to

Where the practices above have names outside this repo — with **explicit uncertainty flags**,
because a fabricated citation would destroy this document's value. Verify anything marked
⚠ before repeating it.

**Build verification test (BVT) / smoke test.** A short automated run gating whether a build is
worth anyone's time. Standard across the industry; the term "BVT" is common in Microsoft-lineage
organisations and "smoke test" more broadly. `Tools/unity-batch.sh RunSmoke` is exactly this. The
lesson from §0 is one this practice already knows and this repo relearned: **a smoke test asserts
what it asserts, and drifts from "is it playable?" as the game grows.**

**Automated bot playthroughs with invariant monitors.** An AI-driven or scripted client plays while
assertions run continuously — position in bounds, health sane, objectives reachable, no NaNs. This
is the category `Tools/qa/playable_gate.py` belongs to and the thing that would have caught the
spawn bug. ⚠ Widely discussed at GDC and in studio engineering blogs, and I believe several large
studios describe systems of this shape publicly — **but I am not confident enough in any specific
talk, studio, or system name to cite one.** Search "automated playthrough testing" / "gameplay
invariant monitoring" and judge the sources yourself.

**Clean-machine / clean-install testing.** Installing on hardware that has never had the dev
toolchain. §1 is entirely this. Universal practice, no canonical citation needed — and the failure
mode (works on the build machine only) is old enough to be folklore.

**Platform certification requirement lists.** Console platform holders each publish a mandatory
requirements list that a title must pass before release — **Sony (TRC)**, **Microsoft (XR)**, and
**Nintendo (Lotcheck)** are the standard shorthand for these programmes. ⚠ **The documents
themselves are under NDA and I cannot cite their specific requirements — and neither should this
repo.** What is safely sayable is the *categories* they are known to cover: controller
disconnect/reconnect handling, suspend/resume, storage-full and storage-removed behaviour, network
loss and reconnection, correct platform naming and terminology, age-rating display, and account /
sign-out transitions. Let Gravity Wait is PC-only and under no obligation here — but several categories map
onto §5 and §6 and are worth stealing: **network loss mid-match, reconnect, and a readable refusal**
are cert-shaped concerns this checklist marks as gaps.

**Steamworks release checklist.** Valve publishes a public release checklist in the Steamworks
documentation that a title must work through before release (store page assets, build depots,
pricing, review process, launch dates). ⚠ **I am confident this exists and is public; I have not
verified its current contents or section names and have not cited any specific requirement from
it.** If Let Gravity Wait ever ships on Steam, read it directly — it is the authoritative source and it
changes.

**Soak / endurance testing.** Running for hours to surface leaks, drift, counter overflow and
degradation invisible in a short run. §4.4 and the existing soak artifacts are this. Standard
practice across games and servers generally.

**One practice this list is missing, and should not be.** None of the above is a substitute for
**someone playing the build**. The bug that motivated this document was found in five minutes of
real play after passing 1,277 automated tests. Every `[M]` row above is load-bearing, and the
correct response to a long `[M]` list is to **schedule the time**, not to automate it away.

---

## §11 — Minimum bar for the 64-player playtest

If time forces a subset, this is the floor. Each row is here because skipping it has a known,
observed failure mode.

1. `python3 Tools/content/content_invariants.py` → `clean` — content can support a match. **[A]**
2. `python3 Tools/forge/scene_durability.py` → `clean` — no re-forge ate the scene. **[A]**
3. `Tools/unity-batch.sh RunSmoke` → pass — scene wiring intact. **[A]**
4. `Tools/run-tests.sh EditMode` + `PlayMode`, **nonzero totals**, `reddiff` `SAME`/`IMPROVED`. **[A]**
5. `Tools/check-simulation-boundary.sh` → nine A2 rules at 0; `Tools/boundary/boundary check` clean. **[A]**
6. `python3 Tools/release/gate_ledger.py` → green. **[A]**
7. `Tools/infra/deploy-live.sh health` → up; `udp-probe` → positive. **[A]**
8. **`Tools/qa/playable_gate.py` against the live server → a player really spawned somewhere really
   playable.** **[G — blocking; this is the gate whose absence shipped the bug]**
9. **A human joins the live server from a clean machine, over the real network, and plays for five
   minutes.** Ski, fire, take the flag, die, respawn, check the HUD. **[M — non-negotiable]**
10. **A second human joins and confirms they see each other in the right places.** Host mode is not
    evidence. **[M]**

**Items 8, 9 and 10 are the ones that would have caught the bug. The other seven all passed while
the game was unplayable.**
