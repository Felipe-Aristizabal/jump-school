using System.Collections.Generic;
using System.Linq;
using RLPlatform.Model;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace RLPlatform.View
{
    /// <summary>
    /// The in-level UI (view model for InLevel.uxml): HUD bar, countdown, pause and, in Race, results.
    /// Installed at runtime into any scene with an EpisodeManager, so levels need no UI wiring; skipped in headless runs.
    /// </summary>
    [RequireComponent(typeof(PanelRenderer))]
    public class LevelUiPresenter : MonoBehaviour
    {
        private readonly List<ILevelScreen> _screens = new();
        private readonly HudContext _context = new();
        private PauseScreen _pause;
        private ResultsScreen _results;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            // Domain reload is off in the Editor: this runs again on every Play, so unsubscribe first or handlers pile up.
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            InstallInScene();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => InstallInScene();

        private static void InstallInScene()
        {
            if (Application.isBatchMode && !Application.isEditor) return;
            var bank = UiBank.Shared;
            var episode = FindAnyObjectByType<EpisodeManager>();
            if (bank == null || episode == null || FindAnyObjectByType<LevelUiPresenter>() != null) return;
            var go = new GameObject("LevelUI");
            go.SetActive(false); // configure the renderer before it builds the panel
            var panel = go.AddComponent<PanelRenderer>();
            panel.panelSettings = bank.PanelSettings;
            panel.visualTreeAsset = bank.LevelUi;
            go.AddComponent<LevelUiPresenter>()._context.Episode = episode;
            go.SetActive(true);
        }

        private void OnEnable() => GetComponent<PanelRenderer>().RegisterUIReloadCallback(Bind);
        private void OnDisable() => GetComponent<PanelRenderer>().UnregisterUIReloadCallback(Bind);
        private void OnDestroy() => Unbind();

        private void Unbind()
        {
            _pause?.Dispose();
            _results?.Dispose();
            _pause = null;
            _results = null;
        }

        private void Bind(PanelRenderer _, VisualElement root, int version)
        {
            Unbind();
            _screens.Clear();
            var c = _context;
            c.Session = SessionSettings.Current;
            c.Human = c.Episode.Players.FirstOrDefault(p => p.Brain == BrainType.Human);
            c.Episode.EpisodeEnded -= Count;
            c.Episode.EpisodeEnded += Count;

            _screens.Add(new HudBar(root, HudLayouts.For(c.Session.Mode, AppSettings.Current.ShowFps)));
            _screens.Add(new CountdownScreen(root));
            _screens.Add(new ControlsHint(root, c.Human != null));
            _screens.Add(_pause = new PauseScreen(root));
            if (c.Human != null && c.Session.Mode is GameMode.Race or GameMode.Versus) _screens.Add(_results = new ResultsScreen(root, c.Episode));
            UiSounds.Attach(root);
        }

        private void Count(EpisodeSummary s)
        {
            _context.EpisodesDone++;
            _context.AttemptsDone += s.Finished + s.Dead + s.TimedOut;
            _context.FinishesDone += s.Finished;
        }

        private void Update()
        {
            foreach (var s in _screens) s.Tick(_context);
        }
    }
}
