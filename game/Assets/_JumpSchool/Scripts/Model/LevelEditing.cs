using System;
using System.Collections.Generic;
using UnityEngine;

namespace JumpSchool.Model
{
    public enum EditKind { None, PlaceBlock, RemoveBlock, PlaceSpikes, RemoveSpikes }

    /// <summary>One kind of level edit over an area of cells (grid indices). Applies to whatever grid it's given, so it can be tried on a copy first.</summary>
    public interface ILevelEdit
    {
        EditKind Kind { get; }
        /// <summary>Would applying it change anything?</summary>
        bool Changes(LevelGrid g, RectInt area);
        void Apply(LevelGrid g, RectInt area);
    }

    /// <summary>Fills the empty, spike-free cells of the area with ground. The level's border never changes.</summary>
    public sealed class PlaceBlockEdit : ILevelEdit
    {
        public EditKind Kind => EditKind.PlaceBlock;
        public bool Changes(LevelGrid g, RectInt a) => LevelEdits.Any(g, a, (x, y) => !g.Solid[x, y] && !g.Hazard[x, y]);
        public void Apply(LevelGrid g, RectInt a) => LevelEdits.Each(g, a, (x, y) => { if (!g.Hazard[x, y]) g.Solid[x, y] = true; });
    }

    /// <summary>Digs the area out: ground becomes air (a pit, if it was floor).</summary>
    public sealed class RemoveBlockEdit : ILevelEdit
    {
        public EditKind Kind => EditKind.RemoveBlock;
        public bool Changes(LevelGrid g, RectInt a) => LevelEdits.Any(g, a, (x, y) => g.Solid[x, y]);
        public void Apply(LevelGrid g, RectInt a) => LevelEdits.Each(g, a, (x, y) => g.Solid[x, y] = false);
    }

    /// <summary>Spikes on every floor cell of the area (empty cell, ground below), pointing up.</summary>
    public sealed class PlaceSpikesEdit : ILevelEdit
    {
        public EditKind Kind => EditKind.PlaceSpikes;
        private static bool Floor(LevelGrid g, int x, int y) => y > 0 && !g.Solid[x, y] && !g.Hazard[x, y] && g.Solid[x, y - 1];
        public bool Changes(LevelGrid g, RectInt a) => LevelEdits.Any(g, a, (x, y) => Floor(g, x, y));
        public void Apply(LevelGrid g, RectInt a) => LevelEdits.Each(g, a, (x, y) => { if (Floor(g, x, y)) g.SetHazard(x, y); });
    }

    /// <summary>Clears every spike in the area.</summary>
    public sealed class RemoveSpikesEdit : ILevelEdit
    {
        public EditKind Kind => EditKind.RemoveSpikes;
        public bool Changes(LevelGrid g, RectInt a) => LevelEdits.Any(g, a, (x, y) => g.Hazard[x, y]);
        public void Apply(LevelGrid g, RectInt a) => LevelEdits.Each(g, a, (x, y) => g.Hazard[x, y] = false);
    }

    public static class LevelEdits
    {
        private static readonly Dictionary<EditKind, ILevelEdit> ByKind = new()
        {
            [EditKind.PlaceBlock] = new PlaceBlockEdit(),
            [EditKind.RemoveBlock] = new RemoveBlockEdit(),
            [EditKind.PlaceSpikes] = new PlaceSpikesEdit(),
            [EditKind.RemoveSpikes] = new RemoveSpikesEdit(),
        };

        /// <summary>The edit for a kind; null for None. A new edit type = a class + an entry here.</summary>
        public static ILevelEdit Get(EditKind kind) => ByKind.TryGetValue(kind, out var e) ? e : null;

        /// <summary>Interior cells of the area (the border walls and ceiling are never edited).</summary>
        internal static void Each(LevelGrid g, RectInt a, Action<int, int> f)
        {
            for (int x = Mathf.Max(1, a.xMin); x < Mathf.Min(g.Width - 1, a.xMax); x++)
            for (int y = Mathf.Max(0, a.yMin); y < Mathf.Min(g.Height - 1, a.yMax); y++)
                f(x, y);
        }

        internal static bool Any(LevelGrid g, RectInt a, Func<int, int, bool> f)
        {
            bool any = false;
            Each(g, a, (x, y) => any |= f(x, y));
            return any;
        }
    }

