using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RLPlatform.Model;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Tilemaps;

namespace RLPlatform.Tests
{
    // Does a Mastermind edit change the physics a player meets? The real path, no shortcuts:
    // LevelEditor.Request -> telegraph -> LevelEditHost ticks it on the fixed clock -> Applied -> Grid.Paint on the scene's tilemaps
    // (tiles + collider regeneration) -> a real PlayerMotor driven by SetInput. Each test first walks the same line BEFORE the edit
    // lands (control: the cell is free, the floor is solid, the spikes are not there), then again after it landed.
    // Run on the scene's own level and on a generated one (what training paints).
    public class EditPhysicsTests
    {
        private const int StartCellsLeftOfEdit = 3;
        private const float TelegraphSeconds = 5f; // long enough to run the control walk while the edit is still pending

        [TearDown]
        public void TearDown()
        {
            GamePause.Clear();
            Time.timeScale = 1f;
        }

        // ponytail: scene level only; generated levels paint through the same LevelGrid.Paint, and the test room the generator gives here has no unprotected flat spot.
        [UnityTest]
        public IEnumerator SpikesPlacedByAnEditKillAWalker([Values(LevelSource.Scene)] LevelSource source)
        {
            var r = new Rig();
            yield return r.Arrange(source, EditKind.PlaceSpikes, s => s.FloorY < s.Area.yMax);

            // Control: the edit is only pending, so the floor is bare and the walker crosses where the spikes will be.
            yield return r.Walk(r.Spot.Left + 1.5f, 150);
            Assert.IsNull(r.Resolved, $"control: the walker died before the edit landed ({r.Resolved})");
            Assert.GreaterOrEqual(r.MaxX, r.Spot.Left + 1.5f, "control: the walker never reached the cells that will hold spikes");

            yield return r.WaitForEdit();
            var spikes = r.CellsWhere(r.Editor.Grid.Hazard, r.GridBefore.Hazard);
            Assert.IsNotEmpty(spikes, "the edit was applied but the grid has no new spikes in its area");
            foreach (var c in spikes)
                Assert.IsTrue(r.Hazards.HasTile(c), $"grid says spikes at {c} but the Hazards tilemap has no tile there");

            yield return r.Walk(float.MaxValue, 150);
            Assert.AreEqual(PlayerOutcome.Dead, r.Resolved,
                $"the walker crossed new spikes at {Describe(spikes)} without dying (max x {r.MaxX:F2}, area left edge {r.Spot.Left}). {r.Probe(spikes[0])}");
            Assert.GreaterOrEqual(r.ResolvedAt.x, r.Spot.Left - 1f, "died before reaching the spikes: something else killed it");
            Assert.LessOrEqual(r.ResolvedAt.x, r.Spot.Right + 1f, "died past the spikes: something else killed it");
        }

        [UnityTest]
        public IEnumerator BlockPlacedByAnEditStopsAWalker([Values(LevelSource.Scene)] LevelSource source)
        {
            var r = new Rig();
            yield return r.Arrange(source, EditKind.PlaceBlock, s => s.FloorY < s.Area.yMax);

            yield return r.Walk(r.Spot.Left + 1f, 150);
            Assert.IsNull(r.Resolved, $"control: the walker died before the edit landed ({r.Resolved})");
            Assert.GreaterOrEqual(r.MaxX, r.Spot.Left + 1f, "control: the walker could not enter the cells that will hold the block");

            yield return r.WaitForEdit();
            var blocks = r.CellsWhere(r.Editor.Grid.Solid, r.GridBefore.Solid);
            Assert.IsNotEmpty(blocks, "the edit was applied but the grid has no new ground in its area");
            foreach (var c in blocks)
                Assert.IsTrue(r.Ground.HasTile(c), $"grid says ground at {c} but the Ground tilemap has no tile there");

            yield return r.Walk(r.Spot.Left + 1f, 150);
            Assert.IsNull(r.Resolved, $"the walker resolved ({r.Resolved}) instead of being blocked");
            Assert.LessOrEqual(r.MaxX + r.HalfWidth, r.Spot.Left + 0.1f,
                $"the walker went through the new block (max x {r.MaxX:F2}, block starts at x {r.Spot.Left}). {r.Probe(blocks[0])}");
            Assert.Greater(r.MaxX, r.Spot.Left - 1.5f, "the walker never got close to the block: the test proves nothing");
        }

