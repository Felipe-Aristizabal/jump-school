using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace RLPlatform.Editor
{
    /// <summary>
    /// Batch-mode builds for targets without a Unity command-line flag (run by Training/scripts/build.py):
    ///   Unity -batchmode -quit -buildTarget WebGL -executeMethod RLPlatform.Editor.BuildPlayer.Web -buildPath Builds/Web
    /// Scenes come from Build Settings.
    /// </summary>
    public static class BuildPlayer
    {
        public static void Web()
        {
            // Gzip + decompression fallback: loads from any static host (itch.io, a local server) without Content-Encoding headers.
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = true;

            // PerfProbe reads FrameTimingManager. The setting is cross-platform and persists in ProjectSettings.asset,
            // so it is on only for this build and put back afterwards (desktop and training builds never see it).
            bool frameTimingBefore = PlayerSettings.enableFrameTimingStats;
            PlayerSettings.enableFrameTimingStats = true;
            try { Build(BuildTarget.WebGL); }
            finally { PlayerSettings.enableFrameTimingStats = frameTimingBefore; }
        }

        private static void Build(BuildTarget target)
        {
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                locationPathName = Arg("-buildPath"),
                target = target,
            });
            var s = report.summary;
            Debug.Log($"[build] {target} {s.result}: {s.totalSize / 1e6:F1} MB, {s.totalErrors} errors, {s.totalTime.TotalSeconds:F0}s -> {s.outputPath}");
            if (s.result != BuildResult.Succeeded) EditorApplication.Exit(1);
        }

        private static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            if (i < 0 || i + 1 >= args.Length) throw new ArgumentException($"missing {name} <path>");
            return args[i + 1];
        }
    }
}
