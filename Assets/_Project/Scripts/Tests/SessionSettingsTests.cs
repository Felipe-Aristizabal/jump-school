using NUnit.Framework;
using RLPlatform.Model;

namespace RLPlatform.Tests
{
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
    }
}
