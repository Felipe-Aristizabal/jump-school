using System.Linq;

namespace RLPlatform.Model
{
    /// <summary>How the human did against the other players in this episode (the Race results screen).</summary>
    public readonly struct RaceResult
    {
        public readonly bool Finished;
        public readonly float Time;   // finish time, or time when the run ended
        public readonly int Deaths;
        public readonly int Place;    // 1 = first to the flag; players who never finished rank behind every finisher
        public readonly int Racers;   // everyone in the episode, the human included
        public readonly int AgentsHome; // other players at the flag so far

        public RaceResult(bool finished, float time, int deaths, int place, int racers, int agentsHome)
        {
            Finished = finished;
            Time = time;
            Deaths = deaths;
            Place = place;
            Racers = racers;
            AgentsHome = agentsHome;
        }

        /// <summary>Ranks <paramref name="human"/> by finish time against the players who reached the flag before it.</summary>
        public static RaceResult For(EpisodeManager.Player human, System.Collections.Generic.IReadOnlyList<EpisodeManager.Player> players)
        {
            bool finished = human.Outcome == PlayerOutcome.Finished;
            var others = players.Where(p => p != human).ToList();
            int home = others.Count(p => p.Outcome == PlayerOutcome.Finished);
            int ahead = others.Count(p => p.Outcome == PlayerOutcome.Finished && (!finished || p.ResolveTime < human.ResolveTime));
            int place = finished ? ahead + 1 : players.Count; // not finishing = last
            return new RaceResult(finished, human.ResolveTime, human.Deaths, place, players.Count, home);
        }
    }
}
