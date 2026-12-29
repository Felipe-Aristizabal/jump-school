using System.Collections;
using System.Collections.Generic;
using System.Linq;
using JumpSchool.Model;
using JumpSchool.View.Interface;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace JumpSchool.Tests
{
    /// <summary>A walk through the whole game, only by what a player can do: select a sign and press it. No step may cause a warning.</summary>
    public class InterfaceWalkTests
    {
        private const float Patience = 10;
        private readonly List<string> _warnings = new();

        [SetUp]
        public void SetUp()
        {
            if (Mouse.current != null) InputSystem.DisableDevice(Mouse.current); // it may lie over the game and select signs
            _warnings.Clear();
            Application.logMessageReceived += KeepWarnings;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= KeepWarnings;
            if (Mouse.current != null) InputSystem.EnableDevice(Mouse.current);
            GamePause.Clear();
            Time.timeScale = 1;
            CollectionAssert.IsEmpty(_warnings);
        }

        private void KeepWarnings(string text, string stack, LogType type)
        {
            if (type != LogType.Log) _warnings.Add(text);
        }

        [UnityTest]
        public IEnumerator EveryPageOpensAndLeadsBack()
        {
            yield return Load("MainMenu");
            yield return Until(IsOpen<TitlePage>);
            foreach (var (sign, page) in new[] { ("Settings", typeof(SettingsPage)), ("Report", typeof(ReportPage)), ("Credits", typeof(CreditsPage)), ("Race", typeof(LevelPage)), ("Watch", typeof(LevelPage)), ("Versus", typeof(LevelPage)) })
            {
                yield return Press(sign);
                yield return null;
                Assert.IsInstanceOf(page, Book.Current, sign);
                Assert.IsNotNull(EventSystem.current.currentSelectedGameObject, $"{page.Name}: nothing is selected, so the keyboard does nothing");
                yield return Press("Back");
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
            yield return Press("Race");
            yield return null;
            yield return Press("Level 1");
            yield return Until(() => Object.FindAnyObjectByType<LevelInterface>() != null);
            var episode = Object.FindAnyObjectByType<EpisodeManager>();
            Assert.AreEqual(Pupils.All.Count + 1, episode.Players.Count);

            GamePause.Set(true);
            yield return Until(IsOpen<PausePage>);
            yield return Press("Continue");
            yield return Until(() => !GamePause.Paused && Book.Current == null);

            yield return Until(() => !episode.CountingDown);
            var person = episode.Players.First(player => player.Brain == BrainType.Human);
            person.Motor.transform.position = GameObject.FindWithTag("Finish").transform.position;
            yield return Until(IsOpen<ResultPage>);
            yield return Press("Next");
            yield return Until(() => SceneManager.GetActiveScene().name == SceneFlow.Levels[1] && Object.FindAnyObjectByType<LevelInterface>() != null);

            GamePause.Set(true);
            yield return Until(IsOpen<PausePage>);
            yield return Press("Menu");
            yield return Until(IsOpen<TitlePage>);
        }

        /// <summary>The mouse goes from one sign to a level and presses at once: the first sign disappears while it still moves.</summary>
        [UnityTest]
        public IEnumerator AQuickPressOnALevelLeavesNothingBehind()
        {
            yield return Load("MainMenu");
            yield return Until(IsOpen<TitlePage>);
            yield return Press("Watch");
            yield return new WaitForSecondsRealtime(0.5f); // until the first sign stands still
            QuickPress("Level 1");
            yield return Until(() => Object.FindAnyObjectByType<LevelInterface>() != null);
            yield return new WaitForSecondsRealtime(0.5f);
        }

        [UnityTest]
        public IEnumerator AQuickPressLeavesTheSignUp()
        {
            yield return Load("MainMenu");
            yield return Until(IsOpen<TitlePage>);
            yield return Press("Watch");
            yield return null;
            var sign = QuickPress("hard");
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.Greater(sign.Label.transform.position.y, Book.Current.GetComponentsInChildren<Sign>().First(other => other.name == "easy").Label.transform.position.y);
        }

        [UnityTest]
        public IEnumerator TheNextRoundCountsDownBehindTheResult()
        {
            SceneFlow.Play(GameMode.Versus, SceneFlow.Levels[0]);
            yield return Until(() => Object.FindAnyObjectByType<Countdown>() != null);
            var episode = Object.FindAnyObjectByType<EpisodeManager>();
            yield return Until(() => !episode.CountingDown);
            yield return new WaitForSeconds(1); // until "Go!" is hidden
            foreach (var player in episode.Players) player.Motor.transform.position = GameObject.FindWithTag("Finish").transform.position;
            yield return Until(() => episode.CountingDown);
            yield return Until(IsOpen<ResultPage>);
        }

        private static PageBook Book => Object.FindAnyObjectByType<PageBook>();

        private static bool IsOpen<T>() where T : Page => Book != null && Book.Current is T;

        private static IEnumerator Press(string name)
        {
            var sign = Book.Current.GetComponentsInChildren<Sign>().First(sign => sign.name == name);
            EventSystem.current.SetSelectedGameObject(sign.gameObject);
            yield return null; // nobody selects and presses in the same frame
            ExecuteEvents.Execute(sign.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
        }

        // the mouse arrives and presses in the same frame, as a tap on a touch screen does
        private static Sign QuickPress(string name)
        {
            var sign = Book.Current.GetComponentsInChildren<Sign>().First(sign => sign.name == name);
            var mouse = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
            sign.OnPointerEnter(mouse);
            sign.OnPointerClick(mouse);
            return sign;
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
