using RLPlatform.Model;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RLPlatform.Controller
{
    // Builds start at MainMenu (build index 0). A `-session file.json` run (training, benchmarks) skips it and loads its level.
    internal static class SessionBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void LoadSessionLevel()
        {
            var level = SessionSettings.Current.Level; // loading Current is what reads -session
            if (SessionSettings.LoadError != null) // a bad -session file in batch mode: fail the run instead of training on defaults
            {
                Debug.LogError($"[session] could not read -session: {SessionSettings.LoadError}");
                Application.Quit(1);
                return;
            }
            if (SessionSettings.CommandLinePath == null) return;
            if (SceneManager.GetActiveScene().name == level) return;
            if (!Application.CanStreamedLevelBeLoaded(level))
            {
                Debug.LogError($"[session] level '{level}' is not in Build Settings");
                Application.Quit(1);
                return;
            }
            SceneManager.LoadScene(level);
        }
    }
}
