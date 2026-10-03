using System.Collections.Generic;
using UnityEngine;

namespace RLPlatform.Model
{
    /// <summary>
    /// Seeded procedural levels inside a fixed frame (the scene's tile bounds, so the camera and background still fit):
    /// border walls and a ceiling, a floor read left to right as a sequence of <see cref="ILevelFeature"/>s, spawn on the left,
    /// exit on the right. Only levels that <see cref="LevelGrid.Solvable"/> accepts come out. Same seed + difficulty + frame
    /// (+ feature set) = same level. New obstacle types are new features; the loop never changes.
    /// </summary>
    public static class LevelGenerator
    {
        public const int MaxAttempts = 50;

        /// <summary>Flat-ish obstacles (phase 5) plus vertical structure (M4): towers, stacked platforms, ceilings and overhangs.</summary>
        public static readonly IReadOnlyList<ILevelFeature> DefaultFeatures = new ILevelFeature[]
        {
            new PitFeature(), new SpikeRunFeature(), new StepFeature(), new FloatingPlatformFeature(),
            new TowerFeature(), new StackedPlatformsFeature(), new OverhangFeature(),
            new SpikedPlatformFeature(), new TeethCorridorFeature(), new SpikePitFeature(),
            new SwitchbackFeature(),
        };

        public static LevelGrid Generate(int seed, float difficulty, RectInt frame, PlayerMotorStats stats, IReadOnlyList<ILevelFeature> features = null)
        {
            features ??= DefaultFeatures;
            var rng = new System.Random(seed);
            float d = Mathf.Clamp01(difficulty);
            // ponytail: after MaxAttempts at the asked difficulty, fall back to easy layouts (always solvable in tests).
            for (int i = 0; i < 2 * MaxAttempts; i++)
            {
                var g = Attempt(rng, i < MaxAttempts ? d : 0, frame, features);
                if (g.Solvable(stats)) return g;
            }
            throw new System.InvalidOperationException($"no solvable level for seed {seed} in {2 * MaxAttempts} attempts");
        }

        private static LevelGrid Attempt(System.Random rng, float d, RectInt frame, IReadOnlyList<ILevelFeature> features)
        {
            var b = new LevelBuilder(new LevelGrid(frame.width, frame.height, frame.min), rng);
            var g = b.Grid;
            for (int x = 0; x < g.Width; x++) g.Solid[x, g.Height - 1] = true;
            for (int y = 0; y < g.Height; y++) g.Solid[0, y] = g.Solid[g.Width - 1, y] = true;

            for (; b.X <= 4; b.X++) b.Floor(b.X);
            g.Spawn = frame.min + new Vector2Int(2, b.Top);

            var weights = new float[features.Count];
            while (b.X < b.End)
            {
                float total = 0;
                for (int i = 0; i < features.Count; i++) total += weights[i] = Mathf.Max(0, features[i].Weight(d));
                // "Nothing" keeps some plain ground on easy levels, as phase 5 did (its features covered 75%).
                double r = rng.NextDouble() * (total + LevelBuilder.PlainWeight(d));
                for (int i = 0; i < features.Count; i++)
                {
                    if ((r -= weights[i]) >= 0) continue;
                    features[i].Build(b, d);
                    break;
                }
                b.Ground(rng.Next(2, 5 - Mathf.RoundToInt(2 * d))); // every feature ends on ground to land on and take off from; shorter when harder
            }

            for (; b.X < g.Width - 1; b.X++) b.Floor(b.X);
            g.Exit = frame.min + new Vector2Int(g.Width - 3, b.Top + 1);
            return g;
        }
    }

    /// <summary>One kind of obstacle the generator can place at the cursor. Must leave <see cref="LevelBuilder.X"/> past what it built.</summary>
    public interface ILevelFeature
    {
        /// <summary>Relative chance of being picked at difficulty <paramref name="d"/> (0 easy .. 1 hard).</summary>
        float Weight(float d);
        void Build(LevelBuilder b, float d);
    }

    /// <summary>The generator's cursor: the column being built and the current floor height, over the grid being filled.</summary>
    public sealed class LevelBuilder
    {
        public const int BaseTop = 2; // two floor rows, feet at local y = 2 (Level_00's layout)
        public readonly LevelGrid Grid;
        public readonly System.Random Rng;
        public int X = 1;              // next column to build
        public int Top = BaseTop;      // floor surface height (first empty row) at the cursor
        public int End => Grid.Width - 5; // the last interior columns are the exit run
        /// <summary>Highest floor allowed: room above for a jump and the ceiling.</summary>
        public int MaxTop => Mathf.Min(Grid.Height - 8, BaseTop + 8);

        public LevelBuilder(LevelGrid grid, System.Random rng)
        {
            Grid = grid;
            Rng = rng;
        }

        public static float PlainWeight(float d) => 0.35f * (1 - d);

