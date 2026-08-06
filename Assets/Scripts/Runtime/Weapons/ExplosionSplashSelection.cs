using System.Collections.Generic;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege
{
    /// <summary>
    /// C5 milestone 3. The deterministic half of <see cref="Explosion"/>: acquire splash
    /// targets through the bound <see cref="ISimWorldQuery"/>, dedupe and order them
    /// canonically with <see cref="SplashTargetSet"/>, and hand the caller a walk in that
    /// order.
    ///
    /// <para>WHY IT IS A SEPARATE FILE. <c>Explosion.Apply</c> keeps its signature — it
    /// has seven callers, two of them Phase F, and finding F2 says the signature cannot
    /// take a <c>SimContext</c>. So the ORDER changes underneath it and the arithmetic
    /// does not move at all: falloff, LOS, impulse and every damage number stay exactly
    /// where they were, which is what makes the diff reviewable as a determinism change
    /// rather than a combat rebalance.</para>
    ///
    /// <para>CALLER-OWNED STORAGE (F3). <c>Explosion.Apply</c> is re-entrant through
    /// <c>Health.Died → VehicleRoot.OnDied →</c> a second explosion. A static scratch
    /// buffer would be corrupted mid-blast by the blast it triggered, so every call
    /// constructs its own selection and re-entry gets its own.</para>
    /// </summary>
    public sealed class ExplosionSplashSelection
    {
        readonly SplashTargetSet _set;
        readonly SimQueryHit[] _hits;

        /// <summary>
        /// ColliderId → the Unity collider it resolves to, for this blast only. The
        /// simulation side deals in ids; the arithmetic still needs `bounds.center` and
        /// the `Health` component, so the caller keeps the bridge rather than putting a
        /// Unity reference inside a Simulation struct.
        /// </summary>
        readonly Dictionary<ulong, Collider> _collidersById;

        public ExplosionSplashSelection(int capacity = SplashTargetSet.DefaultCapacity)
        {
            _set = new SplashTargetSet(capacity);
            _hits = new SimQueryHit[capacity];
            _collidersById = new Dictionary<ulong, Collider>(capacity);
        }

        public int Count => _set.Count;
        public int OverflowCount => _set.OverflowCount;

        /// <summary>
        /// Fills the set from the bound world query. Returns false when there is no bound
        /// session — the caller then keeps the legacy path, which is correct for the
        /// offline compositions that have no world to query deterministically.
        /// </summary>
        public bool TryAcquire(Vector3 center, float radius, uint layerMask)
        {
            _set.Clear();
            _collidersById.Clear();

            SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
            ISimWorldQuery world = host != null ? host.WorldOrNull : null;
            if (world == null) return false;

            var query = new SimOverlapSphereQuery(
                SimVectors.ToSim(center), radius, layerMask, (ushort)_hits.Length);

            SimQueryResult result = world.OverlapSphere(query, _hits);

            for (int i = 0; i < result.Count; i++)
            {
                SimQueryHit hit = _hits[i];
                Collider collider = ResolveCollider(hit);
                if (collider == null) continue;

                Health health = collider.GetComponentInParent<Health>();
                if (health == null) continue;

                // The entity a blast damages is the HEALTH's entity, not the collider's:
                // a player is several colliders and must be one target. Falling back to
                // the collider id keeps world geometry with no entity distinguishable.
                ulong entity = hit.EntityId.Value != 0UL
                    ? hit.EntityId.Value
                    : hit.ColliderId.Value;

                // Friendly fire is decided from CAPTURED state, never from the live
                // component: a rollback that restored a different team must re-decide it,
                // and a Unity field read at damage time would not.
                byte team = health.CaptureSimulationState().Team;

                _collidersById[hit.ColliderId.Value] = collider;
                _set.Insert(new SplashTarget(
                    new EntityId(entity), hit.ColliderId.Value, hit.QuantizedDistance, team));
            }

            return true;
        }

        static Collider ResolveCollider(in SimQueryHit hit)
        {
            SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
            SimColliderRegistry registry = host != null ? host.Registry : null;
            return registry != null && registry.TryResolveCollider(hit.ColliderId, out Collider c)
                ? c
                : null;
        }

        /// <summary>
        /// Walks the retained targets in canonical §C6 order — quantized distance, then
        /// stable collider id. This is the ONLY way out of the set, so emitting out of
        /// order requires writing different code rather than forgetting a convention.
        /// </summary>
        public IEnumerable<(SplashTarget target, Collider collider, ushort expectedOrdinal)> Walk()
        {
            SplashTargetSet.Enumerator enumerator = _set.GetEnumerator();
            while (enumerator.MoveNext())
            {
                SplashTarget target = enumerator.Current;
                if (!_collidersById.TryGetValue(target.ColliderId, out Collider collider)) continue;
                yield return (target, collider, enumerator.ExpectedOrdinal);
            }
        }
    }
}
