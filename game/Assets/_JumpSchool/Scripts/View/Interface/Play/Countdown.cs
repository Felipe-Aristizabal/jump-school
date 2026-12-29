using JumpSchool.Model;
using PrimeTween;
using UnityEngine;

namespace JumpSchool.View.Interface
{
    /// <summary>3, 2, 1, Go! in the middle of the level, with a sound for each number. The keys are shown below until a moment after the start.</summary>
    public class Countdown : MonoBehaviour
    {
        private const float GoTime = 0.7f, KeysTime = 2.5f;

        [SerializeField] private Label _number;
        [SerializeField] private GameObject _keys;
        private EpisodeManager _episode;
        private int _shown;
        private float _sinceStart;

        public void Bind(EpisodeManager episode)
        {
            _episode = episode;
            _sinceStart = KeysTime;
        }

        private void Update()
        {
            bool counting = _episode.CountingDown;
            _sinceStart = counting ? 0 : _sinceStart + Time.deltaTime;
            _number.gameObject.SetActive(counting || _sinceStart < GoTime);
            _keys.SetActive(counting || _sinceStart < KeysTime);

            int number = counting ? Mathf.CeilToInt(_episode.CountdownLeft) : 0;
            if (number != _shown)
            {
                _shown = number;
                if (number > 0) _number.Show("number", number);
                else _number.Show("go");
                Tween.StopAll(_number.transform);
                Tween.Scale(_number.transform, 1.6f, 1f, 0.25f, Ease.OutQuad);
                Sfx.Play(SoundBank.Pick(number > 0 ? SoundBank.Shared?.UiMove : SoundBank.Shared?.UiConfirm), 0.9f, 0);
            }
        }
    }
}
