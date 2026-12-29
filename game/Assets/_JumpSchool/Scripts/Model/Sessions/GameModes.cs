using System.Collections.Generic;
using System.Linq;

namespace JumpSchool.Model
{
    /// <summary>Study is not in the menu: it means "exactly what the session file says" and changes nothing.</summary>
    public enum GameMode { Study, Race, Watch, Versus }

    /// <summary>The player's pick on the level page: how hard new levels are, and in Versus also how much the level may change.</summary>
    public enum Challenge { Easy, Medium, Hard }

    /// <summary>
    /// One way to play. A mode is a set of values for <see cref="SessionSettings"/> (who plays, how many, which rules), so levels and
    /// episode rules know nothing about modes. A new mode is a new entry in <see cref="GameModes.All"/>.
    /// </summary>
    public interface IGameMode
    {
        GameMode Mode { get; }

        /// <summary>Writes the rules of the mode. The starting point is always the default session with the player's own picks.</summary>
        void Configure(SessionSettings session);
    }

    public static class GameModes
    {
        public static readonly IReadOnlyList<IGameMode> All = new IGameMode[] { new RaceMode(), new WatchMode(), new VersusMode() };

        /// <summary>Applies a mode to the session. <see cref="GameMode.Study"/> leaves the session as it is.</summary>
        public static void Apply(GameMode mode, SessionSettings session)
        {
            var definition = All.FirstOrDefault(m => m.Mode == mode);
            if (definition == null) return;
            session.ResetExceptPicks();
            session.Mode = mode;
            session.PlayerBrain = BrainType.RL;
            session.MirrorChance = 0.5f; // the pupils practised in both directions
            session.Difficulty = session.Challenge switch { Challenge.Easy => 0.2f, Challenge.Hard => 0.9f, _ => 0.5f };
            definition.Configure(session);
        }

        /// <summary>With a person in the race: everybody waits for the countdown, and only the person may try again after a fall.</summary>
        internal static void InvitePerson(SessionSettings session)
        {
            session.HumanPlayer = true;
            session.HumanRespawns = true;
            session.StartCountdown = 3;
        }

        internal static void InvitePupils(SessionSettings session, params string[] pupils)
        {
            session.Pupils = pupils;
            session.PlayerCount = pupils.Length;
        }
    }

    /// <summary>You and all six pupils on the same level.</summary>
    public sealed class RaceMode : IGameMode
    {
        public GameMode Mode => GameMode.Race;

        public void Configure(SessionSettings session)
        {
            GameModes.InvitePerson(session);
            GameModes.InvitePupils(session, Pupils.All.ToArray());
            session.EpisodeTimeLimit = 90;
        }
    }

    /// <summary>Only the six pupils, one level after the other, with the same time limit as in the study.</summary>
    public sealed class WatchMode : IGameMode
    {
        public GameMode Mode => GameMode.Watch;

        public void Configure(SessionSettings session)
        {
            GameModes.InvitePupils(session, Pupils.All.ToArray());
            session.EpisodeTimeLimit = 20;
        }
    }

    /// <summary>
    /// You and the pupil that practised against the level changer, while the level changer works against you. It warns before each
    /// change, stays away from the players and never makes the level impossible.
    /// </summary>
    public sealed class VersusMode : IGameMode
    {
        public GameMode Mode => GameMode.Versus;

        public void Configure(SessionSettings session)
        {
            GameModes.InvitePerson(session);
            GameModes.InvitePupils(session, Pupils.Opponent);
            session.Mastermind = MastermindMode.RL;
            session.EpisodeTimeLimit = 60;
            session.MastermindInterval = 1f; // as in the study
            (session.MaxGadgets, session.MastermindTelegraph) = session.Challenge switch
            {
                Challenge.Easy => (3, 1.5f),
                Challenge.Hard => (8, 0.6f),
                _ => (5, 1f),
            };
        }
    }
}
