using UnityEngine.UIElements;

namespace RLPlatform.View
{
    /// <summary>Menu feedback for a UI tree: a tick on focus moves, a confirm on button presses, a back sound on cancel.</summary>
    public static class UiSounds
    {
        public static void Attach(VisualElement root)
        {
            root.RegisterCallback<NavigationMoveEvent>(_ => Sfx.Play(SoundBank.Pick(SoundBank.Shared?.UiMove), 0.5f, 0.02f), TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationCancelEvent>(_ => Back(), TrickleDown.TrickleDown);
            root.Query<Button>().ForEach(b => b.clicked += () =>
                Sfx.Play(SoundBank.Pick(b.ClassListContains("back-button") ? SoundBank.Shared?.UiBack : SoundBank.Shared?.UiConfirm), 0.6f, 0.02f));
        }

        public static void Back() => Sfx.Play(SoundBank.Pick(SoundBank.Shared?.UiBack), 0.6f, 0.02f);
    }
}
