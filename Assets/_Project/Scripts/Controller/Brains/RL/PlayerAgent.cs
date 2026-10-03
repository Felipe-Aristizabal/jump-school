using System.Collections.Generic;
using RLPlatform.Model;
using Unity.InferenceEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RLPlatform.Controller.Brains
{
    /// <summary>
    /// ML-Agents player brain. The network (MLP now, FlyBrain later) lives in the trainer config, not here.
    /// Observations: velocity, grounded, vector to exit (5 floats) + a 360° 2D ray fan tagging Hazard/Finish (other hits = solid).
    /// Actions: move {left, none, right} x jump {released, held}. Reward: the EpisodeManager's per-player reward, passed on as deltas.
    /// One player resolving ends that agent's ML-Agents episode; the GameObject then sleeps until the shared reset.
    /// </summary>
    public class PlayerAgent : Agent
    {
        public const string Behavior = "Player";
        /// <summary>Behavior name per team: Mastermind sessions train two player policies side by side (PAIRED).</summary>
        public static string BehaviorFor(Team team) => team switch
        {
            Team.Protagonist => "Protagonist",
            Team.Antagonist => "Antagonist",
            _ => Behavior,
        };
        private const float VelocityScale = 25f, DistanceScale = 40f; // ~MaxFallSpeed, ~level width

        private EpisodeManager.Player _me;
        private PlayerMotor _motor;
        private Rigidbody2D _rb;
        private Vector2 _exit; // cached: at scene unload the Exit can die before OnDisable sends the last observation
        private InputAction _move, _jump;
        private float _rewardSeen;
        private bool _jumpWasHeld;

        /// <summary>Configures the ML-Agents components in dependency order: sensors and parameters must exist before the Agent initializes.</summary>
        /// <param name="policy">Trained model to run without a trainer; null = the keyboard heuristic. A connected trainer overrides it.</param>
        public static void AddTo(GameObject player, EpisodeManager episode, EpisodeManager.Player record, ModelAsset policy)
        {
            var bp = player.AddComponent<BehaviorParameters>();
            bp.BehaviorName = BehaviorFor(record.Team);
            bp.Model = policy; // BehaviorType.Default: the trainer if connected, else this model, else the heuristic
            bp.BrainParameters.VectorObservationSize = 5;
            bp.BrainParameters.ActionSpec = ActionSpec.MakeDiscrete(3, 2);

            var rays = player.AddComponent<RayPerceptionSensorComponent2D>();
            rays.DetectableTags = new List<string> { "Hazard", "Finish" };
            rays.MaxRayDegrees = 180; // full circle: pits and spikes are below
            rays.RaysPerDirection = 8; // 17 rays, 22.5° apart
            rays.RayLength = 10;
            rays.SphereCastRadius = 0.2f;
            rays.RayLayerMask = ~LayerMask.GetMask("Player");

            var agent = player.AddComponent<PlayerAgent>();
            agent._me = record;
            episode.PlayerResolved += agent.OnResolved;
            player.AddComponent<DecisionRequester>().DecisionPeriod = 5; // 0.1 s; the action repeats in between
        }

        // Runs again on every re-enable (ML-Agents re-initializes after OnDisable), so it only caches.
        public override void Initialize()
        {
            _motor = GetComponent<PlayerMotor>();
            _rb = GetComponent<Rigidbody2D>();
            _exit = GameObject.FindWithTag("Finish").transform.position; // ponytail: static exit; read it live if the Mastermind ever moves it
            _move = InputSystem.actions.FindAction("Player/Move", true);
            _jump = InputSystem.actions.FindAction("Player/Jump", true);
        }

        public override void OnEpisodeBegin()
        {
            _rewardSeen = 0;
            _jumpWasHeld = false;
        }

        public override void CollectObservations(VectorSensor sensor)
        {
            sensor.AddObservation(_rb.linearVelocity / VelocityScale);
            sensor.AddObservation(_motor.Grounded);
            sensor.AddObservation((_exit - (Vector2)transform.position) / DistanceScale);
        }

        public override void OnActionReceived(ActionBuffers actions)
        {
            var a = actions.DiscreteActions;
            bool jump = a[1] == 1;
            _motor.SetInput(new FrameInput { Move = a[0] - 1, JumpDown = jump && !_jumpWasHeld, JumpHeld = jump });
            _jumpWasHeld = jump;
            PassReward();
        }

        // Keyboard/gamepad: lets a human play through the agent's exact action interface.
        public override void Heuristic(in ActionBuffers actionsOut)
        {
            var a = actionsOut.DiscreteActions;
            float x = _move.ReadValue<Vector2>().x;
            a[0] = x < -0.1f ? 0 : x > 0.1f ? 2 : 1;
            a[1] = _jump.IsPressed() ? 1 : 0;
        }

        private void PassReward()
        {
            AddReward(_me.Reward - _rewardSeen);
            _rewardSeen = _me.Reward;
        }

        private void OnResolved(EpisodeManager.Player p)
        {
            if (p != _me) return;
            PassReward();
            if (p.Outcome == PlayerOutcome.TimedOut) EpisodeInterrupted(); // not a real terminal state: let the trainer bootstrap
            else EndEpisode();
        }
    }
}
