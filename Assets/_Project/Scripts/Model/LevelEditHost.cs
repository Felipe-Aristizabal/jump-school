using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace RLPlatform.Model
{
    /// <summary>
    /// Runs a <see cref="LevelEditor"/> inside the level's episode: builds its grid from the tilemaps, applies due edits on the
    /// fixed clock (paused during the start countdown), repaints the changed tiles and tells the EpisodeManager the level changed.
    /// Hand-made levels are restored between episodes; generated levels are repainted anyway. Added by the spawner when a
    /// Mastermind plays; the deciding agent and the warning view both talk to <see cref="Editor"/>.
    /// </summary>
    public class LevelEditHost : MonoBehaviour
    {
        public LevelEditor Editor { get; private set; }

        private EpisodeManager _episode;
        private Tilemap _ground, _hazards;
        private TileBase _groundTile, _hazardTile;
        private LevelGrid _authored; // the scene's level, restored each episode when levels come from the scene
        private bool _generated;

        public static LevelEditHost AddTo(GameObject go, EpisodeManager episode, SessionSettings s, PlayerMotorStats stats)
        {
            var host = go.AddComponent<LevelEditHost>();
            host._episode = episode;
            host._generated = s.Levels == LevelSource.Generated;
            host._ground = GameObject.Find("Ground").GetComponent<Tilemap>();
            host._hazards = GameObject.Find("Hazards").GetComponent<Tilemap>();
            host._groundTile = LevelGrid.FirstTile(host._ground);
            host._hazardTile = LevelGrid.FirstTile(host._hazards);
            var grid = host.ReadGrid();
            host._authored = grid.Clone();
            host.Editor = new LevelEditor(grid, stats, EditRules.From(s), host.ActiveFeet);
            host.Editor.Applied += host.OnApplied;
            episode.Resetting += _ => host.RestoreAuthored();
            episode.Respawned += () => host.Editor.Reset(host.ReadGrid());
            return host;
        }

        private LevelGrid ReadGrid() => LevelGrid.FromTilemaps(_ground, _hazards,
            GameObject.FindWithTag("Respawn").transform.position, GameObject.FindWithTag("Finish").transform.position);

        private IEnumerable<Vector2> ActiveFeet() =>
            _episode.Players.Where(p => p.Outcome == PlayerOutcome.Active).Select(p => (Vector2)p.Motor.transform.position + Vector2.down * 0.67f);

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
