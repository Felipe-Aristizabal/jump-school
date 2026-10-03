using System.Linq;
using NUnit.Framework;
using RLPlatform.Model;
using UnityEngine;

namespace RLPlatform.Tests
{
    // M4 content: hazard facings in the checker, path-distance shaping, and the generator's vertical structure.
    public class ContentTests
    {
        private static readonly RectInt Frame = new(-20, -11, 40, 22); // Level_00's tile bounds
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
        public void FacingsRoundTripThroughAscii()
        {
            string[] rows = { "######", "#v..>#", "#.<..#", "#S^.E#", "######" };
            var g = LevelGrid.Parse(rows);
            Assert.AreEqual(HazardFacing.Down, g.Facing[1, 3]);
            Assert.AreEqual(HazardFacing.Left, g.Facing[2, 2]);
            Assert.AreEqual(string.Join("\n", rows) + "\n", g.ToString());
        }

        // A spike hanging from a low ceiling: walking under it is safe, jumping into it is not.
        [Test]
        public void CeilingSpikesKillJumpsNotWalks()
        {
            var g = LevelGrid.Parse(new[]
            {
                "##########",
                "#........#",
                "#...vvv..#",
                "#........#",
                "#S......E#",
                "##########",
            });
            var walk = g.Simulate(_stats, g.Spawn, 1, false, 0, 999);
            var jumpUnder = g.Simulate(_stats, g.Spawn + Vector2Int.right * 2, 1, true, 999, 999);
            Assert.IsFalse(walk.Dead, "walking under ceiling spikes is safe");
            Assert.IsTrue(jumpUnder.Dead, "a full jump under ceiling spikes hits them");
            Assert.IsTrue(g.Solvable(_stats));
        }

        // A wall in the way: the straight line says the exit is close, the path says climb the stair first.
        [Test]
        public void PathDistanceFollowsTheRouteNotTheLine()
        {
            var g = LevelGrid.Parse(new[]
            {
                "############",
                "#..........#",
                "#..........#",
                "#......#..E#",
                "#.....##...#",
                "#....###...#",
                "#..#####...#",
                "#S.#####...#",
                "############",
            });
            var toExit = g.DistancesToExit(_stats);
            Assert.IsTrue(toExit.ContainsKey(g.Spawn), "the spawn reaches the exit");
            float path = toExit[g.Spawn], straight = Vector2.Distance(g.Spawn, g.Exit);
            Assert.Greater(path, straight, "the route climbs the stair, longer than the line");
            Assert.IsTrue(toExit.Values.All(d => d > 0));

            var metric = new PathProgress(toExit, 0);
            var nearSpawn = metric.DistanceToExit(new Vector2(g.Spawn.x + 0.5f, g.Spawn.y));
            var onStairTop = metric.DistanceToExit(new Vector2(7.5f, 6));
            Assert.Less(onStairTop.Value, nearSpawn.Value, "higher up the stair is closer to the exit");
            Assert.IsNull(metric.DistanceToExit(new Vector2(50, 50)), "far from every reachable cell: unknown");
        }

        [Test]
        public void GeneratorBuildsVerticalStructureAndNewHazards()
        {
            int tall = 0, ceiling = 0, wall = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                var g = LevelGenerator.Generate(seed, 1f, Frame, _stats);
                int highest = 0;
                for (int x = 1; x < g.Width - 1; x++)
                for (int y = 1; y < g.Height - 1; y++)
                {
                    if (g.Solid[x, y] && !g.Solid[x, y + 1]) highest = Mathf.Max(highest, y);
                    if (!g.Hazard[x, y]) continue;
                    if (g.Facing[x, y] == HazardFacing.Down) ceiling++;
                    if (g.Facing[x, y] is HazardFacing.Left or HazardFacing.Right) wall++;
                }
                if (highest >= 7) tall++;
            }
            Debug.Log($"[test] 60 hard levels: {tall} reach row 7+, {ceiling} ceiling spikes, {wall} wall spikes");
            Assert.Greater(tall, 10, "towers, stairs and overhangs should lift the route");
            Assert.Greater(ceiling, 0);
            Assert.Greater(wall, 0);
        }
    }
}
