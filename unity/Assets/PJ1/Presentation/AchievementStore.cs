using System;
using System.Collections.Generic;
using System.IO;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 도전과제 기록 파일 (저장 폴더, 판 저장과 따로). 바뀔 때마다 바로 저장한다.
    /// 스팀에 연결되면 계정마다 achievements-계정번호.json, 스팀이 없으면 achievements.json (기획·밸런스 결정 2026-12-26).
    /// 화면은 <see cref="Record"/> 만 읽는다.
    /// </summary>
    public static class AchievementStore
    {
        public const string FileName = "achievements.json";

        private static AchievementRecord _record;
        private static ulong _account;   // 0 = 스팀 없음

        /// <summary>플레이어의 기록. 처음 읽을 때 파일에서 불러오고, 그 뒤로 늘 같은 객체다. batchmode(자동 시험)에서는 파일을 읽지도 쓰지도 않는다.
        /// 스팀 연결(BeforeSceneLoad)이 <see cref="UseAccount"/> 를 먼저 부르게, AfterSceneLoad 이후에만 읽는다.</summary>
        public static AchievementRecord Record
        {
            get
            {
                if (_record != null) return _record;
                if (Application.isBatchMode) return _record = new AchievementRecord();
                return _record = OpenFor(SaveFolder.Player, _account);
            }
        }

        /// <summary>이 스팀 계정의 기록을 쓴다. <see cref="Record"/> 를 처음 읽기 전에 한 번 부른다. 이미 읽었으면 바꾸지 않고 경고만 남긴다.</summary>
        public static void UseAccount(ulong steamId)
        {
            if (steamId == 0 || steamId == _account) return;
            if (_record != null)
            {
                Debug.LogWarning("[도전과제] 기록을 이미 읽어 스팀 계정 기록으로 바꾸지 못함");
                return;
            }
            _account = steamId;
        }

        /// <summary>
        /// 계정의 기록을 연다 (0 이면 스팀 없는 기록). 이 폴더의 첫 계정이면 스팀 없이 쌓은 기록을 복사해 온다 (원본은 남긴다).
        /// 복사하지 못하면 이번 실행에서는 쓰지 않는다: 빈 계정 파일이 생기면 다음 실행 때 가져올 수 없다.
        /// </summary>
        public static AchievementRecord OpenFor(string folder, ulong steamId)
        {
            string plain = Path.Combine(folder, FileName);
            if (steamId == 0) return Open(plain);
            string path = Path.Combine(folder, $"achievements-{steamId}.json");
            try
            {
                if (!File.Exists(path) && File.Exists(plain) && Directory.GetFiles(folder, "achievements-*.json").Length == 0)
                {
                    string temp = path + ".tmp";
                    File.Copy(plain, temp, true);
                    File.Move(temp, path);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[도전과제] 스팀 없이 쌓은 기록을 가져오지 못함, 이번 실행에서는 저장하지 않음: {e.Message}");
                return new AchievementRecord();
            }
            return Open(path);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Clear()
        {
            _record = null;
            _account = 0;
        }

        /// <summary>
        /// 파일을 읽고, 바뀌면 그 파일에 쓰게 이어 둔다. 망가진 파일은 옆에 .bad 로 남기고 새로 시작한다.
        /// 남기지도 못하면 이번 실행에서는 쓰지 않는다 (읽지 못한 기록을 빈 기록으로 덮지 않게).
        /// </summary>
        public static AchievementRecord Open(string path)
        {
            var record = new AchievementRecord();
            bool write = true;
            try
            {
                if (File.Exists(path)) FromJson(File.ReadAllText(path), record);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[도전과제] 기록을 읽지 못함: {e.Message}");
                record = new AchievementRecord();
                try { File.Copy(path, path + ".bad", true); }
                catch (Exception e2)
                {
                    write = false;
                    Debug.LogWarning($"[도전과제] 이번 실행에서는 기록을 저장하지 않음: {e2.Message}");
                }
            }
            if (write)
            {
                var target = record;
                record.Changed += () => Write(path, target);
            }
            return record;
        }

        /// <summary>옆에 다 쓴 뒤 바꾼다 (쓰다 꺼져도 기록이 반쯤 남지 않게).</summary>
        private static void Write(string path, AchievementRecord record)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temp = path + ".tmp";
                File.WriteAllText(temp, ToJson(record));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch (Exception e) { Debug.LogWarning($"[도전과제] 저장 실패 (다음에 바뀔 때 다시 씀): {e.Message}"); }
        }

        // ── JSON ────────────────────────────────────────

        [Serializable] private sealed class Entry { public string Key; public int Value; }
        [Serializable] private sealed class FileData { public List<string> Unlocked = new(); public List<Entry> Progress = new(); }

        public static string ToJson(AchievementRecord record)
        {
            var data = new FileData();
            data.Unlocked.AddRange(record.UnlockedKeys);
            data.Unlocked.Sort(StringComparer.Ordinal);
            foreach (var p in record.ProgressValues) data.Progress.Add(new Entry { Key = p.Key, Value = p.Value });
            return JsonUtility.ToJson(data, true);
        }

        /// <summary>JSON 을 기록에 넣는다. 내용이 없거나 읽을 수 없으면 예외.</summary>
        public static void FromJson(string json, AchievementRecord record)
        {
            var data = JsonUtility.FromJson<FileData>(json) ?? throw new InvalidDataException("빈 파일");
            var progress = new List<KeyValuePair<string, int>>();
            foreach (var e in data.Progress ?? new List<Entry>()) progress.Add(new KeyValuePair<string, int>(e.Key, e.Value));
            record.Restore(data.Unlocked ?? new List<string>(), progress);
        }
    }

    /// <summary>시작한 판마다 <see cref="AchievementWatcher"/> 를 붙인다 (새 판·이어하기 모두, PlayGame 은 고치지 않는다).</summary>
    public sealed class AchievementRunner : MonoBehaviour
    {
        private PlaySession _session;
        private AchievementWatcher _watcher;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Application.isBatchMode || BenchMode.Requested) return;   // 성능 측정은 병력을 직접 넣는 판이라 주지 않는다
            var go = new GameObject("PJ1 Achievements");
            DontDestroyOnLoad(go);
            go.AddComponent<AchievementRunner>();
        }

        private void Update()
        {
            var session = PlayGame.Current != null ? PlayGame.Current.Session : null;
            if (session == _session) return;
            _watcher?.Dispose();
            _session = session;
            _watcher = session != null && session.Mission == 0 ? new AchievementWatcher(session, AchievementStore.Record) : null;   // 연습 미션은 도전과제를 세지 않는다
        }

        private void OnDestroy() => _watcher?.Dispose();
    }
}
