using System;
using Tarsiege.Simulation;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.SimulationUnity
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Collider))]
    [AddComponentMenu("Let Gravity Wait/Simulation/Stable Collider")]
    public sealed class SimColliderAuthoring : MonoBehaviour
    {
        [SerializeField] uint stableColliderId;
        [SerializeField] ulong entityId;
        [SerializeField] SimColliderClass colliderClass = SimColliderClass.StaticLevel;

        public void Configure(uint id, ulong owner, SimColliderClass kind)
        {
            stableColliderId = id;
            entityId = owner;
            colliderClass = kind;
        }

        public SimColliderBinding CreateBindingOrThrow()
        {
            if (stableColliderId == 0)
                throw new InvalidOperationException(
                    name + ": stableColliderId is missing (zero).");
            if (!Enum.IsDefined(typeof(SimColliderClass), colliderClass))
                throw new InvalidOperationException(name + ": collider class is invalid.");
            if (colliderClass == SimColliderClass.StaticLevel && entityId != 0)
                throw new InvalidOperationException(
                    name + ": static collider must use entity ID zero.");
            if (colliderClass != SimColliderClass.StaticLevel && entityId == 0)
                throw new InvalidOperationException(
                    name + ": dynamic collider requires nonzero entity ID.");

            return new SimColliderBinding(
                new StableColliderId(stableColliderId),
                entityId == 0 ? default : new EntityId(entityId),
                colliderClass);
        }
    }

    public readonly struct SimColliderBinding
    {
        public readonly StableColliderId ColliderId;
        public readonly EntityId EntityId;
        public readonly SimColliderClass ColliderClass;

        public SimColliderBinding(
            StableColliderId colliderId,
            EntityId entityId,
            SimColliderClass colliderClass)
        {
            if (colliderId.Value == 0)
                throw new ArgumentOutOfRangeException(nameof(colliderId));
            if (!Enum.IsDefined(typeof(SimColliderClass), colliderClass))
                throw new ArgumentOutOfRangeException(nameof(colliderClass));

            ColliderId = colliderId;
            EntityId = entityId;
            ColliderClass = colliderClass;
        }
    }
}
