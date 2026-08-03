# Networking — the NGO session layer (loaded only when working here)

This assembly owns the Netcode-for-GameObjects session: bootstrap, ownership, entity lifecycle,
match authority, and evidence coordination. **It is not `Assets/Scripts/Runtime/Net/`** — that
folder is launch config, protocol constants, and NDJSON tracing, and has its own `CLAUDE.md`.
`Tarsiege.Networking` sits at the top of the ladder; nothing else may reference it.

- **The NGO session object MUST be a scene ROOT.** `NetworkManager.OnEnable()` calls
  `NetworkManagerCheckForParent()` then `DontDestroyOnLoad` — nested, it throws in a player build
  and pops an error dialog in the editor. The scene is generated, so this is enforced in
  `SceneForge` (`Assets/Scripts/Editor/Build/SceneForge.cs`), not by hand.
- **Match state mutates only through `MatchDirector`**, gated on `MatchAuthority.IsAuthority`.
  `NetworkMatchAuthority` is one implementation of `IMatchAuthority`; `LocalMatchAuthority` is the
  other. Flags and stands *ask*; the director *decides*. Do not add a second write path.
- Network prefabs need a stable ID and a full entity policy row (A2-003) —
  `Tools/boundary/a2/network-prefabs.tsv`, allocated append-only via
  `python3 Tools/content/id_alloc.py`. The eight policy columns are deliberate, not defaults.
- Every network message needs a max size and a delivery policy (A2-007), and the protocol surface
  is frozen (A2-006): schemas, enums, `SimulationConfig` layout, and codec byte sizes cannot change
  without a version bump plus human-blessed goldens. See the root contract's *Stop and escalate*.

## Evidence
**Host mode is developer convenience, never evidence.** No server-authority, latency, or scale claim
may rest on a single-process editor session. Those claims belong to the two-process and soak lanes
(`Tools/smoke-two-process.sh`, `Tools/smoke-linux-server.sh`, `Tools/soak-multiplayer.sh`,
`Tools/b1-latency-matrix.sh`) → `artifacts-and-evidence` skill.

Gates after any edit here: `Tools/boundary/boundary check` (ratchet) + EditMode/PlayMode tests.
This whole folder is a **serial-only surface** — coordinate via `docs/MULTIPLAYER_PARALLEL_BOARD.md`,
and check `docs/POSTURE.md` before advancing a roadmap phase.
