using System;
using UnityEngine;

namespace RLPlatform.Model
{
    public enum BrainType { Human, ScriptedFSM, FlyBrainRL }
    public enum MastermindMode { Off, Scripted, FlyBrainRL }
    public enum MastermindGoal { Adversarial, Cooperative }

    /// <summary>
    /// One play/training session: edited by the Play Setup screen, read by the level on load.
    /// Persisted as JSON in PlayerPrefs. PPO hyperparameters are not here: they live in Training/ml_agents_config.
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
        public float TimeScale = 1f;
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

        private static SessionSettings Load()
        {
            var json = PlayerPrefs.GetString(PrefsKey, "");
            return string.IsNullOrEmpty(json) ? new SessionSettings() : JsonUtility.FromJson<SessionSettings>(json);
        }

        public void Save() => PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(this));

        // In place, so UI bound to this instance picks the defaults up.
        public void ResetToDefaults() => JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(new SessionSettings()), this);
    }
}
