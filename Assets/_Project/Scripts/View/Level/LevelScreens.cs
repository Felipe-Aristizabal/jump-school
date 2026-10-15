using RLPlatform.Model;
using UnityEngine;
using UnityEngine.UIElements;

namespace RLPlatform.View
{
    /// <summary>A part of the in-level UI that updates every frame (HUD, countdown) or reacts to events (pause, results).</summary>
    public interface ILevelScreen
    {
        void Tick(HudContext c);
    }

    /// <summary>The big 3 · 2 · 1 · GO! over the level while every player's input is locked, with a beep per number.</summary>
    public sealed class CountdownScreen : ILevelScreen
    {
        private const float GoShownFor = 0.7f;
        private readonly Label _label;
        private int _lastShown = -1;
        private float _goLeft;

        public CountdownScreen(VisualElement root) => _label = root.Q<Label>("countdown");

        public void Tick(HudContext c)
        {
            // The results card holds the pause. When the human is the last to resolve, the episode has already reset (and started
            // its countdown) in that same fixed step, but nothing runs behind the card: no number and no beep over it.
            if (GamePause.Paused && !GamePause.UserCanToggle)
            {
                _label.AddToClassList("hidden");
                return;
            }
            if (c.Episode.CountingDown)
            {
                int n = Mathf.CeilToInt(c.Episode.CountdownLeft);
                if (n != _lastShown)
                {
                    _lastShown = n;
                    Show(n.ToString());
                    Sfx.Play(SoundBank.Pick(SoundBank.Shared?.UiMove), 0.8f, 0);
                }
                _goLeft = GoShownFor;
                return;
            }
            if (_lastShown > 0) // the countdown just ended
            {
                _lastShown = 0;
                Show("GO!");
                Sfx.Play(SoundBank.Pick(SoundBank.Shared?.UiConfirm), 0.9f, 0);
            }
            if (_goLeft > 0 && (_goLeft -= Time.unscaledDeltaTime) <= 0)
            {
                _label.AddToClassList("hidden");
                _lastShown = -1;
            }
        }

        private void Show(string text)
        {
            _label.text = text;
            _label.RemoveFromClassList("hidden");
            // Restart the pop animation (USS transition on scale).
            _label.RemoveFromClassList("countdown--pop");
            _label.schedule.Execute(() => _label.AddToClassList("countdown--pop"));
        }
    }

    /// <summary>The pause card (Resume / Restart / Menu), shown while the player paused the game.</summary>
    public sealed class PauseScreen : ILevelScreen
    {
        private readonly VisualElement _card;

        public PauseScreen(VisualElement root)
        {
            _card = root.Q("pauseScreen");
            root.Q<Button>("resumeButton").clicked += () => GamePause.Set(false);
            root.Q<Button>("restartButton").clicked += SceneFlow.Retry;
            root.Q<Button>("pauseMenuButton").clicked += SceneFlow.ToMenu;
            // On the panel root, not the card: it fires whatever holds focus. Pad B / Esc through the UI resumes; Esc also reaches
            // PauseControl, and TryToggle lets only the first of the two act in a frame.
            root.RegisterCallback<NavigationCancelEvent>(_ => GamePause.TryToggle(false));
            GamePause.Changed += OnChanged;
        }

        public void Dispose() => GamePause.Changed -= OnChanged;

        private void OnChanged(bool paused)
        {
            if (!GamePause.UserCanToggle) return; // the results screen holds the pause, not the player
            _card.EnableInClassList("hidden", !paused);
            if (paused) _card.Q<Button>("resumeButton").Focus();
        }

        public void Tick(HudContext c) { }
    }

    /// <summary>
    /// Race results: captured the moment the human reaches the flag or runs out of time (before an episode reset can
    /// wipe the outcome), shown on the next frame, with the level frozen behind it.
    /// </summary>
    public sealed class ResultsScreen : ILevelScreen
    {
        private readonly VisualElement _card;
        private readonly Label _title, _time, _deaths, _place, _agents;
        private readonly EpisodeManager _episode;
        private RaceResult? _pending;
        private bool _shown;

