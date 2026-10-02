using System.Collections.Generic;
using System.IO;
using System.Linq;
using RLPlatform.Model;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace RLPlatform.View
{
    /// <summary>Presenter (MVVM view model) for MainMenu.uxml: screen navigation. Field values are bound in the UXML to SessionSettings / AppSettings.</summary>
    [RequireComponent(typeof(PanelRenderer))]
    public class MainMenuPresenter : MonoBehaviour
    {
        private const string NoPolicy = ""; // SessionSettings.Policy for "no model": RL agents take the keyboard
        private VisualElement _root;
        private string _screen;

        private void OnEnable() => GetComponent<PanelRenderer>().RegisterUIReloadCallback(OnUIReload);
        private void OnDisable() => GetComponent<PanelRenderer>().UnregisterUIReloadCallback(OnUIReload);

        private void OnUIReload(PanelRenderer panelRenderer, VisualElement root, int version)
        {
            Time.timeScale = 1f;
            _root = root;
            var session = SessionSettings.Current;

            root.Q("setupScreen").dataSource = session;
            root.Q("settingsScreen").dataSource = AppSettings.Current;

            var levels = LevelNames();
            root.Q<DropdownField>("levelField").choices = levels;
            if (!levels.Contains(session.Level) && levels.Count > 0) session.Level = levels[0];
            var policyField = root.Q<DropdownField>("policyField");
            policyField.choices = PolicyCatalogs.Current.Ids.Prepend(NoPolicy).ToList();
            policyField.formatListItemCallback = policyField.formatSelectedValueCallback = id => id == NoPolicy ? "None (keyboard)" : id;
            root.Q<DropdownField>("resolutionField").choices = AppSettings.ResolutionChoices.ToList();

            root.Q<Button>("playButton").clicked += () => Show("setupScreen");
            root.Q<Button>("settingsButton").clicked += () => Show("settingsScreen");
            root.Q<Button>("quitButton").clicked += Quit;
            root.Query<Button>(className: "back-button").ForEach(b => b.clicked += () => Show("mainScreen"));
            root.Q<Button>("resetButton").clicked += session.ResetToDefaults;
            root.Q<Button>("startButton").clicked += StartSession;
            root.RegisterCallback<NavigationCancelEvent>(_ => Show("mainScreen"));

            Show("mainScreen");
        }

        private void Show(string screen)
        {
            if (_screen == "settingsScreen") AppSettings.Current.Apply();
            SessionSettings.Current.Save();
            AppSettings.Current.Save();

            _screen = screen;
            _root.Query(className: "screen").ForEach(s => s.EnableInClassList("hidden", s.name != screen));
            _root.Q<Label>("setupError").text = "";
            _root.Q(screen).Q<Button>()?.Focus();
        }

        private void StartSession()
        {
            var session = SessionSettings.Current;
            string error =
                session.Mastermind != MastermindMode.Off ? "The Mastermind isn't built yet. Set it to Off." :
                null;
            _root.Q<Label>("setupError").text = error ?? "";
            if (error != null) return;

            session.Save();
            SceneManager.LoadScene(session.Level);
        }

        private static List<string> LevelNames() =>
            Enumerable.Range(0, SceneManager.sceneCountInBuildSettings)
                .Select(i => Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(i)))
                .Where(n => n.StartsWith("Level_"))
                .ToList();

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
