using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Process-wide, immutable launch configuration. Command-line parsing is performed
    /// once so bootstrap, session, and evidence code cannot observe different results.
    /// </summary>
    public static class LaunchConfigProvider
    {
        static bool _initialized;
        static LaunchConfig _current;
        static DiscoveryConfig _discovery;

        static IReadOnlyList<string> _arguments = Array.Empty<string>();
static IReadOnlyList<string> _diagnostics = Array.Empty<string>();

        public static LaunchConfig Current
        {
            get
            {
                EnsureInitialized();
                return _current;
            }
        }

        /// <summary>
        /// Server-discovery flags from the same one-time argv read, so the heartbeat and
        /// the session can never disagree about what this process was asked to be.
        /// Empty <see cref="DiscoveryConfig.RegistryUrl"/> — the default — means this
        /// process advertises nowhere.
        /// </summary>
        public static DiscoveryConfig Discovery
        {
            get
            {
                EnsureInitialized();
                return _discovery;
            }
        }

        

        /// <summary>Immutable process argv captured by the same one-time read as Current.</summary>
        public static IReadOnlyList<string> Arguments
        {
            get
            {
                EnsureInitialized();
                return _arguments;
            }
        }
public static IReadOnlyList<string> Diagnostics
        {
            get
            {
                EnsureInitialized();
                return _diagnostics;
            }
        }

[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            _initialized = false;
            _current = LaunchConfig.Default;
            _discovery = DiscoveryConfig.Default;
            _diagnostics = Array.Empty<string>();
            _arguments = Array.Empty<string>();
        }

static void EnsureInitialized()
        {
            if (_initialized) return;
            string[] captured = Environment.GetCommandLineArgs();
            _arguments = Array.AsReadOnly((string[])captured.Clone());
            _current = LaunchArgs.Parse(_arguments, out _diagnostics);
            _discovery = DiscoveryLaunchArgs.Parse(_arguments);
            _initialized = true;
        }
    }
}
