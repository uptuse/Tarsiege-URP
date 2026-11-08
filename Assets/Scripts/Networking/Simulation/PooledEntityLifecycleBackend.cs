using System;
using System.Collections.Generic;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using Unity.Netcode;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Networking
{
    // LifecycleEntityTag moved to LifecycleEntityTag.cs — a MonoBehaviour needs a file
    // of its own name or it gets no MonoScript and cannot survive serialization.

    /// <summary>
    /// C4 checkpoint item 5: the production <see cref="IEntityLifecycleBackend"/> over
    /// the shared <see cref="ObjectPool"/> and Unity Netcode. Authoritative spawns go
    /// through the pool and — exactly when a server NGO session is listening and the
    /// prefab carries a <see cref="NetworkObject"/> — through NGO spawn/despawn.
    /// Predicted spawns are always local-only artifacts (§C5 layer 2a); a predicting
    /// client never calls NGO. Authority is validated per §C11: the server never
    /// predicts, an owning client never spawns or despawns authoritatively, and an
    /// observer gets nothing.
    ///
    /// <para>Every seam fails closed by name: unknown content, capacity, a foreign
    /// artifact, an NGO refusal, or a partial session reset are stable §C13 codes,
    /// never a plausible success.</para>
    /// </summary>
    public sealed class PooledEntityLifecycleBackend
        : IEntityLifecycleBackend, IEntityInstanceResolver, IDynamicColliderRegistrar,
          IAuthoritativeSpawnPlacement
    {
        struct Slot
        {
            [SimField(SimFieldClass.Presentation)] public bool Used;
            [SimField(SimFieldClass.Presentation)] public LifecycleEntityTag Tag;
            [SimField(SimFieldClass.Presentation)] public bool NgoSpawned;
            [SimField(SimFieldClass.Presentation)] public bool Predicted;
            [SimField(SimFieldClass.Presentation)] public Collider[] Colliders;
        }

        [SimField(SimFieldClass.SimConfig)]
        readonly Dictionary<uint, GameObject> _prefabsByContent;
        [SimField(SimFieldClass.Presentation)]
        readonly Slot[] _slots;
        [SimField(SimFieldClass.Presentation)]
        SimTick _baseline;
        [SimField(SimFieldClass.SimConfig)]
        SimColliderRegistry _colliderRegistry;
        [SimField(SimFieldClass.SimConfig)]
        SimColliderRegistrationToken _colliderToken;
        [SimField(SimFieldClass.Presentation)]
        IAuthoritativeLifecycleOrdering _lifecycleOrdering;
        // TickScratch, not SimState: a placement is consumed by the very next spawn and
        // is cleared whether that spawn happened or not, so it never survives the call
        // that set it. Nothing captures it, and a restore that carried one would be
        // restoring a shot that had not been fired yet.
        [SimField(SimFieldClass.TickScratch)]
        bool _hasPendingPlacement;
        [SimField(SimFieldClass.TickScratch)]
        Vector3 _pendingPlacementPosition;
        [SimField(SimFieldClass.TickScratch)]
        Quaternion _pendingPlacementRotation;

        public PooledEntityLifecycleBackend(
            IReadOnlyDictionary<uint, GameObject> prefabsByContent,
            int maxTrackedInstances)
        {
            if (prefabsByContent == null)
                throw new ArgumentNullException(nameof(prefabsByContent));
            if (maxTrackedInstances < 1)
                throw new ArgumentOutOfRangeException(nameof(maxTrackedInstances));

            _prefabsByContent = new Dictionary<uint, GameObject>(prefabsByContent.Count);
            foreach (KeyValuePair<uint, GameObject> pair in prefabsByContent)
            {
                if (pair.Key == 0U)
                    throw new ArgumentException(
                        "Stable content ID zero is reserved.", nameof(prefabsByContent));
                if (pair.Value == null)
                    throw new ArgumentException(
                        $"Content {pair.Key} maps to a null prefab.", nameof(prefabsByContent));
                _prefabsByContent.Add(pair.Key, pair.Value);
            }

            _slots = new Slot[maxTrackedInstances];
        }

        /// <summary>
        /// Builds the catalog from the NGO prefab list: every registered network prefab
        /// carrying a <see cref="NetworkEntityPolicyAuthoring"/> contributes its stable
        /// content ID. <paramref name="additionalContent"/> merges non-network-prefab
        /// content (pack deployables via <see cref="PackDeployableCatalog"/>); any
        /// duplicate ID is a configuration defect and throws.
        /// </summary>
        public static PooledEntityLifecycleBackend FromNetworkPrefabs(
            NetworkManager manager,
            int maxTrackedInstances = CommittedEventProtocol.MaxLifecycleJournalEntries,
            IReadOnlyDictionary<uint, GameObject> additionalContent = null)
        {
            if (manager == null) throw new ArgumentNullException(nameof(manager));

            var catalog = new Dictionary<uint, GameObject>();
            IReadOnlyList<NetworkPrefab> prefabs = manager.NetworkConfig.Prefabs.Prefabs;
            for (int i = 0; i < prefabs.Count; i++)
            {
                GameObject prefab = prefabs[i]?.Prefab;
                if (prefab == null) continue;
                var authoring = prefab.GetComponent<NetworkEntityPolicyAuthoring>();
                if (authoring == null) continue;
                if (catalog.ContainsKey(authoring.StableContentId))
                    throw new InvalidOperationException(
                        $"Duplicate stable content ID {authoring.StableContentId} in the network prefab list.");
                catalog.Add(authoring.StableContentId, prefab);
            }

            if (additionalContent != null)
            {
                foreach (KeyValuePair<uint, GameObject> pair in additionalContent)
                {
                    if (catalog.ContainsKey(pair.Key))
                        throw new InvalidOperationException(
                            $"Additional content ID {pair.Key} collides with a network prefab.");
                    catalog.Add(pair.Key, pair.Value);
                }
            }

            return new PooledEntityLifecycleBackend(catalog, maxTrackedInstances);
        }


        /// <summary>
        /// Binds D-8's single ordering guard before the first lifecycle operation.
        /// </summary>
        public void BindLifecycleOrdering(
            IAuthoritativeLifecycleOrdering lifecycleOrdering)
        {
            if (lifecycleOrdering == null)
                throw new ArgumentNullException(nameof(lifecycleOrdering));
            if (_lifecycleOrdering != null &&
                !ReferenceEquals(_lifecycleOrdering, lifecycleOrdering))
                throw new InvalidOperationException(
                    "The lifecycle backend already has a different D-8 ordering guard.");
            if (TrackedCount != 0)
                throw new InvalidOperationException(
                    "D-8 ordering must bind before the first lifecycle instance.");
            _lifecycleOrdering = lifecycleOrdering;
        }

        /// <summary>
        /// How many instances this backend can track AT ONCE — the length of its own slot
        /// array, and therefore an exact, code-enforced ceiling on the concurrently-live
        /// pooled population. Exposed because the D-8 ordering table has to be sized to
        /// cover it: every authoritative spawn takes an ordering slot and holds it until
        /// despawn, so a table smaller than this one refuses legitimate spawns, and a table
        /// sized by an estimate is a table sized by whoever last did the arithmetic. Reading
        /// it here makes the ordering capacity follow a pool resize on its own.
        /// </summary>
        public int TrackedCapacity => _slots.Length;

        public int TrackedCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _slots.Length; i++)
                    if (_slots[i].Used) count++;
                return count;
            }
        }

        public PredictedArtifactBackendCapabilities PredictedCapabilities =>
            PredictedArtifactBackendCapabilities.Required;

        public EntityLifecycleBackendCapabilities LifecycleCapabilities =>
            EntityLifecycleBackendCapabilities.Required;

        public bool IsAuthorized(
            SimulationAuthority authority,
            in EntityLifecycleRequest request,
            out string rejectionCode)
        {
            bool predictedRequest = request.Prediction.HasValue;
            switch (authority)
            {
                case SimulationAuthority.Server:
                    // §C11: authority never predicts — a server-side predicted spawn,
                    // merge, or cancel is a role violation, not a supported path.
                    if (predictedRequest)
                        return Fail("lifecycle.server_never_predicts", out rejectionCode);
                    rejectionCode = string.Empty;
                    return true;

                case SimulationAuthority.PredictingOwner:
                    if (!predictedRequest)
                        return Fail("lifecycle.owner_not_authoritative", out rejectionCode);
                    rejectionCode = string.Empty;
                    return true;

                default:
                    return Fail("lifecycle.role_forbidden", out rejectionCode);
            }
        }

        // ------------------------------------------------------- IAuthoritativeSpawnPlacement

        /// <inheritdoc />
        public void SetNextSpawnPlacement(Vector3 position, Quaternion rotation)
        {
            _hasPendingPlacement = true;
            _pendingPlacementPosition = position;
            _pendingPlacementRotation = rotation;
        }

        /// <inheritdoc />
        public void ClearNextSpawnPlacement()
        {
            _hasPendingPlacement = false;
            _pendingPlacementPosition = Vector3.zero;
            _pendingPlacementRotation = Quaternion.identity;
        }

        public bool TrySpawnAuthoritative(
            in EntityLifecycleRequest request,
            out IEntityLifecycleInstance instance,
            out string rejectionCode)
        {
            instance = null;
            if (!TryRent(request.Content, false, out int slot, out LifecycleEntityTag tag,
                    out rejectionCode))
                return false;


            if (_lifecycleOrdering != null &&
                !_lifecycleOrdering.TryBegin(
                    request.Entity, out SimDiagnosticCode orderingCode))
            {
                ReleaseSlot(slot);
                return Fail(
                    $"despawn_ordering_violation:{orderingCode}",
                    out rejectionCode);
            }

            tag.BindAuthoritative(request.Entity, request.Content);

            if (!TryRegisterColliders(slot, request.Entity, out rejectionCode))
            {
                ReleaseSlot(slot);
                return false;
            }

            // The NGO leg runs exactly when a server session is live and the prefab is a
            // network object. An offline host (no listening NetworkManager) is the
            // explicit local-only composition, not a silent downgrade.
            NetworkManager manager = NetworkManager.Singleton;
            if (manager != null && manager.IsListening && manager.IsServer)
            {
                var networkObject = tag.GetComponent<NetworkObject>();
                if (networkObject != null && !networkObject.IsSpawned)
                {
                    try
                    {
                        networkObject.Spawn();
                        _slots[slot].NgoSpawned = true;
                    }
                    catch (Exception)
                    {
                        ReleaseSlot(slot);
                        return Fail("lifecycle.ngo_spawn_failed", out rejectionCode);
                    }
                }
            }

            instance = tag;
            rejectionCode = string.Empty;
            return true;
        }

        public bool TrySpawnPredicted(
            in EntityLifecycleRequest request,
            out IPredictedArtifact artifact,
            out string rejectionCode)
        {
            artifact = null;
            if (!request.Prediction.HasValue)
                return Fail("lifecycle.prediction_required", out rejectionCode);
            if (!TryRent(request.Content, true, out _, out LifecycleEntityTag tag,
                    out rejectionCode))
                return false;

            tag.BindPredicted(request.Prediction.Value, request.Content);
            artifact = tag;
            rejectionCode = string.Empty;
            return true;
        }

        public bool TryMerge(
            IPredictedArtifact artifact,
            EntityId authoritativeEntity,
            out IEntityLifecycleInstance merged,
            out string rejectionCode)
        {
            merged = null;
            int slot = FindSlot(artifact as LifecycleEntityTag, true);
            if (slot < 0)
                return Fail("lifecycle.foreign_artifact", out rejectionCode);

            LifecycleEntityTag tag = _slots[slot].Tag;
            if (!tag.IsAlive)
                return Fail("lifecycle.artifact_dead", out rejectionCode);


            if (_lifecycleOrdering != null &&
                !_lifecycleOrdering.TryBegin(
                    authoritativeEntity, out SimDiagnosticCode orderingCode))
                return Fail(
                    $"despawn_ordering_violation:{orderingCode}",
                    out rejectionCode);

            tag.PromoteToAuthoritative(authoritativeEntity);
            _slots[slot].Predicted = false;

            // A predicted artifact is layer-2a local-only and carries no authoritative
            // collider identity; it gains one exactly when it becomes authoritative.
            if (!TryRegisterColliders(slot, authoritativeEntity, out rejectionCode))
            {
                ReleaseSlot(slot);
                return false;
            }

            merged = tag;
            rejectionCode = string.Empty;
            return true;
        }

        public bool TryCancel(IPredictedArtifact artifact, out string rejectionCode)
        {
            int slot = FindSlot(artifact as LifecycleEntityTag, true);
            if (slot < 0)
                return Fail("lifecycle.foreign_artifact", out rejectionCode);

            ReleaseSlot(slot);
            rejectionCode = string.Empty;
            return true;
        }

        public bool TryDespawn(IEntityLifecycleInstance instance, out string rejectionCode)
        {
            int slot = FindSlot(instance as LifecycleEntityTag, false);
            if (slot < 0)
                return Fail("lifecycle.foreign_instance", out rejectionCode);


            if (_lifecycleOrdering != null)
            {
                EntityId entity = _slots[slot].Tag.EntityId;
                SimDiagnosticCode orderingCode;
                if (!_lifecycleOrdering.TryEmitFinalState(entity, out orderingCode) ||
                    !_lifecycleOrdering.TryEmitCommittedEffects(entity, out orderingCode) ||
                    !_lifecycleOrdering.TryEmitDespawn(entity, out orderingCode))
                    return Fail(
                        $"despawn_ordering_violation:{orderingCode}",
                        out rejectionCode);
            }

            if (!TryReleaseNetworked(slot))
                return Fail("lifecycle.ngo_despawn_failed", out rejectionCode);

            ReleaseSlot(slot);
            rejectionCode = string.Empty;
            return true;
        }

        public bool TryResetSession(SimTick baseline, out string rejectionCode)
        {
            bool complete = true;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Used) continue;
                if (!TryReleaseNetworked(i))
                {
                    complete = false;
                    continue;
                }
                ReleaseSlot(i);
            }

            if (!complete)
                return Fail("lifecycle.reset_incomplete", out rejectionCode);

            _baseline = baseline;
            rejectionCode = string.Empty;
            return true;
        }

        public bool TryResolve(EntityId entity, out IEntityLifecycleInstance instance)
        {
            instance = null;
            if (entity.Value == 0UL) return false;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Used || _slots[i].Predicted) continue;
                LifecycleEntityTag tag = _slots[i].Tag;
                if (tag == null || !tag.IsAlive || !tag.EntityId.Equals(entity)) continue;
                instance = tag;
                return true;
            }
            return false;
        }

        // --------------------------------------------- dynamic collider registration

        /// <summary>
        /// Takes the registry's one registration door from the session composition
        /// (ADR-0007 R2). After this, every authoritative spawn registers the instance's
        /// colliders and every release unregisters them, so the registry's dynamic
        /// contents are a pure function of this backend's spawn/despawn journal — no
        /// second bookkeeping mechanism, and nothing for a rollback to desynchronise.
        ///
        /// <para>A backend composed WITHOUT a registry (focused tests) registers nothing
        /// and behaves exactly as it did before dynamic identity existed; the shipping
        /// composition always binds one.</para>
        /// </summary>
        public void BindColliderRegistry(
            SimColliderRegistry registry, SimColliderRegistrationToken token)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            if (token == null) throw new ArgumentNullException(nameof(token));
            if (_colliderRegistry != null)
                throw new InvalidOperationException(
                    "The collider registration door is already bound; one backend " +
                    "serves one session.");
            _colliderRegistry = registry;
            _colliderToken = token;
        }

        /// <summary>
        /// Registers every collider of a live authoritative instance under
        /// <see cref="SimColliderClass.ServerOnlyDynamic"/>. Ids are derived from
        /// (entity, collider ordinal), so a re-rent for the same entity re-derives the
        /// same ids. A registration failure is NOT absorbed: the caller releases the slot
        /// and the spawn fails by name, because a live collider a query cannot attribute
        /// is a latched fatal later.
        /// </summary>
        bool TryRegisterColliders(int slot, EntityId entity, out string rejectionCode)
        {
            rejectionCode = string.Empty;
            if (_colliderRegistry == null) return true;

            LifecycleEntityTag tag = _slots[slot].Tag;
            if (tag == null) return Fail("lifecycle.instance_missing", out rejectionCode);

            Collider[] colliders = tag.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                try
                {
                    _colliderRegistry.RegisterDynamic(
                        _colliderToken,
                        colliders[i],
                        new SimColliderBinding(
                            new StableColliderId(
                                SimColliderIdSpace.DeriveDynamic(entity, i)),
                            entity,
                            SimColliderClass.ServerOnlyDynamic));
                }
                catch (InvalidOperationException)
                {
                    UnregisterColliders(slot, colliders, i);
                    return Fail("lifecycle.collider_registration_failed", out rejectionCode);
                }
            }

            _slots[slot].Colliders = colliders;
            return true;
        }

        void UnregisterColliders(int slot, Collider[] colliders, int count)
        {
            _slots[slot].Colliders = null;
            if (_colliderRegistry == null || colliders == null) return;
            for (int i = 0; i < count && i < colliders.Length; i++)
            {
                // A destroyed collider can never be returned by a PhysX query, so its
                // stale entry is unreachable rather than dangerous; the registry dies
                // with the session. Named residual, not a silent skip.
                if (colliders[i] == null) continue;
                _colliderRegistry.UnregisterDynamic(_colliderToken, colliders[i]);
            }
        }

        // ----------------------------------------------------------------- internals

        bool TryRent(
            StableContentId content,
            bool predicted,
            out int slot,
            out LifecycleEntityTag tag,
            out string rejectionCode)
        {
            slot = -1;
            tag = null;
            if (!_prefabsByContent.TryGetValue(content.Value, out GameObject prefab))
                return Fail("lifecycle.unknown_content", out rejectionCode);

            for (int i = 0; i < _slots.Length; i++)
            {
                // A scene teardown may have destroyed a pooled instance under a live
                // slot; reclaim it rather than leaking the slot forever.
                if (_slots[i].Used && _slots[i].Tag == null) _slots[i] = default;
                if (!_slots[i].Used && slot < 0) slot = i;
            }
            if (slot < 0)
                return Fail("lifecycle.backend_capacity", out rejectionCode);

            // The instance is rented WHERE IT BELONGS, not at the origin, whenever the
            // caller declared a placement — see IAuthoritativeSpawnPlacement. This is the
            // last moment before TrySpawnAuthoritative's NGO leg, and NetworkObject.Spawn
            // serialises the transform it finds at that call: a disc rented at the origin
            // is a disc every remote client watches fly in from the map origin. A
            // PREDICTED rent never consumes a placement — a predicted artifact is
            // local-only and never reaches NGO — so the flag survives for the
            // authoritative spawn that merges it.
            Vector3 position = Vector3.zero;
            Quaternion rotation = Quaternion.identity;
            if (!predicted && _hasPendingPlacement)
            {
                position = _pendingPlacementPosition;
                rotation = _pendingPlacementRotation;
                ClearNextSpawnPlacement();
            }

            GameObject rented = ObjectPool.Rent(prefab, position, rotation);
            if (rented == null)
                return Fail("lifecycle.rent_failed", out rejectionCode);

            tag = rented.GetComponent<LifecycleEntityTag>();
            if (tag == null) tag = rented.AddComponent<LifecycleEntityTag>();

            _slots[slot].Used = true;
            _slots[slot].Tag = tag;
            _slots[slot].NgoSpawned = false;
            _slots[slot].Predicted = predicted;
            rejectionCode = string.Empty;
            return true;
        }

        bool TryReleaseNetworked(int slot)
        {
            if (!_slots[slot].NgoSpawned) return true;
            LifecycleEntityTag tag = _slots[slot].Tag;
            if (tag == null) return true;
            var networkObject = tag.GetComponent<NetworkObject>();
            if (networkObject == null || !networkObject.IsSpawned) return true;
            try
            {
                networkObject.Despawn(false);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        void ReleaseSlot(int slot)
        {
            Collider[] colliders = _slots[slot].Colliders;
            if (colliders != null)
                UnregisterColliders(slot, colliders, colliders.Length);

            LifecycleEntityTag tag = _slots[slot].Tag;
            _slots[slot] = default;
            if (tag == null) return;
            tag.MarkDead();
            ObjectPool.Return(tag.gameObject);
        }

        int FindSlot(LifecycleEntityTag tag, bool predicted)
        {
            if (tag == null) return -1;
            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i].Used && _slots[i].Predicted == predicted &&
                    ReferenceEquals(_slots[i].Tag, tag))
                    return i;
            return -1;
        }

        static bool Fail(string value, out string code)
        {
            code = value;
            return false;
        }
    }
}
