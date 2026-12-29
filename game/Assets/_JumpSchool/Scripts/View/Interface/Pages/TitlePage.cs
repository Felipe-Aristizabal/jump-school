using System;
using JumpSchool.Model;
using UnityEngine;

namespace JumpSchool.View.Interface
{
    /// <summary>The first page: a level with three signs. The player's character runs to the sign that is selected.</summary>
    public class TitlePage : Page
    {
        [Serializable]
        private struct ModeSign
        {
            public GameMode Mode;
            public Sign Sign;
        }

        [SerializeField] private ModeSign[] _modes;
        [SerializeField] private Label _hint;
        [SerializeField] private Racer _you;
        [SerializeField] private Cast _cast;
        [Tooltip("Where the character stands, measured from the middle of a sign")] [SerializeField] private float _standBeside = -96;
        [SerializeField] private Sign _language, _settings, _report, _credits, _quit;
        [SerializeField] private LevelPage _levelPage;
        [SerializeField] private Page _settingsPage, _reportPage, _creditsPage;

        protected override void OnBind()
        {
            _you.Show(_cast.You);
            foreach (var mode in _modes)
            {
                mode.Sign.Selected += () => Visit(mode);
                mode.Sign.Pressed += () =>
                {
                    _levelPage.Mode = mode.Mode;
                    Book.Open(_levelPage);
                };
            }
            _language.Pressed += () => Words.Speak(Words.Other);
            _settings.Pressed += () => Book.Open(_settingsPage);
            _report.Pressed += () => Book.Open(_reportPage);
            _credits.Pressed += () => Book.Open(_creditsPage);
            _quit.gameObject.SetActive(!AppSettings.IsWeb);
            _quit.Pressed += Quit;
        }

        private void Visit(ModeSign mode)
        {
            _hint.Show($"hint.{mode.Mode}".ToLowerInvariant());
            _you.RunTo(((RectTransform)mode.Sign.transform).anchoredPosition.x + _standBeside);
        }

        public override void Cancel() { } // there is no page before this one

        private static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
