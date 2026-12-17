using System;
using System.Linq;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Profiling;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 전장(Battlefield)을 만들고 정리하기를 반복하며 메모리가 쌓이는지 잰다 (확인용 도구).
    /// Unity.exe -batchmode -nographics -projectPath unity -executeMethod PJ1.EditorTools.BattlefieldLeakProbe.Run -logFile 로그
    /// </summary>
    public static class BattlefieldLeakProbe
    {
        const int Rounds = 300;
        const int Count = 100;

        /// <summary>
        /// -probe-frames: 한 판을 에디터 갱신 한 번(프레임)마다 돌린다. 프레임이 끝나야 비워지는 Allocator.Temp 가
        /// 쌓이는지(한 호출 안에서 몰아 돌릴 때만) 아니면 정말 새는지 가른다. 모드는 첫 번째 것만.
        /// </summary>
        static bool PerFrame => Environment.GetCommandLineArgs().Contains("-probe-frames");

        public static void Run()
        {
            if (PerFrame)
            {
                RunPerFrame();
                return;
            }
            int code = 0;
            try
            {
                var units = UnitCatalog.All.Where(t => t.Id != UnitCatalog.Worker.Id).ToArray();
                foreach (var mode in Mode.Split(','))
                {
                    long first = 0;
                    for (int i = 0; i <= Rounds; i++)
                    {
                        if (i % 50 == 0)
                        {
                            GC.Collect();
                            GC.WaitForPendingFinalizers();
                            long native = Profiler.GetTotalAllocatedMemoryLong();
                            if (i == 0) first = native;
                            Debug.Log($"[LeakProbe] {mode} {i}번: 네이티브 {native / 1048576}MB (+{(native - first) / 1048576}MB), 예약 {Profiler.GetTotalReservedMemoryLong() / 1048576}MB, " +
                                      $"관리 {GC.GetTotalMemory(false) / 1048576}MB, World {World.All.Count}개");
                        }
                        if (i == Rounds) break;
                        Step(mode, units[i % units.Length], units[(i * 7 + 3) % units.Length]);
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                code = 1;
            }
            UnityEditor.EditorApplication.Exit(code);
        }

        static void RunPerFrame()
        {
            var units = UnitCatalog.All.Where(t => t.Id != UnitCatalog.Worker.Id).ToArray();
            string mode = Mode.Split(',')[0];
            int i = 0;
            long first = 0;
            UnityEditor.EditorApplication.CallbackFunction update = null;
            update = () =>
            {
                try
                {
                    if (i % 50 == 0)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        long native = Profiler.GetTotalAllocatedMemoryLong();
                        if (i == 0) first = native;
                        Debug.Log($"[LeakProbe] 프레임마다 {mode} {i}번: 네이티브 {native / 1048576}MB (+{(native - first) / 1048576}MB), 예약 {Profiler.GetTotalReservedMemoryLong() / 1048576}MB, World {World.All.Count}개");
                    }
                    if (i == Rounds)
                    {
                        UnityEditor.EditorApplication.update -= update;
                        UnityEditor.EditorApplication.Exit(0);
                        return;
                    }
                    Step(mode, units[i % units.Length], units[(i * 7 + 3) % units.Length]);
                    i++;
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    UnityEditor.EditorApplication.update -= update;
                    UnityEditor.EditorApplication.Exit(1);
                }
            };
            UnityEditor.EditorApplication.update += update;
        }

        /// <summary>-probe-mode= world | empty | spawn | tick | fight (기본 fight). 어느 단계에서 쌓이는지 나눠 잰다.</summary>
        static string Mode
        {
            get
            {
                foreach (var a in Environment.GetCommandLineArgs())
                    if (a.StartsWith("-probe-mode=")) return a.Substring("-probe-mode=".Length);
                return "fight";
            }
        }

        static void Step(string mode, UnitType a, UnitType b)
        {
            switch (mode)
            {
                case "temp":
                    // Allocator.Temp 를 만들고 바로 정리하기만 반복 (틱 60번 분량 흉내)
                    for (int t = 0; t < 600; t++)
                    {
                        var x = new Unity.Collections.NativeArray<float>(2500, Unity.Collections.Allocator.Temp);
                        x.Dispose();
                    }
                    return;
                case "world":
                    new World("빈 월드").Dispose();
                    return;
                case "empty":
                    new Battlefield(new TerrainMap(100, 100, 2f, TerrainType.Field)).Dispose();
                    return;
                case "spawn":
                case "tick":
                {
                    using var field = new Battlefield(new TerrainMap(100, 100, 2f, TerrainType.Field));
                    for (int k = 0; k < 2 * Count; k++) field.Spawn(k % 2 == 0 ? a : b, (byte)(k % 2), new float2(k % 2 == 0 ? -30 : 30, (k / 2) * 0.5f - 25));
                    if (mode == "tick") for (int t = 0; t < 60; t++) field.Tick();
                    return;
                }
                default:
                    Fight(a, b);
                    return;
            }
        }

        static void Fight(UnitType a, UnitType b)
        {
            using var field = new Battlefield(new TerrainMap(100, 100, 2f, TerrainType.Field));
            var east = new float2(1, 0);
            var A = Formation.Grid(Count, 1.1f, east).Select(o => field.Spawn(a, 0, new float2(-30, 0) + o, east)).ToList();
            var B = Formation.Grid(Count, 1.1f, -east).Select(o => field.Spawn(b, 1, new float2(30, 0) + o, -east)).ToList();
            field.IssueAttackMove(A, new float2(30, 0));
            field.IssueAttackMove(B, new float2(-30, 0));
            for (int t = 0; t < 60 * 60 && field.CountAlive(0) > 0 && field.CountAlive(1) > 0; t++) field.Tick();
        }
    }
}
