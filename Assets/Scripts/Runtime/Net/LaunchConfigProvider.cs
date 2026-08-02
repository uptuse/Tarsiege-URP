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
            _diagnostics = Array.Empty<string>();
            _arguments = Array.Empty<string>();
        }

static void EnsureInitialized()
        {
            if (_initialized) return;
            string[] captured = Environment.GetCommandLineArgs();
            _arguments = Array.AsReadOnly((string[])captured.Clone());
            _current = LaunchArgs.Parse(_arguments, out _diagnostics);
            _initialized = true;
        }
    }
}
