using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Stable simulation identity carried by every backend-spawned instance. The
    /// identity lives here, stamped fresh on every pooled rent, so pooled
    /// <see cref="GameObject"/> reuse never leaks a previous entity's identity — the
    /// §C6 "integrates pooling without changing network identity" requirement made
    /// concrete.
    ///
    /// <para>Lives in its own file because Unity binds one MonoScript per file by
    /// filename: a MonoBehaviour without one serializes into a scene or prefab as a
    /// field-less stub that loads in the editor and kills the player build.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class LifecycleEntityTag : MonoBehaviour, IEntityLifecycleInstance, IPredictedArtifact
    {
        [SimField(SimFieldClass.Presentation)]
        EntityId _entity;
        [SimField(SimFieldClass.Presentation)]
        PredictionId _prediction;
        [SimField(SimFieldClass.Presentation)]
        StableContentId _content;
        [SimField(SimFieldClass.Presentation)]
        bool _alive;

        public EntityId EntityId => _entity;
        public PredictionId PredictionId => _prediction;
        public StableContentId ContentId => _content;
        public bool IsAlive => _alive && this != null;

        internal void BindAuthoritative(EntityId entity, StableContentId content)
        {
            _entity = entity;
            _prediction = default;
            _content = content;
            _alive = true;
        }

        internal void BindPredicted(PredictionId prediction, StableContentId content)
        {
            _entity = default;
            _prediction = prediction;
            _content = content;
            _alive = true;
        }

        internal void PromoteToAuthoritative(EntityId entity) => _entity = entity;

        internal void MarkDead()
        {
            _alive = false;
            _entity = default;
            _prediction = default;
        }
    }
}
