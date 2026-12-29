using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace JumpSchool.View.Interface
{
    /// <summary>The texts of the game in the chosen language. They come from the string table "Interface".</summary>
    public static class Words
    {
        public const string Table = "Interface";
        private static StringTable _table;

        /// <summary>The language is ready, at the start and after each change.</summary>
        public static event Action Changed;

        /// <summary>The first language has arrived. In a browser that takes a moment.</summary>
        public static bool Ready { get; private set; }

        /// <summary>For numbers: 12.4 in English, 12,4 in Spanish.</summary>
        public static CultureInfo Culture => LocalizationSettings.SelectedLocale?.Identifier.CultureInfo ?? CultureInfo.InvariantCulture;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Start()
        {
            if (Application.isBatchMode && !Application.isEditor) return; // training has no interface
            _table = null;
            Ready = false;
            LocalizationSettings.SelectedLocaleChanged -= Load; // statics survive in the editor, so never subscribe twice
            LocalizationSettings.SelectedLocaleChanged += Load;
            LocalizationSettings.InitializationOperation.Completed += _ => Load(LocalizationSettings.SelectedLocale);
        }

        private static void Load(Locale locale)
        {
            if (locale == null) return;
            LocalizationSettings.StringDatabase.GetTableAsync(Table, locale).Completed += loading =>
            {
                _table = loading.Result;
                Ready = true;
                Changed?.Invoke();
            };
        }

        /// <returns>The text, or an empty string while the language is still loading.</returns>
        public static string Get(string key, params object[] values)
        {
            if (_table == null) return "";
            var entry = _table.GetEntry(key);
            if (entry != null) return values.Length == 0 ? entry.Value : string.Format(Culture, entry.Value, values);
            Debug.LogError($"[words] There is no text for '{key}'.");
            return key;
        }

        /// <summary>Seconds with one decimal, cut and not rounded, so that a time never looks better than it was.</summary>
        public static string Seconds(float seconds) => (Mathf.Floor(Mathf.Max(0, seconds) * 10) / 10).ToString("0.0", Culture);

        public static string Percent(float share) => Get("percent", Mathf.RoundToInt(share * 100));

        /// <summary>The next language of the game: with two languages, the other one.</summary>
        public static Locale Other
        {
            get
            {
                var all = LocalizationSettings.AvailableLocales.Locales;
                return all[(all.IndexOf(LocalizationSettings.SelectedLocale) + 1) % all.Count];
            }
        }

        public static void Speak(Locale locale) => LocalizationSettings.SelectedLocale = locale;
    }
}
