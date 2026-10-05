using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RLPlatform.Model;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RLPlatform.Tests
{
    // Modes, the start countdown, Race respawns and results.
    public class GameStructureTests
    {
        [TearDown]
        public void TearDown()
        {
            GamePause.Clear();
            Time.timeScale = 1f;
        }

        // Nobody gets a head start: during the countdown no player moves and the episode clock waits.
        [UnityTest]
        public IEnumerator CountdownLocksEveryoneUntilGo()
        {
            yield return Load(s => { s.PlayerBrain = BrainType.ScriptedFSM; s.PlayerCount = 3; s.StartCountdown = 1f; });
            var episode = Object.FindAnyObjectByType<EpisodeManager>();
            var start = episode.Players.Select(p => p.Motor.transform.position.x).ToArray();

            while (episode.CountdownLeft > 0.2f) yield return new WaitForFixedUpdate();
            Assert.AreEqual(0f, episode.Elapsed, "the episode clock must wait for GO");
            for (int i = 0; i < start.Length; i++)
                Assert.AreEqual(start[i], episode.Players[i].Motor.transform.position.x, 1e-3f, "a player moved during the countdown");

            while (episode.CountingDown) yield return new WaitForFixedUpdate();
            for (int i = 0; i < 25; i++) yield return new WaitForFixedUpdate();
            Assert.Greater(episode.Elapsed, 0f);
            Assert.IsTrue(episode.Players.Any(p => Mathf.Abs(p.Motor.transform.position.x - start[0]) > 0.1f), "players should run after GO");
        }

        // Race: the human goes back to the spawn on death, keeps playing and the death is counted.
        [UnityTest]
        public IEnumerator HumanRespawnsAndCountsDeaths()
        {
            yield return Load(s => { s.HumanPlayer = true; s.HumanRespawns = true; s.PlayerCount = 0; });
            var episode = Object.FindAnyObjectByType<EpisodeManager>();
            var human = episode.Players.Single();
            var spawn = (Vector2)GameObject.FindWithTag("Respawn").transform.position;

            human.Motor.ResetState(HazardPosition());
            for (int i = 0; i < 5 && human.Deaths == 0; i++) yield return new WaitForFixedUpdate();

            Assert.AreEqual(1, human.Deaths);
            Assert.AreEqual(PlayerOutcome.Active, human.Outcome, "a respawning human keeps playing");
            Assert.Less(Vector2.Distance(spawn, human.Motor.transform.position), 1.5f, "back at the spawn");
        }

        [Test]
        public void RaceResultRanksByFinishTime()
        {
            EpisodeManager.Player P(PlayerOutcome o, float t) => new() { Outcome = o, ResolveTime = t };
            var human = P(PlayerOutcome.Finished, 10);
            var players = new List<EpisodeManager.Player> { human, P(PlayerOutcome.Finished, 8), P(PlayerOutcome.Finished, 12), P(PlayerOutcome.Dead, 3) };

            var r = RaceResult.For(human, players);
            Assert.AreEqual(2, r.Place, "one agent was faster");
            Assert.AreEqual(4, r.Racers);
            Assert.AreEqual(2, r.AgentsHome);

            human.Outcome = PlayerOutcome.TimedOut;
            Assert.AreEqual(4, RaceResult.For(human, players).Place, "not finishing ranks last");
        }

        [Test]
        public void ModesConfigureTheirRules()
        {
            Assert.AreEqual(GameModes.All.Count, GameModes.All.Select(m => m.Mode).Distinct().Count(), "one definition per mode");
            var race = Configured(GameMode.Race);
            Assert.IsTrue(race.HumanPlayer && race.HumanRespawns && race.StartCountdown > 0 && race.PlayerBrain == BrainType.RL && race.PlayerCount > 0);
            var watch = Configured(GameMode.Watch);
            Assert.IsFalse(watch.HumanPlayer);
            Assert.AreEqual(0f, watch.StartCountdown);
            bool hasMastermind = PolicyCatalogs.Current.Ids.Contains(new SessionSettings().MastermindPolicy);
            Assert.AreEqual(!hasMastermind, GameModes.Get(GameMode.Versus).Locked, "Versus is locked exactly while no Mastermind policy is installed");
            var versus = Configured(GameMode.Versus);
            Assert.IsTrue(versus.HumanPlayer && versus.Mastermind == MastermindMode.RL && versus.PlayerCount > 0, "human protagonist + antagonist ghosts + Mastermind");
            Assert.Greater(versus.StartCountdown, 0);

            var lab = new SessionSettings { PlayerCount = 7 };
            GameModes.Get(GameMode.Lab).Configure(lab);
            Assert.AreEqual(7, lab.PlayerCount, "Lab keeps hand-tuned settings");
        }

        private static SessionSettings Configured(GameMode mode)
        {
            var s = new SessionSettings();
            GameModes.Get(mode).Configure(s);
            Assert.AreEqual(mode, s.Mode);
            return s;
        }

        private static Vector2 HazardPosition()
        {
            var hazards = GameObject.Find("Hazards").GetComponent<UnityEngine.Tilemaps.Tilemap>();
            foreach (var c in hazards.cellBounds.allPositionsWithin)
                if (hazards.HasTile(c)) return (Vector2)hazards.GetCellCenterWorld(c) + Vector2.up * 0.6f;
            Assert.Fail("Level_00 has no hazard tiles");
            return default;
        }

        private static IEnumerator Load(System.Action<SessionSettings> configure)
        {
            var s = SessionSettings.Current;
            s.ResetToDefaults();
            s.EpisodeTimeLimit = 30;
            s.TimeScale = 5;
            s.Seed = 1;
            configure(s);
            yield return SceneManager.LoadSceneAsync("Level_00");
        }
    }
}
