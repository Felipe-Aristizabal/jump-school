using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using RLPlatform.Controller;
using RLPlatform.Controller.Brains;
using RLPlatform.Controller.Policies;
using RLPlatform.Model;
using Unity.InferenceEngine;
using Unity.MLAgents.Policies;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RLPlatform.Tests
{
    // PlayerSpawner asks the MastermindRegistry instead of wiring the host and the agent itself: one entry per MastermindMode.
    public class MastermindRegistryTests
    {
        private sealed class FakePolicies : IPolicySource
        {
            public IReadOnlyList<string> Ids => System.Array.Empty<string>();
            public ModelAsset Find(string id) => null;
        }

        private sealed class RecordingBrain : IMastermindBrain
        {
            public int Attached;
            public LevelEditHost Host;
            public MastermindContext Context;

            public void Attach(LevelEditHost host, in MastermindContext context)
            {
                Attached++;
                Host = host;
                Context = context;
            }
        }

        [TearDown]
        public void TearDown()
        {
            GamePause.Clear();
            Time.timeScale = 1f;
        }

        private static IEnumerator Load(MastermindMode mode, int players)
        {
            var s = SessionSettings.Current;
            s.ResetToDefaults();
            s.Seed = 1;
            s.Levels = LevelSource.Scene;
            s.PlayerCount = players;
            s.HumanPlayer = false;
            s.Mastermind = mode;
            s.MastermindPolicy = ""; // no model, no trainer: the agent never edits
            s.StartCountdown = 0;
            s.EpisodeTimeLimit = 0;
            yield return SceneManager.LoadSceneAsync("Level_00");
            yield return null;
        }

        private static MastermindContext ContextOf(EpisodeManager episode) =>
            new(SessionSettings.Current, episode, episode.Players[0].Motor.Stats, null);

        [Test]
        public void DefaultRegistersRLAndScriptedButNotOff()
        {
            var registry = MastermindRegistry.CreateDefault(new FakePolicies());
            Assert.IsTrue(registry.Has(MastermindMode.RL));
            Assert.IsFalse(registry.Has(MastermindMode.Off));
            Assert.IsTrue(registry.Has(MastermindMode.Scripted), "the scripted director (B4)");
        }

        [UnityTest]
        public IEnumerator UnregisteredModeInstallsNothing()
        {
            yield return Load(MastermindMode.Off, 1);
            var episode = Object.FindAnyObjectByType<EpisodeManager>();
            var host = MastermindRegistry.CreateDefault(new FakePolicies()).Install(MastermindMode.Off, ContextOf(episode));
            Assert.IsNull(host);
            Assert.IsNull(Object.FindAnyObjectByType<LevelEditHost>());
        }

        [UnityTest]
        public IEnumerator CustomBrainIsAttachedToTheHost()
        {
            yield return Load(MastermindMode.Off, 1);
            var episode = Object.FindAnyObjectByType<EpisodeManager>();
            var brain = new RecordingBrain();
            var registry = new MastermindRegistry().Register(MastermindMode.RL, brain);
            var context = ContextOf(episode);

            var host = registry.Install(MastermindMode.RL, context);

            Assert.NotNull(host);
            Assert.AreEqual("Mastermind", host.gameObject.name);
            Assert.AreEqual(1, Object.FindObjectsByType<LevelEditHost>(FindObjectsSortMode.None).Length);
            Assert.AreEqual(1, brain.Attached);
            Assert.AreSame(host, brain.Host);
            Assert.AreSame(episode, brain.Context.Episode);
            Assert.AreSame(context.Session, brain.Context.Session);
            Assert.IsNull(host.GetComponent<MastermindAgent>(), "a custom brain must not get the ML-Agents Mastermind");
        }

        [UnityTest]
        public IEnumerator RLSessionWiresHostAndAgentOnOneObject()
        {
            yield return Load(MastermindMode.RL, 4);

            var hosts = Object.FindObjectsByType<LevelEditHost>(FindObjectsSortMode.None);
            var agents = Object.FindObjectsByType<MastermindAgent>(FindObjectsSortMode.None);
            Assert.AreEqual(1, hosts.Length);
            Assert.AreEqual(1, agents.Length);
            Assert.AreSame(hosts[0].gameObject, agents[0].gameObject);
            Assert.AreEqual("Mastermind", hosts[0].gameObject.name);

            var bp = agents[0].GetComponent<BehaviorParameters>();
            var editor = hosts[0].Editor;
            Assert.AreEqual("Mastermind", bp.BehaviorName);
            Assert.AreEqual(MastermindAgent.ObservationSize(editor.CoarseWidth, editor.CoarseHeight), bp.BrainParameters.VectorObservationSize);
            Assert.AreEqual(MastermindAgent.Actions(editor.CoarseWidth, editor.CoarseHeight).BranchSizes, bp.BrainParameters.ActionSpec.BranchSizes);

            var episode = Object.FindAnyObjectByType<EpisodeManager>();
            Assert.AreEqual(4, episode.Players.Count);
            Assert.AreEqual(Team.Protagonist, episode.Players[0].Team);
            Assert.AreEqual(Team.Protagonist, episode.Players[1].Team);
            Assert.AreEqual(Team.Antagonist, episode.Players[2].Team);
            Assert.AreEqual(Team.Antagonist, episode.Players[3].Team);
        }

        [UnityTest]
        public IEnumerator OffSessionHasNoMastermindAndNoTeams()
        {
            yield return Load(MastermindMode.Off, 4);
            Assert.IsNull(Object.FindAnyObjectByType<LevelEditHost>(), "no host expected");
            Assert.IsNull(Object.FindAnyObjectByType<MastermindAgent>(), "no agent expected");
            foreach (var p in Object.FindAnyObjectByType<EpisodeManager>().Players)
                Assert.AreEqual(Team.None, p.Team, "no teams expected");
        }

        [UnityTest]
        public IEnumerator ScriptedSessionHasHostAndDirectorButNoAgentAndTeams()
        {
            yield return Load(MastermindMode.Scripted, 4);
            Assert.AreEqual(1, Object.FindObjectsByType<LevelEditHost>(FindObjectsSortMode.None).Length);
            Assert.IsNotNull(Object.FindAnyObjectByType<ScriptedDirector>());
            Assert.IsNull(Object.FindAnyObjectByType<MastermindAgent>(), "the director has no ML-Agents agent");
            var players = Object.FindAnyObjectByType<EpisodeManager>().Players;
            Assert.AreEqual(Team.Protagonist, players[0].Team);
            Assert.AreEqual(Team.Antagonist, players[3].Team);
        }
    }
}
