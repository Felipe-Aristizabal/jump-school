using System.Collections.Generic;
using UnityEngine;

namespace JumpSchool.Model
{
    /// <summary>How a move ends.</summary>
    public struct MoveResult
    {
        public bool Exit, Dead;      // touched the exit / a hazard or fell out of the level
        public Vector2Int? Landed;   // standing cell where the move came to rest (null: still airborne or no standable support)
        public int Steps;            // fixed steps simulated
    }

    /// <summary>
    /// Plays single moves on a <see cref="LevelGrid"/> with the rules of <see cref="PlayerMotor"/>, but without the physics engine.
    /// Errs toward "impossible": box body instead of capsule, no coyote time, at most a one-tile run-up.
    /// LevelCheckTests replays every move in real physics: never does the body die where the simulated one survives.
    /// </summary>
    public static class LevelMoves
    {
        // jump hold in steps (0 = walk off), and steps of steering before letting go in the air
        public static readonly (int hold, int steer)[] Moves =
        {
            (0, 999),
            (3, 999), (6, 999), (10, 999), (999, 999),
            (6, 10), (10, 15), (999, 12), (999, 20), (999, 30),
        };

        private static readonly int[] Directions = { -1, 1 };
        private static readonly bool[] RunUps = { false, true };

        private const float Dt = 0.02f, HalfWidth = 0.45f, BodyHeight = 1.25f, Eps = 0.001f;
        private const float HazardHeight = 0.61f; // measured: the Hazard (spike) tile's collider fills the bottom 0.61 of its cell
        private const int MaxSteps = 200;

        /// <summary>The end of every move that a player standing in <paramref name="cell"/> can make.</summary>
        public static IEnumerable<MoveResult> MovesFrom(this LevelGrid grid, PlayerMotorStats stats, Vector2Int cell)
        {
            foreach (int direction in Directions)
            foreach (bool runUp in RunUps)
            {
                if (runUp && !grid.Standable(cell.x - direction, cell.y)) continue; // a running start needs a tile of run-up behind
                foreach (var (hold, steer) in Moves) yield return grid.Simulate(stats, cell, direction, runUp, hold, steer);
            }
        }

        public static bool Standable(this LevelGrid grid, int x, int y) => !grid.IsSolid(x, y) && !grid.IsSolid(x, y + 1) && grid.IsSolid(x, y - 1) && !grid.IsHazard(x, y) && !grid.IsHazard(x, y + 1);

        /// <summary>One move: from standing in <paramref name="from"/>, step k uses Move = k &lt; steer ? dir : 0, JumpDown = k == 0 and hold > 0, JumpHeld = k &lt; hold.</summary>
        public static MoveResult Simulate(this LevelGrid grid, PlayerMotorStats s, Vector2Int from, int dir, bool run, int hold, int steer)
        {
            var pos = new Vector2(from.x + 0.5f, from.y); // feet, centered in the cell
            var vel = new Vector2(run ? dir * s.MaxSpeed : 0, 0);
            bool grounded = true, airborne = false, endedEarly = false;

            for (int step = 0; step < MaxSteps; step++)
            {
                // PlayerMotor order: collisions, jump, direction, gravity, then the body moves.
                bool wasGrounded = grounded;
                grounded = grid.Overlaps(pos.x, pos.y - s.GrounderDistance, solid: true);
                if (grid.Overlaps(pos.x, pos.y + s.GrounderDistance, solid: true)) vel.y = Mathf.Min(0, vel.y); // ceiling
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
                if (!grid.Overlaps(nx, pos.y, solid: true)) pos.x = nx;
                float ny = pos.y + vel.y * Dt;
                if (!grid.Overlaps(pos.x, ny, solid: true)) pos.y = ny;
                else if (vel.y < 0) pos.y = Mathf.Floor(ny) + 1; // land on the tile top
                else pos.y = Mathf.Ceil(ny + BodyHeight) - 1 - BodyHeight - Eps; // bump the ceiling

                if (grid.Overlaps(pos.x, pos.y, solid: false) || pos.y < grid.Origin.y - 2) return new MoveResult { Dead = true, Steps = step + 1 }; // hazard or fell out
                if (grid.TouchesExit(pos)) return new MoveResult { Exit = true, Steps = step + 1 };

                bool onGround = grid.Overlaps(pos.x, pos.y - s.GrounderDistance, solid: true);
                if (!onGround) airborne = true;
                var cell = new Vector2Int(Mathf.FloorToInt(pos.x), Mathf.RoundToInt(pos.y));
                if (onGround && (airborne || cell != from) && vel.y <= 0)
                    return new MoveResult { Landed = grid.StandingCell(pos), Steps = step + 1 };
            }
            return new MoveResult { Steps = MaxSteps };
        }

