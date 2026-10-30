using System.Collections.Generic;
using System.Diagnostics;
using RLPlatform.Controller.Policies;
using RLPlatform.Model;
using Unity.MLAgents;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace RLPlatform.Controller.Brains
{
    /// <summary>
    /// Pays the first-use cost of each player policy (ONNX load, CPU worker, first inference) while the web loader is still up,
    /// instead of as a hitch when a level first starts (measured 2026-10-30: ~125 ms for the first policy, which includes the
    /// Academy's own setup, and 3 ms for each later one). ML-Agents caches one ModelRunner per (model, device) in the
    /// Academy for the whole session, so a throwaway agent deciding once here is all later levels need.
    /// </summary>
    internal static class PolicyWarmup
    {
        private static bool _done;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _done = false; // domain reload is off

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void WarmFromMenu()
        {
            // ponytail: web only, where the freeze was seen; desktop builds are training/bench runs (-session) and skip the menu anyway
            if (_done || Application.platform != RuntimePlatform.WebGLPlayer) return;
            var s = SessionSettings.Current; // reading it first is what sets CommandLinePath
            if (SessionSettings.CommandLinePath != null || SceneManager.GetActiveScene().buildIndex != 0) return;
            _done = true;
            // ponytail: player-shaped policies only; the Mastermind's ActionSpec depends on the level grid, so Versus still pays its own load once
            var ids = new HashSet<string>(GameModes.LevelPolicies.Values) { s.Policy, SessionSettings.DefaultPolicy, SessionSettings.DefaultAntagonistPolicy };
            foreach (var id in ids) Warm(id);
        }

        private static void Warm(string id)
        {
            var model = ResourcesPolicyCatalog.Shared.Find(id);
            if (model == null) return;
            var clock = Stopwatch.StartNew();
            var go = new GameObject($"Warmup_{id}");
            try
            {
                var bp = go.AddComponent<BehaviorParameters>(); // same shapes as PlayerAgent.AddTo, so the cached runner is the one players get
                bp.BehaviorName = PlayerAgent.Behavior;
                bp.Model = model;
                bp.BehaviorType = BehaviorType.InferenceOnly;
                bp.BrainParameters.VectorObservationSize = PlayerAgent.VectorObservationSize;
                bp.BrainParameters.ActionSpec = PlayerAgent.Actions;
                PlayerAgent.ConfigureRays(go.AddComponent<RayPerceptionSensorComponent2D>());
                var agent = go.AddComponent<Agent>(); // no observations: zero-padded, the decision is thrown away
                agent.RequestDecision();
                Academy.Instance.EnvironmentStep();
                Debug.Log($"[warmup] {id} {clock.ElapsedMilliseconds} ms");
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[warmup] {id} failed after {clock.ElapsedMilliseconds} ms: {e.Message}");
            }
            finally
            {
                Object.Destroy(go);
            }
        }
    }
}
