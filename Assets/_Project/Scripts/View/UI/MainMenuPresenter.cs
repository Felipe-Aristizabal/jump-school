using System.Collections.Generic;
using System.Linq;
using RLPlatform.Model;
using UnityEngine;
using UnityEngine.UIElements;

#pragma warning disable CS0618 // MastermindMode.Scripted is [Obsolete] on purpose: hidden from the dropdown, still handled here

namespace RLPlatform.View
{
    /// <summary>
    /// Presenter (MVVM view model) for MainMenu.uxml: title → main → mode select → level select (Race, Watch) or Lab → level.
    /// Field values are bound in the UXML to SessionSettings / AppSettings; modes come from <see cref="GameModes"/>.
    /// </summary>
    [RequireComponent(typeof(PanelRenderer))]
    public class MainMenuPresenter : MonoBehaviour
    {
        private const string NoPolicy = ""; // SessionSettings.Policy for "no model": RL agents take the keyboard
        private const string FirstScreen = "titleScreen";
        private const long TitleKeyDelayMs = 50; // key/submit leave the title this much later, so the same press can't also click Play
        private static bool _pastTitle; // the title shows once per run; coming back from a level lands on the main screen
        private VisualElement _root;
        private string _screen;
        private readonly Stack<string> _history = new();

        private void OnEnable() => GetComponent<PanelRenderer>().RegisterUIReloadCallback(OnUIReload);
        private void OnDisable() => GetComponent<PanelRenderer>().UnregisterUIReloadCallback(OnUIReload);

