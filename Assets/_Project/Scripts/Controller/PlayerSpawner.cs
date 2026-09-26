using RLPlatform.Model;
using UnityEngine;

namespace RLPlatform.Controller
{
    // ponytail: one-shot spawn from SessionSettings; EpisodeManager (roadmap phase 2) takes over resets and done-tracking.
    public class PlayerSpawner : MonoBehaviour
    {
        [SerializeField] private GameObject _playerPrefab;

        private void Awake()
        {
            var session = SessionSettings.Current;
            Random.InitState(session.Seed != 0 ? session.Seed : System.Environment.TickCount);
            Time.timeScale = session.TimeScale;

            // All players are identical and don't collide with each other, so they share the one spawn point.
            var spawn = GameObject.FindWithTag("Respawn").transform.position;
            for (int i = 0; i < session.PlayerCount; i++)
            {
                var player = Instantiate(_playerPrefab, spawn, Quaternion.identity);
                player.name = "Player_" + i;
                if (session.PlayerBrain == BrainType.Human) player.AddComponent<PlayerHumanInput>();
            }
        }
    }
}
