using JumpSchool.Model;
using Unity.Cinemachine;
using UnityEngine;

namespace JumpSchool.View
{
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

            go.AddComponent<ClampToLevel>().Bounds = LevelFrame.Bounds();

            // A respawn teleports the human back to the start: cut there instead of panning across the level.
            Vector3 deathPosition = default;
            episode.PlayerDied += p => { if (p.Motor.transform == _target) deathPosition = _target.position; };
            episode.PlayerRespawned += p => { if (p.Motor.transform == _target) cam.OnTargetObjectWarped(_target, _target.position - deathPosition); };
            go.AddComponent<CinemachineImpulseListener>();
            go.AddComponent<ImpulseShaker>();
        }
    }
}
