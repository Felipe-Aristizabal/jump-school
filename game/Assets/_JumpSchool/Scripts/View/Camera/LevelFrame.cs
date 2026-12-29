using UnityEngine;
using UnityEngine.Tilemaps;

namespace JumpSchool.View
{
    /// <summary>Fits the whole level into the picture, with room for the texts above and below it, for every shape of window.</summary>
    [RequireComponent(typeof(Camera))]
    public class LevelFrame : MonoBehaviour
    {
        private const float TextAbove = 0.12f, TextBelow = 0.13f; // parts of the picture's height
        private Camera _camera;
        private float _aspect;

        private void Awake() => _camera = GetComponent<Camera>();

        private void LateUpdate()
        {
            if (Mathf.Approximately(_aspect, _camera.aspect)) return;
            _aspect = _camera.aspect;
            var level = Bounds();
            float height = Mathf.Max(level.height / (1 - TextAbove - TextBelow), level.width / _aspect);
            _camera.orthographicSize = height / 2;
            transform.position = new Vector3(level.center.x, level.center.y + (TextAbove - TextBelow) * height / 2, transform.position.z);
        }

        /// <summary>The level with its walls. A new level is painted into the same frame.</summary>
        public static Rect Bounds()
        {
            var ground = GameObject.Find("Ground")?.GetComponent<Tilemap>();
            if (ground == null) return new Rect(-1000, -1000, 2000, 2000);
            var b = ground.cellBounds;
            Vector3 min = ground.CellToWorld(b.min), max = ground.CellToWorld(b.max);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }
    }
}
