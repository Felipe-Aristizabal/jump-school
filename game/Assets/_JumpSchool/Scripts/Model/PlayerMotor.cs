// Based on Ultimate 2D Controller by Tarodev (MIT), see THIRD_PARTY_NOTICES.md.
// Changes: input is pushed in via SetInput (no device polling), clock runs on fixed time,
// ground casts use a positive GroundMask, animator/interface/vertical input removed.
using System;
using UnityEngine;

namespace JumpSchool.Model
{
    /// <summary>Per-step intent from whoever drives the body (human input now, IAgentBrain later).</summary>
    public struct FrameInput
    {
        public float Move; // -1..1, snapped to -1/0/1
        public bool JumpDown;
        public bool JumpHeld;
    }

    [RequireComponent(typeof(Rigidbody2D), typeof(CapsuleCollider2D))]
    public class PlayerMotor : MonoBehaviour
    {
        [SerializeField] private PlayerMotorStats _stats;
        private Rigidbody2D _rb;
        private CapsuleCollider2D _col;
        private FrameInput _frameInput;
        private Vector2 _frameVelocity;
        private bool _cachedQueryStartInColliders;
        private float _time;

        private static PhysicsMaterial2D _frictionless;
        // Unity null check, not ??=: with domain reload off, the Editor keeps this static across play sessions after destroying
        // the material, and ??= sees the destroyed object as alive (players then ran with default friction from the 2nd session on).
        private static PhysicsMaterial2D Frictionless =>
            _frictionless != null ? _frictionless : _frictionless = new PhysicsMaterial2D("Frictionless") { friction = 0, bounciness = 0 };

        private void Awake()
        {
            _rb = GetComponent<Rigidbody2D>();
            _col = GetComponent<CapsuleCollider2D>();
            _cachedQueryStartInColliders = Physics2D.queriesStartInColliders;
            // The motor sets velocity itself; contact friction would fight it (slow starts, sticking to walls mid-air).
            _rb.sharedMaterial = Frictionless;
        }

        public bool Grounded => _grounded;

        // Presentation hooks (View: animation, dust, sound). Raised from the fixed step; listeners must never write motor state.
        public event Action Jumped;
        public event Action<float> Landed; // fall speed at touchdown, units/s
        public PlayerMotorStats Stats => _stats;

        /// <summary>Teleports the body and clears motion and jump state, for in-place episode resets (and tests that need a running start).</summary>
        public void ResetState(Vector2 position, Vector2 velocity = default)
        {
            transform.position = position;
            _rb.position = position;
            _rb.linearVelocity = _frameVelocity = velocity;
            _frameInput = default;
            _grounded = _jumpToConsume = _bufferedJumpUsable = _endedJumpEarly = _coyoteUsable = false;
            _frameLeftGrounded = float.MinValue;
            _timeJumpWasPressed = float.MinValue; // the motor clock stops while inactive: a stale press would still count as "just pressed" and fire on landing
        }

        /// <summary>While true every driver's input is ignored (the start countdown): nobody, human or agent, gets a head start.</summary>
        public bool InputLocked
        {
            get => _inputLocked;
            set
            {
                _inputLocked = value;
                if (!value) return;
                _frameInput = default;
                _jumpToConsume = false; // no jump buffered during the lock fires on "GO"
            }
        }
        private bool _inputLocked;

        public void SetInput(FrameInput input)
        {
            if (_inputLocked) return;
            input.Move = Mathf.Abs(input.Move) < _stats.HorizontalDeadZoneThreshold ? 0 : Mathf.Sign(input.Move);
            _frameInput = input;

            if (input.JumpDown)
            {
                _jumpToConsume = true;
                _timeJumpWasPressed = _time;
            }
        }

        private void FixedUpdate() => Step();

