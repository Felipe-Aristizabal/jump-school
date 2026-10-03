using System.Collections.Generic;
using System.IO;
using System.Linq;
using RLPlatform.Model;
using UnityEngine.SceneManagement;

namespace RLPlatform.View
{
    /// <summary>Navigation between the menu and levels, shared by every screen that has Retry / Next / Menu buttons.</summary>
    public static class SceneFlow
    {
        public const string Menu = "MainMenu";

        /// <summary>Every `Level_*` scene in Build Settings, in build order (the level select and "Next level").</summary>
        public static List<string> Levels() =>
            Enumerable.Range(0, SceneManager.sceneCountInBuildSettings)
                .Select(i => Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(i)))
                .Where(n => n.StartsWith("Level_"))
                .ToList();

        public static void ToMenu() => Load(Menu);

        public static void Retry() => Load(SceneManager.GetActiveScene().name);

        /// <summary>Generated levels: a fresh one (the session seed is random). Scene levels: the next one in build order, wrapping.</summary>
        public static void Next()
        {
            var s = SessionSettings.Current;
            if (s.Levels == LevelSource.Scene)
            {
                var levels = Levels();
                int i = levels.IndexOf(SceneManager.GetActiveScene().name);
                if (levels.Count > 0) s.Level = levels[(i + 1) % levels.Count];
            }
            s.Save();
            Load(s.Level);
        }

        public static void Load(string scene)
        {
            GamePause.Clear();
            SceneManager.LoadScene(scene);
        }
    }
}
