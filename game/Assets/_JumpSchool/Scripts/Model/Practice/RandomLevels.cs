namespace JumpSchool.Model
{
    /// <summary>A new level every time.</summary>
    public class RandomLevels : ILevelPicker
    {
        public const int SeedRange = 1_000_000;

        private readonly int _firstSeed;
        private readonly System.Random _random;

        public RandomLevels(int firstSeed, System.Random random)
        {
            _firstSeed = firstSeed;
            _random = random;
        }

        public LevelChoice Next(float difficulty) => new(_firstSeed + _random.Next(SeedRange), difficulty);

        public void Report(LevelChoice level, float successRate) { }
    }
}
