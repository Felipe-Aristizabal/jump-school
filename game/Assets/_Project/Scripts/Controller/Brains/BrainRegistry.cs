using System;
using System.Collections.Generic;
using RLPlatform.Controller.Policies;
using RLPlatform.Model;
using UnityEngine;

namespace RLPlatform.Controller.Brains
{
    /// <summary>What a brain gets when it takes over a freshly spawned player.</summary>
    public readonly struct BrainContext
    {
        public readonly SessionSettings Session;
        public readonly EpisodeManager Episode;
        public readonly EpisodeManager.Player Record;

        public BrainContext(SessionSettings session, EpisodeManager episode, EpisodeManager.Player record)
        {
            Session = session;
            Episode = episode;
            Record = record;
        }
    }

    /// <summary>Attaches one kind of driver to a player. Drivers act only through PlayerMotor.SetInput.</summary>
    public interface IPlayerBrain
    {
        void Attach(GameObject player, in BrainContext context);
    }

    /// <summary>
    /// BrainType → brain. New brains (Protagonist/Antagonist, …) register here instead of growing a switch in the spawner.
    /// </summary>
    public sealed class BrainRegistry
    {
        private readonly Dictionary<BrainType, IPlayerBrain> _brains = new();

        public BrainRegistry Register(BrainType type, IPlayerBrain brain)
        {
            _brains[type] = brain;
            return this;
        }

        public void Attach(BrainType type, GameObject player, in BrainContext context)
        {
            if (!_brains.TryGetValue(type, out var brain)) throw new ArgumentException($"No brain registered for {type}");
            brain.Attach(player, context);
        }

        public static BrainRegistry CreateDefault(IPolicySource policies) => new BrainRegistry()
            .Register(BrainType.Human, new HumanBrain())
            .Register(BrainType.ScriptedFSM, new ScriptedFSMBrain())
            .Register(BrainType.RL, new RLBrain(policies));
    }

    public sealed class HumanBrain : IPlayerBrain
    {
        public void Attach(GameObject player, in BrainContext context) => player.AddComponent<PlayerHumanInput>();
    }

    public sealed class ScriptedFSMBrain : IPlayerBrain
    {
        public void Attach(GameObject player, in BrainContext context) => player.AddComponent<ScriptedBrain>();
    }

    /// <summary>
    /// ML-Agents player running SessionSettings.Policy (AntagonistPolicy for antagonists). An id that is not installed falls
    /// back to the role's default, then the mode's default, then the scripted brain (<see cref="PolicyFallback"/>; with a trainer connected the agent is kept, model-less, for it to drive); never the keyboard.
    /// Only an explicit empty Policy in Lab means "no model": the keyboard heuristic drives the agents.
    /// </summary>
    public sealed class RLBrain : IPlayerBrain
    {
        private readonly IPolicySource _policies;

        public RLBrain(IPolicySource policies) => _policies = policies;

        /// <summary>Why FrozenPlayers cannot run the requested policy (no fallback is allowed: it would be a different network), or null when it can.</summary>
        /// <param name="resolved">What <see cref="PolicyFallback.Resolve"/> returned; <paramref name="modelLoaded"/> says the catalog gave a ModelAsset for it.</param>
        public static string FrozenProblem(string requested, string resolved, bool modelLoaded)
        {
            if (string.IsNullOrEmpty(requested)) return "FrozenPlayers needs an explicit policy id (Policy / AntagonistPolicy); an empty id is not allowed";
            if (resolved != requested) return $"FrozenPlayers needs '{requested}' installed, but it resolved to '{resolved ?? "null"}'; no fallback allowed";
            if (!modelLoaded) return $"FrozenPlayers: '{requested}' is listed but its ModelAsset could not be loaded";
            return null;
        }

        public void Attach(GameObject player, in BrainContext context)
        {
            var s = context.Session;
            bool antagonist = context.Record.Team == Team.Antagonist;
            string requested = GameModes.PolicyFor(s, antagonist ? s.AntagonistPolicy : s.Policy); // Lab (training, frozen teams) is never overridden
            string modeDefault = GameModes.Get(s.Mode).DefaultPolicy;
            string roleDefault = antagonist ? SessionSettings.DefaultAntagonistPolicy : modeDefault;
            string id = PolicyFallback.Resolve(_policies, requested, !antagonist && s.Mode == GameMode.Lab, roleDefault, modeDefault); // (catalog, id, "" means keyboard, fallbacks...)

            if (s.FrozenPlayers)
            {
                // Frozen teams must run exactly the named network: a fallback would silently run another one, and a model-less agent would reach the trainer.
                var model = id == requested ? _policies.Find(id) : null;
                string problem = FrozenProblem(requested, id, model != null);
                if (problem != null)
                {
                    Debug.LogError($"[policy] {(antagonist ? "antagonist" : "protagonist")} team: {problem}");
                    if (Application.isBatchMode) Application.Quit(1); // the SessionBootstrap pattern: a training run must fail, not train the wrong network
                    return;
                }
                PlayerAgent.AddTo(player, context.Episode, context.Record, model, inferenceOnly: true);
                return;
            }
            if (id == null && Unity.MLAgents.Academy.Instance.IsCommunicatorOn)
            {
                // A trainer is connected: the agent must exist for it to drive (the scripted fallback is for inference only).
                PlayerAgent.AddTo(player, context.Episode, context.Record, null);
                return;
            }
            if (id == null)
            {
                Debug.LogWarning($"[policy] '{requested}' and its defaults are not installed; {player.name} plays the scripted brain");
                new ScriptedFSMBrain().Attach(player, context);
                return;
            }
            if (id != requested) Debug.LogWarning($"[policy] '{requested}' is not installed; {player.name} runs '{id}'");
            PlayerAgent.AddTo(player, context.Episode, context.Record, _policies.Find(id));
        }
    }
}
