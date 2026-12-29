using RLPlatform.Model;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RLPlatform.Controller
{
    /// <summary>
    /// Pause input in a level: Esc or the gamepad's Start toggles <see cref="GamePause"/>; the pause menu (View) shows it.
    /// Headless runs never pause.
    /// </summary>
    public class PauseControl : MonoBehaviour
    {
        private InputAction _pause;

        private void Awake()
        {
            GamePause.Clear();
            _pause = new InputAction("Pause", InputActionType.Button);
            _pause.AddBinding("<Keyboard>/escape");
            _pause.AddBinding("<Gamepad>/start");
        }

        private void OnEnable() => _pause.Enable();
        private void OnDisable() => _pause.Disable();
        private void OnDestroy()
        {
            _pause.Dispose();
            GamePause.Clear();
        }

        private void Update()
        {
            if (Application.isBatchMode || !_pause.WasPressedThisFrame()) return;
            GamePause.TryToggle(); // ignored if the UI's Cancel already resumed (or paused) on this same Esc
        }
    }
}
