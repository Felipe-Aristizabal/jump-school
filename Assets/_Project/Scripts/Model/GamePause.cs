using System;
using UnityEngine;

namespace RLPlatform.Model
{
    /// <summary>
    /// Pause state for a level: input toggles it (Controller), menus show it (View). Freezes the simulation via Time.timeScale
    /// and restores the session's speed on resume. The results screen holds it too, without letting a pause press undo it.
    /// </summary>
    public static class GamePause
    {
        private static float _resumeScale = 1f;

        public static bool Paused { get; private set; }
        /// <summary>False while something other than the pause menu holds the game (the results screen).</summary>
        public static bool UserCanToggle { get; private set; } = true;
        public static event Action<bool> Changed;

        public static void Set(bool paused, bool userCanToggle = true)
        {
            UserCanToggle = userCanToggle;
            if (paused == Paused) return;
            Paused = paused;
            if (paused)
            {
                _resumeScale = Time.timeScale > 0 ? Time.timeScale : 1f;
                Time.timeScale = 0;
            }
            else Time.timeScale = _resumeScale;
            Changed?.Invoke(paused);
        }

        /// <summary>Leaving a level: drop any pause without firing events into the next scene.</summary>
        public static void Clear()
        {
            if (Paused) Time.timeScale = _resumeScale;
            Paused = false;
            UserCanToggle = true;
        }
    }
}
