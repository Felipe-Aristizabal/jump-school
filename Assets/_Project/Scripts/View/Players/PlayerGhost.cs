using UnityEngine;

namespace RLPlatform.View
{
    /// <summary>
    /// When a human races, every other player is a ghost: translucent, a different character, drawn behind the human.
    /// Without a human (Watch, Lab) agents keep the solid look.
    /// </summary>
    public class PlayerGhost : PlayerViewBase
    {
        [SerializeField] private SpriteRenderer _renderer;
        [SerializeField] [Range(0, 1)] private float _alpha = 0.45f;
        [SerializeField] private Color _tint = new(0.75f, 0.85f, 1f);
        [Tooltip("Sprites to swap in for ghosts (idle, step), so they don't look like the human's character")]
        [SerializeField] private Sprite _ghostIdle, _ghostStep;

        public bool IsGhost { get; private set; }

        protected override void OnBound()
        {
            IsGhost = HumanInSession && !IsHuman;
            if (!IsGhost) return;
            _renderer.color = new Color(_tint.r, _tint.g, _tint.b, _alpha);
            _renderer.sortingOrder -= 1;
            if (_ghostIdle != null && TryGetComponent<PlayerVisual>(out var visual)) visual.SetFrames(_ghostIdle, _ghostStep);
        }
    }
}
