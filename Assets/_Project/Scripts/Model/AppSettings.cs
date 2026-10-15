using System;
using System.Linq;
using UnityEngine;

namespace RLPlatform.Model
{
    /// <summary>Display/audio preferences (the Settings screen). Persisted in PlayerPrefs, applied at startup.</summary>
    [Serializable]
    public class AppSettings
    {
        public bool Fullscreen = true;
        public string Resolution = ""; // "WxH", empty = current
        public bool VSync = true;
        public bool ShowFps;      // frame-rate readout in the level HUD
        public float MasterVolume = 1f;

        private const string PrefsKey = "RLPlatform.App";
        private static AppSettings _current;

        public static AppSettings Current => _current ??= Load();

        public static string[] ResolutionChoices =>
            Screen.resolutions.Select(r => $"{r.width}x{r.height}").Distinct().Reverse().ToArray();

        private static AppSettings Load()
        {
            var json = PlayerPrefs.GetString(PrefsKey, "");
            var settings = string.IsNullOrEmpty(json) ? new AppSettings() : JsonUtility.FromJson<AppSettings>(json);
            if (string.IsNullOrEmpty(settings.Resolution))
                settings.Resolution = $"{Screen.currentResolution.width}x{Screen.currentResolution.height}";
            return settings;
        }

        public void Save() => PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(this));

        /// <summary>The browser build: no window to resize, no quit, and the page owns VSync (the Settings screen hides those).</summary>
        public static bool IsWeb => Application.platform == RuntimePlatform.WebGLPlayer;

        public void Apply()
        {
            if (!IsWeb) // in a browser the page's own fullscreen button owns the screen; a request without a user gesture only desyncs the toggle
            {
                var mode = Fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
                var size = Resolution.Split('x');
                if (size.Length == 2 && int.TryParse(size[0], out var w) && int.TryParse(size[1], out var h))
                    Screen.SetResolution(w, h, mode);
                else
                    Screen.fullScreenMode = mode;
            }
#if !UNITY_EDITOR // in the Editor this would write into the project's QualitySettings
            if (!IsWeb) QualitySettings.vSyncCount = VSync ? 1 : 0;
#endif
            AudioListener.volume = MasterVolume;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void ApplyOnStartup()
        {
            if (Application.isBatchMode) return; // training builds: no VSync cap, no window
            Current.Apply();
        }
    }
}
