# Relevancy threat model

**Scope:** Phase E6 visibility and Phase G9 anti-cheat posture.  This document models information a
hostile client can extract; it does not treat server-authoritative movement as protection against
wallhacks.

## Adversary and assets

The adversary is an authenticated player who controls their executable, reads all process memory,
records and decodes all traffic delivered to that process, automates input, and colludes with other
ordinary player accounts. They may operate a community server and are then trusted as that server's
administrator. They do not compromise the authoritative server, forge service credentials, break
transport cryptography, or obtain a privileged caster/admin credential.

The protected assets are an unspotted occluded player's current entity identity, position, velocity,
facing, loadout, cloak/jammer state, and lifecycle timing. Prior observations cannot be revoked: once
a player has been visible, the hostile client retains the last state it legitimately received. The
policy therefore bounds *new* information after occlusion; it cannot erase stale knowledge.

## Option analysis

| Policy | What a hostile player client learns | Principal failure |
|---|---|---|
| Degrade, never cull | An identifier and recurring location for every player for the whole match, including through terrain and base walls. Lower precision only changes aim quality; it does not prevent radar or route interception. | Wallhack and radar extraction are protocol features. |
| LOS cull | Current state for visible players and stale last-known state after occlusion. Boundary timing still reveals entry/exit events. | A missed or late LOS sample can remove a legitimate kilometre target; hard transitions visibly pop. |
| Hybrid | Full state while server-confirmed visible; deliberately coarse state for objective carriers and server-validated spotted targets; no new state for other occluded targets. | Carrier/spot status intentionally leaks bounded location; incorrect spotting validation or stale full-state delivery reopens the wallhack. |

The hybrid has the smallest exposure compatible with Tarsiege's long-range combat. Distance tiering
changes update rate *inside* a permitted visibility class; distance alone never grants visibility.

## Binding information-flow rules

1. The authoritative server computes LOS, spotting, carrier status, cloak, and jammer modifiers.
   A client may request an action but never asserts a relevance class or a successful spot.
2. Server-confirmed LOS grants the full class. A visible target enters immediately. When LOS is
   lost, exact updates stop immediately; presentation may briefly hold or fade the last received
   pose, but that stale pose is not a newly received relevant entity.
3. An objective carrier or server-validated spotted target has at least the coarse class even while
   occluded. Coarse data is a distinct schema with no exact transform/velocity fields; E7 must pin
   its quantization and cadence before it can ship.
4. An unspotted occluded target is absent from that observer's replication set. Lifecycle, reliable
   event, audio, score, and diagnostic messages must not smuggle its current transform or a stable
   per-target timing oracle around that rule.
5. Cloak and jammer can only reduce or delay information unless a server-owned game rule explicitly
   reveals a target. Their transitions are reason-coded and audited.
6. Public spectators consume a delayed replay stream, provisionally live-minus-30-seconds. True-live
   maximum relevance requires a separate privileged caster/admin credential and is never reachable
   by changing a player-session field. Community-server administrators are trusted for their own
   server and can observe authoritative state by definition.
7. Relevance decisions and transitions are server diagnostics. Ordinary clients receive only the
   protocol consequence, not hidden candidate lists or occlusion reasons for other targets.

## Query budget and overload behavior

At 64 players there are 4,032 ordered observer-target relations. The selected schedule evaluates
each relation at 10 Hz, staggered over the 60 Hz authoritative clock: six equal batches of 672 LOS
queries per tick. Carrier, spot, cloak, and jammer transitions enqueue a priority reevaluation but do
not allow an unbounded second pass. A relation whose visibility has not been confirmed by its
deadline fails toward hidden/coarse, never toward full.

The provisional relevance slice is **2.0 ms p99** inside the existing server full-frame gates of
8 ms p95 and 12 ms p99; it is not a new overall frame budget. On the current macOS Unity Editor,
`Tools/relevancy/unity-physics-cost.json` records 672 real `Physics.Raycast` calls per tick over the
shipping sandbox at 1.1191 ms p99 and zero managed allocation. This is a local feasibility result,
not dedicated-server release evidence. The release gate still measures relevance cost with the rest
of the 64-player server frame.

`Tools/relevancy/occlusion_cost.py` consumes the Unity-exported 685-collider AABB set and verifies the
schedule and broadphase shape without Unity. Its Python runtime is explicitly non-authoritative; the
checked result traverses about 20 BVH nodes and 1.09 candidate AABBs per query, while its roughly
12 ms p99 timing demonstrates why model runtime must not be substituted for the engine measurement.

## Anti-cheat posture

The default launch posture is authoritative dedicated servers plus community-hosted administration:
server-side validation, signed/version-gated builds where deployment controls permit it, audit
traces, rate limits, and admin moderation. No kernel anti-cheat dependency is introduced before a
distribution decision supplies an account, commercial terms, supported platforms, privacy posture,
and an operational owner. EAC or BattlEye can later add tamper cost, but neither changes the server's
obligation to withhold hidden state and neither is credited as a relevancy control.

## Abuse cases and required tests

| Abuse case | Required control/evidence |
|---|---|
| Modified client renders every received entity | Unspotted occluded entity is absent from received-set traces. |
| Client claims a spot or carrier transition | Server validates the causal game event; forged requests do not change class. |
| Visibility flicker exposes motion behind cover | Exact state stops on LOS loss; transition rate and stale-pose age are bounded and reason-coded. |
| Player escalates to maximum-relevance spectator | Role/credential separation test; player token cannot request true-live spectator data. |
| Reliable event leaks a hidden transform | Protocol-field audit plus observer test across lifecycle/combat events. |
| Query overload defaults targets visible | Forced-budget test proves overdue/failed queries resolve hidden or coarse and emit an overrun reason. |
| Hybrid breaks the defining long shot | Scripted 900 m carrier engagement succeeds at every preregistered latency condition. |

## Residual risk and falsification

Traffic volume and transition timing can still disclose aggregate activity unless later capture data
justifies padding; padding is not assumed. Colluding players combine their legitimate sightlines.
Administrators and privileged casters can inspect more state. Coarse carrier/spot disclosure is an
intentional game-rule leak.

The policy is falsified if a normal client receives current exact state for an unspotted occluded
target; if player credentials obtain true-live maximum relevance; if the 900 m carrier shot fails;
if playtests exceed the preregistered popping/transition ceiling; or if the 64-player native run
cannot keep relevance under 2 ms p99 while the full server frame stays under 8 ms p95 / 12 ms p99.
