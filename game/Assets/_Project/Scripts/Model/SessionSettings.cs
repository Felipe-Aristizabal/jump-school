using System;
using System.IO;
using UnityEngine;

namespace RLPlatform.Model
{
    public enum BrainType { Human, ScriptedFSM, RL } // RL: ML-Agents policy; the network (MLP, FlyBrain) is chosen in the trainer config
    public enum MastermindMode
    {
        Off,
        Scripted, // the scripted director (B4): rule-based edits, no ML. Training/session files only: Lab refuses it, presets reset it
        RL, // the regret-trained level editor (M5); FlyBrain variants come later via the trainer config
    }
    /// <summary>Where the scripted director aims its spikes (ScriptedDirector.cs). AheadOfProtagonist is a diagnostic (a timing exploit), not a difficulty lever.</summary>
    public enum DirectorPlacement { Random, AheadOfLeader, AheadOfProtagonist }
    public enum LevelSource { Scene, Generated }
    public enum VersusDifficulty { Easy, Normal, Hard }

    /// <summary>
    /// One play/training session: edited by the Play Setup screen, read by the level on load.
    /// Persisted as JSON in PlayerPrefs, or read from `-session <file.json>` on the command line (training builds; missing fields keep defaults).
    /// PPO hyperparameters are not here: they live in Training/config.
    /// </summary>
    [Serializable]
    public class SessionSettings
    {
        /// <summary>Bump when a saved session can no longer be trusted (renamed or re-meant fields). Saved settings with another version keep only the player's level choices.</summary>
        public const int CurrentVersion = 1;
        public const string DefaultPolicy = "PlayerPolicy_TwoWay_v1";
        public const string DefaultAntagonistPolicy = DefaultPolicy; // Versus ghosts go both ways; AntagonistPolicy_v1 (mastermind_asym_s1) is right-only
        public const string DefaultMastermindPolicy = "MastermindPolicy_v1";

        public int SchemaVersion = CurrentVersion; // PlayerPrefs only: -session files and ?session= links are partial overrides and carry none

        // Match
        public GameMode Mode = GameMode.Lab; // which preset the menu applied (GameModes); Lab = hand-tuned
        public string Level = "Level_00";
        public int PlayerCount = 1;
        public BrainType PlayerBrain = BrainType.Human;
        public string Policy = DefaultPolicy; // RL brain without a trainer: a policy catalog id; "" = keyboard heuristic (Lab only; elsewhere a missing id falls back, see PolicyFallback)
        public bool HumanPlayer;                      // one extra keyboard player alongside the PlayerCount others (Race)
        public bool HumanRespawns;                    // the human goes back to the spawn on death instead of resolving (counts deaths)
        public float StartCountdown;                  // seconds every player waits, input locked, before each episode (0 = none, training)
        public MastermindMode Mastermind = MastermindMode.Off;

        // Levels (paper plan phase 5). Generated levels reuse the chosen scene's frame, art and camera.
        public LevelSource Levels = LevelSource.Scene;
        public float Difficulty = 0.5f; // generator: 0 easy .. 1 hard
        public int LevelSeedBase;       // training uses [0, 1e6); held-out evaluation sets start at 1,000,000
        public int LevelCount;          // 0 = a new random level in every episode; N = only the levels LevelSeedBase .. +N-1
        public bool ShuffleLevels;      // with LevelCount: random order (practice) instead of one after the other (tests)
        public float ReplayChance;      // chance to repeat a level that the players win only sometimes (LearnableLevels)
        public int ReplayCapacity = 100; // how many of those levels are remembered
        public float MirrorChance;      // generated levels: chance to flip left-right (exit on the left), so agents learn both directions

        // Simulation
        public float TimeScale = 1f;      // menu/scripted sessions; under the ML-Agents trainer its --time-scale wins
        public int EpisodeTimeLimit = 60; // seconds, 0 = none
        public int MaxEpisodes;           // 0 = endless
        public int Seed;                  // 0 = random every run
        public int ProbeSeconds;          // web-performance probe (View/Diagnostics/PerfProbe): 0 = off; N = measure N seconds after a warm-up. Set by benchmark links/files only, no menu control, presets leave it 0

        public bool FrozenPlayers;        // RL players run their catalog policy (Policy / AntagonistPolicy) inside Unity even with a trainer connected, so only the Mastermind talks to Python. Training session files only: no menu control, presets reset it, a missing policy is fatal. Additive: no SchemaVersion bump