    /// <summary>The fairness and budget rules every edit obeys, in training and in Versus alike.</summary>
    [Serializable]
    public struct EditRules
    {
        public int Budget;              // edits per episode (SessionSettings.MaxGadgets)
        public float TelegraphSeconds;  // warning shown this long before the tiles change
        public int MinPlayerDistance;   // no edit within this many tiles of any active player (checked on request and on apply)
        public int CoarseCell;          // edit area side in tiles: the Mastermind picks cells on a coarse grid
        public int ProtectedRadius;     // spawn and exit stay untouched within this many tiles

        public static EditRules From(SessionSettings s) => new()
        {
            Budget = s.MaxGadgets, TelegraphSeconds = s.MastermindTelegraph, MinPlayerDistance = s.MastermindMinDistance,
            CoarseCell = 2, ProtectedRadius = 2,
        };
    }

    public enum EditResult { Scheduled, NoEdit, OutOfBudget, NoChange, Protected, NearPlayer, Unsolvable, Busy }

    /// <summary>An accepted edit waiting out its telegraph.</summary>
    public sealed class PendingEdit
    {
        public ILevelEdit Edit;
        public RectInt Area;      // grid indices
        public RectInt WorldArea; // world cells, for the warning
        public float ApplyAt;     // episode time
    }

    /// <summary>
    /// Edits one level during an episode on behalf of whoever decides them (the Mastermind agent, a scripted director, a test).
    /// Every request is checked on a copy of the level (budget, protected spawn/exit, distance to players, still Solvable),
    /// telegraphed, then checked again and applied when its warning runs out. Painting is left to the caller via Applied.
    /// </summary>
    public sealed class LevelEditor
    {
        public event Action<PendingEdit> Telegraphed;
        public event Action<PendingEdit> Applied;
        public event Action<PendingEdit, EditResult> Cancelled; // accepted, but invalid by the time it was due

        public LevelGrid Grid { get; private set; }
        public int Remaining { get; private set; }
        public PendingEdit Pending { get; private set; }
        public EditRules Rules { get; }
        public int CoarseWidth => Mathf.CeilToInt(Grid.Width / (float)Rules.CoarseCell);
        public int CoarseHeight => Mathf.CeilToInt(Grid.Height / (float)Rules.CoarseCell);

        private readonly PlayerMotorStats _stats;
        private readonly Func<IEnumerable<Vector2>> _playerFeet; // world feet positions of active players

        public LevelEditor(LevelGrid grid, PlayerMotorStats stats, EditRules rules, Func<IEnumerable<Vector2>> playerFeet)
        {
            Rules = rules;
            _stats = stats;
            _playerFeet = playerFeet;
            Reset(grid);
        }

        /// <summary>A new episode (possibly a new level): full budget, nothing pending.</summary>
        public void Reset(LevelGrid grid)
        {
            Grid = grid;
            Remaining = Rules.Budget;
            Pending = null;
        }

        public RectInt AreaOf(Vector2Int coarse) => new(coarse.x * Rules.CoarseCell, coarse.y * Rules.CoarseCell, Rules.CoarseCell, Rules.CoarseCell);

        public EditResult Request(EditKind kind, Vector2Int coarse, float now)
        {
            var edit = LevelEdits.Get(kind);
            if (edit == null) return EditResult.NoEdit;
            if (Pending != null) return EditResult.Busy;
            if (Remaining <= 0) return EditResult.OutOfBudget;
            var area = AreaOf(coarse);
            var check = Validate(edit, area);
            if (check != EditResult.Scheduled) return check;

            Remaining--;
            Pending = new PendingEdit
            {
                Edit = edit, Area = area, ApplyAt = now + Rules.TelegraphSeconds,
                WorldArea = new RectInt(area.position + Grid.Origin, area.size),
            };
            Telegraphed?.Invoke(Pending);
            return EditResult.Scheduled;
        }

        /// <summary>Applies the pending edit once its telegraph is over, if it is still fair and solvable.</summary>
        public void Tick(float now)
        {
            if (Pending == null || now < Pending.ApplyAt) return;
            var p = Pending;
            Pending = null;
            var check = Validate(p.Edit, p.Area);
            if (check != EditResult.Scheduled)
            {
                Remaining = Mathf.Min(Rules.Budget, Remaining + 1); // nothing changed, so the edit was never spent
                Cancelled?.Invoke(p, check);
                return;
            }
            p.Edit.Apply(Grid, p.Area);
            Applied?.Invoke(p);
        }

