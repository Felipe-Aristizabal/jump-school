using System.Collections.Generic;
using System.Linq;
using JumpSchool.Model;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JumpSchool.View.Interface
{
    /// <summary>In Watch: how many of the levels so far each pupil has won.</summary>
    public class Tally : MonoBehaviour
    {
        [SerializeField] private Image[] _heads;
        [SerializeField] private TMP_Text[] _wins;
        [SerializeField] private Label _levels;
        [SerializeField] private Cast _cast;
        private readonly Dictionary<EpisodeManager.Player, int> _count = new();
        private EpisodeManager _episode;

        public void Bind(EpisodeManager episode)
        {
            _episode = episode;
            for (int i = 0; i < _heads.Length; i++)
            {
                _heads[i].sprite = _cast.Of(episode.Players[i]).Idle;
                _heads[i].SetNativeSize();
            }
            episode.PlayerResolved += player =>
            {
                if (player.Outcome != PlayerOutcome.Finished) return;
                _count[player] = _count.GetValueOrDefault(player) + 1;
                Write();
            };
            episode.Respawned += Write;
            Write();
        }

        private void Write()
        {
            for (int i = 0; i < _wins.Length; i++) _wins[i].text = _count.GetValueOrDefault(_episode.Players[i]).ToString();
            _levels.Show("tally", _episode.Episode + 1);
        }
    }
}
