using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using JumpSchool.Model;
using JumpSchool.View;
using JumpSchool.View.Interface;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization.Tables;

namespace JumpSchool.Tests
{
    /// <summary>The rules of DESIGN.md that a computer can check.</summary>
    public class InterfaceTests
    {
        private const string Root = "Assets/_JumpSchool/", Pages = Root + "Prefabs/Interface/Pages/";
        private static readonly int[] TextSizes = { 60, 120, 180, 240 };

        private static IEnumerable<GameObject> Prefabs() =>
            AssetDatabase.FindAssets("t:Prefab", new[] { Root + "Prefabs" }).Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadAssetAtPath<GameObject>);

        private static IEnumerable<GameObject> InterfacePrefabs() => Prefabs().Where(prefab => prefab.transform is RectTransform);

        private static string PathOf(Component part) => part.transform.root.name + ": " + AnimationUtility.CalculateTransformPath(part.transform, part.transform.root);

        private static StringTable Table(string language) => (StringTable)LocalizationEditorSettings.GetStringTableCollection("Interface").GetTable(language);

        [Test]
        public void EveryTextExistsInBothLanguages()
        {
            foreach (var entry in LocalizationEditorSettings.GetStringTableCollection("Interface").SharedData.Entries)
                foreach (string language in new[] { "en", "es" })
                    Assert.IsNotEmpty(Table(language).GetEntry(entry.Id)?.Value ?? "", $"{entry.Key} in {language}");
        }

        [Test]
        public void BothLanguagesFillInTheSameValues()
        {
            static string Values(string text) => string.Join(" ", Regex.Matches(text, @"\{\d\}").Select(match => match.Value).OrderBy(value => value));
            foreach (var entry in LocalizationEditorSettings.GetStringTableCollection("Interface").SharedData.Entries)
                Assert.AreEqual(Values(Table("en").GetEntry(entry.Id).Value), Values(Table("es").GetEntry(entry.Id).Value), entry.Key);
        }

        [Test]
        public void EveryLabelHasAKeyOfTheTable()
        {
            foreach (var label in InterfacePrefabs().SelectMany(prefab => prefab.GetComponentsInChildren<Label>(true)))
            {
                string key = new SerializedObject(label).FindProperty("_key").stringValue;
                if (key != "") Assert.IsNotNull(Table("en").GetEntry(key), $"{key} of {PathOf(label)}");
            }
        }

        /// <summary>The code asks for these by name, so nothing else would notice that one is missing.</summary>
        [Test]
        public void EveryTextThatTheCodeAsksForExists()
        {
            var keys = Pupils.All.Append("you").Select(id => "name." + id)
                .Concat(Pupils.All.Select(id => "story." + id))
                .Concat(System.Enum.GetNames(typeof(GameMode)).Where(mode => mode != nameof(GameMode.Study)).SelectMany(mode => new[] { "mode." + mode.ToLowerInvariant(), "hint." + mode.ToLowerInvariant() }))
                .Concat(Enumerable.Range(1, Pupils.All.Count + 1).Select(place => "place." + place)).ToList();
            foreach (string file in Directory.GetFiles(Root + "Scripts/View/Interface", "*.cs", SearchOption.AllDirectories))
                keys.AddRange(Regex.Matches(File.ReadAllText(file), @"(?:Show|Get)\((?:[^""()]*\? )?""([a-z.]+)""(?: : ""([a-z.]+)"")?").SelectMany(match => match.Groups.Skip(1)).Where(group => group.Success).Select(group => group.Value));
            foreach (string key in keys.Where(key => !key.EndsWith("."))) Assert.IsNotNull(Table("en").GetEntry(key), key);
        }

        [Test]
        public void PositionsAndSizesAreStepsOfFour()
        {
            var wrong = InterfacePrefabs().SelectMany(prefab => prefab.GetComponentsInChildren<RectTransform>(true)).Where(rect => rect.parent != null)
                .Where(rect => new[] { rect.offsetMin.x, rect.offsetMin.y, rect.offsetMax.x, rect.offsetMax.y }.Any(value => Mathf.Abs(value - Mathf.Round(value / 4) * 4) > 0.01f))
                .Select(rect => $"{PathOf(rect)} {rect.offsetMin} {rect.offsetMax}").ToList();
            Assert.IsEmpty(wrong, string.Join("\n", wrong));
        }

