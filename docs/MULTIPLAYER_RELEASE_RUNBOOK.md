# Multiplayer release runbook

This is the operational companion to `Tools/release/release-gates.tsv`. A row means the
command and response are adopted; it does not mean the command passed for a candidate.
Run `python3 Tools/release/runbook_lint.py --gates` after changing either file.

Exit codes are uniform: `0` passed, `1` produced findings, and `2` could not produce a
verdict. Never promote exit `2`, a fixture result, or an empty artifact directory into
release evidence. Preserve the complete stdout/stderr and record its SHA-256 in
`Tools/release/release-evidence.tsv` only after the run actually occurs.

## Gate commands and response

| Gate | Command | Response |
|---|---|---|
| `strip.asmdef` | `bash Tools/release/check-server-strip.sh --assemblies` | Stop on new assembly debt; zero tolerance still requires the no-baseline command. |
| `strip.symbols` | `bash Tools/release/check-server-strip.sh --symbols` | Stop on new symbol debt; do not call a ratchet pass zero debt. |
| `strip.localonly` | `python3 Tools/release/boundary_rule.py --rule A2-009` | Stop on an A2-009 finding or any aggregate unable result. |
| `strip.payload-roots` | `Tools/release/validate-server-payload-roots.py` | Stop if a forbidden payload lacks live root attribution. On a clean BuildReport, require the explicit zero-payload/zero-root `no-remaining-payload-debt` verdict. |
| `version.registry` | `Tools/wire/schema.py` | Stop on registry or history drift. |
| `version.surface` | `Tools/check-simulation-boundary.sh` | Stop on protocol surface or golden drift. |
| `version.fleet` | `bash Tools/release/version-gate.sh` | Exit two is expected until a recorded candidate exists; never infer compatibility. |
| `version.rollback` | `python3 Tools/release/compat_matrix.py --rollback` | Exit two is expected for example fleet rows; require reachable recorded artifacts. |
| `version.compat` | `python3 Tools/release/compat_matrix.py` | Require every recorded client and server matrix cell. |
| `registry.contract` | `python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'` | Stop on any discovery contract failure. |
| `registry.ttl` | `python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'` | Stop if expiry-on-read or non-resurrection fails. |
| `registry.filter` | `python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'` | Stop if incompatible listings remain visible. |
| `identity.token` | `python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'` | Stop on issue, validation, expiry or revocation failure. |
| `identity.slot` | `python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'` | Stop if account identity crosses the opaque slot boundary. |
| `identity.approval` | `python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'` | Stop on fail-open approval or reason-code drift. |
| `bw.schema` | `Tools/wire/schema.py` | Stop on undeclared width, quantization or size. |
| `bw.decode` | `python3 -m unittest discover -s Tools/wire -p 'test_decode.py'` | Stop on decode or attribution regression. |
| `bw.residual` | `python3 -m unittest discover -s Tools/wire -p 'test_decode.py'` | Stop if unattributed bytes are omitted. |
| `sec.scope` | `python3 Tools/release/security_scope.py` | Stop on missing, duplicate or placeholder security scope. |
| `sec.bind` | `python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'` | Stop if an unsafe public service bind is admitted. |
| `sec.bounds` | `python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'` | Stop if input is examined before its bounds are enforced. |
| `sec.unknownkeys` | `python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'` | Stop if an unknown request key is ignored. |
| `sec.artifacts` | `python3 Tools/release/artifact_hygiene.py --artifacts Artifacts/release-input` | Stop and rotate any exposed credential before restaging. |
| `sec.secrets` | `python3 Tools/release/artifact_hygiene.py --tree` | Stop and rotate any committed credential; findings never print values. |
| `sec.deps` | `python3 Tools/release/security_scope.py --deps` | Stop until every direct package matches one ownership and licence policy. |
| `chaos.identity` | `python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'` | Stop if stale or absent authority admits a client. |
| `chaos.clockskew` | `python3 -m unittest discover -s Tools/services -t Tools/services -p 'test_*.py'` | Stop on expiry-boundary or time-rewind resurrection. |
| `chaos.diskfull` | `bash Tools/release/run-chaos.sh --case disk-full` | Stop if ENOSPC corrupts finalized evidence or leaves a partial temporary. |
| `ops.runbooks` | `python3 Tools/release/runbook_lint.py` | Stop on missing commands, inputs, responses or runner drift. |
| `ops.gatecoverage` | `python3 Tools/release/runbook_lint.py --gates` | Stop until each adopted local gate has exactly one row. |
| `ops.retention` | `python3 Tools/release/artifact_hygiene.py --retention` | Stop if an artifact is unclassified or the byte cap is exceeded; pruning remains explicit. |
| `ci.enforced` | `python3 Tools/release/run_local_gates.py --check-workflow` | Stop on path filtering, continue-on-error or missing push and pull-request coverage. |
| `stage.bundle` | `python3 -m unittest discover -s Tools/release -p 'test_*.py'` | Stop on compatibility, partial-output or input-integrity regression. |
| `stage.determinism` | `python3 -m unittest discover -s Tools/release -p 'test_*.py'` | Stop if identical staging inputs change the archive digest. |
| `stage.workflow` | `python3 Tools/release/run_local_gates.py --check-stage-workflow` | Stop if labels, hygiene or ELF verification disappear or a deploy command appears. |
| `audit.classes` | `python3 Tools/release/phase_g_audit.py` | Stop on a receipt whose provenance exceeds its evidence class. |
| `audit.ship` | `python3 Tools/release/phase_g_audit.py --ship` | Ship only on exit zero; the correct current result is refusal. |

## Candidate staging

The manually dispatched `Stage multiplayer release` workflow accepts one artifact
containing `Builds/Linux64`, `candidate-version.tsv`, `g1-g2-unity-tests.xml`,
`strip.buildreport.json`, and `strip.elf.json`. It scans the inputs, reruns the native
ELF closure, requires both strip receipts to bind the exact candidate server bytes,
checks the recorded fleet, stages deterministic bytes, supplies the complete version
tuple as OCI labels, builds without pushing, verifies those labels, and uploads the
stage plus `stage.image` receipt. The Unity XML must contain green discovered cases for
both `Tarsiege.Tests.Networking.DiscoveryProtocolTests` and
`Tarsiege.Tests.Networking.IdentityApprovalTests`.

The current v11 clean build is tooling preflight only. Run this workflow for release
evidence only after v12 activation and a fresh strip-clean build/candidate/fleet tuple;
never register the v11 image as the final shipping candidate.

No command in this repository is authorized to invent registry, hosting, signing,
identity-provider, public-soak, or deployment evidence. Those gates remain blocked until
their named external authority exists and produces an attested receipt.
