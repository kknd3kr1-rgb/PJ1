using System;
using PJ1.Presentation;

namespace PJ1.EditorTools
{
    /// <summary>미리보기 도구 공통 인자: -text 0|1|2 (글자 100·115·130%), -safecolors (색약용 색). 없으면 기본값으로 찍는다 (이 컴퓨터의 옵션에 흔들리지 않게). 저장하지 않는다.</summary>
    static class AccessibilityArgs
    {
        public static void Apply()
        {
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "-text");
            AccessibilityOptions.UseForNow(Array.IndexOf(args, "-safecolors") >= 0, at >= 0 && at + 1 < args.Length ? int.Parse(args[at + 1]) : 0);
        }
    }
}
