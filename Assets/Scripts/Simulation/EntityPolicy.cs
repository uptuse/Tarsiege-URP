using System;

namespace Tarsiege.Simulation
{
    public enum EntityAuthorityPolicy : byte
    {
        Server = 1,
        OwnerRequestsServer = 2
    }

    public enum EntitySimulationPolicy : byte
    {
        ServerOnly = 1,
        OwnerPredicted = 2,
        DeterministicShared = 3
    }

    public enum EntityReplicationPolicy : byte
    {
        StateSnapshots = 1,
        SpawnOnceSparseCorrections = 2,
        ReliableEventsOnly = 3
    }

    public enum EntityPersistencePolicy : byte
    {
        MatchScoped = 1,
        RoundScoped = 2,
        PersistentProfileReference = 3
    }

    public enum EntityVisibilityPolicy : byte
    {
        Public = 1,
        TeamOnly = 2,
        OwnerOnly = 3,
        ServerOnly = 4
    }

    public enum EntityLifecyclePolicy : byte
    {
        ServerSpawned = 1,
        OwnerPredictedMergeable = 2,
        SceneBound = 3
    }

    public enum EntityRelevancePolicy : byte
    {
        Always = 1,
        DistanceTiered = 2,
        TeamObjective = 3,
        OwnerOnly = 4
    }

    public readonly struct EntityPolicy
    {
        public readonly StableContentId ContentId;
        public readonly EntityAuthorityPolicy Authority;
        public readonly EntitySimulationPolicy Simulation;
        public readonly EntityReplicationPolicy Replication;
        public readonly EntityPersistencePolicy Persistence;
        public readonly EntityVisibilityPolicy Visibility;
        public readonly EntityLifecyclePolicy Lifecycle;
        public readonly EntityRelevancePolicy Relevance;

        public EntityPolicy(
            StableContentId contentId,
            EntityAuthorityPolicy authority,
            EntitySimulationPolicy simulation,
            EntityReplicationPolicy replication,
            EntityPersistencePolicy persistence,
            EntityVisibilityPolicy visibility,
            EntityLifecyclePolicy lifecycle,
            EntityRelevancePolicy relevance)
        {
            ValidateEnum(authority, nameof(authority));
            ValidateEnum(simulation, nameof(simulation));
            ValidateEnum(replication, nameof(replication));
            ValidateEnum(persistence, nameof(persistence));
            ValidateEnum(visibility, nameof(visibility));
            ValidateEnum(lifecycle, nameof(lifecycle));
            ValidateEnum(relevance, nameof(relevance));

            ContentId = contentId;
            Authority = authority;
            Simulation = simulation;
            Replication = replication;
            Persistence = persistence;
            Visibility = visibility;
            Lifecycle = lifecycle;
            Relevance = relevance;
        }

        static void ValidateEnum<T>(T value, string name) where T : struct
        {
            if (!Enum.IsDefined(typeof(T), value))
                throw new ArgumentOutOfRangeException(name);
        }
    }
}
