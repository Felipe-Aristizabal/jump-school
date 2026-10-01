using System;
using System.IO;
using UnityEngine;

namespace RLPlatform.Model
{
    public enum BrainType { Human, ScriptedFSM, RL } // RL: ML-Agents policy; the network (MLP, FlyBrain) is chosen in the trainer config
    public enum MastermindMode { Off, Scripted, FlyBrainRL }
    public enum MastermindGoal { Adversarial, Cooperative }

    /// <summary>
    /// One play/training session: edited by the Play Setup screen, read by the level on load.
    /// Persisted as JSON in PlayerPrefs, or read from `-session <file.json>` on the command line (training builds; missing fields keep defaults).
    /// PPO hyperparameters are not here: they live in Training/config.
    /// </summary>
    [Serializable]
    public class SessionSettings
    {
        // Match
        public string Level = "Level_00";
        public int PlayerCount = 1;
        public BrainType PlayerBrain = BrainType.Human;
        public MastermindMode Mastermind = MastermindMode.Off;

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

        // Mastermind (master plan §0 and §2.3), applied from roadmap phase 3
        public MastermindGoal MastermindGoal = MastermindGoal.Adversarial;
        public float MastermindInterval = 2f; // seconds between decisions
        public int MaxGadgets = 5;            // per episode

        private const string PrefsKey = "RLPlatform.Session";
        private static SessionSettings _current;

        public static SessionSettings Current => _current ??= Load();

        /// <summary>The `-session` file this session was read from, or null when it came from PlayerPrefs (the menu).</summary>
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
            var json = PlayerPrefs.GetString(PrefsKey, "");
            if (!string.IsNullOrEmpty(json)) JsonUtility.FromJsonOverwrite(json, settings);
            return settings;
        }

        public void Save() => PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(this));

        // In place, so UI bound to this instance picks the defaults up.
        public void ResetToDefaults() => JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(new SessionSettings()), this);
    }
}