        // Player rewards (master plan §3.3), applied by EpisodeManager from roadmap phase 2
        public float ExitReward = 1f;
        public float DeathPenalty = -1f;
        public float ProgressWeight = 0.01f; // per unit of distance-to-exit gained
        public float TimePenalty = 0.001f;   // per second alive
        public ProgressMetric Progress = ProgressMetric.Path; // Path: along the checker's moves (M4); Straight: line to the exit (runs before M4)

        // Mastermind (M5): edits the level during the episode; reward = best antagonist return − mean protagonist return (regret, PAIRED-style), minus 0.01 per rejected request.
        // With it on, the PlayerCount agents split in half: Protagonist and Antagonist behaviors. The human (Versus) is a protagonist.
        public float MastermindInterval = 2f;   // seconds between decisions
        public int MaxGadgets = 5;              // edits per episode
        public float MastermindTelegraph = 1f;  // seconds an edit is shown before the tiles change
        public int MastermindMinDistance = 3;   // no edit within this many tiles of any live player
        public string AntagonistPolicy = DefaultAntagonistPolicy; // catalog ids for running without a trainer (Versus)
        public string MastermindPolicy = DefaultMastermindPolicy;
        public VersusDifficulty VersusDifficulty = VersusDifficulty.Normal; // Versus: edit budget and warning time (VersusMode)
        public DirectorPlacement DirectorPlacement = DirectorPlacement.AheadOfLeader; // Mastermind = Scripted only. Session files only: no menu control, presets reset it. Additive: no SchemaVersion bump

        private const string PrefsKey = "RLPlatform.Session";
        private static SessionSettings _current;

        public static SessionSettings Current => _current ??= Load();

        /// <summary>The `-session` file this session was read from ("url" for a web `?session=` link), or null when it came from PlayerPrefs (the menu).</summary>
        public static string CommandLinePath { get; private set; }

        /// <summary>Why the `-session` file could not be read (batch mode only), or null. SessionBootstrap logs it and exits 1: the Model only reports.</summary>
        public static string LoadError { get; private set; }

        private static SessionSettings Load()
        {
            var settings = new SessionSettings();
            LoadError = null;
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-session");
            if (i >= 0 && i + 1 < args.Length)
            {
                string path = args[i + 1];
                if (Application.isBatchMode) // training and benchmarks: a bad path or JSON must fail the run (SessionBootstrap exits 1), not train on defaults
                {
                    CommandLinePath = path;
                    if (!TryReadFile(path, settings, out string error)) LoadError = error; // defaults, so Current never throws
                    return settings;
                }
                if (!TryReadFile(path, settings, out string reason))
                {
                    Debug.LogWarning($"[session] could not read -session, using defaults: {reason}");
                    return new SessionSettings();
                }
                CommandLinePath = path;
                return settings;
            }
            // Web twin of -session: page.html?session=<url-encoded JSON> skips the menu (direct links, browser tests).
            string url = Application.absoluteURL;
            if (ApplyUrl(url, settings))
            {
                CommandLinePath = "url";
                return settings;
            }
            if (HasUrlSession(url)) return new SessionSettings(); // malformed link: warned, defaults, the menu

            var json = PlayerPrefs.GetString(PrefsKey, "");
            if (string.IsNullOrEmpty(json)) return settings;
            settings = FromSaved(json, out bool rewrite);
            if (rewrite) settings.Save(); // so the warning shows once, not on every launch
            return settings;
        }

        // Start of the value in `?session=` / `&session=` (not `mysession=`), or -1.
        private static int UrlSessionValueStart(string url)
        {
            if (string.IsNullOrEmpty(url)) return -1;
            foreach (var key in new[] { "?session=", "&session=" })
            {
                int q = url.IndexOf(key, StringComparison.Ordinal);
                if (q >= 0) return q + key.Length;
            }
            return -1;
        }

        private static bool HasUrlSession(string url) => UrlSessionValueStart(url) >= 0;

