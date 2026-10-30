using System;
using System.Collections.Generic;
using RLPlatform.Model;
using UnityEngine;

namespace RLPlatform.Controller.Brains
{
    /// <summary>One `[mastermind]` log line: what a Mastermind of any kind did to one episode. Additive to `[episode]`; field names are read by Training/scripts.</summary>
    [Serializable]
    public struct MastermindEpisodeRecord
    {
        public int Episode;
        public string Level;
        public string Kind;           // MastermindMode name: "RL" or "Scripted"
        public int Scheduled, Applied, Cancelled; // edit requests accepted, painted, and dropped at their due time
        public float Regret, BestAntagonist, MeanProtagonist; // Regret.Of and its two terms (0 when a team is empty)
        public float ProReward, AntaReward;       // team mean returns
        public float ProSuccess, AntaSuccess;     // share of the team that Finished
        public int ProDead, AntaDead;             // team players that ended Dead
    }

    /// <summary>
    /// Writes one `[mastermind] {json}` line per episode, for every Mastermind kind, on EpisodeEnded (before the reset). Counts come
    /// from the LevelEditor events, so the editor needs no API for it. Plain subscriber: no state beyond three counters.
    /// </summary>
    public sealed class MastermindTelemetry
    {
        private readonly EpisodeManager _episode;
        private readonly string _kind;
        private int _scheduled, _applied, _cancelled;

        /// <summary>The edit events counted since the last episode ended.</summary>
        public (int Scheduled, int Applied, int Cancelled) Counts => (_scheduled, _applied, _cancelled);

        /// <summary>Counters only, no episode and no log line.</summary>
        public MastermindTelemetry(LevelEditor editor, string kind)
        {
            _kind = kind;
            editor.Telegraphed += _ => _scheduled++;
            editor.Applied += _ => _applied++;
            editor.Cancelled += (_, _) => _cancelled++;
        }

        public MastermindTelemetry(EpisodeManager episode, LevelEditor editor, string kind) : this(editor, kind)
        {
            _episode = episode;
            episode.EpisodeEnded += OnEpisodeEnded;
        }

        private void OnEpisodeEnded(EpisodeSummary summary)
        {
            var record = Build(summary.Episode, summary.Level, _kind, _scheduled, _applied, _cancelled, _episode.Players);
            _scheduled = _applied = _cancelled = 0;
            Debug.Log("[mastermind] " + JsonUtility.ToJson(record));
        }

        public static MastermindEpisodeRecord Build(int episode, string level, string kind, int scheduled, int applied, int cancelled,
            IEnumerable<EpisodeManager.Player> players)
        {
            var list = new List<EpisodeManager.Player>(players);
            Regret.Parts(list, out float best, out float meanPro);
            TeamStats.Of(list, Team.Protagonist, out float proReward, out float proSuccess);
            TeamStats.Of(list, Team.Antagonist, out float antaReward, out float antaSuccess);
            int proDead = 0, antaDead = 0;
            foreach (var p in list)
            {
                if (p.Outcome != PlayerOutcome.Dead) continue;
                if (p.Team == Team.Protagonist) proDead++;
                else if (p.Team == Team.Antagonist) antaDead++;
            }
            return new MastermindEpisodeRecord
            {
                Episode = episode, Level = level, Kind = kind, Scheduled = scheduled, Applied = applied, Cancelled = cancelled,
                Regret = Regret.Of(list), BestAntagonist = best, MeanProtagonist = meanPro,
                ProReward = proReward, AntaReward = antaReward, ProSuccess = proSuccess, AntaSuccess = antaSuccess,
                ProDead = proDead, AntaDead = antaDead,
            };
        }
    }
}
