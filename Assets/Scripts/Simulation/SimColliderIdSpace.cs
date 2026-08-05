using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// The partition of the 32-bit stable collider id space between the two things that
    /// mint ids, so a hit can never be attributed to the wrong minter. ADR-0007 R3.
    ///
    /// <para><b>Bit 31 clear</b> — FORGE-AUTHORED. Emitted by <c>ColliderIdentityForge</c>
    /// onto the static map, shipped in the generated map-revision table, hashed by
    /// manifest row 6101. Permanent for the life of the scene object.</para>
    ///
    /// <para><b>Bit 31 set</b> — LIFECYCLE-DERIVED. Minted for a dynamic entity's
    /// colliders and registered through the entity lifecycle service's registration door.
    /// Never hashed: instance identity is not content (§C8).</para>
    ///
    /// <para>The partition is what lets the row-6101 drift check compare SETS honestly.
    /// Without it, a lifecycle id could collide with a forge id and the registry would
    /// resolve a moving turret's hit onto a hashed piece of terrain — the exact
    /// mis-attribution the stable-id contract exists to prevent.</para>
    /// </summary>
    public static class SimColliderIdSpace
    {
        /// <summary>Set on every lifecycle-derived id, clear on every forge-authored id.</summary>
        public const uint LifecycleBit = 1U << 31;

        /// <summary>The 31 bits a forge-authored id may use.</summary>
        public const uint ForgeMask = LifecycleBit - 1U;

        const byte ColliderSalt = 4;

        public static bool IsForgeAuthored(uint stableColliderId) =>
            stableColliderId != 0U && (stableColliderId & LifecycleBit) == 0U;

        public static bool IsLifecycleDerived(uint stableColliderId) =>
            (stableColliderId & LifecycleBit) != 0U;

        /// <summary>
        /// Folds a full 32-bit hash into the forge-authored half. Zero is remapped
        /// because zero means "no id"; a post-mask collision is a forge failure, never a
        /// silent renumber.
        /// </summary>
        public static uint ToForgeAuthored(uint hash)
        {
            uint masked = hash & ForgeMask;
            return masked == 0U ? 1U : masked;
        }

        /// <summary>
        /// One dynamic entity's collider id: a pure function of (entity, collider ordinal
        /// within that entity), so a pooled instance re-rented for the same entity
        /// re-derives the same ids and a replayed spawn cannot mint a twin. The ordinal
        /// is the instance's deterministic collider order, not an allocation counter.
        /// </summary>
        public static uint DeriveDynamic(EntityId owner, int colliderOrdinal)
        {
            if (owner.Value == 0UL)
                throw new ArgumentOutOfRangeException(nameof(owner));
            if (colliderOrdinal < 0)
                throw new ArgumentOutOfRangeException(nameof(colliderOrdinal));

            var builder = new StateHashBuilder();
            builder.AppendByte(ColliderSalt);
            builder.AppendUInt64(owner.Value);
            builder.AppendInt32(colliderOrdinal);
            uint folded = unchecked((uint)(builder.Value ^ (builder.Value >> 32)));
            return folded | LifecycleBit;
        }
    }
}
