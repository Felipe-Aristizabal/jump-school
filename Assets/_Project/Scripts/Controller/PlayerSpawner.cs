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
            int seed = session.Seed != 0 ? session.Seed : System.Environment.TickCount;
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
            void Spawn(BrainType brain, string name)
            {
                var player = Instantiate(_playerPrefab, spawn, Quaternion.identity);
                player.name = name;
                var record = episode.Add(player.GetComponent<PlayerMotor>(), brain);
                record.RespawnsOnDeath = brain == BrainType.Human && session.HumanRespawns;
                brains.Attach(brain, player, new BrainContext(session, episode, record));
            }
            if (session.HumanPlayer) Spawn(BrainType.Human, "Player_Human");
            for (int i = 0; i < session.PlayerCount; i++) Spawn(session.PlayerBrain, "Player_" + i);
        }
    }
}
