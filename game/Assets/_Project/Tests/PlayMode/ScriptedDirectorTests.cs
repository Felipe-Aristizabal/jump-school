using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using RLPlatform.Controller.Brains;
using RLPlatform.Model;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RLPlatform.Tests
{
    // B4: the scripted director's placement rules (pure, on a hand-built corridor), its telemetry line and its session field.
    public class ScriptedDirectorTests
    {
        // A 40x4 corridor: floor at y=0, standing cells at y=1, spawn x=1, exit x=38. Distance-to-exit of a standing cell = 38 - x.
        private static PlacementInput Corridor(int lead, params PlacementPlayer[] players)
        {
            var grid = LevelGrid.Parse(new[]
            {
                new string('#', 40),
                "#" + new string('.', 38) + "#",
                "#S" + new string('.', 36) + "E#",
                new string('#', 40),
            });
            var dist = new Dictionary<Vector2Int, float>();
            for (int x = 1; x <= 38; x++) dist[new Vector2Int(x, 1)] = 38 - x;
            return new PlacementInput
            {
                Grid = grid, Distances = dist, Players = players, CoarseCell = 2, CoarseWidth = 20, CoarseHeight = 2,
                Lead = lead, Rng = new System.Random(5),
            };
        }

        private static PlacementPlayer At(float x, Team team, PlayerOutcome outcome = PlayerOutcome.Active) => new(new Vector2(x + 0.5f, 1), team, outcome);

        [Test]
        public void AheadOfLeaderTargetsTheFloorLeadTilesAheadOfTheClosestPlayer()
        {
            // leader at x=12 (distance 26): the first cell at least 10 tiles ahead is x=22 (distance 16), then one coarse cell further per retry
            var input = Corridor(10, At(5, Team.Protagonist), At(12, Team.Protagonist));
            var cells = new AheadOfLeaderPlacement().Candidates(input);
            Assert.AreEqual(4, cells.Count);
            Assert.AreEqual(new Vector2Int(11, 0), cells[0]);
            Assert.AreEqual(new Vector2Int(12, 0), cells[1]);
        }

        [Test]
        public void TeamBlindPlacementIgnoresTeams()
        {
            var a = new AheadOfLeaderPlacement().Candidates(Corridor(10, At(5, Team.Protagonist), At(12, Team.Antagonist)));
            var b = new AheadOfLeaderPlacement().Candidates(Corridor(10, At(5, Team.Antagonist), At(12, Team.None)));
            CollectionAssert.AreEqual(a, b);
            Assert.AreEqual(4, a.Count);
        }

        [Test]
        public void NoActivePlayerMeansNoCandidate()
        {
            var input = Corridor(10, At(12, Team.Protagonist, PlayerOutcome.Dead));
            Assert.AreEqual(0, new AheadOfLeaderPlacement().Candidates(input).Count);
        }

        [Test]
        public void RandomPlacementIsDeterministicForASeedAndInsideTheGrid()
        {
            var one = Corridor(10, At(5, Team.None));
            var two = Corridor(10, At(5, Team.None));
            var a = new RandomPlacement().Candidates(one);
            var b = new RandomPlacement().Candidates(two);
            CollectionAssert.AreEqual(a, b);
            foreach (var c in a) Assert.That(c.x >= 0 && c.x < 20 && c.y >= 0 && c.y < 2, $"{c} outside the coarse grid");
        }

        [Test]
        public void AheadOfProtagonistWaitsUntilTheBestAntagonistIsPastTheTarget()
        {
            var behind = Corridor(10, At(12, Team.Protagonist), At(3, Team.Antagonist));
            Assert.AreEqual(0, new AheadOfProtagonistPlacement().Candidates(behind).Count, "antagonist still behind the target");
            var past = Corridor(10, At(12, Team.Protagonist), At(30, Team.Antagonist));
            var cells = new AheadOfProtagonistPlacement().Candidates(past);
            Assert.AreEqual(new Vector2Int(11, 0), cells[0], "same target as the team-blind rule, once it is safe for the antagonist");
            var finished = Corridor(10, At(12, Team.Protagonist), At(0, Team.Antagonist, PlayerOutcome.Finished));
            Assert.AreEqual(4, new AheadOfProtagonistPlacement().Candidates(finished).Count, "a finished antagonist is past everything");
        }

        [Test]
        public void LeadCoversTheWarningAtTopSpeedPlusTheMinimumDistance()
        {
            var stats = ScriptableObject.CreateInstance<PlayerMotorStats>();
            try
            {
                var rules = new EditRules { TelegraphSeconds = 1f, MinPlayerDistance = 3 };
                Assert.AreEqual(Mathf.CeilToInt(stats.MaxSpeed) + 3 + 1, ScriptedDirector.LeadFor(stats, rules));
            }
            finally { Object.DestroyImmediate(stats); }
        }

        [Test]
        public void TelemetryRecordMatchesRegretAndCountsTeams()
        {
            var players = new List<EpisodeManager.Player>
            {
                new() { Team = Team.Protagonist, Reward = 0.2f, Outcome = PlayerOutcome.Dead },
                new() { Team = Team.Protagonist, Reward = 0.4f, Outcome = PlayerOutcome.Finished },
                new() { Team = Team.Antagonist, Reward = 0.9f, Outcome = PlayerOutcome.Finished },
                new() { Team = Team.Antagonist, Reward = -1f, Outcome = PlayerOutcome.Dead },
            };
            var r = MastermindTelemetry.Build(7, "gen:12", "Scripted", 3, 2, 1, players);
            Assert.AreEqual(Regret.Of(players), r.Regret, 1e-6f);
            Assert.AreEqual(0.9f, r.BestAntagonist, 1e-6f);
            Assert.AreEqual(0.3f, r.MeanProtagonist, 1e-6f);
            Assert.AreEqual((7, 3, 2, 1), (r.Episode, r.Scheduled, r.Applied, r.Cancelled));
            Assert.AreEqual(0.5f, r.ProSuccess, 1e-6f);
            Assert.AreEqual(0.5f, r.AntaSuccess, 1e-6f);
            Assert.AreEqual((1, 1), (r.ProDead, r.AntaDead));
            StringAssert.Contains("\"AntaDead\":1", JsonUtility.ToJson(r));
            StringAssert.DoesNotContain("\n", JsonUtility.ToJson(r));
        }

        [Test]
        public void TelemetryWithOneTeamEmptyHasZeroRegret()
        {
            var players = new List<EpisodeManager.Player> { new() { Team = Team.None, Reward = 1f, Outcome = PlayerOutcome.Finished } };
            var r = MastermindTelemetry.Build(0, "Level_00", "RL", 0, 0, 0, players);
            Assert.AreEqual(0f, r.Regret);
            Assert.AreEqual(0f, r.ProSuccess);
        }

        [Test]
        public void DirectorPlacementDefaultsRoundTripsAndPresetsResetIt()
        {
            var s = new SessionSettings();
            Assert.AreEqual(DirectorPlacement.AheadOfLeader, s.DirectorPlacement);
            Assert.AreEqual(1, SessionSettings.CurrentVersion, "additive field: no schema bump");

            var read = new SessionSettings();
            JsonUtility.FromJsonOverwrite("{\"Mastermind\":1,\"DirectorPlacement\":2}", read);
            Assert.AreEqual(MastermindMode.Scripted, read.Mastermind);
            Assert.AreEqual(DirectorPlacement.AheadOfProtagonist, read.DirectorPlacement);
            var copy = JsonUtility.FromJson<SessionSettings>(JsonUtility.ToJson(read));
            Assert.AreEqual(DirectorPlacement.AheadOfProtagonist, copy.DirectorPlacement);

            foreach (var mode in new[] { GameMode.Race, GameMode.Watch, GameMode.Versus })
            {
                var t = new SessionSettings { Mastermind = MastermindMode.Scripted, DirectorPlacement = DirectorPlacement.Random };
                GameModes.Get(mode).Configure(t);
                Assert.AreEqual(DirectorPlacement.AheadOfLeader, t.DirectorPlacement, $"{mode} preset resets it");
                Assert.AreNotEqual(MastermindMode.Scripted, t.Mastermind, $"{mode} never plays the director");
            }
        }

        // Integration on a hand-built level, no scene: the real placement -> LevelEditor.Request -> Tick path, and the telemetry counters fed by its events.
        [Test]
        public void DirectorWithBudgetAppliesAnEditAndTelemetryCountsTheRealEvents()
        {
            var stats = ScriptableObject.CreateInstance<PlayerMotorStats>();
            try
            {
                var grid = LevelGrid.Parse(new[]
                {
                    new string('#', 40),
                    "#" + new string('.', 38) + "#",
                    "#" + new string('.', 38) + "#",
                    "#" + new string('.', 38) + "#",
                    "#S" + new string('.', 36) + "E#",
                    new string('#', 40),
                });
                var rules = new EditRules { Budget = 3, TelegraphSeconds = 0.2f, MinPlayerDistance = 1, CoarseCell = 2, ProtectedRadius = 2 };
                var feet = new List<Vector2> { new(12.5f, 1f) };
                var editor = new LevelEditor(grid, stats, rules, () => feet);
                var telemetry = new MastermindTelemetry(editor, "Scripted");
                int applied = 0;
                editor.Applied += _ => applied++;

                PlacementInput Input() => new()
                {
                    Grid = editor.Grid, Distances = editor.Grid.DistancesToExit(stats),
                    Players = new[] { new PlacementPlayer(feet[0], Team.Protagonist, PlayerOutcome.Active) },
                    CoarseCell = rules.CoarseCell, CoarseWidth = editor.CoarseWidth, CoarseHeight = editor.CoarseHeight,
                    Lead = ScriptedDirector.LeadFor(stats, rules), Rng = new System.Random(5),
                };

                var first = ScriptedDirector.RequestFirstFair(editor, new AheadOfLeaderPlacement(), Input(), 0f);
                Assert.AreEqual(EditResult.Scheduled, first, "the director must get one edit accepted on a plain corridor");
                Assert.AreEqual((1, 0, 0), telemetry.Counts);
                editor.Tick(0.3f);
                Assert.AreEqual(1, applied, "the due edit is applied");
                Assert.AreEqual((1, 1, 0), telemetry.Counts);
                bool anySpikes = false;
                foreach (var h in editor.Grid.Hazard) anySpikes |= h;
                Assert.IsTrue(anySpikes, "the applied edit put spikes on the grid");

                // A second edit goes stale: the player walks next to it before it is due, so it is cancelled and refunded.
                var second = ScriptedDirector.RequestFirstFair(editor, new AheadOfLeaderPlacement(), Input(), 1f);
                Assert.AreEqual(EditResult.Scheduled, second);
                var target = editor.Pending.WorldArea;
                feet[0] = new Vector2(target.x + 0.5f, 1f);
                editor.Tick(1.3f);
                Assert.AreEqual((2, 1, 1), telemetry.Counts);
                Assert.AreEqual(2, editor.Remaining, "a cancelled edit is refunded");
            }
            finally { Object.DestroyImmediate(stats); }
        }

        [Test]
        public void FeetOffsetIsOneSharedValue()
        {
            Assert.AreEqual(new Vector2(3f, 2f - LevelEditHost.FeetOffset), LevelEditHost.FeetOf(new Vector2(3f, 2f)));
        }

        [TearDown]
        public void TearDown()
        {
            GamePause.Clear();
            Time.timeScale = 1f;
        }

        private static IEnumerator Load(int gadgets)
        {
            var s = SessionSettings.Current;
            s.ResetToDefaults();
            s.Seed = 1;
            s.Levels = LevelSource.Scene;
            s.PlayerCount = 4;
            s.PlayerBrain = BrainType.ScriptedFSM;
            s.HumanPlayer = false;
            s.Mastermind = MastermindMode.Scripted;
            s.MaxGadgets = gadgets;
            s.MastermindInterval = 0.2f;
            s.MastermindTelegraph = 0.2f;
            s.MastermindMinDistance = 1;
            s.StartCountdown = 0;
            s.EpisodeTimeLimit = 0;
            yield return SceneManager.LoadSceneAsync("Level_00");
            yield return null;
        }

        [UnityTest]
        public IEnumerator ZeroBudgetMakesNoRequests()
        {
            yield return Load(0);
            var editor = Object.FindAnyObjectByType<LevelEditHost>().Editor;
            int telegraphed = 0;
            editor.Telegraphed += _ => telegraphed++;
            yield return new WaitForSeconds(2f);
            Assert.AreEqual(0, telegraphed);
            Assert.AreEqual(0, editor.Remaining);
        }

        [UnityTest]
        public IEnumerator BudgetBoundsTheEditsPerEpisode()
        {
            yield return Load(3);
            var episode = Object.FindAnyObjectByType<EpisodeManager>();
            var editor = Object.FindAnyObjectByType<LevelEditHost>().Editor;
            int telegraphed = 0, peak = 0;
            // A cancelled edit (invalid when due) is refunded by LevelEditor, so the budget bounds telegraphs minus cancellations (= applied + pending).
            editor.Telegraphed += _ => peak = Mathf.Max(peak, ++telegraphed);
            editor.Cancelled += (_, __) => telegraphed--;
            episode.Respawned += () => telegraphed = 0;
            yield return new WaitForSeconds(3f);
            Assert.LessOrEqual(peak, 3, "every request goes through LevelEditor, which enforces the budget");
            Assert.GreaterOrEqual(editor.Remaining, 0);
        }
    }
}
