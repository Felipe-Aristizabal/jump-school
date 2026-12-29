using JumpSchool.Model;
using Unity.InferenceEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEngine;

namespace JumpSchool.Controller.Brains
{
    /// <summary>
    /// The Mastermind (ML-Agents behavior "Mastermind"): every SessionSettings.MastermindInterval seconds it picks a coarse cell
    /// and an edit (place/remove a block or spikes) for the <see cref="LevelEditor"/>, which enforces the budget, fairness and
    /// solvability rules. Reward, once per episode: <see cref="Regret.Of"/> (antagonists' return − protagonists').
    /// Observations: per coarse cell the share of ground and spikes and where each team is, plus time, budget and team progress.
    /// </summary>
    public class MastermindAgent : Agent
    {
        public const string Behavior = "Mastermind";
        private const float RejectedPenalty = 0.01f; // nudges it toward edits the rules accept

        // Telemetry (TensorBoard tags, read by Training/scripts/mm_readout.py: any tag with "Edit" or "Regret"). Built once, so reporting allocates no strings.
        private static readonly string[] RequestKeys = Keys(r => r switch
        {
            EditResult.Scheduled or EditResult.NoEdit => $"Mastermind/Edit/{r}",
            _ => $"Mastermind/Edit/Rejected/{r}",
        });
        private static readonly string[] CancelledKeys = Keys(r => $"Mastermind/Edit/Cancelled/{r}");
        private const string AppliedKey = "Mastermind/Edit/Applied";
        private const string RegretKey = "Mastermind/Regret/Value", BestAntagonistKey = "Mastermind/Regret/BestAntagonist", MeanProtagonistKey = "Mastermind/Regret/MeanProtagonist";

        // Per-team means once per episode: the FAIR gate source when the players run in Unity and no trainer behavior records their returns (B1b).
        private const string ProtagonistRewardKey = "Mastermind/Team/ProtagonistReward", AntagonistRewardKey = "Mastermind/Team/AntagonistReward";
        private const string ProtagonistSuccessKey = "Mastermind/Team/ProtagonistSuccess", AntagonistSuccessKey = "Mastermind/Team/AntagonistSuccess";

        private static string[] Keys(System.Func<EditResult, string> name)
        {
            var all = (EditResult[])System.Enum.GetValues(typeof(EditResult));
            var keys = new string[all.Length];
            foreach (var r in all) keys[(int)r] = name(r);
            return keys;
        }

        /// <summary>Only with a trainer attached: without a communicator nobody drains the stats side channel, so the queue would only grow (Versus).</summary>
        private static void Stat(string key, float value, StatAggregationMethod method)
        {
            if (Academy.IsInitialized && Academy.Instance.IsCommunicatorOn) Academy.Instance.StatsRecorder.Add(key, value, method);
        }

        private EpisodeManager _episode;
        private LevelEditHost _host;
        private float _nextDecision;
        private int _cw, _ch;

        private LevelEditor Editor => _host.Editor;

        public static void AddTo(GameObject go, EpisodeManager episode, LevelEditHost host, ModelAsset policy)
        {
            var editor = host.Editor;
            var bp = go.AddComponent<BehaviorParameters>();
            bp.BehaviorName = Behavior;
            bp.Model = policy; // no model and no trainer: the heuristic, which never edits
            bp.BrainParameters.VectorObservationSize = ObservationSize(editor.CoarseWidth, editor.CoarseHeight);
            bp.BrainParameters.ActionSpec = Actions(editor.CoarseWidth, editor.CoarseHeight);

            var agent = go.AddComponent<MastermindAgent>();
            agent._episode = episode;
            agent._host = host;
            agent._cw = editor.CoarseWidth;
            agent._ch = editor.CoarseHeight;
            episode.EpisodeEnded += agent.OnEpisodeEnded;
            editor.Applied += _ => Stat(AppliedKey, 1, StatAggregationMethod.Sum);
            editor.Cancelled += (_, why) => Stat(CancelledKeys[(int)why], 1, StatAggregationMethod.Sum);
        }

        /// <summary>Branches: coarse x, coarse y, EditKind (one per <see cref="EditKind"/> value). Pinned against the shipped policies by PolicyContractTests.</summary>
        public static ActionSpec Actions(int coarseWidth, int coarseHeight) =>
            ActionSpec.MakeDiscrete(coarseWidth, coarseHeight, System.Enum.GetValues(typeof(EditKind)).Length);

        public static int ObservationSize(int coarseWidth, int coarseHeight) => coarseWidth * coarseHeight * 4 + 5;

        public override void OnEpisodeBegin() => _nextDecision = SessionSettings.Current.MastermindInterval;

        private void FixedUpdate()
        {
            if (_episode == null || _episode.CountingDown || _episode.Elapsed < _nextDecision) return;
            _nextDecision = _episode.Elapsed + SessionSettings.Current.MastermindInterval;
            RequestDecision();
        }

