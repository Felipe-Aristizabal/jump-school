using System.Linq;
using NUnit.Framework;
using JumpSchool.Model;

namespace JumpSchool.Tests
{
    public class GameModeTests
    {
        private static SessionSettings Apply(GameMode mode, SessionSettings session = null)
        {
            session ??= new SessionSettings();
            GameModes.Apply(mode, session);
            Assert.AreEqual(mode, session.Mode);
            return session;
        }

        [Test]
        public void RaceIsAPersonAgainstAllPupils()
        {
            var race = Apply(GameMode.Race);
            Assert.IsTrue(race.HumanPlayer && race.HumanRespawns);
            Assert.Greater(race.StartCountdown, 0);
            Assert.AreEqual(BrainType.RL, race.PlayerBrain);
            CollectionAssert.AreEqual(Pupils.All, race.Pupils);
            Assert.AreEqual(Pupils.All.Count, race.PlayerCount);
            Assert.AreEqual(MastermindMode.Off, race.Mastermind);
        }

        [Test]
        public void WatchHasNoPersonAndTheTimeLimitOfTheStudy()
        {
            var watch = Apply(GameMode.Watch);
            Assert.IsFalse(watch.HumanPlayer);
            Assert.AreEqual(0, watch.StartCountdown);
            Assert.AreEqual(20, watch.EpisodeTimeLimit);
            CollectionAssert.AreEqual(Pupils.All, watch.Pupils);
        }

        [Test]
        public void VersusAddsTheLevelChanger()
        {
            var versus = Apply(GameMode.Versus);
            Assert.AreEqual(MastermindMode.RL, versus.Mastermind);
            CollectionAssert.AreEqual(new[] { Pupils.Opponent }, versus.Pupils);
            Assert.AreEqual(1f, versus.MastermindInterval, 1e-6f, "the interval of its training");
        }

        [Test]
        public void AHarderChallengeMeansHarderLevelsAndMoreChanges()
        {
            var sessions = new[] { Challenge.Easy, Challenge.Medium, Challenge.Hard }.Select(c => Apply(GameMode.Versus, new SessionSettings { Challenge = c })).ToArray();
            CollectionAssert.IsOrdered(sessions.Select(s => s.Difficulty));
            CollectionAssert.IsOrdered(sessions.Select(s => s.MaxGadgets));
            CollectionAssert.IsOrdered(sessions.Select(s => -s.MastermindTelegraph), "less warning");
        }

        /// <summary>Only what the player picked on the level page goes from one game to the next.</summary>
        [Test]
        public void AModeKeepsThePicksAndNothingElse()
        {
            foreach (var mode in GameModes.All)
            {
                var used = new SessionSettings
                {
                    Level = "Level_03", Levels = LevelSource.Generated, Challenge = Challenge.Hard,
                    Seed = 7, LevelCount = 3, TimeScale = 8, ExitReward = 5, MastermindMinDistance = 9, ProbeSeconds = 7,
                };
                Apply(mode.Mode, used);
                var fresh = Apply(mode.Mode, new SessionSettings { Level = "Level_03", Levels = LevelSource.Generated, Challenge = Challenge.Hard });
                Assert.AreEqual(UnityEngine.JsonUtility.ToJson(fresh), UnityEngine.JsonUtility.ToJson(used), mode.Mode.ToString());
            }
        }

        [Test]
        public void TheStudyChangesNothing()
        {
            var session = new SessionSettings { PlayerCount = 16, Seed = 3 };
            GameModes.Apply(GameMode.Study, session);
            Assert.AreEqual(16, session.PlayerCount);
            Assert.AreEqual(3, session.Seed);
        }

        [Test]
        public void ARaceIsRankedByTimeAndThenByTheWayThatIsLeft()
        {
            EpisodeManager.Player Player(PlayerOutcome outcome, float time, float distance) => new() { Outcome = outcome, ResolveTime = time, Distance = distance };
            var slow = Player(PlayerOutcome.Finished, 12, 0);
            var fast = Player(PlayerOutcome.Finished, 8, 0);
            var near = Player(PlayerOutcome.Dead, 3, 4);
            var far = Player(PlayerOutcome.Active, 0, 20);

            var result = RaceResult.Of(new[] { far, slow, near, fast });

            CollectionAssert.AreEqual(new[] { fast, slow, near, far }, result.Select(place => place.Player));
            CollectionAssert.AreEqual(new[] { 1, 2, 0, 0 }, result.Select(place => place.Place));
        }
    }
}
