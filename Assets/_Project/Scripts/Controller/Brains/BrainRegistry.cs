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

    /// <summary>ML-Agents player running SessionSettings.Policy. No policy and no trainer: the keyboard heuristic drives it.</summary>
    public sealed class RLBrain : IPlayerBrain
    {
        private readonly IPolicySource _policies;

        public RLBrain(IPolicySource policies) => _policies = policies;

        public void Attach(GameObject player, in BrainContext context)
        {
            var s = context.Session;
            string policy = context.Record.Team == Team.Antagonist ? s.AntagonistPolicy : s.Policy;
            PlayerAgent.AddTo(player, context.Episode, context.Record, _policies.Find(policy));
        }
    }
}