        [Test]
        public void TextsUseTheFontOfTheGameInFourSizes()
        {
            foreach (var text in InterfacePrefabs().SelectMany(prefab => prefab.GetComponentsInChildren<TMP_Text>(true)))
            {
                Assert.AreEqual("Jersey15", text.font.name, PathOf(text));
                Assert.Contains((int)text.fontSize, TextSizes, PathOf(text));
            }
        }

        [Test]
        public void TheFontHasEveryLetterThatIsUsed()
        {
            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(Root + "Art/Fonts/Jersey15/Jersey15.asset");
            var texts = InterfacePrefabs().SelectMany(prefab => prefab.GetComponentsInChildren<TMP_Text>(true)).Select(text => text.text)
                .Concat(Table("en").Values.Select(entry => entry.Value)).Concat(Table("es").Values.Select(entry => entry.Value));
            string missing = new(texts.SelectMany(text => text).Distinct().Where(letter => letter != '\n' && !font.HasCharacter(letter)).ToArray());
            Assert.IsEmpty(missing);
        }

        [Test]
        public void NoPrefabHasAMissingScript()
        {
            foreach (var part in Prefabs().SelectMany(prefab => prefab.GetComponentsInChildren<Transform>(true)))
                Assert.Zero(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(part.gameObject), PathOf(part));
        }

        [Test]
        public void NoFieldOfThePagesIsEmpty()
        {
            foreach (var script in InterfacePrefabs().SelectMany(prefab => prefab.GetComponentsInChildren<MonoBehaviour>(true)).Where(script => script.GetType().Namespace?.StartsWith("JumpSchool") == true))
            {
                var property = new SerializedObject(script).GetIterator();
                while (property.NextVisible(true))
                {
                    if (property.propertyType != SerializedPropertyType.ObjectReference || property.objectReferenceValue != null) continue;
                    string field = $"{script.GetType().Name}.{property.name}";
                    if (!property.propertyPath.StartsWith("_") || Optional.Contains(field)) continue;
                    // Links between pages are made where the pages come together, in the menu.
                    if (property.name.EndsWith("Page") && script.transform.root.GetComponent<PageBook>() == null) continue;
                    Assert.Fail($"{field} of {PathOf(script)}");
                }
            }
        }

        private static readonly HashSet<string> Optional = new() { "Sign._wood", "Sign._woodRest", "Sign._woodChosen", "Tower._sign", "Page._back", "TitlePage._back", "PausePage._back", "ResultPage._back", "PageBook._first" };

        [Test]
        public void EveryPlayerHasItsOwnCharacter()
        {
            var cast = AssetDatabase.LoadAssetAtPath<Cast>(Root + "Data/Players/Cast.asset");
            CollectionAssert.AreEqual(Pupils.All, cast.Pupils.Select(look => look.Id));
            var pictures = cast.Pupils.Append(cast.You).SelectMany(look => new[] { look.Idle, look.Step }).ToList();
            CollectionAssert.AllItemsAreNotNull(pictures);
            CollectionAssert.AllItemsAreUnique(pictures);
        }

        /// <summary>Everything that others made is thanked in the game too.</summary>
        [Test]
        public void TheCreditsNameEveryEntryOfTheNotices()
        {
            string credits = string.Join(" ", AssetDatabase.LoadAssetAtPath<GameObject>(Pages + "CreditsPage.prefab").GetComponentsInChildren<TMP_Text>(true).Select(text => text.text));
            var entries = Regex.Matches(File.ReadAllText("../THIRD_PARTY_NOTICES.md"), @"^## (.+?) \((.+?)\)\s*$", RegexOptions.Multiline);
            Assert.Greater(entries.Count, 5);
            foreach (Match entry in entries)
                foreach (string name in entry.Groups[1].Value.Split(", ").Append(entry.Groups[2].Value))
                    StringAssert.Contains(name, credits);
        }
    }
}
