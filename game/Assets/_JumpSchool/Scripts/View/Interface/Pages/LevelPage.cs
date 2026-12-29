using System;
using JumpSchool.Model;
using UnityEngine;

namespace JumpSchool.View.Interface
{
    /// <summary>Where to play: a new level, or one of the hand-made ones. The three boards say how hard a new level is.</summary>
    public class LevelPage : Page
    {
        [SerializeField] private Label _title, _hint;
        [SerializeField] private Sign _newLevel;
        [Tooltip("One per hand-made level, in the same order")] [SerializeField] private Sign[] _levels;
        [Tooltip("Easy, Medium, Hard")] [SerializeField] private Sign[] _challenges;
        [SerializeField] private Racer _you;
        [SerializeField] private Cast _cast;
        [SerializeField] private float _standBesideSign = -96, _standBesideBlock = 0;

        public GameMode Mode { get; set; } = GameMode.Race;

        protected override void OnBind()
        {
            _you.Show(_cast.You);
            _newLevel.Selected += () => Visit(_newLevel, _standBesideSign, "hint.new");
            _newLevel.Pressed += () => SceneFlow.Play(Mode, null);
            for (int i = 0; i < _levels.Length; i++)
            {
                var (sign, level) = (_levels[i], SceneFlow.Levels[i]);
                sign.Selected += () => Visit(sign, _standBesideBlock, "hint.made");
                sign.Pressed += () => SceneFlow.Play(Mode, level);
            }
            for (int i = 0; i < _challenges.Length; i++)
            {
                var challenge = (Challenge)i;
                _challenges[i].Pressed += () => Pick(challenge);
                _challenges[i].Selected += () => _hint.Show(Mode == GameMode.Versus ? "hint.challenge.versus" : "hint.challenge");
            }
        }

        protected override void OnOpen()
        {
            _title.Show($"mode.{Mode}".ToLowerInvariant());
            Pick(SessionSettings.Current.Challenge);
        }

        private void Pick(Challenge challenge)
        {
            SessionSettings.Current.Challenge = challenge;
            for (int i = 0; i < _challenges.Length; i++) _challenges[i].Chosen = i == (int)challenge;
        }

        private void Visit(Sign sign, float beside, string hint)
        {
            _hint.Show(hint);
            _you.RunTo(((RectTransform)sign.transform).anchoredPosition.x + beside);
        }
    }
}
