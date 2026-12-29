using System.Collections.Generic;

namespace RLPlatform.Model
{
    /// <summary>
    /// Mixes new levels with levels worth repeating. A level is worth repeating when the players win it only sometimes:
    /// its score p(1 - p) is highest at a success rate p of one half, and zero when everybody or nobody wins.
    /// The score is the one of Rutherford et al. 2024, "No Regrets". The levels are collected while the players practise.
    /// </summary>
    public class LearnableLevels : ILevelPicker
    {
        public const int MinimumToReplay = 10;

        private readonly ILevelPicker _fresh;
        private readonly float _replayChance;
        private readonly int _capacity;
        private readonly System.Random _random;
        private readonly List<(LevelChoice Level, float Score)> _kept = new();

        public int Kept => _kept.Count;

        public LearnableLevels(ILevelPicker fresh, float replayChance, int capacity, System.Random random)
        {
            _fresh = fresh;
            _replayChance = replayChance;
            _capacity = capacity;
            _random = random;
        }

        public static float Score(float successRate) => successRate * (1 - successRate);

        public LevelChoice Next(float difficulty)
        {
            if (_kept.Count < MinimumToReplay || _random.NextDouble() >= _replayChance) return _fresh.Next(difficulty);
            var level = _kept[_random.Next(_kept.Count)].Level;
            return new LevelChoice(level.Seed, level.Difficulty, replayed: true);
        }

        public void Report(LevelChoice level, float successRate)
        {
            _kept.RemoveAll(k => k.Level.Seed == level.Seed); // a repeated level gets a new score
            float score = Score(successRate);
            if (score <= 0) return;
            if (_kept.Count >= _capacity)
            {
                int lowest = Lowest();
                if (_kept[lowest].Score >= score) return;
                _kept.RemoveAt(lowest);
            }
            _kept.Add((level, score));
        }

        private int Lowest()
        {
            int lowest = 0;
            for (int i = 1; i < _kept.Count; i++)
                if (_kept[i].Score < _kept[lowest].Score) lowest = i;
            return lowest;
        }
    }
}
