# Protocol-v12 native content-approval matrix

`Tools/session/v12-native-matrix.py` is the production evidence orchestrator for the
native A/A, A/B, B/A, B/B content-approval matrix. It does not build a player, edit an
asset, register a receipt, or overwrite evidence. A successful run means only that the
supplied native artifacts and their traces satisfy this matrix contract.

## Frozen contract

The runner refuses any candidate other than:

| Surface | Required value |
| --- | --- |
| `SimulationProtocol.Version` | `12` |
| A2 fingerprint | `1520346cb6c3708c` |
| E1 fingerprint | `18c56576ac53447d` |
| golden SHA-256 | `a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98` |
| approval payload | exactly 34 bytes: little-endian `0c00`, then each of the display hash's four 64-bit words encoded little-endian in A/B/C/D order |
| mismatch reason | exactly one emitted `content_hash_mismatch` row |

The exact cases are checked in at `Tools/session/v12/matrix-cases.tsv`. Every case first
connects a matching incumbent and keeps it alive. `AA` and `BB` then approve a second
matching client. `AB` and `BA` reject the mismatched client with exactly
`content_hash_mismatch`, then approve a new matching recovery client.

The truth client must report a nonempty set of remote-writer
`baseline_applied(full=true,tick=X,entity=...,owner=false,remote_writer=true)` events after
`baseline_received(full=true,tick=X)`. The server must report its second
`late_join_activated(completed_tick=Y)` with `Y >= X`. Before that truth-client
activation, the only player source is the already activated incumbent; the required
remote-writer entity therefore proves incumbent visibility. D7 permits activation only
after its current-full applied acknowledgement, so these client and server facts close
the receive/apply/ack/activate seam without comparing clocks from separate processes.
An empty visible-source set cannot pass.

## Required post-v12 build preparation

Do not begin until all of the following are true:

1. The guarded v12 transaction is finalized. The live version, A2/E1 fingerprints,
   golden history row, sole 34-byte `ConnectionData` selection, and emitted reason row
   equal the frozen values above.
2. Unity MCP is connected to the intended Tarsiege checkout. Compilation is settled,
   the focused v12 approval/content tests are green, and the Console has zero errors.
3. Two isolated build families can be retained at once. Build outputs and all evidence
   paths are absolute, immutable during the run, and outside any output directory that
   the matrix will create.
4. Both client families emit the D7 trace events used above and accept `-role`,
   `-address`, `-port`, `-tracePath`, `-autoQuitSeconds`, and `-logFile`. Both server
   families additionally emit `server_started`, `connection_approval_rejected`, and
   `late_join_activated` with `cid` and `completed_tick`.
5. Every process emits exactly one `candidate_bind` after `session_start`. The shared
   family ID is derived, not injected: `v12-<canonical-content-hash>`. The event also
   carries the target-specific `Application.buildGUID`, launch-executable SHA-256, role,
   manifest format/entry count, protocol version 12, full content hash, and exact payload
   hex. The runner matches the GUID to that target's Unity BuildReport and the executable
   hash to the launched artifact. Command-line echoing of manifest values is not acceptable.
6. Server traces emit `connection_approval_accepted`, `baseline_full_sent`, and
   `player_spawned` with `cid`; baseline sends and spawns also carry canonical `entity`,
   and full sends carry `full=true,tick`. These event shapes must be registered in the
   trace schema. The runner uses them to prove the truth client applied the incumbent's
   exact server-sent entity and to prove the rejected CID appears in none of approval,
   baseline, spawn, or activation.

Create family A through Unity MCP while
`Assets/Resources/Data/Armors/Heavy.asset` has exactly `mass: 130`:

- capture Heavy.asset's SHA-256;
- capture the canonical display hash and exact payload hex (`0c00` + four
  per-word little-endian `ulong` encodings; never raw display-hash concatenation);
- produce fresh Linux dedicated-server and Linux standalone-client builds;
- retain the successful Unity BuildReport export for each target. The server report is
  `tarsiege.server-build-report.v1` and must also pass
  `Tools/release/parse-build-report.py`; the client producer must emit the parallel
  closed `tarsiege.client-build-report.v1` summary/artifact inventory with
  `subtarget=Player`;
- archive each complete target directory as a plain tar whose members are only regular
  files/directories and whose recorded executable member byte-matches the launch file;
- hash each native entry executable and each report after the builds have closed.

Then, through Unity MCP only, change that one serialized value to `mass: 131`, reimport,
and confirm A2, E1, golden, and protocol version did not move while the canonical content
hash and payload did. Produce fresh family-B server/client builds and reports at distinct
paths and hash them after close.

Finally restore `mass: 131` to `mass: 130` through Unity MCP, reimport, and require all
three equalities before the matrix may run:

- restored Heavy.asset SHA-256 equals the recorded family-A preimage;
- restored canonical content hash equals family A;
- restored 34-byte payload equals family A.

The production runner rechecks the live Heavy.asset SHA and scalar value before both
`--check` and `--execute`. It also requires A and B to have different asset hashes,
content hashes, and payloads. It never performs or reverses the mutation itself.

