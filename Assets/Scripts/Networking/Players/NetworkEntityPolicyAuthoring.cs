using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Networking
{
    [DisallowMultipleComponent]
    public sealed class NetworkEntityPolicyAuthoring : MonoBehaviour
    {
        [SerializeField, Min(1), SimField(SimFieldClass.SimConfig)] uint stableContentId;
        [SerializeField, SimField(SimFieldClass.SimConfig)] EntityAuthorityPolicy authority = EntityAuthorityPolicy.Server;
        [SerializeField, SimField(SimFieldClass.SimConfig)] EntitySimulationPolicy simulation = EntitySimulationPolicy.OwnerPredicted;
        [SerializeField, SimField(SimFieldClass.SimConfig)] EntityReplicationPolicy replication = EntityReplicationPolicy.StateSnapshots;
        [SerializeField, SimField(SimFieldClass.SimConfig)] EntityPersistencePolicy persistence = EntityPersistencePolicy.MatchScoped;
        [SerializeField, SimField(SimFieldClass.SimConfig)] EntityVisibilityPolicy visibility = EntityVisibilityPolicy.Public;
        [SerializeField, SimField(SimFieldClass.SimConfig)] EntityLifecyclePolicy lifecycle = EntityLifecyclePolicy.ServerSpawned;
        [SerializeField, SimField(SimFieldClass.SimConfig)] EntityRelevancePolicy relevance = EntityRelevancePolicy.DistanceTiered;

        public uint StableContentId => stableContentId;

        public EntityPolicy BuildPolicy()
        {
            if (stableContentId == 0)
                throw new System.InvalidOperationException(
                    $"{name} has no stable simulation content ID.");

            return new EntityPolicy(
                new StableContentId(stableContentId),
                authority,
                simulation,
                replication,
                persistence,
                visibility,
                lifecycle,
                relevance);
        }

#if UNITY_EDITOR
        void OnValidate()
        {
            if (stableContentId == 0)
                Debug.LogError(
                    $"[EntityPolicy] {name} is network-relevant but has stableContentId=0.",
                    this);
        }
#endif
    }
}
