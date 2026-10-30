using System;
using System.Collections.Generic;
using RLPlatform.Model;
using UnityEngine;

namespace RLPlatform.Controller.Brains
{
    /// <summary>One player as a placement rule sees it. Team-blind placements must not read <see cref="Team"/>.</summary>
    public readonly struct PlacementPlayer
    {
        public readonly Vector2 Feet;
        public readonly Team Team;
        public readonly PlayerOutcome Outcome;

        public PlacementPlayer(Vector2 feet, Team team, PlayerOutcome outcome)
        {
            Feet = feet;
            Team = team;
            Outcome = outcome;
        }
    }

    /// <summary>Everything a placement rule may look at. Plain data: placements are pure functions of it (plus <see cref="Rng"/>).</summary>
    public sealed class PlacementInput
    {
        public LevelGrid Grid;
        public IReadOnlyDictionary<Vector2Int, float> Distances; // LevelGrid.DistancesToExit on the current grid (world cells)
        public IReadOnlyList<PlacementPlayer> Players;
        public int CoarseCell, CoarseWidth, CoarseHeight;
        public int Lead;                                         // path tiles ahead of the leader to aim at
        public System.Random Rng;                                // seeded by the director; never UnityEngine.Random
    }

    /// <summary>Where the scripted director tries to put a spike edit: coarse cells in preference order (the director tries the first few).</summary>
    public interface IEditPlacement
    {
        IReadOnlyList<Vector2Int> Candidates(PlacementInput input);
    }

    /// <summary>The most candidates a placement offers, and the most the director tries per decision.</summary>
    public static class PlacementDefaults
    {
        public const int Tries = 4;
    }

    /// <summary>A uniform random coarse cell: the same dose as the others, no information.</summary>
    public sealed class RandomPlacement : IEditPlacement
    {
        private const int Tries = PlacementDefaults.Tries;

        public IReadOnlyList<Vector2Int> Candidates(PlacementInput input)
        {
            var list = new List<Vector2Int>(Tries);
            for (int i = 0; i < Tries; i++) list.Add(new Vector2Int(input.Rng.Next(input.CoarseWidth), input.Rng.Next(input.CoarseHeight)));
            return list;
        }
    }

    /// <summary>Walks the descending-distance path from a start cell: the cells ahead of it on the way to the exit.</summary>
    internal static class PathAhead
    {
        private const int NearRadius = 4, FarRadius = 16;

        /// <summary>Greedy path of (cell, distance-to-exit), each step the smallest descent within reach (the near radius, then the far one). Ends at the exit side, when stuck, or once <paramref name="reach"/> of descent is collected (all the targets need).</summary>
        public static List<(Vector2Int cell, float dist)> Walk(IReadOnlyDictionary<Vector2Int, float> dist, Vector2Int start, float startDist, float reach)
        {
            var path = new List<(Vector2Int, float)> { (start, startDist) };
            var cell = start;
            float d = startDist;
            for (int guard = 0; guard < 2000 && d > 0 && startDist - d < reach; guard++)
            {
                if (!Step(dist, cell, d, NearRadius, out var next, out float nd) && !Step(dist, cell, d, FarRadius, out next, out nd)) break;
                path.Add((next, nd));
                cell = next;
                d = nd;
            }
            return path;
        }

        private static bool Step(IReadOnlyDictionary<Vector2Int, float> dist, Vector2Int cell, float d, int radius, out Vector2Int next, out float nextDist)
        {
            next = cell;
            nextDist = float.MinValue;
            for (int dx = -radius; dx <= radius; dx++)
            for (int dy = -radius; dy <= radius; dy++)
            {
                var n = new Vector2Int(cell.x + dx, cell.y + dy);
                if (!dist.TryGetValue(n, out float nd) || nd >= d - 0.0001f || nd <= nextDist) continue;
                next = n;
                nextDist = nd;
            }
            return nextDist > float.MinValue;
        }

        /// <summary>Descent the targets can ask for: the lead plus one coarse cell per retry.</summary>
        public static float Reach(PlacementInput i) => i.Lead + PlacementDefaults.Tries * i.CoarseCell;

