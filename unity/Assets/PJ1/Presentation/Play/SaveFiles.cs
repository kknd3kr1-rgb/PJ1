using System;
using System.IO;
using System.Linq;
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

        /// <summary>저장한다. 화면에 보일 결과 글을 돌려준다.</summary>
        public static string Save(PlaySession session, bool auto)
        {
            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                WriteSafely(PathOf(auto), SaveGame.Save(session));
                Debug.Log($"[저장] {(auto ? "자동" : "직접")} 저장 {watch.ElapsedMilliseconds}ms ({PathOf(auto)})");
                return "저장했습니다";
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return "저장하지 못했습니다: " + e.Message;
            }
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
