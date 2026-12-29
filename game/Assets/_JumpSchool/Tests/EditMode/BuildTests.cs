using System.IO;
using System.Linq;
using JumpSchool.Editor;
using Mono.Cecil;
using NUnit.Framework;

namespace JumpSchool.Tests
{
    public class BuildTests
    {
        private string copy;

        [SetUp]
        public void CopyTheLibrary()
        {
            copy = Path.Combine(Path.GetTempPath(), $"JumpSchool_{NetworkCleanUpFix.Library}");
            File.Copy(Path.Combine("Library/ScriptAssemblies", NetworkCleanUpFix.Library), copy, overwrite: true);
        }

        [TearDown]
        public void DeleteTheCopy() => File.Delete(copy);

        [Test]
        public void TheFinishedGameHasNoBrokenCleanUpCode()
        {
            Assert.That(HasFinalizer(), Is.True, "ML-Agents repaired it: NetworkCleanUpFix can go");
            NetworkCleanUpFix.RemoveFinalizer(copy);
            Assert.That(HasFinalizer(), Is.False);
            Assert.DoesNotThrow(() => NetworkCleanUpFix.RemoveFinalizer(copy), "a second build finds the file already changed");
        }

        private bool HasFinalizer()
        {
            using var library = AssemblyDefinition.ReadAssembly(copy);
            return library.MainModule.GetType(NetworkCleanUpFix.BrokenType).Methods.Any(method => method.Name == NetworkCleanUpFix.Finalizer);
        }
    }
}