        [UnityTest]
        public IEnumerator FloorRemovedByAnEditLetsAWalkerFall([Values(LevelSource.Scene)] LevelSource source)
        {
            var r = new Rig();
            // RemoveBlock only digs inside its area, so the floor row (FloorY - 1) must be in it.
            yield return r.Arrange(source, EditKind.RemoveBlock, s => s.FloorY > s.Area.yMin);

            yield return r.Walk(r.Spot.Left + 1f, 150);
            Assert.IsNull(r.Resolved, $"control: the walker died before the edit landed ({r.Resolved})");
            Assert.GreaterOrEqual(r.MaxX, r.Spot.Left + 1f, "control: the walker never crossed the floor that will be removed");
            Assert.GreaterOrEqual(r.MinFeetY, r.FloorTop - 0.2f, $"control: the walker sank below the floor (feet y {r.MinFeetY:F2}, floor top {r.FloorTop})");

            yield return r.WaitForEdit();
            var holes = r.CellsWhere(r.GridBefore.Solid, r.Editor.Grid.Solid);
            Assert.IsNotEmpty(holes, "the edit was applied but the grid lost no ground in its area");
            foreach (var c in holes)
                Assert.IsFalse(r.Ground.HasTile(c), $"grid says {c} is now air but the Ground tilemap still has a tile there");

            yield return r.Walk(float.MaxValue, 60);
            Assert.LessOrEqual(r.MinFeetY, r.FloorTop - 0.5f,
                $"the walker kept standing where the floor was removed (lowest feet y {r.MinFeetY:F2}, old floor top {r.FloorTop}). {r.Probe(holes[0])}");
        }

        private static string Describe(List<Vector3Int> cells) => string.Join(",", cells.Select(c => $"({c.x},{c.y})"));

        // A flat run of floor (solid below, two tiles of air above, no spikes) ending in a coarse cell of the grid.
        private struct Spot
        {
            public Vector2Int Coarse;
            public RectInt Area;      // grid indices
            public int FloorY;        // grid row of the air cell just above the floor
            public int StartX;        // grid column the walker starts in
            public float Left, Right; // world x of the area's edges
        }

        // The scene, the session and the walker for one test. Fields are results the test reads after each coroutine.
        private sealed class Rig
        {
            public EpisodeManager Episode;
            public LevelEditHost Host;
            public EpisodeManager.Player Player;
            public PlayerMotor Motor;
            public Tilemap Ground, Hazards;
            public LevelGrid GridBefore;
            public Spot Spot;
            public float Pivot, HalfWidth; // body pivot above the feet; half the capsule's width

            public PlayerOutcome? Resolved;
            public Vector2 ResolvedAt;
            public float MaxX, MinFeetY;
            private PendingEdit _applied;
            private EditResult? _cancelled;

            public LevelEditor Editor => Host.Editor;
            public float FloorTop => Editor.Grid.Origin.y + Spot.FloorY;
            private Vector2 Start => new(Editor.Grid.Origin.x + Spot.StartX + 0.5f, FloorTop + Pivot + 0.01f);

            public IEnumerator Arrange(LevelSource source, EditKind kind, System.Func<Spot, bool> accept)
            {
                var s = SessionSettings.Current;
                s.ResetToDefaults();
                s.Seed = 1;
                s.Levels = source;
                s.LevelSeedBase = 7;
                s.LevelCount = 1;
                s.PlayerCount = 0; s.HumanPlayer = false; // the test brings its own body and drives it
                s.Mastermind = MastermindMode.RL;
                s.MastermindPolicy = "";                  // no model, no trainer: the agent's heuristic never edits; only the test does
                s.MastermindTelegraph = TelegraphSeconds;
                s.MastermindMinDistance = 0;
                s.MaxGadgets = 5;
                s.StartCountdown = 0;
                s.EpisodeTimeLimit = 0;
                s.TimeScale = 4;
                yield return SceneManager.LoadSceneAsync("Level_00");
                yield return null;

                Episode = Object.FindAnyObjectByType<EpisodeManager>();
                Host = Object.FindAnyObjectByType<LevelEditHost>();
                Assert.NotNull(Episode, "no EpisodeManager");
                Assert.NotNull(Host, "a Mastermind session should install a LevelEditHost");
                Ground = GameObject.Find("Ground").GetComponent<Tilemap>();
                Hazards = GameObject.Find("Hazards").GetComponent<Tilemap>();

                GameObject prefab = null;
#if UNITY_EDITOR
                prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Players/Player.prefab");
#endif
                Assert.NotNull(prefab);
                var go = Object.Instantiate(prefab, GameObject.FindWithTag("Respawn").transform.position, Quaternion.identity);
                Motor = go.GetComponent<PlayerMotor>();
                var col = go.GetComponent<CapsuleCollider2D>();
                Pivot = col.size.y / 2 - col.offset.y;
                HalfWidth = col.size.x / 2;
                Player = Episode.Add(Motor, BrainType.ScriptedFSM);
                Episode.PlayerResolved += p =>
                {
                    if (p != Player) return;
                    Resolved = p.Outcome;
                    ResolvedAt = Motor.transform.position;
                };
                Editor.Applied += p => _applied = p;
                Editor.Cancelled += (_, why) => _cancelled = why;

                // The first spot (scan order) the editor accepts with the walker standing at its start. Rejections leave no trace.
                GridBefore = Editor.Grid.Clone();
                var tried = new Dictionary<EditResult, int>();
                foreach (var spot in FlatSpots(GridBefore, Editor).Where(accept))
                {
                    Spot = spot;
                    Teleport(Start);
                    var result = Editor.Request(kind, spot.Coarse, Episode.Elapsed);
                    tried[result] = tried.GetValueOrDefault(result) + 1;
                    if (result == EditResult.Scheduled) yield break;
                }
                Assert.Fail($"no flat spot for {kind} on this level was accepted by the editor ({(tried.Count == 0 ? "no flat run of floor at all" : string.Join(", ", tried.Select(t => t.Key + " x" + t.Value)))}); level:\n{GridBefore}");
            }

