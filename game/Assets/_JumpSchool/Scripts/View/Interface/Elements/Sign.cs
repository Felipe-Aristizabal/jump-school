using System;
using PrimeTween;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace JumpSchool.View.Interface
{
    /// <summary>
    /// The button of the game, in three sizes: a big sign on a post, a small board, and a plain text. All behave the same: the one that is
    /// selected (by keyboard, gamepad or mouse) rises and turns white, and a press pushes it down for a moment.
    /// </summary>
    public class Sign : Selectable, ISubmitHandler, IPointerClickHandler, ICancelHandler
    {
        private const float RiseTime = 0.14f;

        [Header("Sign")]
        [SerializeField] private RectTransform _board;
        [SerializeField] private Label _label;
        [SerializeField] private bool _goesBack;
        [Tooltip("How far the sign rises when it is selected, in canvas units")] [SerializeField] private float _rise = 24;

        [Header("Look")]
        [SerializeField] private Color _restColor = Color.white, _selectedColor = Color.white;
        [SerializeField] private Material _restMaterial, _selectedMaterial;
        [Tooltip("Only for a sign that can stay chosen, such as a level of difficulty")] [SerializeField] private Image _wood;
        [SerializeField] private Sprite _woodRest, _woodChosen;

        public event Action Pressed;
        public event Action Selected;

        public Label Label => _label;

        /// <summary>A golden board: this is the current pick in a row of boards.</summary>
        public bool Chosen
        {
            set => _wood.sprite = value ? _woodChosen : _woodRest;
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            if (!Application.isPlaying) return; // a Selectable also wakes up in the editor
            Tween.StopAll(_board);
            _board.anchoredPosition = Vector2.zero;
            Paint(false);
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            if (Application.isPlaying) Tween.StopAll(_board); // the page closes or a level loads: nothing is left to move
        }

        public override void OnPointerEnter(PointerEventData eventData)
        {
            base.OnPointerEnter(eventData);
            if (IsInteractable() && EventSystem.current.currentSelectedGameObject != gameObject) EventSystem.current.SetSelectedGameObject(gameObject);
        }

        public override void OnSelect(BaseEventData eventData)
        {
            base.OnSelect(eventData);
            Paint(true);
            Move(_rise, RiseTime, Ease.OutBack);
            if (eventData is AxisEventData or PointerEventData) Sfx.Play(SoundBank.Pick(SoundBank.Shared?.UiMove), 0.5f, 0.02f);
            Selected?.Invoke();
        }

        public override void OnDeselect(BaseEventData eventData)
        {
            base.OnDeselect(eventData);
            Paint(false);
            Move(0, RiseTime, Ease.OutQuad);
        }

        public void OnSubmit(BaseEventData eventData) => Press();

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left) Press();
        }

        public void OnCancel(BaseEventData eventData) => GetComponentInParent<Page>()?.Cancel();

        private void Press()
        {
            if (!IsActive() || !IsInteractable()) return;
            Sfx.Play(SoundBank.Pick(_goesBack ? SoundBank.Shared?.UiBack : SoundBank.Shared?.UiConfirm), 0.6f, 0.02f);
            _board.anchoredPosition = new Vector2(0, _rise * 0.5f);
            Move(_rise, RiseTime, Ease.OutBack);
            Pressed?.Invoke();
        }

        private void Move(float height, float time, Ease ease)
        {
            if (!isActiveAndEnabled) return;
            Tween.StopAll(_board);
            if (Mathf.Abs(_board.anchoredPosition.y - height) < 0.01f) return; // it is there already
            Tween.UIAnchoredPositionY(_board, height, time, ease, useUnscaledTime: true);
        }

        private void Paint(bool selected)
        {
            var text = _label.Text;
            text.color = selected ? _selectedColor : _restColor;
            text.fontSharedMaterial = selected ? _selectedMaterial : _restMaterial;
        }
    }
}
