using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using JumpSchool.Model;

namespace JumpSchool.Tests
{
    public class LevelPickerTests
    {
        private const float Normal = 0.5f;

        [Test]
        public void SettingsChooseThePicker()
        {
            var random = new System.Random(1);
            Assert.IsInstanceOf<RandomLevels>(LevelPickers.Create(new SessionSettings(), random));
            Assert.IsInstanceOf<LevelSet>(LevelPickers.Create(new SessionSettings { LevelCount = 5 }, random));
            Assert.IsInstanceOf<LearnableLevels>(LevelPickers.Create(new SessionSettings { ReplayChance = 0.5f }, random));
        }

        [Test]
        public void RandomLevelsStayInsideTheirRange()
        {
            var picker = new RandomLevels(2_000_000, new System.Random(1));
            for (int i = 0; i < 1000; i++)
                Assert.That(picker.Next(Normal).Seed, Is.InRange(2_000_000, 2_000_000 + RandomLevels.SeedRange - 1));
        }

        [Test]
        public void ATestSetPlaysEveryLevelEquallyOften()
        {
            var picker = new LevelSet(100, 4);
            var seeds = Enumerable.Range(0, 8).Select(_ => picker.Next(Normal).Seed);
            CollectionAssert.AreEqual(new[] { 100, 101, 102, 103, 100, 101, 102, 103 }, seeds);
        }

        [Test]
        public void AShuffledSetNeverLeavesTheSet()
        {
            var picker = new LevelSet(100, 4, new System.Random(1));
            var seeds = new HashSet<int>(Enumerable.Range(0, 200).Select(_ => picker.Next(Normal).Seed));
            CollectionAssert.AreEquivalent(new[] { 100, 101, 102, 103 }, seeds);
        }

        [TestCase(0f, 0f)]
        [TestCase(0.5f, 0.25f)]
        [TestCase(1f, 0f)]
        public void AScoreIsHighestWhenHalfOfThePlayersWin(float successRate, float score) =>
            Assert.AreEqual(score, LearnableLevels.Score(successRate), 1e-6f);

        [Test]
        public void OnlyLevelsWonSometimesAreKept()
        {
            var picker = Learnable(replayChance: 1, capacity: 100);
            picker.Report(new LevelChoice(1, Normal), 0f);
            picker.Report(new LevelChoice(2, Normal), 1f);
            picker.Report(new LevelChoice(3, Normal), 0.5f);
            Assert.AreEqual(1, picker.Kept);
        }

        [Test]
        public void NothingIsRepeatedBeforeEnoughLevelsAreKept()
        {
            var picker = Learnable(replayChance: 1, capacity: 100);
            for (int seed = 1; seed < LearnableLevels.MinimumToReplay; seed++) picker.Report(new LevelChoice(seed, Normal), 0.5f);
            Assert.IsFalse(picker.Next(Normal).Replayed);
            picker.Report(new LevelChoice(99, Normal), 0.5f);
            Assert.IsTrue(picker.Next(Normal).Replayed);
        }

        [Test]
        public void ARepeatedLevelKeepsItsDifficulty()
        {
            var picker = Learnable(replayChance: 1, capacity: 100);
            for (int seed = 0; seed < LearnableLevels.MinimumToReplay; seed++) picker.Report(new LevelChoice(seed, 0.3f), 0.5f);
            Assert.AreEqual(0.3f, picker.Next(0.9f).Difficulty);
        }

        [Test]
        public void ALevelThatIsLearnedLeavesTheList()
        {
            var picker = Learnable(replayChance: 1, capacity: 100);
            picker.Report(new LevelChoice(1, Normal), 0.5f);
            picker.Report(new LevelChoice(1, Normal, replayed: true), 1f);
            Assert.AreEqual(0, picker.Kept);
        }

        [Test]
        public void AFullListKeepsTheLevelsWithTheHighestScore()
        {
            var picker = Learnable(replayChance: 1, capacity: LearnableLevels.MinimumToReplay);
            for (int seed = 0; seed < LearnableLevels.MinimumToReplay; seed++) picker.Report(new LevelChoice(seed, Normal), 0.1f);
            for (int seed = 100; seed < 100 + LearnableLevels.MinimumToReplay; seed++) picker.Report(new LevelChoice(seed, Normal), 0.5f);
            picker.Report(new LevelChoice(500, Normal), 0.1f); // lower than all: not kept
            Assert.AreEqual(LearnableLevels.MinimumToReplay, picker.Kept);
            for (int i = 0; i < 100; i++) Assert.That(picker.Next(Normal).Seed, Is.InRange(100, 100 + LearnableLevels.MinimumToReplay - 1));
        }

        [Test]
        public void AboutHalfOfTheLevelsAreRepeated()
        {
            var picker = Learnable(replayChance: 0.5f, capacity: 100);
            for (int seed = 0; seed < 50; seed++) picker.Report(new LevelChoice(seed, Normal), 0.5f);
            int replayed = Enumerable.Range(0, 2000).Count(_ => picker.Next(Normal).Replayed);
            Assert.That(replayed, Is.InRange(900, 1100));
        }

        private static LearnableLevels Learnable(float replayChance, int capacity)
        {
            var random = new System.Random(1);
            return new LearnableLevels(new RandomLevels(0, random), replayChance, capacity, random);
        }
    }
}
