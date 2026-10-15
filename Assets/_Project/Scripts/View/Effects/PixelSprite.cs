using UnityEngine;

namespace RLPlatform.View
{
    /// <summary>A shared 1-unit white square sprite for code-drawn effects (particles, edit warnings); tint and scale it.</summary>
    public static class PixelSprite
    {
        private static Sprite _white, _hatch;

        /// <summary>
        /// A diagonal-stripe tile (8 texels = 1 unit, Point filter, repeating) for <c>SpriteRenderer.drawMode = Tiled</c>: the shape cue for
        /// dangerous edits, so they differ from build edits without relying on colour. Tint it.
        /// </summary>
        public static Sprite Hatch
        {
            get
            {
                if (_hatch != null) return _hatch;
                const int n = 8;
                var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    tex.SetPixel(x, y, (x + y) % 4 < 2 ? Color.white : new Color(1, 1, 1, 0));
                tex.Apply();
                return _hatch = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), n, 0, SpriteMeshType.FullRect);
            }
        }

        // Unity null check (not ??=): domain reload is off, and the Editor destroys runtime sprites between play sessions.
        public static Sprite White
        {
            get
            {
                if (_white != null) return _white;
                var tex = new Texture2D(1, 1) { filterMode = FilterMode.Point };
                tex.SetPixel(0, 0, Color.white);
                tex.Apply();
                return _white = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1);
            }
        }
    }
}
