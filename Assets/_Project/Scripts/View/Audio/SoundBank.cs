using UnityEngine;

namespace RLPlatform.View
{
    /// <summary>
    /// Every clip the game plays, in one asset (Data/Resources/Audio/SoundBank). Arrays hold variations, picked at random.
    /// Swapping a sound is an Inspector change; code asks for a cue, never a file.
    /// </summary>
    [CreateAssetMenu(menuName = "RL Platform/Sound Bank", fileName = "SoundBank")]
    public class SoundBank : ScriptableObject
    {
        public const string ResourcePath = "Audio/SoundBank";

        [Header("Player")]
        public AudioClip[] Jump;
        public AudioClip[] Land;
        public AudioClip[] Footstep;
        public AudioClip[] Death;
        public AudioClip[] Respawn;
        public AudioClip[] Finish;

        [Header("UI")]
        public AudioClip[] UiMove;
        public AudioClip[] UiConfirm;
        public AudioClip[] UiBack;

        [Header("Music (loops)")]
        public AudioClip MenuMusic;
        public AudioClip[] LevelMusic;
        public AudioClip VersusMusic;

        private static SoundBank _loaded;
        private static bool _tried;

        /// <summary>The bank, or null if it's missing (then everything stays silent instead of failing).</summary>
        public static SoundBank Shared
        {
            get
            {
                if (!_tried) { _tried = true; _loaded = Resources.Load<SoundBank>(ResourcePath); }
                return _loaded;
            }
        }

        public static AudioClip Pick(AudioClip[] clips) =>
            clips == null || clips.Length == 0 ? null : clips[(int)(Shuffle.NextDouble() * clips.Length)];

        private static readonly System.Random Shuffle = new(); // own stream: never touch the seeded UnityEngine.Random
    }
}
