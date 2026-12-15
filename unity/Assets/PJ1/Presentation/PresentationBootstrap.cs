using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 장면이 열리면 화면 쪽을 차린다: 임시 데모 지형 → 지형·숲 → 쿼터뷰 카메라 → 선 유닛 그리기.
    /// 장면 파일을 고치지 않도록 코드로 만든다. 유닛이 하나도 없으면 화면 확인용 데모 부대(팀당 500기)를 세운다.
    /// 지형 규칙·유닛 생성이 Simulation 으로 옮겨지면 데모 부분을 지운다.
    /// </summary>
    public static class PresentationBootstrap
    {
        /// <summary>명령줄 -pj1-no-demo-units 면 데모 부대를 세우지 않는다.</summary>
        public const int DemoUnitsPerTeam = 500;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Setup()
        {
            if (Application.isBatchMode) return;   // 측정·테스트 batchmode 에서는 그리지 않는다
            var cam = Camera.main;
            if (cam == null) { Debug.LogWarning("[화면] Main Camera 가 없어 화면을 차리지 않음"); return; }

            var root = new GameObject("PJ1 Presentation");
            var terrain = new GameObject("Terrain").AddComponent<TerrainRenderer>();
            terrain.transform.SetParent(root.transform, false);
            terrain.Build(TerrainData.CreateDemo());

            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.05f, 0.05f);
            var rts = cam.GetComponent<RtsCameraController>();
            if (rts == null) rts = cam.gameObject.AddComponent<RtsCameraController>();
            rts.Init(new float2(terrain.Map.HalfWidth, terrain.Map.HalfHeight), terrain.HeightAt, float2.zero);

            var forest = new GameObject("Forest").AddComponent<ForestRenderer>();
            forest.transform.SetParent(root.transform, false);
            forest.Build(terrain, cam);

            var units = new GameObject("Units").AddComponent<UnitRenderer>();
            units.transform.SetParent(root.transform, false);
            units.Init(terrain, rts);

            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-pj1-no-demo-units") < 0) SpawnDemoUnits();
        }

        /// <summary>화면 확인용 임시 부대: 가운데를 사이에 두고 두 팀이 마주 서서 싸운다.</summary>
        private static void SpawnDemoUnits()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null) return;
            var em = world.EntityManager;
            using var existing = em.CreateEntityQuery(typeof(Position), typeof(Team));
            if (!existing.IsEmpty) return;

            var archetype = em.CreateArchetype(typeof(Position), typeof(Team), typeof(Health), typeof(Fighter), typeof(AttackTarget));
            var rng = new Unity.Mathematics.Random(7);
            const int cols = 25;
            for (int team = 0; team < 2; team++)
            {
                using var batch = em.CreateEntity(archetype, DemoUnitsPerTeam, Unity.Collections.Allocator.Temp);
                for (int i = 0; i < batch.Length; i++)
                {
                    float2 p = new float2((i % cols - cols / 2) * 1.6f, (team == 0 ? -30f : 30f) + (i / cols) * 1.6f * (team == 0 ? -1 : 1));
                    p += rng.NextFloat2(-0.3f, 0.3f);
                    em.SetComponentData(batch[i], new Position { Value = p });
                    em.SetComponentData(batch[i], new Team { Value = (byte)team });
                    em.SetComponentData(batch[i], new Health { Value = 100f });
                    em.SetComponentData(batch[i], new Fighter { Damage = 8f, Range = 1.4f, Cooldown = 1.2f, Sight = 60f, Speed = 2.5f });
                }
            }
            Debug.Log($"[화면] 데모 부대 {DemoUnitsPerTeam * 2}기를 세움 (임시)");
        }
    }
}
