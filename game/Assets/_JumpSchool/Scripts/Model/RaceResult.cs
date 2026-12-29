using System.Collections.Generic;
using System.Linq;

namespace JumpSchool.Model
{
    /// <summary>One line of the result: who, which place, and what happened.</summary>
    public readonly struct RacePlace
    {
        public readonly EpisodeManager.Player Player;
        public readonly PlayerOutcome Outcome;
        public readonly float Time;
        /// <summary>1 is the fastest. 0 is somebody who has not reached the flag.</summary>
        public readonly int Place;

        public RacePlace(EpisodeManager.Player player, int place)
        {
            Player = player;
            Outcome = player.Outcome;
            Time = player.ResolveTime;
            Place = place;
        }
    }

    /// <summary>The order of a race: first everybody who reached the flag, by time, then the others, by how close they came to it.</summary>
    public static class RaceResult
    {
        public static IReadOnlyList<RacePlace> Of(IEnumerable<EpisodeManager.Player> players)
        {
            var all = players.ToList();
            var home = all.Where(p => p.Outcome == PlayerOutcome.Finished).OrderBy(p => p.ResolveTime).Select((p, i) => new RacePlace(p, i + 1));
            var away = all.Where(p => p.Outcome != PlayerOutcome.Finished).OrderBy(p => p.Distance).Select(p => new RacePlace(p, 0));
            return home.Concat(away).ToList();
        }
    }
}
