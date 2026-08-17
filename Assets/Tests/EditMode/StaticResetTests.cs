using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Tarsiege;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Finds mutable static state that would survive a play session.
    ///
    /// Separate from the test that uses it so the same rules can be pointed at a
    /// deliberately-broken type — BOT_PLAN.md T1.7 gates this work on "a deliberately
    /// planted stale static fails the audit", and an audit nobody has watched fail is an
    /// assertion about itself rather than about the code.
    /// </summary>
    public static class StaticStateAudit
    {
        public readonly struct Finding
        {
            public readonly Type Owner;
            public readonly string Member;
            public readonly string Kind;

            public Finding(Type owner, string member, string kind)
            {
                Owner = owner;
                Member = member;
                Kind = kind;
            }

            public string Key => TypeName(Owner) + "." + Member;
            public override string ToString() => $"{Key}  ({Kind})";
        }

        /// <summary>Generic arity suffixes make allowlist keys unreadable and unstable.</summary>
        public static string TypeName(Type t)
        {
            string name = t.Name;
            int tick = name.IndexOf('`');
            return tick >= 0 ? name.Substring(0, tick) : name;
        }

        public static List<Finding> Scan(IEnumerable<Type> types)
        {
            var findings = new List<Finding>();

            foreach (Type type in types)
            {
                if (type == null || IsCompilerGenerated(type)) continue;
                if (HasRuntimeInitializeHook(type)) continue;

                const BindingFlags flags = BindingFlags.Static | BindingFlags.Public |
                                           BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

                foreach (FieldInfo field in type.GetFields(flags))
                {
                    if (field.IsLiteral) continue;                       // const: baked into callers
                    if (IsImmutableReadonly(field)) continue;            // static readonly value/string
                    if (IsTeardownOwnedSingleton(type, field)) continue; // nulled in OnDestroy/OnDisable

                    findings.Add(new Finding(type, PrettyName(field), DescribeKind(field)));
                }
            }

            return findings;
        }

        /// <summary>
        /// A type is exempt when it hooks <c>SubsystemRegistration</c> specifically — not
        /// merely when it hooks something.
        ///
        /// The load type carries the meaning. <c>SubsystemRegistration</c> is the phase that
        /// runs before anything in the scene wakes up, which is the only place a reset can
        /// safely happen: a reset scheduled at <c>AfterSceneLoad</c> would wipe registrations
        /// made by an <c>Awake</c> that has already run. The project's other load types are
        /// used for bootstraps (<c>DisplayBootstrap.ConfigureDisplay</c>,
        /// <c>BESViewmodelWatcher.Bootstrap</c>, <c>TerrainPerfProbe.Apply</c>,
        /// <c>MenuLayer.BindLocalPlayer</c>) — real work, but not resets, and accepting them
        /// as proof of a reset is how a type with a bootstrap and a leak looks clean.
        ///
        /// Matching on the load type rather than on a method name deliberately, because the
        /// name is not a convention anyone enforces: the existing resets are variously
        /// called <c>ResetStatics</c>, <c>Reset</c> and <c>ResetOnLoad</c>.
        /// </summary>
        static bool HasRuntimeInitializeHook(Type type) =>
            type.GetMethods(BindingFlags.Static | BindingFlags.Public |
                            BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Select(m => m.GetCustomAttribute<RuntimeInitializeOnLoadMethodAttribute>())
                .Any(a => a != null &&
                          a.loadType == RuntimeInitializeLoadType.SubsystemRegistration);

        static bool IsCompilerGenerated(Type type) =>
            type.IsDefined(typeof(CompilerGeneratedAttribute), false) || type.Name.Contains("<");

        /// <summary>
        /// A <c>static readonly</c> value type or string cannot be reassigned and has no
        /// interior to mutate, so it cannot carry anything from one session into the next.
        /// Reference types are a different matter even when readonly — a readonly
        /// <c>List</c> is a readonly *handle* to a mutable list, which is exactly how
        /// <c>RegistryOf&lt;T&gt;.Items</c> came to hold two sessions of destroyed objects.
        /// </summary>
        static bool IsImmutableReadonly(FieldInfo field) =>
            field.IsInitOnly && (field.FieldType.IsValueType || field.FieldType == typeof(string));

        /// <summary>
        /// The MonoBehaviour singleton pattern, exempted on evidence rather than on faith.
        ///
        /// <c>Instance</c> is safe precisely because Unity runs the teardown callback when
        /// the object dies — including on exiting play mode — so the reference is null
        /// before the next session starts. That is only true if a teardown callback exists,
        /// so this checks for one instead of exempting anything named "Instance". A
        /// singleton that forgets its teardown is reported.
        /// </summary>
        static bool IsTeardownOwnedSingleton(Type type, FieldInfo field)
        {
            if (!typeof(MonoBehaviour).IsAssignableFrom(type)) return false;
            if (!field.FieldType.IsAssignableFrom(type)) return false;

            string name = PrettyName(field);
            if (name != "Instance" && name != "_instance") return false;

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public |
                                       BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            return type.GetMethod("OnDestroy", flags) != null ||
                   type.GetMethod("OnDisable", flags) != null;
        }

        static string PrettyName(FieldInfo field)
        {
            string name = field.Name;
            int open = name.IndexOf('<');
            int close = name.IndexOf('>');
            return open == 0 && close > 1 ? name.Substring(1, close - 1) : name;
        }

        static string DescribeKind(FieldInfo field)
        {
            if (field.Name.Contains("k__BackingField")) return "static auto-property";
            if (typeof(Delegate).IsAssignableFrom(field.FieldType)) return "static event/delegate";
            if (field.IsInitOnly) return "static readonly reference (mutable interior)";
            return "static field";
        }
    }

    /// <summary>
    /// The domain-reload-disabled gate.
    ///
    /// <c>ProjectSettings/EditorSettings.asset</c> carries
    /// <c>m_EnterPlayModeOptions: 1</c> — domain reload off. That makes entering play mode
    /// fast and makes every mutable static a channel between one play session and the next:
    /// event subscribers wired to destroyed objects, registries full of corpses, caches
    /// pinned to assets that have since been edited, test override paths still redirecting
    /// a real session's saves into a temp file.
    ///
    /// The fix is per-type — a <c>RuntimeInitializeOnLoadMethod</c> reset — and the failure
    /// mode is that nobody remembers to add one. So this asserts the rule mechanically, and
    /// every exemption below is written down with the reason it is safe.
    ///
    /// Referenced by BOT_PLAN.md T1.7 ("a deliberately-planted stale static fails the
    /// audit") and by the MULTIPLAYER_PLAN.md Phase D gate ("repeated-session and
    /// domain-reload-disabled tests").
    /// </summary>
    public class StaticResetTests
    {
        /// <summary>
        /// Static tables that are built once and only ever read. They are readonly
        /// *handles* to mutable containers, so the audit cannot prove they are constant —
        /// but nothing writes to them after initialization, so nothing can carry between
        /// sessions. Listing them individually is the point: adding a table here is a
        /// deliberate claim that it is never written to.
        /// </summary>
        static readonly string[] ImmutableLookupTables =
        {
            // Stateless IComparer singleton: the class has no fields, so the
            // "mutable interior" the scanner assumes cannot exist.
            "RaycastHitDistanceComparer.Instance",
            "GroundProbe.SampleOffsets",
            "JetpackPoleSolver.FrequencyJitter",
            "JetpackPoleSolver.ZetaJitter",
            "JetpackPoleSolver.NoisePhase",
            "JetpackPoleSolver.DeployDelay",
            "JetpackPoleSolver.SkiRotationDelay",
            "ViewmodelController.DefaultViewmodels",
            "SupplyCrate.PackNames",
            "Pip.CardinalNames",
            "InventoryScreen.ExcludedWeaponIds",
            "InventoryScreen.ArmorOrder",
            // Generated 1:1 from content-manifest.tsv by gen_manifest_ids.py; read-only
            // by construction and pinned by the C4CanonicalManifestTests drift test.
            "MapColliderCanonicalizer.BoxProperties",
            "MapColliderCanonicalizer.CapsuleProperties",
            "MapColliderCanonicalizer.ColliderProperties",
            "MapColliderCanonicalizer.MeshProperties",
            "MapColliderCanonicalizer.SphereProperties",
            "MapColliderCanonicalizer.TerrainProperties",
            "MapInitialPopulationCanonicalizer.PresentationRootComponents",
            "NetworkPrefabCanonicalizer.CompositionOnlyComponentTypes",
            "NetworkPrefabCanonicalizer.ExcludedGameplayFields",
            "NetworkPrefabCanonicalizer.GameplayComponentTypes",
            "NetworkPrefabCanonicalizer.PresentationComponentTypes",

            "ContentManifestIds.Armor",
            "ContentManifestIds.Weapon",
            "ContentManifestIds.Pack",
            "ContentManifestIds.Vehicle",
            "ContentManifestIds.TurretBarrel",
            "ContentManifestIds.NetworkPrefab",

            // The bone enumerations the 1P arm rig walks to find finger tips. Collection
            // initializers of HumanBodyBones values, read at FirstPersonArmPresentation.cs
            // :808 (`right ? RightFingerBones : LeftFingerBones`) and nowhere else — the
            // only two references in the tree are that one ternary. Nothing indexes into
            // them to write, sorts them, or replaces the handle.
            "FirstPersonArmPresentation.LeftFingerBones",
            "FirstPersonArmPresentation.RightFingerBones",

            // The five-tap ski ground-probe pattern (centre + four cardinals). A Vector2[]
            // initializer read only as `SkiProbeOffsets.Length` / `SkiProbeOffsets[i]` in
            // JetpackVisualController's probe loop; Vector2 is a value type, so the loop
            // copies rather than aliases and cannot mutate the table.
            "JetpackVisualController.SkiProbeOffsets",

            // The retired-weapon redirect table. Authored as a dictionary initializer and
            // read through exactly one call site, LoadoutStore.Load's `TryGetValue`. Its own
            // doc comment makes the never-written claim explicit and load-bearing: retired
            // ids are protocol and are deliberately never reclaimed, so an entry is added by
            // editing this literal, never at runtime.
            "Loadout.Retired",

            // The server-refusal-reason phrasebook. A dictionary initializer read through
            // `TryGetValue` and `MappedTokens => Known.Keys`; an unknown token deliberately
            // falls through to the generic path rather than being added here at runtime, so
            // the table is fixed at compile time by construction.
            "SessionRefusalText.Known"
        };

        /// <summary>
        /// Reset through a mechanism the audit cannot see, with the mechanism named.
        /// </summary>
        static readonly string[] ResetElsewhere =
        {
            // Cleared by Registries.ResetStatics. RuntimeInitializeOnLoadMethod cannot be
            // placed on an open generic — there is no single RegistryOf<T> to hook, only one
            // closed type per T — so each closed registry hands Registries a clear action
            // from its static constructor. See Registry.cs.
            "RegistryOf.Items"
        };

        /// <summary>
        /// Known, accepted, and deliberately not fixed here. Each entry states why.
        /// This list existing is better than these being invisible; it shrinking is better
        /// than it existing.
        /// </summary>
        static readonly string[] DeferredWithReason =
        {
            // Renderer-feature instances, not scene objects: registered in Create and
            // dropped in Dispose, which Unity drives around the render pipeline rather than
            // around play sessions. Left alone because the atmosphere/SSR features are being
            // actively reworked in another workstream and this is additive-only work.
            "TarsiegeAtmosphereFeature.Instances",

            // Same shape, same reason: one entry per tier renderer asset, added in Create and
            // removed in Dispose, both of which Unity drives around the render pipeline rather
            // than around play sessions. A SubsystemRegistration reset would clear the list
            // BEFORE the pipeline's Create repopulates it in some orders, which is worse than
            // the leak — the goggles would silently have nothing to drive.
            "TarsiegeNightVisionFeature.Instances",

            // A bool with no reference to leak. Same workstream as above.
            "VisualQualityProfile.CloudsEnabled",

            // Warn-once flag. Leaking it costs a suppressed warning in the second play
            // session of an Editor run, not a dangling reference. Left alone because the
            // viewmodel watcher is in the jetpack rework's path.
            "BESViewmodelWatcher._warnedMissingAssets"
        };

        static HashSet<string> Allowlist()
        {
            var all = new HashSet<string>(StringComparer.Ordinal);
            foreach (string s in ImmutableLookupTables) all.Add(s);
            foreach (string s in ResetElsewhere) all.Add(s);
            foreach (string s in DeferredWithReason) all.Add(s);
            return all;
        }

        static Type[] RuntimeTypes()
        {
            Assembly runtime = typeof(GameEvents).Assembly;
            try
            {
                return runtime.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                // A partially-loadable assembly still tells us about the types that loaded.
                return e.Types.Where(t => t != null).ToArray();
            }
        }

        // ------------------------------------------------------------------ the gate

        [Test]
        public void EveryMutableStaticInTheRuntimeAssemblyIsResetOrJustified()
        {
            HashSet<string> allowed = Allowlist();
            List<StaticStateAudit.Finding> findings = StaticStateAudit.Scan(RuntimeTypes());

            var unjustified = findings.Where(f => !allowed.Contains(f.Key))
                                      .OrderBy(f => f.Key)
                                      .ToList();

            if (unjustified.Count == 0) return;

            var message = new StringBuilder();
            message.AppendLine(
                $"{unjustified.Count} mutable static(s) in Tarsiege.Runtime survive a play "
                + "session. Domain reload is disabled (EditorSettings "
                + "m_EnterPlayModeOptions: 1), so each is a channel from one session into "
                + "the next.");
            message.AppendLine();
            foreach (StaticStateAudit.Finding f in unjustified)
                message.AppendLine("    " + f);
            message.AppendLine();
            message.AppendLine("Fix by adding to the declaring type:");
            message.AppendLine();
            message.AppendLine(
                "    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]");
            message.AppendLine("    static void ResetStatics() { /* clear it */ }");
            message.AppendLine();
            message.AppendLine(
                "…or add it to one of the allowlists in StaticResetTests with the reason it "
                + "is safe. An unexplained entry is not an exemption.");

            Assert.Fail(message.ToString());
        }

        /// <summary>
        /// The T1.7 gate. Without this the audit above could silently stop detecting
        /// anything — a scan that finds nothing and a scan that is broken look identical.
        /// </summary>
        [Test]
        public void PlantedViolationsAreDetected()
        {
            List<StaticStateAudit.Finding> findings = StaticStateAudit.Scan(new[]
            {
                typeof(PlantedLeaks), typeof(PlantedSingletonWithoutTeardown)
            });

            var keys = findings.Select(f => f.Key).ToList();

            Assert.That(keys, Does.Contain("PlantedLeaks.LeakedEvent"),
                "A static event that survives a session must be reported.");
            Assert.That(keys, Does.Contain("PlantedLeaks.LeakedCache"),
                "A static reference field must be reported.");
            Assert.That(keys, Does.Contain("PlantedLeaks.LeakedList"),
                "A static readonly collection is a readonly handle to mutable state.");
            Assert.That(keys, Does.Contain("PlantedLeaks.LeakedProperty"),
                "A static auto-property has a backing field like any other.");
            Assert.That(keys, Does.Contain("PlantedSingletonWithoutTeardown.Instance"),
                "A singleton with no OnDestroy/OnDisable has nothing nulling it.");
        }

        [Test]
        public void CleanTypesAreNotReported()
        {
            // The other half of the gate: an audit that flags everything is as useless as
            // one that flags nothing.
            List<StaticStateAudit.Finding> findings = StaticStateAudit.Scan(new[]
            {
                typeof(PlantedClean), typeof(PlantedSingletonWithTeardown)
            });

            Assert.That(findings, Is.Empty,
                "Reported: " + string.Join(", ", findings.Select(f => f.ToString())));
        }

        // ------------------------------------------------------------------ live behaviour

        [Test]
        public void GameEventsResetDropsSubscribers()
        {
            int calls = 0;
            Action<string> subscriber = _ => calls++;
            GameEvents.Notification += subscriber;

            GameEvents.Notify("before");
            Assert.That(calls, Is.EqualTo(1));

            InvokeResetStatics(typeof(GameEvents));

            GameEvents.Notify("after");
            Assert.That(calls, Is.EqualTo(1),
                "A subscriber from the previous session must not receive this session's events.");
        }

        [Test]
        public void EnterPlayModeOptionsRemainDisabled()
        {
            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string path = Path.Combine(root, "ProjectSettings/EditorSettings.asset");
            Assert.That(File.Exists(path), Is.True, path);

            string serialized = File.ReadAllText(path);
            AssertSerializedSetting(serialized, "m_EnterPlayModeOptionsEnabled", "1");
            AssertSerializedSetting(serialized, "m_EnterPlayModeOptions", "1");
        }

        static void AssertSerializedSetting(string serialized, string name, string expected)
        {
            MatchCollection matches = Regex.Matches(
                serialized,
                "^\\s*" + Regex.Escape(name) + "\\s*:\\s*(\\S+)\\s*$",
                RegexOptions.Multiline | RegexOptions.CultureInvariant);
            Assert.That(matches.Count, Is.EqualTo(1),
                name + " must occur exactly once in EditorSettings.asset");
            Assert.That(matches[0].Groups[1].Value, Is.EqualTo(expected),
                name + " drifted; D-10 requires domain reload disabled and scene reload enabled");
        }

        /// <summary>
        /// <b>EDIT MODE DOES NOT RUN <c>OnEnable</c>.</b> Neither <see cref="Health"/> nor
        /// <see cref="SpawnPoint"/> is <c>[ExecuteAlways]</c>, and both register themselves
        /// from <c>OnEnable</c> — so <c>AddComponent</c> alone left both registries empty and
        /// this test failed on its own premise ("Expected: not &lt;empty&gt;") one line before
        /// it reached the reset it exists to check. Registration is idempotent
        /// (<c>RegistryOf&lt;T&gt;.Register</c> guards with <c>Contains</c>), so driving it by
        /// hand stays correct if a future Unity does run the callback here.
        /// </summary>
        static void EnableInEditMode(Component component)
        {
            MethodInfo enable = component.GetType().GetMethod(
                "OnEnable", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.That(enable, Is.Not.Null,
                component.GetType().Name + ".OnEnable was renamed or removed; this fixture "
                + "drives registration by hand and has to be told.");
            enable.Invoke(component, null);
        }

        [Test]
        public void RegistriesResetClearsEveryClosedRegistry()
        {
            var health = new GameObject("AuditHealth");
            var spawn = new GameObject("AuditSpawn");
            try
            {
                EnableInEditMode(health.AddComponent<Health>());
                EnableInEditMode(spawn.AddComponent<SpawnPoint>());

                Assert.That(RegistryOf<Health>.Items, Is.Not.Empty);
                Assert.That(RegistryOf<SpawnPoint>.Items, Is.Not.Empty);
                Assert.That(Registries.TrackedRegistryCount, Is.GreaterThanOrEqualTo(2));

                InvokeResetStatics(typeof(Registries));

                Assert.That(RegistryOf<Health>.Items, Is.Empty);
                Assert.That(RegistryOf<SpawnPoint>.Items, Is.Empty,
                    "Every closed RegistryOf<T> must be reachable from the non-generic "
                    + "coordinator, or some of them silently keep last session's objects.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(health);
                UnityEngine.Object.DestroyImmediate(spawn);
                RegistryOf<Health>.Items.Clear();
                RegistryOf<SpawnPoint>.Items.Clear();
            }
        }

        [Test]
        public void ABootstrapHookDoesNotCountAsAReset()
        {
            // Guards the distinction the audit turns on. A type whose only
            // RuntimeInitializeOnLoadMethod runs at AfterSceneLoad has a bootstrap, not a
            // reset — its statics are still carried between sessions, and treating the
            // attribute's mere presence as proof would make exactly that case invisible.
            List<StaticStateAudit.Finding> findings =
                StaticStateAudit.Scan(new[] { typeof(PlantedBootstrapOnly) });

            Assert.That(findings.Select(f => f.Key), Does.Contain("PlantedBootstrapOnly.Leaked"));
        }

        static void InvokeResetStatics(Type type)
        {
            MethodInfo reset = type
                .GetMethods(BindingFlags.Static | BindingFlags.Public |
                            BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .FirstOrDefault(m => m.IsDefined(typeof(RuntimeInitializeOnLoadMethodAttribute), false));

            Assert.That(reset, Is.Not.Null,
                $"{type.Name} has no RuntimeInitializeOnLoadMethod reset.");
            reset.Invoke(null, null);
        }

        // ------------------------------------------------------------------ fixtures

#pragma warning disable CS0067, CS0414 // planted violations are never used; that is the point
        class PlantedLeaks
        {
            public static event Action LeakedEvent;
            public static object LeakedCache = new object();
            public static readonly List<int> LeakedList = new List<int>();
            public static int LeakedProperty { get; set; }
        }

        class PlantedClean
        {
            public const int Fine = 1;
            public static readonly int AlsoFine = 2;
            public static readonly string StillFine = "x";

            [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
            static void ResetStatics() { }

            public static object Reset;
        }

        class PlantedBootstrapOnly
        {
            public static object Leaked = new object();

            [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
            static void Bootstrap() { }
        }

        class PlantedSingletonWithoutTeardown : MonoBehaviour
        {
            public static PlantedSingletonWithoutTeardown Instance { get; private set; }
            void Awake() => Instance = this;
        }

        class PlantedSingletonWithTeardown : MonoBehaviour
        {
            public static PlantedSingletonWithTeardown Instance { get; private set; }
            void Awake() => Instance = this;

            void OnDestroy()
            {
                if (Instance == this) Instance = null;
            }
        }
#pragma warning restore CS0067, CS0414
    }
}
