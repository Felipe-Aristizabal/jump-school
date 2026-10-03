using System;

namespace RLPlatform.View
{
    /// <summary>
    /// Shake requests from gameplay feedback, decoupled from how the camera shakes (an offset now, a Cinemachine impulse later).
    /// Whoever moves the camera subscribes; with no camera listener a request is simply dropped.
    /// </summary>
    public static class ScreenShake
    {
        /// <summary>(amplitude in units, duration in seconds)</summary>
        public static event Action<float, float> Requested;

        public static void Request(float amplitude, float duration) => Requested?.Invoke(amplitude, duration);
    }
}
