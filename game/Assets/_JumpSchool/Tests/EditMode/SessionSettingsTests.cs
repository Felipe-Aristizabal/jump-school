using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using JumpSchool.Model;
using UnityEngine;

namespace JumpSchool.Tests
{
    // Tests share the one in-memory SessionSettings.Current (domain reload is off), so put it back when the run is over.
    [SetUpFixture]
    public class RestoreSessionSettings
    {
        private string _before;

        [OneTimeSetUp]
        public void Snapshot() => _before = JsonUtility.ToJson(SessionSettings.Current);

        [OneTimeTearDown]
        public void Restore()
        {
            JsonUtility.FromJsonOverwrite(_before, SessionSettings.Current);
            Time.timeScale = 1f;
        }
    }

    // The web `?session=` link: URL-encoded JSON overrides only the fields it names.
    public class SessionSettingsTests
    {
        [Test]
        public void UrlSessionOverridesNamedFields()
        {
            var s = new SessionSettings();
            string json = System.Uri.EscapeDataString("{\"PlayerBrain\":2,\"PlayerCount\":4,\"Pupils\":[\"few_levels\"]}");
            Assert.IsTrue(SessionSettings.FromUrl($"https://x.itch.io/game/index.html?a=1&session={json}#top", s));
            Assert.AreEqual(BrainType.RL, s.PlayerBrain);
            Assert.AreEqual(4, s.PlayerCount);
            CollectionAssert.AreEqual(new[] { "few_levels" }, s.Pupils);
            Assert.AreEqual("Level_00", s.Level, "fields the link omits keep their defaults");
        }

        private static string Link(string json) => "http://x/?session=" + System.Uri.EscapeDataString(json);

        [Test]
        public void UrlSessionAppliesItsModeAndExplicitFieldsWin()
        {
            var watch = new SessionSettings();
            Assert.IsTrue(SessionSettings.ApplyUrl(Link("{\"Mode\":2}"), watch));
            Assert.AreEqual(GameMode.Watch, watch.Mode);
            Assert.AreEqual(Pupils.All.Count, watch.PlayerCount, "the rules of Watch");
            Assert.AreEqual(20, watch.EpisodeTimeLimit);

            var custom = new SessionSettings();
            Assert.IsTrue(SessionSettings.ApplyUrl(Link("{\"Mode\":2,\"PlayerCount\":3,\"EpisodeTimeLimit\":45}"), custom));
            Assert.AreEqual(3, custom.PlayerCount, "a value in the link beats the rules of the mode");
            Assert.AreEqual(45, custom.EpisodeTimeLimit, "also one that the mode sets itself (20)");
            Assert.AreEqual(BrainType.RL, custom.PlayerBrain, "the rest still comes from the mode (the default is Human)");

            var versus = new SessionSettings();
            Assert.IsTrue(SessionSettings.ApplyUrl(Link("{\"Mode\":3}"), versus));
            Assert.AreEqual(60, versus.EpisodeTimeLimit);
            Assert.AreEqual(1f, versus.MastermindInterval, 1e-6f);
        }

        [Test]
        public void UrlSessionWithAnUnknownModeIsMalformedAndNeverThrows()
        {
            var s = new SessionSettings { PlayerCount = 9 };
            bool ok = true;
            Assert.DoesNotThrow(() => ok = SessionSettings.ApplyUrl(Link("{\"Mode\":9}"), s));
            Assert.IsFalse(ok);
            Assert.AreEqual(new SessionSettings().PlayerCount, s.PlayerCount, "defaults");
            Assert.IsFalse(SessionSettings.ApplyUrl("http://x/?session=%7Bnot%20json", new SessionSettings()), "plain malformed JSON too");
        }

        [Test]
        public void ALinkWithoutAModeKeepsTheDefaults()
        {
            var s = new SessionSettings();
            Assert.IsTrue(SessionSettings.ApplyUrl(Link("{\"Mode\":0,\"PlayerCount\":3}"), s));
            var d = new SessionSettings();
            Assert.AreEqual(3, s.PlayerCount);
            Assert.AreEqual(d.EpisodeTimeLimit, s.EpisodeTimeLimit);
            Assert.AreEqual(d.PlayerBrain, s.PlayerBrain);
            Assert.AreEqual(d.HumanPlayer, s.HumanPlayer);
        }

        [Test]
        public void OnlyTheSessionQueryKeyCounts()
        {
            Assert.IsFalse(SessionSettings.FromUrl("http://x/?mysession=%7B%22PlayerCount%22%3A4%7D", new SessionSettings()));
            Assert.IsFalse(SessionSettings.ApplyUrl("http://x/?a=1&mysession=%7B%22PlayerCount%22%3A4%7D", new SessionSettings()));
            var s = new SessionSettings();
            Assert.IsTrue(SessionSettings.ApplyUrl("http://x/?a=1&session=%7B%22PlayerCount%22%3A4%7D", s));
            Assert.AreEqual(4, s.PlayerCount);
        }

        [Test]
        public void NoSessionInUrl() => Assert.IsFalse(SessionSettings.FromUrl("http://localhost:8000/", new SessionSettings()));

        [Test]
        public void MalformedUrlSessionGivesDefaultsInsteadOfThrowing()
        {
            var s = new SessionSettings { PlayerCount = 9 };
            bool ok = true;
            Assert.DoesNotThrow(() => ok = SessionSettings.FromUrl("http://x/?session=%7Bnot%20json", s));
            Assert.IsFalse(ok, "a broken link is not a session");
            Assert.AreEqual(new SessionSettings().PlayerCount, s.PlayerCount, "defaults, not half-applied");
        }

        [Test]
        public void MissingSessionFileFailsWithTheDefaultsAndNamesThePath()
        {
            var s = new SessionSettings { PlayerCount = 9 };
            string path = Path.Combine(Path.GetTempPath(), "rl_no_such_session_file.json");
            bool ok = true;
            string error = null;
            Assert.DoesNotThrow(() => ok = SessionSettings.TryReadFile(path, s, out error));
            Assert.IsFalse(ok);
            StringAssert.Contains(path, error);
            Assert.AreEqual(new SessionSettings().PlayerCount, s.PlayerCount, "defaults, not half-applied");
        }

        [Test]
        public void MalformedSessionFileFailsWithoutThrowing()
        {
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, "{not json");
                var s = new SessionSettings { PlayerCount = 9 };
                bool ok = true;
                string error = null;
                Assert.DoesNotThrow(() => ok = SessionSettings.TryReadFile(path, s, out error));
                Assert.IsFalse(ok);
                StringAssert.Contains(path, error);
                Assert.AreEqual(new SessionSettings().PlayerCount, s.PlayerCount);
            }
            finally { File.Delete(path); }
        }

        [Test]
        public void PartialSessionFileSetsOnlyTheNamedFields()
        {
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, "{\"PlayerCount\":4,\"Level\":\"Level_03\"}");
                var s = new SessionSettings();
                Assert.IsTrue(SessionSettings.TryReadFile(path, s, out string error), error);
                Assert.IsNull(error);
                Assert.AreEqual(4, s.PlayerCount);
                Assert.AreEqual("Level_03", s.Level);
                Assert.AreEqual(new SessionSettings().EpisodeTimeLimit, s.EpisodeTimeLimit, "omitted fields keep their defaults");
            }
            finally { File.Delete(path); }
        }
    }
}
