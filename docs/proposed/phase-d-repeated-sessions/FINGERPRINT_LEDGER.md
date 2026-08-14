# Phase D-10 fingerprint ledger

| Row | Milestone | Atoms | Expected surface | Landed | Verified |
|---|---|---:|---|---|---|
| 0 | Preregister session-shell scope, planted reds, refusal and exact gates | 0 | v10; `c84c03cf571ad49e`, 414 lines; golden `44dc8771…5671e7` | ✅ RULED 2026-08-14 | ⏳ implementation + result |
| 1 | Red-first real NGO five-cycle and shutdown-edge fixtures; exact EditorSettings pin; in-process smoke harness | 0 | byte-identical | ✅ behavioral red: premature Offline while NGO owns transport; scope amended for truthful registered `session_shutdown` reason | ⏳ post-repair |
| 2 | Narrow lifecycle repair only where planted reds discriminate | 0 | byte-identical | ⏳ | ⏳ |
| 3 | Unity MCP focused/full gates + command-line in-process smoke + Linux 10-session soak | 0 | pre/post byte-identical; A2 inherited counts SAME | ⏳ | ⏳ frozen result |

The ledger does not treat a missing Linux build, unavailable runner, partial soak, editor lock, or
stale NUnit XML as a pass. D-10 unblocks D-11 only after row 3 is frozen `fixed`.
