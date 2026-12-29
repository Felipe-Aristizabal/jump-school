using UnityEngine;

namespace JumpSchool.View
{
    /// <summary>
    /// The character of this player, animated from the motion of its body: idle, run (2-frame cycle), jump (legs out), fall (legs in), plus facing.
    /// Kenney characters have 2 frames, so jumps and landings read through squash and stretch on <see cref="_squashPivot"/>
    /// (a child at the feet, so the sprite squashes into the ground instead of around its center).
    /// </summary>
    public class PlayerVisual : PlayerViewBase
    {
        [SerializeField] private Cast _cast;
        [Tooltip("Drawn in front of the pupils when a person plays")] [SerializeField] private int _personOrder = 1;
        [SerializeField] private float _stepsPerSecond = 8f;
        [SerializeField] private Transform _squashPivot;
        [SerializeField] private SpriteRenderer _renderer;
        [Tooltip("Scale on takeoff (x, y)")] [SerializeField] private Vector2 _jumpStretch = new(0.8f, 1.2f);
        [Tooltip("Scale on a full-speed landing (x, y); softer landings squash less")] [SerializeField] private Vector2 _landSquash = new(1.3f, 0.7f);
        [SerializeField] private float _landSpeedForFullSquash = 20f;
        [Tooltip("How fast the scale springs back to 1 (per second)")] [SerializeField] private float _recover = 12f;

        private Vector2 _scale = Vector2.one;
        private CharacterLook _look;

        protected override void OnBound()
        {
            _look = _cast.Of(Record);
            if (IsHuman) _renderer.sortingOrder += _personOrder;
        }

        protected override void OnJumped() => _scale = _jumpStretch;

        protected override void OnLanded(float fallSpeed) =>
            _scale = Vector2.Lerp(Vector2.one, _landSquash, Mathf.Clamp01(fallSpeed / _landSpeedForFullSquash));

        protected override void OnRespawned() => _scale = Vector2.one;

        private void LateUpdate()
        {
            if (_look == null) return;
            var v = Body.linearVelocity;
            bool running = Motor.Grounded && Mathf.Abs(v.x) > 0.1f;
            if (Mathf.Abs(v.x) > 0.1f) _renderer.flipX = v.x > 0; // Kenney characters face left
            _renderer.sprite =
                !Motor.Grounded ? (v.y > 0 ? _look.Step : _look.Idle) :
                running && (int)(Time.time * _stepsPerSecond) % 2 == 1 ? _look.Step : _look.Idle;

            _scale = Vector2.MoveTowards(_scale, Vector2.one, _recover * Time.deltaTime);
            _squashPivot.localScale = new Vector3(_scale.x, _scale.y, 1);
        }
    }
}
