using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using JumpSchool.Model;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace JumpSchool.Tests
{
    // Reachability checker against cases with known answers. Jump envelope with the default stats: ~3.5 tiles up, ~5.6 across.
    public class LevelGridTests
    {
        private PlayerMotorStats _stats;

        [OneTimeSetUp]
        public void LoadStats()
        {
#if UNITY_EDITOR
            _stats = UnityEditor.AssetDatabase.LoadAssetAtPath<PlayerMotorStats>("Assets/_JumpSchool/Data/Players/PlayerMotorStats_Default.asset");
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

        // Some hand-made levels are never won by the pupils. This tells a hard level from an impossible one.
        [Test]
        public void EveryHandMadeLevelCanBeWon([NUnit.Framework.Range(0, 6)] int number)
        {
#if UNITY_EDITOR
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene($"Assets/_JumpSchool/Scenes/Levels/Level_{number:00}.unity");
            try
            {
                var parts = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>()).ToList();
                Tilemap Map(string name) => parts.First(part => part.name == name).GetComponent<Tilemap>();
                Vector3 Place(string tag) => parts.First(part => part.CompareTag(tag)).position;
                var level = LevelTilemaps.Read(Map("Ground"), Map("Hazards"), Place("Respawn"), Place("Finish"));
                Assert.IsTrue(level.Solvable(_stats), $"Level_{number:00} cannot be won\n{level}");
            }
            finally
            {
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            }
#endif
        }

        [Test]
        public void SolvableFromSpawnIsTheDefault()
        {
            var level = LevelGrid.Parse(Level00, -20, -11);
            Assert.AreEqual(level.Solvable(_stats), level.Solvable(_stats, level.Spawn));
            var wall = MakeCorridor(0, 5, 0);
            Assert.AreEqual(wall.Solvable(_stats), wall.Solvable(_stats, wall.Spawn));
            Assert.IsTrue(wall.Solvable(_stats, new Vector2Int(20, 1)), "right of the wall the way is open");
        }

        // The batched check the Mastermind's edit validation uses must agree with one Solvable search per start, on levels where
        // some starts reach the exit and some do not (a wall column across the generated level cuts part of it off).
        [Test]
        public void CellsThatReachExitMatchesSolvableForEveryStandableCell()
        {
            int reaching = 0, cut = 0;
            for (int seed = 1; seed <= 10; seed++)
            {
                var level = LevelGenerator.Generate(seed, 0.3f, new RectInt(-20, -11, 40, 22), _stats);
                var walled = level.Clone();
                int wx = walled.Width / 2;
                for (int y = 0; y < walled.Height; y++) walled.Solid[wx, y] = true;
                foreach (var g in new[] { level, walled })
                {
                    var starts = new System.Collections.Generic.List<Vector2Int> { g.Spawn };
                    for (int x = 0; x < g.Width; x++)
                    for (int y = 0; y < g.Height; y++)
                    {
                        var c = new Vector2Int(g.Origin.x + x, g.Origin.y + y);
                        if (g.Standable(c.x, c.y)) starts.Add(c);
                    }
                    var reach = g.CellsThatReachExit(_stats, starts);
                    foreach (var c in starts)
                    {
                        bool expected = g.Solvable(_stats, c);
                        Assert.AreEqual(expected, reach.Contains(c), $"seed {seed} cell {c}");
                        if (expected) reaching++; else cut++;
                    }
                }
            }
            Assert.Greater(reaching, 0, "the test must include cells that reach the exit");
            Assert.Greater(cut, 0, "the test must include cells that do not");
        }

        [Test]
        public void CellsThatReachExitFollowsAChainOfMoves()
        {
            var wall = MakeCorridor(0, 5, 0); // wall at x = 12 too tall to jump: nothing left of it reaches the exit
            var reach = wall.CellsThatReachExit(_stats, new[] { new Vector2Int(2, 1), new Vector2Int(20, 1) });
            Assert.IsFalse(reach.Contains(new Vector2Int(2, 1)));
            Assert.IsTrue(reach.Contains(new Vector2Int(20, 1)));
            var open = MakeCorridor(0, 0, 0);
            Assert.IsTrue(open.CellsThatReachExit(_stats, new[] { new Vector2Int(2, 1) }).Contains(new Vector2Int(2, 1)), "several moves away from the exit");
        }

        [Test]
        public void LandingCellIsWhereAPlayerEndsUp()
        {
            var g = MakeCorridor(8, 0, 0); // floor at y = 0 except x 12-19
            Assert.AreEqual(new Vector2Int(5, 1), g.LandingCell(new Vector2(5.5f, 1)), "already standing");
            Assert.AreEqual(new Vector2Int(5, 1), g.LandingCell(new Vector2(5.5f, 4)), "mid-air: the first standable cell straight below");
            Assert.IsNull(g.LandingCell(new Vector2(15.5f, 3)), "over the pit nothing is below");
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
