using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RLPlatform.Controller.Brains;
using RLPlatform.Controller.Policies;
using RLPlatform.Model;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RLPlatform.Tests
{
    // Modes, the start countdown, Race respawns and results.
    public class GameStructureTests
    {
        [TearDown]
        public void TearDown()
        {
            GamePause.Clear();
            Time.timeScale = 1f;
        }

        // One Esc reaches both PauseControl and the UI's Cancel (both call GamePause.TryToggle): the second one in a frame is ignored,
        // and the next frame's press works again.
        [UnityTest]
        public IEnumerator PauseTogglesOncePerFrame()
        {
            GamePause.Clear();
            Assert.IsFalse(GamePause.ChangedThisFrame, "nothing changed yet");

            Assert.IsTrue(GamePause.TryToggle(), "pause");
            int paused = GamePause.ChangedFrame;
            Assert.AreEqual(Time.frameCount, paused);
            Assert.IsFalse(GamePause.TryToggle(false), "the same Esc, second path, same frame: ignored");
            Assert.IsTrue(GamePause.Paused);

            yield return null;
            Assert.IsFalse(GamePause.ChangedThisFrame, "a later frame is not 'this frame'");
            Assert.IsFalse(GamePause.TryToggle(true), "already paused: nothing changes");
            Assert.AreEqual(paused, GamePause.ChangedFrame, "a no-op keeps the frame of the real change");
            Assert.IsTrue(GamePause.TryToggle(false), "next frame: resume works");
            Assert.Greater(GamePause.ChangedFrame, paused);
            Assert.IsFalse(GamePause.Paused);

            GamePause.Set(true, userCanToggle: false); // the results card holds the pause
            yield return null;
            Assert.IsFalse(GamePause.TryToggle(false), "the player cannot undo the results hold");
            Assert.IsTrue(GamePause.Paused);
        }

        // Nobody gets a head start: during the countdown no player moves and the episode clock waits.
        [UnityTest]
        public IEnumerator CountdownLocksEveryoneUntilGo()
        {
            yield return Load(s => { s.PlayerBrain = BrainType.ScriptedFSM; s.PlayerCount = 3; s.StartCountdown = 1f; });
            var episode = Object.FindAnyObjectByType<EpisodeManager>();
            var start = episode.Players.Select(p => p.Motor.transform.position.x).ToArray();

            while (episode.CountdownLeft > 0.2f) yield return new WaitForFixedUpdate();
            Assert.AreEqual(0f, episode.Elapsed, "the episode clock must wait for GO");
            for (int i = 0; i < start.Length; i++)
                Assert.AreEqual(start[i], episode.Players[i].Motor.transform.position.x, 1e-3f, "a player moved during the countdown");

            while (episode.CountingDown) yield return new WaitForFixedUpdate();
            for (int i = 0; i < 25; i++) yield return new WaitForFixedUpdate();
            Assert.Greater(episode.Elapsed, 0f);
            Assert.IsTrue(episode.Players.Any(p => Mathf.Abs(p.Motor.transform.position.x - start[0]) > 0.1f), "players should run after GO");
        }

        // Race: the human goes back to the spawn on death, keeps playing and the death is counted.
        [UnityTest]
        public IEnumerator HumanRespawnsAndCountsDeaths()
        {
            yield return Load(s => { s.HumanPlayer = true; s.HumanRespawns = true; s.PlayerCount = 0; });
            var episode = Object.FindAnyObjectByType<EpisodeManager>();
            var human = episode.Players.Single();
            var spawn = (Vector2)GameObject.FindWithTag("Respawn").transform.position;

            human.Motor.ResetState(HazardPosition());
            for (int i = 0; i < 5 && human.Deaths == 0; i++) yield return new WaitForFixedUpdate();

            Assert.AreEqual(1, human.Deaths);
            Assert.AreEqual(PlayerOutcome.Active, human.Outcome, "a respawning human keeps playing");
            Assert.Less(Vector2.Distance(spawn, human.Motor.transform.position), 1.5f, "back at the spawn");
        }

        [Test]
        public void RaceResultRanksByFinishTime()
        {
            EpisodeManager.Player P(PlayerOutcome o, float t) => new() { Outcome = o, ResolveTime = t };
            var human = P(PlayerOutcome.Finished, 10);
            var players = new List<EpisodeManager.Player> { human, P(PlayerOutcome.Finished, 8), P(PlayerOutcome.Finished, 12), P(PlayerOutcome.Dead, 3) };

            var r = RaceResult.For(human, players);
            Assert.AreEqual(2, r.Place, "one agent was faster");
            Assert.AreEqual(4, r.Racers);
            Assert.AreEqual(2, r.AgentsHome);

            human.Outcome = PlayerOutcome.TimedOut;
            Assert.AreEqual(4, RaceResult.For(human, players).Place, "not finishing ranks last");
        }

        [Test]
        public void ModesConfigureTheirRules()
        {
            Assert.AreEqual(GameModes.All.Count, GameModes.All.Select(m => m.Mode).Distinct().Count(), "one definition per mode");
            var race = Configured(GameMode.Race);
            Assert.IsTrue(race.HumanPlayer && race.HumanRespawns && race.StartCountdown > 0 && race.PlayerBrain == BrainType.RL && race.PlayerCount > 0);
            var watch = Configured(GameMode.Watch);
            Assert.IsFalse(watch.HumanPlayer);
            Assert.AreEqual(0f, watch.StartCountdown);
            var versus = Configured(GameMode.Versus);
            bool hasPolicies = PolicyCatalogs.Current.Ids.Contains(versus.MastermindPolicy) && PolicyCatalogs.Current.Ids.Contains(versus.AntagonistPolicy);
            Assert.AreEqual(!hasPolicies, GameModes.Get(GameMode.Versus).Locked, "Versus is locked exactly while a policy it will use is not installed");
            Assert.IsTrue(versus.HumanPlayer && versus.Mastermind == MastermindMode.RL && versus.PlayerCount > 0, "human protagonist + antagonist ghosts + Mastermind");
            Assert.Greater(versus.StartCountdown, 0);
            Assert.AreEqual(1f, versus.MastermindInterval, 1e-6f, "Versus runs the Mastermind at its trained decision interval");
            Assert.AreEqual(20, versus.EpisodeTimeLimit, "and at its trained round length");

            var lab = new SessionSettings { PlayerCount = 7 };
            GameModes.Get(GameMode.Lab).Configure(lab);
            Assert.AreEqual(7, lab.PlayerCount, "Lab keeps hand-tuned settings");
        }

        // Race, Watch and Versus are presets: whatever the Lab (or a stale saved session) left behind must not leak into them.
        [Test]
        public void PresetsDropLabLeftoversButKeepTheLevelChoice()
        {
            foreach (var mode in new[] { GameMode.Race, GameMode.Watch, GameMode.Versus })
            {
                var s = new SessionSettings
                {
                    Policy = "", Seed = 7, Difficulty = 0.9f, LevelSeedBase = 5, LevelCount = 3, MirrorChance = 0.5f, TimeScale = 8,
                    MastermindMinDistance = 9, MastermindInterval = 0.5f, ExitReward = 5, PlayerBrain = BrainType.ScriptedFSM,
                    Level = "Level_03", Levels = LevelSource.Generated, VersusDifficulty = VersusDifficulty.Hard,
                };
                GameModes.Get(mode).Configure(s);

                var d = new SessionSettings();
                Assert.AreEqual("Level_03", s.Level, $"{mode}: the player's level survives");
                Assert.AreEqual(LevelSource.Generated, s.Levels, mode.ToString());
                Assert.AreEqual(VersusDifficulty.Hard, s.VersusDifficulty, mode.ToString());
                Assert.AreEqual(GameModes.Get(mode).DefaultPolicy, s.Policy, $"{mode}: names its policy, never 'None (keyboard)'");
                Assert.AreEqual(d.Seed, s.Seed, mode.ToString());
                Assert.AreEqual(0.9f, s.Difficulty, 1e-6f, $"{mode}: the level screen's Random-levels slider survives");
                Assert.AreEqual(d.LevelCount, s.LevelCount, mode.ToString());
                Assert.AreEqual(d.LevelSeedBase, s.LevelSeedBase, mode.ToString());
                Assert.AreEqual(GameModes.PresetMirrorChance, s.MirrorChance, 1e-6f, $"{mode}: Random levels exit left or right");
                Assert.AreEqual(1f, s.TimeScale, mode.ToString());
                Assert.AreEqual(d.MastermindMinDistance, s.MastermindMinDistance, mode.ToString());
                Assert.AreEqual(mode == GameMode.Versus ? 1f : d.MastermindInterval, s.MastermindInterval, 1e-6f, mode.ToString());
                Assert.AreEqual(d.ExitReward, s.ExitReward, 1e-6f, mode.ToString());
                Assert.AreEqual(BrainType.RL, s.PlayerBrain, mode.ToString());
                if (mode == GameMode.Versus) Assert.AreEqual(8, s.MaxGadgets, "Hard difficulty still picks the budget");
            }

            var lab = new SessionSettings { Seed = 7, Policy = "" };
            GameModes.Get(GameMode.Lab).Configure(lab);
            Assert.AreEqual(7, lab.Seed, "Lab keeps everything");
            Assert.AreEqual("", lab.Policy);
        }

        [Test]
        public void PresetsNeverFreezeThePlayers()
        {
            foreach (var mode in new[] { GameMode.Race, GameMode.Watch, GameMode.Versus })
            {
                var s = new SessionSettings { FrozenPlayers = true };
                GameModes.Get(mode).Configure(s);
                Assert.IsFalse(s.FrozenPlayers, $"{mode} is a preset: it starts from defaults");
            }
            Assert.IsFalse(new SessionSettings().FrozenPlayers);
        }

        // Level_06: Mirror_v1 49%, TwoWay_v1 1%. The override replaces only the preset default, only on that hand-made scene, never in Lab.
        [Test]
        public void LevelPolicyOverridesOnlyThePresetDefaultOnItsScene()
        {
            var race = new SessionSettings { Level = "Level_06" };
            GameModes.Get(GameMode.Race).Configure(race);
            Assert.AreEqual("PlayerPolicy_Mirror_v1", GameModes.PolicyFor(race, race.Policy));
            Assert.AreEqual("PlayerPolicy_Gen_v1", GameModes.PolicyFor(race, "PlayerPolicy_Gen_v1"), "a non-default choice is kept");

            race.Levels = LevelSource.Generated;
            Assert.AreEqual(SessionSettings.DefaultPolicy, GameModes.PolicyFor(race, race.Policy), "generated levels can exit left");

            var other = new SessionSettings { Level = "Level_03" };
            GameModes.Get(GameMode.Watch).Configure(other);
            Assert.AreEqual(SessionSettings.DefaultPolicy, GameModes.PolicyFor(other, other.Policy));

            var lab = new SessionSettings { Level = "Level_06", Policy = SessionSettings.DefaultPolicy };
            Assert.AreEqual(SessionSettings.DefaultPolicy, GameModes.PolicyFor(lab, lab.Policy), "Lab runs what it names");
        }

        // B1b: with FrozenPlayers both teams run their catalog ONNX in Unity (InferenceOnly) even with a trainer connected; without it BehaviorType stays Default.
        [Test]
        public void RLBrainRunsInferenceOnlyOnlyWhenPlayersAreFrozen()
        {
            var catalog = new ResourcesPolicyCatalog();
            var asset = catalog.Find(SessionSettings.DefaultPolicy);
            Assert.NotNull(asset, "the default policy must ship");
            var brain = new RLBrain(catalog);
            var host = new GameObject("episode-host");
            host.SetActive(false); // no Awake/OnEnable: the agents are only configured, never started
            var episode = host.AddComponent<EpisodeManager>();
            var made = new List<GameObject> { host };
            try
            {
                foreach (bool frozen in new[] { false, true })
                foreach (var team in new[] { Team.Protagonist, Team.Antagonist })
                {
                    var s = new SessionSettings { FrozenPlayers = frozen, Mode = GameMode.Lab, Policy = SessionSettings.DefaultPolicy, AntagonistPolicy = SessionSettings.DefaultPolicy };
                    var go = new GameObject($"p-{team}-{frozen}");
                    go.SetActive(false);
                    made.Add(go);
                    brain.Attach(go, new BrainContext(s, episode, new EpisodeManager.Player { Team = team }));

                    var bp = go.GetComponent<Unity.MLAgents.Policies.BehaviorParameters>();
                    Assert.NotNull(bp, $"{team} frozen={frozen}: an agent");
                    Assert.AreEqual(frozen ? Unity.MLAgents.Policies.BehaviorType.InferenceOnly : Unity.MLAgents.Policies.BehaviorType.Default, bp.BehaviorType, $"{team} frozen={frozen}");
                    Assert.AreSame(asset, bp.Model, $"{team} frozen={frozen}: the requested asset");
                    Assert.IsFalse(bp.DeterministicInference, "sampled, like the trainer (B1b D0)");
                }
            }
            finally { foreach (var go in made) Object.DestroyImmediate(go); }
        }

        [Test]
        public void FrozenPlayersAcceptNoFallback()
        {
            Assert.IsNull(RLBrain.FrozenProblem("PlayerPolicy_Mirror_v1", "PlayerPolicy_Mirror_v1", true));
            Assert.IsNotNull(RLBrain.FrozenProblem("Gone_v9", "PlayerPolicy_Mirror_v1", true), "a fallback id is a different network");
            Assert.IsNotNull(RLBrain.FrozenProblem("Gone_v9", null, false), "nothing installed");
            Assert.IsNotNull(RLBrain.FrozenProblem("", "", false), "no id: Lab's keyboard meaning does not apply");
            Assert.IsNotNull(RLBrain.FrozenProblem(null, "PlayerPolicy_Mirror_v1", true));
            Assert.IsNotNull(RLBrain.FrozenProblem("PlayerPolicy_Mirror_v1", "PlayerPolicy_Mirror_v1", false), "listed but not loadable");
        }

        // The motor's clock stops while a player is inactive, so a jump pressed just before dying used to stay "buffered"
        // across the reset and fire on landing at the spawn.
        [UnityTest]
        public IEnumerator ResetStateClearsTheJumpBuffer()
        {
            GameObject prefab = null;
#if UNITY_EDITOR
            prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Players/Player.prefab");
#endif
            Assert.NotNull(prefab);
            yield return Load(s => { s.PlayerCount = 0; s.HumanPlayer = false; });
            var spawn = (Vector2)GameObject.FindWithTag("Respawn").transform.position;
            var motor = Object.Instantiate(prefab, spawn, Quaternion.identity).GetComponent<PlayerMotor>();
            int jumps = 0;
            float landedAfter = -1, resetAt = 0;
            motor.Jumped += () => jumps++;
            motor.Landed += _ => { if (landedAfter < 0) landedAfter = Time.fixedTime - resetAt; };

            motor.SetInput(new FrameInput { JumpDown = true, JumpHeld = true }); // pressed an instant before the reset
            motor.ResetState(spawn);
            resetAt = Time.fixedTime;
            for (int i = 0; i < 25; i++) yield return new WaitForFixedUpdate();

            // The test only means something if the body lands inside the buffer window; otherwise the old bug could not show.
            Assert.GreaterOrEqual(landedAfter, 0f, "the body never landed at the spawn");
            Assert.Less(landedAfter, motor.Stats.JumpBuffer, "the spawn is too high: the landing falls outside the jump-buffer window, so this test cannot catch the bug");
            Assert.IsTrue(motor.Grounded, "the body should be standing at the spawn");
            Assert.AreEqual(0, jumps, "a stale buffered jump fired on landing");
            Object.Destroy(motor.gameObject);
        }

        // Mastermind edit mid-episode: LevelChanged must re-measure each live player's path distance on the new tiles. If it keeps
        // the stale one, the next step pays ProgressWeight x (old - new distance) although the player did nothing.
        [UnityTest]
        public IEnumerator EditThatChangesThePathPaysNoShapingJump()
        {
            yield return Load(s =>
            {
                s.HumanPlayer = true; s.HumanRespawns = false; s.PlayerCount = 0; // an idle body at the spawn
                s.StartCountdown = 0; s.Progress = ProgressMetric.Path; s.ProgressWeight = 0.05f;
            });
            var episode = Object.FindAnyObjectByType<EpisodeManager>();
            var p = episode.Players.Single();
            for (int i = 0; i < 100 && (episode.Elapsed < 0.2f || p.Body.linearVelocity.sqrMagnitude > 1e-4f); i++) yield return new WaitForFixedUpdate();
            Assert.Less(p.Body.linearVelocity.sqrMagnitude, 1e-4f, "the idle body should come to rest");

            var ground = GameObject.Find("Ground").GetComponent<UnityEngine.Tilemaps.Tilemap>();
            var hazards = GameObject.Find("Hazards").GetComponent<UnityEngine.Tilemaps.Tilemap>();
            var grid = LevelGrid.FromTilemaps(ground, hazards, GameObject.FindWithTag("Respawn").transform.position, GameObject.FindWithTag("Finish").transform.position);
            var col = p.Motor.GetComponent<CapsuleCollider2D>();
            float? Dist(LevelGrid g) => new PathProgress(g.DistancesToExit(p.Motor.Stats), col.offset.y - col.size.y / 2).DistanceToExit(p.Motor.transform.position);

            // Find a 2x2 edit away from the player that changes its path distance by at least a tile.
            float? before = Dist(grid);
            Assert.NotNull(before, "the player should have a path to the exit");
            var playerCell = Vector2Int.FloorToInt(p.Motor.transform.position) - grid.Origin;
            RectInt? found = null;
            ILevelEdit chosen = null;
            foreach (var kind in new[] { EditKind.PlaceBlock, EditKind.RemoveBlock })
            {
                var edit = LevelEdits.Get(kind);
                for (int x = 1; x < grid.Width - 2 && found == null; x += 2)
                for (int y = 0; y < grid.Height - 2 && found == null; y += 2)
                {
                    var area = new RectInt(x, y, 2, 2);
                    if (Mathf.Abs(x - playerCell.x) <= 4 && Mathf.Abs(y - playerCell.y) <= 4) continue; // the body is not touched
                    if (!edit.Changes(grid, area)) continue;
                    var copy = grid.Clone();
                    edit.Apply(copy, area);
                    if (Dist(copy) is { } after && Mathf.Abs(after - before.Value) >= 1f) { found = area; chosen = edit; }
                }
                if (found != null) break;
            }
            Assert.NotNull(found, "Level_00 has no edit that changes the path length: pick another level for this test");

            float rewardBefore = p.Reward;
            chosen.Apply(grid, found.Value);
            grid.Paint(ground, hazards, LevelGrid.FirstTile(ground), LevelGrid.FirstTile(hazards), found.Value);
            episode.LevelChanged();
            yield return new WaitForFixedUpdate(); // exactly one episode step on the edited level

            // Stale distance: |delta| >= 0.05 x 1. Re-baselined: only the time penalty (0.001 x 0.02 s) and jitter.
            Assert.Less(Mathf.Abs(p.Reward - rewardBefore), 0.005f, "the edit leaked a shaping jump into the player's reward");
        }

        // A generated level can have no spikes. LevelEditHost.AddTo used to take its tiles from the level on screen and threw
        // MissingReferenceException there, killing the training env. The palette (template tiles) is now passed in.
        [UnityTest]
        public IEnumerator EditHostSurvivesHazardFreeLevelWithPalette()
        {
            yield return Load(s => { s.HumanPlayer = true; s.PlayerCount = 0; s.StartCountdown = 0; });
            var episode = Object.FindAnyObjectByType<EpisodeManager>();
            var ground = GameObject.Find("Ground").GetComponent<UnityEngine.Tilemaps.Tilemap>();
            var hazards = GameObject.Find("Hazards").GetComponent<UnityEngine.Tilemaps.Tilemap>();
            var palette = (Ground: LevelGrid.FirstTile(ground), Hazard: LevelGrid.FirstTile(hazards)); // taken before the map is emptied
            hazards.ClearAllTiles();
            hazards.CompressBounds();

            var stats = episode.Players.Single().Motor.Stats;
            var go = new GameObject("EditHostUnderTest");
            try
            {
                LevelEditHost host = null;
                Assert.DoesNotThrow(() => host = LevelEditHost.AddTo(go, episode, SessionSettings.Current, stats, palette),
                    "an explicit palette must make a spike-free level safe");
                Assert.NotNull(host.Editor);

                var bare = new GameObject("EditHostNoPalette");
                try
                {
                    Assert.Throws<MissingReferenceException>(() => LevelEditHost.AddTo(bare, episode, SessionSettings.Current, stats),
                        "without a palette the empty Hazards map has no tile to reuse");
                }
                finally { Object.Destroy(bare); }
            }
            finally { Object.Destroy(go); }
        }

        private static SessionSettings Configured(GameMode mode)
        {
            var s = new SessionSettings();
            GameModes.Get(mode).Configure(s);
            Assert.AreEqual(mode, s.Mode);
            return s;
        }

        private static Vector2 HazardPosition()
        {
            var hazards = GameObject.Find("Hazards").GetComponent<UnityEngine.Tilemaps.Tilemap>();
            foreach (var c in hazards.cellBounds.allPositionsWithin)
                if (hazards.HasTile(c)) return (Vector2)hazards.GetCellCenterWorld(c) + Vector2.up * 0.6f;
            Assert.Fail("Level_00 has no hazard tiles");
            return default;
        }

        private static IEnumerator Load(System.Action<SessionSettings> configure)
        {
            var s = SessionSettings.Current;
            s.ResetToDefaults();
            s.EpisodeTimeLimit = 30;
            s.TimeScale = 5;
            s.Seed = 1;
            configure(s);
            yield return SceneManager.LoadSceneAsync("Level_00");
        }
    }
}
