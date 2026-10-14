using System.Linq;
using RLPlatform.Model;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

namespace RLPlatform.View
{
    /// <summary>How the level camera behaves for a session.</summary>
    public interface ICameraRig
    {
        void Build(Camera main, EpisodeManager episode);
    }

    /// <summary>Watch and Lab: the scene's own camera framing the whole level, with offset shake.</summary>
    public sealed class StaticRig : ICameraRig
    {
        public void Build(Camera main, EpisodeManager episode)
        {
            if (!main.TryGetComponent<CameraShaker>(out _)) main.gameObject.AddComponent<CameraShaker>();
        }
    }

    /// <summary>
    /// A human plays: a Cinemachine camera follows them closely, kept inside the level, with impulse shake.
    /// The scene camera becomes the Cinemachine output (a Brain is added to it).
    /// </summary>
    public sealed class FollowRig : ICameraRig
    {
        private const float OrthoSize = 7f;
        private readonly Transform _target;

        public FollowRig(Transform target) => _target = target;

        public void Build(Camera main, EpisodeManager episode)
        {
            if (!main.TryGetComponent<CinemachineBrain>(out _)) main.gameObject.AddComponent<CinemachineBrain>();

            var go = new GameObject("FollowCamera");
            var cam = go.AddComponent<CinemachineCamera>();
            cam.Follow = _target;
            var lens = cam.Lens;
            lens.OrthographicSize = OrthoSize;
            cam.Lens = lens;
            go.transform.position = new Vector3(_target.position.x, _target.position.y, main.transform.position.z);

            var composer = go.AddComponent<CinemachinePositionComposer>();
            composer.Damping = new Vector3(0.6f, 0.9f, 0);
            composer.CameraDistance = Mathf.Abs(main.transform.position.z);
            var comp = composer.Composition;
            comp.ScreenPosition = new Vector2(-0.1f, 0.1f); // a little more room ahead (right) and below
            comp.DeadZone.Enabled = true;
            comp.DeadZone.Size = new Vector2(0.15f, 0.2f);
            composer.Composition = comp;

            go.AddComponent<ClampToLevel>().Bounds = LevelBounds();

            // A respawn teleports the human back to the start: cut there instead of panning across the level.
            Vector3 deathPosition = default;
            episode.PlayerDied += p => { if (p.Motor.transform == _target) deathPosition = _target.position; };
            episode.PlayerRespawned += p => { if (p.Motor.transform == _target) cam.OnTargetObjectWarped(_target, _target.position - deathPosition); };
            go.AddComponent<CinemachineImpulseListener>();
            go.AddComponent<ImpulseShaker>();
        }

        // The authored frame (Ground tilemap extent incl. walls). Generated levels repaint inside the same frame.
        private static Rect LevelBounds()
        {
            var ground = GameObject.Find("Ground")?.GetComponent<Tilemap>();
            if (ground == null) return new Rect(-1000, -1000, 2000, 2000);
            var b = ground.cellBounds;
            Vector3 min = ground.CellToWorld(b.min), max = ground.CellToWorld(b.max);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }
    }

    /// <summary>Shakes a Cinemachine camera for <see cref="ScreenShake"/> requests via an impulse.</summary>
    [RequireComponent(typeof(CinemachineImpulseListener))]
    public class ImpulseShaker : MonoBehaviour
    {
        private CinemachineImpulseSource _source;

        private void Awake()
        {
            _source = gameObject.AddComponent<CinemachineImpulseSource>();
            _source.DefaultVelocity = new Vector3(0.6f, 1f, 0);
        }

        private void OnEnable() => ScreenShake.Requested += Shake;
        private void OnDisable() => ScreenShake.Requested -= Shake;

        private void Shake(float amplitude, float duration)
        {
            _source.ImpulseDefinition.ImpulseDuration = duration;
            _source.GenerateImpulseWithForce(amplitude * 4f); // force 1 ≈ 0.25 units at the default velocity
        }
    }

    /// <summary>Marks a scene camera that already has its rig, so directing the same scene twice builds nothing twice.</summary>
    public sealed class CameraRigApplied : MonoBehaviour { }

    /// <summary>Picks the camera rig when a level loads: follow the human if there is one, else the static full view.</summary>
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
