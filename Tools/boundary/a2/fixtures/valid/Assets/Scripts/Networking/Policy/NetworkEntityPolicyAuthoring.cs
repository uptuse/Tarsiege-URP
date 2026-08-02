// The fixture's policy-authoring component. A2-003 resolves this file's GUID from its
// .meta and then reads the serialized values out of DemoAvatar.prefab, so the fixture
// exercises the same asset-reading path the real tree does.
//
// It declares no RPC and no NetworkVariable on purpose: it must not add a wire member
// that protocol-messages.tsv would then have to account for.
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    public sealed class NetworkEntityPolicyAuthoring
    {
        uint stableContentId;
        EntityAuthorityPolicy authority;
        EntitySimulationPolicy simulation;
        EntityReplicationPolicy replication;
        EntityPersistencePolicy persistence;
        EntityVisibilityPolicy visibility;
        EntityLifecyclePolicy lifecycle;
        EntityRelevancePolicy relevance;

        public uint StableContentId => stableContentId;
    }
}