Copy `Tools/session/v12/matrix-builds.template.json` to a separate evidence-input
directory and replace every placeholder. `path` is the directly executable native
entry point. `build_report_path` is the retained successful Unity report for that exact
target invocation, not a hand-authored summary. Paths must be absolute regular files;
executables must be executable; symlinks are refused. Every launch file must attest as
ELF64 little-endian x86-64. The runner recomputes all four executable, whole-build tar,
and report SHA-256 values, opens each tar, rejects links/special/unsafe members, and
requires the archived executable bytes to equal the launch file. It also parses each
report and binds its successful Linux target, output path, and live artifact inventory
to that launch file.

## Preflight and execution

Run the unit suite before using native artifacts:

```sh
PYTHONDONTWRITEBYTECODE=1 python3 -m unittest Tools.session.test_v12_native_matrix -v
```

Preflight validates live v12, the restored asset, candidate values, payloads, files,
digests, and exact four-case plan without starting a process or creating output:

```sh
python3 Tools/session/v12-native-matrix.py \
  --manifest /absolute/evidence-input/v12-builds.json \
  --out /absolute/new/evidence/v12-native-matrix \
  --port-base 18420 --seconds 12 --check
```

Review the printed commands and ensure ports 18420 through 18423 are available. Execute
only into a path that does not exist, on a Linux x86-64 (`linux/amd64`) host. `--execute`
refuses Darwin, Windows, ARM64, and other architectures even if the ELF files exist:

### Where `--execute` can actually run

`linux/amd64` is a real constraint, not a formality: `--execute` refuses anything else.

Separately — and do not conflate the two — **the Linux client segfaults during scene load
with no `-role` argument at all, on real bare-metal x86-64 as well as under QEMU TCG**
(probe run `31882349588`). It was briefly recorded as an emulation artifact because a
macOS player from the same tree runs a full frame loop and exits clean; that reading is
withdrawn, since macOS varies platform, render backend and architecture at once. The
settlement is the appendix in `docs/MULTIPLAYER_D9_NATIVE_MATRIX_RESULT.md`. **Every
matrix case needs a surviving client, so this blocks execution regardless of host.**

`.github/workflows/native-evidence.yml` is the settled answer: a manually dispatched
`ubuntu-24.04` job on genuine x86-64. It executes the matrix and nothing else — Unity MCP
keeps sole ownership of every build, import and Heavy mutation per
`V12_BUILD_ORCHESTRATION.md`, and the runner never performs or reverses the mutation
anyway. Seal the inputs on the Mac exactly as this document already requires, then:

~~~sh
run_id=v12-<content-hash>-<stamp>
tar -cf /tmp/v12-matrix-inputs.tar -C "$HOME/Tarsiege-v12-inputs" "$run_id"
gh release create "matrix-$run_id" --repo uptuse/Tarsiege-URP --notes "sealed D-9 matrix inputs"
gh release upload "matrix-$run_id" /tmp/v12-matrix-inputs.tar --repo uptuse/Tarsiege-URP
gh workflow run native-evidence.yml --ref <branch>   -f release_tag="matrix-$run_id" -f asset=v12-matrix-inputs.tar -f run_id="$run_id"
~~~

The job reconstructs `/Users/koshy/Tarsiege-URP` and
`/Users/koshy/Tarsiege-v12-inputs/<run_id>` as symlinks before running, because Unity's
reports carry macOS absolute paths and this document's own rule is to preserve them
rather than rewrite Unity evidence — the same reason the sanctioned docker invocation
mounts both roots at their original absolute paths. It also installs `ripgrep`, without
which the live A2 fingerprint derivation exits 2 and the run refuses as could-not-run.

Delete the release once the evidence is filed. A private repo on the Free plan has 500 MB
of Actions storage, and these bundles are gigabytes.


```sh
python3 Tools/session/v12-native-matrix.py \
  --manifest /absolute/evidence-input/v12-builds.json \
  --out /absolute/new/evidence/v12-native-matrix \
  --port-base 18420 --seconds 12 --execute
```

The runner records every observed process exit and SHA-256/byte count for every server,
incumbent, first-client, and recovery log/trace. It requires every trace's runtime
`candidate_bind` to match the digest-bound artifact family. It copies the input manifest, emits the
preflight, preserves raw process output, and writes `summary.json` atomically only after
all four cells pass. Existing output, an empty/symlinked file, a nonzero truth-process
exit, an early/dead incumbent, a wrong/multiple rejection, a rejected-client truth
event, an empty baseline set, or activation before the acknowledged baseline all
refuse the run.

## Evidence handoff

A passing directory must retain:

- `input-manifest.json`, `preflight.json`, and `summary.json`;
- every raw `.log` and `.ndjson` file named by each case inventory;
- all four immutable native artifacts and their four digest-bound Unity reports;
- the A/B content-hash emissions and Heavy.asset baseline/mutant/restored hashes;
- Unity compile/test/Console evidence from each build family and restoration import.

The rejected connection ID is automatically refused if it appears in the registered
server approval, baseline-send, player-spawn, or activation events. The operator must
still inspect any additional application/server logs outside that closed trace schema.
Do not claim or register a release receipt from this runner alone; receipt registration
is a separate reviewed transaction after artifact archival and hand inspection.
