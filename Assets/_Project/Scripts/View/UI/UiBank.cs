using UnityEngine;
using UnityEngine.UIElements;

namespace RLPlatform.View
{
    /// <summary>UI assets created at runtime (the in-level HUD, pause and results), in Data/Resources/UI/UiBank so level scenes need no wiring.</summary>
    [CreateAssetMenu(menuName = "RL Platform/UI Bank", fileName = "UiBank")]
    public class UiBank : ScriptableObject
    {
        public const string ResourcePath = "UI/UiBank";

        public PanelSettings PanelSettings;
        public VisualTreeAsset LevelUi;

        private static UiBank _loaded;
        public static UiBank Shared => _loaded != null ? _loaded : _loaded = Resources.Load<UiBank>(ResourcePath);
    }
}
