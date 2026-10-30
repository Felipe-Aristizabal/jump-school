using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RLPlatform.Controller.Policies;
using Unity.InferenceEngine;
using UnityEngine;

namespace RLPlatform.Tests
{
    // B1b D3: the runtime path Python cannot cover. Runs the shipped PlayerPolicy_Mirror_v1 through the Inference Engine (the same graph the
    // frozen teams run in Unity) on one fixed observation, batched, and checks the sampled actions form a valid distribution per branch.
    // The ONNX exposes only sampled/deterministic actions (the per-branch softmax is added to the graph by Training/scripts/policy_check.py,
    // Python side), so the Unity check is statistical: frequencies over many samples.
    public class PolicyGoldenTests
    {
        private const string Id = "PlayerPolicy_Mirror_v1";
        private const int Samples = 2000;
        private static readonly int[] Branches = { 3, 2 };

        // Softmax of the Mirror_v1 checkpoint (policy_check.py, golden vector below): move branch, then jump branch. The ONNX agrees to 1.5e-8 in Python.
        // Sampled frequencies over 2000 draws: 5 sigma at p=0.5 is ~0.056, hence GoldenTolerance.
        private static readonly float[][] GoldenProbabilities = { new[] { 0.5024806f, 0.3629568f, 0.1345626f }, new[] { 0.6629807f, 0.3370193f } };
        private const float GoldenTolerance = 0.06f;

        // velocity x/y, grounded, vector to exit x/y: what PlayerAgent.CollectObservations would write
        private static readonly float[] FixedVector = { 0.1f, -0.2f, 0.3f, -0.4f, 0.5f }; // obs_1 of the golden vector in Training/scripts/policy_check.py

        [Test]
        public void MirrorV1SamplesAValidDistributionOnAFixedObservation()
        {
            var asset = new ResourcesPolicyCatalog().Find(Id); // fresh: domain reload is off
            Assert.NotNull(asset, $"{Id} must ship under Resources/{ResourcesPolicyCatalog.Folder}");
            var model = ModelLoader.Load(asset);
            using var worker = new Worker(model, Unity.InferenceEngine.DeviceType.CPU);

            var tensors = new List<Tensor>();
            Tensor sampled = null, deterministic = null;
            try
            {
                foreach (var input in model.inputs)
                {
                    int width = input.shape.rank >= 2 ? input.shape.Get(input.shape.rank - 1) : 1;
                    var data = new float[Samples * width];
                    if (input.name == "action_masks") Array.Fill(data, 1f);
                    else for (int r = 0; r < Samples; r++) FillObservation(data, r * width, width);
                    var t = new Tensor<float>(new TensorShape(Samples, width), data);
                    tensors.Add(t);
                    worker.SetInput(input.name, t);
                }
                worker.Schedule();
                worker.CopyOutput("discrete_actions", ref sampled);
                Assert.NotNull(sampled);
                sampled.CompleteAllPendingOperations();
                var actions = ToInts(sampled);
                Assert.AreEqual(Samples * Branches.Length, actions.Length, "discrete_actions is [batch, 2]");

                var freq = new[] { new float[Branches[0]], new float[Branches[1]] };
                for (int r = 0; r < Samples; r++)
                for (int b = 0; b < Branches.Length; b++)
                {
                    int a = actions[r * Branches.Length + b];
                    Assert.That(a, Is.InRange(0, Branches[b] - 1), $"sample {r} branch {b}");
                    freq[b][a] += 1f / Samples;
                }
                for (int b = 0; b < Branches.Length; b++)
                    Assert.AreEqual(1f, freq[b].Sum(), 1e-3f, $"branch {b} frequencies sum to 1");

                if (model.outputs.Any(o => o.name == "deterministic_discrete_actions"))
                {
                    worker.CopyOutput("deterministic_discrete_actions", ref deterministic);
                    deterministic.CompleteAllPendingOperations();
                    var det = ToInts(deterministic);
                    for (int b = 0; b < Branches.Length; b++)
                    {
                        int top = Array.IndexOf(freq[b], freq[b].Max());
                        float second = freq[b].Where((_, i) => i != top).Max();
                        if (freq[b][top] - second > 0.15f) // a clear mode: the argmax output must agree with it
                            Assert.AreEqual(top, det[b], $"branch {b}: deterministic action vs the most sampled one ({string.Join(", ", freq[b].Select(f => f.ToString("0.00")))})");
                    }
                }

                if (GoldenProbabilities != null)
                    for (int b = 0; b < Branches.Length; b++)
                    for (int k = 0; k < Branches[b]; k++)
                        Assert.AreEqual(GoldenProbabilities[b][k], freq[b][k], GoldenTolerance, $"branch {b} action {k} vs the Python golden probability");
                else
                    Debug.Log($"[golden] no golden probabilities set yet; sampled frequencies: move [{string.Join(", ", freq[0].Select(f => f.ToString("0.000")))}] jump [{string.Join(", ", freq[1].Select(f => f.ToString("0.000")))}]");
            }
            finally
            {
                sampled?.Dispose();
                deterministic?.Dispose();
                foreach (var t in tensors) t.Dispose();
            }
        }

        // Width 5 = obs_1 (vector observation); the wider input (68) = obs_0 (ray fan), filled with the documented golden pattern.
        private static void FillObservation(float[] data, int offset, int width)
        {
            if (width == FixedVector.Length) { Array.Copy(FixedVector, 0, data, offset, width); return; }
            // obs_0 of the golden vector in policy_check.py: 0.2*((k*37)%100)/100, plus 0.5 where k%4==3 (computed in double, stored as float32)
            for (int k = 0; k < width; k++) data[offset + k] = (float)(0.2 * ((k * 37) % 100) / 100.0 + (k % 4 == 3 ? 0.5 : 0.0));
        }

        private static int[] ToInts(Tensor t) => t switch
        {
            Tensor<int> ti => ti.DownloadToArray(),
            Tensor<float> tf => tf.DownloadToArray().Select(f => (int)f).ToArray(),
            _ => throw new InvalidOperationException($"unexpected tensor type {t.GetType().Name}"),
        };
    }
}
