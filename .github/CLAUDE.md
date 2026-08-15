# .github — the CI strategy (loaded only when working here)

**The Mac builds. Linux executes. Nothing runs by accident.**

This project's evidence contract says every authority, latency and scale claim must come from a
dedicated server with remote clients (§C11, `MULTIPLAYER_DESIGN.md`), and the dedicated server is
**Linux x86-64**. The developer machine is an Apple Silicon Mac. It can *build* Linux players
perfectly well; it cannot *be* one. That is the whole reason this directory exists.

⚠ **The Linux client segfaults during scene load on real x86-64 too** — bare metal, no QEMU, with
no `-role` argument at all (probe run `31882349588`; appendix in
`docs/MULTIPLAYER_D9_NATIVE_MATRIX_RESULT.md`). This was briefly recorded as an emulation artifact
on the strength of a clean macOS run; that reading is withdrawn, because macOS varies platform,
render backend and architecture at once. **Do not re-close it without a same-platform control.**

## The division of labour — do not blur it

| Step | Where | Why it cannot move |
|---|---|---|
| Build players, capture content identity, mutate `Heavy.asset` | **Mac, via Unity MCP** | `Tools/session/V12_BUILD_ORCHESTRATION.md` gives MCP sole ownership of every Unity inspection, build, import and mutation. A runner has no MCP. |
| Seal the bundle (`v12-build-prep.py`) | **Mac** | It hashes artifacts after the builds close; it must see the same filesystem Unity wrote to. |
| **Execute** the matrix / soaks / captures | **`ubuntu-24.04` runner** | `--execute` refuses Darwin and ARM64 by design, and the matrix runner "never performs or reverses the mutation itself". |

A CI job that starts Unity or edits `Heavy.asset` is a contract violation, not a shortcut.

## Workflows

| File | Fires on | Needs a runner? |
|---|---|---|
| `native-evidence.yml` | **dispatch only** | no — hosted ubuntu |
| `boundary.yml` | PR (path-filtered) · push to `master` | no |
| `multiplayer.yml` | PR (path-filtered) · push to `master` | its `build` job does — see below |
| `release-gates.yml` | PR (path-filtered) · push to `master` | no |
| `release.yml` | dispatch only | no |

**Nothing fires on a feature-branch push.** That is deliberate and it is the minute budget: this is
a private repo on the Free plan (2000 Linux minutes/month, 500 MB Actions storage). Do not add a
bare `push:` or a bare `pull_request:` — `release-gates.yml` carried both once and was the only
workflow running on every commit to every branch.

⚠ **The default branch is `master`, not `main`.** Three workflows shipped with
`push: branches: [main]` and therefore never fired on push at all. Fixed — but check the branch
name before writing a trigger, not the habit.

## Running the native matrix

One command, from the Mac, after sealing four targets:

```sh
Tools/session/v12-matrix-ci.sh full --run-id v12-<hash>-<stamp>
```

It packs, uploads to a release, dispatches, watches, and deletes the release on success (those
bundles are gigabytes against 500 MB of included storage). On refusal it **keeps** the release so a
retry needs no rebuild. `Tools/session/v12-matrix-ci.sh plumbing` proves the runner in ~1 minute
without a bundle — run it first after touching the workflow. Both carry `--self-test`.

Two mechanics that will waste an afternoon if you do not know them:

- **`workflow_dispatch` only exists if the workflow file is on the DEFAULT branch.** The file must
  be on `master` to raise the event. A dispatch then names a `--ref`, and the run uses *that* ref's
  workflow file and checks out *that* ref — so the tooling does not need to be on `master`, only
  the workflow file does. Keep the master copy minimal for exactly this reason.
- **Input validation is against the dispatched ref's file.** Add an input, push the branch, *then*
  dispatch — otherwise GitHub rejects it with `Unexpected inputs provided`.

## The self-hosted macOS runner

`multiplayer.yml`'s `build` job is gated on the repository variable `SELF_HOSTED_MAC`. It is off,
because zero runners are registered and an unguarded job would queue for its full 90-minute timeout
waiting for a machine that never answers, blocking `smoke` behind it.

Turning it on is **the user's decision about their own workstation**, not a lane's: a runner there
executes Unity batch jobs on demand and will contend with the editor lease
(`Tools/session/lease.sh`) and with whatever the user has open. Ask; do not enable it to unblock
yourself. It is also **not needed for the native matrix** — that path is hosted-only.

```sh
gh variable set SELF_HOSTED_MAC --body true   # only after a runner is registered
```

## Reading a run

A refused run is a measurement, and the refusal text is its content — `process exited before
server_started count 1: -6` is what named the `Process.MainModule` bug. Read the step summary
first, then the uploaded evidence artifact (7-day retention, deliberately short). Never re-run
hoping for green; find out what refused and why.
