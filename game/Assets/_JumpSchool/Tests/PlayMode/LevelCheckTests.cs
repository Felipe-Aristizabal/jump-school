using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using JumpSchool.Model;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Tilemaps;

namespace JumpSchool.Tests
{
    // Does LevelGrid's simulated move match what the real motor + Box2D do? Each search edge is replayed with the same
    // per-step inputs on a real Player body (physics stepped by hand) and the outcomes compared: exit, death, landing cell.
    // The agreement rate bounds how much "Solvable" can be trusted; mismatches are listed in the log.
    public class LevelCheckTests
    {
        private static readonly int[] Seeds = { 1_000_000, 1_000_001, 1_000_002, 1_000_003 }; // held-out range
        private const int StartsPerLevel = 12;
        private readonly List<Collider2D> _contacts = new();

        [TearDown]
        public void TearDown() => Physics2D.simulationMode = SimulationMode2D.FixedUpdate;

        [UnityTest]
        public IEnumerator SimulatedMovesMatchRealPhysics()
        {
            PlayerMotorStats stats = null;
            GameObject prefab = null;
#if UNITY_EDITOR
            stats = UnityEditor.AssetDatabase.LoadAssetAtPath<PlayerMotorStats>("Assets/_JumpSchool/Data/Players/PlayerMotorStats_Default.asset");
            prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_JumpSchool/Prefabs/Players/Player.prefab");
#endif
            int compared = 0, agreed = 0, cautious = 0, optimistic = 0, skipped = 0;
            var mismatches = new List<string>();

            foreach (int seed in Seeds)
            {
                Physics2D.simulationMode = SimulationMode2D.FixedUpdate;
                var s = SessionSettings.Current;
                s.ResetToDefaults();
                s.PlayerCount = 0; // the spawner paints the level; this test brings its own body
                s.Levels = LevelSource.Generated;
                s.LevelSeedBase = seed;
                s.LevelCount = 1;
                yield return SceneManager.LoadSceneAsync("Level_00");

                var ground = GameObject.Find("Ground").GetComponent<Tilemap>();
                var hazards = GameObject.Find("Hazards").GetComponent<Tilemap>();
                var grid = LevelGrid.FromTilemaps(ground, hazards, GameObject.FindWithTag("Respawn").transform.position, GameObject.FindWithTag("Finish").transform.position);
                var expected = LevelGenerator.Generate(seed, s.Difficulty, new RectInt(grid.Origin, new Vector2Int(grid.Width, grid.Height)), stats);
                Assert.AreEqual(expected.ToString(), grid.ToString(), $"seed {seed}: painted tiles differ from the generated level");

                if (seed == Seeds[0]) Debug.Log($"[test] fidelity level {seed}:\n{grid}");
                var player = Object.Instantiate(prefab);
                var motor = player.GetComponent<PlayerMotor>();
                motor.enabled = false; // stepped by hand below
                var body = player.GetComponent<Rigidbody2D>();
                var col = player.GetComponent<CapsuleCollider2D>();
                float pivotAboveFeet = col.size.y / 2 - col.offset.y;
                Physics2D.simulationMode = SimulationMode2D.Script;

                var starts = new List<Vector2Int>();
                for (int y = 0; y < grid.Height; y++)
                for (int x = 0; x < grid.Width; x++)
                    if (grid.Standable(grid.Origin.x + x, grid.Origin.y + y)) starts.Add(new Vector2Int(grid.Origin.x + x, grid.Origin.y + y));
                int stride = Mathf.Max(1, starts.Count / StartsPerLevel);

                for (int i = 0; i < starts.Count; i += stride)
                foreach (int dir in new[] { -1, 1 })
                foreach (bool run in new[] { false, true })
                {
                    var from = starts[i];
                    if (run && !grid.Standable(from.x - dir, from.y)) continue;
                    foreach (var (hold, steer) in LevelGrid.Moves)
                    {
                        var sim = grid.Simulate(stats, from, dir, run, hold, steer);
                        if (!sim.Exit && !sim.Dead && sim.Landed == null) { skipped++; continue; }

                        motor.ResetState(new Vector2(from.x + 0.5f, from.y + pivotAboveFeet), new Vector2(run ? dir * stats.MaxSpeed : 0, 0));
                        Physics2D.SyncTransforms();
                        string real = null;
                        for (int k = 0; k < sim.Steps && real == null; k++)
                        {
                            motor.SetInput(new FrameInput { Move = k < steer ? dir : 0, JumpDown = k == 0 && hold > 0, JumpHeld = k < hold });
                            motor.Step();
                            Physics2D.Simulate(Time.fixedDeltaTime);
                            if (Touching(body, "Finish")) real = "exit";
                            else if (Touching(body, "Hazard") || body.position.y - pivotAboveFeet < grid.Origin.y - 2) real = "dead"; // same "fell out" line as the sim
                        }
                        var feet = body.position - new Vector2(0, pivotAboveFeet);
                        real ??= grid.StandingCell(feet) is { } c ? $"{c.x},{c.y}" : "air"; // labeled exactly like the sim's landing
                        string predicted = sim.Exit ? "exit" : sim.Dead ? "dead" : $"{sim.Landed.Value.x},{sim.Landed.Value.y}";

                        compared++;
                        if (predicted == real) { agreed++; continue; }
                        if (predicted == "dead") cautious++;      // sim died, real survived: the checker only rejects more levels
                        else if (real == "dead") optimistic++;   // sim survived, real died: the checker could accept an unsolvable level
                        if (mismatches.Count < 40) mismatches.Add($"seed {seed} from {from} dir {dir} run {run} hold {hold} steer {steer}: sim {predicted}, real {real}");
                    }
                }
                Object.Destroy(player);
            }

            float rate = agreed / (float)compared;
            Debug.Log($"[test] checker fidelity: {agreed}/{compared} = {rate:P1} agree; cautious {cautious}, optimistic {optimistic}, " +
                      $"landing cell {compared - agreed - cautious - optimistic}; {skipped} sims ended mid-air\n" + string.Join("\n", mismatches));
            // Measured 2026-10-01: 94.4% agree, 0 optimistic. Optimistic errors are the ones that would let an unsolvable level through.
            Assert.AreEqual(0, optimistic, "the checker predicted survival where real physics died");
            Assert.Greater(rate, 0.9f);
        }

        private bool Touching(Rigidbody2D body, string tag)
        {
            body.GetContacts(ContactFilter2D.noFilter, _contacts);
            foreach (var c in _contacts) if (c.CompareTag(tag)) return true;
            return false;
        }
    }
}
