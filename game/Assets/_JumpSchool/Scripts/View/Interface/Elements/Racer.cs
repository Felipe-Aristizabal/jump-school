using PrimeTween;
using UnityEngine;
using UnityEngine.UI;

namespace JumpSchool.View.Interface
{
    /// <summary>A character on a page. It stands still, or it runs to another place.</summary>
    public class Racer : MonoBehaviour
    {
        [SerializeField] private Image _image;
        [SerializeField] private float _stepsPerSecond = 8;
        [Tooltip("Canvas units per second")] [SerializeField] private float _speed = 1400;
        private CharacterLook _look;
        private Tween _run;

        private RectTransform Rect => (RectTransform)transform;

        public void Show(CharacterLook look)
        {
            _look = look;
            Draw(look.Idle);
        }

        public void RunTo(float x)
        {
            float distance = x - Rect.anchoredPosition.x;
            _run.Stop();
            if (Mathf.Abs(distance) < 1) return;
            transform.localScale = new Vector3(distance > 0 ? -1 : 1, 1, 1); // the characters are drawn looking to the left
            _run = Tween.UIAnchoredPositionX(Rect, x, Mathf.Clamp(Mathf.Abs(distance) / _speed, 0.12f, 0.6f), Ease.InOutSine, useUnscaledTime: true);
        }

        private void OnDisable() => _run.Stop();

        private void Update()
        {
            if (_look == null) return;
            bool stepping = _run.isAlive && (int)(Time.unscaledTime * _stepsPerSecond) % 2 == 1;
            Draw(stepping ? _look.Step : _look.Idle);
        }

        // The characters differ in height, and all of them have to stand on the ground.
        private void Draw(Sprite sprite)
        {
            if (_image.sprite == sprite) return;
            _image.sprite = sprite;
            _image.SetNativeSize();
        }
    }
}
