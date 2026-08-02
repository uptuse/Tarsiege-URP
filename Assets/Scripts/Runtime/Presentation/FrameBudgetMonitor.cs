using System;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Tarsiege
{
    /// <summary>
    /// Player-side truth source for the 100 FPS / 10 ms gameplay gate.
    /// On a vsync'd display wall-clock deltas quantise to the refresh interval, so a 9 ms
    /// frame reports 16.67 ms and looks like 60 FPS. The gate therefore reads GPU cost from
    /// FrameTimingManager and publishes a vblank-beat histogram next to the raw percentiles.
    /// Requires Player Settings > Frame Timing Stats; without it GPU cost is unmeasurable.
    /// </summary>
    public sealed class FrameBudgetMonitor : MonoBehaviour
    {
        public const float BudgetMs = 10f;
        public int sampleCount = 240;
        public int reportEveryFrames = 240;
        public int warmupFrames = 180;
        public bool showHud = true;

        [Tooltip("Deltas above this are focus-loss or streaming hitches, not frame cost. " +
                 "An unfocused player with runInBackground off yields multi-second deltas " +
                 "that destroy the mean while leaving p95 untouched.")]
        public float outlierRejectMs = 100f;

        float[] _samples;
        int _cursor;
        int _filled;
        int _frames;
        int _rejected;
        float _avgMs;
        float _medMs;
        float _p95Ms;
        float _p99Ms;
        double _gpuMs;
        double _cpuMs;
        double _waitMs;
        bool _gpuAvailable;
        double _gpuSum;
        double _cpuSum;
        double _waitSum;
        int _timingCount;
        float _vblankMs = 8.333f;
        bool _haveTimings;
        bool _warnedNoTimings;
        bool _benchmarkMode;
        bool _benchmarkComplete;
        int _benchmarkWidth;
        int _benchmarkHeight;
        bool _benchmarkNativeScale;
        readonly FrameTiming[] _timings = new FrameTiming[1];
        readonly int[] _beats = new int[8];
        GUIStyle _style;

        void Awake()
        {
            _benchmarkMode = HasCommandLineFlag("-benchmark");
            if (_benchmarkMode)
            {
                warmupFrames = CommandLineInt("-benchmark-warmup", 300, 30);
                sampleCount = CommandLineInt("-benchmark-frames", 1200, 60);
                _benchmarkWidth = CommandLineInt("-benchmark-width", 1920, 640);
                _benchmarkHeight = CommandLineInt("-benchmark-height", 1080, 360);
                _benchmarkNativeScale = HasCommandLineFlag("-benchmark-native-scale");
                reportEveryFrames = sampleCount;
                showHud = false;
                Screen.SetResolution(_benchmarkWidth, _benchmarkHeight, FullScreenMode.Windowed);
            }
            _samples = new float[Mathf.Max(60, sampleCount)];
            // The perf HUD is a dev instrument. It stays off — editor included
            // (playtest F0002: it sat over the player HUD in normal play) — unless
            // explicitly summoned via the dev-HUD gate or -perfhud.
            if (!_benchmarkMode && !DevHud.Enabled && !HasCommandLineFlag("-perfhud"))
                showHud = false;
            if (_benchmarkMode)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
            }
            else
            {
                // Display choices belong to the player; mirror DisplayApplier rather
                // than fighting it with a hardcoded 120.
                var s = SettingsStore.Current;
                QualitySettings.vSyncCount = s.vsync ? 1 : 0;
                Application.targetFrameRate = s.fpsCap <= 0 ? -1 : s.fpsCap;
            }
            Application.runInBackground = true;
            double hz = Screen.currentResolution.refreshRateRatio.value;
            if (hz > 1d) _vblankMs = (float)(1000d / hz);
        }

        void Update()
        {
            // Quality profiles apply in Start and normally restore their 120 FPS gameplay cap.
            // Keep benchmark runs uncapped after every tier/profile transition.
            if (_benchmarkMode && Application.targetFrameRate != -1)
                Application.targetFrameRate = -1;
            if (_benchmarkMode &&
                (Screen.width != _benchmarkWidth || Screen.height != _benchmarkHeight))
                Screen.SetResolution(_benchmarkWidth, _benchmarkHeight, FullScreenMode.Windowed);
            if (_benchmarkNativeScale &&
                GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp &&
                Mathf.Abs(urp.renderScale - 1f) > 0.001f)
                urp.renderScale = 1f;
            FrameTimingManager.CaptureFrameTimings();
            _frames++;
            if (_frames <= warmupFrames) return;

            float ms = Time.unscaledDeltaTime * 1000f;
            if (ms > outlierRejectMs)
            {
                _rejected++;
                return;
            }

            _samples[_cursor] = ms;
            _cursor = (_cursor + 1) % _samples.Length;
            _filled = Mathf.Min(_filled + 1, _samples.Length);
            _beats[Mathf.Clamp(Mathf.RoundToInt(ms / _vblankMs), 0, _beats.Length - 1)]++;

            if (FrameTimingManager.GetLatestTimings(1, _timings) > 0)
            {
                _gpuSum += _timings[0].gpuFrameTime;
                _cpuSum += _timings[0].cpuMainThreadFrameTime;
                _waitSum += _timings[0].cpuMainThreadPresentWaitTime;
                _timingCount++;
            }

            if (_filled == _samples.Length && _frames % Mathf.Max(30, reportEveryFrames) == 0)
            {
                Report();
                if (_benchmarkMode && !_benchmarkComplete)
                {
                    _benchmarkComplete = true;
                    Debug.Log("[BenchmarkComplete]");
                    Application.Quit(0);
                }
            }
        }

        void Report()
        {
            var ordered = new float[_filled];
            Array.Copy(_samples, ordered, _filled);
            Array.Sort(ordered);
            float sum = 0f;
            foreach (float ms in ordered) sum += ms;
            _avgMs = sum / ordered.Length;
            _medMs = ordered[ordered.Length / 2];
            _p95Ms = Percentile(ordered, 0.95f);
            _p99Ms = Percentile(ordered, 0.99f);

            _haveTimings = _timingCount > 0;
            _gpuMs = _haveTimings ? _gpuSum / _timingCount : 0d;
            _cpuMs = _haveTimings ? _cpuSum / _timingCount : 0d;
            _waitMs = _haveTimings ? _waitSum / _timingCount : 0d;
            // Metal does not implement gpuFrameTime, so it reads 0 even with Frame Timing Stats
            // on. Do NOT synthesise a cost from cpuMain - presentWait: presentWait is not a
            // subset of cpuMainThreadFrameTime here (Showcase logged presentWait 8.29ms against
            // cpuMain 8.17ms), so the difference is not main-thread work and clamps to a
            // meaningless 0. Without gpuFrameTime the budget is genuinely unmeasurable in-player
            // and the honest primary signal is the vblank beat distribution below.
            _gpuAvailable = _gpuMs > 0.01d;

            int beatTotal = 0;
            foreach (int count in _beats) beatTotal += count;
            var beats = new StringBuilder();
            if (beatTotal > 0)
                for (int i = 1; i < _beats.Length; i++)
                    if (_beats[i] > 0)
                        beats.Append($" {i}x={100f * _beats[i] / beatTotal:F0}%");

            float onePct = beatTotal > 0 ? 100f * _beats[1] / beatTotal : 0f;
            string cost = !_haveTimings
                ? "cost=UNMEASURED (enable Player Settings > Frame Timing Stats)"
                : _gpuAvailable
                    ? $"gpu={_gpuMs:F2}ms cpuMain={_cpuMs:F2}ms presentWait={_waitMs:F2}ms"
                    : $"gpu=n/a(Metal) cpuMain={_cpuMs:F2}ms presentWait={_waitMs:F2}ms";
            // Only gpuFrameTime can settle a 10 ms budget. Anything else is a beat count, so the
            // gate reports UNKNOWN rather than inventing a verdict from wall-clock.
            string gate = _gpuAvailable
                ? $"{(_gpuMs <= BudgetMs ? "PASS" : "FAIL")}(gpu {_gpuMs:F2}ms)"
                : "UNKNOWN(no gpu timer on Metal; judge via atRefresh/beats + an external " +
                  "GPU capture)";

            Debug.Log($"[FrameBudget] tier={VisualQualityController.ActiveTierName} " +
                      $"{Screen.width}x{Screen.height} vblank={_vblankMs:F2}ms | " +
                      $"med={_medMs:F2} avg={_avgMs:F2} p95={_p95Ms:F2} p99={_p99Ms:F2} | " +
                      $"{cost} | atRefresh={onePct:F0}% beats{beats} | " +
                      $"dropped={_rejected} | gate={gate}");

            if (!_haveTimings && !_warnedNoTimings)
            {
                _warnedNoTimings = true;
                Debug.LogWarning("[FrameBudget] FrameTimingManager returned no samples. " +
                                 "GPU cost is unmeasured, so wall-clock deltas are only a " +
                                 "vsync beat count and must not be read as frame cost.");
            }

            Array.Clear(_beats, 0, _beats.Length);
            _gpuSum = _cpuSum = _waitSum = 0d;
            _timingCount = 0;
            _rejected = 0;
        }

        static float Percentile(float[] sorted, float fraction) =>
            sorted[Mathf.Clamp(
                Mathf.CeilToInt(sorted.Length * fraction) - 1, 0, sorted.Length - 1)];

        static bool HasCommandLineFlag(string flag)
        {
            foreach (string arg in Environment.GetCommandLineArgs())
                if (arg.Equals(flag, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        static int CommandLineInt(string flag, int fallback, int minimum)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(args[i + 1], out int parsed))
                    return Mathf.Max(minimum, parsed);
            return fallback;
        }

        void OnGUI()
        {
            if (!showHud || _filled < _samples.Length) return;
            // Without a GPU timer the honest health signal is how often we hit the refresh.
            bool pass = _gpuAvailable ? _gpuMs <= BudgetMs : _medMs <= _vblankMs * 1.5f;
            _style ??= new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold };
            _style.normal.textColor = pass
                ? new Color(0.45f, 1f, 0.55f)
                : new Color(1f, 0.45f, 0.3f);
            string cost = !_haveTimings
                ? "cost unmeasured"
                : _gpuAvailable
                    ? $"gpu {_gpuMs:F1} ms"
                    : $"wait {_waitMs:F1} ms";
            GUI.Label(new Rect(16f, 12f, 620f, 28f),
                $"{1000f / Mathf.Max(0.01f, _avgMs):F0} FPS  med {_medMs:F1} ms  " +
                $"p95 {_p95Ms:F1} ms  {cost}", _style);
        }
    }
}
