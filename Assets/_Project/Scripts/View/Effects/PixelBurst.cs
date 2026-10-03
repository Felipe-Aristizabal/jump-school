using System;
using System.Collections.Generic;
using UnityEngine;

namespace RLPlatform.View
{
    /// <summary>One burst of square pixel particles (dust, death pop, respawn sparkle). Tunable per effect in the Inspector.</summary>
    [Serializable]
    public struct BurstSpec
    {
        public Color Color;
        public int Count;
        public float Speed;          // units/s at launch
        [Range(0, 360)] public float Spread; // degrees around Direction
        public Vector2 Direction;
        public float Gravity;        // units/s², negative pulls down
        public float Life;           // seconds
        public float Size;           // units (1/18 = one art pixel)
    }

    /// <summary>
    /// Pooled pixel particles, drawn with plain sprites so they match the pixel art and need no particle assets.
    /// One per scene, created on first use. Visual only: no colliders, no physics.
    /// </summary>
    public class PixelBurst : MonoBehaviour
    {
        private struct Particle
        {
            public SpriteRenderer Renderer;
            public Vector2 Velocity;
            public float Gravity, Age, Life;
            public Color Color;
        }

        private const int SortingOrder = 20; // above players (10)
        private static PixelBurst _instance;
        private static Sprite _pixel;
        private readonly List<Particle> _live = new();
        private readonly Stack<SpriteRenderer> _free = new();
        // Own stream: drawing from UnityEngine.Random would shift the seeded game randomness and break run reproducibility.
        private readonly System.Random _rng = new();

        private float Range(float min, float max) => min + (float)_rng.NextDouble() * (max - min);

        public static void Emit(Vector2 position, in BurstSpec spec)
        {
            if (spec.Count <= 0) return;
            if (_instance == null) _instance = new GameObject(nameof(PixelBurst)).AddComponent<PixelBurst>();
            _instance.Spawn(position, spec);
        }

        private void Spawn(Vector2 position, in BurstSpec spec)
        {
            float baseAngle = Mathf.Atan2(spec.Direction.y, spec.Direction.x) * Mathf.Rad2Deg;
            for (int i = 0; i < spec.Count; i++)
            {
                float angle = (baseAngle + Range(-spec.Spread, spec.Spread) * 0.5f) * Mathf.Deg2Rad;
                var r = _free.Count > 0 ? _free.Pop() : CreateRenderer();
                r.gameObject.SetActive(true);
                r.transform.position = position;
                r.transform.localScale = Vector3.one * spec.Size;
                r.color = spec.Color;
                _live.Add(new Particle
                {
                    Renderer = r,
                    Velocity = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * spec.Speed * Range(0.5f, 1f),
                    Gravity = spec.Gravity,
                    Life = spec.Life * Range(0.7f, 1f),
                    Color = spec.Color,
                });
            }
        }

        private SpriteRenderer CreateRenderer()
        {
            if (_pixel == null)
            {
                var tex = new Texture2D(1, 1) { filterMode = FilterMode.Point };
                tex.SetPixel(0, 0, Color.white);
                tex.Apply();
                _pixel = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1); // 1 unit; scaled per burst
            }
            var r = new GameObject("Pixel").AddComponent<SpriteRenderer>();
            r.transform.SetParent(transform, false);
            r.sprite = _pixel;
            r.sortingOrder = SortingOrder;
            return r;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                var p = _live[i];
                p.Age += dt;
                if (p.Age >= p.Life)
                {
                    p.Renderer.gameObject.SetActive(false);
                    _free.Push(p.Renderer);
                    _live.RemoveAt(i);
                    continue;
                }
                p.Velocity.y += p.Gravity * dt;
                p.Renderer.transform.position += (Vector3)(p.Velocity * dt);
                var c = p.Color;
                c.a *= 1 - p.Age / p.Life;
                p.Renderer.color = c;
                _live[i] = p;
            }
        }
    }
}
