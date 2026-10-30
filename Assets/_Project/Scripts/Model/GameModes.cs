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
        /// <summary>The player policy the mode runs, and the fallback when a session names one that is not installed (see <see cref="PolicyFallback"/>).</summary>
        string DefaultPolicy { get; }
        /// <summary>
        /// Writes the mode's rules into the session; the level choice is applied afterwards. Race, Watch and Versus start from
        /// defaults (keeping only <see cref="SessionSettings.KeepChoicesOf"/>), so Lab leftovers never leak into them.
        /// </summary>
        void Configure(SessionSettings s);
    }

    public static class GameModes
    {
        public static readonly IReadOnlyList<IGameModeDefinition> All = new IGameModeDefinition[]
        {
            new RaceMode(), new WatchMode(), new VersusMode(), new LabMode(),
        };

        public static IGameModeDefinition Get(GameMode mode) => All.First(m => m.Mode == mode);

        /// <summary>Share of Random levels the presets flip left-right (exit on the left): the default policy goes both ways.</summary>
        public const float PresetMirrorChance = 0.5f;

        /// <summary>Hand-made levels where another shipped policy plays clearly better than the default (eval at HEAD, 2026-10-30: Level_06 Mirror_v1 49%, TwoWay_v1 1%).</summary>
        public static readonly IReadOnlyDictionary<string, string> LevelPolicies = new Dictionary<string, string>
        {
            ["Level_06"] = "PlayerPolicy_Mirror_v1",
        };

        /// <summary>The policy a preset's agent runs on this level: the level's override when it would run the default, else <paramref name="requested"/>. Lab and generated levels are never overridden.</summary>
        public static string PolicyFor(SessionSettings s, string requested) =>
            s.Mode != GameMode.Lab && s.Levels == LevelSource.Scene && requested == SessionSettings.DefaultPolicy
            && LevelPolicies.TryGetValue(s.Level, out var id) ? id : requested;

        /// <summary>A preset's starting point: every field back to its default except the player's own level picks.</summary>
        internal static void StartFromDefaults(SessionSettings s)
        {
            var keep = new SessionSettings();
            keep.KeepChoicesOf(s);
            s.ResetToDefaults();
            s.KeepChoicesOf(keep);
            s.MirrorChance = PresetMirrorChance;
        }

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
        public string DefaultPolicy => SessionSettings.DefaultPolicy;

        public void Configure(SessionSettings s)
        {
            GameModes.StartFromDefaults(s);
            s.Mode = Mode;
            GameModes.HumanRules(s);
            s.PlayerBrain = BrainType.RL;
            s.Policy = DefaultPolicy;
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
        public string DefaultPolicy => SessionSettings.DefaultPolicy;

        public void Configure(SessionSettings s)
        {
            GameModes.StartFromDefaults(s);
            s.Mode = Mode;
            s.HumanPlayer = false;
            s.HumanRespawns = false;
            s.StartCountdown = 0;
            s.PlayerBrain = BrainType.RL;
            s.Policy = DefaultPolicy;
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
        public string Description => "Beta: you against the Mastermind, an AI that changes the level while you play. Its training stopped early, so expect odd edits.";

        // The conditions the shipped Mastermind was trained at (train_paired_asym.json): its observation includes Elapsed / EpisodeTimeLimit.
        private const float TrainedInterval = 1f;
        private const int TrainedTimeLimit = 20;
        /// <summary>Locked unless the Mastermind and antagonist policies this mode sets (the ids a session will actually use) are installed.</summary>
        public bool Locked
        {
            get
            {
                var s = new SessionSettings();
                Configure(s);
                var ids = PolicyCatalogs.Current.Ids;
                return !ids.Contains(s.MastermindPolicy) || !ids.Contains(s.AntagonistPolicy);
            }
        }
        public string Badge => "BETA"; // v0.1 ships a Mastermind stopped mid-training (mastermind_asym_s1, 160k steps)
        public string DefaultPolicy => SessionSettings.DefaultPolicy;

        public void Configure(SessionSettings s)
        {
            GameModes.StartFromDefaults(s);
            s.Mode = Mode;
            GameModes.HumanRules(s);
            s.Mastermind = MastermindMode.RL;
            s.PlayerBrain = BrainType.RL;
            s.Policy = DefaultPolicy;
            s.AntagonistPolicy = SessionSettings.DefaultAntagonistPolicy;
            s.MastermindPolicy = SessionSettings.DefaultMastermindPolicy;
            s.PlayerCount = 2;
            s.EpisodeTimeLimit = TrainedTimeLimit;
            s.MastermindInterval = TrainedInterval;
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
        public string DefaultPolicy => SessionSettings.DefaultPolicy;

        public void Configure(SessionSettings s) => s.Mode = Mode;
    }
}
