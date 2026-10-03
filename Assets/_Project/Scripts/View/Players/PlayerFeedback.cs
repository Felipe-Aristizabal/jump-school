using RLPlatform.Model;
using UnityEngine;

namespace RLPlatform.View
{
    /// <summary>
    /// Juice for one player: dust and sound on jumps, landings and steps; a pop, sound and screen shake on death;
    /// a sparkle on respawn and on reaching the exit. Ghosts get quieter sound and no shake, so the human's own feedback stands out.
    /// </summary>
    public class PlayerFeedback : PlayerViewBase
    {
        [Header("Particles")]
        [SerializeField] private BurstSpec _jumpDust = new() { Color = new Color(0.93f, 0.89f, 0.8f), Count = 5, Speed = 2.5f, Spread = 120, Direction = Vector2.down, Gravity = 0, Life = 0.25f, Size = 2 / 18f };
        [SerializeField] private BurstSpec _landDust = new() { Color = new Color(0.93f, 0.89f, 0.8f), Count = 8, Speed = 3f, Spread = 160, Direction = Vector2.up, Gravity = -6, Life = 0.35f, Size = 2 / 18f };
        [SerializeField] private BurstSpec _death = new() { Color = new Color(0.95f, 0.35f, 0.3f), Count = 24, Speed = 7f, Spread = 360, Direction = Vector2.up, Gravity = -18, Life = 0.7f, Size = 3 / 18f };
        [SerializeField] private BurstSpec _respawn = new() { Color = new Color(1f, 1f, 1f), Count = 14, Speed = 3.5f, Spread = 360, Direction = Vector2.up, Gravity = 0, Life = 0.4f, Size = 2 / 18f };
        [SerializeField] private BurstSpec _finish = new() { Color = new Color(1f, 0.85f, 0.25f), Count = 18, Speed = 5f, Spread = 90, Direction = Vector2.up, Gravity = -8, Life = 0.8f, Size = 2 / 18f };
        [Tooltip("Landings slower than this make no dust (units/s)")] [SerializeField] private float _minDustLandSpeed = 4f;

        [Header("Sound")]
        [SerializeField] [Range(0, 1)] private float _ghostVolume = 0.25f;
        [SerializeField] private float _stepInterval = 0.28f;

        [Header("Screen shake (human only)")]
        [SerializeField] private float _deathShake = 0.25f, _deathShakeTime = 0.3f;
        [SerializeField] private float _hardLandShake = 0.06f, _hardLandSpeed = 18f;

        private float _stepTimer;
        private Vector2 Feet => (Vector2)transform.position + Vector2.down * 0.65f;
        // Without a human, every agent is "the player"; with one, only the human gets full feedback.
        private bool Primary => IsHuman || !HumanInSession;
        private float Volume => Primary ? 1f : _ghostVolume;

        protected override void OnJumped()
        {
            PixelBurst.Emit(Feet, _jumpDust);
            Sfx.Play(SoundBank.Pick(SoundBank.Shared?.Jump), 0.5f * Volume);
        }

        protected override void OnLanded(float fallSpeed)
        {
            if (fallSpeed < _minDustLandSpeed) return;
            PixelBurst.Emit(Feet, _landDust);
            Sfx.Play(SoundBank.Pick(SoundBank.Shared?.Land), 0.6f * Volume);
            if (IsHuman && fallSpeed >= _hardLandSpeed) ScreenShake.Request(_hardLandShake, 0.12f);
        }

        protected override void OnResolved(PlayerOutcome outcome)
        {
            var bank = SoundBank.Shared;
            if (outcome == PlayerOutcome.Dead)
            {
                PixelBurst.Emit(transform.position, _death);
                Sfx.Play(SoundBank.Pick(bank?.Death), 0.8f * Volume);
                if (IsHuman) ScreenShake.Request(_deathShake, _deathShakeTime);
            }
            else if (outcome == PlayerOutcome.Finished)
            {
                PixelBurst.Emit(transform.position, _finish);
                if (Primary) Sfx.Play(SoundBank.Pick(bank?.Finish), 0.7f);
            }
        }

        protected override void OnRespawned()
        {
            PixelBurst.Emit(transform.position, _respawn);
            if (Primary) Sfx.Play(SoundBank.Pick(SoundBank.Shared?.Respawn), 0.4f);
        }

        private void Update()
        {
            if (!Motor.Grounded || Mathf.Abs(Body.linearVelocity.x) < 0.5f) { _stepTimer = 0; return; }
            _stepTimer -= Time.deltaTime;
            if (_stepTimer > 0) return;
            _stepTimer = _stepInterval;
            Sfx.Play(SoundBank.Pick(SoundBank.Shared?.Footstep), 0.25f * Volume, 0.1f);
        }
    }
}
