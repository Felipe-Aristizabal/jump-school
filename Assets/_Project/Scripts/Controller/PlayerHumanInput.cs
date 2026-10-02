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

        private void Update()
        {
            // Own edge detection instead of WasPressedThisFrame: works whatever update the
            // event was processed in (simulated/injected input lands outside the player loop).
            bool held = _jump.IsPressed();
            _motor.SetInput(new FrameInput { Move = _move.ReadValue<Vector2>().x, JumpDown = held && !_jumpWasHeld, JumpHeld = held });
            _jumpWasHeld = held;
        }
    }
}
