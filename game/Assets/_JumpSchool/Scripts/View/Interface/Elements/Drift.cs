using UnityEngine;

namespace JumpSchool.View.Interface
{
    /// <summary>A cloud that moves slowly to the side and comes back on the other side of the page.</summary>
    public class Drift : MonoBehaviour
    {
        [Tooltip("Canvas units per second")] [SerializeField] private float _speed = 8;
        private RectTransform _rect, _page;
        private float _x;

        private void Awake()
        {
            _rect = (RectTransform)transform;
            _page = (RectTransform)_rect.parent;
            _x = _rect.anchoredPosition.x;
        }

        private void Update()
        {
            float width = _rect.rect.width;
            _x = Mathf.Repeat(_x + _speed * Time.unscaledDeltaTime + width, _page.rect.width + width) - width;
            _rect.anchoredPosition = new Vector2(Mathf.Round(_x / 4) * 4, _rect.anchoredPosition.y); // whole pixels of the drawing
        }
    }
}
