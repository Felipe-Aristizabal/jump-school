using UnityEngine;

namespace RLPlatform.View
{
    // ponytail: 2-frame walk + facing from velocity. Swap for an Animator when real animations arrive.
    [RequireComponent(typeof(SpriteRenderer))]
    public class PlayerVisual : MonoBehaviour
    {
        [SerializeField] private Sprite _idle, _step;
        [SerializeField] private float _stepsPerSecond = 8f;
        private SpriteRenderer _sr;
        private Rigidbody2D _rb;

        private void Awake()
        {
            _sr = GetComponent<SpriteRenderer>();
            _rb = GetComponent<Rigidbody2D>();
        }

        private void LateUpdate()
        {
            float vx = _rb.linearVelocity.x;
            bool moving = Mathf.Abs(vx) > 0.1f;
            if (moving) _sr.flipX = vx > 0; // Kenney characters face left
            _sr.sprite = moving && (int)(Time.time * _stepsPerSecond) % 2 == 1 ? _step : _idle;
        }
    }
}
