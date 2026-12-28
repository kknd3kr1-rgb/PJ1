using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using PJ1.Simulation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace PJ1.DraftBatch
{
    /// <summary>
    /// 묶어 돌리기 복사본에만 넣는 파일 (tools/bench/drafts). 유니티를 한 번 켜서 촬영 도구를 차례로 부른 뒤 시험을 모두 돌린다.
    /// 복사본의 촬영 도구는 EditorApplication.Exit 대신 <see cref="Exit"/> 를 부르게 바뀌어 있어, 끝나면 유니티를 끄지 않고 다음으로 간다.
    /// 앞 촬영이 남긴 값이 다음 그림에 섞이지 않게 항목마다 스크립트를 다시 읽는다. 진행은 progress.jsonl 에 바로 적어, 죽어도 이어서 돌릴 수 있다.
    /// </summary>
    [InitializeOnLoad]
    public static class Batch
    {
        [Serializable] class Plan { public string progress, results; public Item[] items; }
        [Serializable] class Item { public string id, kind, method, args; public string[] filters; }
        [Serializable] class Line { public string id, @event; public int code; public float seconds; public string[] errors; }

        const string PlanKey = "PJ1.DraftBatch.Plan";
        static Plan _plan;
        static Item _now;
        static bool _leaving;
        static Stopwatch _watch;
        static readonly List<string> _errors = new();
        static TestRunnerApi _api;
        static readonly Callbacks _callbacks = new();

        static Batch()
        {
            if (SessionState.GetString(PlanKey, "").Length > 0) EditorApplication.update += Tick;
        }

        /// <summary>-executeMethod PJ1.DraftBatch.Batch.Run -draftplan plan.json</summary>
        public static void Run()
        {
            var args = Environment.GetCommandLineArgs();
            SessionState.SetString(PlanKey, args[Array.IndexOf(args, "-draftplan") + 1]);
            EditorApplication.update += Tick;
        }

        /// <summary>촬영 도구가 EditorApplication.Exit 대신 부른다.</summary>
        public static void Exit(int code)
        {
            if (_now != null) End(code);
            else if (!_leaving) EditorApplication.Exit(code);   // 묶어 돌리는 중이 아니면 원래대로
        }

        static void Tick()
        {
            if (_leaving || _now != null || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            try { Next(); }
            catch (Exception e) { Debug.LogException(e); if (_now != null) End(1); else { _leaving = true; EditorApplication.Exit(3); } }
        }

        static void Next()
        {
            _plan ??= JsonUtility.FromJson<Plan>(File.ReadAllText(SessionState.GetString(PlanKey, "")));
            var started = File.Exists(_plan.progress)
                ? File.ReadAllLines(_plan.progress).Where(l => l.Length > 0).Select(l => JsonUtility.FromJson<Line>(l).id).ToHashSet()
                : new HashSet<string>();
            var item = _plan.items.FirstOrDefault(i => !started.Contains(i.id));
            if (item == null) { _leaving = true; SessionState.EraseString(PlanKey); EditorApplication.Exit(0); return; }

            _now = item;
            _errors.Clear();
            _watch = Stopwatch.StartNew();
            Write(new Line { id = item.id, @event = "start" });
            Application.logMessageReceived += OnLog;
            SessionState.SetString(DraftArgs.Key, (item.args ?? "").Trim());
            if (item.kind == "tests")
            {
                _api = ScriptableObject.CreateInstance<TestRunnerApi>();
                _api.RegisterCallbacks(_callbacks);
                _api.Execute(new ExecutionSettings(new Filter { testMode = TestMode.EditMode, groupNames = item.filters }));
                return;
            }
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("PJ1.EditorTools." + item.method)).FirstOrDefault(t => t != null);
            var run = type?.GetMethod("Run", BindingFlags.Public | BindingFlags.Static);
            if (run == null) { _errors.Add($"촬영 도구가 없음: {item.method}.Run"); End(1); return; }
            run.Invoke(null, null);   // 바로 끝나거나, 에디터 프레임을 넘기며 찍다가 Exit 를 부른다
        }

        static void End(int code)
        {
            Application.logMessageReceived -= OnLog;
            Write(new Line { id = _now.id, @event = "end", code = code, seconds = (float)_watch.Elapsed.TotalSeconds, errors = _errors.ToArray() });
            SessionState.EraseString(DraftArgs.Key);
            _now = null;
            _leaving = true;
            EditorUtility.RequestScriptReload();   // 다시 읽히면 위의 static 생성자가 다음 항목으로 잇는다
        }

        static void OnLog(string text, string stack, LogType type)
        {
            if (text.Contains("ShouldRunBehaviour()")) return;   // 플레이하지 않고 SendMessage 로 부를 때 늘 나오는 글 (문제 아님)
            bool bad = type is LogType.Error or LogType.Exception or LogType.Assert || text.StartsWith("[PlayAutoTest]   실패");
            if (bad && _now.kind != "tests" && _errors.Count < 10) _errors.Add(text.Length > 400 ? text.Substring(0, 400) : text);
        }

        static void Write(Line line) => File.AppendAllText(_plan.progress, JsonUtility.ToJson(line) + "\n");

        class Callbacks : ICallbacks
        {
            public void RunStarted(ITestAdaptor tests) { }
            public void TestStarted(ITestAdaptor test) { }
            public void TestFinished(ITestResultAdaptor result) { }

            public void RunFinished(ITestResultAdaptor result)
            {
                try { TestRunnerApi.SaveResultToFile(result, _plan.results); }
                catch (Exception e) { _errors.Add("결과 저장 실패: " + e.Message); }
                int code = result.FailCount > 0 ? 1 : 0;
                EditorApplication.delayCall += () => { if (_now != null) End(code); };   // 시험 실행기가 뒷정리를 마친 뒤
            }
        }
    }
}
