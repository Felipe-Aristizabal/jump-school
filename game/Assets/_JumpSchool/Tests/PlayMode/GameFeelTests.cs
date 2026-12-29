using System.Collections;
using System.Linq;
using NUnit.Framework;
using JumpSchool.Model;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace JumpSchool.Tests
{
    // Game feel lives in View and must never change the simulation, so training (headless, View stripped) matches what players see.
    public class GameFeelTests
    {
        private const int Players = 4;

        [TearDown]
        public void TearDown() => Time.timeScale = 1f;

        [UnityTest]
        public IEnumerator ViewDoesNotChangeTheSimulation()
        {
            EpisodeSummary withView = default, withoutView = default;
            yield return FirstEpisode(stripView: false, s => withView = s);
            yield return FirstEpisode(stripView: true, s => withoutView = s);
            Debug.Log($"[test] with view: {JsonUtility.ToJson(withView)}\n[test] without: {JsonUtility.ToJson(withoutView)}");
            Assert.AreEqual(withoutView.AgentSteps, withView.AgentSteps, "View changed how long players stayed active");
            Assert.AreEqual(withoutView.Finished, withView.Finished);
            Assert.AreEqual(withoutView.Dead, withView.Dead);
            Assert.AreEqual(withoutView.Duration, withView.Duration, 1e-4f);
            // Two identical runs already differ slightly in reward (~1e-4 straight-line shaping, ~1e-3 path shaping: sub-step timing
            // of the first episode, to investigate before paper reproducibility claims), so only that much is tolerated.
            Assert.AreEqual(withoutView.MeanReward, withView.MeanReward, 5e-3f);
        }

        private static IEnumerator FirstEpisode(bool stripView, System.Action<EpisodeSummary> report)
        {
            yield return Load(null);
            var episode = Object.FindAnyObjectByType<EpisodeManager>();
            if (stripView)
                foreach (var p in episode.Players)
                foreach (var view in p.Motor.GetComponents<MonoBehaviour>().Where(m => m.GetType().Namespace == "JumpSchool.View"))
                    Object.DestroyImmediate(view);

            EpisodeSummary? first = null;
            episode.EpisodeEnded += s => first ??= s;
            float deadline = Time.realtimeSinceStartup + 30;
            while (first == null && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.NotNull(first, "episode never ended");
            report(first.Value);
        }

        private static IEnumerator Load(System.Action<SessionSettings> configure)
        {
            var s = SessionSettings.Current;
            s.ResetToDefaults();
            s.PlayerBrain = BrainType.Bot;
            s.PlayerCount = Players;
            s.EpisodeTimeLimit = 20;
            s.TimeScale = 5;
            s.Seed = 1;
            configure?.Invoke(s);
            yield return SceneManager.LoadSceneAsync("Level_00");
        }
    }
}
