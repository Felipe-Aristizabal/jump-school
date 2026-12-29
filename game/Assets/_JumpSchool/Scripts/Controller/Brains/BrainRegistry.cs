using System;
using System.Collections.Generic;
using JumpSchool.Controller.Networks;
using JumpSchool.Model;
using UnityEngine;

namespace JumpSchool.Controller.Brains
{
    /// <summary>What a brain gets when it takes over a new player.</summary>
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

    /// <summary>Attaches one kind of driver to a player. A driver acts only through PlayerMotor.SetInput.</summary>
    public interface IPlayerBrain
    {
        void Attach(GameObject player, in BrainContext context);
    }

    /// <summary>Which brain belongs to which <see cref="BrainType"/>. A new kind of brain is registered here.</summary>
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
            if (!_brains.TryGetValue(type, out var brain)) throw new ArgumentException($"No brain is registered for {type}.");
            brain.Attach(player, context);
        }

        public static BrainRegistry CreateDefault(INetworkLibrary networks) => new BrainRegistry()
            .Register(BrainType.Human, new HumanBrain())
            .Register(BrainType.Bot, new BotBrain())
            .Register(BrainType.RL, new NetworkBrain(networks));
    }

    public sealed class HumanBrain : IPlayerBrain
    {
        public void Attach(GameObject player, in BrainContext context) => player.AddComponent<PlayerHumanInput>();
    }

    public sealed class BotBrain : IPlayerBrain
    {
        public void Attach(GameObject player, in BrainContext context) => player.AddComponent<PlayerBot>();
    }

    /// <summary>A pupil plays with its own network. A player without a pupil waits for a trainer, which then makes its decisions.</summary>
    public sealed class NetworkBrain : IPlayerBrain
    {
        private readonly INetworkLibrary _networks;

        public NetworkBrain(INetworkLibrary networks) => _networks = networks;

        public void Attach(GameObject player, in BrainContext context) =>
            PlayerAgent.AddTo(player, context.Episode, context.Record, _networks.Find(context.Record.Pupil));
    }
}
