namespace RLPlatform.Model
{
    /// <summary>One generated level: the same seed and difficulty always give the same level.</summary>
    public readonly struct LevelChoice
    {
        public readonly int Seed;
        public readonly float Difficulty;
        public readonly bool Replayed; // chosen again because the players win it only sometimes

        public LevelChoice(int seed, float difficulty, bool replayed = false)
        {
            Seed = seed;
            Difficulty = difficulty;
            Replayed = replayed;
        }
    }

    /// <summary>Decides which level the players practise on next. The methods of the study differ only here.</summary>
    public interface ILevelPicker
    {
        /// <param name="difficulty">The difficulty for a new level, 0 easy to 1 hard.</param>
        LevelChoice Next(float difficulty);

        /// <summary>How many of the players finished the level: 0 nobody, 1 everybody.</summary>
        void Report(LevelChoice level, float successRate);
    }

    public static class LevelPickers
    {
        public static ILevelPicker Create(SessionSettings s, System.Random random)
        {
            if (s.LevelCount > 0) return new LevelSet(s.LevelSeedBase, s.LevelCount, s.ShuffleLevels ? random : null);
            var fresh = new RandomLevels(s.LevelSeedBase, random);
            return s.ReplayChance > 0 ? new LearnableLevels(fresh, s.ReplayChance, s.ReplayCapacity, random) : fresh;
        }
    }
}
