using TMPro;
using UnityEngine;

namespace JumpSchool.View.Interface
{
    /// <summary>A text that follows the language of the game. The key is set in the prefab, or by the page when it depends on something.</summary>
    [RequireComponent(typeof(TMP_Text))]
    public class Label : MonoBehaviour
    {
        [SerializeField] private string _key;
        private TMP_Text _text;
        private object[] _values = { };

        public TMP_Text Text => _text != null ? _text : _text = GetComponent<TMP_Text>();
        public string Key => _key;

        private void OnEnable()
        {
            Words.Changed += Write;
            Write();
        }

        private void OnDisable() => Words.Changed -= Write;

        public void Show(string key, params object[] values)
        {
            _key = key;
            _values = values;
            Write();
        }

        private void Write()
        {
            if (!string.IsNullOrEmpty(_key)) Text.text = Words.Get(_key, _values);
        }
    }
}
