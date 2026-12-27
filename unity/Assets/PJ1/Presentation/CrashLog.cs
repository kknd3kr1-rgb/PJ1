using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 오류 기록·안전 저장 (출시 전 품질, 2026-12-27 사용자 결정).
    /// ① 처리 안 된 예외가 나면 저장 폴더의 Logs 에 오류 기록 파일을 남긴다 (실행마다 한 파일, 최근 <see cref="KeepFiles"/>개만 둔다).
    /// ② 판 중에 처음 예외가 나면 비상 저장을 한 번 부탁한다 (<see cref="TakeEmergencyRequest"/>, 자동 저장 칸은 덮지 않는다).
    /// ③ 실행 중 표시 파일을 두고 정상 종료 때 지운다. 다음 실행 때 표시가 남아 있으면 지난번이 비정상 종료된 것으로 본다 (<see cref="PreviousRunCrashed"/>).
    /// 기록에는 사용자 이름이 든 경로를 남기지 않는다 (<see cref="Scrub"/>). batchmode(시험·측정)와 캡처 실행에서는 아무것도 하지 않는다.
    /// </summary>
    public static class CrashLog
    {
        /// <summary>남겨 둘 오류 기록 파일 수.</summary>
        public const int KeepFiles = 5;
        /// <summary>한 실행에서 적을 오류 수 (같은 오류가 매 프레임 나도 파일이 커지지 않게).</summary>
        public const int MaxEntries = 50;
        public const string FolderName = "Logs";
        public const string RunningMarker = "running.txt";
        public const string FilePrefix = "error_";

        /// <summary>지난 실행이 정상 종료되지 않았는지 (실행 중 표시가 남아 있었음).</summary>
        public static bool PreviousRunCrashed { get; private set; }

        /// <summary>이번 실행의 오류 기록 파일 (아직 오류가 없으면 null).</summary>
        public static string CurrentFile { get; private set; }

        static string _root, _profile, _user, _fileName;
        static int _entries;
        static bool _emergencyAsked, _emergencyPending, _writing;
        static readonly object Gate = new object();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Install()
        {
            Application.logMessageReceivedThreaded -= OnLog;
            Application.quitting -= OnQuit;
            if (Application.isBatchMode || CaptureMode.Requested) return;
            try
            {
                _root = SaveFolder.Root;
                _profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                _user = Environment.UserName;
                _fileName = $"{FilePrefix}{DateTime.Now:yyyyMMdd_HHmmss}.txt";
                PreviousRunCrashed = BeginRun(_root);
            }
            catch (Exception e) { Debug.LogWarning($"[오류 기록] 준비하지 못함: {e.Message}"); return; }
            Application.logMessageReceivedThreaded += OnLog;
            Application.quitting += OnQuit;
            if (PreviousRunCrashed) Debug.Log("[오류 기록] 지난 실행이 정상 종료되지 않음");
        }

        static void OnQuit() => EndRun(_root);

        static void OnLog(string message, string stack, LogType type)
        {
            if (type != LogType.Exception) return;
            lock (Gate)
            {
                if (_writing || _entries >= MaxEntries) return;   // 기록을 쓰다 난 오류로 다시 들어오지 않게
                _writing = true;
                try
                {
                    _entries++;
                    CurrentFile = Append(Path.Combine(_root, FolderName), _fileName, Entry(DateTime.Now, message, stack), Header(), _profile, _user);
                    if (_entries == 1) Prune(Path.Combine(_root, FolderName), KeepFiles);
                }
                catch { /* 기록을 못 남겨도 게임은 그대로 */ }
                finally { _writing = false; }
                if (!_emergencyAsked) { _emergencyAsked = true; _emergencyPending = true; }
            }
        }

        /// <summary>비상 저장을 할 차례인지 (판을 도는 쪽이 메인 스레드에서 한 번 묻고, true 면 저장한다). 한 실행에 한 번만 true.</summary>
        public static bool TakeEmergencyRequest()
        {
            lock (Gate)
            {
                if (!_emergencyPending) return false;
                _emergencyPending = false;
                return true;
            }
        }

        // ── 아래는 유니티 없이 시험할 수 있는 부분 ────────────────────────────

        /// <summary>실행 중 표시를 남기고, 지난 실행의 표시가 남아 있었는지 돌려준다.</summary>
        public static bool BeginRun(string root)
        {
            Directory.CreateDirectory(root);
            string marker = Path.Combine(root, RunningMarker);
            bool crashed = File.Exists(marker);
            File.WriteAllText(marker, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            return crashed;
        }

        /// <summary>정상 종료: 실행 중 표시를 지운다.</summary>
        public static void EndRun(string root)
        {
            if (root == null) return;
            try { File.Delete(Path.Combine(root, RunningMarker)); } catch { }
        }

        /// <summary>기록 한 줄 묶음을 파일 끝에 더한다 (파일이 새로 생기면 머리글부터). 쓴 파일 경로.</summary>
        public static string Append(string folder, string fileName, string entry, string header, string profile, string user)
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, fileName);
            string text = (File.Exists(path) ? "" : header + "\n") + entry + "\n";
            File.AppendAllText(path, Scrub(text, profile, user), Encoding.UTF8);
            return path;
        }

        /// <summary>오래된 오류 기록을 지우고 최근 keep 개만 둔다. 지운 수.</summary>
        public static int Prune(string folder, int keep)
        {
            if (!Directory.Exists(folder)) return 0;
            var old = Directory.GetFiles(folder, FilePrefix + "*.txt").OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Skip(keep).ToList();
            int n = 0;
            foreach (var f in old)
                try { File.Delete(f); n++; } catch { }
            return n;
        }

        /// <summary>사용자 폴더 경로와 사용자 이름을 지운다 (슬래시 방향·대소문자가 달라도).</summary>
        public static string Scrub(string text, string profile, string user)
        {
            if (string.IsNullOrEmpty(text)) return text;
            if (!string.IsNullOrEmpty(profile))
                foreach (var p in new[] { profile, profile.Replace('\\', '/'), profile.Replace('/', '\\') }.Distinct())
                    text = Replace(text, p, "<사용자 폴더>");
            if (!string.IsNullOrEmpty(user) && user.Length >= 2) text = Replace(text, user, "<사용자>");
            return text;
        }

        static string Replace(string text, string find, string with)
        {
            var sb = new StringBuilder();
            int at = 0;
            while (true)
            {
                int i = text.IndexOf(find, at, StringComparison.OrdinalIgnoreCase);
                if (i < 0) break;
                sb.Append(text, at, i - at).Append(with);
                at = i + find.Length;
            }
            return at == 0 ? text : sb.Append(text, at, text.Length - at).ToString();
        }

        public static string Entry(DateTime when, string message, string stack)
            => $"[{when:HH:mm:ss}] {message}\n{(stack ?? "").TrimEnd()}\n";

        static string Header()
            => $"PJ1 오류 기록\n게임 {Application.version} · Unity {Application.unityVersion} · {SystemInfo.operatingSystem} · {SystemInfo.graphicsDeviceName} · 메모리 {SystemInfo.systemMemorySize}MB\n시작 {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n";
    }
}
