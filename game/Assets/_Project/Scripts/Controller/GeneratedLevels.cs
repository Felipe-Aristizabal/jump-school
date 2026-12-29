using RLPlatform.Model;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace RLPlatform.Controller
{
    /// <summary>
    /// SessionSettings.Levels == Generated: paints a new solvable level into the scene's Ground/Hazards tilemaps before
    /// every episode and moves the Respawn and Finish objects onto it. The scene keeps its frame, background and camera.
    /// Seeds: LevelCount 0 draws a fresh seed in [LevelSeedBase, LevelSeedBase + 1e6) per episode (training);
    /// LevelCount N cycles LevelSeedBase .. LevelSeedBase + N - 1 (fixed evaluation sets).
    /// </summary>
    public class GeneratedLevels
    {
        public const int SeedRange = 1_000_000;
        public const int MaxAttempts = 5;
        public string Name { get; private set; } // the level on screen: the scene's own until the first one is painted

        private readonly SessionSettings _s;
        private readonly PlayerMotorStats _stats;
        private readonly System.Random _rng;
        private readonly Tilemap _ground, _hazards;
        private readonly TileBase _groundTile, _hazardTile;

        /// <summary>The template level's tiles, captured before the first generated level is painted (that level may have no spikes at all).</summary>
        public (TileBase Ground, TileBase Hazard) Palette => (_groundTile, _hazardTile);
        private readonly Transform _spawn, _exit;
        private readonly RectInt _frame;

        public GeneratedLevels(SessionSettings s, int sessionSeed, PlayerMotorStats stats)
        {
            _s = s;
            _stats = stats;
            Name = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            _rng = new System.Random(sessionSeed); // own stream: level order doesn't shift when other code draws randoms
            _ground = GameObject.Find("Ground").GetComponent<Tilemap>();
            _hazards = GameObject.Find("Hazards").GetComponent<Tilemap>();
            // ponytail: the template level's own tiles are the palette, so no asset wiring; every level is painted from the template.
            _groundTile = LevelGrid.FirstTile(_ground);
            _hazardTile = LevelGrid.FirstTile(_hazards);
            _spawn = GameObject.FindWithTag("Respawn").transform;
            _exit = GameObject.FindWithTag("Finish").transform;
            var authored = LevelGrid.FromTilemaps(_ground, _hazards, _spawn.position, _exit.position);
            _frame = new RectInt(authored.Origin, new Vector2Int(authored.Width, authored.Height));
        }

        /// <summary>
        /// Paints the level for an episode. This runs inside the episode reset, so a throwing generator must not stop the reset:
        /// it retries with the next seed up to <see cref="MaxAttempts"/> times, then keeps the level already on screen.
        /// </summary>
        public void Build(int episode)
        {
            for (int attempt = 0; attempt < MaxAttempts; attempt++)
            {
                try
                {
                    BuildOnce(episode + attempt);
                    return;
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning($"[levels] generating a level for episode {episode} failed (attempt {attempt + 1}/{MaxAttempts}): {e}");
                }
            }
            Debug.LogError($"[levels] no level could be generated for episode {episode}; keeping '{Name}'");
        }

        private void BuildOnce(int episode)
        {
            int seed = _s.LevelCount > 0 ? _s.LevelSeedBase + episode % _s.LevelCount : _s.LevelSeedBase + _rng.Next(SeedRange);
            var level = LevelGenerator.Generate(seed, _s.Difficulty, _frame, _stats);
            // Same seed, same flip: the mirror decision comes from the level seed, so evaluation sets stay fixed.
            bool mirrored = _s.MirrorChance > 0 && new System.Random(seed ^ 0x5bd1e995).NextDouble() < _s.MirrorChance;
            if (mirrored) level = level.Mirrored();
            level.Paint(_ground, _hazards, _groundTile, _hazardTile);
            _spawn.position = new Vector3(level.Spawn.x + 0.5f, level.Spawn.y + 0.7f); // body center just above the floor
            _exit.position = new Vector3(level.Exit.x + 0.5f, level.Exit.y);             // its 1x2 trigger stands on the floor
            Name = "gen:" + seed + (mirrored ? "m" : "");
        }
    }
}
