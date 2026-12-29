using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace JumpSchool.Tests
{
    /// <summary>Keeps the project tidy without anybody having to remember the rules. The README explains them.</summary>
    public class FolderRulesTests
    {
        private const string Root = "Assets/_JumpSchool";

        // First the kind, then the purpose: every kind of file has its own shelves.
        private static readonly Dictionary<string, string[]> Shelves = new()
        {
            [".cs"] = new[] { "Scripts", "Tests" },
            [".asmdef"] = new[] { "Scripts", "Tests" },
            [".rsp"] = new[] { "Scripts", "Tests" },
            [".prefab"] = new[] { "Prefabs", "Art" },
            [".unity"] = new[] { "Scenes" },
            [".scenetemplate"] = new[] { "Scenes" },
            [".mat"] = new[] { "Art" },
            [".png"] = new[] { "Art" },
            [".ttf"] = new[] { "Art" },
            [".ogg"] = new[] { "Audio" },
            [".onnx"] = new[] { "NeuralNetworks" },
            [".json"] = new[] { "Data" },
            [".inputactions"] = new[] { "Settings" },
            [".asset"] = new[] { "Art", "Data", "Localization", "Settings" },
            [".xml"] = new[] { "Settings" },
            [".txt"] = new[] { "Art", "Audio" },
        };

        [Test]
        public void EveryFileIsOnTheShelfOfItsKind() =>
            Assert.That(Files().Where(f => !Shelves.TryGetValue(Path.GetExtension(f), out var shelves) || !shelves.Contains(FoldersOf(f).First())), Is.Empty);

        [Test]
        public void NamesHaveNoSpaces() => Assert.That(Files().Where(f => f.Contains(' ')), Is.Empty);

        [Test]
        public void NoFolderIsEmpty() =>
            Assert.That(Directory.GetDirectories(Root, "*", SearchOption.AllDirectories)
                .Where(d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).All(f => f.EndsWith(".meta"))), Is.Empty);

        /// <summary>The folder decides the layer, and the layer decides what the code may use.</summary>
        [Test]
        public void NamespacesNameTheLayer()
        {
            foreach (string file in Files().Where(f => f.EndsWith(".cs")))
            {
                string path = string.Join(".", FoldersOf(file).Where(f => f != "Scripts").Prepend("JumpSchool"));
                string actual = Regex.Match(File.ReadAllText(file), @"^namespace ([\w.]+)", RegexOptions.Multiline).Groups[1].Value;
                Assert.IsTrue((path + ".").StartsWith(actual + ".") && actual.Contains('.'), $"{file} has the namespace {actual}");
            }
        }

        private static IEnumerable<string> Files() =>
            Directory.GetFiles(Root, "*", SearchOption.AllDirectories).Select(f => f.Replace('\\', '/')).Where(f => !f.EndsWith(".meta"));

        private static string[] FoldersOf(string file) => file[(Root.Length + 1)..].Split('/')[..^1];
    }
}
