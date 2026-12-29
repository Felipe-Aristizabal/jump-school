using System.Collections.Generic;
using JumpSchool.Controller.Networks;
using JumpSchool.Model;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace JumpSchool.Controller.Brains
{
    /// <summary>What a Mastermind gets when it is installed in a level.</summary>
    public readonly struct MastermindContext
    {
        public readonly SessionSettings Session;
        public readonly EpisodeManager Episode;
        public readonly PlayerMotorStats Stats;
        public readonly (TileBase Ground, TileBase Hazard)? Palette;

        public MastermindContext(SessionSettings session, EpisodeManager episode, PlayerMotorStats stats, (TileBase Ground, TileBase Hazard)? palette)
        {
            Session = session;
            Episode = episode;
            Stats = stats;
            Palette = palette;
        }
    }

    /// <summary>Decides level edits. Acts only through host.Editor (LevelEditor.Request), so every kind plays by the same edit rules.</summary>
    public interface IMastermindBrain
    {
        void Attach(LevelEditHost host, in MastermindContext context);
    }

    /// <summary>
    /// MastermindMode → brain. The registry creates the LevelEditHost (every Mastermind edits through it); the brain is the driver.
    /// A mode with no entry (Off) plays no Mastermind: no host, no teams, no log.
    /// </summary>
    public sealed class MastermindRegistry
    {
        private readonly Dictionary<MastermindMode, IMastermindBrain> _brains = new();

        public MastermindRegistry Register(MastermindMode mode, IMastermindBrain brain)
        {
            _brains[mode] = brain;
            return this;
        }

        /// <summary>True when a Mastermind plays in this mode (the spawner then splits the players into teams).</summary>
        public bool Has(MastermindMode mode) => _brains.ContainsKey(mode);

        /// <returns>The installed host, or null when the mode has no Mastermind.</returns>
        public LevelEditHost Install(MastermindMode mode, in MastermindContext context)
        {
            if (!_brains.TryGetValue(mode, out var brain)) return null;
            var host = LevelEditHost.AddTo(new GameObject("Mastermind"), context.Episode, context.Session, context.Stats, context.Palette);
            brain.Attach(host, context);
            new MastermindTelemetry(context.Episode, host.Editor, mode.ToString()); // subscribes itself: one [mastermind] line per episode
            return host;
        }

        public static MastermindRegistry CreateDefault(INetworkLibrary networks) => new MastermindRegistry()
            .Register(MastermindMode.RL, new RLMastermindBrain(networks));
    }

    /// <summary>The trained level changer. In the game it plays with its own network; in training (players without pupils) the trainer decides.</summary>
    public sealed class RLMastermindBrain : IMastermindBrain
    {
        private readonly INetworkLibrary _networks;

        public RLMastermindBrain(INetworkLibrary networks) => _networks = networks;

        public void Attach(LevelEditHost host, in MastermindContext context) =>
            MastermindAgent.AddTo(host.gameObject, context.Episode, host, _networks.Find(context.Session.Pupils.Length > 0 ? SessionSettings.MastermindNetwork : null));
    }
}