        public bool InInterior(int x) => x >= 1 && x < End;
        public void Floor(int col) { for (int y = 0; y < Top; y++) Grid.Solid[col, y] = true; }
        public void Solid(int x, int y) { if (InInterior(x) && y > 0 && y < Grid.Height - 1) Grid.Solid[x, y] = true; }
        /// <summary>A spike in an empty interior cell (ignored where there's ground).</summary>
        public void Spike(int x, int y, HazardFacing facing)
        {
            if (InInterior(x) && y > 0 && y < Grid.Height - 1 && !Grid.Solid[x, y]) Grid.SetHazard(x, y, facing);
        }
        public void Ground(int run) { for (int i = 0; i < run && X < End; i++, X++) Floor(X); }
        public int Range(int min, int maxExclusive) => Rng.Next(min, Mathf.Max(min + 1, maxExclusive));
    }

    /// <summary>Columns left empty down to the kill zone.</summary>
    public sealed class PitFeature : ILevelFeature
    {
        public float Weight(float d) => 0.15f + 0.25f * d;
        public void Build(LevelBuilder b, float d) => b.X += b.Range(2, 3 + Mathf.RoundToInt(3 * d));
    }

    /// <summary>Spikes on the floor.</summary>
    public sealed class SpikeRunFeature : ILevelFeature
    {
        public float Weight(float d) => 0.15f + 0.10f * d;
        public void Build(LevelBuilder b, float d)
        {
            int len = b.Range(1, 2 + Mathf.RoundToInt(3 * d));
            for (int i = 0; i < len && b.X < b.End; i++, b.X++) { b.Floor(b.X); b.Spike(b.X, b.Top, HazardFacing.Up); }
        }
    }

    /// <summary>The floor steps up or down.</summary>
    public sealed class StepFeature : ILevelFeature
    {
        public float Weight(float d) => 0.25f;
        public void Build(LevelBuilder b, float d)
        {
            int dy = b.Range(1, 2 + Mathf.RoundToInt(d)) * (b.Rng.Next(2) == 0 ? -1 : 1);
            b.Top = Mathf.Clamp(b.Top + dy, LevelBuilder.BaseTop, b.MaxTop);
        }
    }

    /// <summary>A platform floating over the next stretch: an alternate route, or something to duck under.</summary>
    public sealed class FloatingPlatformFeature : ILevelFeature
    {
        public float Weight(float d) => 0.12f;
        public void Build(LevelBuilder b, float d)
        {
            int len = b.Range(3, 6), py = b.Top + b.Range(3, 5);
            for (int i = 0; i < len && b.X + i < b.End && py < b.Grid.Height - 3; i++) b.Grid.Solid[b.X + i, py] = true;
        }
    }

    /// <summary>
    /// A tower: the floor rises 3-5 tiles at once, too high for one jump, so a ledge in front has to be used as a stair.
    /// The descent on the far side is a drop (and, when harder, a drop into a pit gap).
    /// </summary>
    public sealed class TowerFeature : ILevelFeature
    {
        public float Weight(float d) => 0.12f + 0.10f * d;
        public void Build(LevelBuilder b, float d)
        {
            int rise = b.Range(3, 6);
            if (b.Top + rise > b.MaxTop || b.X + 6 >= b.End) return;
            // Stair ledge: two tiles wide, halfway up, one column before the tower face.
            int ledge = b.Top + rise / 2 + 1;
            b.Ground(1);
            b.Solid(b.X, ledge - 1);
            b.Solid(b.X + 1, ledge - 1);
            b.Ground(2);
            b.Top += rise;
            b.Ground(b.Range(2, 4)); // the tower top
            int towerTop = b.Top;
            b.Top = Mathf.Max(LevelBuilder.BaseTop, b.Top - rise - (d > 0.5f ? b.Range(0, 2) : 0));
            // Harder: spikes on the far wall, so sliding down it is fatal; jump clear of the tower instead.
            if (d > 0.3f && b.Rng.NextDouble() < d)
                for (int y = b.Top + 1; y < towerTop - 1; y++) b.Spike(b.X, y, HazardFacing.Right);
        }
    }

    /// <summary>
    /// Platforms stacked as a staircase up to a plateau: a climb that can't be walked around (the plateau face is taller
    /// than one jump). When harder, gaps under the stairs make a missed jump fatal.
    /// </summary>
    public sealed class StackedPlatformsFeature : ILevelFeature
    {
        private const int StepUp = 3; // ≈ the motor's jump apex (22² / 2·70 ≈ 3.5 tiles)

        public float Weight(float d) => 0.10f + 0.10f * d;
        public void Build(LevelBuilder b, float d)
        {
            int levels = b.Range(2, 3 + Mathf.RoundToInt(d));
            int floor = b.Top, y = floor + 1; // platform tiles; the first is one hop up
            if (b.X + 4 * levels + 3 >= b.End || floor + StepUp * levels + 1 > b.MaxTop) return;
            for (int i = 0; i < levels; i++, y += StepUp)
            {
                int len = b.Range(2, 4);
                for (int k = 0; k < len; k++) b.Solid(b.X + k, y);
                if (d > 0.4f && b.Rng.NextDouble() < 0.5) b.X += len; // no floor under these stairs
                else b.Ground(len);
            }
            b.Top = Mathf.Min(b.MaxTop, y - StepUp + 1 + b.Range(1, StepUp)); // plateau: reachable only from the top stair
        }
    }

