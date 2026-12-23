using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 저장 파일 두 칸 (설계 13-8): 직접 저장(ESC 옵션창)과 5분마다 자동 저장. 첫 화면 "이어하기" 는 둘 중 나중 것을 연다.
    /// 파일 내용은 <see cref="SaveGame"/> 이 만들고 여기서는 읽고 쓰기만 한다.
    /// </summary>
    public static class SaveFiles
    {
        public const float AutoSaveSeconds = 300f;

        static string Folder => Path.Combine(Application.persistentDataPath, "Saves");
        static string PathOf(bool auto) => Path.Combine(Folder, auto ? "auto.pj1" : "manual.pj1");

        /// <summary>자동 저장을 하는지 (batchmode 테스트·캡처가 사용자의 저장을 덮어쓰지 않게).</summary>
        public static bool AutoSaveOn => !Application.isBatchMode && !CaptureMode.Requested;

        /// <summary>마지막 저장의 결과 글 (화면 표시용). 쓰는 중이면 "저장하는 중…".</summary>
        public static string LastResult => _lastResult;
        static volatile string _lastResult;

        /// <summary>저장 파일을 쓰는 중인지 (다른 스레드에서 압축·쓰기).</summary>
        public static bool Writing => !_writing.IsCompleted;

        static Task _writing = Task.CompletedTask;
        static readonly object Gate = new object();

        /// <summary>
        /// 저장한다. 판의 상태만 지금 옮기고(게임이 잠깐 멈추는 부분), 압축과 파일 쓰기는 다른 스레드에서 한다.
        /// 결과는 <see cref="LastResult"/>. 저장이 겹치면 앞 저장을 다 쓴 뒤 차례로 쓴다.
        /// </summary>
        public static void Save(PlaySession session, bool auto)
        {
            byte[] raw;
            try
            {
                raw = SaveGame.Capture(session);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                _lastResult = "저장하지 못했습니다: " + e.Message;
                return;
            }
            double captureMs = SaveGame.LastCaptureMs, flowMs = SaveGame.LastFlowMs;
            string path = PathOf(auto), kind = auto ? "자동" : "직접";
            _lastResult = "저장하는 중…";
            lock (Gate)
                _writing = _writing.ContinueWith(_ =>
                {
                    try
                    {
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        var data = SaveGame.Pack(raw);
                        long packMs = watch.ElapsedMilliseconds;
                        WriteSafely(path, data);
                        Debug.Log($"[저장] {kind} 저장: 멈춤 {captureMs:F0}ms (흐름장 {flowMs:F0}ms), 뒤에서 압축 {packMs}ms·쓰기 {watch.ElapsedMilliseconds - packMs}ms, {data.Length / 1024} KB ({path})");
                        _lastResult = "저장했습니다";
                    }
                    catch (Exception e)
                    {
                        Debug.LogException(e);
                        _lastResult = "저장하지 못했습니다: " + e.Message;
                    }
                }, TaskScheduler.Default);
        }

        /// <summary>쓰는 중인 저장을 끝까지 기다린다 (테스트·종료용).</summary>
        public static void WaitForWrites() => _writing.Wait();

        /// <summary>게임을 끌 때 쓰던 저장 파일을 끝까지 쓴다 (반쯤 쓴 파일이 남지 않게).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void WaitOnQuit()
        {
            Application.quitting -= WaitForWrites;
            Application.quitting += WaitForWrites;
        }

        /// <summary>옆에 다 쓴 뒤 바꿔치기한다 (쓰다가 꺼져도 옛 저장이 남는다).</summary>
        public static void WriteSafely(string path, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            File.WriteAllBytes(temp, data);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }

        static FileInfo[] NewestFirst()
            => new[] { PathOf(false), PathOf(true) }.Select(p => new FileInfo(p)).Where(f => f.Exists).OrderByDescending(f => f.LastWriteTimeUtc).ToArray();

        /// <summary>이어할 저장의 설명 (없으면 null).</summary>
        public static string Describe()
        {
            var file = NewestFirst().FirstOrDefault();
            return file == null ? null : $"{(file.FullName == new FileInfo(PathOf(true)).FullName ? "자동 저장" : "저장")} {file.LastWriteTime:M월 d일 HH:mm}";
        }

        /// <summary>가장 나중 저장을 연다. 그것이 깨졌으면 다른 칸을 연다. 모두 안 되면 null 과 이유.</summary>
        public static PlaySession LoadNewest(out string error)
        {
            error = "저장한 게임이 없습니다";
            bool first = true;
            foreach (var file in NewestFirst())
                try
                {
                    return SaveGame.Load(File.ReadAllBytes(file.FullName));
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[저장] {file.Name} 을 열지 못함: {e}");
                    if (first) error = "저장한 게임을 열 수 없습니다: " + e.Message;
                    first = false;
                }
            return null;
        }
    }
}