        /// <summary>The first path cells at least lead + attempt * coarse tiles ahead of the start, as coarse-grid cells (one per attempt).</summary>
        public static List<(Vector2Int coarse, float dist)> Targets(PlacementInput i, List<(Vector2Int cell, float dist)> path, int attempts)
        {
            var targets = new List<(Vector2Int, float)>(attempts);
            float start = path[0].dist;
            for (int a = 0; a < attempts; a++)
            {
                float need = i.Lead + a * i.CoarseCell;
                foreach (var (cell, d) in path)
                {
                    if (start - d < need) continue;
                    var local = cell - i.Grid.Origin;
                    targets.Add((new Vector2Int(local.x / i.CoarseCell, local.y / i.CoarseCell), d));
                    break;
                }
            }
            return targets;
        }

        /// <summary>Path distance of the cell a player will stand on, or null (mid-pit, off the reachable map).</summary>
        public static (Vector2Int cell, float dist)? Locate(PlacementInput i, Vector2 feet) =>
            i.Grid.LandingCell(feet) is { } c && i.Distances.TryGetValue(c, out float d) ? (c, d) : null;
    }

    /// <summary>
    /// Team-blind: aims at the floor L path tiles ahead of the player closest to the exit (the leader), L = what the leader covers during the warning
    /// plus the minimum edit distance. Reads feet positions only, never <see cref="Team"/>.
    /// </summary>
    public sealed class AheadOfLeaderPlacement : IEditPlacement
    {
        private const int Tries = PlacementDefaults.Tries;

        public IReadOnlyList<Vector2Int> Candidates(PlacementInput input)
        {
            var result = new List<Vector2Int>(Tries);
            (Vector2Int cell, float dist)? leader = null;
            foreach (var p in input.Players)
            {
                if (p.Outcome != PlayerOutcome.Active) continue;
                if (PathAhead.Locate(input, p.Feet) is { } at && (leader == null || at.dist < leader.Value.dist)) leader = at;
            }
            if (leader == null) return result;
            var path = PathAhead.Walk(input.Distances, leader.Value.cell, leader.Value.dist, PathAhead.Reach(input));
            foreach (var (coarse, _) in PathAhead.Targets(input, path, Tries)) result.Add(coarse);
            return result;
        }
    }

    /// <summary>
    /// DIAGNOSTIC ONLY, never a difficulty lever. Aims at the floor L tiles ahead of the leading protagonist, but only once the best
    /// antagonist is already past that spot (or finished): it measures the timing exploit that simultaneous same-level teams allow.
    /// </summary>
    public sealed class AheadOfProtagonistPlacement : IEditPlacement
    {
        private const int Tries = PlacementDefaults.Tries;

        public IReadOnlyList<Vector2Int> Candidates(PlacementInput input)
        {
            var result = new List<Vector2Int>(Tries);
            (Vector2Int cell, float dist)? leader = null;
            float bestAntagonist = float.MaxValue; // smallest distance-to-exit = furthest along
            foreach (var p in input.Players)
            {
                if (p.Team == Team.Antagonist && p.Outcome == PlayerOutcome.Finished) bestAntagonist = float.MinValue;
                if (p.Outcome != PlayerOutcome.Active) continue;
                if (PathAhead.Locate(input, p.Feet) is not { } at) continue;
                if (p.Team == Team.Protagonist && (leader == null || at.dist < leader.Value.dist)) leader = at;
                else if (p.Team == Team.Antagonist) bestAntagonist = Mathf.Min(bestAntagonist, at.dist);
            }
            if (leader == null) return result;
            var path = PathAhead.Walk(input.Distances, leader.Value.cell, leader.Value.dist, PathAhead.Reach(input));
            foreach (var (coarse, dist) in PathAhead.Targets(input, path, Tries))
                if (bestAntagonist <= dist) result.Add(coarse); // the antagonist already stands at or beyond the target
            return result;
        }
    }

    /// <summary>
    /// The scripted Mastermind (MastermindMode.Scripted, training/session files only): no ML, no trainer. On the RL Mastermind's clock it asks
    /// <see cref="LevelEditor.Request"/> for spikes at the cell its <see cref="DirectorPlacement"/> picks, so it gets the same edit rules and nothing more.
    /// </summary>
    public sealed class ScriptedDirectorBrain : IMastermindBrain
    {
        private readonly Dictionary<DirectorPlacement, Func<IEditPlacement>> _placements = new()
        {
            [DirectorPlacement.Random] = () => new RandomPlacement(),
            [DirectorPlacement.AheadOfLeader] = () => new AheadOfLeaderPlacement(),
            [DirectorPlacement.AheadOfProtagonist] = () => new AheadOfProtagonistPlacement(),
        };

