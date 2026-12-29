using JumpSchool.Model;
using UnityEngine;

namespace JumpSchool.View
{
    /// <summary>Nobody plays: the scene's own camera shows the whole level, and shakes a little when something happens.</summary>
    public sealed class StaticRig : ICameraRig
    {
        public void Build(Camera main, EpisodeManager episode)
        {
            if (!main.TryGetComponent<LevelFrame>(out _)) main.gameObject.AddComponent<LevelFrame>();
            if (!main.TryGetComponent<CameraShaker>(out _)) main.gameObject.AddComponent<CameraShaker>();
        }
    }
}
