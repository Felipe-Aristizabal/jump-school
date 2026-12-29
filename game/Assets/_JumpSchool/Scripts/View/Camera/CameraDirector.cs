using System.Linq;
using JumpSchool.Model;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JumpSchool.View
{
    /// <summary>Picks the camera rig when a level loads: follow the human if there is one, else the whole level.</summary>
    public static class CameraDirector
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            // Domain reload is off in the Editor: this runs again on every Play, so unsubscribe first or handlers pile up.
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Direct();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Direct();

        private static void Direct()
        {
            if (Application.isBatchMode && !Application.isEditor) return;
            var main = Camera.main;
            var episode = Object.FindAnyObjectByType<EpisodeManager>();
            if (main == null || episode == null) return;
            if (main.TryGetComponent<CameraRigApplied>(out _)) return;
            main.gameObject.AddComponent<CameraRigApplied>();
            var human = episode.Players.FirstOrDefault(p => p.Brain == BrainType.Human);
            ICameraRig rig = human != null ? new FollowRig(human.Motor.transform) : new StaticRig();
            rig.Build(main, episode);
        }
    }
}
