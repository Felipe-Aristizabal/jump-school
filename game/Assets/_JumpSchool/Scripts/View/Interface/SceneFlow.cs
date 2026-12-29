using System.Collections.Generic;
using System.IO;
using System.Linq;
using JumpSchool.Model;
using UnityEngine.SceneManagement;

namespace JumpSchool.View.Interface
{
    /// <summary>The way between the menu and the levels, for every page that has such a sign.</summary>
    public static class SceneFlow
    {
        private const string Menu = "MainMenu";

        /// <summary>The hand-made levels in the order of the build settings: every scene called `Level_*`.</summary>
        public static IReadOnlyList<string> Levels { get; } = Enumerable.Range(0, SceneManager.sceneCountInBuildSettings)
            .Select(i => Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(i)))
            .Where(name => name.StartsWith("Level_"))
            .ToList();

        public static void ToMenu() => Load(Menu);

        public static void Again() => Load(SceneManager.GetActiveScene().name);

        /// <param name="level">A hand-made level, or null for a new one.</param>
        public static void Play(GameMode mode, string level)
        {
            var session = SessionSettings.Current;
            session.Levels = level == null ? LevelSource.Generated : LevelSource.Scene;
            session.Level = level ?? Levels[0]; // a new level borrows the frame of the first one
            GameModes.Apply(mode, session);
            session.Save();
            Load(session.Level);
        }

        /// <summary>Another new level, or the next hand-made one.</summary>
        public static void Next()
        {
            var session = SessionSettings.Current;
            string next = Levels[(Levels.ToList().IndexOf(session.Level) + 1) % Levels.Count];
            Play(session.Mode, session.Levels == LevelSource.Generated ? null : next);
        }

        private static void Load(string scene)
        {
            GamePause.Clear();
            SceneManager.LoadScene(scene);
        }
    }
}
