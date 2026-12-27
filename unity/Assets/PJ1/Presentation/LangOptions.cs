using System;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>언어 고르기를 적어 두고 시작할 때 넣는다. 고르는 자리는 옵션 창 접근성 탭.</summary>
    public static class LangOptions
    {
        /// <summary>언어 이름은 그 언어로 적는다 (다른 언어로 바뀐 화면에서도 찾을 수 있게).</summary>
        public static readonly string[] Names = { "한국어", "English" };

        /// <summary>옵션 줄의 이름: 어느 언어 화면에서도 알아보게 두 언어로 적는다.</summary>
        public const string Label = "언어 / Language";

        public static void Set(Language language)
        {
            PlayerPrefs.SetInt(OptionPrefs.Language, (int)language);
            Lang.Use(language);
        }

        /// <summary>처음 켤 때의 언어: 컴퓨터가 한국어면 한국어, 아니면 영어.</summary>
        public static Language FirstRun(SystemLanguage system) => system == SystemLanguage.Korean ? Language.Korean : Language.English;

        /// <summary>창 없이 도는 시험은 옵션과 상관없이 한국어로 하고, 촬영할 때만 "-pj1lang en" 으로 바꾼다.</summary>
        public static Language Pick(string[] args, bool batch, int saved, SystemLanguage system)
        {
            int at = Array.IndexOf(args, "-pj1lang");
            if (at >= 0 && at + 1 < args.Length) return args[at + 1] == "en" ? Language.English : Language.Korean;
            if (batch) return Language.Korean;
            return saved >= 0 && saved < Names.Length ? (Language)saved : FirstRun(system);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Load()
            => Lang.Use(Pick(Environment.GetCommandLineArgs(), Application.isBatchMode, PlayerPrefs.GetInt(OptionPrefs.Language, -1), Application.systemLanguage));
    }
}
