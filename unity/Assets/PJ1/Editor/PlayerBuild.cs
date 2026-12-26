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
    /// 출시 빌드는 IL2CPP (사용자 결정 2026-12-26: Mono 빌드의 관리 DLL 을 백신이 오탐, docs/defender-false-positive.md). 약 11분 걸린다.
    /// -mono 를 붙이면 이번 빌드만 Mono 로 빨리 만들고 끝나면 프로젝트 설정(IL2CPP)으로 되돌린다 (출시용 아님, 시험용).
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
            // 기본 IL2CPP (C# 을 기계어로 바꿔 관리 DLL 이 빌드에 들어가지 않음), -mono 면 이번 빌드만 Mono. 설정은 빌드 뒤 되돌린다
            var standalone = UnityEditor.Build.NamedBuildTarget.Standalone;
            var saved = PlayerSettings.GetScriptingBackend(standalone);
            var backend = args.Contains("-mono") ? ScriptingImplementation.Mono2x : ScriptingImplementation.IL2CPP;
            PlayerSettings.SetScriptingBackend(standalone, backend);
            BuildReport report;
            try { report = BuildPipeline.BuildPlayer(options); }
            finally { PlayerSettings.SetScriptingBackend(standalone, saved); }
            var summary = report.summary;
            if (summary.result == BuildResult.Succeeded) {
                MoveDebugFolders(System.IO.Path.GetFullPath(output));
                MoveSteamAppId(System.IO.Path.GetFullPath(output));
            }
            Debug.Log($"[PlayerBuild] {summary.result} ({(backend == ScriptingImplementation.IL2CPP ? "IL2CPP" : "Mono")}): {output}, 오류 {summary.totalErrors}, 경고 {summary.totalWarnings}, {summary.totalSize / (1024 * 1024)}MB, {summary.totalTime.TotalSeconds:F0}초");
            EditorApplication.Exit(summary.result == BuildResult.Succeeded ? 0 : 1);
        }

        /// <summary>개발용 steam_appid.txt 가 빌드 폴더에 있으면 빼낸다 (있으면 스팀으로 켰는지 확인하지 않게 된다).</summary>
        static void MoveSteamAppId(string exe)
        {
            string folder = System.IO.Path.GetDirectoryName(exe), file = System.IO.Path.Combine(folder, "steam_appid.txt");
            if (!System.IO.File.Exists(file)) return;
            string aside = folder + "_DoNotShip";
            System.IO.Directory.CreateDirectory(aside);
            System.IO.File.Copy(file, System.IO.Path.Combine(aside, "steam_appid.txt"), true);
            System.IO.File.Delete(file);
            Debug.Log($"[PlayerBuild] 개발용 steam_appid.txt 를 옮김: {aside}");
        }

        /// <summary>
        /// 유니티가 "배포하지 말 것" 이라고 이름 붙인 디버그 폴더를 빌드 폴더 옆 "이름_DoNotShip" 으로 옮긴다 (스팀에 올릴 폴더에는 게임만 남게).
        /// 이 도구가 전에 옮겨 둔 같은 이름의 폴더만 새것으로 바꾼다.
        /// </summary>
        static void MoveDebugFolders(string exe)
        {
            string folder = System.IO.Path.GetDirectoryName(exe), aside = folder + "_DoNotShip";
            foreach (var dir in System.IO.Directory.GetDirectories(folder))
            {
                string name = System.IO.Path.GetFileName(dir);
                if (!name.EndsWith("_DoNotShip") && !name.EndsWith("_ButDontShipItWithYourGame")) continue;
                string to = System.IO.Path.Combine(aside, name);
                System.IO.Directory.CreateDirectory(aside);
                if (System.IO.Directory.Exists(to)) System.IO.Directory.Delete(to, true);
                System.IO.Directory.Move(dir, to);
                Debug.Log($"[PlayerBuild] 배포하지 않는 폴더를 옮김: {to}");
            }
        }
    }
}
