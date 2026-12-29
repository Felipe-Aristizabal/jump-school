using UnityEngine;
using UnityEngine.Tilemaps;

namespace JumpSchool.Model
{
    /// <summary>Reads a <see cref="LevelGrid"/> from the tilemaps of a scene and paints it into them.</summary>
    public static class LevelTilemaps
    {
        /// <summary>The level's own tiles are the palette: the first ground / spike tile painted in the scene.</summary>
        public static TileBase FirstTile(Tilemap map)
        {
            foreach (var c in map.cellBounds.allPositionsWithin)
                if (map.GetTile(c) is { } t) return t;
            throw new MissingReferenceException($"{map.name} has no tiles to reuse as the palette for generated levels and edits");
        }

        public static LevelGrid Read(Tilemap ground, Tilemap hazards, Vector3 spawn, Vector3 exit)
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

        /// <summary>Writes the grid into the scene's tilemaps and rebuilds their colliders now, so the next physics step sees the new level.</summary>
        public static void Paint(this LevelGrid grid, Tilemap ground, Tilemap hazards, TileBase groundTile, TileBase hazardTile) =>
            Paint(grid, ground, hazards, groundTile, hazardTile, new RectInt(0, 0, grid.Width, grid.Height));

        /// <summary>Repaints only <paramref name="area"/> (grid indices, grown by one tile so the ground's rule tiles re-pick their edges).</summary>
        public static void Paint(this LevelGrid grid, Tilemap ground, Tilemap hazards, TileBase groundTile, TileBase hazardTile, RectInt area)
        {
            int x0 = Mathf.Max(0, area.xMin - 1), y0 = Mathf.Max(0, area.yMin - 1);
            int x1 = Mathf.Min(grid.Width, area.xMax + 1), y1 = Mathf.Min(grid.Height, area.yMax + 1);
            PaintBlock(grid, ground, hazards, groundTile, hazardTile, x0, y0, x1 - x0, y1 - y0);
        }

        private static void PaintBlock(LevelGrid grid, Tilemap ground, Tilemap hazards, TileBase groundTile, TileBase hazardTile, int bx, int by, int bw, int bh)
        {
            var bounds = new BoundsInt(grid.Origin.x + bx, grid.Origin.y + by, 0, bw, bh, 1);
            var groundTiles = new TileBase[bw * bh];
            var hazardTiles = new TileBase[bw * bh];
            for (int y = 0; y < bh; y++)
            for (int x = 0; x < bw; x++)
            {
                groundTiles[x + y * bw] = grid.Solid[bx + x, by + y] ? groundTile : null;
                hazardTiles[x + y * bw] = grid.Hazard[bx + x, by + y] ? hazardTile : null;
            }
            ground.SetTilesBlock(bounds, groundTiles);
            hazards.SetTilesBlock(bounds, hazardTiles);
            for (int y = by; y < by + bh; y++)
            for (int x = bx; x < bx + bw; x++)
            {
                if (!grid.Hazard[x, y]) continue;
                var cell = new Vector3Int(grid.Origin.x + x, grid.Origin.y + y, 0);
                hazards.SetTileFlags(cell, TileFlags.None); // tiles lock their transform by default
                hazards.SetTransformMatrix(cell, Matrix4x4.Rotate(Quaternion.Euler(0, 0, Angle(grid.Facing[x, y]))));
            }
            foreach (var map in new[] { ground, hazards })
            {
                if (map.TryGetComponent(out TilemapCollider2D tc)) tc.ProcessTilemapChanges();
                if (map.TryGetComponent(out CompositeCollider2D cc)) cc.GenerateGeometry();
            }
        }

        // The spike art points up; the tilemap rotates it per cell (z degrees, counter-clockwise).
        public static float Angle(HazardFacing f) => f switch { HazardFacing.Down => 180, HazardFacing.Left => 90, HazardFacing.Right => 270, _ => 0 };

        public static HazardFacing FacingFromAngle(float degrees)
        {
            int a = ((Mathf.RoundToInt(degrees / 90f) % 4) + 4) % 4;
            return a switch { 1 => HazardFacing.Left, 2 => HazardFacing.Down, 3 => HazardFacing.Right, _ => HazardFacing.Up };
        }
    }
}
