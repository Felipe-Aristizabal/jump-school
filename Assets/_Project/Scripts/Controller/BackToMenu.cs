using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace RLPlatform.Controller
{
    // ponytail: Esc/Cancel in a level returns to the main menu. Grows into a pause menu when one is needed.
    public class BackToMenu : MonoBehaviour
    {
        private InputAction _cancel;

        private void Awake() => _cancel = InputSystem.actions.FindAction("UI/Cancel", true);

        private void Update()
        {
            if (!_cancel.IsPressed()) return;
            Time.timeScale = 1f;
            SceneManager.LoadScene("MainMenu");
        }
    }
}
