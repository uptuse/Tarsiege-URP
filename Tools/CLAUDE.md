# Tools — the lanes (loaded only when working here)

Conventions for anything new here: **python stdlib-only, bash 3.2-compatible, JSON out with a
top-level `verdict`, exit 0 pass / 1 fail / 2 could-not-run**, and **every new gate ships a planted
failing fixture** — prove it red before trusting green. Most python tools already carry
`--self-test`; run it first when a gate's green looks too easy. Only `boundary/`, `evidence/`,
`scale/`, and `playtest/` have READMEs; everything else self-documents in its header docstring.

## Top-level entry points
| Script | Does |
|---|---|
| `forge.sh <steps…>` | dependency-aware forge runner, N steps in ONE Unity boot; dirty-tracked via `Library/ForgeStamps.json`. `--force --dry-run --timeout` |
| `unity-batch.sh <Step>` | the one canonical way to run a single Unity batch step (lease check, log capture, first-error extraction). Exit 0/1/2, and **64 on bad usage** |
| `check-simulation-boundary.sh` | the A2-001…A2-008 gate. Needs `RG=Tools/session/rg-shim.sh` (no system `rg` on this Mac). `--self-test` first |
| `generate-status.sh` | writes `docs/STATUS.generated.md`; `--check` fails on drift |
| `build-multiplayer.sh` | player/server builds — **close the Unity editor first** |
| `smoke-two-process.sh`, `smoke-linux-server.sh` | multiplayer smokes (server + separate client; host mode is not evidence) |
| `soak-multiplayer.sh`, `b1-latency-matrix.sh`, `analyze-b1.py` | soak and latency-matrix evidence drivers |
| `forge-graph.tsv` | step ordering as data: `name · kind · gpu · after · inputs · members · notes` |

`build_base_pbr.py`, `build_parity_page.py`, `compare_hdrp_urp.py`, `fog_signature.py` are visual
comparison utilities; their output lands in `compare_out/`.

## Lanes
`boundary/` — the gates: `boundary check|report|explain` (Roslyn, no Unity or licence needed) plus
`a2/` (governed TSV inventories, `golden/`, `fixtures/`). Several `a2/` files are **deny-listed**.
`session/` — `lease.sh {status,acquire,ensure,release,steal}`, `state_of_world.sh [--cached]`,
`rg-shim.sh`, and the staged `apply-*.sh` blessing scripts.
`content/` — `id_alloc.py` (append-only ID allocation), `tsv_lint.py`, `weapon_spec.py` (weapon
SSOT), `sync_doctor.py` (names the touchpoint you forgot), `gen_manifest_ids.py`, `component_ids.py`,
`simfield_assist.py`, `balance_sheet.py`.
`testledger/` — `ledger.py`, `reddiff.py`, `expected-failures.tsv`.
`logs/` — `first_error.py`, `crash_match.py`, `crash-signatures.tsv`.
`artifacts/` — `index.py` (`--latest soak|smoke|b1`, `--gc-candidates` **lists, never deletes**),
`soak_diff.py`.
`evidence/` · `scale/` · `release/` — the measurement and release-gate lanes (`release/` is roughly
half bash: `version-gate.sh`, `check-server-strip.sh`, `verify-server-elf.sh`). Its `*-baseline.tsv`
files are **deny-listed**.
`wire/` — `decode.py`, `schema.py`, `synth.py`, `attribute.py`. `replay/` — replay format + tests.
`services/` — `registry/`, `identity/`, `observability/`. ⚠ Their `DocumentContractTests` **parse
`docs/DISCOVERY_PROTOCOL.md` and `docs/IDENTITY_BOUNDARY.md`** — editing that prose breaks tests.
`playtest/` — in-game TCP bridge (`play.py`, `findings.py`, append-only `findings.tsv`); armed only
by `TARSIEGE_PLAY_BRIDGE=1` or the `ENABLE` marker file. `blender/` + `weapons/` — kitbash pipeline.
`bisect/` — `run.sh`. `docker/` — Linux player image. `compare_out/` — generated output, not source.
