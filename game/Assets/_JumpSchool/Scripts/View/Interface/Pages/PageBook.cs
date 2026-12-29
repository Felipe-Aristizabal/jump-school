using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace JumpSchool.View.Interface
{
    /// <summary>Shows one page at a time and remembers the way back.</summary>
    public class PageBook : MonoBehaviour
    {
        [SerializeField] private Page[] _pages;
        [Tooltip("Shown at the start; empty for a level, where nothing covers the game at first")] [SerializeField] private Page _first;
        private readonly Stack<Page> _open = new();

        public Page Current => _open.Count > 0 ? _open.Peek() : null;

        private IEnumerator Start()
        {
            foreach (var page in _pages)
            {
                page.gameObject.SetActive(false);
                page.Bind(this);
            }
            if (_first == null) yield break;
            while (!Words.Ready) yield return null; // empty signs would look broken
            Open(_first);
        }

        public void Open(Page page)
        {
            if (Current != null) Current.Close();
            _open.Push(page);
            page.Open();
        }

        public void Back()
        {
            if (_open.Count < 2) return;
            _open.Pop().Close();
            Current.Open();
        }

        public void CloseAll()
        {
            if (Current != null) Current.Close();
            _open.Clear();
        }
    }
}
