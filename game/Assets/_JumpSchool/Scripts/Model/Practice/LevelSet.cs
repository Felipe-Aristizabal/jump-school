namespace JumpSchool.Model
{
    /// <summary>A fixed set of levels: one after the other for tests, or in random order for practice.</summary>
    public class LevelSet : ILevelPicker
    {
        private readonly int _firstSeed, _count;
        private readonly System.Random _shuffle;
        private int _next;

        /// <param name="shuffle">Null plays the levels in order.</param>
        public LevelSet(int firstSeed, int count, System.Random shuffle = null)
        {
            _firstSeed = firstSeed;
            _count = count;
            _shuffle = shuffle;
        }

        public LevelChoice Next(float difficulty) =>
            new(_firstSeed + (_shuffle?.Next(_count) ?? _next++ % _count), difficulty);

        public void Report(LevelChoice level, float successRate) { }
    }
}
