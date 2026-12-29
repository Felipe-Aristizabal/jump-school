using System.Collections.Generic;
using NUnit.Framework;
using JumpSchool.Model;
using UnityEngine;

namespace JumpSchool.Tests
{
    /// <summary>The rules for the changes of the Mastermind, the same in practice and in Versus, and its reward.</summary>
    public class MastermindTests
    {
        private PlayerMotorStats _stats;
        private readonly List<Vector2> _players = new();

        [OneTimeSetUp]
        public void LoadStats()
        {
#if UNITY_EDITOR
            _stats = UnityEditor.AssetDatabase.LoadAssetAtPath<PlayerMotorStats>("Assets/_JumpSchool/Data/Players/PlayerMotorStats_Default.asset");
#endif
            Assert.NotNull(_stats);
        }

        // 24 x 8, flat floor two tiles thick, spawn at x=2, exit at x=21.
        private static LevelGrid Flat() => LevelGrid.Parse(new[]
        {
            "########################",
            "#......................#",
            "#......................#",
            "#......................#",
            "#......................#",
            "#.S..................E.#",
            "########################",
            "########################",
        });

        private LevelEditor Editor(LevelGrid g, int budget = 5, float telegraph = 1f) =>
            new(g, _stats, new EditRules { Budget = budget, TelegraphSeconds = telegraph, MinPlayerDistance = 3, CoarseCell = 2, ProtectedRadius = 2 }, () => _players);

        [SetUp]
        public void ClearPlayers() => _players.Clear();

        [Test]
        public void EditsAreTelegraphedThenApplied()
        {
            var g = Flat();
            var e = Editor(g);
            PendingEdit seen = null, landed = null;
            e.Telegraphed += p => seen = p;
            e.Applied += p => landed = p;

            Assert.AreEqual(EditResult.Scheduled, e.Request(EditKind.PlaceSpikes, new Vector2Int(5, 1), now: 0)); // cells x 10-11, y 2-3: the floor
            Assert.NotNull(seen, "the warning goes out at once");
            Assert.IsFalse(g.Hazard[10, 2], "nothing changes before the warning runs out");
            e.Tick(0.5f);
            Assert.IsNull(landed);
            e.Tick(1f);
            Assert.NotNull(landed);
            Assert.IsTrue(g.Hazard[10, 2] && g.Hazard[11, 2], "spikes on both floor cells of the area");
            Assert.AreEqual(4, e.Remaining);
        }

        [Test]
        public void EditsThatMakeTheLevelImpossibleAreRejected()
        {
            var g = Flat();
            var e = Editor(g, budget: 20, telegraph: 0);
            // Dig a pit wider than a jump, one 2-tile cell at a time: the last cut that makes it unsolvable is refused.
            var results = new List<EditResult>();
            for (int cx = 4; cx <= 7; cx++)
            {
                results.Add(e.Request(EditKind.RemoveBlock, new Vector2Int(cx, 0), 0));
                e.Tick(0);
            }
            CollectionAssert.Contains(results, EditResult.Unsolvable);
            Assert.IsTrue(g.Solvable(_stats), "the level stays solvable whatever was asked");
        }

        [Test]
        public void SpawnExitAndPlayersAreOffLimits()
        {
            var e = Editor(Flat());
            Assert.AreEqual(EditResult.Protected, e.Request(EditKind.PlaceSpikes, new Vector2Int(1, 1), 0), "next to the spawn");
            Assert.AreEqual(EditResult.Protected, e.Request(EditKind.PlaceSpikes, new Vector2Int(10, 1), 0), "next to the exit");
            _players.Add(new Vector2(12.5f, 2));
            Assert.AreEqual(EditResult.NearPlayer, e.Request(EditKind.PlaceSpikes, new Vector2Int(6, 1), 0), "under a player's feet");
            Assert.AreEqual(EditResult.NoChange, e.Request(EditKind.RemoveSpikes, new Vector2Int(3, 3), 0), "nothing to remove");
            Assert.AreEqual(5, e.Remaining, "rejected requests cost nothing");
        }

        [Test]
        public void PendingEditIsCancelledIfAPlayerWalksUp()
        {
            var g = Flat();
            var e = Editor(g);
            EditResult? cancelled = null;
            e.Cancelled += (_, why) => cancelled = why;
            Assert.AreEqual(EditResult.Scheduled, e.Request(EditKind.PlaceSpikes, new Vector2Int(5, 1), 0));
            Assert.AreEqual(EditResult.Busy, e.Request(EditKind.PlaceSpikes, new Vector2Int(7, 1), 0), "one edit at a time");
            _players.Add(new Vector2(10.5f, 2)); // walked into the warned area
            e.Tick(1f);
            Assert.AreEqual(EditResult.NearPlayer, cancelled);
            Assert.IsFalse(g.Hazard[10, 2]);
        }

