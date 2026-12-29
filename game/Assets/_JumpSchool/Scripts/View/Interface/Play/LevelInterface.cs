using System.Linq;
using JumpSchool.Model;
using PrimeTween;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JumpSchool.View.Interface
{
    /// <summary>
    /// Everything in front of a level: time, rope, level name, countdown, pause and result. It adds itself to every scene that is played,
    /// so a level needs no wiring. The study plays without it.
    /// </summary>
    public class LevelInterface : MonoBehaviour
    {
        private const string Prefab = "Interface/LevelInterface";
        private const float ResultDelay = 0.6f;

        [SerializeField] private TMP_Text _time;
        [SerializeField] private Label _level, _changes;
        [SerializeField] private RectTransform _you;
        [SerializeField] private Vector3 _aboveHead = new(0, 0.8f, 0);
        [SerializeField] private GameObject _hud;
        [SerializeField] private Rope _rope;
        [SerializeField] private Tally _tally;
        [SerializeField] private Countdown _countdown;
        [SerializeField] private PageBook _book;
        [SerializeField] private PausePage _pausePage;
        [SerializeField] private ResultPage _resultPage;
        private EpisodeManager _episode;
        private EpisodeManager.Player _person;
        private LevelEditHost _changer;
        private Camera _camera;
        private bool _over;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Application.isBatchMode && !Application.isEditor) return;
            SceneManager.sceneLoaded -= InstallIn; // statics survive in the editor, so never subscribe twice
            SceneManager.sceneLoaded += InstallIn;
            InstallIn(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        private static void InstallIn(Scene scene, LoadSceneMode mode)
        {
            var episode = FindAnyObjectByType<EpisodeManager>();
            if (episode == null || episode.Players.Count == 0 || SessionSettings.Current.Mode == GameMode.Study) return;
            var page = Instantiate(Resources.Load<LevelInterface>(Prefab));
            page.name = nameof(LevelInterface);
            page.Bind(episode);
        }

        private void Bind(EpisodeManager episode)
        {
            _episode = episode;
            _camera = Camera.main;
            _person = episode.Players.FirstOrDefault(player => player.Brain == BrainType.Human);
            _changer = FindAnyObjectByType<LevelEditHost>();
            _rope.Bind(episode);
            _countdown.Bind(episode);
            _changes.gameObject.SetActive(_changer != null);
            _you.gameObject.SetActive(_person != null);
            bool watching = SessionSettings.Current.Mode == GameMode.Watch;
            _tally.gameObject.SetActive(watching);
            if (watching) _tally.Bind(episode);
            episode.PlayerResolved += OnResolved;
            episode.Respawned += ShowLevel;
            GamePause.Changed += OnPause;
            ShowLevel();
        }

        private void OnDestroy() => GamePause.Changed -= OnPause;

        private void ShowLevel()
        {
            string name = _episode.LevelName;
            if (name.StartsWith("gen:")) _level.Show("level.new", name["gen:".Length..].TrimEnd('m')); // m: mirrored
            else _level.Show("level.made", SceneFlow.Levels.ToList().IndexOf(name) + 1);
        }

        private void LateUpdate()
        {
            if (_over) return;
            _time.text = Words.Seconds(_episode.Elapsed);
            if (_changer != null) _changes.Show("changes", _changer.Editor.Remaining);
            if (_person != null) _you.position = RectTransformUtility.WorldToScreenPoint(_camera, _person.Motor.transform.position + _aboveHead);
        }

        private void OnPause(bool paused)
        {
            if (_over) return;
            if (paused) _book.Open(_pausePage);
            else _book.CloseAll();
        }

        /// <summary>The race ends with the person. The order is taken at once, because the episode can start again in the same step.</summary>
        private void OnResolved(EpisodeManager.Player player)
        {
            if (player != _person || _over) return;
            _over = true;
            _resultPage.Prepare(RaceResult.Of(_episode.Players));
            GamePause.Set(true, userCanToggle: false);
            Tween.Delay(ResultDelay, OpenResult, useUnscaledTime: true);
        }

        private void OpenResult()
        {
            _hud.SetActive(false);
            _book.Open(_resultPage);
        }
    }
}
