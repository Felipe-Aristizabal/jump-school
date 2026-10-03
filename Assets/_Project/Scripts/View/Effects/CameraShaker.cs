using UnityEngine;

namespace RLPlatform.View
{
    /// <summary>
    /// Shakes the camera it sits on for <see cref="ScreenShake"/> requests: a decaying random offset around its rest position.
    /// Used by the static camera rig (Watch, Lab); CameraDirector adds it.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class CameraShaker : MonoBehaviour
    {
        private Vector3 _offset;
        private float _amplitude, _duration, _left;
        private readonly System.Random _rng = new(); // own stream, like PixelBurst

        private void OnEnable() => ScreenShake.Requested += Shake;
        private void OnDisable() => ScreenShake.Requested -= Shake;

        private void Shake(float amplitude, float duration)
        {
            if (amplitude < _amplitude * (_left / Mathf.Max(_duration, 1e-4f))) return; // a bigger shake is still running
            _amplitude = amplitude;
            _duration = _left = duration;
        }

        private void LateUpdate()
        {
            // Idle: never touch the transform. Rewriting it every frame (even unchanged) dropped CheckerFidelityTest from 94% to 84%
            // agreement (its hand-stepped physics replays are sensitive to transform-change sync), so only write while shaking.
            if (_left <= 0 && _offset == Vector3.zero) return;
            transform.localPosition -= _offset; // undo last frame's offset, so a follow script keeps owning the rest position
            _offset = Vector3.zero;
            if (_left <= 0) return;
            _left -= Time.unscaledDeltaTime;
            float a = _amplitude * Mathf.Clamp01(_left / _duration);
            _offset = new Vector3(((float)_rng.NextDouble() * 2 - 1) * a, ((float)_rng.NextDouble() * 2 - 1) * a, 0);
            transform.localPosition += _offset;
        }
    }
}
