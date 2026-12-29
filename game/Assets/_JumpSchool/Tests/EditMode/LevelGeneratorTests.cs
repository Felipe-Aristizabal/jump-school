using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using JumpSchool.Model;
using UnityEngine;

namespace JumpSchool.Tests
{
    public class LevelGeneratorTests
    {
        private static readonly RectInt Frame = new(-20, -11, 40, 22); // Level_00's tile bounds
        private PlayerMotorStats _stats;

        [OneTimeSetUp]
        public void LoadStats()
        {
#if UNITY_EDITOR
            _stats = UnityEditor.AssetDatabase.LoadAssetAtPath<PlayerMotorStats>("Assets/_JumpSchool/Data/Players/PlayerMotorStats_Default.asset");
#endif
            Assert.NotNull(_stats);
        }

        [TestCase(0f)]
        [TestCase(0.5f)]
        [TestCase(1f)]
        public void LevelsAreSolvableAndRepeatable(float difficulty)
        {
            var watch = Stopwatch.StartNew();
            for (int seed = 0; seed < 100; seed++)
            {
                var g = LevelGenerator.Generate(seed, difficulty, Frame, _stats);
                Assert.IsTrue(g.Solvable(_stats), $"seed {seed}");
                Assert.AreEqual(g.ToString(), LevelGenerator.Generate(seed, difficulty, Frame, _stats).ToString(), $"seed {seed} not deterministic");
            }
            UnityEngine.Debug.Log($"[test] difficulty {difficulty}: 100 levels x2 in {watch.ElapsedMilliseconds} ms. Seed 7:\n{LevelGenerator.Generate(7, difficulty, Frame, _stats)}");
        }

        [Test]
        public void SeedsGiveDistinctLevels()
        {
            var seen = new HashSet<string>();
            for (int seed = 0; seed < 100; seed++) seen.Add(LevelGenerator.Generate(seed, 0.5f, Frame, _stats).ToString());
            Assert.GreaterOrEqual(seen.Count, 98);
        }

        [Test]
        public void HarderMeansMoreHazardsAndPits()
        {
            float Obstacles(float d)
            {
                int total = 0;
                for (int seed = 0; seed < 100; seed++)
                {
                    var g = LevelGenerator.Generate(seed, d, Frame, _stats);
                    for (int x = 1; x < g.Width - 1; x++)
                        if (!g.Solid[x, 0] || g.Hazard[x, 1] || g.Hazard[x, 2] || g.Hazard[x, 3] || g.Hazard[x, 4] || g.Hazard[x, 5] || g.Hazard[x, 6]) total++;
                }
                return total / 100f;
            }
            float easy = Obstacles(0), hard = Obstacles(1);
            UnityEngine.Debug.Log($"[test] obstacle columns per level: difficulty 0 = {easy:F1}, difficulty 1 = {hard:F1}");
            Assert.Greater(hard, easy * 1.5f);
        }
    }
}
