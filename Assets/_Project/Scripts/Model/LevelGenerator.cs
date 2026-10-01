using UnityEngine;

namespace RLPlatform.Model
{
    /// <summary>
    /// Seeded procedural levels inside a fixed frame (the scene's tile bounds, so the camera and background still fit):
    /// border walls, a floor heightmap read left to right with pits, steps, spike runs and floating platforms,
    /// spawn on the left, exit on the right. Only levels that <see cref="LevelGrid.Solvable"/> accepts come out.
    /// Same seed + difficulty + frame = same level.
    /// </summary>
    public static class LevelGenerator
    {
        public const int MaxAttempts = 50;
        private const int BaseTop = 2; // two floor rows, feet at local y = 2 (Level_00's layout)

        public static LevelGrid Generate(int seed, float difficulty, RectInt frame, PlayerMotorStats stats)
        {
            var rng = new System.Random(seed);
            float d = Mathf.Clamp01(difficulty);
            // ponytail: after MaxAttempts at the asked difficulty, fall back to easy layouts (always solvable in tests).
            for (int i = 0; i < 2 * MaxAttempts; i++)
            {
                var g = Attempt(rng, i < MaxAttempts ? d : 0, frame);
                if (g.Solvable(stats)) return g;
            }
            throw new System.InvalidOperationException($"no solvable level for seed {seed} in {2 * MaxAttempts} attempts");
        }

        private static LevelGrid Attempt(System.Random rng, float d, RectInt frame)
        {
            int w = frame.width, h = frame.height;
            var g = new LevelGrid(w, h, frame.min);
            for (int x = 0; x < w; x++) g.Solid[x, h - 1] = true;
            for (int y = 0; y < h; y++) g.Solid[0, y] = g.Solid[w - 1, y] = true;

            int maxTop = Mathf.Min(h - 8, BaseTop + 4); // keep headroom for jumps and platforms
            int top = BaseTop, x0 = 1, end = w - 5;     // the last interior columns are the exit run
            void Floor(int col) { for (int y = 0; y < top; y++) g.Solid[col, y] = true; }

            for (; x0 <= 4; x0++) Floor(x0);
            g.Spawn = frame.min + new Vector2Int(2, top);

            while (x0 < end)
            {
                double r = rng.NextDouble();
                if (r < 0.15 + 0.25 * d) // pit: columns left empty down to the kill zone
                {
                    x0 += rng.Next(2, 3 + Mathf.RoundToInt(3 * d));
                }
                else if (r < 0.30 + 0.35 * d) // spike run on the floor
                {
                    int len = rng.Next(1, 2 + Mathf.RoundToInt(3 * d));
                    for (int i = 0; i < len && x0 < end; i++, x0++) { Floor(x0); g.Hazard[x0, top] = true; }
                }
                else if (r < 0.60 + 0.20 * d) // step up or down
                {
                    int dy = rng.Next(1, 2 + Mathf.RoundToInt(d)) * (rng.Next(2) == 0 ? -1 : 1);
                    top = Mathf.Clamp(top + dy, BaseTop, maxTop);
                }
                else if (r < 0.75) // floating platform over the next stretch (an alternate route, or an overhang to dodge)
                {
                    int len = rng.Next(3, 6), py = top + rng.Next(3, 5);
                    for (int i = 0; i < len && x0 + i < end && py < h - 3; i++) g.Solid[x0 + i, py] = true;
                }
                // Every feature ends on solid ground to land on and take off from; shorter when harder.
                int run = rng.Next(2, 5 - Mathf.RoundToInt(2 * d));
                for (int i = 0; i < run && x0 < end; i++, x0++) Floor(x0);
            }

            for (; x0 < w - 1; x0++) Floor(x0);
            g.Exit = frame.min + new Vector2Int(w - 3, top + 1);
            return g;
        }
    }
}
