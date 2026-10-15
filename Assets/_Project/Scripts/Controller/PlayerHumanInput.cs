using RLPlatform.Model;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RLPlatform.Controller
{
    // Keyboard/gamepad driver (project-wide actions), attached by HumanBrain.
    [RequireComponent(typeof(PlayerMotor))]
    public class PlayerHumanInput : MonoBehaviour
    {
        private PlayerMotor _motor;
        private InputAction _move, _jump;
        private bool _jumpWasHeld;

        private void Awake()
        {
            _motor = GetComponent<PlayerMotor>();
            _move = InputSystem.actions.FindAction("Player/Move", true);
            _jump = InputSystem.actions.FindAction("Player/Jump", true);
        }

        // A key already down when this body (re)starts, e.g. the Space that clicked Retry, is not a fresh press.
        private void OnEnable() => _jumpWasHeld = _jump.IsPressed();

        private void Update()
        {
            // Own edge detection instead of WasPressedThisFrame: works whatever update the
            // event was processed in (simulated/injected input lands outside the player loop).
            bool held = _jump.IsPressed();
            if (GamePause.Paused) // keep the edge state current: a Space held through the resume (or the one that clicked Resume/Retry) is not a fresh press
            {
                _jumpWasHeld = held;
                return;
            }
            _motor.SetInput(new FrameInput { Move = _move.ReadValue<Vector2>().x, JumpDown = held && !_jumpWasHeld, JumpHeld = held });
            _jumpWasHeld = held;
        }
    }
}
