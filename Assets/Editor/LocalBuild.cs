using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Editor
{
    // Headless Windows build entry point for local Pro Keys alignment builds.
    // The stock MakeTestBuild relies on the GUI build dialog, so it can't run in batch mode.
    public static class LocalBuild
    {
        // Output path can be overridden with -buildOutput <path> on the command line.
        private const string DefaultOutput = "C:/Users/bei/YARG-Release/YARG.exe";

        public static void BuildWindows()
        {
            string output = DefaultOutput;
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-buildOutput")
                {
                    output = args[i + 1];
                }
            }

            var scenes = EditorBuildSettings.scenes
                .Where(s => s.enabled)
                .Select(s => s.path)
                .ToArray();

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None,
            };

            Debug.Log($"[LocalBuild] Building {scenes.Length} scenes to {output}");
            var report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;
            Debug.Log($"[LocalBuild] Result={summary.result} size={summary.totalSize} errors={summary.totalErrors} time={summary.totalTime}");

            EditorApplication.Exit(summary.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
