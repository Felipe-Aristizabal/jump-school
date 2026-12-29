using System.Collections.Generic;
using JumpSchool.Model;
using UnityEngine;
using UnityEngine.UI;

namespace JumpSchool.View.Interface
{
    /// <summary>The race as a rope between the start and the flag. Each head shows how much of the way its player has done.</summary>
    public class Rope : MonoBehaviour
    {
        [SerializeField] private RectTransform _line;
        [SerializeField] private Image _headPrefab;
        [SerializeField] private Cast _cast;
        [Tooltip("A player that is out of the race")] [SerializeField] private Color _outColor = new(1, 1, 1, 0.4f);
        [SerializeField] private float _smoothTime = 0.15f;
        private readonly List<Head> _heads = new();

        private class Head
        {
            public EpisodeManager.Player Player;
            public Image Image;
            public float Start, X, Speed;
        }

        public void Bind(EpisodeManager episode)
        {
            foreach (var player in episode.Players)
            {
                var image = Instantiate(_headPrefab, _line);
                image.sprite = _cast.Of(player).Idle;
                image.SetNativeSize();
                _heads.Add(new Head { Player = player, Image = image });
            }
            // The first player is the person, and its head has to be in front of the others.
            if (_heads.Count > 0) _heads[0].Image.transform.SetAsLastSibling();
            episode.Respawned += Restart;
            Restart();
        }

        private void Restart()
        {
            foreach (var head in _heads) (head.Start, head.X) = (Mathf.Max(1, head.Player.Distance), 0);
        }

        private void LateUpdate()
        {
            foreach (var head in _heads)
            {
                bool home = head.Player.Outcome == PlayerOutcome.Finished;
                bool gone = head.Player.Outcome is PlayerOutcome.Dead or PlayerOutcome.TimedOut;
                float done = home ? 1 : Mathf.Clamp01(1 - head.Player.Distance / head.Start);
                head.X = Mathf.SmoothDamp(head.X, done, ref head.Speed, _smoothTime);
                head.Image.rectTransform.anchoredPosition = new Vector2(head.X * _line.rect.width, 0);
                head.Image.color = gone ? _outColor : Color.white;
            }
        }
    }
}
