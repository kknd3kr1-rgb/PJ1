using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using Debug = UnityEngine.Debug;

namespace PJ1.EditorTools
{
    /// <summary>
    /// Windows 플레이어 빌드 (실행은 하지 않음).
    /// 실행: Unity.exe -batchmode -nographics -projectPath unity -executeMethod PJ1.EditorTools.PlayerBuild.Windows -logFile 로그 -- -out 폴더/PJ1.exe
    /// 결과는 로그의 "[PlayerBuild]" 줄. 성공하면 0, 실패하면 1 로 끝난다.
    /// </summary>
    public static class PlayerBuild
    {
        public static void Windows()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-out");
            string output = i >= 0 && i + 1 < args.Length ? args[i + 1] : "Builds/Windows/PJ1.exe";

            var options = new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;
            Debug.Log($"[PlayerBuild] {summary.result}: {output}, 오류 {summary.totalErrors}, 경고 {summary.totalWarnings}, {summary.totalSize / (1024 * 1024)}MB, {summary.totalTime.TotalSeconds:F0}초");
            EditorApplication.Exit(summary.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
