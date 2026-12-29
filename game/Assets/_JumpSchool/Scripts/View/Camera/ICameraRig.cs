using JumpSchool.Model;
using UnityEngine;

namespace JumpSchool.View
{
    /// <summary>How the level camera behaves for a session.</summary>
    public interface ICameraRig
    {
        void Build(Camera main, EpisodeManager episode);
    }
}
