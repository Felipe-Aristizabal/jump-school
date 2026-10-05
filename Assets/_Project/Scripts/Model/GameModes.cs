using System.Collections.Generic;
using System.Linq;

namespace RLPlatform.Model
{
    public enum GameMode { Lab, Race, Watch, Versus }

    /// <summary>
    /// One way to play. A mode is a preset over SessionSettings (who plays, how many, which rules), so the level,
    /// spawner and episode rules stay mode-agnostic. Add a mode = add a definition to <see cref="GameModes.All"/>.
    /// </summary>
    public interface IGameModeDefinition
    {
        GameMode Mode { get; }
        string Title { get; }
        string Description { get; }
        /// <summary>Shown but not selectable yet (Versus until the Mastermind ships).</summary>
        bool Locked { get; }
        /// <summary>A short tag on the mode card (e.g. BETA); null for none.</summary>
        string Badge { get; }
        /// <summary>Writes the mode's rules into the session; the level choice is applied afterwards.</summary>
        void Configure(SessionSettings s);
    }

    public static class GameModes
    {
        public static readonly IReadOnlyList<IGameModeDefinition> All = new IGameModeDefinition[]
        {
            new RaceMode(), new WatchMode(), new VersusMode(), new LabMode(),
        };

        public static IGameModeDefinition Get(GameMode mode) => All.First(m => m.Mode == mode);

        /// <summary>Race and Versus: the human waits for the countdown with everyone else, and respawns after dying.</summary>
        internal static void HumanRules(SessionSettings s)
        {
            s.HumanPlayer = true;
            s.HumanRespawns = true;
            s.StartCountdown = 3;
            s.TimeScale = 1;
        }
    }

    public sealed class RaceMode : IGameModeDefinition
    {
        public GameMode Mode => GameMode.Race;
        public string Title => "Race";
        public string Description => "Beat the trained agents to the flag. They run as ghosts beside you.";
        public bool Locked => false;
        public string Badge => null;

        public void Configure(SessionSettings s)
        {
            s.Mode = Mode;
            GameModes.HumanRules(s);
            s.PlayerBrain = BrainType.RL;
            s.PlayerCount = 5;
            s.Mastermind = MastermindMode.Off;
            s.EpisodeTimeLimit = 90;
            s.MaxEpisodes = 0;
        }
    }

    public sealed class WatchMode : IGameModeDefinition
    {
        public GameMode Mode => GameMode.Watch;
        public string Title => "Watch";
        public string Description => "Sit back and watch the agents play, with live stats.";
        public bool Locked => false;
        public string Badge => null;

        public void Configure(SessionSettings s)
        {
            s.Mode = Mode;
            s.HumanPlayer = false;
            s.HumanRespawns = false;
            s.StartCountdown = 0;
            s.PlayerBrain = BrainType.RL;
            s.PlayerCount = 8;
            s.Mastermind = MastermindMode.Off;
            s.EpisodeTimeLimit = 20;
            s.MaxEpisodes = 0;
            s.TimeScale = 1;
        }
    }

    /// <summary>
    /// You against the Mastermind: it edits the level while you play, after a warning, never near you, never making it impossible.
    /// Two antagonist agents run as ghosts (its regret is their return minus yours). Unlocked once a Mastermind policy is stored.
    /// </summary>
    public sealed class VersusMode : IGameModeDefinition
    {
        public GameMode Mode => GameMode.Versus;
        public string Title => "Versus";
        public string Description => "You against the Mastermind, an AI that rebuilds the level while you play.";
        public bool Locked => !System.Linq.Enumerable.Contains(PolicyCatalogs.Current.Ids, new SessionSettings().MastermindPolicy);
        public string Badge => "BETA"; // v0.1 ships a Mastermind stopped mid-training (mastermind_asym_s1, 160k steps)

        public void Configure(SessionSettings s)
        {
            s.Mode = Mode;
            GameModes.HumanRules(s);
            s.Mastermind = MastermindMode.RL;
            s.PlayerBrain = BrainType.RL;
            s.PlayerCount = 2;
            s.EpisodeTimeLimit = 90;
            s.MaxEpisodes = 0;
            (s.MaxGadgets, s.MastermindTelegraph) = s.VersusDifficulty switch
            {
                VersusDifficulty.Easy => (3, 1.5f),
                VersusDifficulty.Hard => (8, 0.6f),
                _ => (5, 1f),
            };
        }
    }

    /// <summary>Every knob by hand (the research setup screen). Keeps whatever the session already holds.</summary>
    public sealed class LabMode : IGameModeDefinition
    {
        public GameMode Mode => GameMode.Lab;
        public string Title => "Lab";
        public string Description => "Every setting by hand: brains, rewards, levels, speed.";
        public bool Locked => false;
        public string Badge => null;

        public void Configure(SessionSettings s) => s.Mode = Mode;
    }
}
