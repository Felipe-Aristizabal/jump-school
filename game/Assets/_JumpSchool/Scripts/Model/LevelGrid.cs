using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace RLPlatform.Model
{
    /// <summary>Which way a spike tile points. Up = on the floor (the art's default), Down = hanging from a ceiling, Left/Right = on a wall.</summary>
    public enum HazardFacing : byte { Up, Down, Left, Right }

    /// <summary>
    /// A level as tiles: what the generator produces, the Mastermind edits, and <see cref="Solvable"/> checks.
    /// Cell (x, y) covers world [x, x+1] x [y, y+1] (1 tile = 1 unit); <see cref="Origin"/> is the world cell of index (0, 0).
    /// </summary>
    public class LevelGrid
    {
        public readonly int Width, Height;
        public Vector2Int Origin;
        public readonly bool[,] Solid, Hazard;
        public readonly HazardFacing[,] Facing; // per hazard cell; Up unless set
        public Vector2Int Spawn, Exit; // world cells: Spawn = the player's feet cell, Exit = the Exit object's cell (trigger spans it and the cell below)

        public LevelGrid(int width, int height, Vector2Int origin)
        {
            Width = width; Height = height; Origin = origin;
            Solid = new bool[width, height];
            Hazard = new bool[width, height];
            Facing = new HazardFacing[width, height];
        }

        /// <summary>The level's own tiles are the palette: the first ground / spike tile painted in the scene.</summary>
        public static TileBase FirstTile(Tilemap map)
        {
            foreach (var c in map.cellBounds.allPositionsWithin)
                if (map.GetTile(c) is { } t) return t;
            throw new MissingReferenceException($"{map.name} has no tiles to reuse as the palette for generated levels and edits");
        }

        /// <summary>
        /// The level flipped left-right inside the same frame: spawn and exit swap sides, wall spikes swap facing.
        /// Physics and the checker are symmetric, so a mirrored solvable level is solvable.
        /// </summary>
        public LevelGrid Mirrored()
        {
            var g = new LevelGrid(Width, Height, Origin);
            for (int x = 0; x < Width; x++)
            for (int y = 0; y < Height; y++)
            {
                int mx = Width - 1 - x;
                g.Solid[mx, y] = Solid[x, y];
                if (!Hazard[x, y]) continue;
                var f = Facing[x, y];
                g.SetHazard(mx, y, f == HazardFacing.Left ? HazardFacing.Right : f == HazardFacing.Right ? HazardFacing.Left : f);
            }
            Vector2Int Flip(Vector2Int c) => new(Origin.x + Width - 1 - (c.x - Origin.x), c.y);
            g.Spawn = Flip(Spawn);
            g.Exit = Flip(Exit);
            return g;
        }

        public LevelGrid Clone()
        {
            var g = new LevelGrid(Width, Height, Origin) { Spawn = Spawn, Exit = Exit };
            System.Array.Copy(Solid, g.Solid, Solid.Length);
            System.Array.Copy(Hazard, g.Hazard, Hazard.Length);
            System.Array.Copy(Facing, g.Facing, Facing.Length);
            return g;
        }

        /// <summary>Places a spike pointing <paramref name="facing"/> at grid index (x, y).</summary>
        public void SetHazard(int x, int y, HazardFacing facing = HazardFacing.Up)
        {
            Hazard[x, y] = true;
            Facing[x, y] = facing;
        }

        // The spike art points up; the tilemap rotates it per cell (z degrees, counter-clockwise).
        public static float Angle(HazardFacing f) => f switch { HazardFacing.Down => 180, HazardFacing.Left => 90, HazardFacing.Right => 270, _ => 0 };

        public static HazardFacing FacingFromAngle(float degrees)
        {
            int a = ((Mathf.RoundToInt(degrees / 90f) % 4) + 4) % 4;
            return a switch { 1 => HazardFacing.Left, 2 => HazardFacing.Down, 3 => HazardFacing.Right, _ => HazardFacing.Up };
        }

        public bool IsSolid(int x, int y) => !InBounds(x, y) ? y >= Origin.y : Solid[x - Origin.x, y - Origin.y]; // walls/ceiling outside, open below (falls are deaths)
        public bool IsHazard(int x, int y) => InBounds(x, y) && Hazard[x - Origin.x, y - Origin.y];
        private bool InBounds(int x, int y) => x >= Origin.x && y >= Origin.y && x < Origin.x + Width && y < Origin.y + Height;

        public static LevelGrid FromTilemaps(Tilemap ground, Tilemap hazards, Vector3 spawn, Vector3 exit)
        {
            var b = ground.cellBounds;
            b.SetMinMax(Vector3Int.Min(b.min, hazards.cellBounds.min), Vector3Int.Max(b.max, hazards.cellBounds.max));
            var g = new LevelGrid(b.size.x, b.size.y, new Vector2Int(b.xMin, b.yMin));
            foreach (var c in b.allPositionsWithin)
            {
                g.Solid[c.x - b.xMin, c.y - b.yMin] = ground.HasTile(c);
                if (hazards.HasTile(c)) g.SetHazard(c.x - b.xMin, c.y - b.yMin, FacingFromAngle(hazards.GetTransformMatrix(c).rotation.eulerAngles.z));
            }
            g.Spawn = (Vector2Int)ground.WorldToCell(spawn);
            g.Exit = (Vector2Int)ground.WorldToCell(exit);
            return g;
        }

        /// <summary>ASCII, top row first: '#' solid, spikes '^' (up) 'v' (down) '<' '>' (on walls), 'S' spawn, 'E' exit, anything else empty. Bottom row sits at <paramref name="originY"/>.</summary>
        public static LevelGrid Parse(string[] rows, int originX = 0, int originY = 0)
        {
            var g = new LevelGrid(rows[0].Length, rows.Length, new Vector2Int(originX, originY));
            for (int r = 0; r < rows.Length; r++)
            for (int x = 0; x < rows[r].Length; x++)
            {
                int y = rows.Length - 1 - r;
                char ch = rows[r][x];
                g.Solid[x, y] = ch == '#';
                int f = HazardChars.IndexOf(ch);
                if (f >= 0) g.SetHazard(x, y, (HazardFacing)f);
                if (ch == 'S') g.Spawn = new Vector2Int(originX + x, originY + y);
                if (ch == 'E') g.Exit = new Vector2Int(originX + x, originY + y);
            }
            return g;
        }

        private const string HazardChars = "^v<>"; // indexed by HazardFacing

        public override string ToString()
        {
            var sb = new StringBuilder();
            for (int y = Height - 1; y >= 0; y--)
            {
                for (int x = 0; x < Width; x++)
                {
                    var c = new Vector2Int(Origin.x + x, Origin.y + y);
                    sb.Append(c == Spawn ? 'S' : c == Exit ? 'E' : Hazard[x, y] ? HazardChars[(int)Facing[x, y]] : Solid[x, y] ? '#' : '.');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>Writes the grid into the scene's tilemaps and rebuilds their colliders now, so the next physics step sees the new level.</summary>
        public void Paint(Tilemap ground, Tilemap hazards, TileBase groundTile, TileBase hazardTile) =>
            Paint(ground, hazards, groundTile, hazardTile, new RectInt(0, 0, Width, Height));

        /// <summary>Repaints only <paramref name="area"/> (grid indices, grown by one tile so the ground's rule tiles re-pick their edges).</summary>
        public void Paint(Tilemap ground, Tilemap hazards, TileBase groundTile, TileBase hazardTile, RectInt area)
        {
            int x0 = Mathf.Max(0, area.xMin - 1), y0 = Mathf.Max(0, area.yMin - 1);
            int x1 = Mathf.Min(Width, area.xMax + 1), y1 = Mathf.Min(Height, area.yMax + 1);
            PaintBlock(ground, hazards, groundTile, hazardTile, x0, y0, x1 - x0, y1 - y0);
        }

        private void PaintBlock(Tilemap ground, Tilemap hazards, TileBase groundTile, TileBase hazardTile, int bx, int by, int bw, int bh)
        {
            var bounds = new BoundsInt(Origin.x + bx, Origin.y + by, 0, bw, bh, 1);
            var groundTiles = new TileBase[bw * bh];
            var hazardTiles = new TileBase[bw * bh];
            for (int y = 0; y < bh; y++)
            for (int x = 0; x < bw; x++)
            {
                groundTiles[x + y * bw] = Solid[bx + x, by + y] ? groundTile : null;
                hazardTiles[x + y * bw] = Hazard[bx + x, by + y] ? hazardTile : null;
            }
            ground.SetTilesBlock(bounds, groundTiles);
            hazards.SetTilesBlock(bounds, hazardTiles);
            for (int y = by; y < by + bh; y++)
            for (int x = bx; x < bx + bw; x++)
            {
                if (!Hazard[x, y]) continue;
                var cell = new Vector3Int(Origin.x + x, Origin.y + y, 0);
                hazards.SetTileFlags(cell, TileFlags.None); // tiles lock their transform by default
                hazards.SetTransformMatrix(cell, Matrix4x4.Rotate(Quaternion.Euler(0, 0, Angle(Facing[x, y]))));
            }
            foreach (var map in new[] { ground, hazards })
            {
                if (map.TryGetComponent(out TilemapCollider2D tc)) tc.ProcessTilemapChanges();
                if (map.TryGetComponent(out CompositeCollider2D cc)) cc.GenerateGeometry();
            }
        }

        #region Solvability

        /// <summary>
        /// Can a player get from Spawn to the Exit? Breadth-first search over standing cells, where every edge is a short
        /// simulated move (walk, or jump with a given hold time and air control) using <see cref="PlayerMotor"/>'s rules.
        /// Errs toward "unsolvable": box body instead of capsule, no coyote time, at most a one-tile run-up.
        /// CheckerFidelityTest replays every edge in real physics: 0 cases where the sim survives and the real body dies.
        /// </summary>
        public bool Solvable(PlayerMotorStats stats) => Solvable(stats, Spawn);

        /// <summary>Can a player standing in <paramref name="from"/> (a world cell) reach the Exit? Same search as <see cref="Solvable(PlayerMotorStats)"/>, from any start.</summary>
        public bool Solvable(PlayerMotorStats stats, Vector2Int from)
        {
            var start = from;
            var seen = new HashSet<Vector2Int> { start };
            var queue = new Queue<Vector2Int>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                foreach (var dir in Dirs)
                foreach (var run in Runs)
                {
                    if (run && !Standable(cell.x - dir, cell.y)) continue; // a running start needs a tile of run-up behind
                    foreach (var (hold, steer) in Moves)
                    {
                        var r = Simulate(stats, cell, dir, run, hold, steer);
                        if (r.Exit) return true;
                        if (r.Landed is { } next && seen.Add(next)) queue.Enqueue(next);
                    }
                }
            }
            return false;
        }

        // Scratch for CellsThatReachExit, reused across calls (single-threaded; cleared on entry). Cells are numbered in discovery order,
        // so the cell list doubles as the BFS queue; reverse edges are linked lists threaded through three int lists.
        private static readonly Dictionary<Vector2Int, int> ReachIds = new();
        private static readonly List<Vector2Int> ReachCells = new();
        private static readonly List<int> ReachHead = new(), ReachEdgeFrom = new(), ReachEdgeNext = new(), ReachStack = new();
        private static readonly List<bool> ReachDone = new();

        /// <summary>
        /// Which of the cells reachable from <paramref name="starts"/> can reach the Exit, in one pass instead of one <see cref="Solvable(PlayerMotorStats, Vector2Int)"/>
        /// search per start: a single forward exploration from every start (same moves, run-up rule and <see cref="Simulate"/>) records the
        /// reverse edges and the cells with a move that touches the Exit, then a backward search from those cells marks everything that leads to them.
        /// For every start c: <c>result.Contains(c) == Solvable(stats, c)</c>.
        /// </summary>
        public HashSet<Vector2Int> CellsThatReachExit(PlayerMotorStats stats, IEnumerable<Vector2Int> starts)
        {
            ReachIds.Clear(); ReachCells.Clear(); ReachHead.Clear(); ReachEdgeFrom.Clear(); ReachEdgeNext.Clear(); ReachStack.Clear(); ReachDone.Clear();
            foreach (var s in starts) Discover(s);

            for (int i = 0; i < ReachCells.Count; i++) // ReachCells grows while we walk it: the queue
            {
                var cell = ReachCells[i];
                foreach (var dir in Dirs)
                foreach (var run in Runs)
                {
                    if (run && !Standable(cell.x - dir, cell.y)) continue;
                    foreach (var (hold, steer) in Moves)
                    {
                        var r = Simulate(stats, cell, dir, run, hold, steer);
                        if (r.Exit)
                        {
                            if (!ReachDone[i]) { ReachDone[i] = true; ReachStack.Add(i); }
                        }
                        else if (r.Landed is { } next && next != cell)
                        {
                            int n = Discover(next);
                            ReachEdgeFrom.Add(i);
                            ReachEdgeNext.Add(ReachHead[n]);
                            ReachHead[n] = ReachEdgeFrom.Count - 1;
                        }
                    }
                }
            }

            while (ReachStack.Count > 0) // backward: everything with a move into a cell that reaches the Exit reaches it too
            {
                int n = ReachStack[^1];
                ReachStack.RemoveAt(ReachStack.Count - 1);
                for (int e = ReachHead[n]; e >= 0; e = ReachEdgeNext[e])
                {
                    int from = ReachEdgeFrom[e];
                    if (ReachDone[from]) continue;
                    ReachDone[from] = true;
                    ReachStack.Add(from);
                }
            }

            var result = new HashSet<Vector2Int>();
            for (int i = 0; i < ReachCells.Count; i++)
                if (ReachDone[i]) result.Add(ReachCells[i]);
            return result;

            int Discover(Vector2Int c)
            {
                if (ReachIds.TryGetValue(c, out int id)) return id;
                id = ReachCells.Count;
                ReachIds[c] = id;
                ReachCells.Add(c);
                ReachHead.Add(-1);
                ReachDone.Add(false);
                return id;
            }
        }

        /// <summary>
        /// Cost-to-exit for every standing cell reachable from Spawn, along the same simulated moves <see cref="Solvable"/> searches:
        /// each move costs the tiles it covers (|dx| + |dy|), cheapest route wins (Dijkstra over the reversed move graph).
        /// Cells that can't reach the exit are left out. Progress shaping uses it so detours and climbs pay as progress.
        /// </summary>
        public Dictionary<Vector2Int, float> DistancesToExit(PlayerMotorStats stats)
        {
            var incoming = new Dictionary<Vector2Int, List<(Vector2Int from, float cost)>>();
            var dist = new Dictionary<Vector2Int, float>();
            var frontier = new SortedSet<(float d, int x, int y)>();
            var seen = new HashSet<Vector2Int> { Spawn };
            var queue = new Queue<Vector2Int>();
            queue.Enqueue(Spawn);
            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                foreach (var dir in Dirs)
                foreach (var run in Runs)
                {
                    if (run && !Standable(cell.x - dir, cell.y)) continue;
                    foreach (var (hold, steer) in Moves)
                    {
                        var r = Simulate(stats, cell, dir, run, hold, steer);
                        if (r.Exit) Relax(cell, Mathf.Abs(Exit.x - cell.x) + Mathf.Abs(Exit.y - cell.y));
                        else if (r.Landed is { } next && next != cell)
                        {
                            if (!incoming.TryGetValue(next, out var list)) incoming[next] = list = new List<(Vector2Int, float)>();
                            list.Add((cell, Mathf.Abs(next.x - cell.x) + Mathf.Abs(next.y - cell.y)));
                            if (seen.Add(next)) queue.Enqueue(next);
                        }
                    }
                }
            }

            var done = new HashSet<Vector2Int>();
            while (frontier.Count > 0)
            {
                var (d, x, y) = frontier.Min;
                frontier.Remove(frontier.Min);
                var cell = new Vector2Int(x, y);
                if (!done.Add(cell) || !incoming.TryGetValue(cell, out var sources)) continue;
                foreach (var (from, cost) in sources) Relax(from, d + cost);
            }
            return dist;

            void Relax(Vector2Int cell, float d)
            {
                if (dist.TryGetValue(cell, out var old))
                {
                    if (old <= d) return;
                    frontier.Remove((old, cell.x, cell.y));
                }
                dist[cell] = d;
                frontier.Add((d, cell.x, cell.y));
            }
        }

        private static readonly int[] Dirs = { -1, 1 };
        private static readonly bool[] Runs = { false, true };
        // (jump hold in steps, 0 = walk off; steps of steering before letting go in the air)
        public struct MoveResult
        {
            public bool Exit, Dead;      // touched the exit / a hazard or fell out of the level
            public Vector2Int? Landed;   // standing cell where the move came to rest (null: still airborne or no standable support)
            public int Steps;            // fixed steps simulated
        }

        public static readonly (int hold, int steer)[] Moves =
        {
            (0, 999),
            (3, 999), (6, 999), (10, 999), (999, 999),
            (6, 10), (10, 15), (999, 12), (999, 20), (999, 30),
        };

        private const float Dt = 0.02f, HalfWidth = 0.45f, BodyHeight = 1.25f, Eps = 0.001f;
        private const float HazardHeight = 0.61f; // measured: the Hazard (spike) tile's collider fills the bottom 0.61 of its cell
        private const int MaxSteps = 200;

        public bool Standable(int x, int y) => !IsSolid(x, y) && !IsSolid(x, y + 1) && IsSolid(x, y - 1) && !IsHazard(x, y) && !IsHazard(x, y + 1);

        /// <summary>One search edge: from standing in <paramref name="from"/>, step k uses Move = k < steer ? dir : 0, JumpDown = k == 0 && hold > 0, JumpHeld = k < hold.</summary>
        public MoveResult Simulate(PlayerMotorStats s, Vector2Int from, int dir, bool run, int hold, int steer)
        {
            var pos = new Vector2(from.x + 0.5f, from.y); // feet, centered in the cell
            var vel = new Vector2(run ? dir * s.MaxSpeed : 0, 0);
            bool grounded = true, airborne = false, endedEarly = false;

            for (int step = 0; step < MaxSteps; step++)
            {
                // PlayerMotor order: collisions, jump, direction, gravity, then the body moves.
                bool wasGrounded = grounded;
                grounded = Overlaps(pos.x, pos.y - s.GrounderDistance, solid: true);
                if (Overlaps(pos.x, pos.y + s.GrounderDistance, solid: true)) vel.y = Mathf.Min(0, vel.y); // ceiling
                if (!wasGrounded && grounded) endedEarly = false;

                bool held = hold > 0 && step < hold;
                if (step == 0 && hold > 0 && grounded) vel.y = s.JumpPower;
                else if (!endedEarly && !grounded && !held && vel.y > 0) endedEarly = true;

                float move = step < steer ? dir : 0;
                vel.x = move == 0
                    ? Mathf.MoveTowards(vel.x, 0, (grounded ? s.GroundDeceleration : s.AirDeceleration) * Dt)
                    : Mathf.MoveTowards(vel.x, move * s.MaxSpeed, s.Acceleration * Dt);

                if (grounded && vel.y <= 0) vel.y = s.GroundingForce;
                else
                {
                    float g = s.FallAcceleration * (endedEarly && vel.y > 0 ? s.JumpEndEarlyGravityModifier : 1);
                    vel.y = Mathf.MoveTowards(vel.y, -s.MaxFallSpeed, g * Dt);
                }

                // Axis-separated move; blocked axes stop the body but, like PlayerMotor's _frameVelocity, keep the intent.
                float nx = pos.x + vel.x * Dt;
                if (!Overlaps(nx, pos.y, solid: true)) pos.x = nx;
                float ny = pos.y + vel.y * Dt;
                if (!Overlaps(pos.x, ny, solid: true)) pos.y = ny;
                else if (vel.y < 0) pos.y = Mathf.Floor(ny) + 1; // land on the tile top
                else pos.y = Mathf.Ceil(ny + BodyHeight) - 1 - BodyHeight - Eps; // bump the ceiling

                if (Overlaps(pos.x, pos.y, solid: false) || pos.y < Origin.y - 2) return new MoveResult { Dead = true, Steps = step + 1 }; // hazard or fell out
                if (TouchesExit(pos)) return new MoveResult { Exit = true, Steps = step + 1 };

                bool onGround = Overlaps(pos.x, pos.y - s.GrounderDistance, solid: true);
                if (!onGround) airborne = true;
                var cell = new Vector2Int(Mathf.FloorToInt(pos.x), Mathf.RoundToInt(pos.y));
                if (onGround && (airborne || cell != from) && vel.y <= 0)
                    return new MoveResult { Landed = StandingCell(pos), Steps = step + 1 };
            }
            return new MoveResult { Steps = MaxSteps };
        }

        /// <summary>The standing cell for feet at <paramref name="feet"/>: the cell under the body center, or, when the center hangs over a gap, the supporting tile under one side. Null if neither is standable.</summary>
        public Vector2Int? StandingCell(Vector2 feet)
        {
            var center = new Vector2Int(Mathf.FloorToInt(feet.x), Mathf.RoundToInt(feet.y));
            return Standable(center.x, center.y) ? center : NearestStandable(feet);
        }

        /// <summary>
        /// Where a player at <paramref name="feet"/> will be standing: <see cref="StandingCell"/>, otherwise the first standable cell straight
        /// below the feet (a mid-air player lands there), looking at the body's centre column first, then the columns its width covers
        /// (a body straddling a ledge edge lands on the ledge). Null when nothing is below (falling into a pit: that player is doomed anyway).
        /// </summary>
        public Vector2Int? LandingCell(Vector2 feet)
        {
            if (StandingCell(feet) is { } standing) return standing;
            int center = Mathf.FloorToInt(feet.x), left = Mathf.FloorToInt(feet.x - HalfWidth), right = Mathf.FloorToInt(feet.x + HalfWidth);
            for (int y = Mathf.RoundToInt(feet.y) - 1; y >= Origin.y; y--)
            {
                if (Standable(center, y)) return new Vector2Int(center, y);
                if (left != center && Standable(left, y)) return new Vector2Int(left, y);
                if (right != center && Standable(right, y)) return new Vector2Int(right, y);
            }
            return null;
        }

        private Vector2Int? NearestStandable(Vector2 feet)
        {
            int y = Mathf.RoundToInt(feet.y);
            foreach (float side in new[] { -HalfWidth, HalfWidth })
            {
                int x = Mathf.FloorToInt(feet.x + side);
                if (Standable(x, y)) return new Vector2Int(x, y);
            }
            return null;
        }

        private bool Overlaps(float cx, float feetY, bool solid)
        {
            int x0 = Mathf.FloorToInt(cx - HalfWidth + Eps), x1 = Mathf.FloorToInt(cx + HalfWidth - Eps);
            int y0 = Mathf.FloorToInt(feetY + Eps), y1 = Mathf.FloorToInt(feetY + BodyHeight - Eps);
            for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
                if (solid ? IsSolid(x, y) : IsHazard(x, y) && HitsSpike(x, y, cx, feetY)) return true;
            return false;
        }

        // The spike's collider fills HazardHeight of its cell on the side it's mounted on (measured for Up; rotated for the others).
        private bool HitsSpike(int x, int y, float cx, float feetY)
        {
            float left = cx - HalfWidth, right = cx + HalfWidth, bottom = feetY, top = feetY + BodyHeight;
            return Facing[x - Origin.x, y - Origin.y] switch
            {
                HazardFacing.Down => top > y + 1 - HazardHeight,
                HazardFacing.Right => left < x + HazardHeight,
                HazardFacing.Left => right > x + 1 - HazardHeight,
                _ => bottom < y + HazardHeight,
            };
        }

        // The Exit's 1x2 trigger is centered on the bottom edge of its cell: cells Exit and Exit - 1 in y.
        private bool TouchesExit(Vector2 feet) =>
            feet.x + HalfWidth > Exit.x && feet.x - HalfWidth < Exit.x + 1 &&
            feet.y + BodyHeight > Exit.y - 1 && feet.y < Exit.y + 1;

        #endregion
    }
}
