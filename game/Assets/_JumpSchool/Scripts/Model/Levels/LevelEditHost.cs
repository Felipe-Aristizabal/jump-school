using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace JumpSchool.Model
{
    /// <summary>
    /// Runs a <see cref="LevelEditor"/> inside the level's episode: builds its grid from the tilemaps, applies due edits on the
    /// fixed clock (paused during the start countdown), repaints the changed tiles and tells the EpisodeManager the level changed.
    /// Hand-made levels are restored between episodes; generated levels are repainted anyway. Added by the spawner when a
    /// Mastermind plays; the deciding agent and the warning view both talk to <see cref="Editor"/>.
    /// </summary>
    public class LevelEditHost : MonoBehaviour
    {
        /// <summary>Player transform to feet: the edit validator and every Controller that aims edits use this one offset.</summary>
        public const float FeetOffset = 0.67f;
        public static Vector2 FeetOf(Vector2 playerPosition) => playerPosition + Vector2.down * FeetOffset;

        public LevelEditor Editor { get; private set; }

        private EpisodeManager _episode;
        private Tilemap _ground, _hazards;
        private TileBase _groundTile, _hazardTile;
        private LevelGrid _authored; // the scene's level, restored each episode when levels come from the scene
        private bool _generated;

        public static LevelEditHost AddTo(GameObject go, EpisodeManager episode, SessionSettings s, PlayerMotorStats stats,
            (TileBase Ground, TileBase Hazard)? palette = null)
        {
            var host = go.AddComponent<LevelEditHost>();
            host._episode = episode;
            host._generated = s.Levels == LevelSource.Generated;
            host._ground = GameObject.Find("Ground").GetComponent<Tilemap>();
            host._hazards = GameObject.Find("Hazards").GetComponent<Tilemap>();
            host._groundTile = palette.HasValue ? palette.Value.Ground : LevelTilemaps.FirstTile(host._ground); // generated levels pass the template palette: the level on screen may have no spikes
            host._hazardTile = palette.HasValue ? palette.Value.Hazard : LevelTilemaps.FirstTile(host._hazards);
            var grid = host.ReadGrid();
            host._authored = grid.Clone();
            host.Editor = new LevelEditor(grid, stats, EditRules.From(s), host.ActiveFeet);
            host.Editor.Applied += host.OnApplied;
            episode.Resetting += _ => host.RestoreAuthored();
            episode.Respawned += () => host.Editor.Reset(host.ReadGrid());
            return host;
        }

        private LevelGrid ReadGrid() => LevelTilemaps.Read(_ground, _hazards,
            GameObject.FindWithTag("Respawn").transform.position, GameObject.FindWithTag("Finish").transform.position);

        private IEnumerable<Vector2> ActiveFeet() =>
            _episode.Players.Where(p => p.Outcome == PlayerOutcome.Active).Select(p => FeetOf(p.Motor.transform.position));

        private void RestoreAuthored()
        {
            if (!_generated) _authored.Paint(_ground, _hazards, _groundTile, _hazardTile);
        }

        private void OnApplied(PendingEdit p)
        {
            Editor.Grid.Paint(_ground, _hazards, _groundTile, _hazardTile, p.Area);
            _episode.LevelChanged();
        }

        private void FixedUpdate()
        {
            if (!_episode.CountingDown) Editor.Tick(_episode.Elapsed);
        }
    }
}
