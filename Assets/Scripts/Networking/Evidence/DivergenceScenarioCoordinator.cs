using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Drives the golden course inside a shipped player and writes this process's half of the
    /// divergence record. Installed only by <c>-divergenceOut=PATH</c>; owns no shipping
    /// gameplay and never touches the network.
    /// </summary>
    /// <remarks>
    /// <para>
    /// WHY A PLAYER AND NOT A HEADLESS EDITOR. §C10 contract 2 is <i>separate-process,
    /// same-build</i>. Two batch-mode editors cannot share one project directory, and fighting
    /// that lock is how a harness ends up measuring file contention; the worked pattern in this
    /// repo — <c>smoke-two-process.sh</c>, <c>b1-latency-matrix.sh</c> — is two invocations of
    /// one built player binary, and its sha256 goes in the manifest so "same build" is a fact
    /// rather than an assumption.
    /// </para>
    /// <para>
    /// NO NETWORK BETWEEN THEM. The two processes never connect. Their only shared object is
    /// <c>state0.bin</c>, and that exists so the run starts from a byte-identical aggregate
    /// rather than from whatever two spawns happened to produce — §4.2 calls that <i>"the part
    /// that is usually wrong"</i>.
    /// </para>
    /// <para>
    /// WHAT MAKES IT QUIT. Every exit is explicit and coded, because a divergence process that
    /// hangs produces no file and no diagnosis, and the launcher would report a timeout that
    /// looks like a determinism failure.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class DivergenceScenarioCoordinator : MonoBehaviour
    {
        /// <summary>Exit code when the run refused for a stated reason. Distinct from a crash.</summary>
        public const int RefusedExitCode = 70;

        /// <summary>Exit code for a malformed invocation, matching the repo's bash convention.</summary>
        public const int UsageExitCode = 64;

        const int State0TimeoutSeconds = 120;

        DivergenceConfig _config;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            DivergenceConfig config = DivergenceConfig.Parse(LaunchConfigProvider.Arguments);
            if (!config.Enabled) return;

            var host = new GameObject("DivergenceScenarioCoordinator");
            DontDestroyOnLoad(host);
            host.AddComponent<DivergenceScenarioCoordinator>()._config = config;
        }

        IEnumerator Start()
        {
            // One frame before anything else, so the boot scene has finished waking.
            yield return null;

            // ISOLATE THE PHYSICS WORLD FIRST. The shipped player boots the sandbox scene,
            // which carries a 179 MB terrain sitting exactly where the reference ramp goes.
            // GroundProbe issues STATIC Physics casts against the one default scene, so a
            // terrain collider under the ramp would silently be the thing the avatar skis on
            // — and the two processes would still agree, producing a beautiful and wrong
            // number. Moving the ramp somewhere empty is not an option either: translating
            // the course changes float precision on every position, and on a
            // threshold-driven attachment branch that is a different experiment, not an
            // offset. So the boot scene goes away and the ramp keeps the probe's coordinates.
            var isolation = UnityEngine.SceneManagement.SceneManager.CreateScene("DivergenceIsolation");
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(isolation);
            for (int i = UnityEngine.SceneManagement.SceneManager.sceneCount - 1; i >= 0; i--)
            {
                UnityEngine.SceneManagement.Scene loaded =
                    UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!loaded.IsValid() || loaded.handle == isolation.handle) continue;
                AsyncOperation unload = UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(loaded);
                while (unload != null && !unload.isDone) yield return null;
            }
            yield return null;

            var runner = new DivergenceCourseRunner();
            try
            {
                runner.BuildRamp(_config.Ticks);
            }
            catch (Exception ex)
            {
                Fail("could not build the reference ramp: " + ex.Message);
                yield break;
            }

            yield return null;

            byte[] state0 = null;
            if (_config.IsFollower)
            {
                Debug.Log("[divergence] waiting for " + _config.State0Path);
                state0 = DivergenceState0File.WaitAndRead(
                    _config.State0Path, TimeSpan.FromSeconds(State0TimeoutSeconds));
                if (state0 == null)
                {
                    Fail("the leader never wrote " + _config.State0Path + " within " +
                         State0TimeoutSeconds + "s — this process never started, so no number " +
                         "from this run means anything");
                    yield break;
                }
            }

            DivergenceRun run;
            try
            {
                run = runner.Execute(state0, _config.Ticks);
            }
            catch (Exception ex)
            {
                Fail("the course refused: " + ex.Message);
                yield break;
            }

            try
            {
                if (!_config.IsFollower)
                    DivergenceState0File.Write(_config.State0Path, run.State0Blob);

                string directory = Path.GetDirectoryName(Path.GetFullPath(_config.OutputPath));
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(
                    _config.OutputPath,
                    DivergenceCourseRunner.FormatNdjson(run, _config.ProcessLabel));
            }
            catch (Exception ex)
            {
                Fail("could not write the run record: " + ex.Message);
                yield break;
            }
            finally
            {
                runner.Dispose();
            }

            Debug.Log("[divergence] " + _config.ProcessLabel + " wrote " + run.Records.Count +
                      " ticks (" + run.SkiTicks + " skiing) to " + _config.OutputPath +
                      "; state0 sha256=" + run.State0Sha256);
            Quit(0);
        }

        void Fail(string message)
        {
            Debug.LogError("[divergence] " + message);
            Quit(RefusedExitCode);
        }

        static void Quit(int code)
        {
            if (Application.isBatchMode) Application.Quit(code);
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#endif
        }

        /// <summary>
        /// The leader writes <c>state0.bin</c> AFTER its own run and the follower waits for it
        /// BEFORE its run, so the two processes are ordered rather than raced.
        /// </summary>
        /// <remarks>
        /// Ordering them costs one run's wall time and buys the thing the measurement depends
        /// on: the follower cannot start from a half-written file, and a leader that refused
        /// leaves the follower timing out with a message that names the leader — not a
        /// mysterious zero-tick divergence. §4.2's "process A writes at tick 0 and blocks" is
        /// the same handshake with the block on the other side; here the leader's tick-0
        /// capture is taken before its first tick either way, so the blob is identical.
        /// </remarks>
        readonly struct DivergenceConfig
        {
            public readonly bool Enabled;
            public readonly bool IsFollower;
            public readonly string OutputPath;
            public readonly string State0Path;
            public readonly int Ticks;

            public string ProcessLabel => IsFollower ? "b" : "a";

            DivergenceConfig(bool enabled, bool isFollower, string outputPath, string state0Path, int ticks)
            {
                Enabled = enabled;
                IsFollower = isFollower;
                OutputPath = outputPath;
                State0Path = state0Path;
                Ticks = ticks;
            }

            public static DivergenceConfig Parse(IReadOnlyList<string> args)
            {
                string output = Read(args, "divergenceOut");
                string state0 = Read(args, "divergenceState0");
                string process = Read(args, "divergenceProcess");
                string ticksText = Read(args, "divergenceTicks");

                if (string.IsNullOrEmpty(output))
                    return new DivergenceConfig(false, false, null, null, 0);

                bool follower = string.Equals(process, "b", StringComparison.OrdinalIgnoreCase);
                if (!follower && !string.IsNullOrEmpty(process) &&
                    !string.Equals(process, "a", StringComparison.OrdinalIgnoreCase))
                {
                    Debug.LogError("[divergence] -divergenceProcess must be 'a' or 'b', got '" + process + "'.");
                    if (Application.isBatchMode) Application.Quit(UsageExitCode);
                    return new DivergenceConfig(false, false, null, null, 0);
                }

                if (string.IsNullOrEmpty(state0))
                {
                    Debug.LogError("[divergence] -divergenceState0=PATH is required: without the tick-0 " +
                                   "handoff the harness measures the spawn allocator, not the motor.");
                    if (Application.isBatchMode) Application.Quit(UsageExitCode);
                    return new DivergenceConfig(false, false, null, null, 0);
                }

                int ticks = Tarsiege.Simulation.GoldenCourse.TickCount;
                if (!string.IsNullOrEmpty(ticksText) &&
                    (!int.TryParse(ticksText, NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks) ||
                     ticks <= 0))
                {
                    Debug.LogError("[divergence] -divergenceTicks must be a positive integer, got '" + ticksText + "'.");
                    if (Application.isBatchMode) Application.Quit(UsageExitCode);
                    return new DivergenceConfig(false, false, null, null, 0);
                }

                return new DivergenceConfig(true, follower, output, state0, ticks);
            }

            static string Read(IReadOnlyList<string> args, string name)
            {
                for (int i = 0; args != null && i < args.Count; i++)
                {
                    string token = args[i] ?? "";
                    string trimmed = token.TrimStart('-');
                    int equals = trimmed.IndexOf('=');
                    string key = equals >= 0 ? trimmed.Substring(0, equals) : trimmed;
                    if (!string.Equals(key, name, StringComparison.OrdinalIgnoreCase)) continue;
                    if (equals >= 0) return trimmed.Substring(equals + 1);
                    if (i + 1 < args.Count) return args[i + 1];
                    return "";
                }
                return null;
            }
        }
    }
}
