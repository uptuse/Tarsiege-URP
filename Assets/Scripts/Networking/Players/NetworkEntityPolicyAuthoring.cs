using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Networking
{
    [DisallowMultipleComponent]
    public sealed class NetworkEntityPolicyAuthoring : MonoBehaviour
    {
        [SerializeField, Min(1)] uint stableContentId;
        [SerializeField] EntityAuthorityPolicy authority = EntityAuthorityPolicy.Server;
        [SerializeField] EntitySimulationPolicy simulation = EntitySimulationPolicy.OwnerPredicted;
        [SerializeField] EntityReplicationPolicy replication = EntityReplicationPolicy.StateSnapshots;
        [SerializeField] EntityPersistencePolicy persistence = EntityPersistencePolicy.MatchScoped;
        [SerializeField] EntityVisibilityPolicy visibility = EntityVisibilityPolicy.Public;
        [SerializeField] EntityLifecyclePolicy lifecycle = EntityLifecyclePolicy.ServerSpawned;
        [SerializeField] EntityRelevancePolicy relevance = EntityRelevancePolicy.DistanceTiered;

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
