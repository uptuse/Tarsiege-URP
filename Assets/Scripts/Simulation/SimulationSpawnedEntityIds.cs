using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// Deterministic identity for entities the simulation itself spawns (C4: pack
    /// deployables; C5 adopts the same discipline for projectiles). A replayed tick must
    /// re-derive the SAME entity id and request sequence so the lifecycle service's
    /// idempotence recognises the re-execution instead of spawning a twin — which is why
    /// both values are pure functions of (owner, per-owner deploy sequence) and nothing
    /// else, hashed through the same FNV builder the state hashes use.
    ///
    /// <para>The request sequence is owner-salted because
    /// <c>EntityLifecycleService</c> keys idempotence on the sequence alone: two owners
    /// counting 1, 2, 3 privately would otherwise collide in the shared history as named
    /// <c>request_sequence_conflict</c> rejections.</para>
    /// </summary>
    public static class SimulationSpawnedEntityIds
    {
        /// <summary>
        /// Bit 50. Avatar ids allocate upward from <c>1 &lt;&lt; 48</c>; a spawned-entity
        /// id always carries this bit plus 50 hashed low bits, so the two ranges cannot
        /// meet within any credible session.
        /// </summary>
        public const ulong SpawnedNamespace = 1UL << 50;

        const ulong LowMask = SpawnedNamespace - 1UL;
        const byte EntitySalt = 2;
        const byte SequenceSalt = 1;

        public static EntityId DeriveDeployable(EntityId owner, ulong deploySequence)
        {
            ulong hashed = Hash(owner, deploySequence, EntitySalt) & LowMask;
            if (hashed == 0UL) hashed = 1UL;
            return new EntityId(SpawnedNamespace | hashed);
        }

        /// <summary>
        /// The tick participates so that the same logical request replayed at the same
        /// tick dedups, while a NEW request made after a rollback restored the deploy
        /// counter backward can never collide with history: the entity id may repeat by
        /// design (identity is replay-stable), but a request instance is (owner,
        /// sequence, tick)-unique.
        /// </summary>
        public static ulong DeriveRequestSequence(
            EntityId owner, ulong deploySequence, ulong tick)
        {
            ulong hashed = Hash(owner, deploySequence, SequenceSalt, tick);
            return hashed == 0UL ? 1UL : hashed;
        }

        static ulong Hash(EntityId owner, ulong deploySequence, byte salt, ulong tick = 0UL)
        {
            if (owner.Value == 0UL)
                throw new ArgumentOutOfRangeException(nameof(owner));
            if (deploySequence == 0UL)
                throw new ArgumentOutOfRangeException(nameof(deploySequence));

            var builder = new StateHashBuilder();
            builder.AppendByte(salt);
            builder.AppendUInt64(owner.Value);
            builder.AppendUInt64(deploySequence);
            builder.AppendUInt64(tick);
            return builder.Value;
        }
    }
}
