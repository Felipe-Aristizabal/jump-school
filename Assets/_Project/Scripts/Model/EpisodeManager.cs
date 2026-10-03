using System;
using System.Collections.Generic;
using UnityEngine;

namespace RLPlatform.Model
{
    public enum PlayerOutcome { Active, Finished, Dead, TimedOut }

    public static class Rewards
    {
        /// <param name="progress">Distance to the exit gained this step (negative when moving away).</param>
        public static float Step(SessionSettings s, float progress, float dt) => s.ProgressWeight * progress - s.TimePenalty * dt;

        public static float Terminal(SessionSettings s, PlayerOutcome outcome) =>
            outcome == PlayerOutcome.Finished ? s.ExitReward :
            outcome == PlayerOutcome.Dead ? s.DeathPenalty : 0f;
    }

    [Serializable]
    public struct EpisodeSummary
    {
        public int Episode, Finished, Dead, TimedOut;
        public int AgentSteps; // fixed steps summed over players while active: the throughput unit
        public string Level;   // scene name, or "gen:<seed>" for generated levels
        public float Duration, MeanReward;
    }

    /// <summary>
    /// Episode rules (master plan §0, §2): players resolve individually (exit, hazard, time limit) and stop acting.
    /// The episode ends only when all have resolved, then every player is reset in place at the spawn point.
    /// </summary>
    public class EpisodeManager : MonoBehaviour
    {
        public class Player
        {
            public PlayerMotor Motor;
            public BrainType Brain; // who drives it: presentation (ghosts, camera) and per-brain stats
            public Rigidbody2D Body;
            public PlayerOutcome Outcome;
            public float Reward; // accumulated this episode; brains read deltas from here
            public float Distance;
        }

        public event Action<Player> PlayerResolved; // fired before the player goes inactive
        public event Action<EpisodeSummary> EpisodeEnded;
        public event Action<int> Resetting; // (next episode) before players respawn: the moment to swap the level
        public event Action Respawned;      // after every player is back at the spawn, active
        public string LevelName;            // written into each EpisodeSummary
        public int Episode { get; private set; }
        public float Elapsed { get; private set; }
        public IReadOnlyList<Player> Players => _players;

        private readonly List<Player> _players = new();
        private readonly List<Collider2D> _contacts = new();
        private readonly ContactFilter2D _anyContact = new ContactFilter2D().NoFilter(); // triggers included
        private SessionSettings _s;
        private Vector2 _spawn, _exit;
        private int _agentSteps;

        private void Awake()
        {
            _s = SessionSettings.Current;
            LevelName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            ReadLandmarks();
        }

        private void ReadLandmarks()
        {
            _spawn = GameObject.FindWithTag("Respawn").transform.position;
            _exit = GameObject.FindWithTag("Finish").transform.position;
        }

        public Player Add(PlayerMotor motor, BrainType brain)
        {
            var p = new Player { Motor = motor, Brain = brain, Body = motor.GetComponent<Rigidbody2D>(), Distance = DistanceToExit(motor) };
            _players.Add(p);
            return p;
        }

        private void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            Elapsed += dt;
            bool timeUp = _s.EpisodeTimeLimit > 0 && Elapsed >= _s.EpisodeTimeLimit;
            bool allResolved = true;

            foreach (var p in _players)
            {
                if (p.Outcome != PlayerOutcome.Active) continue;
                _agentSteps++;

                float d = DistanceToExit(p.Motor);
                p.Reward += Rewards.Step(_s, p.Distance - d, dt);
                p.Distance = d;

                var outcome = Touching(p, "Finish") ? PlayerOutcome.Finished :
                              Touching(p, "Hazard") ? PlayerOutcome.Dead :
                              timeUp ? PlayerOutcome.TimedOut : PlayerOutcome.Active;
                if (outcome == PlayerOutcome.Active) { allResolved = false; continue; }

                p.Outcome = outcome;
                p.Reward += Rewards.Terminal(_s, outcome);
                PlayerResolved?.Invoke(p);
                p.Motor.gameObject.SetActive(false); // resolved players stop acting; the rest keep playing
            }

            if (allResolved && _players.Count > 0) EndEpisode();
        }

        private void EndEpisode()
        {
            var summary = new EpisodeSummary { Episode = Episode, Duration = Elapsed, AgentSteps = _agentSteps, Level = LevelName };
            foreach (var p in _players)
            {
                if (p.Outcome == PlayerOutcome.Finished) summary.Finished++;
                else if (p.Outcome == PlayerOutcome.Dead) summary.Dead++;
                else summary.TimedOut++;
                summary.MeanReward += p.Reward / _players.Count;
            }
            // ponytail: the log line is the telemetry. mlagents-learn keeps each env's log in results/<run-id>/run_logs; parse those.
            Debug.Log("[episode] " + JsonUtility.ToJson(summary));
            EpisodeEnded?.Invoke(summary);

            Episode++;
            Elapsed = 0;
            _agentSteps = 0;
            Resetting?.Invoke(Episode);
            ReadLandmarks();
            foreach (var p in _players)
            {
                p.Motor.gameObject.SetActive(true);
                p.Motor.ResetState(_spawn);
                p.Outcome = PlayerOutcome.Active;
                p.Reward = 0;
                p.Distance = DistanceToExit(p.Motor);
            }
            Respawned?.Invoke();
        }

        // Contacts from the last physics step, so gadgets the Mastermind spawns later count by tag alone.
        private bool Touching(Player p, string tag)
        {
            p.Body.GetContacts(_anyContact, _contacts);
            foreach (var c in _contacts) if (c.CompareTag(tag)) return true;
            return false;
        }

        // ponytail: straight-line distance; switch to path distance from the reachability checker when levels need detours.
        private float DistanceToExit(PlayerMotor m) => Vector2.Distance(m.transform.position, _exit);
    }
}
