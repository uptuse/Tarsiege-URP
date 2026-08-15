using System;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Networking
{
    /// <summary>
    /// One immutable canonical-content manifest for the lifetime of a composed simulation.
    /// Approval activation and composition consume this same instance, closing the
    /// time-of-check/time-of-bind gap between two otherwise independent manifest builds.
    /// </summary>
    public static class SessionContentSnapshot
    {
        

        internal static SimulationContentManifest Current => _manifest;
static SimulationContentManifest _manifest;

        /// <summary>
        /// Returns the process-local frozen manifest, building it exactly once on first use.
        /// Production has one factory and no fallback: canonical construction failure
        /// propagates to the caller and leaves the snapshot unfrozen.
        /// </summary>
        public static SimulationContentManifest GetOrFreeze() =>
            GetOrFreeze(CanonicalManifestSource.Build);

internal static bool Release(SimulationContentManifest expected)
        {
            if (expected == null)
                throw new ArgumentNullException(nameof(expected));
            if (_manifest == null)
                return false;
            if (!ReferenceEquals(_manifest, expected))
                throw new InvalidOperationException(
                    "A stale logical-session owner cannot release the current content snapshot.");

            _manifest = null;
            return true;
        }


        /// <summary>Deterministic factory seam for focused tests.</summary>
        internal static SimulationContentManifest GetOrFreeze(
            Func<SimulationContentManifest> factory)
        {
            if (_manifest != null)
                return _manifest;
            if (factory == null)
                throw new ArgumentNullException(nameof(factory));

            SimulationContentManifest built = factory();
            if (built == null)
                throw new InvalidOperationException(
                    "Canonical content manifest construction returned null.");

            _manifest = built;
            return _manifest;
        }

        /// <summary>
        /// Explicit lifecycle/test seam. Shipping composition calls this only after its
        /// bound host has been synchronously destroyed.
        /// </summary>
internal static void Reset() => _manifest = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetForSubsystemRegistration() => Reset();
    }
}
