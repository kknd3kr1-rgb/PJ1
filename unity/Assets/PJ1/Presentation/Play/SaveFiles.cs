using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 저장 파일 (설계 13-8): 이름 붙인 칸 여러 개(ESC 옵션창)와 5분마다 자동 저장 1칸. 첫 화면 "이어하기" 는 그중 가장 나중 것, "불러오기" 는 고른 것을 연다.
    /// 파일 내용은 <see cref="SaveGame"/> 이, 목록에 보일 머리글은 <see cref="SaveInfo"/> 가 만들고 여기서는 읽고 쓰기만 한다.
    /// </summary>
    public static class SaveFiles
    {
        public const float AutoSaveSeconds = 300f;

        static string Folder => Path.Combine(SaveFolder.Player, "Saves");
        const string AutoName = "auto.pj1";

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
        public static void SaveAuto(PlaySession session) => Save(session, Path.Combine(Folder, AutoName), "", auto: true);

        /// <summary>
        /// 비상 저장 (<see cref="CrashLog"/>): 판 중 처음 오류가 났을 때 한 번. 오류 직후 상태가 어긋났을 수 있어 자동 저장 칸은 덮지 않고 따로 둔다.
        /// 가장 나중 저장이므로 첫 화면 "이어하기" 가 먼저 열고, 그것이 안 열리면 그다음 저장을 연다.
        /// </summary>
        public static void SaveEmergency(PlaySession session) => Save(session, Path.Combine(Folder, EmergencyName), Lang.T("비상 저장"), auto: false);
        const string EmergencyName = "emergency.pj1";

        /// <summary>새 칸에 저장하고 그 파일 경로를 돌려준다.</summary>
        public static string SaveNew(PlaySession session, string name)
        {
            string path = Path.Combine(Folder, $"save_{DateTime.Now:yyyyMMdd_HHmmss_fff}.pj1");
            Save(session, path, name, auto: false);
            return path;
        }

        /// <summary>있던 칸에 덮어쓴다 (이름은 그대로).</summary>
        public static void SaveOver(PlaySession session, SaveEntry slot) => Save(session, slot.Path, slot.Title, auto: false);

        static void Save(PlaySession session, string path, string name, bool auto)
        {
            byte[] raw;
            SaveInfo info;
            try
            {
                raw = SaveGame.Capture(session);
                info = SaveInfo.Of(session, name, auto);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                _lastResult = Lang.T("저장하지 못했습니다: ") + e.Message;
                return;
            }
            double captureMs = SaveGame.LastCaptureMs, flowMs = SaveGame.LastFlowMs;
            string kind = auto ? "자동" : "직접";
            _lastResult = Lang.T("저장하는 중…");
            lock (Gate)
                _writing = _writing.ContinueWith(_ =>
                {
                    try
                    {
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        var data = info.Wrap(SaveGame.Pack(raw));
                        long packMs = watch.ElapsedMilliseconds;
                        WriteSafely(path, data);
                        Debug.Log($"[저장] {kind} 저장: 멈춤 {captureMs:F0}ms (흐름장 {flowMs:F0}ms), 뒤에서 압축 {packMs}ms·쓰기 {watch.ElapsedMilliseconds - packMs}ms, {data.Length / 1024} KB ({path})");
                        _lastResult = Lang.T("저장했습니다");
                    }
                    catch (Exception e)
                    {
                        Debug.LogException(e);
                        _lastResult = Lang.T("저장하지 못했습니다: ") + e.Message;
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

        /// <summary>저장 목록 (최근 것이 위). 파일마다 앞의 머리글만 읽는다.</summary>
        public static List<SaveEntry> List() => List(Folder);

        public static List<SaveEntry> List(string folder)
        {
            var items = new List<SaveEntry>();
            if (!Directory.Exists(folder)) return items;
            foreach (string path in Directory.GetFiles(folder, "*.pj1"))
                try
                {
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    items.Add(new SaveEntry { Path = path, Auto = Path.GetFileName(path) == AutoName, Emergency = Path.GetFileName(path) == EmergencyName, Info = SaveInfo.Read(stream, File.GetLastWriteTimeUtc(path)) });
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    Debug.LogWarning($"[저장] {Path.GetFileName(path)} 을 읽지 못함: {e.Message}");
                }
            return SaveList.Sorted(items);
        }

        /// <summary>칸을 지운다. 못 지우면 까닭, 지웠으면 null.</summary>
        public static string Delete(SaveEntry slot)
        {
            try
            {
                WaitForWrites();   // 쓰던 저장이 지운 뒤에 되살리지 않게
                File.Delete(slot.Path);
                return null;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return Lang.T("지우지 못했습니다: ") + e.Message;
            }
        }

        /// <summary>칸의 이름을 바꾼다 (머리글만 새로 쓰고 판 내용과 저장한 날짜는 그대로). 못 바꾸면 까닭, 바꿨으면 null.</summary>
        public static string Rename(SaveEntry slot, string name)
        {
            try
            {
                WaitForWrites();
                var file = File.ReadAllBytes(slot.Path);
                var info = SaveInfo.Read(new MemoryStream(file), File.GetLastWriteTimeUtc(slot.Path));
                info.Name = name;
                WriteSafely(slot.Path, info.Wrap(SaveInfo.Unwrap(file)));
                return null;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return Lang.T("이름을 바꾸지 못했습니다: ") + e.Message;
            }
        }

        /// <summary>이어할 저장의 설명 (열 수 있는 저장이 없으면 null).</summary>
        public static string Describe(IEnumerable<SaveEntry> items)
        {
            var e = items.FirstOrDefault(x => x.Problem == null);
            return e == null ? null : $"{e.Title} · {SaveList.Date(e.Info.SavedAtUtc.ToLocalTime(), DateTime.Now)}";
        }

        /// <summary>고른 저장을 연다. 안 되면 null 과 이유.</summary>
        public static PlaySession Load(SaveEntry slot, out string error)
        {
            try
            {
                error = null;
                var session = SaveGame.Load(SaveInfo.Unwrap(File.ReadAllBytes(slot.Path)));
                session.Terrain = slot.Info.Terrain;   // 지형 성격은 머리글에만 있다: 이어서 다시 저장해도 남게
                return session;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[저장] {Path.GetFileName(slot.Path)} 을 열지 못함: {e}");
                error = Lang.T("저장한 게임을 열 수 없습니다: ") + e.Message;
                return null;
            }
        }

        /// <summary>열 수 있는 가장 나중 저장을 연다. 그것이 깨졌으면 그다음 것. 모두 안 되면 null 과 이유.</summary>
        public static PlaySession LoadNewest(out string error)
        {
            error = null;
            foreach (var slot in List().Where(e => e.Problem == null))
            {
                var session = Load(slot, out string why);
                if (session != null) return session;
                error ??= why;
            }
            error ??= Lang.T("열 수 있는 저장이 없습니다");
            return null;
        }
    }
}