        public void Attach(LevelEditHost host, in MastermindContext context)
        {
            var make = _placements.TryGetValue(context.Session.DirectorPlacement, out var f) ? f : _placements[DirectorPlacement.AheadOfLeader];
            ScriptedDirector.AddTo(host.gameObject, context.Episode, host, context.Session, context.Stats, make());
        }
    }

    /// <summary>Drives one level's edits for <see cref="ScriptedDirectorBrain"/>. Runs after LevelEditHost so a due edit has been applied before it decides.</summary>
    [DefaultExecutionOrder(100)]
    public sealed class ScriptedDirector : MonoBehaviour
    {
        private EpisodeManager _episode;
        private LevelEditHost _host;
        private SessionSettings _s;
        private PlayerMotorStats _stats;
        private IEditPlacement _placement;
        private System.Random _rng;
        private int _baseSeed;
        private float _nextDecision;
        private Dictionary<Vector2Int, float> _distances; // per episode; null = rebuild (the level changed)
        private readonly List<PlacementPlayer> _players = new();

        public static ScriptedDirector AddTo(GameObject go, EpisodeManager episode, LevelEditHost host, SessionSettings s, PlayerMotorStats stats, IEditPlacement placement)
        {
            var d = go.AddComponent<ScriptedDirector>();
            d._episode = episode;
            d._host = host;
            d._s = s;
            d._stats = stats;
            d._placement = placement;
            d._baseSeed = s.Seed != 0 ? s.Seed : Environment.TickCount;
            d.BeginEpisode();
            episode.Respawned += d.BeginEpisode;
            host.Editor.Applied += _ => d._distances = null;
            return d;
        }

        private void BeginEpisode()
        {
            _nextDecision = _s.MastermindInterval;
            _distances = null;
            _rng = new System.Random(unchecked(_baseSeed * 7919 + _episode.Episode * 104729 + 13)); // per episode, so cells with different doses draw the same stream
        }

        private void OnDestroy()
        {
            if (_episode != null) _episode.Respawned -= BeginEpisode;
        }

        private void FixedUpdate()
        {
            if (_episode == null || _episode.CountingDown || _episode.Elapsed < _nextDecision) return;
            _nextDecision = _episode.Elapsed + _s.MastermindInterval;
            Decide();
        }

        private void Decide()
        {
            var editor = _host.Editor;
            if (editor.Pending != null || editor.Remaining <= 0) return;
            _players.Clear();
            foreach (var p in _episode.Players)
                _players.Add(new PlacementPlayer(LevelEditHost.FeetOf(p.Motor.transform.position), p.Team, p.Outcome));
            _distances ??= editor.Grid.DistancesToExit(_stats);
            var input = new PlacementInput
            {
                Grid = editor.Grid, Distances = _distances, Players = _players, Rng = _rng,
                CoarseCell = editor.Rules.CoarseCell, CoarseWidth = editor.CoarseWidth, CoarseHeight = editor.CoarseHeight,
                Lead = LeadFor(_stats, editor.Rules),
            };
            RequestFirstFair(editor, _placement, input, _episode.Elapsed);
        }

        /// <summary>Asks the editor for the placement's candidates in order until one is accepted (or the budget/clock says stop). Returns the last result, NoEdit if there was no candidate.</summary>
        public static EditResult RequestFirstFair(LevelEditor editor, IEditPlacement placement, PlacementInput input, float now)
        {
            var last = EditResult.NoEdit;
            foreach (var coarse in placement.Candidates(input))
            {
                last = editor.Request(EditKind.PlaceSpikes, coarse, now);
                if (last == EditResult.Scheduled || last == EditResult.Busy || last == EditResult.OutOfBudget) break;
            }
            return last;
        }

        /// <summary>Path tiles to aim ahead of the leader: what it covers during the warning, plus the minimum edit distance, plus one.</summary>
        public static int LeadFor(PlayerMotorStats stats, EditRules rules) =>
            Mathf.CeilToInt(stats.MaxSpeed * rules.TelegraphSeconds) + rules.MinPlayerDistance + 1;
    }
}
