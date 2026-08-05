using System;
using System.Text;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// Deterministic identity for entities the SCENE authors: the force fields, target
    /// dummies and parked vehicles that exist before any spawn request and outlive every
    /// match reset. ADR-0007.
    ///
    /// <para>The three entity-id namespaces do not overlap by construction: avatars
    /// allocate upward from bit 48, scene-authored entities carry bit 49 plus 49 hashed
    /// low bits, and simulation-spawned entities carry bit 50
    /// (<see cref="SimulationSpawnedEntityIds"/>). A scene-authored id is a pure function
    /// of the object's stable scene key — the same hierarchy-path-with-occurrence key the
    /// collider forge derives static collider ids from — so every peer that loads the
    /// same scene derives the same id without exchanging a byte, and inserting an
    /// unrelated object does not renumber its neighbours.</para>
    ///
    /// <para>These ids are INSTANCE identity, not content. They are deliberately NOT
    /// hashed into the content manifest (§C8, ADR-0007 R1): the manifest freezes what the
    /// two peers agree the world is MADE OF, and a scene entity's instance id adds no
    /// information the map revision does not already carry.</para>
    /// </summary>
    public static class SceneAuthoredEntityIds
    {
        /// <summary>
        /// Bit 49. Avatars allocate upward from <c>1 &lt;&lt; 48</c> and simulation-spawned
        /// entities carry <c>1 &lt;&lt; 50</c>, so the three ranges cannot meet.
        /// </summary>
        public const ulong SceneAuthoredNamespace = 1UL << 49;

        const ulong LowMask = SceneAuthoredNamespace - 1UL;
        const byte EntitySalt = 3;

        /// <summary>
        /// Derives the permanent entity id of one scene-authored object from its stable
        /// scene key (<c>/Root#0/Child#1/...</c>, the collider forge's derivation).
        /// </summary>
        public static EntityId Derive(string stableSceneKey)
        {
            if (string.IsNullOrEmpty(stableSceneKey))
                throw new ArgumentException(
                    "A scene key is required.", nameof(stableSceneKey));

            var builder = new StateHashBuilder();
            builder.AppendByte(EntitySalt);
            builder.AppendBytes(Encoding.UTF8.GetBytes(stableSceneKey));
            ulong hashed = builder.Value & LowMask;
            if (hashed == 0UL) hashed = 1UL;
            return new EntityId(SceneAuthoredNamespace | hashed);
        }

        /// <summary>True for an id this class could have produced.</summary>
        public static bool IsSceneAuthored(EntityId entity)
        {
            return (entity.Value & SceneAuthoredNamespace) != 0UL &&
                   (entity.Value & ~(SceneAuthoredNamespace | LowMask)) == 0UL;
        }
    }
}