        public override void CollectObservations(VectorSensor sensor)
        {
            var g = Editor.Grid;
            int cell = Editor.Rules.CoarseCell;
            var pro = new float[_cw, _ch];
            var anta = new float[_cw, _ch];
            int nPro = 0, nAnta = 0, proHome = 0, antaHome = 0;
            foreach (var p in _episode.Players)
            {
                if (p.Team == Team.Protagonist) { nPro++; if (p.Outcome == PlayerOutcome.Finished) proHome++; }
                if (p.Team == Team.Antagonist) { nAnta++; if (p.Outcome == PlayerOutcome.Finished) antaHome++; }
                if (p.Outcome != PlayerOutcome.Active || p.Motor == null) continue; // explicit Unity null check: a scene unload destroys motors before Agent.OnDisable observes
                var c =Vector2Int.FloorToInt((Vector2)p.Motor.transform.position) - g.Origin;
                int cx = Mathf.Clamp(c.x / cell, 0, _cw - 1), cy = Mathf.Clamp(c.y / cell, 0, _ch - 1);
                if (p.Team == Team.Protagonist) pro[cx, cy] += 1;
                else if (p.Team == Team.Antagonist) anta[cx, cy] += 1;
            }

            for (int cy = 0; cy < _ch; cy++)
            for (int cx = 0; cx < _cw; cx++)
            {
                int solid = 0, hazard = 0, n = 0;
                for (int x = cx * cell; x < Mathf.Min(g.Width, (cx + 1) * cell); x++)
                for (int y = cy * cell; y < Mathf.Min(g.Height, (cy + 1) * cell); y++)
                {
                    n++;
                    if (g.Solid[x, y]) solid++;
                    if (g.Hazard[x, y]) hazard++;
                }
                sensor.AddObservation(n == 0 ? 0 : solid / (float)n);
                sensor.AddObservation(n == 0 ? 0 : hazard / (float)n);
                sensor.AddObservation(nPro == 0 ? 0 : pro[cx, cy] / nPro);
                sensor.AddObservation(nAnta == 0 ? 0 : anta[cx, cy] / nAnta);
            }

            var s = SessionSettings.Current;
            sensor.AddObservation(s.EpisodeTimeLimit > 0 ? _episode.Elapsed / s.EpisodeTimeLimit : 0);
            sensor.AddObservation(Editor.Rules.Budget > 0 ? Editor.Remaining / (float)Editor.Rules.Budget : 0);
            sensor.AddObservation(Editor.Pending != null);
            sensor.AddObservation(nPro == 0 ? 0 : proHome / (float)nPro);
            sensor.AddObservation(nAnta == 0 ? 0 : antaHome / (float)nAnta);
        }

        // Out of budget or an edit still pending: only "no edit" is possible.
        public override void WriteDiscreteActionMask(IDiscreteActionMask mask)
        {
            if (Editor.Remaining > 0 && Editor.Pending == null) return;
            for (int k = 1; k < 5; k++) mask.SetActionEnabled(2, k, false);
        }

        public override void OnActionReceived(ActionBuffers actions)
        {
            var a = actions.DiscreteActions;
            var result = Editor.Request((EditKind)a[2], new Vector2Int(a[0], a[1]), _episode.Elapsed);
            Stat(RequestKeys[(int)result], 1, StatAggregationMethod.Sum);
            if (result is not (EditResult.Scheduled or EditResult.NoEdit)) AddReward(-RejectedPenalty);
        }

        public override void Heuristic(in ActionBuffers actionsOut)
        {
            var a = actionsOut.DiscreteActions;
            a[2] = (int)EditKind.None;
        }

        private void OnEpisodeEnded(EpisodeSummary _)
        {
            // EpisodeEnded fires before the players reset, so their returns are still this episode's.
            float regret = Regret.Of(_episode.Players); // same value as best − mean below; Parts only feeds the telemetry
            if (Regret.Parts(_episode.Players, out float bestAntagonist, out float meanProtagonist))
            {
                Stat(RegretKey, regret, StatAggregationMethod.Average);
                Stat(BestAntagonistKey, bestAntagonist, StatAggregationMethod.Average);
                Stat(MeanProtagonistKey, meanProtagonist, StatAggregationMethod.Average);
            }
            if (TeamStats.Of(_episode.Players, Team.Protagonist, out float proReward, out float proSuccess))
            {
                Stat(ProtagonistRewardKey, proReward, StatAggregationMethod.Average);
                Stat(ProtagonistSuccessKey, proSuccess, StatAggregationMethod.Average);
            }
            if (TeamStats.Of(_episode.Players, Team.Antagonist, out float antaReward, out float antaSuccess))
            {
                Stat(AntagonistRewardKey, antaReward, StatAggregationMethod.Average);
                Stat(AntagonistSuccessKey, antaSuccess, StatAggregationMethod.Average);
            }
            AddReward(regret);
            EndEpisode();
        }
    }
}