        [Test]
        public void CancelledEditKeepsTheBudget()
        {
            var e = Editor(Flat());
            Assert.AreEqual(EditResult.Scheduled, e.Request(EditKind.PlaceSpikes, new Vector2Int(5, 1), 0));
            Assert.AreEqual(4, e.Remaining, "an accepted edit is reserved while it is telegraphed");
            _players.Add(new Vector2(10.5f, 2)); // walked into the warned area
            e.Tick(1f);
            Assert.AreEqual(5, e.Remaining, "it never changed the level, so it is not spent");
            Assert.IsNull(e.Pending);
        }

        [Test]
        public void BudgetRunsOut()
        {
            var e = Editor(Flat(), budget: 2, telegraph: 0);
            for (int i = 0; i < 2; i++)
            {
                Assert.AreEqual(EditResult.Scheduled, e.Request(EditKind.PlaceBlock, new Vector2Int(4 + 2 * i, 3), 0));
                e.Tick(0);
            }
            Assert.AreEqual(EditResult.OutOfBudget, e.Request(EditKind.PlaceBlock, new Vector2Int(9, 3), 0));
        }

        // Edits must keep every live player's way out, not just the spawn's. 30 x 10, floor at y=0, spawn (20,1), exit (27,2).
        // A 3-high wall at x=14 can be jumped; the edit used below (PlaceBlock on x 14-15, y 4-5) lifts it to 5, which cannot.
        // So it hurts a player left of the wall and leaves the spawn (right of it) untouched.
        private static LevelGrid WallWorld(int holeFrom = -1, int holeTo = -1)
        {
            var g = new LevelGrid(30, 10, Vector2Int.zero) { Spawn = new Vector2Int(20, 1), Exit = new Vector2Int(27, 2) };
            for (int x = 0; x < 30; x++) g.Solid[x, 0] = x < holeFrom || x > holeTo;
            for (int y = 1; y <= 3; y++) g.Solid[14, y] = true;
            return g;
        }

        private static readonly Vector2Int WallLift = new(7, 2);

        [Test]
        public void EditThatWallsInALivePlayerIsRejectedEvenIfTheSpawnStaysSolvable()
        {
            var e = Editor(WallWorld(), telegraph: 0);
            Assert.AreEqual(EditResult.Scheduled, e.Request(EditKind.PlaceBlock, WallLift, 0), "no player to strand: fine");

            _players.Add(new Vector2(5.5f, 1)); // left of the wall, can jump it now
            e = Editor(WallWorld(), telegraph: 0);
            Assert.AreEqual(EditResult.Unsolvable, e.Request(EditKind.PlaceBlock, WallLift, 0));
            Assert.AreEqual(5, e.Remaining, "a rejected request costs nothing");
        }

        [Test]
        public void PlayerFallingIntoAPitDoesNotVetoAnEdit()
        {
            // A 2-wide hole at x 9-10 with a ledge beside it at x=8 (left of the wall, so a player there WOULD be stranded by the edit).
            // The faller is over the middle of the hole: no landing cell, so no veto. A version that snapped to the nearest ledge would veto.
            var g = WallWorld(9, 10);
            _players.Add(new Vector2(9.5f, 3));
            Assert.IsNull(g.LandingCell(new Vector2(9.5f, 3)));
            var e = Editor(g, telegraph: 0);
            Assert.AreEqual(EditResult.Scheduled, e.Request(EditKind.PlaceBlock, WallLift, 0));
        }

        [Test]
        public void PlayerStraddlingALedgeEdgeLandsOnTheLedgeAndCountsAsStranded()
        {
            var g = WallWorld(9, 10);
            _players.Add(new Vector2(9.0f, 3)); // half over the hole, half over the ledge at x=8: it lands on the ledge
            Assert.AreEqual(new Vector2Int(8, 1), g.LandingCell(new Vector2(9.0f, 3)));
            var e = Editor(g, telegraph: 0);
            Assert.AreEqual(EditResult.Unsolvable, e.Request(EditKind.PlaceBlock, WallLift, 0));
        }

        [Test]
        public void PlayerTheCheckerAlreadyRejectsDoesNotVetoAnEdit()
        {
            var g = WallWorld(6, 13); // an 8-wide gap: nobody left of it can get out anyway
            _players.Add(new Vector2(3.5f, 1));
            Assert.IsFalse(g.Solvable(_stats, new Vector2Int(3, 1)), "already doomed");
            var e = Editor(g, telegraph: 0);
            Assert.AreEqual(EditResult.Scheduled, e.Request(EditKind.PlaceBlock, WallLift, 0));
        }

