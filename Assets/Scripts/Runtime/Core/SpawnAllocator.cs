using System.Collections.Generic;
using UnityEngine;
using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// How good the placement the allocator managed to find actually was. Reported
    /// rather than hidden, because "we spawned you inside someone" and "we spawned you
    /// somewhere safe" are different events and only one of them is worth diagnosing
    /// (§C13 — every degradation carries a machine-readable reason).
    /// </summary>
    public enum SpawnQuality
    {
        /// <summary>Empty capsule, no hostile within the preferred stand-off.</summary>
        Clear,
        /// <summary>Empty capsule, but a hostile is close enough to contest it.</summary>
        Contested,
        /// <summary>Nothing was empty. Accepted anyway — a body overlap beats not spawning.</summary>
        Occupied,
        /// <summary>The team has no spawn markers at all. Position is the documented default.</summary>
        Fallback,
        /// <summary>
        /// The team HAS markers and every one of them is blocked by a body, and the caller
        /// asked to be refused rather than interpenetrated
        /// (<see cref="SpawnExhaustionPolicy.Refuse"/>).
        ///
        /// <para>Distinct from <see cref="Occupied"/> on purpose: Occupied is "we spawned you
        /// into someone", Exhausted is "we did not spawn you". Distinct from
        /// <see cref="Fallback"/> too — Fallback is a content bug (a team with no markers),
        /// Exhausted is a capacity fact about a base that is currently full.</para>
        /// </summary>
        Exhausted
    }

    /// <summary>
    /// What the allocator does when a team's markers are all blocked.
    ///
    /// <para>The shipped behaviour is <see cref="PlaceAnyway"/> and it stays the default,
    /// because for a living player refusing to spawn is worse than a body overlap: an overlap
    /// resolves itself in a frame, a refusal is a player who is simply not in the match. What
    /// was missing was the *choice* — the ceiling audit's finding was that exhaustion had no
    /// name and no caller could ever see it, so a base authored with four markers and filling
    /// with sixteen bodies degraded silently.</para>
    ///
    /// <para><see cref="Refuse"/> exists for the callers for whom the trade runs the other way:
    /// a bot director that can simply try again next tick, a scenario fixture that must not
    /// silently under-provision, and any capacity gate that wants "this base is full" to be a
    /// fact rather than a guess.</para>
    /// </summary>
    public enum SpawnExhaustionPolicy
    {
        /// <summary>Serve the request anyway, reporting <see cref="SpawnQuality.Occupied"/>.</summary>
        PlaceAnyway,
        /// <summary>Refuse, reporting <see cref="SpawnQuality.Exhausted"/>.</summary>
        Refuse
    }

    /// <summary>Where a spawn actually put the body, and how happy the allocator was about it.</summary>
    public readonly struct SpawnPlacement
    {
        public readonly Vector3 Position;
        public readonly Quaternion Rotation;
        public readonly SpawnPoint Point;
        public readonly SpawnQuality Quality;

        public SpawnPlacement(Vector3 position, Quaternion rotation,
            SpawnPoint point, SpawnQuality quality)
        {
            Position = position;
            Rotation = rotation;
            Point = point;
            Quality = quality;
        }
    }

    /// <summary>
    /// The world queries spawn selection needs, behind an interface.
    ///
    /// §C6 forbids direct <c>Physics.*</c> calls from simulation and routes world queries
    /// through <c>ISimWorldQuery</c>. That interface is Phase A2 work and does not exist
    /// yet, so this is deliberately the *smallest* seam that lets the allocator itself be
    /// pure and testable now, and lets A2 replace the implementation without touching the
    /// selection rules. It is a placeholder for <c>ISimWorldQuery</c>, not a competitor to
    /// it — when A2 lands, this interface is implemented over it or deleted in favour of it.
    /// </summary>
    public interface ISpawnClearanceProbe
    {
        /// <summary>True when no body or structure occupies the capsule at this stand position.</summary>
        bool IsBodyClear(Vector3 standPosition);

        /// <summary>
        /// Distance to the nearest living hostile, or <see cref="float.PositiveInfinity"/>
        /// when there is none.
        /// </summary>
        float NearestHostileDistance(Vector3 standPosition, Team team);
    }

    /// <summary>
    /// Deterministic, no-replacement, clearance-checked spawn allocation.
    ///
    /// Replaces a picker that rescanned the scene with <c>FindObjectsByType</c> on every
    /// request, drew from <c>UnityEngine.Random</c>, selected with replacement, and did no
    /// occupancy check at all — the four defects BOT_PLAN.md T1.5 names.
    ///
    /// Four properties are load-bearing, each for a stated reason:
    ///
    /// <list type="bullet">
    /// <item><b>Deterministic.</b> Selection draws from a §C7 <see cref="RngStream.Spawn"/>
    /// stream keyed by match seed, team and request ordinal — never <c>UnityEngine.Random</c>,
    /// which §C7 forbids inside the boundary and which makes a spawn unreplayable.</item>
    /// <item><b>Canonically ordered.</b> Candidates sort by authored ordinal, then quantized
    /// position (§C6). Never by instance id, which is not a cross-process identity.</item>
    /// <item><b>Without replacement.</b> A deterministic shuffle then a walk, so a team's
    /// markers are exhausted before any is reused. With-replacement selection is what makes
    /// two simultaneous spawns land on the same marker.</item>
    /// <item><b>Clock-free.</b> Reservation expiry takes <c>now</c> as an argument rather than
    /// reading <c>Time</c>, because §C4 says simulation never reads it. The caller supplies
    /// the clock today; <c>SimContext.Tick</c> supplies it after A2, with no signature change.</item>
    /// </list>
    ///
    /// §C6 classification of the mutable statics here: <c>_requestCount</c> is <b>SimState</b>
    /// (it advances the RNG key, so replay must restore it); <c>Reservations</c> is
    /// <b>TickScratch</b> (a same-tick collision guard, never replicated); <c>Probe</c> and
    /// <c>MatchSeed</c> are <b>SimConfig</b>. Declared here because §C6 requires classification
    /// in code even though the analyzer that enforces it is A2 work.
    /// </summary>
    public static class SpawnAllocator
    {
        /// <summary>
        /// Lift off the authored marker plane. The player capsule's origin is at the feet
        /// (<c>center = (0, 1, 0)</c>, <c>height = 2</c> — see <c>PrefabForge.ForgePlayer</c>),
        /// so this is ground clearance, not a half-height correction.
        /// </summary>
        public const float GroundLift = 0.5f;

        /// <summary>
        /// Mirrors the player <c>CharacterController</c>. Duplicated constants are a
        /// content-drift hazard (§C8), so <c>SmokeRunner</c> asserts these against the
        /// prefab rather than trusting the comment.
        /// </summary>
        public const float BodyRadius = 0.45f;
        public const float BodyHeight = 2f;

        /// <summary>How far a hostile must be for a marker to count as uncontested.</summary>
        public const float PreferredHostileClearance = 35f;

        /// <summary>
        /// How long a chosen marker stays reserved. Long enough that two spawns in the
        /// same frame cannot collide, short enough that it never starves a small base.
        /// </summary>
        public const float ReservationSeconds = 1.5f;

        /// <summary>
        /// Where a team with no markers ends up. Documented rather than incidental: this
        /// is the value the old picker returned silently, and returning it silently is how
        /// Beta players ended up at the world origin without anyone noticing.
        /// </summary>
        public static readonly Vector3 FallbackPosition = new Vector3(0f, 2f, 0f);

        const int TeamSlots = 3; // Neutral / Alpha / Beta

        // --- SimConfig (§C6)
        static ISpawnClearanceProbe _probe;

        /// <summary>Per-match seed. Frozen into SimulationConfig at match start (§C8).</summary>
        public static ulong MatchSeed { get; private set; }

        /// <summary>
        /// Swappable for tests and for the A2 <c>ISimWorldQuery</c> implementation.
        /// Defaults to the PhysX-backed probe.
        /// </summary>
        public static ISpawnClearanceProbe Probe
        {
            get => _probe ??= new PhysicsSpawnClearanceProbe();
            set => _probe = value;
        }

        /// <summary>
        /// What <see cref="TryAllocate"/> does when every marker a team owns is blocked.
        /// SimConfig (§C6) — frozen for the match, never varied per request, so two peers
        /// replaying the same match make the same refusals.
        /// </summary>
        public static SpawnExhaustionPolicy ExhaustionPolicy { get; set; } =
            SpawnExhaustionPolicy.PlaceAnyway;

        // --- SimState (§C6): advances the RNG key, so replay must restore it.
        static readonly int[] RequestCount = new int[TeamSlots];

        // --- TickScratch (§C6): same-tick collision guard only.
        static readonly List<Reservation> Reservations = new List<Reservation>(8);

        // Reused buffers. DerivedCache (§C6) — rebuilt every request, never replicated.
        static readonly List<SpawnPoint> Candidates = new List<SpawnPoint>(16);

        struct Reservation
        {
            public SpawnPoint point;
            public float releaseAt;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _probe = null;
            MatchSeed = 0UL;
            ExhaustionPolicy = SpawnExhaustionPolicy.PlaceAnyway;
            System.Array.Clear(RequestCount, 0, RequestCount.Length);
            Reservations.Clear();
            Candidates.Clear();
        }

        /// <summary>
        /// Starts a fresh allocation epoch. Called on match start/restart so a replayed
        /// match reproduces its spawn sequence exactly.
        /// </summary>
        public static void Reset(ulong matchSeed)
        {
            MatchSeed = matchSeed;
            System.Array.Clear(RequestCount, 0, RequestCount.Length);
            Reservations.Clear();
        }

        /// <summary>How many spawns this team has been allocated since the last reset.</summary>
        public static int RequestsServed(Team team) => RequestCount[Index(team)];

        /// <summary>
        /// Allocates a spawn for <paramref name="team"/>.
        ///
        /// <paramref name="now"/> is the caller's clock, used only to expire reservations.
        /// Passing a constant makes reservations permanent for the duration of the call
        /// sequence, which is what the EditMode tests want.
        /// </summary>
        public static bool TryAllocate(Team team, float now, out SpawnPlacement placement)
        {
            GatherCandidates(team);

            if (Candidates.Count == 0)
            {
                placement = new SpawnPlacement(
                    FallbackPosition, Quaternion.identity, null, SpawnQuality.Fallback);
                return false;
            }

            // Keyed by (team, request ordinal): stateless given the counter, so a replay
            // that restores the counter reproduces the whole sequence. §C7.
            int teamIndex = Index(team);
            var rng = DeterministicRng.ForStream(
                MatchSeed, RngStream.Spawn, (ulong)teamIndex, (ulong)(uint)RequestCount[teamIndex]);
            rng.Shuffle(Candidates);

            PruneReservations(now);

            // Degradation ladder, most-preferred first. Each pass walks the shuffled list
            // once, so within a pass no marker is considered twice — that is the
            // "without replacement" property.
            SpawnPoint chosen =
                FirstMatching(team, requireUncontested: true, respectReservations: true);
            SpawnQuality quality = SpawnQuality.Clear;

            if (chosen == null)
            {
                chosen = FirstMatching(team, requireUncontested: false, respectReservations: true);
                quality = SpawnQuality.Contested;
            }
            if (chosen == null)
            {
                chosen = FirstMatching(team, requireUncontested: false, respectReservations: false);
                quality = SpawnQuality.Contested;
            }
            if (chosen == null)
            {
                // EXHAUSTION — every marker this team owns is blocked by a body.
                //
                // Named rather than absorbed. The default is still "spawn anyway": for a
                // living player, an overlap resolves itself in a frame and a refusal does not.
                // But a caller that can retry, or that needs capacity to be a fact, can ask to
                // be refused instead — and then it is told so, rather than handed an
                // interpenetrating placement it cannot distinguish from a good one.
                if (ExhaustionPolicy == SpawnExhaustionPolicy.Refuse)
                {
                    // No reservation and NO ordinal consumed, for the same reason the
                    // no-markers path consumes none: the counter keys the RNG, so a refusal
                    // that advanced it would make two machines with different occupancy
                    // diverge for the rest of the match. The marker is still reported so the
                    // caller can say WHERE it would have gone.
                    placement = new SpawnPlacement(
                        Candidates[0].StandPosition, Candidates[0].StandRotation,
                        Candidates[0], SpawnQuality.Exhausted);
                    return false;
                }

                chosen = Candidates[0];
                quality = SpawnQuality.Occupied;
            }

            Reserve(chosen, now);
            RequestCount[teamIndex]++;

            placement = new SpawnPlacement(
                chosen.StandPosition, chosen.StandRotation, chosen, quality);
            return true;
        }

        /// <summary>
        /// Would a request for this team right now find every marker blocked?
        ///
        /// <para>A pure query: it draws no randomness, consumes no request ordinal, takes no
        /// reservation and needs no clock, so a capacity gate can ask it every tick without
        /// perturbing the replayable sequence. That is exactly why it ignores reservations —
        /// the allocator's third rung ignores them too, so "no candidate is body-clear" is the
        /// precise condition under which selection falls through to the exhaustion rung.</para>
        ///
        /// <para>False for a team with no markers at all: that is
        /// <see cref="SpawnQuality.Fallback"/>, a content bug, and conflating the two would
        /// report a missing base as a full one.</para>
        /// </summary>
        public static bool IsExhausted(Team team)
        {
            GatherCandidates(team);
            if (Candidates.Count == 0) return false;

            var probe = Probe;
            for (int i = 0; i < Candidates.Count; i++)
                if (probe.IsBodyClear(Candidates[i].StandPosition)) return false;
            return true;
        }

        // ------------------------------------------------------------------ internals

        static SpawnPoint FirstMatching(Team team, bool requireUncontested, bool respectReservations)
        {
            var probe = Probe;
            for (int i = 0; i < Candidates.Count; i++)
            {
                SpawnPoint point = Candidates[i];
                if (respectReservations && IsReserved(point)) continue;

                Vector3 stand = point.StandPosition;
                if (!probe.IsBodyClear(stand)) continue;
                if (requireUncontested &&
                    probe.NearestHostileDistance(stand, team) < PreferredHostileClearance) continue;

                return point;
            }
            return null;
        }

        static void GatherCandidates(Team team)
        {
            Candidates.Clear();
            var all = RegistryOf<SpawnPoint>.Items;
            for (int i = 0; i < all.Count; i++)
            {
                SpawnPoint p = all[i];
                if (p == null || p.team != team) continue;
                if (!p.isActiveAndEnabled) continue;
                Candidates.Add(p);
            }
            Candidates.Sort(CompareCanonical);
        }

        /// <summary>
        /// Canonical ordering (§C6). Authored ordinal first; quantized position breaks ties
        /// and carries scenes whose markers predate the ordinal field. Millimetre
        /// quantization because raw float comparison is not a stable total order across
        /// builds. Never instance id — it is not a cross-process identity.
        /// </summary>
        static int CompareCanonical(SpawnPoint a, SpawnPoint b)
        {
            int byOrdinal = a.ordinal.CompareTo(b.ordinal);
            if (byOrdinal != 0) return byOrdinal;

            Vector3 pa = a.transform.position, pb = b.transform.position;
            int byX = Quantize(pa.x).CompareTo(Quantize(pb.x));
            if (byX != 0) return byX;
            int byZ = Quantize(pa.z).CompareTo(Quantize(pb.z));
            if (byZ != 0) return byZ;
            return Quantize(pa.y).CompareTo(Quantize(pb.y));
        }

        static int Quantize(float v) => Mathf.RoundToInt(v * 1000f);

        static void PruneReservations(float now)
        {
            for (int i = Reservations.Count - 1; i >= 0; i--)
                if (Reservations[i].point == null || Reservations[i].releaseAt <= now)
                    Reservations.RemoveAt(i);
        }

        static bool IsReserved(SpawnPoint point)
        {
            for (int i = 0; i < Reservations.Count; i++)
                if (Reservations[i].point == point) return true;
            return false;
        }

        static void Reserve(SpawnPoint point, float now)
        {
            for (int i = 0; i < Reservations.Count; i++)
            {
                if (Reservations[i].point != point) continue;
                Reservations[i] = new Reservation
                { point = point, releaseAt = now + ReservationSeconds };
                return;
            }
            Reservations.Add(new Reservation
            { point = point, releaseAt = now + ReservationSeconds });
        }

        static int Index(Team team)
        {
            int i = (int)team;
            return i >= 0 && i < TeamSlots ? i : 0;
        }
    }

    /// <summary>
    /// PhysX-backed clearance probe. Lives outside <see cref="SpawnAllocator"/> so the
    /// allocator's selection rules stay free of engine queries and testable headlessly —
    /// and so Phase A2 can swap in an <c>ISimWorldQuery</c> implementation by replacing
    /// this class alone.
    /// </summary>
    public sealed class PhysicsSpawnClearanceProbe : ISpawnClearanceProbe
    {
        /// <summary>
        /// Bodies and structures that make a marker unusable. Terrain is deliberately
        /// absent: a marker buried in terrain is a scene-authoring bug, and treating it as
        /// runtime occupancy would silently degrade every spawn instead of failing the
        /// forge validation that should catch it. <c>SmokeRunner</c> checks that instead.
        /// </summary>
        static readonly int BlockingMask =
            (1 << GameLayers.Player) | (1 << GameLayers.Vehicle) |
            (1 << GameLayers.Deployable) | (1 << GameLayers.BaseObject);

        public bool IsBodyClear(Vector3 standPosition)
        {
            Vector3 bottom = standPosition + Vector3.up * SpawnAllocator.BodyRadius;
            Vector3 top = standPosition +
                          Vector3.up * (SpawnAllocator.BodyHeight - SpawnAllocator.BodyRadius);
            return !Physics.CheckCapsule(bottom, top, SpawnAllocator.BodyRadius,
                BlockingMask, QueryTriggerInteraction.Ignore);
        }

        /// <summary>
        /// Reads the registry rather than running an overlap query: it is cheaper, it
        /// cannot miss a hostile whose collider is on an unexpected layer, and it yields a
        /// stable iteration order, which an overlap query does not (§C6).
        /// </summary>
        public float NearestHostileDistance(Vector3 standPosition, Team team)
        {
            float nearestSqr = float.PositiveInfinity;
            var entities = RegistryOf<TargetableEntity>.Items;
            for (int i = 0; i < entities.Count; i++)
            {
                TargetableEntity e = entities[i];
                if (e == null || !e.IsAlive) continue;
                if (!TeamUtil.IsHostile(team, e.team)) continue;

                float sqr = (e.transform.position - standPosition).sqrMagnitude;
                if (sqr < nearestSqr) nearestSqr = sqr;
            }
            return float.IsPositiveInfinity(nearestSqr)
                ? float.PositiveInfinity
                : Mathf.Sqrt(nearestSqr);
        }
    }
}