            // Every position where a walker can start 3 cells left of a coarse area, with floor under the whole run and the area.
            private static IEnumerable<Spot> FlatSpots(LevelGrid g, LevelEditor editor)
            {
                for (int cy = 0; cy < editor.CoarseHeight; cy++)
                for (int cx = 0; cx < editor.CoarseWidth; cx++)
                {
                    var area = editor.AreaOf(new Vector2Int(cx, cy));
                    int x0 = area.xMin - StartCellsLeftOfEdit;
                    if (x0 < 1 || area.xMax > g.Width - 1) continue;
                    for (int fy = area.yMin; fy <= area.yMax; fy++) // floor row fy-1 may be in the area (dig) or fy itself (spikes, block)
                    {
                        if (fy < 1 || fy + 1 > g.Height - 2) continue;
                        bool flat = true;
                        for (int x = x0; x < area.xMax && flat; x++)
                            flat = g.Solid[x, fy - 1] && !g.Solid[x, fy] && !g.Solid[x, fy + 1] && !g.Hazard[x, fy] && !g.Hazard[x, fy + 1];
                        if (!flat) continue;
                        yield return new Spot
                        {
                            Coarse = new Vector2Int(cx, cy), Area = area, FloorY = fy, StartX = x0,
                            Left = g.Origin.x + area.xMin, Right = g.Origin.x + area.xMax,
                        };
                    }
                }
            }

            public void Teleport(Vector2 position)
            {
                Motor.ResetState(position);
                Physics2D.SyncTransforms();
            }

            /// <summary>Walks right from the start for up to <paramref name="frames"/> fixed steps, or until x reaches <paramref name="untilX"/> or the player resolves.</summary>
            public IEnumerator Walk(float untilX, int frames)
            {
                Resolved = null;
                Teleport(Start);
                MaxX = Motor.transform.position.x;
                MinFeetY = Motor.transform.position.y - Pivot;
                for (int i = 0; i < frames && Resolved == null && MaxX < untilX; i++)
                {
                    Motor.SetInput(new FrameInput { Move = 1 });
                    yield return new WaitForFixedUpdate();
                    if (Resolved != null) break; // the episode already reset the body to the spawn
                    var p = Motor.transform.position;
                    MaxX = Mathf.Max(MaxX, p.x);
                    MinFeetY = Mathf.Min(MinFeetY, p.y - Pivot);
                }
                Motor.SetInput(default);
            }

            /// <summary>Waits (walker parked at its start, so the edit stays fair) until the pending edit lands or is cancelled.</summary>
            public IEnumerator WaitForEdit()
            {
                Teleport(Start);
                for (int i = 0; i < 600 && _applied == null && _cancelled == null; i++)
                {
                    Motor.SetInput(default);
                    yield return new WaitForFixedUpdate();
                }
                Assert.IsNull(_cancelled, $"the edit was cancelled at apply time: {_cancelled}");
                Assert.NotNull(_applied, "the edit was never applied (the host's fixed clock did not reach its due time)");
                yield return new WaitForFixedUpdate(); // physics steps once on the repainted level
            }

            /// <summary>World cells of the area where <paramref name="after"/> is set and <paramref name="before"/> was not.</summary>
            public List<Vector3Int> CellsWhere(bool[,] after, bool[,] before)
            {
                var cells = new List<Vector3Int>();
                var o = Editor.Grid.Origin;
                for (int x = Spot.Area.xMin; x < Spot.Area.xMax; x++)
                for (int y = Spot.Area.yMin; y < Spot.Area.yMax; y++)
                    if (x < after.GetLength(0) && y < after.GetLength(1) && after[x, y] && !before[x, y]) cells.Add(new Vector3Int(o.x + x, o.y + y, 0));
                return cells;
            }

            /// <summary>What the physics engine itself reports at a cell's centre, for failure messages.</summary>
            public string Probe(Vector3Int cell)
            {
                var hit = Physics2D.OverlapPoint(new Vector2(cell.x + 0.5f, cell.y + 0.5f));
                return $"Tilemaps: ground {Ground.HasTile(cell)}, hazard {Hazards.HasTile(cell)}; Physics2D.OverlapPoint at {cell}: {(hit == null ? "nothing" : hit.name + " (tag " + hit.tag + ")")}";
            }
        }
    }
}
