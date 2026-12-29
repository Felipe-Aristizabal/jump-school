using System.Collections;
using System.Linq;
using JumpSchool.Model;
using JumpSchool.View.Interface;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace JumpSchool.Tests
{
    /// <summary>A walk through the whole game, only by what a player can do: select a sign and press it.</summary>
    public class InterfaceWalkTests
    {
        private const float Patience = 10;

        [TearDown]
        public void TearDown()
        {
            GamePause.Clear();
            Time.timeScale = 1;
        }

        [UnityTest]
        public IEnumerator EveryPageOpensAndLeadsBack()
        {
            yield return Load("MainMenu");
            yield return Until(IsOpen<TitlePage>);
            foreach (var (sign, page) in new[] { ("Settings", typeof(SettingsPage)), ("Report", typeof(ReportPage)), ("Credits", typeof(CreditsPage)), ("Race", typeof(LevelPage)), ("Watch", typeof(LevelPage)), ("Versus", typeof(LevelPage)) })
            {
                Press(sign);
                yield return null;
                Assert.IsInstanceOf(page, Book.Current, sign);
                Assert.IsNotNull(EventSystem.current.currentSelectedGameObject, $"{page.Name}: nothing is selected, so the keyboard does nothing");
                Press("Back");
                yield return null;
                Assert.IsInstanceOf<TitlePage>(Book.Current);
                Assert.AreEqual(sign, EventSystem.current.currentSelectedGameObject.name, "the way back ends at the sign that was pressed");
            }
        }

        [UnityTest]
        public IEnumerator ARaceStartsPausesAndEndsWithAResult()
        {
            yield return Load("MainMenu");
            yield return Until(IsOpen<TitlePage>);
            Press("Race");
            yield return null;
            Press("Level 1");
            yield return Until(() => Object.FindAnyObjectByType<LevelInterface>() != null);
            var episode = Object.FindAnyObjectByType<EpisodeManager>();
            Assert.AreEqual(Pupils.All.Count + 1, episode.Players.Count);

            GamePause.Set(true);
            yield return Until(IsOpen<PausePage>);
            Press("Continue");
            yield return Until(() => !GamePause.Paused && Book.Current == null);

            yield return Until(() => !episode.CountingDown);
            var person = episode.Players.First(player => player.Brain == BrainType.Human);
            person.Motor.transform.position = GameObject.FindWithTag("Finish").transform.position;
            yield return Until(IsOpen<ResultPage>);
            Press("Next");
            yield return Until(() => SceneManager.GetActiveScene().name == SceneFlow.Levels[1] && Object.FindAnyObjectByType<LevelInterface>() != null);

            GamePause.Set(true);
            yield return Until(IsOpen<PausePage>);
            Press("Menu");
            yield return Until(IsOpen<TitlePage>);
        }

        private static PageBook Book => Object.FindAnyObjectByType<PageBook>();

        private static bool IsOpen<T>() where T : Page => Book != null && Book.Current is T;

        private static void Press(string name)
        {
            var sign = Book.Current.GetComponentsInChildren<Sign>().First(sign => sign.name == name);
            EventSystem.current.SetSelectedGameObject(sign.gameObject);
            ExecuteEvents.Execute(sign.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
        }

        private static IEnumerator Load(string scene)
        {
            SceneManager.LoadScene(scene);
            yield return null;
        }

        private static IEnumerator Until(System.Func<bool> condition)
        {
            for (float left = Patience; left > 0; left -= Time.unscaledDeltaTime)
            {
                if (condition()) yield break;
                yield return null;
            }
            Assert.Fail("nothing happened for " + Patience + " seconds");
        }
    }
}
