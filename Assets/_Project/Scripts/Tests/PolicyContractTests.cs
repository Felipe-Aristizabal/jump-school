using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RLPlatform.Controller.Brains;
using RLPlatform.Controller.Policies;
using RLPlatform.Model;
using Unity.InferenceEngine;
using Unity.MLAgents.Sensors;
using UnityEngine;

namespace RLPlatform.Tests
{
    // Pins the observation and action contract of every shipped ONNX (Data/Resources/Policies) to what PlayerAgent / MastermindAgent configure.
    // If the agents drift (obs width, ray fan, branch sizes, EditKind count) the stored model would silently read garbage; this fails first.
    // Role per id (no role field in the catalog, so by prefix): PlayerPolicy_* and AntagonistPolicy_* run on PlayerAgent, MastermindPolicy_* on MastermindAgent.
    public class PolicyContractTests
    {
        private sealed class Contract
        {
            public int[] Obs;      // width of obs_0, obs_1, ... (ML-Agents orders sensors by name)
            public int[] Branches; // discrete branch sizes
        }

        // Fresh each time: domain reload is off, so a cached ModelAsset could be a destroyed object.

        public static IEnumerable<string> Ids => new ResourcesPolicyCatalog().Ids;

        [Test]
        public void CatalogListsThePolicies() => Assert.IsNotEmpty(new ResourcesPolicyCatalog().Ids, $"no ONNX under Resources/{ResourcesPolicyCatalog.Folder}");

        [TestCaseSource(nameof(Ids))]
        public void ShippedPolicyMatchesItsAgent(string id)
        {
            var asset = new ResourcesPolicyCatalog().Find(id);
            Assert.NotNull(asset, $"[{id}] the ModelAsset could not be loaded from Resources/{ResourcesPolicyCatalog.Folder}");
            var found = Read(id, asset);

            if (id.StartsWith("PlayerPolicy_") || id.StartsWith("AntagonistPolicy_"))
                CheckPlayer(id, found);
            else if (id.StartsWith("MastermindPolicy_"))
                CheckMastermind(id, found);
            else
                Assert.Fail($"[{id}] no agent role for this id prefix: add it to PolicyContractTests (known: PlayerPolicy_, AntagonistPolicy_, MastermindPolicy_)");
        }

        private static void CheckPlayer(string id, Contract found)
        {
            var go = new GameObject("contract");
            try
            {
                var rays = go.AddComponent<RayPerceptionSensorComponent2D>();
                PlayerAgent.ConfigureRays(rays);
                var sensors = new List<(string name, int width)> { (new VectorSensor(PlayerAgent.VectorObservationSize).GetName(), PlayerAgent.VectorObservationSize) };
                foreach (var s in rays.CreateSensors()) sensors.Add((s.GetName(), s.GetObservationSpec().Shape[0]));
                var expected = sensors.OrderBy(s => s.name, StringComparer.InvariantCulture).Select(s => s.width).ToArray();

                Assert.AreEqual(expected, found.Obs,
                    $"[{id}] observation inputs (obs_0..): expected [{string.Join(", ", expected)}] from PlayerAgent.VectorObservationSize ({PlayerAgent.VectorObservationSize}) + PlayerAgent.ConfigureRays " +
                    $"(RaysPerDirection / DetectableTags), found [{string.Join(", ", found.Obs)}] in the ONNX. Sensors are ordered by name.");
                var branches = PlayerAgent.Actions.BranchSizes.ToArray();
                Assert.AreEqual(branches, found.Branches,
                    $"[{id}] discrete branches: expected [{string.Join(", ", branches)}] from PlayerAgent.Actions, found [{string.Join(", ", found.Branches)}] in the ONNX.");
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        private static void CheckMastermind(string id, Contract found)
        {
            // The coarse grid (cells = level size / EditRules.CoarseCell) comes from the level, so the model's own x/y branches define it; the rest must agree with the code.
            Assert.AreEqual(3, found.Branches.Length,
                $"[{id}] discrete branches: expected 3 (coarse x, coarse y, EditKind) from MastermindAgent.Actions, found [{string.Join(", ", found.Branches)}].");
            int cw = found.Branches[0], ch = found.Branches[1];
            var branches = MastermindAgent.Actions(cw, ch).BranchSizes.ToArray();
            Assert.AreEqual(branches, found.Branches,
                $"[{id}] discrete branches: expected [{string.Join(", ", branches)}] from MastermindAgent.Actions (EditKind has {Enum.GetValues(typeof(EditKind)).Length} values), found [{string.Join(", ", found.Branches)}] in the ONNX.");
            var obs = new[] { MastermindAgent.ObservationSize(cw, ch) };
            Assert.AreEqual(obs, found.Obs,
                $"[{id}] observation inputs: expected [{obs[0]}] from MastermindAgent.ObservationSize({cw}, {ch}), found [{string.Join(", ", found.Obs)}] in the ONNX.");
        }

        // Reads the obs_N / vector_observation input widths, and runs the graph once on zeros to read the exported discrete_action_output_shape constant (as ML-Agents does).
        private static Contract Read(string id, ModelAsset asset)
        {
            Unity.InferenceEngine.Model model;
            try { model = ModelLoader.Load(asset); }
            catch (Exception e) { Assert.Fail($"[{id}] the ONNX could not be loaded by the Inference Engine: {e.Message}"); return null; }

            var obsInputs = model.inputs
                .Where(i => i.name == "vector_observation" || i.name.StartsWith("obs_"))
                .OrderBy(i => i.name, StringComparer.InvariantCulture).ToList();
            Assert.IsNotEmpty(obsInputs, $"[{id}] no obs_N / vector_observation input; inputs are [{string.Join(", ", model.inputs.Select(i => i.name))}]");
            foreach (var i in obsInputs)
                Assert.IsTrue(i.shape.rank == 2 && i.shape.Get(1) > 0, $"[{id}] input '{i.name}' has shape {i.shape}; expected [batch, width]");

            var inputs = new List<Tensor>();
            using var worker = new Worker(model, Unity.InferenceEngine.DeviceType.CPU);
            Tensor shape = null;
            try
            {
                foreach (var i in model.inputs)
                {
                    int width = i.shape.rank >= 2 ? i.shape.Get(i.shape.rank - 1) : 1;
                    var t = new Tensor<float>(new TensorShape(1, Math.Max(width, 1)), new float[Math.Max(width, 1)]);
                    inputs.Add(t);
                    worker.SetInput(i.name, t);
                }
                worker.Schedule();
                Assert.IsTrue(model.outputs.Any(o => o.name == "discrete_actions"), $"[{id}] no 'discrete_actions' output; outputs are [{string.Join(", ", model.outputs.Select(o => o.name))}]: not a discrete-action policy");
                worker.CopyOutput("discrete_action_output_shape", ref shape);
                Assert.NotNull(shape, $"[{id}] no 'discrete_action_output_shape' output");
                shape.CompleteAllPendingOperations();
                var branches = new int[shape.shape.length];
                for (int b = 0; b < branches.Length; b++) branches[b] = (int)((Tensor<float>)shape)[b];

                var found = new Contract { Obs = obsInputs.Select(i => i.shape.Get(1)).ToArray(), Branches = branches };
                var masks = model.inputs.FirstOrDefault(i => i.name == "action_masks");
                if (masks.name != null)
                    Assert.AreEqual(branches.Sum(), masks.shape.Get(1), $"[{id}] action_masks width {masks.shape.Get(1)} != sum of branches {branches.Sum()}");
                return found;
            }
            finally
            {
                shape?.Dispose();
                foreach (var t in inputs) t.Dispose();
            }
        }
    }
}
