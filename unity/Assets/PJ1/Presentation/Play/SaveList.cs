using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PJ1.Simulation;

namespace PJ1.Presentation
{
    /// <summary>저장 목록의 한 줄: 파일과 그 머리글.</summary>
    public sealed class SaveEntry
    {
        public string Path;
        public SaveInfo Info;

        /// <summary>자동 저장 칸 (이름 바꾸기·덮어쓰기를 할 수 없다).</summary>
        public bool Auto;

        /// <summary>비상 저장 칸. 다음 비상 저장이 말없이 덮으므로 자동 저장처럼 이름 바꾸기·덮어쓰기를 막는다 (지우기는 된다).</summary>
        public bool Emergency;

        /// <summary>목록에 보일 이름.</summary>
        public string Title => Auto ? SaveList.AutoTitle : string.IsNullOrEmpty(Info.Name) ? Lang.T("이름 없는 저장") : Info.Name;

        /// <summary>열 수 없는 까닭 (열 수 있으면 null).</summary>
        public string Problem => SaveGame.CanRead(Info.Format) ? null : SaveList.Problem(Info.Format, SaveGame.Version);
    }

    /// <summary>저장 목록의 정렬·설명 글·이름 검사 (파일과 화면을 쓰지 않는 계산).</summary>
    public static class SaveList
    {
        public const int MaxName = 20;

        /// <summary>직접 저장하는 칸의 최대 수 (기획 결정 2026-12-27, 스팀 클라우드 용량). 자동·비상 저장은 세지 않는다.</summary>
        public const int MaxSlots = 100;

        /// <summary>새 칸에 저장할 수 없는지. 클라우드에서 받아 이미 넘었어도 있는 저장은 그대로 두고 새 칸만 막는다.</summary>
        public static bool Full(IEnumerable<SaveEntry> items) => ForSaving(items).Count >= MaxSlots;

        /// <summary>저장하는 화면에 보일 칸: 게임이 스스로 쓰는 자동·비상 저장은 뺀다 (덮어쓰면 다음 자동·비상 저장이 지워 버린다).</summary>
        public static List<SaveEntry> ForSaving(IEnumerable<SaveEntry> items) => items.Where(e => !e.Auto && !e.Emergency).ToList();

        public static string AutoTitle => Lang.T("자동 저장");

        /// <summary>최근 저장이 위로. 같은 때면 파일 이름 순.</summary>
        public static List<SaveEntry> Sorted(IEnumerable<SaveEntry> items)
            => items.OrderByDescending(e => e.Info.SavedAtUtc).ThenBy(e => e.Path, StringComparer.Ordinal).ToList();

        /// <summary>저장 형식이 맞지 않아 열 수 없는 까닭 한 줄 (열 수 있으면 null).</summary>
        public static string Problem(int format, int gameFormat)
            => format == gameFormat ? null
                : format <= 0 ? Lang.T("저장 파일이 깨져서 열 수 없습니다")
                : format < gameFormat ? Lang.T("예전 버전의 게임에서 저장해서 열 수 없습니다")
                : Lang.T("더 새로운 버전의 게임에서 저장해서 열 수 없습니다");

        public static string DifficultyName(AiDifficulty d) => d switch { AiDifficulty.Easy => Lang.T("쉬움"), AiDifficulty.Hard => Lang.T("어려움"), AiDifficulty.VeryHard => Lang.T("매우 어려움"), _ => Lang.T("보통") };

        /// <summary>"맵 512칸 산악 (지도 12345) · AI 2팀: 보통, 어려움 · 12분 30초". 모르는 예전 파일은 빈 글.</summary>
        public static string Details(SaveInfo i)
        {
            if (!i.HasDetails) return "";
            string ai = i.Difficulties.Length == 0 ? Lang.F($"{i.Teams}팀")
                : i.Difficulties.Distinct().Count() == 1 ? Lang.F($"AI {i.Difficulties.Length}팀 {DifficultyName(i.Difficulties[0])}")
                : Lang.F($"AI {i.Difficulties.Length}팀 {string.Join("·", i.Difficulties.Select(DifficultyName))}");
            string terrain = i.Terrain switch { TerrainStyle.Mountains => Lang.T(" 산악"), TerrainStyle.Plains => Lang.T(" 평야"), null => "", _ => Lang.T(" 균형") };
            return Lang.F($"맵 {i.MapCells}칸{terrain} (지도 {i.Seed}) · {ai} · {PlayTime(i.Seconds)}");
        }

        /// <summary>판 길이: "0분 45초", "12분 30초", "1시간 05분".</summary>
        public static string PlayTime(float seconds)
        {
            int s = Math.Max(0, (int)seconds);
            return s >= 3600 ? Lang.F($"{s / 3600}시간 {s / 60 % 60:00}분") : Lang.F($"{s / 60}분 {s % 60:00}초");
        }

        /// <summary>저장한 날짜와 시각 (올해가 아니면 연도도).</summary>
        public static string Date(DateTime local, DateTime now)
            => local.Year == now.Year ? local.ToString(Lang.T("M월 d일 HH:mm"), Lang.Culture) : local.ToString(Lang.T("yyyy년 M월 d일 HH:mm"), Lang.Culture);

        /// <summary>앞뒤 빈칸을 떼고, 이어진 빈칸은 하나로, 보이지 않는 글자는 뺀다. 길면 자른다.</summary>
        public static string CleanName(string name)
        {
            var b = new StringBuilder();
            foreach (char c in name ?? "")
            {
                if (char.IsWhiteSpace(c)) { if (b.Length > 0 && b[b.Length - 1] != ' ') b.Append(' '); }
                else if (Typable(c)) b.Append(c);
                if (b.Length >= MaxName) break;
            }
            return b.ToString().Trim();
        }

        /// <summary>이름에 쓸 수 있는 글자인지 (조종 글자·짝 글자는 뺀다).</summary>
        public static bool Typable(char c) => c == ' ' || !(char.IsControl(c) || char.IsSurrogate(c) || char.IsWhiteSpace(c));

        /// <summary>그 이름을 쓸 수 없는 까닭 (쓸 수 있으면 null). self 는 이름을 바꾸는 칸 (자기 이름과는 겹쳐도 된다).</summary>
        public static string NameProblem(string name, IEnumerable<SaveEntry> items, SaveEntry self = null)
        {
            string clean = CleanName(name);
            if (clean.Length == 0) return Lang.T("이름을 적어 주세요");
            if (clean == AutoTitle) return Lang.T("자동 저장 칸의 이름이라 쓸 수 없습니다");
            return items.Any(e => (self == null || e.Path != self.Path) && string.Equals(e.Title, clean, StringComparison.OrdinalIgnoreCase))
                ? Lang.T("같은 이름의 저장이 이미 있습니다") : null;
        }

        /// <summary>새 칸의 처음 이름: 비어 있는 가장 작은 번호의 "저장 N".</summary>
        public static string NewName(IReadOnlyCollection<SaveEntry> items)
        {
            for (int n = 1; ; n++)
                if (items.All(e => e.Title != Lang.F($"저장 {n}"))) return Lang.F($"저장 {n}");
        }
    }
}
