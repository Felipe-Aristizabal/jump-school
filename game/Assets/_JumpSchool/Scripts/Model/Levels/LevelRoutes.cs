using System.Collections.Generic;
using UnityEngine;

namespace JumpSchool.Model
{
    /// <summary>Searches the way to the exit: a graph whose nodes are the cells to stand on and whose edges are the moves of <see cref="LevelMoves"/>.</summary>
    public static class LevelRoutes
    {
        /// <summary>Can a player get from the spawn point to the exit?</summary>
        public static bool Solvable(this LevelGrid grid, PlayerMotorStats stats) => grid.Solvable(stats, grid.Spawn);

        /// <summary>Can a player standing in <paramref name="from"/> (a world cell) reach the exit?</summary>
        public static bool Solvable(this LevelGrid grid, PlayerMotorStats stats, Vector2Int from)
        {
            var seen = new HashSet<Vector2Int> { from };
            var queue = new Queue<Vector2Int>(seen);
            while (queue.Count > 0)
                foreach (var move in grid.MovesFrom(stats, queue.Dequeue()))
                {
                    if (move.Exit) return true;
                    if (move.Landed is { } next && seen.Add(next)) queue.Enqueue(next);
                }
            return false;
        }

        /// <summary>
        /// Which of the cells reachable from <paramref name="starts"/> can reach the exit, in one pass instead of one search per start.
        /// For every start c: <c>result.Contains(c) == Solvable(stats, c)</c>.
        /// </summary>
        public static HashSet<Vector2Int> CellsThatReachExit(this LevelGrid grid, PlayerMotorStats stats, IEnumerable<Vector2Int> starts)
        {
            var graph = Explore(grid, stats, starts);
            var reached = new HashSet<Vector2Int>(graph.AtExit);
            var open = new Stack<Vector2Int>(graph.AtExit);
            while (open.Count > 0) // backward: what has a move into a cell that reaches the exit reaches it too
                foreach (var from in graph.Into(open.Pop()))
                    if (reached.Add(from)) open.Push(from);
            return reached;
        }

        /// <summary>
        /// Cost to the exit for every cell reachable from the spawn point: each move costs the tiles it covers (|dx| + |dy|) and the
        /// cheapest route wins (Dijkstra over the reversed moves). Cells that can't reach the exit are left out.
        /// The reward for progress uses it, so that detours and climbs count as progress.
        /// </summary>
        public static Dictionary<Vector2Int, float> DistancesToExit(this LevelGrid grid, PlayerMotorStats stats)
        {
            var graph = Explore(grid, stats, new[] { grid.Spawn });
            var distances = new Dictionary<Vector2Int, float>();
            var frontier = new SortedSet<(float distance, int x, int y)>();
            foreach (var cell in graph.AtExit) Relax(cell, Steps(cell, grid.Exit));
            while (frontier.Count > 0)
            {
                var nearest = frontier.Min;
                frontier.Remove(nearest);
                var cell = new Vector2Int(nearest.x, nearest.y);
                foreach (var from in graph.Into(cell)) Relax(from, nearest.distance + Steps(from, cell));
            }
            return distances;

            void Relax(Vector2Int cell, float distance)
            {
                if (distances.TryGetValue(cell, out float old))
                {
                    if (old <= distance) return;
                    frontier.Remove((old, cell.x, cell.y));
                }
                distances[cell] = distance;
                frontier.Add((distance, cell.x, cell.y));
            }
        }

        private static int Steps(Vector2Int a, Vector2Int b) => Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y);

        /// <summary>All cells that can be reached, with the moves that lead into each of them.</summary>
        private static Graph Explore(LevelGrid grid, PlayerMotorStats stats, IEnumerable<Vector2Int> starts)
        {
            var graph = new Graph();
            var seen = new HashSet<Vector2Int>(starts);
            var queue = new Queue<Vector2Int>(seen);
            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                foreach (var move in grid.MovesFrom(stats, cell))
                {
                    if (move.Exit) graph.AtExit.Add(cell);
                    if (move.Exit || move.Landed is not { } next || next == cell) continue;
                    graph.Add(cell, next);
                    if (seen.Add(next)) queue.Enqueue(next);
                }
            }
            return graph;
        }

        private class Graph
        {
            private static readonly HashSet<Vector2Int> None = new();
            private readonly Dictionary<Vector2Int, HashSet<Vector2Int>> _sources = new();

            /// <summary>The cells with a move that touches the exit.</summary>
            public readonly HashSet<Vector2Int> AtExit = new();

            public void Add(Vector2Int from, Vector2Int to)
            {
                if (!_sources.TryGetValue(to, out var sources)) _sources[to] = sources = new HashSet<Vector2Int>();
                sources.Add(from);
            }

            public IEnumerable<Vector2Int> Into(Vector2Int cell) => _sources.GetValueOrDefault(cell, None);
        }
    }
}