        public ResultsScreen(VisualElement root, EpisodeManager episode)
        {
            _card = root.Q("resultsScreen");
            _title = root.Q<Label>("resultsTitle");
            _time = root.Q<Label>("resultsTime");
            _deaths = root.Q<Label>("resultsDeaths");
            _place = root.Q<Label>("resultsPlace");
            _agents = root.Q<Label>("resultsAgents");
            root.Q<Button>("retryButton").clicked += SceneFlow.Retry;
            root.Q<Button>("nextButton").clicked += SceneFlow.Next;
            root.Q<Button>("resultsMenuButton").clicked += SceneFlow.ToMenu;
            root.RegisterCallback<NavigationCancelEvent>(_ => { if (_shown) SceneFlow.ToMenu(); }); // B / Esc = Back: the main menu (on the root: no focus needed)
            _episode = episode;
            _episode.PlayerResolved += OnResolved;
        }

        public void Dispose() => _episode.PlayerResolved -= OnResolved;

        private void OnResolved(EpisodeManager.Player p)
        {
            if (_shown || _pending != null || p.Brain != BrainType.Human) return;
            _pending = RaceResult.For(p, _episode.Players);
            GamePause.Set(true, userCanToggle: false);
        }

        public void Tick(HudContext c)
        {
            if (_shown || _pending is not { } r) return;
            _shown = true;
            _title.text = !r.Finished ? "Out of time" : r.Place == 1 ? "You win!" : $"Place {r.Place} of {r.Racers}";
            _time.text = r.Finished ? TimeWidget.Clock(r.Time) : "-";
            _deaths.text = r.Deaths.ToString();
            _place.text = $"{r.Place} / {r.Racers}";
            _agents.text = $"{r.AgentsHome} / {r.Racers - 1}";
            _card.RemoveFromClassList("hidden");
            _card.Q<Button>("retryButton").Focus();
            if (r.Finished && r.Place == 1) Sfx.Play(SoundBank.Pick(SoundBank.Shared?.Finish), 0.9f, 0);
        }
    }

    /// <summary>
    /// How to play, in one static line naming keyboard and pad: over the level during the countdown (only with a human) and on the pause card.
    /// Without a human (Watch, Lab) the pause card only says how to resume. The level line stays up for the whole countdown and a bit after GO.
    /// </summary>
    public sealed class ControlsHint : ILevelScreen
    {
        public const string PlayText = "Reach the flag. Move: arrows / A D. Jump: Space / W / Up (hold = higher). Pause: Esc. Pad: stick, A, Start";
        public const string PausedText = "Resume: Esc / Start. Move: arrows / A D. Jump: Space / W / Up (hold = higher). Pad: stick, A";
        public const string WatchText = "Resume: Esc / Start";
        private const float AfterGoSeconds = 2f;
        private readonly Label _levelHint;
        private readonly bool _hasHuman;
        private float _left; // real seconds the line stays after the countdown ends

        public ControlsHint(VisualElement root, bool hasHuman)
        {
            _hasHuman = hasHuman;
            _levelHint = root.Q<Label>("controlsHint");
            _levelHint.text = PlayText;
            root.Q<Label>("pauseHint").text = hasHuman ? PausedText : WatchText;
        }

        public void Tick(HudContext c)
        {
            bool resultsHold = GamePause.Paused && !GamePause.UserCanToggle;
            if (c.Episode.CountingDown) _left = AfterGoSeconds;
            else if (_left > 0) _left -= Time.unscaledDeltaTime;
            _levelHint.EnableInClassList("hidden", !_hasHuman || _left <= 0 || resultsHold);
        }
    }

    /// <summary>The stat bar along the top: the widgets the mode asks for.</summary>
    public sealed class HudBar : ILevelScreen
    {
        private readonly IHudWidget[] _widgets;

        public HudBar(VisualElement root, System.Collections.Generic.IEnumerable<IHudWidget> widgets)
        {
            var bar = root.Q("hudStats");
            _widgets = System.Linq.Enumerable.ToArray(widgets);
            foreach (var w in _widgets) bar.Add(w.Element);
        }

        public void Tick(HudContext c)
        {
            if (GamePause.Paused) return; // frozen behind pause and results (a Race reset behind the card would show zeros)
            foreach (var w in _widgets) w.Refresh(c);
        }
    }
}