        /// <summary>One fixed step of motor logic. Unity calls it via FixedUpdate; tests that drive Physics2D.Simulate themselves call it directly (with the component disabled).</summary>
        public void Step()
        {
            _time += Time.fixedDeltaTime;
            CheckCollisions();

            HandleJump();
            HandleDirection();
            HandleGravity();

            _rb.linearVelocity = _frameVelocity;
        }

        #region Collisions

        private float _frameLeftGrounded = float.MinValue;
        private bool _grounded;

        private void CheckCollisions()
        {
            Physics2D.queriesStartInColliders = false;

            bool groundHit = Physics2D.CapsuleCast(_col.bounds.center, _col.size, _col.direction, 0, Vector2.down, _stats.GrounderDistance, _stats.GroundMask);
            bool ceilingHit = Physics2D.CapsuleCast(_col.bounds.center, _col.size, _col.direction, 0, Vector2.up, _stats.GrounderDistance, _stats.GroundMask);

            if (ceilingHit) _frameVelocity.y = Mathf.Min(0, _frameVelocity.y);

            if (!_grounded && groundHit)
            {
                _grounded = true;
                Landed?.Invoke(Mathf.Max(0, -_frameVelocity.y));
                _coyoteUsable = true;
                _bufferedJumpUsable = true;
                _endedJumpEarly = false;
            }
            else if (_grounded && !groundHit)
            {
                _grounded = false;
                _frameLeftGrounded = _time;
            }

            Physics2D.queriesStartInColliders = _cachedQueryStartInColliders;
        }

        #endregion

        #region Jumping

        private bool _jumpToConsume;
        private bool _bufferedJumpUsable;
        private bool _endedJumpEarly;
        private bool _coyoteUsable;
        private float _timeJumpWasPressed = float.MinValue; // "never": a first landing must not count as a fresh press

        private bool HasBufferedJump => _bufferedJumpUsable && _time < _timeJumpWasPressed + _stats.JumpBuffer;
        private bool CanUseCoyote => _coyoteUsable && !_grounded && _time < _frameLeftGrounded + _stats.CoyoteTime;

        private void HandleJump()
        {
            if (!_endedJumpEarly && !_grounded && !_frameInput.JumpHeld && _rb.linearVelocity.y > 0) _endedJumpEarly = true;

            if (!_jumpToConsume && !HasBufferedJump) return;

            if (_grounded || CanUseCoyote) ExecuteJump();

            _jumpToConsume = false;
        }

        private void ExecuteJump()
        {
            _endedJumpEarly = false;
            _timeJumpWasPressed = float.MinValue;
            _bufferedJumpUsable = false;
            _coyoteUsable = false;
            _frameVelocity.y = _stats.JumpPower;
            Jumped?.Invoke();
        }

        #endregion

        private void HandleDirection()
        {
            if (_frameInput.Move == 0)
            {
                var deceleration = _grounded ? _stats.GroundDeceleration : _stats.AirDeceleration;
                _frameVelocity.x = Mathf.MoveTowards(_frameVelocity.x, 0, deceleration * Time.fixedDeltaTime);
            }
            else
            {
                _frameVelocity.x = Mathf.MoveTowards(_frameVelocity.x, _frameInput.Move * _stats.MaxSpeed, _stats.Acceleration * Time.fixedDeltaTime);
            }
        }

        private void HandleGravity()
        {
            if (_grounded && _frameVelocity.y <= 0f)
            {
                _frameVelocity.y = _stats.GroundingForce;
            }
            else
            {
                var inAirGravity = _stats.FallAcceleration;
                if (_endedJumpEarly && _frameVelocity.y > 0) inAirGravity *= _stats.JumpEndEarlyGravityModifier;
                _frameVelocity.y = Mathf.MoveTowards(_frameVelocity.y, -_stats.MaxFallSpeed, inAirGravity * Time.fixedDeltaTime);
            }
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (_stats == null) Debug.LogWarning("Assign a PlayerMotorStats asset to the PlayerMotor's Stats slot", this);
        }
#endif
    }
}
