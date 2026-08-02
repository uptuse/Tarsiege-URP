# Phase E/G scale tooling

This directory is the non-Unity orchestration half of E5 and G7. It can drive future
native target builds, but it does not contain a load generator and it does not turn a
successful launch into a performance verdict.

```sh
Tools/scale/run-scale.sh \
  --server Builds/Linux64/TarsiegeServer \
  --client Builds/Linux64Client/TarsiegeClient \
  --load-driver /path/to/e4-load-driver \
  --build-attestation /path/to/build-attestation.json \
  --hardware /path/to/reference-hardware.json \
  --out Artifacts/multiplayer-scale/scale-YYYYMMDD-HHMMSS

Tools/scale/soak-long.sh \
  --server Builds/Linux64/TarsiegeServer \
  --client Builds/Linux64Client/TarsiegeClient \
  --load-driver /path/to/e4-load-driver-compressed-counters \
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
`orchestrate.py`) and must write `native-evidence.json` in its output directory. That
record must name exactly one dedicated server and N standalone clients, every process
trace and hash, a non-synthetic pcap with the existing `Tools/wire` provenance sidecar,
the clean-console counts, and observed tick/sequence wrap state. Soak runs additionally
require a hashed `durability.ndjson` sidecar.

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
