using System.Collections.Generic;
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
