using PrimeTween;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JumpSchool.View.Interface
{
    /// <summary>
    /// A tower of blocks with a character on top, a value above it and a name on the ground below. It stands behind the ground and comes out
    /// of it as far as its height says. The result page uses it for places, the report card for the share of levels won.
    /// </summary>
    public class Tower : MonoBehaviour
    {
        public const float Block = 72; // one block in canvas units
        private const float GrowTime = 0.5f;

        [Tooltip("Its middle is the top of the tower: the character stands on it, and the blocks hang below it")] [SerializeField] private RectTransform _body;
        [SerializeField] private Racer _racer;
        [SerializeField] private Image _blocks;
        [SerializeField] private Sprite _wood, _gold;
        [SerializeField] private TMP_Text _value, _place;
        [SerializeField] private Label _name;
        [Tooltip("Only for a tower that can be selected")] [SerializeField] private Sign _sign;

        public Sign Sign => _sign;

        private void OnDisable() => Tween.StopAll(_body);

        public void Show(CharacterLook look, string value, int place, bool golden)
        {
            _racer.Show(look);
            _name.Show("name." + look.Id);
            _value.text = value;
            _place.text = place > 0 ? place.ToString() : "";
            _blocks.sprite = golden ? _gold : _wood;
        }

        /// <param name="blocks">Height above the ground; it does not have to be a whole number.</param>
        public void Grow(float blocks, float delay)
        {
            Tween.StopAll(_body);
            _body.anchoredPosition = Vector2.zero;
            if (blocks > 0) Tween.UIAnchoredPositionY(_body, blocks * Block, GrowTime, Ease.OutBack, startDelay: delay, useUnscaledTime: true);
        }
    }
}
