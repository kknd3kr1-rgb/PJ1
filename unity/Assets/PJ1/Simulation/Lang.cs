using System;
using System.Globalization;

namespace PJ1.Simulation
{
    /// <summary>화면 글의 언어.</summary>
    public enum Language { Korean, English }

    /// <summary>
    /// 화면 글 찾기 (영어 화면 준비, 사용자 결정 2026-12-27). 코드에는 한국어를 그대로 쓰고, 영어는 <see cref="LangEnglish.Table"/> 에서 찾는다.
    /// 표에 없는 글은 한국어로 나온다 (화면이 비지 않게). 빠진 글은 LangTests 가 찾는다. 낱말은 docs/glossary-en.md 를 따른다.
    /// 게임 규칙은 이 값을 읽지 않는다. 미리 만들어 두는 자료(병종 이름 등)는 한국어로 두고 보일 때 바꾼다.
    /// </summary>
    public static class Lang
    {
        public static Language Current { get; private set; } = Language.Korean;
        public static bool IsEnglish => Current == Language.English;

        /// <summary>날짜를 적는 방식 (달 이름).</summary>
        public static CultureInfo Culture => IsEnglish ? CultureInfo.InvariantCulture : CultureInfo.CurrentCulture;

        public static void Use(Language language) => Current = language;

        /// <summary>고정된 글.</summary>
        public static string T(string korean)
            => !IsEnglish || string.IsNullOrEmpty(korean) ? korean : LangEnglish.Table.TryGetValue(korean, out var english) ? english : korean;

        /// <summary>한국어는 같은데 영어가 갈리는 글: 쓰임(place)을 붙여 찾는다 (예: 창 — 무기 / 창 화면). 표에는 "창|window" 로 적는다.</summary>
        public static string T(string korean, string place)
            => !IsEnglish || string.IsNullOrEmpty(korean) ? korean : LangEnglish.Table.TryGetValue(korean + "|" + place, out var english) ? english : T(korean);

        /// <summary>값을 끼워 넣는 글: 표에는 "부대 {0}개 후퇴" 처럼 번호로 적는다 (영어에서 차례를 바꿔도 된다).</summary>
        public static string F(FormattableString korean)
            => IsEnglish ? string.Format(T(korean.Format), korean.GetArguments()) : korean.ToString();
    }
}
