using System.Collections.Generic;
using System.Linq;
using RLPlatform.Model;
using UnityEngine;
using UnityEngine.UIElements;

namespace RLPlatform.View
{
    /// <summary>What a HUD widget can read: the running episode, the session, and the human (null when nobody plays).</summary>
    public sealed class HudContext
    {
        public EpisodeManager Episode;
        public SessionSettings Session;
        public EpisodeManager.Player Human;
        public int EpisodesDone, AttemptsDone, FinishesDone; // totals over finished episodes (Watch stats)
    }

    /// <summary>One readout in the HUD. Each owns its label; the mode decides which widgets appear (<see cref="HudLayouts"/>).</summary>
    public interface IHudWidget
    {
        VisualElement Element { get; }
        void Refresh(HudContext c);
    }

    /// <summary>A caption over a value, styled by the `hud-stat` classes in InLevel.uss.</summary>
    public abstract class HudStat : IHudWidget
    {
        private readonly Label _value;
        public VisualElement Element { get; }

        protected HudStat(string caption, bool wide = false)
        {
            Element = new VisualElement();
            Element.AddToClassList("hud-stat");
            if (wide) Element.AddToClassList("hud-stat--wide");
            var c = new Label(caption);
            c.AddToClassList("hud-stat__caption");
            _value = new Label();
            _value.AddToClassList("hud-stat__value");
            Element.Add(c);
            Element.Add(_value);
        }

        public void Refresh(HudContext c) => _value.text = Value(c);
        protected abstract string Value(HudContext c);
    }

    public sealed class TimeWidget : HudStat
    {
        public TimeWidget() : base("TIME", wide: true) { }
        protected override string Value(HudContext c)
        {
            float t = c.Episode.Elapsed;
            int limit = c.Session.EpisodeTimeLimit;
            return limit > 0 ? $"{Clock(t)} / {Clock(limit)}" : Clock(t);
        }
        /// <summary>m:ss.t, truncated to tenths (rounding showed "0:60.0" for 59.97 s), culture-independent.</summary>
        public static string Clock(float seconds)
        {
            int tenths = Mathf.FloorToInt(Mathf.Max(0f, seconds) * 10f);
            int rest = tenths % 600;
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}:{1:00}.{2}", tenths / 600, rest / 10, rest % 10);
        }
    }

    public sealed class DeathsWidget : HudStat
    {
        public DeathsWidget() : base("DEATHS") { }
        protected override string Value(HudContext c) => c.Human != null ? c.Human.Deaths.ToString() : "-";
    }

    public sealed class AgentsHomeWidget : HudStat
    {
        public AgentsHomeWidget() : base("AGENTS HOME") { }
        protected override string Value(HudContext c)
        {
            var agents = c.Episode.Players.Where(p => p != c.Human).ToList();
            return $"{agents.Count(p => p.Outcome == PlayerOutcome.Finished)} / {agents.Count}";
        }
    }

    public sealed class LevelWidget : HudStat
    {
        public LevelWidget() : base("LEVEL", wide: true) { }
        protected override string Value(HudContext c) => c.Episode.LevelName?.Replace("gen:", "Random #").Replace("_", " ");
    }

    public sealed class EpisodeWidget : HudStat
    {
        public EpisodeWidget() : base("EPISODE") { }
        protected override string Value(HudContext c) => (c.Episode.Episode + 1).ToString();
    }

    /// <summary>Share of agent attempts that reached the flag, over all finished episodes this session.</summary>
    public sealed class SuccessRateWidget : HudStat
    {
        public SuccessRateWidget() : base("SUCCESS") { }
        protected override string Value(HudContext c) =>
            c.AttemptsDone == 0 ? "-" : $"{100f * c.FinishesDone / c.AttemptsDone:0}%";
    }

    /// <summary>Versus: how many edits the Mastermind still has this run.</summary>
    public sealed class EditsLeftWidget : HudStat
    {
        private LevelEditHost _host;
        public EditsLeftWidget() : base("EDITS LEFT") { }
        protected override string Value(HudContext c)
        {
            if (_host == null) _host = Object.FindAnyObjectByType<LevelEditHost>();
            return _host != null ? _host.Editor.Remaining.ToString() : "-";
        }
    }

    public sealed class FpsWidget : HudStat
    {
        private float _smoothed = 60;
        public FpsWidget() : base("FPS") { }
        protected override string Value(HudContext c)
        {
            if (Time.unscaledDeltaTime > 0) _smoothed = Mathf.Lerp(_smoothed, 1f / Time.unscaledDeltaTime, 0.05f);
            return $"{_smoothed:0}";
        }
    }

    /// <summary>Which widgets each mode shows, in order. A new mode or readout is one line here.</summary>
    public static class HudLayouts
    {
        public static IEnumerable<IHudWidget> For(GameMode mode, bool showFps)
        {
            var widgets = mode switch
            {
                GameMode.Race => new IHudWidget[] { new LevelWidget(), new TimeWidget(), new DeathsWidget(), new AgentsHomeWidget() },
                GameMode.Versus => new IHudWidget[] { new LevelWidget(), new TimeWidget(), new DeathsWidget(), new EditsLeftWidget() },
                _ /* Watch, Lab */ => new IHudWidget[] { new LevelWidget(), new EpisodeWidget(), new TimeWidget(), new AgentsHomeWidget(), new SuccessRateWidget() },
            };
            return showFps ? widgets.Append(new FpsWidget()) : widgets;
        }
    }
}
