using System.Collections.Generic;
using NUnit.Framework;
using RLPlatform.Model;
using UnityEngine;

namespace RLPlatform.Tests
{
    // M5: the edit rules the Mastermind plays by (identical in training and Versus) and its regret reward.
    public class MastermindTests
    {
        private PlayerMotorStats _stats;
        private readonly List<Vector2> _players = new();

        [OneTimeSetUp]
        public void LoadStats()
        {
#if UNITY_EDITOR
            _stats = UnityEditor.AssetDatabase.LoadAssetAtPath<PlayerMotorStats>("Assets/_Project/Data/PlayerMotorStats_Default.asset");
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

        [Test]
        public void RegretIsBestAntagonistMinusProtagonists()
        {
            EpisodeManager.Player P(Team t, float r) => new() { Team = t, Reward = r };
            var players = new[] { P(Team.Protagonist, 0.5f), P(Team.Protagonist, -0.5f), P(Team.Antagonist, 2f), P(Team.Antagonist, -1f), P(Team.None, 9f) };
            Assert.AreEqual(2f, Regret.Of(players), 1e-5f, "best antagonist (2) minus mean protagonist (0)");
            Assert.AreEqual(0f, Regret.Of(new[] { P(Team.Antagonist, 1f) }), "no protagonists: no signal");
        }
    }
}
