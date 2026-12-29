using System.Collections.Generic;
using JumpSchool.Model;
using UnityEngine;

namespace JumpSchool.Controller.Brains
{
    /// <summary>
    /// The rule-based runner that the study compares the networks with. It heads for the exit and jumps at walls, gaps and
    /// hazards just ahead. It does not plan, so a level that needs a way back defeats it.
    /// </summary>
    [RequireComponent(typeof(PlayerMotor))]
    [DefaultExecutionOrder(-10)] // decide before PlayerMotor.FixedUpdate consumes the input: same step, deterministic order
    public class PlayerBot : MonoBehaviour
    {
        // Hazards are jumped at the last moment: a full jump covers ~5 tiles, so an early takeoff lands on the far spikes.
        private const float LookAhead = 0.6f, HazardLookAhead = 0.15f, GapDepth = 3f;
        private PlayerMotor _motor;
        private Collider2D _col;
        private Transform _exit;
        private int _groundMask;
        private readonly List<Collider2D> _hits = new();
        private readonly ContactFilter2D _anyCollider = ContactFilter2D.noFilter;

        private void Awake()
        {
            _motor = GetComponent<PlayerMotor>();
            _col = GetComponent<Collider2D>();
            _exit = GameObject.FindWithTag("Finish").transform;
            _groundMask = LayerMask.GetMask("Ground");
        }

        private void FixedUpdate()
        {
            var b = _col.bounds;
            float dir = Mathf.Sign(_exit.position.x - b.center.x);
            var ahead = new Vector2(b.center.x + dir * (b.extents.x + LookAhead), b.min.y + 0.2f);

            bool wall = Physics2D.Raycast(b.center, new Vector2(dir, 0), b.extents.x + LookAhead, _groundMask);
            bool gap = !Physics2D.Raycast(ahead, Vector2.down, GapDepth, _groundMask);
            bool hazard = HazardAt(new Vector2(b.center.x + dir * (b.extents.x + HazardLookAhead), ahead.y));

            bool jump = _motor.Grounded && (wall || gap || hazard);
            _motor.SetInput(new FrameInput { Move = dir, JumpDown = jump, JumpHeld = jump || !_motor.Grounded });
        }

        private bool HazardAt(Vector2 point)
        {
            Physics2D.OverlapBox(point, new Vector2(0.3f, 0.6f), 0, _anyCollider, _hits);
            foreach (var h in _hits) if (h.CompareTag("Hazard")) return true;
            return false;
        }
    }
}
