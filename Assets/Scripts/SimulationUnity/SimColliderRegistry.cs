using System;
using System.Collections.Generic;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.SimulationUnity
{
    public sealed class SimColliderRegistryException : InvalidOperationException
    {
        public SimColliderRegistryException(string message) : base(message) { }
    }

    public sealed class SimWorldQueryException : InvalidOperationException
    {
        public SimWorldQueryException(string message) : base(message) { }

        public SimWorldQueryException(string message, Exception inner)
            : base(message, inner) { }
    }

    /// <summary>
    /// The capability handle for the registry's ONE mutation door (ADR-0007 R2). It can
    /// only be constructed inside this assembly and is only ever handed out by
    /// <see cref="SimColliderRegistry.AcquireRegistrationToken"/>, once, at session bind.
    /// The session composition passes it straight to the entity lifecycle backend and
    /// keeps no copy, so dynamic registration is reachable from the lifecycle journal and
    /// from nowhere else — gameplay code cannot mint a collider identity mid-tick.
    /// </summary>
    public sealed class SimColliderRegistrationToken
    {
        internal readonly SimColliderRegistry Owner;

        internal SimColliderRegistrationToken(SimColliderRegistry owner)
        {
            Owner = owner;
        }
    }

    /// <summary>
    /// Implemented by the entity lifecycle backend so the session composition can hand it
    /// the registration door at bind. The backend is the only holder: registration and
    /// unregistration happen on the authoritative spawn/despawn paths, which makes the
    /// registry's dynamic contents a pure function of the lifecycle journal and therefore
    /// coherent under rollback without a second bookkeeping mechanism.
    /// </summary>
    public interface IDynamicColliderRegistrar
    {
        void BindColliderRegistry(
            SimColliderRegistry registry, SimColliderRegistrationToken token);
    }

    public sealed class SimColliderRegistry
    {
        readonly Dictionary<Collider, SimColliderBinding> _bindings;
        readonly Dictionary<uint, string> _ids;

        /// <summary>
        /// The reverse index, maintained alongside <see cref="_bindings"/>. A linear scan
        /// would have been simpler and is the wrong shape for a hot path: splash resolves
        /// up to 32 ids per blast against a registry of hundreds, several times a second
        /// in a firefight.
        /// </summary>
        readonly Dictionary<uint, Collider> _collidersById;
        SimColliderRegistrationToken _token;
        bool _tokenIssued;

        SimColliderRegistry(
            Dictionary<Collider, SimColliderBinding> bindings,
            Dictionary<uint, string> ids)
        {
            _bindings = bindings;
            _ids = ids;
            _collidersById = new Dictionary<uint, Collider>(bindings.Count);
            foreach (KeyValuePair<Collider, SimColliderBinding> pair in bindings)
                _collidersById[pair.Value.ColliderId.Value] = pair.Key;
        }

        /// <summary>
        /// The STATIC half is sealed at bind and never moves. Dynamic bindings enter and
        /// leave only through <see cref="RegisterDynamic"/> /
        /// <see cref="UnregisterDynamic"/>, both of which require the registration token.
        /// </summary>
        public bool IsSealed => true;

        public int Count => _bindings.Count;

        /// <summary>
        /// Hands out the registration door exactly once, at bind. A second call is a
        /// composition defect — two holders would mean two sources of truth for dynamic
        /// identity, which is the thing this design exists to prevent.
        /// </summary>
        public SimColliderRegistrationToken AcquireRegistrationToken()
        {
            if (_tokenIssued)
                throw new SimColliderRegistryException(
                    "The dynamic-collider registration token has already been issued; " +
                    "exactly one holder (the entity lifecycle backend) is permitted.");
            _tokenIssued = true;
            _token = new SimColliderRegistrationToken(this);
            return _token;
        }

        /// <summary>
        /// Registers one live collider of a dynamic entity. Fails closed on every gap:
        /// no token, a foreign token, a static class, a missing entity id, a
        /// forge-authored id (bit 31 clear — that half belongs to the map revision), a
        /// duplicate id, an already-bound collider, or an object whose collider count
        /// makes the binding ambiguous.
        /// </summary>
        public void RegisterDynamic(
            SimColliderRegistrationToken token,
            Collider collider,
            in SimColliderBinding binding)
        {
            RequireToken(token);
            if (collider == null)
                throw new SimColliderRegistryException(
                    "Dynamic registration requires a live collider.");

            string description = Describe(collider);
            if (binding.ColliderClass == SimColliderClass.StaticLevel)
                throw new SimColliderRegistryException(
                    description + ": StaticLevel identity is forge-authored at bind and " +
                    "may not be registered at runtime.");
            if (binding.EntityId.Value == 0UL)
                throw new SimColliderRegistryException(
                    description + ": a dynamic collider requires a nonzero entity ID.");
            if (!SimColliderIdSpace.IsLifecycleDerived(binding.ColliderId.Value))
                throw new SimColliderRegistryException(
                    description + ": stable collider id " + binding.ColliderId.Value +
                    " is in the forge-authored half of the id space (bit 31 clear); " +
                    "lifecycle-derived ids must set bit 31.");
            if (_bindings.ContainsKey(collider))
                throw new SimColliderRegistryException(
                    description + ": already registered.");
            if (_ids.TryGetValue(binding.ColliderId.Value, out string previous))
                throw new SimColliderRegistryException(
                    "StableColliderId " + binding.ColliderId.Value +
                    " duplicated by " + previous + " and " + description + ".");

            _ids.Add(binding.ColliderId.Value, description);
            _bindings.Add(collider, binding);
            _collidersById[binding.ColliderId.Value] = collider;
        }

        /// <summary>
        /// Removes one dynamic binding. Unregistering something never registered, or a
        /// static binding, is a defect in the caller's bookkeeping and throws rather than
        /// quietly succeeding.
        /// </summary>
        public void UnregisterDynamic(
            SimColliderRegistrationToken token, Collider collider)
        {
            RequireToken(token);
            // ReferenceEquals, not `==`: Unity's overloaded operator reports a DESTROYED
            // object as null, and a destroyed collider is exactly what a lifecycle prune
            // arrives holding. Refusing it left the binding in this dictionary for the
            // life of the session — one leaked entry per avatar death, measured as
            // registryCount 651 where 650 was correct after a single offline respawn
            // (Artifacts/c5-m3-splash-live-5-offline). The object's instance id survives
            // destruction, so the lookup below still finds its entry. A genuinely null
            // reference is still refused: that is a caller with nothing to unregister.
            if (ReferenceEquals(collider, null))
                throw new SimColliderRegistryException(
                    "Dynamic unregistration requires a collider reference.");
            if (!_bindings.TryGetValue(collider, out SimColliderBinding binding))
                throw new SimColliderRegistryException(
                    Describe(collider) + ": not registered.");
            if (binding.ColliderClass == SimColliderClass.StaticLevel)
                throw new SimColliderRegistryException(
                    Describe(collider) + ": static map identity is permanent.");

            _bindings.Remove(collider);
            _ids.Remove(binding.ColliderId.Value);
            _collidersById.Remove(binding.ColliderId.Value);
        }

        void RequireToken(SimColliderRegistrationToken token)
        {
            if (token == null || !ReferenceEquals(token, _token) ||
                !ReferenceEquals(token.Owner, this))
                throw new SimColliderRegistryException(
                    "Dynamic collider registration requires this registry's " +
                    "registration token, which only the session composition issues.");
        }

        /// <summary>
        /// The sealed binding set, for COMPOSITION-TIME verification only (the row-6101
        /// drift cross-check at bind). Never enumerate this inside a tick: resolution on
        /// the query path goes through <see cref="ResolveOrThrow"/>, which is O(1) and
        /// fails closed on an unknown collider.
        /// </summary>
        public IEnumerable<SimColliderBinding> Bindings => _bindings.Values;

        /// <summary>
        /// The reverse of <see cref="ResolveOrThrow"/>: a stable id back to the collider
        /// that carries it. C5 milestone 3 needs it because the simulation side deals in
        /// ids while the splash ARITHMETIC still needs `bounds.center` and the `Health`
        /// component — the alternative was putting a Unity reference inside a Simulation
        /// struct, which the assembly boundary forbids for good reason.
        ///
        /// <para>Returns false rather than throwing: an id that no longer resolves is a
        /// collider destroyed since the query ran, which is ordinary in a blast that kills
        /// things, not a registry defect.</para>
        /// </summary>
        public bool TryResolveCollider(StableColliderId id, out Collider collider) =>
            _collidersById.TryGetValue(id.Value, out collider) && collider != null;

        public static SimColliderRegistry BuildFromLoadedObjects(uint layerMask)
        {
            Collider[] colliders = UnityEngine.Object.FindObjectsByType<Collider>(
                FindObjectsInactive.Include);
            return Build(colliders, layerMask);
        }

        public static SimColliderRegistry Build(
            IEnumerable<Collider> colliders,
            uint layerMask)
        {
            if (colliders == null) throw new ArgumentNullException(nameof(colliders));
            if (layerMask == 0) throw new ArgumentOutOfRangeException(nameof(layerMask));

            var result = new Dictionary<Collider, SimColliderBinding>();
            var ids = new Dictionary<uint, string>();
            var errors = new List<string>();

            foreach (Collider collider in colliders)
            {
                if (collider == null)
                {
                    errors.Add("Collider set contains null.");
                    continue;
                }

                if ((layerMask & (1u << collider.gameObject.layer)) == 0)
                    continue;

                string description = Describe(collider);
                SimColliderAuthoring[] authors =
                    collider.GetComponents<SimColliderAuthoring>();
                if (authors.Length != 1)
                {
                    errors.Add(
                        description + ": expected exactly one SimColliderAuthoring.");
                    continue;
                }

                if (collider.GetComponents<Collider>().Length != 1)
                {
                    errors.Add(description + ": expected exactly one Collider.");
                    continue;
                }

                SimColliderBinding binding;
                try
                {
                    binding = authors[0].CreateBindingOrThrow();
                }
                catch (InvalidOperationException exception)
                {
                    errors.Add(description + ": " + exception.Message);
                    continue;
                }

                if (ids.TryGetValue(binding.ColliderId.Value, out string previous))
                {
                    errors.Add(
                        "StableColliderId " + binding.ColliderId.Value +
                        " duplicated by " + previous + " and " + description + ".");
                    continue;
                }

                // ADR-0007 R3: bind-time static identity is forge-authored, so it lives
                // in the low half of the id space. An id with bit 31 set here would be a
                // lifecycle id smuggled into the hashed map revision.
                if (binding.ColliderClass == SimColliderClass.StaticLevel &&
                    !SimColliderIdSpace.IsForgeAuthored(binding.ColliderId.Value))
                {
                    errors.Add(
                        description + ": StaticLevel id " + binding.ColliderId.Value +
                        " sets bit 31, which is reserved for lifecycle-derived ids.");
                    continue;
                }

                ids.Add(binding.ColliderId.Value, description);
                result.Add(collider, binding);
            }

            if (errors.Count != 0)
            {
                errors.Sort(StringComparer.Ordinal);
                throw new SimColliderRegistryException(
                    "Stable collider registry build failed:\n- " +
                    string.Join("\n- ", errors));
            }

            return new SimColliderRegistry(result, ids);
        }

        /// <summary>
        /// NON-THROWING identity lookup, for callers that are ASKING rather than resolving
        /// a query result (C5 milestone 4: the session binding a <c>Health</c> to the
        /// identity its colliders already carry).
        ///
        /// <para>It is deliberately separate from <see cref="ResolveOrThrow"/> and does not
        /// touch the unknown-collider counter: a query that hits an unattributable collider
        /// is a fatal §C9 failure and must stay one, while "this object has no simulation
        /// identity" is an ordinary answer to an ordinary question.</para>
        /// </summary>
        public bool TryResolveBinding(Collider collider, out SimColliderBinding binding)
        {
            binding = default;
            return collider != null && _bindings.TryGetValue(collider, out binding);
        }

        public SimColliderBinding ResolveOrThrow(
            Collider collider,
            ISimDiagnostics diagnostics)
        {
            if (diagnostics == null)
                throw new ArgumentNullException(nameof(diagnostics));
            if (collider != null && _bindings.TryGetValue(collider, out var binding))
                return binding;

            diagnostics.Counter(SimQueryMetrics.UnknownColliderHit, 1);
            throw new SimWorldQueryException(
                "Simulation query hit unknown collider " +
                (collider == null
                    ? "<null or destroyed collider>"
                    : Describe(collider)) +
                ". No hit prefix is valid.");
        }

        static string Describe(Collider collider)
        {
            return collider.gameObject.scene.path + ":" + collider.name +
                   " (" + collider.GetType().Name + ")";
        }
    }
}
