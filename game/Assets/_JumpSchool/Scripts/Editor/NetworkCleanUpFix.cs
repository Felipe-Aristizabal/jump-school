using System.IO;
using System.Linq;
using Mono.Cecil;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Compilation;

namespace JumpSchool.Editor
{
    /// <summary>
    /// ML-Agents 4.1.0 describes the inputs of a network with objects that hold no data yet. When C# throws such an object
    /// away, its finalizer reads the missing data, and the browser prints an error for each of them. The finalizer only
    /// frees memory of the graphics card, which the pupils do not use, so the finished game goes without it.
    /// </summary>
    public sealed class NetworkCleanUpFix : IPostBuildPlayerScriptDLLs
    {
        public const string Library = "Unity.ML-Agents.dll", BrokenType = "Unity.MLAgents.Inference.TensorProxy", Finalizer = "Finalize";

        public int callbackOrder => 0;

        public void OnPostBuildPlayerScriptDLLs(BuildReport report)
        {
            string library = report.GetFiles().Select(file => file.path).FirstOrDefault(path => Path.GetFileName(path) == Library);
            if (library == null) throw new BuildFailedException($"{Library} is not part of the game");
            RemoveFinalizer(library);
        }

        /// <summary>Does nothing when an earlier build has already changed the file.</summary>
        public static void RemoveFinalizer(string library)
        {
            using var folders = new DefaultAssemblyResolver();
            var unity = CompilationPipeline.GetPrecompiledAssemblyPaths(CompilationPipeline.PrecompiledAssemblySources.All);
            foreach (string folder in unity.Append(library).Select(Path.GetDirectoryName).Distinct()) folders.AddSearchDirectory(folder);
            using var assembly = AssemblyDefinition.ReadAssembly(library, new ReaderParameters { ReadWrite = true, InMemory = true, AssemblyResolver = folders });
            var type = assembly.MainModule.GetType(BrokenType) ?? throw new BuildFailedException($"{BrokenType} is gone: is this fix still needed?");
            var finalizer = type.Methods.FirstOrDefault(method => method.Name == Finalizer);
            if (finalizer == null) return;
            type.Methods.Remove(finalizer);
            assembly.Write(library);
        }
    }
}
