using System.Collections.Generic;
using System.Linq;
using JumpSchool.Model;
using UnityEngine;

namespace JumpSchool.View.Interface
{
    /// <summary>The end of a race: everybody in order of arrival, the first four on towers. The player's tower is golden.</summary>
    public class ResultPage : Page
    {
        private const int HighestTower = 4; // blocks
        private const float Spacing = 264;

        [SerializeField] private Label _title;
        [Tooltip("From the first place to the last one")] [SerializeField] private Tower[] _towers;
        [SerializeField] private Cast _cast;
        [SerializeField] private Sign _menu, _again, _next;
        private IReadOnlyList<RacePlace> _places;

        protected override void OnBind()
        {
            _menu.Pressed += SceneFlow.ToMenu;
            _again.Pressed += SceneFlow.Again;
            _next.Pressed += SceneFlow.Next;
        }

        public void Prepare(IReadOnlyList<RacePlace> places) => _places = places;

        public override void Cancel() => SceneFlow.ToMenu();

        protected override void OnOpen()
        {
            int mine = _places.First(IsPerson).Place;
            _title.Show(mine > 0 ? $"place.{mine}" : "place.none");
            for (int i = 0; i < _towers.Length; i++)
            {
                _towers[i].gameObject.SetActive(i < _places.Count);
                if (i >= _places.Count) continue;
                var place = _places[i];
                var tower = (RectTransform)_towers[i].transform;
                tower.anchoredPosition = new Vector2((i - (_places.Count - 1) / 2f) * Spacing, tower.anchoredPosition.y);
                _towers[i].Show(_cast.Of(place.Player), Outcome(place), place.Place, IsPerson(place));
                _towers[i].Grow(place.Place == 0 ? 0 : Mathf.Max(0, HighestTower + 1 - place.Place), 0.1f * (_places.Count - i));
            }
            if (mine == 1) Sfx.Play(SoundBank.Pick(SoundBank.Shared?.Finish), 0.9f, 0);
        }

        private static bool IsPerson(RacePlace place) => place.Player.Brain == BrainType.Human;

        private static string Outcome(RacePlace place) => place.Outcome switch
        {
            PlayerOutcome.Finished => Words.Get("seconds", Words.Seconds(place.Time)),
            PlayerOutcome.Dead => Words.Get("outcome.fell"),
            PlayerOutcome.TimedOut => Words.Get("outcome.late"),
            _ => Words.Get("outcome.running"),
        };
    }
}