    /// <summary>
    /// A low ceiling or overhang above the floor (Level_00's signature shape): jumps under it are cut short,
    /// and when harder a pit waits right after it, so the landing has to be planned under the ceiling.
    /// </summary>
    public sealed class OverhangFeature : ILevelFeature
    {
        public float Weight(float d) => 0.12f + 0.10f * d;
        public void Build(LevelBuilder b, float d)
        {
            int len = b.Range(3, 6), height = b.Top + b.Range(3, 5), thick = b.Range(1, 3);
            if (b.X + len + 3 >= b.End || height + thick >= b.Grid.Height - 2) return;
            for (int i = 0; i < len; i++)
            for (int t = 0; t < thick; t++)
                b.Solid(b.X + i, height + t);
            // Harder: spikes hang from part of it, so jumping under it is fatal there.
            if (d > 0.25f && b.Rng.NextDouble() < 0.4 + 0.4 * d)
            {
                int from = b.Range(0, len - 1), n = b.Range(1, len - from + 1);
                for (int i = from; i < from + n; i++) b.Spike(b.X + i, height - 1, HazardFacing.Down);
            }
            b.Ground(len);
            if (d > 0.3f && b.Rng.NextDouble() < 0.6) b.X += b.Range(2, 3 + Mathf.RoundToInt(2 * d)); // pit after the overhang
        }
    }

    /// <summary>A floating platform armed with spikes: on top (go under it), underneath (don't jump into it), or both.</summary>
    public sealed class SpikedPlatformFeature : ILevelFeature
    {
        public float Weight(float d) => 0.10f * d;
        public void Build(LevelBuilder b, float d)
        {
            int len = b.Range(3, 6), py = b.Top + b.Range(3, 5);
            if (b.X + len + 2 >= b.End || py >= b.Grid.Height - 4) return;
            for (int i = 0; i < len; i++) b.Solid(b.X + i, py);
            int kind = b.Rng.Next(3); // 0 top, 1 bottom, 2 both
            for (int i = 1; i < len - 1; i++)
            {
                if (kind != 1) b.Spike(b.X + i, py + 1, HazardFacing.Up);
                if (kind != 0) b.Spike(b.X + i, py - 1, HazardFacing.Down);
            }
            b.Ground(len);
        }
    }

    /// <summary>
    /// A low corridor with teeth: spikes hanging from a ceiling and spikes on the floor, staggered, so hops through it
    /// have to be short and well timed.
    /// </summary>
    public sealed class TeethCorridorFeature : ILevelFeature
    {
        public float Weight(float d) => 0.08f * d;
        public void Build(LevelBuilder b, float d)
        {
            int len = b.Range(5, 8), roof = b.Top + 4;
            if (b.X + len + 2 >= b.End || roof >= b.Grid.Height - 2) return;
            for (int i = 0; i < len; i++)
            {
                b.Floor(b.X + i);
                b.Solid(b.X + i, roof);
                if (i % 3 == 1) b.Spike(b.X + i, b.Top, HazardFacing.Up);         // floor teeth
                else if (i % 3 == 2) b.Spike(b.X + i, roof - 1, HazardFacing.Down); // ceiling teeth
            }
            b.X += len;
        }
    }

    /// <summary>A pit with a visible floor of spikes instead of a drop into the void (same outcome, a different read).</summary>
    public sealed class SpikePitFeature : ILevelFeature
    {
        public float Weight(float d) => 0.04f + 0.08f * d;
        public void Build(LevelBuilder b, float d)
        {
            int len = b.Range(2, 3 + Mathf.RoundToInt(2 * d));
            for (int i = 0; i < len && b.X < b.End; i++, b.X++)
            {
                b.Grid.Solid[b.X, 0] = true;
                b.Spike(b.X, 1, HazardFacing.Up);
            }
        }
    }

    /// <summary>
    /// A wall too tall to climb from the front: the only stair goes back the way you came (up and to the left) before a last
    /// jump right onto the top. Teaches backtracking: progress sometimes means moving away from the exit first.
    /// </summary>
    public sealed class SwitchbackFeature : ILevelFeature
    {
        public float Weight(float d) => 0.06f + 0.08f * d;
        public void Build(LevelBuilder b, float d)
        {
            const int rise = 7;     // wall top above the floor: more than two jumps' worth from the near stair
            if (b.X + 9 >= b.End || b.Top + rise > b.MaxTop + 2 || b.Top + rise >= b.Grid.Height - 4) return;
            int floor = b.Top, x0 = b.X;
            b.Ground(7);                                          // the run-up, under the stairs
            b.Solid(x0 + 4, floor + 2); b.Solid(x0 + 5, floor + 2); // stair 1, near the wall: stand at +3
            b.Solid(x0 + 2, floor + 5); b.Solid(x0 + 3, floor + 5); // stair 2, back to the left: stand at +6
            b.Top = floor + rise;                                 // the wall, from x0 + 7 on
            b.Ground(b.Range(2, 4));
            b.Top = Mathf.Max(LevelBuilder.BaseTop, floor + b.Range(0, 3)); // and down the far side
        }
    }
}
