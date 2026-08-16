# Tools/infra — GCP load-test VM

Flow: build on the **Mac** (`Tools/build-multiplayer.sh`, produces `Builds/Linux64/`
+ `Builds/Linux64Client/`) -> ship to a throwaway **VM** with `gcp-vm.sh` -> the VM
runs `loadtest.sh`'s c08 -> c16 -> c64 ladder locally against that build -> pull
results back to `Artifacts/gcp/<timestamp>/` -> delete the VM.

One-time account setup (~15 min of clicking + up to 2 business days for a quota
approval): `Tools/infra/GCP_SETUP_RUNBOOK.md`. Everything after that is these two
scripts. Both accept `--dry-run` (prints the exact commands, executes nothing)
and `--self-test` (offline fixtures, no network, no `gcloud` needed).

## Worked example

```sh
cp Tools/infra/gcp.env.example Tools/infra/gcp.env   # fill in PROJECT_ID

tar -czf /tmp/build.tar.gz -C Builds .                # Linux64/, Linux64Client/ at its root

Tools/infra/gcp-vm.sh create                          # 32-vCPU VM, on-demand
Tools/infra/gcp-vm.sh provision                       # tcpdump, ripgrep, ulimits, port range
Tools/infra/gcp-vm.sh push --build-tarball /tmp/build.tar.gz

Tools/infra/gcp-vm.sh run --command \
  "cd ~/tarsiege-loadtest && Tools/infra/loadtest.sh --build-dir ~/tarsiege-loadtest/build"

Tools/infra/gcp-vm.sh fetch    # -> Artifacts/gcp/<timestamp>/results
Tools/infra/gcp-vm.sh delete   # ALWAYS do this -- see cost hygiene below
```

For a cheap same-day pass add `--spot` to `create` (wrong for the overnight
soak: a preemption mid-soak breaks the "one uninterrupted session" premise
`Tools/scale/soak-long.sh` documents). `Tools/infra/gcp-vm.sh cost-estimate
--hours 4` prints an approximate $/campaign before you spend anything.

## Why `loadtest.sh` calls `native_load_driver.py` directly

`Tools/scale/orchestrate.py scale` (the release-gate entry point) refuses to run
a subset of the matrix outside `--fixture-test-only`, and fixture mode is
documented as existing "solely for offline contract tests" — it never spawns a
real build. Neither fits an iterative c08 -> c16 -> c64 engineering pass.
`loadtest.sh` therefore drives `Tools/scale/native_load_driver.py` (the actual
process/tcpdump mechanic) itself, one repetition per rung, using the exact
`rtt-50-c08` / `rtt-50-c16` / `rtt-50-c64` rows from `topology.tsv` — real
release-cell names, not invented ones (`native_load_driver.py`'s own
`PROFILE_CONDITIONS` allowlist would refuse anything else). This intentionally
skips `orchestrate.py`'s release-evidence wrapper (build attestation validation,
schema-2 manifest, preregistration binding): that machinery exists to make a
run usable as release-gate evidence, and an engineering ladder must not look
like one. See the longer rationale in `loadtest_ladder.py`'s module docstring.

## Evidence disclaimer

**This is not release-gate evidence.** `loadtest.sh`'s summary JSON always
carries `"engineering_evidence_only": true` — a "pass" here means the build
ran at that headcount without crashing or dropping a client, nothing more. The
real E5/G7 scale and soak gates are `Tools/scale/run-scale.sh` and
`Tools/scale/soak-long.sh`, run against a full build attestation and the
complete matrix, per `Tools/scale/README.md`.

## Cost hygiene

**Delete the VM after every campaign** (`gcp-vm.sh delete`). It is the default
because nothing here needs the VM to persist between campaigns — `push` puts
the build back in seconds, `provision` is idempotent. The GCP free-trial
credit (~$300/90 days) covers a lot of `cost-estimate`'s numbers, but a
forgotten always-on VM is exactly what the runbook's step-6 spending alarm is
for.
