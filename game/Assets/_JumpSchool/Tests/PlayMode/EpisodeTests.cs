using System.Collections;
using System.Linq;
using NUnit.Framework;
using JumpSchool.Model;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace JumpSchool.Tests
{
    // PlayMode: boots Level_00, waits for the first episode to end, checks every player resolved and was reset in place.
    public class EpisodeTests
    {
        private const int Players = 3;

        [TearDown]
        public void TearDown() => Time.timeScale = 1f;

        [UnityTest]
        public IEnumerator BotsReachTheFlag()
        {
            EpisodeSummary? first = null;
            yield return RunFirstEpisode(BrainType.Bot, 20, s => first = s);
            Assert.Greater(first.Value.Finished, 0, "the flag or the bot is broken (or Level_00 changed)");
        }

        // No trainer and no model: ML-Agents falls back to the keyboard heuristic, which idles, so everyone times out.
        // Covers the agent's EndEpisode → disable → re-enable cycle across the shared reset.
        [UnityTest]
        public IEnumerator RLPlayersTimeOutAndReset()
        {
            EpisodeSummary? first = null;
            yield return RunFirstEpisode(BrainType.RL, 2, s => first = s);
            Assert.AreEqual(Players, first.Value.TimedOut);
        }

        /// <summary>Without a trainer every pupil has to move by its own network.</summary>
        [UnityTest]
        public IEnumerator EveryPupilPlaysWithItsNetwork()
        {
            var way = new float[Pupils.All.Count];
            yield return RunFirstEpisode(BrainType.RL, 10, _ => { }, s =>
            {
                s.Pupils = Pupils.All.ToArray();
                s.PlayerCount = Pupils.All.Count;
            }, episode =>
            {
                for (int i = 0; i < way.Length; i++) way[i] = Mathf.Max(way[i], Mathf.Abs(episode.Players[i].Motor.transform.position.x - GameObject.FindWithTag("Respawn").transform.position.x));
            });
            for (int i = 0; i < way.Length; i++) Assert.Greater(way[i], 2, $"{Pupils.All[i]} stays at the start");
        }

        // One keyboard player joins the agents in the same episode.
        [UnityTest]
        public IEnumerator HumanPlayerJoinsTheAgents()
        {
            EpisodeManager episode = null;
            yield return RunFirstEpisode(BrainType.Bot, 2, _ => episode = Object.FindAnyObjectByType<EpisodeManager>(), s => s.HumanPlayer = true);
            Assert.AreEqual(Players + 1, episode.Players.Count);
            Assert.AreEqual(1, episode.Players.Count(p => p.Motor.GetComponent("PlayerHumanInput") != null), "exactly one human");
        }

        // A new generated level every episode: each summary names its own level, and the reset lands players on it alive.
        [UnityTest]
        public IEnumerator GeneratedLevelChangesEveryEpisode()
        {
            var s = SessionSettings.Current;
            s.ResetToDefaults();
            s.PlayerBrain = BrainType.Bot;
            s.PlayerCount = Players;
            s.Levels = LevelSource.Generated;
            s.EpisodeTimeLimit = 15;
            s.TimeScale = 20;
            s.Seed = 1;
            yield return SceneManager.LoadSceneAsync("Level_00");
            var episode = Object.FindAnyObjectByType<EpisodeManager>();

            var summaries = new System.Collections.Generic.List<EpisodeSummary>();
            episode.EpisodeEnded += summaries.Add;
            float deadline = Time.realtimeSinceStartup + 60;
            while (summaries.Count < 3 && Time.realtimeSinceStartup < deadline) yield return null;

            Assert.AreEqual(3, summaries.Count, "three episodes should finish");
            foreach (var sum in summaries)
            {
                Debug.Log($"[test] {sum.Level}: finished={sum.Finished} dead={sum.Dead} timedOut={sum.TimedOut} ({sum.Duration:F1}s)");
                StringAssert.StartsWith("gen:", sum.Level);
                Assert.Greater(sum.Duration, 0.1f, "players must not die on arrival");
            }
            Assert.AreNotEqual(summaries[0].Level, summaries[1].Level);
        }

        private static IEnumerator RunFirstEpisode(BrainType brain, int timeLimit, System.Action<EpisodeSummary> report, System.Action<SessionSettings> configure = null, System.Action<EpisodeManager> everyFrame = null)
        {
            var s = SessionSettings.Current; // in memory only, never saved
            s.ResetToDefaults();
            s.PlayerBrain = brain;
            s.Mastermind = MastermindMode.Off;
            s.PlayerCount = Players;
            s.EpisodeTimeLimit = timeLimit;
            s.MaxEpisodes = 0;
            s.TimeScale = 5;
            s.Seed = 1;
            configure?.Invoke(s);

            yield return SceneManager.LoadSceneAsync("Level_00");
            var episode = Object.FindAnyObjectByType<EpisodeManager>();
            Assert.NotNull(episode, "PlayerSpawner should create the EpisodeManager");

            EpisodeSummary? first = null;
            episode.EpisodeEnded += summary => first ??= summary;
            float deadline = Time.realtimeSinceStartup + 30;
            while (first == null && Time.realtimeSinceStartup < deadline)
            {
                everyFrame?.Invoke(episode);
                yield return null;
            }

            Assert.NotNull(first, "first episode never ended");
            var f = first.Value;
            Debug.Log($"[test] {brain}: finished={f.Finished} dead={f.Dead} timedOut={f.TimedOut} duration={f.Duration:F1}s agentSteps={f.AgentSteps} meanReward={f.MeanReward:F3}");
            Assert.AreEqual(episode.Players.Count, f.Finished + f.Dead + f.TimedOut);

            yield return new WaitForFixedUpdate(); // a step into the next episode: everyone is back and acting
            Assert.AreEqual(1, episode.Episode);
            foreach (var p in episode.Players)
            {
                Assert.AreEqual(PlayerOutcome.Active, p.Outcome);
                Assert.IsTrue(p.Motor.gameObject.activeSelf);
            }
            report(f);
        }
    }
}