        /// <summary>
        /// A `?session=` link as the player means it: the link's fields, then the mode they name applies its preset (a link with just
        /// <c>{"Mode":1}</c> is a Race), then the link's fields again so what it names explicitly wins. Lab's preset is a no-op.
        /// Only links get presets: `-session` files are raw by design (training). False when there is no (valid) session.
        /// </summary>
        public static bool ApplyUrl(string url, SessionSettings into)
        {
            if (!FromUrl(url, into)) return false;
            if (!Enum.IsDefined(typeof(GameMode), into.Mode)) // JsonUtility takes any int for an enum; a link must never throw out of Load
            {
                Debug.LogWarning($"[session] malformed ?session= link (Mode {(int)into.Mode} is not a mode), using defaults");
                into.ResetToDefaults();
                return false;
            }
            GameModes.Get(into.Mode).Configure(into);
            FromUrl(url, into);
            return true;
        }

        /// <summary>
        /// Settings from a PlayerPrefs JSON. Malformed JSON gives defaults; a <see cref="SchemaVersion"/> other than
        /// <see cref="CurrentVersion"/> (including none) gives defaults plus only the player's level choices
        /// (<see cref="KeepChoicesOf"/>). <paramref name="rewrite"/> says the caller should save the result. Never throws.
        /// </summary>
        public static SessionSettings FromSaved(string json, out bool rewrite)
        {
            var saved = new SessionSettings { SchemaVersion = 0 }; // a JSON without the field stays 0
            rewrite = false;
            if (!TryOverwrite(json, saved)) { rewrite = true; return new SessionSettings(); }
            if (saved.SchemaVersion == CurrentVersion) return saved;
            Debug.LogWarning($"[session] saved settings are version {saved.SchemaVersion}, expected {CurrentVersion}: keeping only the level and difficulty choices");
            rewrite = true;
            var fresh = new SessionSettings();
            fresh.KeepChoicesOf(saved);
            return fresh;
        }

        /// <summary>
        /// Overwrites <paramref name="into"/> from a `-session` JSON file. Pure: no logging, never throws. False with a reason that names the path
        /// when the file is missing, unreadable or malformed; <paramref name="into"/> is then back at defaults.
        /// </summary>
        public static bool TryReadFile(string path, SessionSettings into, out string error)
        {
            error = null;
            string json;
            try
            {
                if (!File.Exists(path)) { error = $"file not found: {path}"; into.ResetToDefaults(); return false; }
                json = File.ReadAllText(path);
            }
            catch (Exception e)
            {
                error = $"cannot read {path}: {e.Message}";
                into.ResetToDefaults();
                return false;
            }
            try { JsonUtility.FromJsonOverwrite(json, into); }
            catch (Exception e)
            {
                error = $"malformed JSON in {path}: {e.Message}";
                into.ResetToDefaults();
                return false;
            }
            return true;
        }

        /// <summary>Overwrites <paramref name="into"/> from JSON. False (warning logged, <paramref name="into"/> back to defaults) when it is malformed.</summary>
        public static bool TryOverwrite(string json, SessionSettings into)
        {
            try
            {
                JsonUtility.FromJsonOverwrite(json, into);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[session] malformed settings JSON, using defaults: {e.Message}");
                into.ResetToDefaults();
                return false;
            }
        }

        /// <summary>Overwrites <paramref name="into"/> from a URL's `session=` query value (URL-encoded JSON). False when there is none, or when it is malformed (defaults then).</summary>
        public static bool FromUrl(string url, SessionSettings into)
        {
            if (!HasUrlSession(url)) return false;
            var value = url.Substring(UrlSessionValueStart(url)).Split('&', '#')[0];
            try { return TryOverwrite(Uri.UnescapeDataString(value), into); }
            catch (UriFormatException e)
            {
                Debug.LogWarning($"[session] malformed ?session= link, using defaults: {e.Message}");
                into.ResetToDefaults();
                return false;
            }
        }

        /// <summary>The fields that are the player's own picks rather than a mode's rules or Lab tuning: the level (and where it comes from), the Random-levels difficulty slider and the Versus difficulty.</summary>
        public void KeepChoicesOf(SessionSettings other)
        {
            Level = other.Level;
            Levels = other.Levels;
            Difficulty = other.Difficulty;
            VersusDifficulty = other.VersusDifficulty;
        }

        /// <summary>Saves to PlayerPrefs, except for a `-session` or `?session=` run, which never overwrites the player's saved menu settings.</summary>
        public void Save()
        {
            if (CommandLinePath != null) return;
            PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(this));
        }

        // In place, so UI bound to this instance picks the defaults up.
        public void ResetToDefaults() => JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(new SessionSettings()), this);
    }
}
