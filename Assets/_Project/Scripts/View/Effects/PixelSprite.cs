using UnityEngine;

namespace RLPlatform.View
{
    /// <summary>A shared 1-unit white square sprite for code-drawn effects (particles, edit warnings); tint and scale it.</summary>
    public static class PixelSprite
    {
        private static Sprite _white;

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
