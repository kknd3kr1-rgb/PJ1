using System.Diagnostics;
using System.Text;
using PJ1.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEditor;
using Debug = UnityEngine.Debug;

namespace PJ1.EditorTools
{
    /// <summary>
    /// DOTS 성능 시험: 유닛 수를 늘려 가며 전투 한 틱(BattleSystem) 계산 시간을 잰다. 화면 그리기는 포함하지 않는다.
    /// 실행: Unity.exe -batchmode -nographics -projectPath unity -executeMethod PJ1.EditorTools.Benchmark.Run -logFile 로그
    /// 결과는 로그의 "[Benchmark]" 줄. 에디터 안 측정이라 실제 빌드보다 약간 느릴 수 있다 (안전 검사는 끔).
    /// </summary>
    public static class Benchmark
    {
        static readonly int[] Sizes = { 8000, 20000, 50000, 100000 };
        const int Teams = 4;
        const int Ticks = 600;   // 게임 시간 10초

        public static void Run()
        {
            BurstCompiler.Options.EnableBurstSafetyChecks = false;
            JobsUtility.JobDebuggerEnabled = false;
            NativeLeakDetection.Mode = NativeLeakDetectionMode.Disabled;
            Debug.Log($"[Benchmark] Burst {(BurstCompiler.IsEnabled ? "켜짐" : "꺼짐")}, 작업 스레드 {JobsUtility.JobWorkerCount}개, 틱 {Ticks}");

            Measure(2000, warmup: true);   // Burst 컴파일·첫 할당을 미리
            foreach (int n in Sizes) Measure(n, warmup: false);
            EditorApplication.Exit(0);
        }

        static void Measure(int total, bool warmup)
        {
            using var world = new World($"시험 {total}");
            var system = world.CreateSystem<BattleSystem>();
            var em = world.EntityManager;
            Spawn(em, total);

            var watch = new Stopwatch();
            double sum = 0, max = 0, first = 0;
            int ticks = warmup ? 60 : Ticks;
            for (int t = 0; t < ticks; t++)
            {
                watch.Restart();
                system.Update(world.Unmanaged);
                em.CompleteAllTrackedJobs();
                double ms = watch.Elapsed.TotalMilliseconds;
                sum += ms;
                if (ms > max) max = ms;
                if (t < 60) first += ms;
            }
            if (warmup) return;

            int left = em.CreateEntityQuery(typeof(Health)).CalculateEntityCount();
            var line = new StringBuilder();
            line.Append($"[Benchmark] {total}기 ({Teams}팀): 틱 평균 {sum / ticks:F2}ms, 최대 {max:F2}ms, 처음 1초(교전 전) 평균 {first / 60:F2}ms, 10초 뒤 남은 유닛 {left}");
            line.Append($" | 60틱/초 기준 여유 {(16.67 - sum / ticks) / 16.67 * 100:F0}%");
            Debug.Log(line.ToString());
        }

        /// <summary>4팀이 맵 네 귀퉁이 근처에서 가운데를 보고 사각 대형으로 선다 (1.5m 간격). 1~2초 다가간 뒤 교전.</summary>
        static void Spawn(EntityManager em, int total)
        {
            var archetype = em.CreateArchetype(typeof(Position), typeof(Team), typeof(Health), typeof(Fighter), typeof(AttackTarget));
            using var entities = em.CreateEntity(archetype, total, Allocator.Temp);
            int perTeam = total / Teams;
            int side = (int)math.ceil(math.sqrt(perTeam));
            float gap = 1.5f;
            float offset = side * gap * 0.5f + 4f;   // 팀 사이 처음 간격 약 8m (시야 16m 안이라 바로 다가가 교전)
            float2[] corners = { new(-offset, -offset), new(offset, -offset), new(-offset, offset), new(offset, offset) };
            for (int i = 0; i < total; i++)
            {
                int team = math.min(i / perTeam, Teams - 1);
                int k = i - team * perTeam;
                float2 local = new float2(k % side, k / side) * gap - side * gap * 0.5f;
                em.SetComponentData(entities[i], new Position { Value = corners[team] + local });
                em.SetComponentData(entities[i], new Team { Value = (byte)team });
                em.SetComponentData(entities[i], new Health { Value = 100f });
                em.SetComponentData(entities[i], new Fighter { Damage = 10f, Range = 1.5f, Cooldown = 1f, Sight = 16f, Speed = 4f });
            }
        }
    }
}
