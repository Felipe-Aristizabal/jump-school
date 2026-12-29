using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace JumpSchool.View.Interface
{
    /// <summary>A value from 0 to 10 as a row of ten blocks: golden up to the value, wooden after it. Left, right or a click changes it.</summary>
    public class BlockRow : Selectable, IPointerClickHandler, ICancelHandler
    {
        [Header("Blocks")]
        [SerializeField] private Image[] _blocks;
        [SerializeField] private Sprite _full, _empty;
        [SerializeField] private Label _label;
        [SerializeField] private Color _restColor = Color.white, _selectedColor = Color.white;

        public event Action<int> Changed;

        public int Value { get; private set; }

        public void Show(int value)
        {
            Value = Mathf.Clamp(value, 0, _blocks.Length);
            for (int i = 0; i < _blocks.Length; i++) _blocks[i].sprite = i < Value ? _full : _empty;
        }

        public override void OnMove(AxisEventData eventData)
        {
            if (eventData.moveDir == MoveDirection.Left) Change(Value - 1);
            else if (eventData.moveDir == MoveDirection.Right) Change(Value + 1);
            else base.OnMove(eventData);
        }

        public override void OnPointerEnter(PointerEventData eventData)
        {
            base.OnPointerEnter(eventData);
            EventSystem.current.SetSelectedGameObject(gameObject);
        }

        /// <summary>A click on a block fills the row up to it. A click on the last full block empties that block.</summary>
        public void OnPointerClick(PointerEventData eventData)
        {
            for (int i = 0; i < _blocks.Length; i++)
                if (RectTransformUtility.RectangleContainsScreenPoint(_blocks[i].rectTransform, eventData.position, eventData.pressEventCamera))
                    Change(i + 1 == Value ? i : i + 1);
        }

        public override void OnSelect(BaseEventData eventData)
        {
            base.OnSelect(eventData);
            _label.Text.color = _selectedColor;
        }

        public override void OnDeselect(BaseEventData eventData)
        {
            base.OnDeselect(eventData);
            _label.Text.color = _restColor;
        }

        public void OnCancel(BaseEventData eventData) => GetComponentInParent<Page>()?.Cancel();

        private void Change(int value)
        {
            int before = Value;
            Show(value);
            if (Value == before) return;
            Changed?.Invoke(Value);
            Sfx.Play(SoundBank.Pick(SoundBank.Shared?.UiMove), 0.8f, 0);
        }
    }
}
