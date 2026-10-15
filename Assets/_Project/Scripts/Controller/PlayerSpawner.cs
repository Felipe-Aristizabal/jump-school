using RLPlatform.Controller.Brains;
using RLPlatform.Controller.Policies;
using RLPlatform.Model;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RLPlatform.Controller
{
    /// <summary>Starts a session from SessionSettings: seeds, spawns the players with their brain, and hands them to the EpisodeManager.</summary>
    public class PlayerSpawner : MonoBehaviour
    {
        [SerializeField] private GameObject _playerPrefab;

        private void Awake()
        {
            var session = SessionSettings.Current;
            // Seed 0 = random: a Guid, not TickCount, so parallel training envs started in the same millisecond get different level streams.
            int seed = session.Seed != 0 ? session.Seed : System.Guid.NewGuid().GetHashCode();
            Random.InitState(seed);
            Time.timeScale = session.TimeScale;
            // Run manifest: the full config plus the seed actually used, so any run can be repeated.
            Debug.Log($"[session] seed={seed} scene={SceneManager.GetActiveScene().name} source={SessionSettings.CommandLinePath ?? "menu"} {JsonUtility.ToJson(session)}");

            // Generated levels are painted before the EpisodeManager reads the spawn and exit.
            GeneratedLevels levels = null;
            if (session.Levels == LevelSource.Generated)
            {
                levels = new GeneratedLevels(session, seed, _playerPrefab.GetComponent<PlayerMotor>().Stats);
                levels.Build(0);
            }

            var episode = gameObject.AddComponent<EpisodeManager>();
            if (levels != null)
            {
                episode.LevelName = levels.Name;
                episode.Resetting += next => { levels.Build(next); episode.LevelName = levels.Name; };
            }
            float wallStart = Time.realtimeSinceStartup;
            int frameStart = Time.frameCount;
            long agentSteps = 0;
            episode.EpisodeEnded += summary =>
            {
                agentSteps += summary.AgentSteps;
                if (session.MaxEpisodes <= 0 || summary.Episode + 1 < session.MaxEpisodes) return;

                float wall = Time.realtimeSinceStartup - wallStart;
                Debug.Log($"[perf] episodes={summary.Episode + 1} agentSteps={agentSteps} wall={wall:F1}s stepsPerSec={agentSteps / wall:F0} fps={(Time.frameCount - frameStart) / wall:F0} timeScale={Time.timeScale}");
                if (Application.isBatchMode) Application.Quit();
                else SceneManager.LoadScene("MainMenu");
            };

            // All players are identical and don't collide with each other, so they share the one spawn point.
            var brains = BrainRegistry.CreateDefault(ResourcesPolicyCatalog.Shared);
            var spawn = GameObject.FindWithTag("Respawn").transform.position;
            bool mastermind = session.Mastermind == MastermindMode.RL;
            void Spawn(BrainType brain, string name, Team team)
            {
                var player = Instantiate(_playerPrefab, spawn, Quaternion.identity);
                player.name = name;
                var record = episode.Add(player.GetComponent<PlayerMotor>(), brain);
                record.RespawnsOnDeath = brain == BrainType.Human && session.HumanRespawns;
                record.Team = team;
                brains.Attach(brain, player, new BrainContext(session, episode, record));
            }
            // With a Mastermind: the human is the protagonist (Versus) and every agent an antagonist; without a human the
            // agents split in half, protagonists first (PAIRED training).
            if (session.HumanPlayer) Spawn(BrainType.Human, "Player_Human", mastermind ? Team.Protagonist : Team.None);
            for (int i = 0; i < session.PlayerCount; i++)
            {
                var team = !mastermind ? Team.None : session.HumanPlayer || i >= session.PlayerCount / 2 ? Team.Antagonist : Team.Protagonist;
                Spawn(session.PlayerBrain, $"Player_{i}{(team == Team.None ? "" : "_" + team)}", team);
            }

            if (mastermind)
            {
                var host = LevelEditHost.AddTo(new GameObject("Mastermind"), episode, session, _playerPrefab.GetComponent<PlayerMotor>().Stats);
                MastermindAgent.AddTo(host.gameObject, episode, host, ResourcesPolicyCatalog.Shared.Find(session.MastermindPolicy));
            }
        }
    }
}
