using System;
using PJ1.Presentation;
using PJ1.Simulation;
using UnityEditor;
using UnityEngine;

/// <summary>촬영 도구를 "-pj1lang en" 으로 돌리면 플레이하지 않고 찍는 화면도 영어로 나오게 한다.</summary>
static class LangPreview
{
    [InitializeOnLoadMethod]
    static void Load()
    {
        var args = Environment.GetCommandLineArgs();
        if (Array.IndexOf(args, "-pj1lang") >= 0) Lang.Use(LangOptions.Pick(args, true, -1, Application.systemLanguage));
    }
}