        private EditResult Validate(ILevelEdit edit, RectInt area)
        {
            if (!edit.Changes(Grid, area)) return EditResult.NoChange;
            if (Near(area, Grid.Spawn - Grid.Origin, Rules.ProtectedRadius) || Near(area, Grid.Exit - Grid.Origin, Rules.ProtectedRadius)) return EditResult.Protected;
            var feetList = new List<Vector2>(_playerFeet());
            foreach (var feet in feetList)
                if (Near(area, Vector2Int.FloorToInt(feet) - Grid.Origin, Rules.MinPlayerDistance)) return EditResult.NearPlayer;
            var copy = Grid.Clone();
            edit.Apply(copy, area);
            // One exploration of the edited level covers the Spawn and every player's landing cell (it used to be one full search each).
            _starts.Clear();
            _starts.Add(Grid.Spawn);
            foreach (var f in feetList)
                if (Grid.LandingCell(f) is { } cell) _starts.Add(cell); // landing cells come from the current grid; the set drops duplicates
            var reach = copy.CellsThatReachExit(_stats, _starts);
            if (!reach.Contains(Grid.Spawn)) return EditResult.Unsolvable;
            return StrandsAPlayer(reach) ? EditResult.Unsolvable : EditResult.Scheduled;
        }

        private readonly HashSet<Vector2Int> _starts = new(); // scratch for Validate

        // If the edit itself covers a landing cell (a block or spikes on it), Standable fails on the edited grid and the search finds
        // no path: a false Unsolvable, accepted because it is the safe side (the player could have landed on the new block).
        // A live player must keep the way out they had: if the edited level has no path from where they will stand but the current one has,
        // the edit walled them in. Players the checker already rejects (doomed, or a false negative) veto nothing; no landing cell (a pit) either.
        // The spawn was just checked on the copy, and is in _starts, so it is skipped here.
        private bool StrandsAPlayer(HashSet<Vector2Int> reachesExit)
        {
            foreach (var cell in _starts)
                if (cell != Grid.Spawn && !reachesExit.Contains(cell) && Grid.Solvable(_stats, cell)) return true; // current-grid search only in this rare case
            return false;
        }

        private static bool Near(RectInt area, Vector2Int cell, int radius) =>
            cell.x >= area.xMin - radius && cell.x < area.xMax + radius && cell.y >= area.yMin - radius && cell.y < area.yMax + radius;
    }

    /// <summary>
    /// The Mastermind's reward (PAIRED, Dennis et al. 2020): how much better the best antagonist did than the protagonists on the
    /// level it shaped. High regret = solvable (an antagonist manages) but hard for the protagonists: hard, never impossible.
    /// The best antagonist rather than their mean is what PAIRED uses: one antagonist proving the level beatable is enough,
    /// and it gives a stronger signal than mean − mean (which stayed ≈ 0 in mastermind_paired_s1).
    /// </summary>
    public static class Regret
    {
        /// <returns>Best antagonist return − mean protagonist return; 0 when a team is empty.</returns>
        public static float Of(IEnumerable<EpisodeManager.Player> players) =>
            Parts(players, out float bestAntagonist, out float meanProtagonist) ? bestAntagonist - meanProtagonist : 0;

        /// <summary>The two terms of <see cref="Of"/>, for telemetry. False (both outputs 0) when a team is empty.</summary>
        public static bool Parts(IEnumerable<EpisodeManager.Player> players, out float bestAntagonist, out float meanProtagonist)
        {
            float pro = 0, best = float.MinValue;
            int nPro = 0, nAnta = 0;
            foreach (var p in players)
            {
                if (p.Team == Team.Protagonist) { pro += p.Reward; nPro++; }
                else if (p.Team == Team.Antagonist) { best = System.Math.Max(best, p.Reward); nAnta++; }
            }
            bool both = nPro > 0 && nAnta > 0;
            bestAntagonist = both ? best : 0;
            meanProtagonist = both ? pro / nPro : 0;
            return both;
        }
    }

    /// <summary>Per-team episode summary for telemetry (the training FAIR gate reads the antagonist team's mean return and finished share).</summary>
    public static class TeamStats
    {
        /// <returns>False (both outputs 0) when the team has no players. Otherwise the team's mean return and the share that Finished.</returns>
        public static bool Of(IEnumerable<EpisodeManager.Player> players, Team team, out float meanReward, out float finishedShare)
        {
            float sum = 0; int n = 0, finished = 0;
            foreach (var p in players)
            {
                if (p.Team != team) continue;
                sum += p.Reward; n++;
                if (p.Outcome == PlayerOutcome.Finished) finished++;
            }
            meanReward = n > 0 ? sum / n : 0;
            finishedShare = n > 0 ? finished / (float)n : 0;
            return n > 0;
        }
    }
}