        /// <summary>The standing cell for feet at <paramref name="feet"/>: the cell under the body center, or, when the center hangs over a gap, the supporting tile under one side. Null if neither is standable.</summary>
        public static Vector2Int? StandingCell(this LevelGrid grid, Vector2 feet)
        {
            var center = new Vector2Int(Mathf.FloorToInt(feet.x), Mathf.RoundToInt(feet.y));
            return grid.Standable(center.x, center.y) ? center : grid.NearestStandable(feet);
        }

        /// <summary>
        /// Where a player at <paramref name="feet"/> will be standing: <see cref="StandingCell"/>, otherwise the first standable cell straight
        /// below the feet (a mid-air player lands there), looking at the body's centre column first, then the columns its width covers
        /// (a body straddling a ledge edge lands on the ledge). Null when nothing is below (falling into a pit: that player is doomed anyway).
        /// </summary>
        public static Vector2Int? LandingCell(this LevelGrid grid, Vector2 feet)
        {
            if (grid.StandingCell(feet) is { } standing) return standing;
            int center = Mathf.FloorToInt(feet.x), left = Mathf.FloorToInt(feet.x - HalfWidth), right = Mathf.FloorToInt(feet.x + HalfWidth);
            for (int y = Mathf.RoundToInt(feet.y) - 1; y >= grid.Origin.y; y--)
            {
                if (grid.Standable(center, y)) return new Vector2Int(center, y);
                if (left != center && grid.Standable(left, y)) return new Vector2Int(left, y);
                if (right != center && grid.Standable(right, y)) return new Vector2Int(right, y);
            }
            return null;
        }

        private static Vector2Int? NearestStandable(this LevelGrid grid, Vector2 feet)
        {
            int y = Mathf.RoundToInt(feet.y);
            foreach (float side in new[] { -HalfWidth, HalfWidth })
            {
                int x = Mathf.FloorToInt(feet.x + side);
                if (grid.Standable(x, y)) return new Vector2Int(x, y);
            }
            return null;
        }

        private static bool Overlaps(this LevelGrid grid, float cx, float feetY, bool solid)
        {
            int x0 = Mathf.FloorToInt(cx - HalfWidth + Eps), x1 = Mathf.FloorToInt(cx + HalfWidth - Eps);
            int y0 = Mathf.FloorToInt(feetY + Eps), y1 = Mathf.FloorToInt(feetY + BodyHeight - Eps);
            for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
                if (solid ? grid.IsSolid(x, y) : grid.IsHazard(x, y) && grid.HitsSpike(x, y, cx, feetY)) return true;
            return false;
        }

        // The spike's collider fills HazardHeight of its cell on the side it's mounted on (measured for Up; rotated for the others).
        private static bool HitsSpike(this LevelGrid grid, int x, int y, float cx, float feetY)
        {
            float left = cx - HalfWidth, right = cx + HalfWidth, bottom = feetY, top = feetY + BodyHeight;
            return grid.Facing[x - grid.Origin.x, y - grid.Origin.y] switch
            {
                HazardFacing.Down => top > y + 1 - HazardHeight,
                HazardFacing.Right => left < x + HazardHeight,
                HazardFacing.Left => right > x + 1 - HazardHeight,
                _ => bottom < y + HazardHeight,
            };
        }

        // The Exit's 1x2 trigger is centered on the bottom edge of its cell: cells Exit and Exit - 1 in y.
        private static bool TouchesExit(this LevelGrid grid, Vector2 feet) =>
            feet.x + HalfWidth > grid.Exit.x && feet.x - HalfWidth < grid.Exit.x + 1 &&
            feet.y + BodyHeight > grid.Exit.y - 1 && feet.y < grid.Exit.y + 1;
    }
}
