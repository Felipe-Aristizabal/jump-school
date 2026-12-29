using System.Diagnostics;
using JumpSchool.Controller.Networks;
using JumpSchool.Model;
using Unity.MLAgents;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace JumpSchool.Controller.Brains
{
    /// <summary>
    /// In a browser the first decision of a network takes long enough to be seen as a pause (125 ms for the first, 3 ms for each other one).
    /// Each pupil decides once here, while the page is still loading. ML-Agents keeps the prepared networks for the whole session.
    /// </summary>
    internal static class NetworkWarmup
    {
        /// <summary>Sees nothing, and nobody uses its decision.</summary>
        private sealed class Rehearsal : Agent
        {
            public override void CollectObservations(VectorSensor sensor) => sensor.AddObservation(new float[PlayerAgent.VectorObservationSize]);
        }

        private static bool _done;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _done = false; // domain reload is off

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void WarmFromMenu()
        {
            // Only in a browser, where the pause was easy to see.
            if (_done || Application.platform != RuntimePlatform.WebGLPlayer) return;
            _ = SessionSettings.Current; // sets CommandLinePath
            if (SessionSettings.CommandLinePath != null || SceneManager.GetActiveScene().buildIndex != 0) return;
            _done = true;
            foreach (string pupil in Pupils.All) Warm(pupil);
        }

        private static void Warm(string id)
        {
            var model = NetworkLibrary.Shared.Find(id);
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
                var agent = go.AddComponent<Rehearsal>();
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
