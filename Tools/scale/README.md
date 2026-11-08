# Phase E/G scale tooling

This directory contains the E5/G7 orchestration and the executable E4 target-build
driver. `native_load_driver.py` launches the production dedicated server and standalone
clients; the Unity-side `scale-v1` producer enters through the same owner command seam as
human input. The distinct `quiet-v1` selector is reserved for the adopted
`bw.capture.quiet` topology and cannot be substituted with the scale movement profile.
The adopted `bw.capture.traversal` Tools contract similarly reserves `traversal-v1`
for exactly 64 clients and requires every client trace to contain one target-emitted
`load_profile_active` event naming that profile and `traversal-c64`. The current runtime
does not implement that profile/echo, so this is a fail-closed future input contract,
not evidence that traversal exists.

The launcher also closes profile/condition pairing before process creation. `scale-v1`
accepts only the eight checked-in `rtt-{50,100}-c{08,16,32,64}` cells and
`soak-64-wrap`; `quiet-v1` accepts only `quiet-c01`; and `traversal-v1` accepts only
`traversal-c64`. The server-kill chaos case uses the one-client quiet pair because it
needs a connected client, not a mislabeled scale cell.
A successful launch still does not become a performance verdict.

Create the required build identity after clean tests/builds and a clean console:

```sh
python3 Tools/scale/attest.py \
  --server Builds/Linux64/LetGravityWaitServer \
  --client Builds/Linux64Client/LetGravityWaitClient \
  --load-driver Tools/scale/native_load_driver.py \
  --build-log Builds/Logs/linux-server.log \
  --test-report Artifacts/testresults/PlayMode.xml \
  --console-report Artifacts/console-clean.json \
  --console-clean --out Artifacts/build-attestation.json
```

```sh
Tools/scale/run-scale.sh \
  --server Builds/Linux64/LetGravityWaitServer \
  --client Builds/Linux64Client/LetGravityWaitClient \
  --load-driver Tools/scale/native_load_driver.py \
  --build-attestation /path/to/build-attestation.json \
  --hardware /path/to/reference-hardware.json \
  --out Artifacts/multiplayer-scale/scale-YYYYMMDD-HHMMSS

Tools/scale/soak-long.sh \
  --server Builds/Linux64/LetGravityWaitServer \
  --client Builds/Linux64Client/LetGravityWaitClient \
  --load-driver Tools/scale/native_load_driver.py \
  --build-attestation /path/to/build-attestation.json \
  --hardware /path/to/reference-hardware.json \
  --out Artifacts/multiplayer-scale/soak-YYYYMMDD-HHMMSS

Tools/scale/run-tests.sh
```

Standalone native drift re-analysis also requires both binding records:

```sh
python3 Tools/scale/drift.py RUN/durability.ndjson \
  --manifest RUN/manifest.json --native-evidence RUN/native-evidence.json
```

Without both records it exits unable; fixture parsing uses `--fixture-test-only` and
never claims evidence.

The build attestation is mandatory. It binds SHA-256 hashes for the dedicated-server,
standalone-client and load-driver executables, plus the build log, test report, Unity
console report, content manifest and wire registry. Native collection refuses a dirty
build, a failed prerequisite, a fixture, or a non-native artifact. A forced-wrap row
also requires `compressed_counters: true`.

The load driver receives only explicit arguments (see `command_for` in
`orchestrate.py`) and writes `native-evidence.json` in its output directory. It is
local-host-only and requires `tcpdump`; a topology naming a remote host fails until an
explicit remote executor exists. That
record must name exactly one dedicated server and N standalone clients, every process
trace and hash, a non-synthetic pcap with the existing `Tools/wire` provenance sidecar,
the clean-console counts, and observed tick/sequence wrap state. Native provenance also
names `tcpdump`, the `any` interface, the exact server-port BPF and the
dedicated-server-host capture point. The quiet analyzer refuses any other collector
contract, capture/provenance hash mismatch, synthetic or truncated capture, decoder or
attribution finding, unknown direction, or interval shorter than 600 seconds. Soak runs additionally
require a hashed `durability.ndjson` sidecar.

Traversal analysis is stricter: every captured byte must reconcile as framing overhead
or a known message type, every type must reconcile gross = net + retransmitted bytes,
and all three repetitions must contain the same complete type set before mean per-type
mean and peak per-type rates are reported. The current
`Tools/wire/schema/framing.tsv` correctly marks the live
NGO framing and runtime message-type map unproven, so a native traversal run remains
blocked until the runtime emits a trustworthy type map and the decoder consumes it.

Every run gets a schema-2 `Tools/evidence` manifest whose `executable_sha256` is the
aggregate build-attestation hash and whose extra `artifact_hashes` preserve each
individual identity. `scale-inputs.json` is empty by design: the existing scale report
therefore says `not measured` for every cell until the named analyzer supplies it.

`--fixture-test-only` exists solely for offline contract tests. It requires
`fixture=true,native=false`, marks every output `evidence_claim:false`, uses a synthetic
capture provenance flag, and can never produce a scale gate verdict.

Retention is bounded to five marked sibling sessions by default. Only directories
containing `.tarsiege-scale-session` with the exact v1 sentinel are eligible for
removal; unrelated directories are never touched. Use `--keep-sessions N` to select a
different preregistered bound.
