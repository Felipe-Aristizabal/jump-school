using System.Text;
using UnityEngine;

namespace JumpSchool.Model
{
    /// <summary>Which way a spike tile points. Up = on the floor (the art's default), Down = hanging from a ceiling, Left/Right = on a wall.</summary>
    public enum HazardFacing : byte { Up, Down, Left, Right }

    /// <summary>
    /// A level as tiles: what the generator produces, the Mastermind edits and <see cref="LevelRoutes"/> checks.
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

        public bool IsSolid(int x, int y) => !InBounds(x, y) ? y >= Origin.y : Solid[x - Origin.x, y - Origin.y]; // walls/ceiling outside, open below (falls are deaths)
        public bool IsHazard(int x, int y) => InBounds(x, y) && Hazard[x - Origin.x, y - Origin.y];
        private bool InBounds(int x, int y) => x >= Origin.x && y >= Origin.y && x < Origin.x + Width && y < Origin.y + Height;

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
    }
}
