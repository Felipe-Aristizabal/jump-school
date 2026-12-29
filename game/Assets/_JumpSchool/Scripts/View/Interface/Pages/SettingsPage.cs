using JumpSchool.Model;
using UnityEngine;

namespace JumpSchool.View.Interface
{
    /// <summary>Sound, window and language. Every change is used and saved at once.</summary>
    public class SettingsPage : Page
    {
        [SerializeField] private BlockRow _music, _effects;
        [SerializeField] private Sign _window, _language;
        [Tooltip("The row that a browser does not need")] [SerializeField] private GameObject _windowRow;

        protected override void OnBind()
        {
            var settings = AppSettings.Current;
            _music.Changed += value => { settings.Music = value; settings.Apply(); };
            _effects.Changed += value => { settings.Effects = value; settings.Apply(); };
            _window.Pressed += () => { settings.Fullscreen = !settings.Fullscreen; settings.Apply(); ShowWindow(); };
            _language.Pressed += () => Words.Speak(Words.Other);
            _windowRow.SetActive(!AppSettings.IsWeb);
        }

        protected override void OnOpen()
        {
            _music.Show(AppSettings.Current.Music);
            _effects.Show(AppSettings.Current.Effects);
            ShowWindow();
        }

        private void ShowWindow() => _window.Label.Show(AppSettings.Current.Fullscreen ? "yes" : "no");
    }
}