        [Test]
        public void RegretIsBestAntagonistMinusProtagonists()
        {
            EpisodeManager.Player P(Team t, float r) => new() { Team = t, Reward = r };
            var players = new[] { P(Team.Protagonist, 0.5f), P(Team.Protagonist, -0.5f), P(Team.Antagonist, 2f), P(Team.Antagonist, -1f), P(Team.None, 9f) };
            Assert.AreEqual(2f, Regret.Of(players), 1e-5f, "best antagonist (2) minus mean protagonist (0)");
            Assert.AreEqual(0f, Regret.Of(new[] { P(Team.Antagonist, 1f) }), "no protagonists: no signal");
        }

        // The telemetry terms: Of is exactly best - mean, and an empty team reports nothing.
        [Test]
        public void RegretPartsAreTheTwoTermsOfRegret()
        {
            EpisodeManager.Player P(Team t, float r) => new() { Team = t, Reward = r };
            var players = new[] { P(Team.Protagonist, 0.5f), P(Team.Protagonist, -0.5f), P(Team.Antagonist, 2f), P(Team.Antagonist, -1f) };
            Assert.IsTrue(Regret.Parts(players, out float best, out float mean));
            Assert.AreEqual(2f, best, 1e-5f);
            Assert.AreEqual(0f, mean, 1e-5f);
            Assert.IsFalse(Regret.Parts(new[] { P(Team.Antagonist, 1f) }, out best, out mean), "no protagonists: nothing to report");
            Assert.AreEqual(0f, best);
        }

        [Test]
        public void TeamStatsAreTheTeamMeanReturnAndFinishedShare()
        {
            EpisodeManager.Player P(Team t, float r, PlayerOutcome o) => new() { Team = t, Reward = r, Outcome = o };
            var players = new[]
            {
                P(Team.Protagonist, 1f, PlayerOutcome.Finished), P(Team.Protagonist, -1f, PlayerOutcome.Dead),
                P(Team.Antagonist, 2f, PlayerOutcome.Finished), P(Team.Antagonist, 1f, PlayerOutcome.Finished),
                P(Team.Antagonist, -1f, PlayerOutcome.Dead), P(Team.Antagonist, 0f, PlayerOutcome.TimedOut), P(Team.None, 9f, PlayerOutcome.Finished),
            };
            Assert.IsTrue(TeamStats.Of(players, Team.Antagonist, out float reward, out float finished));
            Assert.AreEqual(0.5f, reward, 1e-6f);
            Assert.AreEqual(0.5f, finished, 1e-6f);
            Assert.IsTrue(TeamStats.Of(players, Team.Protagonist, out reward, out finished));
            Assert.AreEqual(0f, reward, 1e-6f);
            Assert.AreEqual(0.5f, finished, 1e-6f);
            Assert.IsFalse(TeamStats.Of(new[] { P(Team.Antagonist, 1f, PlayerOutcome.Finished) }, Team.Protagonist, out reward, out finished), "empty team: nothing to report");
            Assert.AreEqual(0f, reward);
            Assert.AreEqual(0f, finished);
        }

        // Cost of a request's checks on training-size levels (Level_00's frame, d0.3), with 0, 3 and 16 live players standing on
        // cells that reach the exit. Every kind at every coarse cell, 10 levels. Logs ms per request that reached the solvability search.
        [Test, Explicit("measurement, ~50 s: run with -testFilter ValidateTiming")]
        public void ValidateTiming()
        {
            var frame = new RectInt(-20, -11, 40, 22);
            var report = new System.Text.StringBuilder("[timing] LevelEditor checks per searched request:");
            foreach (int players in new[] { 0, 3, 16 })
            {
                var rng = new System.Random(1);
                long ticks = 0; int searched = 0, total = 0;
                for (int seed = 1; seed <= 10; seed++)
                {
                    var g = LevelGenerator.Generate(seed, 0.3f, frame, _stats);
                    var cells = new List<Vector2Int>(g.DistancesToExit(_stats).Keys);
                    _players.Clear();
                    for (int i = 0; i < players; i++) { var c = cells[rng.Next(cells.Count)]; _players.Add(new Vector2(c.x + 0.5f, c.y)); }
                    var e = Editor(g, budget: 1000);
                    for (int x = 0; x < e.CoarseWidth; x++)
                    for (int y = 0; y < e.CoarseHeight; y++)
                    for (var kind = EditKind.PlaceBlock; kind <= EditKind.RemoveSpikes; kind++)
                    {
                        var w = System.Diagnostics.Stopwatch.StartNew();
                        var r = e.Request(kind, new Vector2Int(x, y), now: 0);
                        w.Stop(); total++;
                        if (r == EditResult.Scheduled || r == EditResult.Unsolvable) { ticks += w.ElapsedTicks; searched++; }
                        e.Reset(g);
                    }
                }
                double ms = ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                report.Append($"\n  {players,2} players: {ms / Mathf.Max(1, searched):F2} ms x {searched} searched of {total} requests");
            }
            Debug.Log(report);
        }
    }
}
