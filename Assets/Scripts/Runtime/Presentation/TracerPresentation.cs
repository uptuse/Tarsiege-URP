using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// The hitscan TRACER as presentation, factored out of <c>HitscanWeaponDef</c> so the peer
    /// that RESOLVED the shot and a peer that merely WATCHED it draw the same streak.
    ///
    /// <para><b>Why it had to move.</b> <c>HitscanWeaponDef.FireRay</c> spawned the tracer inline,
    /// on the peer running the tick. Only the server registers <c>AvatarGameplaySystem</c>, so in
    /// a dedicated-server match that peer renders nothing: every hitscan shot in the game drew its
    /// streak where nobody could see it. <c>ReplicatedWeaponFireCue</c> rebuilds the cue on the
    /// client, and it needs the identical visual — one implementation, not a lookalike that drifts
    /// the first time the FX prefab is retuned.</para>
    ///
    /// <para><b>Presentation only.</b> Nothing here decides a hit, applies damage or reads the
    /// authoritative hit list. <see cref="ResolveVisualEndPoint"/> is a COSMETIC query whose
    /// answer only ever selects where to stop drawing a line — see its own remarks for the
    /// several ways it is deliberately allowed to differ from the authoritative ray.</para>
    /// </summary>
    public static class TracerPresentation
    {
        /// <summary>Matches the lifetime <c>HitscanWeaponDef</c> has always passed.</summary>
        public const float TracerLifetimeSeconds = 0.1f;

        /// <summary>
        /// Below this the streak is shorter than the muzzle flash covering it, and a
        /// zero-length <c>LookRotation</c> is undefined besides. Same floor as before the move.
        /// </summary>
        public const float MinimumTracerMetres = 0.1f;

        /// <summary>
        /// Reused by every presentation-side endpoint query so a Chaingun at 12 rounds/second
        /// allocates nothing. Sized well past any plausible column of colliders on one ray;
        /// an overflow simply loses the farthest candidates, which cannot matter — the query
        /// wants the NEAREST.
        /// </summary>
        static readonly RaycastHit[] EndPointScratch = new RaycastHit[16];

        /// <summary>
        /// Domain reload is disabled, and a <c>RaycastHit</c> carries a <c>Collider</c>
        /// REFERENCE — so without this the scratch buffer holds the previous play session's
        /// colliders, from a scene that no longer exists, for as long as the Editor is open. The
        /// same trap <c>FxUtil.Live</c> and <c>ImpactPresentation._profile</c> document about
        /// their own statics, and the reason the buffer is not merely left to be overwritten:
        /// it is only ever overwritten as far as the LAST query's hit count.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Array.Clear(EndPointScratch, 0, EndPointScratch.Length);

        /// <summary>
        /// One tracer between two world points. Scales the FX prefab along Z so a single authored
        /// streak covers any range, which is what <c>HitscanWeaponDef</c> has always done.
        /// </summary>
        public static GameObject Spawn(Vector3 from, Vector3 to, string fxName)
        {
            if (string.IsNullOrEmpty(fxName)) return null;
            Vector3 delta = to - from;
            float dist = delta.magnitude;
            if (dist < MinimumTracerMetres) return null;

            GameObject go = FxUtil.Spawn(fxName, (from + to) * 0.5f,
                Quaternion.LookRotation(delta / dist), TracerLifetimeSeconds);
            if (go == null) return go;

            Vector3 s = go.transform.localScale;
            go.transform.localScale = new Vector3(s.x, s.y, dist);
            return go;
        }

        /// <summary>
        /// Where a cosmetic tracer should STOP: the nearest solid thing on the aim ray that is not
        /// the shooter, or the weapon's maximum range if the ray reaches nothing.
        ///
        /// <para><b>This is not the shot, and must never be mistaken for it.</b> The authoritative
        /// ray was resolved on the server, from the server's collider positions, at the executing
        /// tick, with a spread offset drawn from the seeded <c>RngStream.WeaponSpread</c> — which
        /// is not replicated. This query runs on a client, a few ticks later, against
        /// interpolated proxies, with no spread. It will disagree with the real ray by a small
        /// angle and, against a moving target, by a metre or so of endpoint.</para>
        ///
        /// <para>That is acceptable for a streak that lives 0.1 s and settles nothing, and it is
        /// exactly why <see cref="ReplicatedWeaponFireCue"/> refuses to hang anything on the
        /// IDENTITY of what was hit. A tracer says "a shot went that way", which is true. It does
        /// not say "and it hit you", which this query is not entitled to claim.</para>
        ///
        /// <para><paramref name="shooterRoot"/> is skipped for the same reason
        /// <c>HitscanWeaponDef.FireRay</c> skips it: the muzzle node sits INSIDE the shooter's own
        /// capsule, so the first hit on any ray is otherwise the shooter, and every tracer would
        /// be a 0.3 m stub at the player's chest.</para>
        /// </summary>
        public static Vector3 ResolveVisualEndPoint(
            Vector3 origin,
            Vector3 direction,
            float range,
            Transform shooterRoot,
            out Collider hitCollider,
            out Vector3 hitNormal)
        {
            hitCollider = null;
            hitNormal = Vector3.up;

            Vector3 dir = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.forward;
            float maxRange = range > 0f ? range : 1f;
            Vector3 miss = origin + dir * maxRange;

            int count = Physics.RaycastNonAlloc(
                origin, dir, EndPointScratch, maxRange,
                GameLayers.ProjectileHitMask, QueryTriggerInteraction.Ignore);
            if (count <= 0) return miss;
            if (count > EndPointScratch.Length) count = EndPointScratch.Length;

            // NonAlloc does not order its results, and "nearest" is the whole answer here.
            float bestDistance = float.MaxValue;
            int best = -1;
            for (int i = 0; i < count; i++)
            {
                Collider candidate = EndPointScratch[i].collider;
                if (candidate == null) continue;
                if (shooterRoot != null && candidate.transform.root == shooterRoot) continue;
                if (EndPointScratch[i].distance >= bestDistance) continue;
                bestDistance = EndPointScratch[i].distance;
                best = i;
            }

            if (best < 0) return miss;
            hitCollider = EndPointScratch[best].collider;
            hitNormal = EndPointScratch[best].normal;
            return EndPointScratch[best].point;
        }
    }
}
