using System;
using System.IO;
using UnityEngine;

namespace RLPlatform.Model
{
    public enum BrainType { Human, ScriptedFSM, RL } // RL: ML-Agents policy; the network (MLP, FlyBrain) is chosen in the trainer config
    public enum MastermindMode { Off, Scripted, FlyBrainRL }
    public enum MastermindGoal { Adversarial, Cooperative }
    public enum LevelSource { Scene, Generated }

    /// <summary>
    /// One play/training session: edited by the Play Setup screen, read by the level on load.
    /// Persisted as JSON in PlayerPrefs, or read from `-session <file.json>` on the command line (training builds; missing fields keep defaults).
    /// PPO hyperparameters are not here: they live in Training/config.
    /// </summary>
    [Serializable]
    public class SessionSettings
    {
        // Match
        public GameMode Mode = GameMode.Lab; // which preset the menu applied (GameModes); Lab = hand-tuned
        public string Level = "Level_00";
        public int PlayerCount = 1;
        public BrainType PlayerBrain = BrainType.Human;
        public string Policy = "PlayerPolicy_Gen_v1"; // RL brain without a trainer: a policy catalog id; "" = keyboard heuristic
        public bool HumanPlayer;                      // one extra keyboard player alongside the PlayerCount others (Race)
        public bool HumanRespawns;                    // the human goes back to the spawn on death instead of resolving (counts deaths)
        public float StartCountdown;                  // seconds every player waits, input locked, before each episode (0 = none, training)
        public MastermindMode Mastermind = MastermindMode.Off;

        // Levels (paper plan phase 5). Generated levels reuse the chosen scene's frame, art and camera.
        public LevelSource Levels = LevelSource.Scene;
        public float Difficulty = 0.5f; // generator: 0 easy .. 1 hard
        public int LevelSeedBase;       // training uses [0, 1e6); held-out evaluation sets start at 1,000,000
        public int LevelCount;          // 0 = a fresh random level seed every episode; N = cycle LevelSeedBase .. +N-1

        // Simulation
        public float TimeScale = 1f;      // menu/scripted sessions; under the ML-Agents trainer its --time-scale wins
        public int EpisodeTimeLimit = 60; // seconds, 0 = none
        public int MaxEpisodes;           // 0 = endless
        public int Seed;                  // 0 = random every run

        // Player rewards (master plan §3.3), applied by EpisodeManager from roadmap phase 2
        public float ExitReward = 1f;
        public float DeathPenalty = -1f;
        public float ProgressWeight = 0.01f; // per unit of distance-to-exit gained
        public float TimePenalty = 0.001f;   // per second alive
        public ProgressMetric Progress = ProgressMetric.Path; // Path: along the checker's moves (M4); Straight: line to the exit (runs before M4)

        // Mastermind (master plan §0 and §2.3), applied from roadmap phase 3
        public MastermindGoal MastermindGoal = MastermindGoal.Adversarial;
        public float MastermindInterval = 2f; // seconds between decisions
        public int MaxGadgets = 5;            // per episode

        private const string PrefsKey = "RLPlatform.Session";
        private static SessionSettings _current;

        public static SessionSettings Current => _current ??= Load();

        /// <summary>The `-session` file this session was read from ("url" for a web `?session=` link), or null when it came from PlayerPrefs (the menu).</summary>
        public static string CommandLinePath { get; private set; }

        private static SessionSettings Load()
        {
            var settings = new SessionSettings();
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-session");
            if (i >= 0 && i + 1 < args.Length)
            {
                CommandLinePath = args[i + 1];
                JsonUtility.FromJsonOverwrite(File.ReadAllText(CommandLinePath), settings); // a bad path or JSON should crash the run, not train on defaults
                return settings;
            }
            // Web twin of -session: page.html?session=<url-encoded JSON> skips the menu (direct links, browser tests).
            if (FromUrl(Application.absoluteURL, settings))
            {
                CommandLinePath = "url";
                return settings;
            }
            var json = PlayerPrefs.GetString(PrefsKey, "");
            if (!string.IsNullOrEmpty(json)) JsonUtility.FromJsonOverwrite(json, settings);
            return settings;
        }

        /// <summary>Overwrites <paramref name="into"/> from a URL's `session=` query value (URL-encoded JSON). False when there is none.</summary>
        public static bool FromUrl(string url, SessionSettings into)
        {
            int q = url?.IndexOf("session=", StringComparison.Ordinal) ?? -1;
            if (q < 0) return false;
            var value = url.Substring(q + "session=".Length).Split('&', '#')[0];
            JsonUtility.FromJsonOverwrite(Uri.UnescapeDataString(value), into);
            return true;
        }

        public void Save() => PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(this));

        // In place, so UI bound to this instance picks the defaults up.
        public void ResetToDefaults() => JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(new SessionSettings()), this);
    }
}
