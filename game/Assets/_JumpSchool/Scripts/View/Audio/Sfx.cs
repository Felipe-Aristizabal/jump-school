using System.Collections.Generic;
using JumpSchool.Model;
using UnityEngine;

namespace JumpSchool.View
{
    /// <summary>
    /// 2D one-shot sounds through a small voice pool. A cooldown per clip keeps 8 agents landing at once
    /// from stacking into one loud click.
    /// </summary>
    public class Sfx : MonoBehaviour
    {
        private const int Voices = 12;
        private const float SameClipCooldown = 0.06f;
        private static Sfx _instance;
        private readonly List<AudioSource> _voices = new();
        private readonly Dictionary<AudioClip, float> _lastPlayed = new();
        private readonly System.Random _rng = new(); // own stream, never UnityEngine.Random
        private int _next;

        public static void Play(AudioClip clip, float volume = 1f, float pitchJitter = 0.05f)
        {
            if (clip == null || (Application.isBatchMode && !Application.isEditor)) return;
            if (_instance == null)
            {
                _instance = new GameObject(nameof(Sfx)).AddComponent<Sfx>();
                DontDestroyOnLoad(_instance.gameObject); // UI sounds survive the scene change they trigger
            }
            _instance.PlayClip(clip, volume, pitchJitter);
        }

        private void PlayClip(AudioClip clip, float volume, float pitchJitter)
        {
            float now = Time.unscaledTime;
            if (_lastPlayed.TryGetValue(clip, out var last) && now - last < SameClipCooldown) return;
            _lastPlayed[clip] = now;

            AudioSource voice;
            if (_voices.Count < Voices)
            {
                voice = gameObject.AddComponent<AudioSource>();
                voice.playOnAwake = false;
                voice.spatialBlend = 0;
                _voices.Add(voice);
            }
            else
            {
                voice = _voices[_next]; // round robin: the oldest voice is cut first
                _next = (_next + 1) % Voices;
            }
            voice.pitch = 1 + ((float)_rng.NextDouble() * 2 - 1) * pitchJitter;
            voice.PlayOneShot(clip, volume * AppSettings.Current.Effects / AppSettings.LoudestVolume);
        }
    }
}
