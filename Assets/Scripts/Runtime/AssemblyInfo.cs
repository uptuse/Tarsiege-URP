using System.Runtime.CompilerServices;

// Test assemblies may use internal hooks (SettingsStore/ProfileStore/GhostRecorder
// OverridePath + cache resets) for deterministic persistence tests.
[assembly: InternalsVisibleTo("Tarsiege.Tests.EditMode")]
[assembly: InternalsVisibleTo("Tarsiege.Tests.PlayMode")]
