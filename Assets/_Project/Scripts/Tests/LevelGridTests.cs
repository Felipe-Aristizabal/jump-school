using System.Diagnostics;
using NUnit.Framework;
using RLPlatform.Model;
using UnityEngine;

namespace RLPlatform.Tests
{
    // Reachability checker against cases with known answers. Jump envelope with the default stats: ~3.5 tiles up, ~5.6 across.
    public class LevelGridTests
    {
        private PlayerMotorStats _stats;

        [OneTimeSetUp]
        public void LoadStats()
        {
#if UNITY_EDITOR
            _stats = UnityEditor.AssetDatabase.LoadAssetAtPath<PlayerMotorStats>("Assets/_Project/Data/PlayerMotorStats_Default.asset");
#endif
            Assert.NotNull(_stats);
        }

        [Test]
        public void Level00IsSolvable()
        {
            var g = LevelGrid.Parse(Level00, -20, -11);
            Assert.AreEqual(new Vector2Int(-18, -9), g.Spawn);
            var watch = Stopwatch.StartNew();
            Assert.IsTrue(g.Solvable(_stats));
            UnityEngine.Debug.Log($"[test] Level_00 solvability check: {watch.ElapsedMilliseconds} ms");
        }

        [TestCase(0, 0, 0, true)]
        [TestCase(4, 0, 0, true)]
        [TestCase(8, 0, 0, false)]
        [TestCase(0, 3, 0, true)]
        [TestCase(0, 5, 0, false)]
        [TestCase(0, 0, 3, true)]
        [TestCase(0, 0, 8, false)]
        public void Corridor(int pit, int wall, int spikes, bool solvable) =>
            Assert.AreEqual(solvable, MakeCorridor(pit, wall, spikes).Solvable(_stats));

        // Floor at y = 0 with spawn at the left and exit at the right; obstacles start at x = 12.
        private static LevelGrid MakeCorridor(int pit, int wall, int spikes)
        {
            var g = new LevelGrid(30, 10, Vector2Int.zero) { Spawn = new Vector2Int(2, 1), Exit = new Vector2Int(27, 2) };
            for (int x = 0; x < 30; x++) g.Solid[x, 0] = x < 12 || x >= 12 + pit;
            for (int y = 1; y <= wall; y++) g.Solid[12, y] = true;
            for (int x = 12; x < 12 + spikes; x++) g.Hazard[x, 1] = true;
            return g;
        }

        private static readonly string[] Level00 =
        {
            "########################################",
            "#......................................#",
            "#......................................#",
            "#......................................#",
            "#......................................#",
            "#......................................#",
            "#......................................#",
            "#......................................#",
            "#......................................#",
            "#......................................#",
            "#......................................#",
            "#......................................#",
            "#......................................#",
            "#......................................#",
            "#.........................#####........#",
            "#......................................#",
            "#......................................#",
            "#.................#####................#",
            "#....................................E.#",
            "#.S......................^^^^..........#",
            "##############....######################",
            "##############....######################",
        };
    }
}
