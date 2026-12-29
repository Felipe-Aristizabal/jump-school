using JumpSchool.Model;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JumpSchool.View
{
    /// <summary>
    /// Background music that survives scene loads: the menu loop on MainMenu, a level loop in levels.
    /// Crossfades when the track changes and keeps playing when it doesn't (menu → menu, level → next level).
    /// </summary>
    public class MusicPlayer : MonoBehaviour
    {
        private const float LoudestVolume = 0.75f, FadeSeconds = 0.8f;
        private AudioSource _a, _b; // _a is the active source
        private float _fade = 1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Application.isBatchMode) return; // headless runs and batch tests: silence
            var bank = SoundBank.Shared;
            if (bank == null) return;
            var go = new GameObject(nameof(MusicPlayer));
            DontDestroyOnLoad(go);
            go.AddComponent<MusicPlayer>()._bank = bank;
        }

        private SoundBank _bank;

        private void Awake()
        {
            _a = NewSource();
            _b = NewSource();
        }

        // Subscribed for the component's lifetime only: the test runner (and play-mode exit) destroys it between runs.
        private void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
        private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;
        private void Start() => Play(TrackFor(SceneManager.GetActiveScene(), _bank));
        private void OnSceneLoaded(Scene scene, LoadSceneMode _) => Play(TrackFor(scene, _bank));

        private AudioSource NewSource()
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.loop = true;
            s.playOnAwake = false;
            s.volume = 0;
            return s;
        }

        private AudioClip TrackFor(Scene scene, SoundBank bank)
        {
            if (scene.name == "MainMenu") return bank.MenuMusic;
            if (SessionSettings.Current.Mode == GameMode.Versus && bank.VersusMusic != null) return bank.VersusMusic;
            if (bank.LevelMusic == null || bank.LevelMusic.Length == 0) return null;
            // Stable per level, so replaying a level keeps its tune.
            return bank.LevelMusic[(scene.name.GetHashCode() & int.MaxValue) % bank.LevelMusic.Length];
        }

        private void Play(AudioClip clip)
        {
            if (clip == _a.clip && _a.isPlaying) return;
            (_a, _b) = (_b, _a);
            _a.clip = clip;
            if (clip != null) _a.Play();
            _fade = 0;
        }

        private void Update()
        {
            _fade = Mathf.MoveTowards(_fade, 1, Time.unscaledDeltaTime / FadeSeconds);
            float volume = LoudestVolume * AppSettings.Current.Music / AppSettings.LoudestVolume;
            _a.volume = volume * _fade;
            _b.volume = volume * (1 - _fade);
            if (_fade >= 1 && _b.isPlaying) _b.Stop();
        }
    }
}
