using System;
using System.Collections;
using System.Collections.Generic;
using JumpSchool.Model;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace JumpSchool.View
{
    /// <summary>Frame-time statistics of one set of frames (all of them, or only the full-load ones). Milliseconds.</summary>
    [Serializable]
    public class FrameStats
    {
        public int frames;
        public float p50, p95, p99, max;
        public float over33Share;   // share of frames slower than 33.3 ms (below 30 fps)
        public float cpuP50, cpuP95; // main-thread CPU ms per frame (headroom the vsync/rAF cap hides)
    }

    /// <summary>The one `[webperf]` line: what ran, on what, and the numbers the pass bar is judged on.</summary>
    [Serializable]
    public class PerfReport
    {
        public string mode, level, platform, unity, cpuSource;
        public int seed, probeSeconds, warmupSeconds, players, maxActive, vSyncCount, targetFrameRate, width, height;
        public float refreshHz;
        public float focusShare;   // share of sampled frames with the window focused
        public float simReal;      // sum(Time.deltaTime) / sum(unscaledDeltaTime): below 1 when maximumDeltaTime clamps (slow motion)
        public float simRealFull;  // the same over full-load frames
        public FrameStats all, full;
    }

    /// <summary>
    /// Frame-time probe for the web performance gate (`?session={"Mode":2,"ProbeSeconds":30}`). Off unless the session sets
    /// <see cref="SessionSettings.ProbeSeconds"/>. Skips a warm-up (shader compile, model load, first GC), samples for ProbeSeconds, then logs one
    /// `[webperf] {json}` line and, on WebGL, POSTs it to `&lt;origin&gt;/perf`. It reads time, focus and EpisodeManager.Players only: no game state
    /// is written and nothing here draws from UnityEngine.Random. Full-load frames (every spawned player still active, countdown over) are the worst
    /// case, because agents go inactive once they resolve.
    /// </summary>
    [DefaultExecutionOrder(-10000)]
    public sealed class PerfProbe : MonoBehaviour
    {
        public const int WarmupSeconds = 5;
        private const float SlowFrameMs = 33.3f;

        private struct Sample
        {
            public float Real, Sim, CpuTiming, CpuClock; // ms
            public bool Full, Focused;
        }

        private static bool _started; // one probe per run; domain reload is off, so it resets on SubsystemRegistration

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _started = false;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            // Domain reload is off in the Editor: this runs again on every Play, so unsubscribe first or handlers pile up.
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            InstallInScene(); // the level the build started in; a ?session= run loads its level next (OnSceneLoaded)
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => InstallInScene();

        private static void InstallInScene()
        {
            if (_started) return;
            var settings = SessionSettings.Current;
            if (settings.ProbeSeconds <= 0) return;
            var episode = FindAnyObjectByType<EpisodeManager>();
            if (episode == null) return;
            _started = true;
            var go = new GameObject("PerfProbe");
            var probe = go.AddComponent<PerfProbe>();
            probe._episode = episode;
            probe._s = settings;
        }

        private EpisodeManager _episode;
        private SessionSettings _s;
        private readonly List<Sample> _samples = new();
        private readonly FrameTiming[] _timing = new FrameTiming[1];
        private readonly Stopwatch _clock = new();
        private bool _clockOn, _done, _backgroundSaved;
        private bool _prevBackground;
        private float _t0, _tSample = -1f;
        private int _maxActive;

        private void Start()
        {
            _t0 = Time.unscaledTime;
            _prevBackground = Application.runInBackground;
            _backgroundSaved = true;
            Application.runInBackground = true; // a WebGL tab that loses focus would otherwise stop, and the run would measure nothing
            Debug.Log($"[probe] warm-up {WarmupSeconds}s, then {_s.ProbeSeconds}s of samples");
            StartCoroutine(EndOfFrames());
        }

        private void OnDestroy() => RestoreBackground();

        private void RestoreBackground()
        {
            if (!_backgroundSaved) return;
            _backgroundSaved = false;
            Application.runInBackground = _prevBackground;
        }

        // The frame's CPU clock starts at the earliest FixedUpdate or Update (this component runs first) and stops at the end of the frame.
        private void FixedUpdate() => StartClock();
        private void Update() => StartClock();

        private void StartClock()
        {
            if (_clockOn) return;
            _clockOn = true;
            _clock.Restart();
        }

        private IEnumerator EndOfFrames()
        {
            var wait = new WaitForEndOfFrame();
            while (!_done)
            {
                yield return wait;
                EndFrame();
            }
        }

        private void EndFrame()
        {
            float cpuClock = _clockOn ? (float)_clock.Elapsed.TotalMilliseconds : 0f;
            _clockOn = false;
            float cpuTiming = 0f; // FrameTimingManager is unverified on WebGL: 0 means "not reported", and the Stopwatch above stands in
            if (FrameTimingManager.IsFeatureEnabled())
            {
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, _timing) > 0) cpuTiming = (float)_timing[0].cpuMainThreadFrameTime;
            }

            float now = Time.unscaledTime;
            if (now - _t0 < WarmupSeconds) return;
            if (_tSample < 0f) _tSample = now;
            if (now - _tSample >= _s.ProbeSeconds) { Finish(); return; }

            var players = _episode.Players;
            int active = 0;
            for (int i = 0; i < players.Count; i++) if (players[i].Outcome == PlayerOutcome.Active) active++;
            _maxActive = Mathf.Max(_maxActive, active);
            _samples.Add(new Sample
            {
                Real = Time.unscaledDeltaTime * 1000f,
                Sim = Time.deltaTime * 1000f,
                CpuTiming = cpuTiming,
                CpuClock = cpuClock,
                Full = players.Count > 0 && active == players.Count && !_episode.CountingDown,
                Focused = Application.isFocused,
            });
        }

        private void Finish()
        {
            _done = true;
            RestoreBackground();
            string json = JsonUtility.ToJson(Build());
            Debug.Log("[webperf] " + json);
#if UNITY_WEBGL && !UNITY_EDITOR
            StartCoroutine(Post(json));
#endif
        }

        private PerfReport Build()
        {
            int withTiming = 0;
            foreach (var s in _samples) if (s.CpuTiming > 0f) withTiming++;
            bool useTiming = withTiming * 2 >= _samples.Count && withTiming > 0;

            var all = new List<float>();
            var allCpu = new List<float>();
            var full = new List<float>();
            var fullCpu = new List<float>();
            double sim = 0, real = 0, simFull = 0, realFull = 0;
            int focused = 0;
            foreach (var s in _samples)
            {
                float cpu = useTiming ? s.CpuTiming : s.CpuClock;
                all.Add(s.Real);
                allCpu.Add(cpu);
                sim += s.Sim;
                real += s.Real;
                if (s.Focused) focused++;
                if (!s.Full) continue;
                full.Add(s.Real);
                fullCpu.Add(cpu);
                simFull += s.Sim;
                realFull += s.Real;
            }

            return new PerfReport
            {
                mode = _s.Mode.ToString(),
                level = _s.Level,
                seed = _s.Seed,
                platform = Application.platform.ToString(),
                unity = Application.unityVersion,
                cpuSource = useTiming ? "FrameTimingManager" : "Stopwatch",
                probeSeconds = _s.ProbeSeconds,
                warmupSeconds = WarmupSeconds,
                players = _episode.Players.Count,
                maxActive = _maxActive,
                vSyncCount = QualitySettings.vSyncCount,
                targetFrameRate = Application.targetFrameRate,
                width = Screen.width,
                height = Screen.height,
                refreshHz = (float)Screen.currentResolution.refreshRateRatio.value,
                focusShare = _samples.Count > 0 ? (float)focused / _samples.Count : 0f,
                simReal = real > 0 ? (float)(sim / real) : 0f,
                simRealFull = realFull > 0 ? (float)(simFull / realFull) : 0f,
                all = Summarize(all, allCpu),
                full = Summarize(full, fullCpu),
            };
        }

        /// <summary>Nearest-rank percentile (0..1) of an ascending list; 0 when empty.</summary>
        public static float Percentile(List<float> sorted, double p)
        {
            if (sorted.Count == 0) return 0f;
            int rank = (int)Math.Ceiling(p * sorted.Count) - 1;
            return sorted[Math.Clamp(rank, 0, sorted.Count - 1)];
        }

        /// <summary>Statistics of frame intervals (ms) and the matching main-thread CPU times (ms), index for index.</summary>
        public static FrameStats Summarize(List<float> frameMs, List<float> cpuMs)
        {
            var dt = new List<float>(frameMs);
            var cpu = new List<float>(cpuMs);
            dt.Sort();
            cpu.Sort();
            int slow = 0;
            foreach (float v in dt) if (v > SlowFrameMs) slow++;
            return new FrameStats
            {
                frames = dt.Count,
                p50 = Round(Percentile(dt, 0.50)),
                p95 = Round(Percentile(dt, 0.95)),
                p99 = Round(Percentile(dt, 0.99)),
                max = dt.Count > 0 ? Round(dt[dt.Count - 1]) : 0f,
                over33Share = dt.Count > 0 ? (float)slow / dt.Count : 0f,
                cpuP50 = Round(Percentile(cpu, 0.50)),
                cpuP95 = Round(Percentile(cpu, 0.95)),
            };
        }

        private static float Round(float v) => Mathf.Round(v * 100f) / 100f;

        // `<origin>/perf` of the page that loaded the build, or null when it was not served over http(s).
        private static string PerfUrl()
        {
            string page = Application.absoluteURL;
            if (!Uri.TryCreate(page, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return null;
            return uri.GetLeftPart(UriPartial.Authority) + "/perf";
        }

        private IEnumerator Post(string json)
        {
            string url = PerfUrl();
            if (url == null) yield break;
            using var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(json)),
                downloadHandler = new DownloadHandlerBuffer(),
            };
            request.SetRequestHeader("Content-Type", "application/json");
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success) Debug.LogWarning($"[webperf] POST {url} failed: {request.error}");
        }
    }
}
