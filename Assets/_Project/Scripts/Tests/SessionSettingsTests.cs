using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RLPlatform.Model;
using UnityEngine;

namespace RLPlatform.Tests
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
            string json = System.Uri.EscapeDataString("{\"PlayerBrain\":2,\"PlayerCount\":4,\"Policy\":\"PlayerPolicy_Shaped_v1\"}");
            Assert.IsTrue(SessionSettings.FromUrl($"https://x.itch.io/game/index.html?a=1&session={json}#top", s));
            Assert.AreEqual(BrainType.RL, s.PlayerBrain);
            Assert.AreEqual(4, s.PlayerCount);
            Assert.AreEqual("PlayerPolicy_Shaped_v1", s.Policy);
            Assert.AreEqual("Level_00", s.Level, "fields the link omits keep their defaults");
        }

        private static string Link(string json) => "http://x/?session=" + System.Uri.EscapeDataString(json);

        [Test]
        public void UrlSessionAppliesItsModePresetAndExplicitFieldsWin()
        {
            var watch = new SessionSettings();
            Assert.IsTrue(SessionSettings.ApplyUrl(Link("{\"Mode\":2}"), watch));
            Assert.AreEqual(GameMode.Watch, watch.Mode);
            Assert.AreEqual(8, watch.PlayerCount, "the Watch preset");
            Assert.AreEqual(20, watch.EpisodeTimeLimit);

            var custom = new SessionSettings();
            Assert.IsTrue(SessionSettings.ApplyUrl(Link("{\"Mode\":2,\"PlayerCount\":3,\"EpisodeTimeLimit\":45}"), custom));
            Assert.AreEqual(3, custom.PlayerCount, "a field the link names beats the preset");
            Assert.AreEqual(45, custom.EpisodeTimeLimit, "also one the preset sets itself (20)");
            Assert.AreEqual(BrainType.RL, custom.PlayerBrain, "the rest still comes from the preset (the default is Human)");

            var versus = new SessionSettings();
            Assert.IsTrue(SessionSettings.ApplyUrl(Link("{\"Mode\":3}"), versus));
            Assert.AreEqual(20, versus.EpisodeTimeLimit);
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
        public void LabLinkKeepsTheDefaults()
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
        public void ProbeSecondsIsOffInEveryPresetAndSurvivesALinkThatNamesIt()
        {
            Assert.AreEqual(0, new SessionSettings().ProbeSeconds);
            foreach (var mode in GameModes.All)
            {
                var s = new SessionSettings { ProbeSeconds = 7 };
                mode.Configure(s);
                if (mode.Mode != GameMode.Lab) Assert.AreEqual(0, s.ProbeSeconds, $"{mode.Mode} starts from defaults"); // Lab keeps whatever the session holds
            }

            var link = new SessionSettings();
            Assert.IsTrue(SessionSettings.ApplyUrl(Link("{\"Mode\":2,\"ProbeSeconds\":10}"), link));
            Assert.AreEqual(10, link.ProbeSeconds, "the second pass restores what the preset reset");
            Assert.AreEqual(8, link.PlayerCount);

            var plain = new SessionSettings();
            Assert.IsTrue(SessionSettings.ApplyUrl(Link("{\"Mode\":2}"), plain));
            Assert.AreEqual(0, plain.ProbeSeconds);
        }

        [Test]
        public void ProbeSecondsDoesNotTouchSavedSettingsHandling()
        {
            var saved = new SessionSettings { ProbeSeconds = 5, PlayerCount = 3 }; // schema version is current
            var back = SessionSettings.FromSaved(JsonUtility.ToJson(saved), out bool rewrite);
            Assert.IsFalse(rewrite);
            Assert.AreEqual(3, back.PlayerCount);

            var old = SessionSettings.FromSaved("{\"PlayerCount\":3,\"ProbeSeconds\":5}", out rewrite); // no SchemaVersion
            Assert.IsTrue(rewrite);
            Assert.AreEqual(0, old.ProbeSeconds, "a stale save keeps only the level choices");
        }

        [Test]
        public void FrozenPlayersSurvivesAJsonRoundTripAndIsOffByDefault()
        {
            Assert.IsFalse(new SessionSettings().FrozenPlayers);
            var s = new SessionSettings { FrozenPlayers = true, Policy = "PlayerPolicy_Mirror_v1" };
            var back = new SessionSettings();
            Assert.IsTrue(SessionSettings.TryOverwrite(JsonUtility.ToJson(s), back));
            Assert.IsTrue(back.FrozenPlayers);
            var fromFile = new SessionSettings();
            Assert.IsTrue(SessionSettings.TryOverwrite("{\"FrozenPlayers\":true}", fromFile), "a -session file names it alone");
            Assert.IsTrue(fromFile.FrozenPlayers);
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

        [Test]
        public void MalformedSavedJsonGivesDefaultsAndAsksForARewrite()
        {
            SessionSettings s = null;
            bool rewrite = false;
            Assert.DoesNotThrow(() => s = SessionSettings.FromSaved("{not json", out rewrite));
            Assert.IsTrue(rewrite, "the broken value is replaced, so the warning shows once");
            Assert.AreEqual(new SessionSettings().PlayerCount, s.PlayerCount);
            Assert.AreEqual(SessionSettings.CurrentVersion, s.SchemaVersion);
        }

        [Test]
        public void SavedSettingsWithoutAVersionKeepOnlyTheLevelChoices()
        {
            // What a v0.1 browser has stored: no SchemaVersion, Lab leftovers, a level and a difficulty picked in the menu.
            const string old = "{\"Level\":\"Level_03\",\"Levels\":1,\"VersusDifficulty\":2,\"PlayerCount\":9,\"Policy\":\"\",\"Seed\":7,\"Difficulty\":0.9}";
            var s = SessionSettings.FromSaved(old, out bool rewrite);
            Assert.IsTrue(rewrite);
            Assert.AreEqual("Level_03", s.Level);
            Assert.AreEqual(LevelSource.Generated, s.Levels);
            Assert.AreEqual(VersusDifficulty.Hard, s.VersusDifficulty);
            var d = new SessionSettings();
            Assert.AreEqual(d.PlayerCount, s.PlayerCount);
            Assert.AreEqual(d.Policy, s.Policy, "the 'follow my keyboard' leftover is gone");
            Assert.AreEqual(d.Seed, s.Seed);
            Assert.AreEqual(0.9f, s.Difficulty, 1e-6f, "the Random-levels difficulty is a level choice");
            Assert.AreEqual(SessionSettings.CurrentVersion, s.SchemaVersion);
        }

        [Test]
        public void SavedSettingsWithAnotherVersionAreMigratedAndMatchingOnesKept()
        {
            var other = SessionSettings.FromSaved("{\"SchemaVersion\":99,\"PlayerCount\":9,\"Level\":\"Level_02\"}", out bool rewrite);
            Assert.IsTrue(rewrite);
            Assert.AreEqual("Level_02", other.Level);
            Assert.AreEqual(new SessionSettings().PlayerCount, other.PlayerCount);

            var current = new SessionSettings { PlayerCount = 9, Seed = 3 };
            var kept = SessionSettings.FromSaved(JsonUtility.ToJson(current), out rewrite);
            Assert.IsFalse(rewrite);
            Assert.AreEqual(9, kept.PlayerCount);
            Assert.AreEqual(3, kept.Seed);
        }

        [Test]
        public void MissingPoliciesFallBackToDefaultsThenScriptedNeverTheKeyboard()
        {
            var catalog = new FakeCatalog("PlayerPolicy_Mirror_v1");
            const string mirror = "PlayerPolicy_Mirror_v1";
            Assert.AreEqual(mirror, PolicyFallback.Resolve(catalog, mirror, false, mirror), "installed ids are used as asked");
            Assert.AreEqual(mirror, PolicyFallback.Resolve(catalog, "Gone_v9", false, "AlsoGone", mirror), "role default, then mode default");
            Assert.AreEqual(mirror, PolicyFallback.Resolve(catalog, "", false, mirror), "an empty id outside Lab is just missing");
            Assert.AreEqual("", PolicyFallback.Resolve(catalog, "", true, mirror), "Lab 'None (keyboard)' keeps its meaning");
            Assert.IsNull(PolicyFallback.Resolve(new FakeCatalog(), "Gone_v9", false, mirror), "nothing installed: the scripted brain");
        }

        private sealed class FakeCatalog : IPolicyCatalog
        {
            public FakeCatalog(params string[] ids) => Ids = new List<string>(ids);
            public IReadOnlyList<string> Ids { get; }
        }
    }
}
