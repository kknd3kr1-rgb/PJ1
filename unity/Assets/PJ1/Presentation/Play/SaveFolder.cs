using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 저장·스킨·프리셋을 두는 폴더 (스팀 출시 준비 2026-12-26). 유니티의 저장 폴더 경로에는 회사·제품 이름이 들어가서,
    /// 출시 이름으로 바꾸면 새 폴더를 보게 된다. 그때 옛 폴더의 파일을 새 폴더로 한 번만 복사한다.
    /// 옛 파일은 지우지 않고, 새 폴더에 이미 있는 파일은 덮어쓰지 않으며, 실패해도 게임은 그대로 시작한다.
    /// 회사·제품 이름이 그대로면 아무 일도 하지 않는다.
    /// </summary>
    public static class SaveFolder
    {
        /// <summary>출시 이름을 정하기 전에 쓰던 회사·제품 이름 (ProjectSettings 의 companyName·productName). 저장 옛 경로는 여기서만 정한다.</summary>
        public const string OldCompany = "DefaultCompany", OldProduct = "unity";

        /// <summary>옮기기를 끝냈다는 표시 파일. 이 파일이 있으면 다시 옮기지 않는다 (플레이어가 지운 저장이 되살아나지 않게).</summary>
        public const string MarkerName = "moved_from_old_folder.txt";

        private static string _root;

        /// <summary>파일을 두는 폴더. 처음 부를 때 옛 폴더에서 옮긴다 (저장·스킨·프리셋 중 무엇을 먼저 읽어도 그 전에 끝나게).</summary>
        public static string Root
        {
            get
            {
                if (_root != null) return _root;
                _root = Application.persistentDataPath;
                try
                {
                    int copied = MoveOnce(OldFolder(_root), _root);
                    if (copied > 0) Debug.Log($"[저장] 옛 저장 폴더에서 파일 {copied}개를 가져옴: {_root}");
                }
                catch (Exception e) { Debug.LogWarning($"[저장] 옛 저장 폴더에서 가져오지 못함 (다음 실행 때 다시 해 봄): {e.Message}"); }
                return _root;
            }
        }

        private static string _player;

        /// <summary>
        /// 플레이어의 파일(저장·스킨·프리셋·도전과제)을 두는 폴더: 스팀에 연결되면 <see cref="Root"/>/계정번호, 아니면 <see cref="Root"/>.
        /// 스팀 클라우드에는 계정 폴더만 올린다 (docs/steam-requirements.md "클라우드 저장"). 오류 기록·실행 표시는 <see cref="Root"/> 에 남아 올라가지 않는다.
        /// </summary>
        public static string Player => _player ?? Root;

        /// <summary>이 스팀 계정의 폴더를 쓴다. 저장·스킨을 처음 읽기 전에 <see cref="SteamLink"/> 가 한 번 부른다.</summary>
        public static void UseAccount(ulong steamId)
        {
            if (steamId == 0) return;
            try { _player = AccountFolder(Root, steamId); }
            catch (Exception e) { Debug.LogWarning($"[저장] 스팀 계정 폴더를 준비하지 못해 이번에는 공용 폴더를 씀 (다음 실행 때 다시 해 봄): {e.Message}"); }
        }

        /// <summary>
        /// 계정 폴더를 준비해 돌려준다. 이 컴퓨터에서 처음 쓰는 계정이면 바깥 폴더의 파일을 한 번만 복사해 온다 (원본은 남긴다).
        /// - 스팀 없이 쌓은 저장·스킨·프리셋은 이 컴퓨터의 첫 계정만: 남의 저장이 그 계정의 클라우드로 올라가지 않게.
        /// - 도전과제 기록(achievements-번호.json)은 그 번호의 계정만.
        /// 그 뒤로 스팀 없이 한 저장은 바깥에, 스팀으로 한 저장은 계정 폴더에 따로 쌓인다 (기획 결정 2026-12-28).
        /// 복사했다는 표시는 바깥 폴더에 계정마다 하나씩 둔다: 클라우드로 다른 컴퓨터에 가면 그 컴퓨터의 저장을 가져오지 않게 된다.
        /// </summary>
        public static string AccountFolder(string root, ulong steamId)
        {
            string folder = Path.Combine(root, steamId.ToString()), marker = AccountMarker(root, steamId);
            if (!File.Exists(marker))
            {
                bool first = FirstAccount(root, steamId);
                int copied = 0;
                if (first)
                {
                    var files = new List<(string, string)>();
                    foreach (string name in Names(root))
                        if (!name.StartsWith("achievements", StringComparison.OrdinalIgnoreCase)) files.Add((Path.Combine(root, name), FreePath(root, folder, name)));
                    copied = CopyAll(files);
                }
                // 도전과제는 맨 뒤에: 앞에서 실패하면 이번에는 바깥 폴더에 쌓이고, 다음 실행 때 그 기록까지 가져온다
                string own = Path.Combine(root, $"achievements-{steamId}.json"), plain = Path.Combine(root, AchievementStore.FileName);
                string from = File.Exists(own) ? own
                    : first && File.Exists(plain) && Directory.GetFiles(root, "achievements-*.json").Length == 0 ? plain : null;   // 다른 계정이 이미 가져간 기록은 주지 않는다
                if (from != null) copied += CopyAll(new[] { (from, Path.Combine(folder, Path.GetFileName(own))) });
                Directory.CreateDirectory(root);
                File.WriteAllText(marker, $"파일 {copied}개를 이 스팀 계정의 폴더로 복사했습니다. 이 파일을 지우면 다음 실행 때 없는 파일을 다시 복사합니다.");
            }
            Directory.CreateDirectory(folder);
            return folder;
        }

        /// <summary>이 계정이 바깥 폴더의 파일을 가져갔다는 표시 (클라우드에 올리지 않는 바깥 폴더에 둔다).</summary>
        public static string AccountMarker(string root, ulong steamId) => Path.Combine(root, $"moved_to_{steamId}.txt");

        /// <summary>이 컴퓨터에서 다른 스팀 계정이 게임을 한 적이 없는지 (다른 계정의 폴더나 표시가 없음).</summary>
        private static bool FirstAccount(string root, ulong steamId)
        {
            if (!Directory.Exists(root)) return true;
            foreach (string dir in Directory.GetDirectories(root))
                if (ulong.TryParse(Path.GetFileName(dir), out ulong id) && id != steamId) return false;
            foreach (string file in Directory.GetFiles(root, "moved_to_*.txt"))
                if (!string.Equals(Path.GetFileName(file), Path.GetFileName(AccountMarker(root, steamId)), StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        /// <summary>
        /// 복사할 자리. 클라우드에서 먼저 받은 다른 저장이 그 이름을 쓰면 (자동 저장은 어느 컴퓨터나 이름이 같다) 덮지도 버리지도 않고
        /// 손으로 한 저장처럼 다른 이름으로 나란히 둔다. 스킨·프리셋은 하나뿐이라 클라우드의 것을 쓴다.
        /// </summary>
        private static string FreePath(string root, string folder, string name)
        {
            string from = Path.Combine(root, name), to = Path.Combine(folder, name);
            if (!name.EndsWith(".pj1", StringComparison.OrdinalIgnoreCase) || !File.Exists(to) || SameContent(from, to)) return to;
            return Path.Combine(folder, "Saves", $"save_local_{File.GetLastWriteTimeUtc(from):yyyyMMdd_HHmmss_fff}_{Path.GetFileName(name)}");
        }

        private static bool SameContent(string a, string b)
            => new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));

        /// <summary>지금 저장 폴더(…/회사/제품) 옆의 옛 폴더 (…/DefaultCompany/unity). 두 단계 위가 없으면 null.</summary>
        public static string OldFolder(string current)
        {
            var parent = new DirectoryInfo(current).Parent?.Parent;
            return parent == null ? null : Path.Combine(parent.FullName, OldCompany, OldProduct);
        }

        /// <summary>
        /// 옛 폴더의 저장 파일을 새 폴더로 복사하고 복사한 수를 돌려준다. 같은 폴더거나 이미 옮겼으면 0.
        /// 하나라도 실패하면 나머지를 마저 복사한 뒤 예외를 던지고 표시를 남기지 않아, 다음 실행 때 빠진 것만 다시 복사한다.
        /// </summary>
        public static int MoveOnce(string oldFolder, string newFolder)
        {
            if (oldFolder == null || Same(oldFolder, newFolder)) return 0;
            string marker = Path.Combine(newFolder, MarkerName);
            if (File.Exists(marker)) return 0;

            var files = new List<(string, string)>();
            foreach (string name in Names(oldFolder)) files.Add((Path.Combine(oldFolder, name), Path.Combine(newFolder, name)));
            int copied = CopyAll(files);
            Directory.CreateDirectory(newFolder);
            File.WriteAllText(marker, $"{oldFolder} 에서 파일 {copied}개를 가져왔습니다. 이 파일을 지우면 다음 실행 때 없는 파일을 다시 가져옵니다.");
            return copied;
        }

        /// <summary>파일들을 복사하고 복사한 수를 돌려준다. 이미 있는 것은 그대로 둔다. 하나라도 실패하면 나머지를 마저 복사한 뒤 예외를 던진다.</summary>
        private static int CopyAll(IEnumerable<(string From, string To)> files)
        {
            int copied = 0;
            Exception failed = null;
            foreach (var (from, to) in files)
            {
                if (File.Exists(to)) continue;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    // 옆에 다 쓴 뒤 이름을 바꾼다: 복사하다 꺼져도 반쯤 쓴 저장이 남지 않게. 고친 시각은 그대로 (이어하기가 나중 저장을 고름)
                    string temp = to + ".tmp";
                    File.Copy(from, temp, true);
                    File.Move(temp, to);
                    copied++;
                }
                catch (Exception e) { failed ??= e; }
            }
            if (failed != null) throw new IOException($"{copied}개는 복사했지만 일부 실패: {failed.Message}", failed);
            return copied;
        }

        /// <summary>옮길 파일 (폴더 기준 경로): 스킨, 부대 프리셋, 도전과제 기록, 저장. 기록(로그) 같은 다른 파일은 옮기지 않는다.</summary>
        private static List<string> Names(string folder)
        {
            var names = new List<string>();
            foreach (string name in new[] { "unit_skins.json", "squad_presets.json" })
                if (File.Exists(Path.Combine(folder, name))) names.Add(name);
            if (Directory.Exists(folder))   // 스팀 계정마다 하나 (achievements-번호.json)
                foreach (string file in Directory.GetFiles(folder, "achievements*.json")) names.Add(Path.GetFileName(file));
            string saves = Path.Combine(folder, "Saves");
            if (Directory.Exists(saves))
                foreach (string file in Directory.GetFiles(saves, "*.pj1")) names.Add(Path.Combine("Saves", Path.GetFileName(file)));
            return names;
        }

        private static bool Same(string a, string b)
            => string.Equals(Path.GetFullPath(a).TrimEnd('/', '\\'), Path.GetFullPath(b).TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase);
    }
}
