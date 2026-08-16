using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Where an authoritative spawn LANDS, told to the lifecycle backend before the spawn
    /// rather than after it.
    ///
    /// <para><b>The defect this closes.</b> Every authoritative spawn used to be rented at
    /// the world origin and moved to its real position by the caller, one statement after
    /// <c>IEntityLifecycle.Apply</c> returned. That was invisible while nothing in the
    /// prefab list was pooled: the object existed for a few microseconds at (0,0,0) and
    /// nobody could see it. It stops being invisible the moment a spawn is also an NGO
    /// spawn, because <c>NetworkObject.Spawn()</c> serialises the transform into the
    /// spawn message AT THE CALL, and the caller's move afterwards arrives as an ordinary
    /// interpolated delta. A remote client would watch every Spinfusor disc streak in
    /// from the map origin before it flew — the first thing anyone would report from a
    /// playtest, and a defect that grows worse the faster the projectile is.</para>
    ///
    /// <para><b>Why a side channel and not a request field.</b> Position is not
    /// simulation identity: <c>EntityLifecycleRequest</c> lives in the frozen
    /// <c>Tarsiege.Simulation</c> assembly, where adding a field is a protocol-surface
    /// change under A2-006 and needs a version bump plus blessed goldens. A projectile
    /// appearing in the right place is worth no bytes on the wire, so the placement rides
    /// a runtime-only seam that the wire never sees.</para>
    ///
    /// <para><b>Contract.</b> A placement is consumed by AT MOST the next authoritative
    /// spawn and is cleared whether that spawn happened, was refused, or never came. A
    /// backend that has no placement pending rents at the origin exactly as before, so a
    /// composition that never calls this — every EditMode fixture with a hand-built
    /// resolver — is unchanged. Predicted spawns never consume a placement: a predicted
    /// artifact is §C5 layer-2a local-only and never reaches NGO.</para>
    /// </summary>
    public interface IAuthoritativeSpawnPlacement
    {
        /// <summary>
        /// Places the next authoritative spawn. Overwrites any placement not yet consumed
        /// — the last word before the spawn wins, which is the only rule that survives a
        /// caller that sets one and then refuses its own shot.
        /// </summary>
        void SetNextSpawnPlacement(Vector3 position, Quaternion rotation);

        /// <summary>
        /// Drops a placement that was set and not consumed. Idempotent; safe to call from
        /// a <c>finally</c> without knowing whether the spawn happened.
        /// </summary>
        void ClearNextSpawnPlacement();
    }
}
