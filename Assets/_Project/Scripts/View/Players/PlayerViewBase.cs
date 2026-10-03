using System.Linq;
using RLPlatform.Model;
using UnityEngine;

namespace RLPlatform.View
{
    /// <summary>
    /// Base for the Player prefab's presentation components (animation, ghost look, effects, sound).
    /// Resolves the player's episode record once and offers its Model events; subclasses only read state, never write it.
    /// Headless player builds (training, benchmarks) strip all of it, so a run renders and sounds like nothing and simulates identically.
    /// </summary>
    [RequireComponent(typeof(PlayerMotor))]
    public abstract class PlayerViewBase : MonoBehaviour
    {
        protected PlayerMotor Motor { get; private set; }
        protected Rigidbody2D Body { get; private set; }
        protected EpisodeManager Episode { get; private set; }
        protected EpisodeManager.Player Record { get; private set; }

        protected bool IsHuman => Record?.Brain == BrainType.Human;
        /// <summary>A human is racing in this session: everyone else is drawn and heard as a ghost.</summary>
        protected bool HumanInSession => Episode != null && Episode.Players.Any(p => p.Brain == BrainType.Human);

        private bool _stripped;

        private void Awake()
        {
            _stripped = Application.isBatchMode && !Application.isEditor;
            if (_stripped) { Destroy(this); return; }
            Motor = GetComponent<PlayerMotor>();
            Body = GetComponent<Rigidbody2D>();
        }

        // Start, not Awake: the spawner registers the player with the EpisodeManager right after instantiating it.
        private void Start()
        {
            if (_stripped) return;
            Episode = FindAnyObjectByType<EpisodeManager>();
            Record = Episode != null ? Episode.Players.FirstOrDefault(p => p.Motor == Motor) : null;
            Motor.Jumped += OnJumped;
            Motor.Landed += OnLanded;
            if (Episode != null)
            {
                Episode.PlayerResolved += Resolved;
                Episode.Respawned += OnRespawned;
            }
            OnBound();
        }

        // OnDestroy, not OnDisable: resolved players are deactivated until the reset and must still hear Respawned.
        protected virtual void OnDestroy()
        {
            if (Motor == null) return;
            Motor.Jumped -= OnJumped;
            Motor.Landed -= OnLanded;
            if (Episode == null) return;
            Episode.PlayerResolved -= Resolved;
            Episode.Respawned -= OnRespawned;
        }

        private void Resolved(EpisodeManager.Player p)
        {
            if (p == Record) OnResolved(p.Outcome);
        }

        protected virtual void OnBound() { }
        protected virtual void OnJumped() { }
        protected virtual void OnLanded(float fallSpeed) { }
        /// <summary>This player reached the exit, died or timed out; it goes inactive right after.</summary>
        protected virtual void OnResolved(PlayerOutcome outcome) { }
        protected virtual void OnRespawned() { }
    }
}
