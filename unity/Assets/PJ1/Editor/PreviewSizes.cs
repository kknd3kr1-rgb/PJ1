using System;
using System.Linq;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>미리보기 도구 공통 인자: -sizes 1280x720,3840x2160 (찍을 화면 크기). 없으면 도구마다 정한 크기 (docs/screen-sizes.md).</summary>
    static class PreviewSizes
    {
        public static Vector2Int[] Of(params Vector2Int[] normal)
        {
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "-sizes");
            return at < 0 || at + 1 >= args.Length ? normal : args[at + 1].Split(',').Select(One).ToArray();
        }

        static Vector2Int One(string text)
        {
            var p = text.Split('x');
            return new Vector2Int(int.Parse(p[0]), int.Parse(p[1]));
        }

        /// <summary>파일 이름: 16:9 는 예전처럼 높이만, 다른 비율은 가로x세로.</summary>
        public static string Tag(Vector2Int s) => s.x * 9 == s.y * 16 ? $"{s.y}" : $"{s.x}x{s.y}";
    }
}
