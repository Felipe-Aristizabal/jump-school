using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;

namespace JumpSchool.Controller
{
    /// <summary>
    /// One EventSystem with the Input System UI module for the whole game, so every menu, HUD and pause screen
    /// takes keyboard, mouse and gamepad (UI action map: navigate, submit, cancel) without per-scene setup.
    /// </summary>
    internal static class UiInputBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            if (Application.isBatchMode && !Application.isEditor) return; // headless: no UI
            if (Object.FindAnyObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            go.GetComponent<InputSystemUIInputModule>().deselectOnBackgroundClick = false; // a click beside the signs must not switch the keyboard off
            Object.DontDestroyOnLoad(go);
        }
    }
}
