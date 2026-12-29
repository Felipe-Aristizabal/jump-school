using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace JumpSchool.View.Interface
{
    /// <summary>One page of the interface. It is a prefab that is switched on and off by a <see cref="PageBook"/>.</summary>
    public abstract class Page : MonoBehaviour
    {
        [SerializeField] private Selectable _first;
        [Tooltip("Goes back to the page before; not every page has it")] [SerializeField] private Sign _back;
        private Selectable _last;

        protected PageBook Book { get; private set; }

        /// <summary>Called once, before the page is shown for the first time.</summary>
        public void Bind(PageBook book)
        {
            Book = book;
            if (_back != null) _back.Pressed += Cancel;
            OnBind();
        }

        public void Open()
        {
            gameObject.SetActive(true);
            OnOpen();
            Select(_last != null && _last.IsActive() ? _last : _first);
        }

        public void Close()
        {
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            _last = selected != null && selected.transform.IsChildOf(transform) ? selected.GetComponent<Selectable>() : null;
            gameObject.SetActive(false);
        }

        /// <summary>Escape on the keyboard, B on the gamepad, or the sign "Back".</summary>
        public virtual void Cancel() => Book.Back();

        protected virtual void OnBind() { }
        protected virtual void OnOpen() { }

        protected static void Select(Selectable selectable)
        {
            if (EventSystem.current != null && selectable != null) EventSystem.current.SetSelectedGameObject(selectable.gameObject);
        }
    }
}
