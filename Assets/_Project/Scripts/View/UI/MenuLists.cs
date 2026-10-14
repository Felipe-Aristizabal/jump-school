using System;
using RLPlatform.Model;
using UnityEngine.UIElements;

namespace RLPlatform.View
{
    /// <summary>Mode select: one card per <see cref="GameModes.All"/> entry. Locked modes show but can't be picked.</summary>
    public static class ModeSelectList
    {
        public static void Build(VisualElement list, Action<IGameModeDefinition> picked)
        {
            list.Clear();
            foreach (var mode in GameModes.All)
            {
                var card = new Button { name = "mode" + mode.Mode };
                card.AddToClassList("mode-card");
                card.Add(Text(mode.Title, "mode-card__title"));
                card.Add(Text(mode.Description, "mode-card__text"));
                if (mode.Locked)
                {
                    card.AddToClassList("mode-card--locked");
                    card.Add(Text("AI NOT INSTALLED", "mode-card__badge"));
                }
                else
                {
                    if (mode.Badge != null) card.Add(Text(mode.Badge, "mode-card__badge"));
                    card.clicked += () => picked(mode);
                }
                list.Add(card);
            }
        }

        private static Label Text(string text, string cls)
        {
            var l = new Label(text);
            l.AddToClassList(cls);
            return l;
        }
    }

    /// <summary>Level select: a button per `Level_*` scene in Build Settings.</summary>
    public static class LevelSelectList
    {
        public static void Build(VisualElement list, Action<string> picked)
        {
            list.Clear();
            foreach (var level in SceneFlow.Levels())
            {
                var b = new Button(() => picked(level)) { text = level.Replace("Level_", "Level ") };
                b.AddToClassList("menu-button");
                list.Add(b);
            }
        }
    }
}
