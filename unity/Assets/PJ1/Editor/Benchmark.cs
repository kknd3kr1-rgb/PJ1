using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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
    /// DOTS 성능 시험: 유닛 수를 늘려 가며 전투 한 틱 계산 시간을 잰다. 화면 그리기는 포함하지 않는다.
    /// · 전체 규칙: <see cref="Battlefield"/> 한 틱 (이동 흐름장·추격 흐름장·밀어내기·대상 찾기·공격·투사체·피해·시야). 실제 게임과 같은 계산.
    /// · 최소 전투: <see cref="BattleSystem"/> (격자 + 근접 전투만). 전체 규칙과 비교하려고 남긴다.
    /// 실행: Unity.exe -batchmode -nographics -projectPath unity -executeMethod PJ1.EditorTools.Benchmark.Run -logFile 로그
    /// 결과는 로그의 "[Benchmark]" 줄. 에디터 안 측정이라 실제 빌드보다 약간 느릴 수 있다 (안전 검사는 끔).
    /// </summary>
    public static class Benchmark
    {
        static readonly int[] Sizes = { 8000, 20000, 50000, 100000 };
        const int Teams = 4;
        const int Ticks = 600;   // 게임 시간 10초
        const int MapCells = 512;   // 512칸 × 2m = 1024m (게임 기본 맵)
        const int MapSeed = 12345;
        const float Spacing = 1.1f;   // 시작 대열 간격 (게임과 같음)

        public static void Run()
        {
            BurstCompiler.Options.EnableBurstSafetyChecks = false;
            JobsUtility.JobDebuggerEnabled = false;
            NativeLeakDetection.Mode = NativeLeakDetectionMode.Disabled;
            Debug.Log($"[Benchmark] Burst {(BurstCompiler.IsEnabled ? "켜짐" : "꺼짐")}, 작업 스레드 {JobsUtility.JobWorkerCount}개, 틱 {Ticks}");

            // Burst 컴파일·첫 할당을 미리
            MeasureBattlefield(2000, warmup: true);
            MeasureMinimal(2000, warmup: true);
            foreach (int n in Sizes) MeasureBattlefield(n, warmup: false);
            foreach (int n in Sizes) MeasureMinimal(n, warmup: false);
            // 단계별 시간 (단계마다 잡을 기다리므로 위 수치보다 조금 느리다 — 비율을 보는 용도)
            foreach (int n in new[] { 8000, 100000 }) MeasureBattlefield(n, warmup: false, profile: true);
            // 흐름장을 붙이는 틱(명령 뒤 Battlefield.FlowApplyDelayTicks 틱째): 쉬지 않고 돌릴 때와 실제 게임처럼 틱 사이 16.7ms 를 둘 때
            MeasureFlowApplyTick(8000, paced: false);
            MeasureFlowApplyTick(8000, paced: true);
            EditorApplication.Exit(0);
        }

        // ── 전체 규칙 (Battlefield) ─────────────────────────────

        /// <summary>
        /// 4팀이 맵 가운데를 둘러싸고 거의 붙어 선 뒤(병종은 게임처럼 고르게 섞음), 모두 맵 가운데로 공격 이동한다.
        /// 공격 이동 명령마다 이동 흐름장(보병·기병)을 만들고, 맞닿은 면부터 바로 교전해 추격·밀어내기가 함께 돈다.
        /// </summary>
        static void MeasureBattlefield(int total, bool warmup, bool profile = false)
        {
            int perTeam = total / Teams;
            float side = math.ceil(math.sqrt(perTeam)) * Spacing;
            float offset = side * 0.5f + 6f;   // 팀 사이 처음 간격 약 12m (시야 안이라 바로 교전)
            float2 StartOf(int t) => t switch
            {
                0 => new float2(-offset, offset),
                1 => new float2(offset, -offset),
                2 => new float2(offset, offset),
                _ => new float2(-offset, -offset),
            };

            var setup = Stopwatch.StartNew();
            var map = MapGenerator.Generate(new MapGenOptions
            {
                Width = MapCells,
                Height = MapCells,
                Seed = MapSeed,
                MountainStepCells = 3,
                FlatZones = Enumerable.Range(0, Teams).Select(t => (StartOf(t), side * 0.71f + 10f)).ToArray(),
            });
            using var field = new Battlefield(map);
            var types = UnitCatalog.All
                .OrderBy(s => s.Stats.Class switch { UnitClass.Infantry => 0, UnitClass.Cavalry => 1, _ => 2 })
                .ToList();
            var armies = new List<Entity>[Teams];
            for (int t = 0; t < Teams; t++)
            {
                var center = StartOf(t);
                var forward = -center;
                var offsets = Formation.Grid(perTeam, Spacing, forward);
                armies[t] = new List<Entity>(perTeam);
                for (int i = 0; i < perTeam; i++)
                    armies[t].Add(field.Spawn(types[(int)((long)i * types.Count / perTeam)], (byte)t, center + offsets[i], forward));
            }
            for (int t = 0; t < Teams; t++) field.IssueAttackMove(armies[t], float2.zero);
            double setupMs = setup.Elapsed.TotalMilliseconds;
            if (profile) field.Profile = new TickPhaseProfile(Battlefield.ProfileNames.Length);

            var watch = new Stopwatch();
            double sum = 0, max = 0, first = 0;
            int maxTick = 0;
            int ticks = warmup ? 60 : Ticks;
            for (int t = 0; t < ticks; t++)
            {
                watch.Restart();
                field.Tick();
                double ms = watch.Elapsed.TotalMilliseconds;
                sum += ms;
                if (ms > max) { max = ms; maxTick = t + 1; }
                if (t < 60) first += ms;
            }
            if (warmup) return;
            if (profile)
            {
                var parts = Battlefield.ProfileNames.Select((name, i) => $"{name} {field.Profile.Ms[i] / ticks:F2}");
                Debug.Log($"[Benchmark] 전체 규칙 {total}기 단계별 틱 평균(ms): {string.Join(", ", parts)} | 합계 {sum / ticks:F2}ms");
                return;
            }

            int left = Enumerable.Range(0, Teams).Sum(t => field.CountAlive((byte)t));
            var line = new StringBuilder();
            line.Append($"[Benchmark] 전체 규칙 {total}기 ({Teams}팀, 맵 {MapCells}칸): 틱 평균 {sum / ticks:F2}ms, 최대 {max:F2}ms ({maxTick}틱째), 처음 1초 평균 {first / 60:F2}ms");
            line.Append($", 이동 흐름장 {field.FlowBuilds}개, 추격 흐름장 {field.ChaseBuilds}개, 10초 뒤 남은 유닛 {left}/{perTeam * Teams}");
            line.Append($" | 60틱/초 기준 여유 {(16.67 - sum / ticks) / 16.67 * 100:F0}% | 준비(맵·생성·명령) {setupMs:F0}ms");
            Debug.Log(line.ToString());
        }

        /// <summary>
        /// 흐름장을 붙이는 틱 하나의 단계별 시간. paced 면 틱마다 16.7ms 간격을 둬서(실제 게임처럼) 흐름장 잡이 끝날 시간을 준다.
        /// 쉬지 않고 돌릴 때만 느리면 "아직 안 끝난 흐름장 잡을 기다림"이 원인이다.
        /// </summary>
        static void MeasureFlowApplyTick(int total, bool paced)
        {
            int perTeam = total / Teams;
            float side = math.ceil(math.sqrt(perTeam)) * Spacing;
            float offset = side * 0.5f + 6f;
            float2 StartOf(int t) => t switch
            {
                0 => new float2(-offset, offset),
                1 => new float2(offset, -offset),
                2 => new float2(offset, offset),
                _ => new float2(-offset, -offset),
            };
            var map = MapGenerator.Generate(new MapGenOptions
            {
                Width = MapCells, Height = MapCells, Seed = MapSeed, MountainStepCells = 3,
                FlatZones = Enumerable.Range(0, Teams).Select(t => (StartOf(t), side * 0.71f + 10f)).ToArray(),
            });
            using var field = new Battlefield(map);
            var types = UnitCatalog.All.OrderBy(s => s.Stats.Class switch { UnitClass.Infantry => 0, UnitClass.Cavalry => 1, _ => 2 }).ToList();
            var armies = new List<Entity>[Teams];
            for (int t = 0; t < Teams; t++)
            {
                var offsets = Formation.Grid(perTeam, Spacing, -StartOf(t));
                armies[t] = new List<Entity>(perTeam);
                for (int i = 0; i < perTeam; i++)
                    armies[t].Add(field.Spawn(types[(int)((long)i * types.Count / perTeam)], (byte)t, StartOf(t) + offsets[i], -StartOf(t)));
            }
            field.Tick();   // 첫 틱 준비 비용을 빼려고 명령 전에 한 틱
            for (int t = 0; t < Teams; t++) field.IssueAttackMove(armies[t], float2.zero);

            var pace = Stopwatch.StartNew();
            var watch = new Stopwatch();
            for (int k = 1; k <= Battlefield.FlowApplyDelayTicks; k++)
            {
                if (paced) while (pace.Elapsed.TotalMilliseconds < k * 1000.0 / 60) { }
                bool applyTick = k == Battlefield.FlowApplyDelayTicks;
                if (applyTick) field.Profile = new TickPhaseProfile(Battlefield.ProfileNames.Length);
                double waitBefore = field.FlowWaitMs, copyBefore = field.FlowCopyMs;
                watch.Restart();
                field.Tick();
                if (!applyTick) continue;
                double wait = field.FlowWaitMs - waitBefore, copy = field.FlowCopyMs - copyBefore;
                var parts = Battlefield.ProfileNames.Select((name, i) => $"{name} {field.Profile.Ms[i]:F2}");
                Debug.Log($"[Benchmark] 흐름장 붙이는 틱 {total}기 ({(paced ? "틱 사이 16.7ms, 실제 게임처럼" : "쉬지 않고")}): {watch.Elapsed.TotalMilliseconds:F2}ms (그중 흐름장 잡 기다림 {wait:F2}ms, 비용 옮겨 담기 {copy:F2}ms) — {string.Join(", ", parts)}");
            }
        }

        // ── 최소 전투 (BattleSystem) ────────────────────────────

        static void MeasureMinimal(int total, bool warmup)
        {
            using var world = new World($"시험 {total}");
            var system = world.CreateSystem<BattleSystem>();
            var em = world.EntityManager;
            SpawnMinimal(em, total);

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
            line.Append($"[Benchmark] 최소 전투 {total}기 ({Teams}팀): 틱 평균 {sum / ticks:F2}ms, 최대 {max:F2}ms, 처음 1초(교전 전) 평균 {first / 60:F2}ms, 10초 뒤 남은 유닛 {left}");
            line.Append($" | 60틱/초 기준 여유 {(16.67 - sum / ticks) / 16.67 * 100:F0}%");
            Debug.Log(line.ToString());
        }

        /// <summary>4팀이 맵 네 귀퉁이 근처에서 가운데를 보고 사각 대형으로 선다 (1.5m 간격). 1~2초 다가간 뒤 교전.</summary>
        static void SpawnMinimal(EntityManager em, int total)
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
