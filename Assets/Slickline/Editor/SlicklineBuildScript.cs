using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Slickline.EditorTools
{
	/// <summary>
	/// Windows player build, scripted so the handoff build is reproducible.
	///
	/// Menu: Slickline / Build / Windows 64-bit
	/// Batch: -executeMethod Slickline.EditorTools.SlicklineBuildScript.BuildWindows
	/// Output: &lt;project&gt;/Build/Windows/Slickline.exe
	/// </summary>
	public static class SlicklineBuildScript
	{
		private const string OutputDirectory = "Build/Windows";
		private const string ExecutableName = "Slickline.exe";

		[MenuItem("Slickline/Build/Windows 64-bit")]
		public static void BuildWindows()
		{
			string projectRoot = Directory.GetParent(Application.dataPath).FullName;
			string outputPath = Path.Combine(projectRoot, OutputDirectory, ExecutableName);
			Directory.CreateDirectory(Path.GetDirectoryName(outputPath));

			BuildPlayerOptions options = new BuildPlayerOptions
			{
				scenes = new[] { SlicklineSceneBuilder.ScenePath },
				locationPathName = outputPath,
				target = BuildTarget.StandaloneWindows64,
				options = BuildOptions.None
			};

			BuildReport report = BuildPipeline.BuildPlayer(options);
			BuildSummary summary = report.summary;

			if (summary.result == BuildResult.Succeeded)
			{
				Debug.Log($"[Slickline] Build succeeded: {outputPath} " +
				          $"({summary.totalSize / (1024 * 1024)} MB, {summary.totalTime.TotalSeconds:F0}s)");
			}
			else
			{
				Debug.LogError($"[Slickline] Build {summary.result} with {summary.totalErrors} error(s).");
			}
		}
	}
}
