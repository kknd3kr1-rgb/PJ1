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

            int copied = 0;
            Exception failed = null;
            foreach (string name in Names(oldFolder))
            {
                string to = Path.Combine(newFolder, name);
                if (File.Exists(to)) continue;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    // 옆에 다 쓴 뒤 이름을 바꾼다: 복사하다 꺼져도 반쯤 쓴 저장이 남지 않게. 고친 시각은 그대로 (이어하기가 나중 저장을 고름)
                    string temp = to + ".tmp";
                    File.Copy(Path.Combine(oldFolder, name), temp, true);
                    File.Move(temp, to);
                    copied++;
                }
                catch (Exception e) { failed ??= e; }
            }
            if (failed != null) throw new IOException($"{copied}개는 복사했지만 일부 실패: {failed.Message}", failed);
            Directory.CreateDirectory(newFolder);
            File.WriteAllText(marker, $"{oldFolder} 에서 파일 {copied}개를 가져왔습니다. 이 파일을 지우면 다음 실행 때 없는 파일을 다시 가져옵니다.");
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
