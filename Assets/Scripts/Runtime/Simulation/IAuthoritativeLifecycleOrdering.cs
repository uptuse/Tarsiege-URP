using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// Which share of the ordering table a <c>TryBegin</c> may allocate from.
    ///
    /// <para><b>This exists because the two callers have wildly different costs of
    /// refusal.</b> A pooled projectile refused a slot is a dropped shot — one round that
    /// never leaves the barrel, on a server already under the load that caused the refusal.
    /// An avatar refused a slot is a player who cannot join, or worse, a half-registered
    /// avatar whose next command reaches a route that is not there. The table cannot tell
    /// the two apart from the <c>EntityId</c> — a networked avatar's id is its
    /// <c>NetworkObjectId</c>, minted from the same space NGO gives a projectile — so the
    /// CALLER declares it, at the two sites that already differ.</para>
    ///
    /// <para><b><see cref="Contended"/> is the default and the fail-closed direction.</b> A
    /// caller that says nothing gets the stricter share; forgetting to classify a new call
    /// site costs a dropped spawn under saturation, never a stolen reserve.</para>
    /// </summary>
    public enum LifecycleAdmission : byte
    {
        /// <summary>
        /// Allocates only from unreserved capacity. Pooled content — projectiles,
        /// deployables, vehicles — everything that flows through the lifecycle backend.
        /// </summary>
        Contended = 0,

        /// <summary>
        /// May allocate from the reserve. Identities that bind through the damage egress:
        /// avatars and scene-authored healths. Bounded by the roster and the map, never by
        /// rate of fire.
        /// </summary>
        Reserved = 1
    }

    /// <summary>
    /// D-8's production boundary over one authoritative entity generation.
    /// Implementations fail closed: callers must publish the final state, finish
    /// committed effects, and only then authorize removal.
    /// </summary>
    public interface IAuthoritativeLifecycleOrdering
    {
        bool TryBegin(EntityId entity, out SimDiagnosticCode code);

        /// <summary>
        /// Begin, declaring which share of the table this identity may draw on. The
        /// two-argument overload is exactly this one with <see cref="LifecycleAdmission.Contended"/>.
        /// </summary>
        bool TryBegin(EntityId entity, LifecycleAdmission admission, out SimDiagnosticCode code);

        bool TryEmitFinalState(EntityId entity, out SimDiagnosticCode code);
        bool TryEmitCommittedEffects(EntityId entity, out SimDiagnosticCode code);
        bool TryEmitDespawn(EntityId entity, out SimDiagnosticCode code);

        /// <summary>
        /// The entity has left the world by a route that is not a despawn — a player who
        /// disconnected while alive. Walks the declared chain FORWARD from wherever the
        /// identity stands to the <c>Despawn</c> ordinal, one at a time, through the same
        /// emission gate every other caller uses.
        ///
        /// <para><b>It is not a door that forgets a live identity.</b> Nothing here removes
        /// a slot, skips an ordinal, or accepts an ordinal out of turn: the identity is
        /// RETIRED by completing its lifecycle, which is the same state a real despawn
        /// leaves behind and is exactly as auditable. An emission that arrives for that
        /// generation afterwards still lands on a slot at <c>Despawn</c> and is still
        /// refused.</para>
        ///
        /// <para><b>Idempotent, and that is the double-fire guard.</b> An identity already
        /// at <c>Despawn</c> — the player who disconnects in the same tick they die — has an
        /// empty walk and returns true having changed nothing.</para>
        ///
        /// <para>An identity the table does not hold returns FALSE with a named code: this
        /// method never invents a slot, and "release something that was never begun" is a
        /// caller defect the caller must see.</para>
        /// </summary>
        bool TryReleaseIdentity(EntityId entity, out SimDiagnosticCode code);

        bool TryGetCurrent(EntityId entity, out uint generation, out byte ordinal);
    }
}
