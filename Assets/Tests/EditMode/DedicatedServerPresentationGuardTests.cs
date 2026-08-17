using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Pins the two dedicated-server presentation defects the 2026-08-17 two-VM rehearsal
    /// found (<c>Artifacts/rehearsal-20260817/verdict.json</c>, R3 and R4).
    ///
    /// <para><b>R3</b> — <c>MeteorShowerEvent.StreakMaterial</c> threw
    /// <c>ArgumentNullException: Parameter name: shader</c> on the server: a server-subtarget
    /// build strips the shader payload, so URP Unlit AND the built-in sprite fallback both
    /// resolve to null and <c>new Material(null)</c> throws.</para>
    ///
    /// <para><b>R4</b> — <c>PatrolWaveEvent</c> instantiated the forge-baked
    /// <c>Vehicle_Shrike</c> Resources prefab on the server, which carries
    /// <c>SfxSourceTag</c> from an assembly the server build does not compile.</para>
    ///
    /// <para><b>Why these are source-shape assertions.</b> Both fixes are branches that only
    /// exist when <c>UNITY_SERVER</c> is defined, and an EditMode run is by definition not a
    /// server build — the branch cannot be executed here. What CAN be asserted here, and is:
    /// that the seam exists, that the client path is genuinely unchanged, and that the
    /// assembly fact motivating the R4 guard still holds. Deliberately no shared base class
    /// and no new helper library (Assets/Tests/CLAUDE.md).</para>
    /// </summary>
    public sealed class DedicatedServerPresentationGuardTests
    {
        static string ScriptsPath(params string[] parts) =>
            Path.Combine(new[] { Application.dataPath, "Scripts" }.Concat(parts).ToArray());

        static string ReadScript(params string[] parts)
        {
            string path = ScriptsPath(parts);
            Assert.That(File.Exists(path), Is.True, "Expected source file is missing: " + path);
            return File.ReadAllText(path);
        }

        // ------------------------------------------------------------------ R3: shaders

        /// <summary>
        /// The client path must be untouched by the guard: in a graphical editor the helper
        /// still resolves a real unlit shader and still builds a real Material from it.
        /// Under a <c>-nographics</c> run the same helper must report unavailable and return
        /// null rather than hand a null shader to the Material constructor.
        /// </summary>
        [Test]
        public void FindUnlitOrNull_ResolvesOnAGraphicalRun_AndReturnsNullWhenUnavailable()
        {
            Shader shader = UrpShaders.FindUnlitOrNull();

            if (UrpShaders.PresentationUnavailable)
            {
                Assert.That(shader, Is.Null,
                    "FindUnlitOrNull must not return a shader when presentation is " +
                    "unavailable — that is the whole point of the early-out.");
                return;
            }

            Assert.That(shader, Is.Not.Null,
                "A graphical editor must still resolve an unlit shader; the server guard " +
                "must not have disabled the client path.");

            var material = new Material(shader);
            Assert.That(material, Is.Not.Null);
            Object.DestroyImmediate(material);
        }

        [Test]
        public void MeteorShowerStreakMaterial_RoutesThroughTheGuardedLookup()
        {
            string source = ReadScript("Runtime", "Sandbox", "Features", "Events",
                                       "MeteorShowerEvent.cs");

            Assert.That(source, Does.Contain("UrpShaders.FindUnlitOrNull()"),
                "MeteorShowerEvent must use the headless-safe lookup (rehearsal R3).");
            Assert.That(source, Does.Contain("if (shader == null) return null;"),
                "StreakMaterial must bail out before `new Material(shader)` when no shader " +
                "resolved — that unguarded construction IS rehearsal R3.");
        }

        /// <summary>
        /// The ratchet, not just the one fix: nothing under <c>Runtime/Sandbox</c> — the
        /// ambient/sandbox presentation layer that runs unattended on a server — may reach for
        /// <c>Shader.Find</c> or <c>UrpShaders.Find</c> directly again. Both spam a server log
        /// and neither is null-safe by construction; <c>UrpShaders.FindUnlitOrNull</c> is.
        /// </summary>
        [Test]
        public void NoSandboxFeatureLooksUpShadersOutsideTheHeadlessSafeHelper()
        {
            string root = ScriptsPath("Runtime", "Sandbox");
            Assert.That(Directory.Exists(root), Is.True, "Missing directory: " + root);

            string[] offenders = Directory
                .GetFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(path =>
                {
                    string text = File.ReadAllText(path);
                    return text.Contains("Shader.Find(") || text.Contains("UrpShaders.Find(");
                })
                .Select(path => path.Substring(Application.dataPath.Length))
                .OrderBy(path => path, System.StringComparer.Ordinal)
                .ToArray();

            Assert.That(offenders, Is.Empty,
                "Sandbox/ambient features must call UrpShaders.FindUnlitOrNull(), which " +
                "returns null quietly on a dedicated server instead of logging an error and " +
                "handing a null shader to `new Material` (rehearsal R3). Offenders: " +
                string.Join(", ", offenders));
        }

        // ------------------------------------------------------------------ R4: SfxSourceTag

        /// <summary>
        /// The assembly fact that makes rehearsal R4 possible, asserted directly rather than
        /// assumed. If <c>SfxSourceTag</c> ever moves into an assembly the server compiles,
        /// this fails — and at that point the PatrolWave guard below can be revisited, which
        /// is exactly the signal a future reader wants.
        /// </summary>
        [Test]
        public void SfxSourceTag_LivesInAnAssemblyDedicatedServerBuildsDoNotCompile()
        {
            Assert.That(typeof(SfxSourceTag).Assembly.GetName().Name,
                Is.EqualTo("Tarsiege.Presentation"));

            string asmdef = Path.Combine(Application.dataPath,
                "Scripts", "Presentation", "Tarsiege.Presentation.asmdef");
            Assert.That(File.Exists(asmdef), Is.True, "Missing asmdef: " + asmdef);
            Assert.That(File.ReadAllText(asmdef), Does.Contain("!UNITY_SERVER"),
                "Tarsiege.Presentation is excluded from server builds by define constraint; " +
                "that is why a forge-baked prefab instantiated server-side reports " +
                "'The referenced script (Tarsiege.SfxSourceTag) ... is missing!' (R4).");
        }

        /// <summary>
        /// The scene half of the R4 cure. <c>DedicatedServerSceneStripper</c> removes
        /// <c>SfxSourceTag</c> from the transient server scene copy — it is an
        /// <c>IProcessSceneWithReport</c>, so it can only reach SCENE content, never a
        /// Resources prefab. Losing this line would put the warning back on every
        /// scene-authored vehicle and turret.
        /// </summary>
        [Test]
        public void DedicatedServerSceneStripper_StillRemovesSfxSourceTagFromSceneContent()
        {
            string source = ReadScript("Editor", "Build", "DedicatedServerSceneStripper.cs");
            Assert.That(source, Does.Contain("Remove<SfxSourceTag>(root);"));
        }

        /// <summary>
        /// The Resources-prefab half of the R4 cure: the one place server code instantiated
        /// <c>Vehicle_Shrike</c>. The guard must be internal — <c>PatrolWaveEvent</c> is
        /// serialized into <c>TarsiegeSandbox.unity</c>, so gating the whole type out of the
        /// server build would swap a warning for a missing-script scene fatal.
        /// </summary>
        [Test]
        public void PatrolWaveEvent_GatesItsResourcesSpawnOffDedicatedServerBuilds()
        {
            string source = ReadScript("Runtime", "Sandbox", "Features", "Events",
                                       "PatrolWaveEvent.cs");

            Assert.That(source, Does.Contain("#if !UNITY_SERVER"),
                "PatrolWaveEvent must not instantiate the forge-baked Vehicle_Shrike prefab " +
                "on a dedicated server (rehearsal R4).");
            Assert.That(source, Does.Not.StartWith("#if"),
                "The guard must be INTERNAL. A whole-file #if strips the type, and this " +
                "component is serialized into TarsiegeSandbox.unity — a missing MonoBehaviour " +
                "in a scene is a player fatal, not a saving.");

            int guard = source.IndexOf("#if !UNITY_SERVER", System.StringComparison.Ordinal);
            int spawn = source.IndexOf("SpawnShrike(", System.StringComparison.Ordinal);
            Assert.That(guard, Is.GreaterThanOrEqualTo(0));
            Assert.That(spawn, Is.GreaterThan(guard),
                "The Vehicle_Shrike instantiation must sit inside the !UNITY_SERVER guard.");
        }

        /// <summary>
        /// Behavioural half: the scheduler contract the guard relies on. A Begin that leaves
        /// <c>Running</c> false must be treated as "already finished" so the event loop does
        /// not wedge on a server that stood down. This is the same path a missing prefab
        /// already took, so the guard introduces no new state.
        /// </summary>
        [Test]
        public void SchedulerCore_TreatsAnEventThatNeverStarted_AsFinished()
        {
            var core = new WorldEventScheduler.SchedulerCore(
                seed: 1337, minInterval: 1f, jitter: 0f,
                table: new[] { (WorldEventScheduler.PatrolWaveName, 1) }, initialDelay: 0f);

            Assert.That(core.Tick(2f), Is.EqualTo(WorldEventScheduler.PatrolWaveName));
            Assert.That(core.EventRunning, Is.True);

            core.NotifyEventEnded();

            Assert.That(core.EventRunning, Is.False,
                "A stood-down event must release the scheduler so the next one can be picked.");
            Assert.That(core.Tick(2f), Is.EqualTo(WorldEventScheduler.PatrolWaveName));
        }
    }
}
