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

    public sealed class SimColliderRegistry
    {
        readonly Dictionary<Collider, SimColliderBinding> _bindings;

        SimColliderRegistry(Dictionary<Collider, SimColliderBinding> bindings)
        {
            _bindings = bindings;
        }

        public bool IsSealed => true;
        public int Count => _bindings.Count;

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

            return new SimColliderRegistry(result);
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
