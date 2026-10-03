using System.Collections.Generic;
using UnityEngine;

namespace RLPlatform.Model
{
    /// <summary>How far a player still is from the exit: the progress term of the reward is the drop in this distance.</summary>
    public enum ProgressMetric { Straight, Path }

    public interface IProgressMetric
    {
        /// <summary>Distance to the exit for a body centered at <paramref name="body"/>, or null when it can't tell (keep the last value).</summary>
        float? DistanceToExit(Vector2 body);
    }

    /// <summary>Phase 4-5 shaping: straight line to the exit. Pays for walking under a ledge you must climb around.</summary>
    public sealed class StraightProgress : IProgressMetric
    {
        private readonly Vector2 _exit;
        public StraightProgress(Vector2 exit) => _exit = exit;
        public float? DistanceToExit(Vector2 body) => Vector2.Distance(body, _exit);
    }

    /// <summary>
    /// M4 shaping: the checker's cost-to-exit along real moves (<see cref="LevelGrid.DistancesToExit"/>), read at the nearest
    /// standing cells around the feet plus the straight hop to them, so it stays smooth mid-jump. Positions far from any
    /// cell that reaches the exit (dead ends, deep in a pit) give null: no progress either way.
    /// </summary>
    public sealed class PathProgress : IProgressMetric
    {
        private const int Radius = 3;
        private readonly Dictionary<Vector2Int, float> _toExit;
        private readonly float _feetOffset; // body center to feet (negative)

        public PathProgress(Dictionary<Vector2Int, float> toExit, float feetOffset)
        {
            _toExit = toExit;
            _feetOffset = feetOffset;
        }

        public float? DistanceToExit(Vector2 body)
        {
            var feet = body + new Vector2(0, _feetOffset);
            int cx = Mathf.FloorToInt(feet.x), cy = Mathf.RoundToInt(feet.y);
            float best = float.MaxValue;
            for (int dx = -Radius; dx <= Radius; dx++)
            for (int dy = -Radius; dy <= Radius; dy++)
            {
                var c = new Vector2Int(cx + dx, cy + dy);
                if (!_toExit.TryGetValue(c, out var d)) continue;
                float total = d + Vector2.Distance(feet, new Vector2(c.x + 0.5f, c.y));
                if (total < best) best = total;
            }
            return best < float.MaxValue ? best : null;
        }
    }
}
