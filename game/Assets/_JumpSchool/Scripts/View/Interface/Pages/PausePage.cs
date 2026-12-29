using JumpSchool.Model;
using UnityEngine;

namespace JumpSchool.View.Interface
{
    /// <summary>The level stands still, and three signs come out of the ground: go on, start again, back to the menu.</summary>
    public class PausePage : Page
    {
        [SerializeField] private Sign _continue, _again, _menu;

        protected override void OnBind()
        {
            _continue.Pressed += Cancel;
            _again.Pressed += SceneFlow.Again;
            _menu.Pressed += SceneFlow.ToMenu;
        }

        public override void Cancel() => GamePause.TryToggle(false);
    }
}
