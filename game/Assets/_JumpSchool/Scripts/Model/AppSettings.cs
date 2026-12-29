using System;
using UnityEngine;

namespace JumpSchool.Model
{
    /// <summary>What the player sets once for the whole game: sound and window. Kept in PlayerPrefs. The language is kept by the localisation package.</summary>
    [Serializable]
    public class AppSettings
    {
        public const int LoudestVolume = 10;

        public int Music = 6;
        public int Effects = 8;
        public bool Fullscreen = true;

        private const string PrefsKey = "JumpSchool.App";
        private static AppSettings _current;

        public static AppSettings Current => _current ??= Load();

        /// <summary>Views that follow a setting while it changes, such as the music.</summary>
        public static event Action Changed;

        /// <summary>In a browser the page owns the window, and a game cannot close itself.</summary>
        public static bool IsWeb => Application.platform == RuntimePlatform.WebGLPlayer;

        private static AppSettings Load()
        {
            var settings = new AppSettings();
            string json = PlayerPrefs.GetString(PrefsKey, "");
            if (json != "") JsonUtility.FromJsonOverwrite(json, settings);
            return settings;
        }

        /// <summary>Uses and saves the settings after a change.</summary>
        public void Apply()
        {
            PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(this));
            ApplyWindow();
            Changed?.Invoke();
        }

        private void ApplyWindow()
        {
            if (IsWeb || Application.isEditor || Fullscreen == Screen.fullScreen) return;
            if (Fullscreen) Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);
            else Screen.SetResolution(Display.main.systemWidth * 2 / 3, Display.main.systemHeight * 2 / 3, FullScreenMode.Windowed);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void ApplyAtStart()
        {
            if (!Application.isBatchMode) Current.ApplyWindow();
        }
    }
}
