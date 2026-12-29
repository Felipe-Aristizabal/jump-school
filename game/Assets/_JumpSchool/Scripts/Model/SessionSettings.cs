using System;
using System.IO;
using UnityEngine;

namespace JumpSchool.Model
{
    /// <summary>Who drives a player: a person, the hand-written bot, or a trained network.</summary>
    public enum BrainType { Human, Bot, RL }
    /// <summary>The level changer: absent, or a trained network.</summary>
    public enum MastermindMode { Off, RL }
    public enum LevelSource { Scene, Generated }

    /// <summary>
    /// Everything that decides how a level is played: who plays, on which levels, with which rules and rewards. The menu fills it through
    /// <see cref="GameModes"/> and keeps it in PlayerPrefs. The study passes its own values in a file: `-session file.json`; fields that the
    /// file does not name keep the values below. In a browser the same JSON can be part of the link: `?session=`.
    /// </summary>
    [Serializable]
    public class SessionSettings
    {
        public const string MastermindNetwork = "level_changer";

        // Players
        public GameMode Mode = GameMode.Study;
        public string Level = "Level_00";       // a scene; new levels borrow its frame, art and camera
        public int PlayerCount = 1;
        public BrainType PlayerBrain = BrainType.Human;
        public string[] Pupils = {};             // one network name per player (see Pupils.cs); without a name a trainer has to be connected
        public bool HumanPlayer;                 // one more player for the keyboard
        public bool HumanRespawns;               // after a fall this player starts again instead of being out
        public float StartCountdown;             // seconds in which nobody can move, before each episode
        public MastermindMode Mastermind = MastermindMode.Off;
        public Challenge Challenge = Challenge.Medium;

        // Levels
        public LevelSource Levels = LevelSource.Scene;
        public float Difficulty = 0.5f; // 0 is easy, 1 is hard
        public int LevelSeedBase;       // the study practises below 1,000,000 and tests above it
        public int LevelCount;          // 0 = a new random level in every episode; N = only the levels LevelSeedBase .. +N-1
        public bool ShuffleLevels;      // with LevelCount: random order (practice) instead of one after the other (tests)
        public float ReplayChance;      // chance to repeat a level that the players win only sometimes (LearnableLevels)
        public int ReplayCapacity = 100; // how many of those levels are remembered
        public float MirrorChance;      // generated levels: chance to flip left-right (exit on the left), so agents learn both directions

        // Simulation
        public float TimeScale = 1f;      // a connected trainer sets its own speed
        public int EpisodeTimeLimit = 60; // seconds, 0 = none
        public int MaxEpisodes;           // 0 = endless
        public int Seed;                  // 0 = random every run
        public int ProbeSeconds;          // measure the frame rate for so many seconds (View/Diagnostics/PerfProbe); 0 = off

        // Rewards of the players
        public float ExitReward = 1f;
        public float DeathPenalty = -1f;
        public float ProgressWeight = 0.01f; // per unit of distance-to-exit gained
        public float TimePenalty = 0.001f;   // per second alive
        public ProgressMetric Progress = ProgressMetric.Path; // Path = along the way that can really be walked and jumped

        // The level changer. Its reward: how much better the rival team (the second half of the players) does than the first half.
        public float MastermindInterval = 2f;   // seconds between decisions
        public int MaxGadgets = 5;              // edits per episode
        public float MastermindTelegraph = 1f;  // seconds an edit is shown before the tiles change
        public int MastermindMinDistance = 3;   // no edit within this many tiles of any live player

        private const string PrefsKey = "JumpSchool.Session";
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

            string json = PlayerPrefs.GetString(PrefsKey, "");
            if (json != "") TryOverwrite(json, settings);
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

        /// <summary>A link with only {"Mode":1} is a full race: the rules of the mode come first, then the values that the link names itself.</summary>
        public static bool ApplyUrl(string url, SessionSettings into)
        {
            if (!FromUrl(url, into)) return false;
            if (!Enum.IsDefined(typeof(GameMode), into.Mode)) // JsonUtility takes any int for an enum; a link must never throw out of Load
            {
                Debug.LogWarning($"[session] malformed ?session= link (Mode {(int)into.Mode} is not a mode), using defaults");
                into.ResetToDefaults();
                return false;
            }
            GameModes.Apply(into.Mode, into);
            FromUrl(url, into);
            return true;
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

        /// <summary>Back to the defaults, but with the level and the challenge that the player picked.</summary>
        public void ResetExceptPicks()
        {
            var (level, levels, challenge) = (Level, Levels, Challenge);
            ResetToDefaults();
            (Level, Levels, Challenge) = (level, levels, challenge);
        }

        /// <summary>Saves to PlayerPrefs, except for a `-session` or `?session=` run, which never overwrites the player's saved menu settings.</summary>
        public void Save()
        {
            if (CommandLinePath != null) return;
            PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(this));
        }

        public void ResetToDefaults() => JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(new SessionSettings()), this);
    }
}
