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

        /// <summary>The <see cref="Time.frameCount"/> of the last real change, or -1 (see <see cref="TryToggle"/>).</summary>
        public static int ChangedFrame { get; private set; } = -1;
        public static bool ChangedThisFrame => ChangedFrame == Time.frameCount;

        /// <summary>
        /// The player's pause/resume press, from any input path (the pause control, the UI's Cancel). False and nothing happens when the results
        /// hold the pause, when the pause already changed in this frame (the other path got there first with the same Esc), or when it is already
        /// in the wanted state. <paramref name="to"/> null toggles.
        /// </summary>
        public static bool TryToggle(bool? to = null)
        {
            bool target = to ?? !Paused;
            if (!UserCanToggle || ChangedThisFrame || target == Paused) return false;
            Set(target);
            return true;
        }

        public static void Set(bool paused, bool userCanToggle = true)
        {
            UserCanToggle = userCanToggle;
            if (paused == Paused) return;
            Paused = paused;
            ChangedFrame = Time.frameCount;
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
            ChangedFrame = -1;
        }
    }
}