        private void OnUIReload(PanelRenderer panelRenderer, VisualElement root, int version)
        {
            GamePause.Clear();
            Time.timeScale = 1f;
            _root = root;
            _history.Clear();
            var session = SessionSettings.Current;

            root.Q("setupScreen").dataSource = session;
            root.Q("levelScreen").dataSource = session;
            root.Q("settingsScreen").dataSource = AppSettings.Current;

            var levels = SceneFlow.Levels();
            root.Q<DropdownField>("levelField").choices = levels;
            if (!levels.Contains(session.Level) && levels.Count > 0) session.Level = levels[0];
            var policyField = root.Q<DropdownField>("policyField");
            policyField.choices = PolicyCatalogs.Current.Ids.Prepend(NoPolicy).ToList();
            policyField.formatListItemCallback = policyField.formatSelectedValueCallback = id => id == NoPolicy ? "None (keyboard)" : id;
            root.Q<DropdownField>("resolutionField").choices = AppSettings.ResolutionChoices.ToList();
            if (session.Mastermind == MastermindMode.Scripted) session.Mastermind = MastermindMode.Off; // unbuilt: not in the dropdown, so a saved one must not linger
            if (AppSettings.IsWeb) HideWebOnly(root);

            // "Press any key": any click, key or pad submit leaves the title, whatever holds focus (the browser only focuses the canvas after a first click).
            var title = root.Q("titleScreen");
            title.focusable = true;
            root.Q<Button>("pressStartButton").clicked += LeaveTitle;
            title.RegisterCallback<PointerDownEvent>(_ => LeaveTitle());
            // Keys and submit leave one tick later: the same press also produces a Submit for whatever gets focus next, and it must not click Play.
            root.RegisterCallback<KeyDownEvent>(_ => LeaveTitleSoon(root), TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationSubmitEvent>(_ => LeaveTitleSoon(root), TrickleDown.TrickleDown);
            root.Q<Button>("playButton").clicked += () => Go("modeScreen");
            root.Q<Button>("settingsButton").clicked += () => Go("settingsScreen");
            root.Q<Button>("quitButton").clicked += Quit;
            root.Query<Button>(className: "back-button").ForEach(b => b.clicked += Back);
            root.Q<Button>("resetButton").clicked += session.ResetToDefaults;
            root.Q<Button>("startButton").clicked += StartLab;
            root.Q<Button>("randomLevelButton").clicked += StartRandomLevel;
            root.RegisterCallback<NavigationCancelEvent>(_ => Back());

            ModeSelectList.Build(root.Q("modeList"), PickMode);
            LevelSelectList.Build(root.Q("levelList"), StartLevel);
            UiSounds.Attach(root);

            Show(_pastTitle ? "mainScreen" : FirstScreen);
            if (!_pastTitle) Blink(root.Q("pressStartButton"));
        }

        private void LeaveTitleSoon(VisualElement root)
        {
            if (_screen == FirstScreen) root.schedule.Execute(LeaveTitle).ExecuteLater(TitleKeyDelayMs);
        }

        private void LeaveTitle()
        {
            if (_screen == FirstScreen) Go("mainScreen", remember: false);
        }

        // Controls that do nothing in a browser tab: Quit, window resolution, VSync, Fullscreen (the page's own button owns it). Hidden in code so the UXML stays as authored.
        private static void HideWebOnly(VisualElement root)
        {
            root.Q("quitButton").AddToClassList("hidden");
            root.Q("resolutionField").AddToClassList("hidden");
            root.Query<Toggle>().Where(t => t.label == "VSync" || t.label == "Fullscreen").ForEach(t => { t.AddToClassList("hidden"); t.RemoveFromClassList("initial-focus"); });
            root.Query<Toggle>().Where(t => t.label == "Show FPS in levels").ForEach(t => t.AddToClassList("initial-focus")); // the first toggle left on the web
        }

        private void PickMode(IGameModeDefinition mode)
        {
            var s = SessionSettings.Current;
            mode.Configure(s);
            s.Save();
            if (mode.Mode == GameMode.Lab) Go("setupScreen");
            else
            {
                _root.Q<Label>("levelScreenTitle").text = $"{mode.Title}: choose a level";
                _root.Q("versusDifficulty").EnableInClassList("hidden", mode.Mode != GameMode.Versus);
                Go("levelScreen");
            }
        }

        private void StartLevel(string level)
        {
            var s = SessionSettings.Current;
            s.Level = level;
            s.Levels = LevelSource.Scene;
            Launch();
        }

        // Generated levels reuse the first level's frame, art and camera.
        private void StartRandomLevel()
        {
            var s = SessionSettings.Current;
            s.Level = SceneFlow.Levels().FirstOrDefault() ?? s.Level;
            s.Levels = LevelSource.Generated;
            Launch();
        }

        private void StartLab()
        {
            var s = SessionSettings.Current;
            string error = s.Mastermind == MastermindMode.Scripted ? "The scripted Mastermind isn't built yet (paper baseline). Use Off or RL." : null;
            if (error == null && s.PlayerBrain == BrainType.ScriptedFSM && s.Levels == LevelSource.Generated) // reflex runner, no planner: finishes 0 of 24 generated levels
                error = "The scripted runner can't solve random levels: pick a scene level or the RL brain";
            _root.Q<Label>("setupError").text = error ?? "";
            if (error != null) return;
            s.Mode = GameMode.Lab;
            Launch();
        }

        private static void Launch()
        {
            var s = SessionSettings.Current;
            GameModes.Get(s.Mode).Configure(s); // again: options picked on the level screen (Versus difficulty) feed the preset
            s.Save();
            AppSettings.Current.Save();
            SceneFlow.Load(s.Level);
        }

        private void Go(string screen, bool remember = true)
        {
            if (remember && _screen != null) _history.Push(_screen);
            Show(screen);
        }

        private void Back()
        {
            if (_screen == FirstScreen || _history.Count == 0)
            {
                if (_screen != "mainScreen" && _screen != FirstScreen) Show("mainScreen");
                return;
            }
            Show(_history.Pop());
        }

        private void Show(string screen)
        {
            if (_screen == "settingsScreen") AppSettings.Current.Apply();
            SessionSettings.Current.Save();
            AppSettings.Current.Save();
            if (screen != FirstScreen) _pastTitle = true;

            _screen = screen;
            _root.Query(className: "screen").ForEach(s => s.EnableInClassList("hidden", s.name != screen));
            _root.Q<Label>("setupError").text = "";
            if (screen == FirstScreen) _root.Q(screen).Focus(); // focusable in C#: keys land on the title even before any click
            else (_root.Q(screen).Q(className: "initial-focus") ?? _root.Q(screen).Q<Button>())?.Focus(); // Lab opens on Start, Settings on its first toggle, not on Back
        }

        // "Press any key" pulses until the player leaves the title.
        private void Blink(VisualElement label) =>
            label.schedule.Execute(() => label.ToggleInClassList("press-start--dim")).Every(700).Until(() => _screen != FirstScreen);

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
