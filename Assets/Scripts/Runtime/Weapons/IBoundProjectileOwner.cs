namespace Tarsiege
{
    /// <summary>
    /// Whoever must be told that a projectile it spawned through the entity lifecycle has
    /// finished, so the DESPAWN goes through the lifecycle instead of straight back to the
    /// pool.
    ///
    /// <para><b>Why this interface exists rather than a second concrete type.</b>
    /// <c>Projectile</c> held its owner as a concrete <c>PackController</c>, which is
    /// correct for every shot an avatar fires and wrong for every shot a TURRET fires — a
    /// turret has no pack and must never enter <c>PackControllerState</c>. Without a seam
    /// the turret's only option was <c>ObjectPool.Return</c>, and returning a
    /// lifecycle-spawned instance to the pool behind the backend's back leaks the backend
    /// slot AND leaves the <c>NetworkObject</c> spawned — which on a client is a turret
    /// round frozen in mid-air for the rest of the match. One method, two implementers,
    /// no behaviour moved.</para>
    ///
    /// <para>The owner is responsible for consuming a FRESH request sequence for the
    /// despawn: the lifecycle service keys idempotence on the sequence alone, so a despawn
    /// that reused the spawn's number is swallowed as a duplicate and the entity never
    /// leaves.</para>
    /// </summary>
    public interface IBoundProjectileOwner
    {
        /// <summary>
        /// Ends the projectile with this durable entity id. Idempotent by contract: an
        /// entity the owner no longer tracks is a no-op, because a rollback may already
        /// have removed it.
        /// </summary>
        void ReleaseProjectile(ulong entity);
    }
}
