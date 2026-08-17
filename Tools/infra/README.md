# Tools/infra — two very different machines

| You want | Script | Machine | Lifetime |
|---|---|---|---|
| the LIVE community server | `deploy-live.sh` + `host-downloads.sh` | `e2-medium`, ~$24/mo | months |
| a 64-player load test | `gcp-vm.sh` + `loadtest.sh` | `c2d-standard-32`, ~$1.19/**hour** | delete it today |

They share a shape of config file and nothing else. Putting the load-test machine type
in `live.env` is refused, on purpose: the difference is roughly a hundred times the bill
and the failure is silent for a month.

---

# The live server — `deploy-live.sh`

`docs/SERVER_OPS_RUNBOOK.md` is the authority; this is that document automated against
Google Cloud. Read it first. Config is `live.env` (copy `live.env.example`, gitignored),
templates are `templates/`.

```sh
cp Tools/infra/live.env.example Tools/infra/live.env   # four owner decisions, below
Tools/infra/deploy-live.sh create --dry-run            # prints the exact gcloud calls
Tools/infra/deploy-live.sh create                      # VM + reserved IP + firewall
# paste the printed IP into live.env: PUBLIC_ADDRESS, and inside REGISTRY_URL
Tools/infra/deploy-live.sh provision                   # python3, nginx, service user
Tools/infra/deploy-live.sh push                        # Builds/Linux64 -> /opt/tarsiege
Tools/infra/deploy-live.sh install                     # units, nginx, logrotate, watchdog
Tools/infra/deploy-live.sh status                      # systemd + health + UDP probe
Tools/infra/deploy-live.sh health                      # is it up? 0 = yes, 1 = no + why

Tools/release/package-clients.sh                       # makes the two zips
Tools/infra/host-downloads.sh push                     # -> a bucket, prints the URLs
```

`install` also installs `tarsiege-watchdog.timer`: every two minutes it checks that the
unit is active **and** that UDP 7979 is actually bound, and writes the answer where nginx
serves it at `http://YOUR.IP:8080/health` — 200 when up, 503 with a reason when not.
Hand that URL to anyone who asks whether the server is up; it needs no SSH and works from
a phone. It deliberately **never restarts anything**: `tarsiege.service` latches into
`failed` after five crashes in five minutes on purpose, and a watchdog that undid that
would hide the crash instead of reporting it.

`host-downloads.sh push` publishes the ~1 GB client zips to a Cloud Storage bucket
(`DOWNLOADS_BUCKET`, or derived from `PROJECT_ID`). `--on-server` puts them back on the
game VM and warns you: 64 people × 1 GB over the same network card the match runs on is
the loudest thing on that link at the worst possible moment.

Then `update` (new build + restart), `logs`, `delete`. Everything takes `--dry-run`;
`deploy-live.sh --self-test` and `host-downloads.sh --self-test` run offline fixtures
including planted failures.

## Before your first real deploy — four things only you can decide

1. **Region.** `ZONE`/`REGION`. The one setting that decides whether the game feels
   good, and the only one that is expensive to change later, because changing it
   changes the address. Pick the region closest to your players, not the cheap
   load-test default that `gcp.env` uses. `europe-west2` = London, `us-east4` =
   Virginia, `australia-southeast1` = Sydney, `asia-northeast1` = Tokyo.
2. **Server name.** `SERVER_NAME`, up to 48 characters. What players see in the browser.
3. **Whether to be listed at all.** `REGISTRY_URL` is the switch, and it is the switch in
   the game too: no `-registryUrl` means the server never speaks to a registry, so
   nothing can list it. Leave it blank for a private server. Set it — normally
   `http://<the IP create reserves>:8080` — and that string is what you publish to
   players, forever, so it is worth deciding before you hand it out.
4. **Who may SSH in.** `SSH_SOURCE_RANGES`, default `0.0.0.0/0`.

The address comes from `create`, so 3 and 4 are a two-pass affair: `create`, paste the
IP in, then `install`. That is deliberate — the alternative is a tool that guesses your
public address, and the server refuses to guess for exactly the same reason.

## What it will not do

- Render a unit carrying `-autoQuitSeconds`, `-tracePath` or any `-sim*` flag. Every
  value in `live.env` is scanned and so is every rendered file; either is exit 2, not a
  warning. The runbook calls `-autoQuitSeconds` the number-one operator footgun and the
  realistic vector is a unit file copy-pasted from a soak invocation.
- Stand a live server on a shape over 8 vCPU.
- Open the registry's loopback port (8477) in a firewall rule, or point `proxy_pass` at
  anything but 127.0.0.1. The daemon has no authentication and no TLS.
- Publish one platform's client zip without the other.
- Claim a UDP port is open. Nothing came back is not the same as it worked; the probe
  says so, and `status` pairs it with an `ss -ulnp` line from the box, which is the half
  that is conclusive.
- Call a stale `/health` page a pass. A green light nobody has refreshed since the timer
  died is the one way a health check lies, so `health` fails on age as well as on status.
- Restart the game server from the watchdog. The `failed` latch is a decision; erasing it
  is not this tool's call, and the lint refuses a watchdog script containing
  `systemctl restart`.
- Leave unattended-upgrades enabled. `provision` turns it off — a live server must not
  patch and restart itself mid-match. Patching between sessions stays your job.

---

# The load-test VM — `gcp-vm.sh`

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

## The >64 ceiling probe

`--rungs c96,c128` runs the engineering-only probe that asks where the build
breaks ABOVE ADR-0004's 64-player design point. It needs a bigger VM, a c64
control run on the same boot, and four deliberate unlocks; the whole procedure,
the expected refusal points and the "never promote this" rules are in
**`Tools/infra/CEILING_PROBE.md`**. Read it before spending VM minutes. Those
rungs are not in the default ladder and cannot be reached by accident.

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
