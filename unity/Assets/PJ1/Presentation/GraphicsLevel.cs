using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 그래픽 품질 단계마다 줄이는 것 (기획 2026-12-27, 표는 docs/graphics-quality.md). 그리기만 바꾸고 시뮬레이션은 읽지도 쓰지도 않는다.
    /// 높음은 이 표가 생기기 전 모습과 같은 값이다. 모두 그릴 때마다 읽으므로 게임 중에 바꾸면 바로 보인다 (다시 심거나 굽지 않음).
    /// </summary>
    public sealed class GraphicsLevel
    {
        /// <summary>화면 해상도 배율 (HUD 는 늘 원래 해상도). 보통 0.9: 첫 측정에서 보통이 높음과 차이가 없었다.</summary>
        public float RenderScale { get; private set; }
        /// <summary>지형 셰이더를 간단히: 절벽 옆면 무늬·물가 자갈·물결 자국·안개 가장자리 흔들기를 줄인다 (키워드 <see cref="SimpleTerrainKeyword"/>).</summary>
        public bool SimpleTerrain { get; private set; }
        /// <summary>화면 세로 크기(직교)가 이보다 작게 줌인하면 자세한 나무·소품 (0 = 늘 간단한 모양). 돌아갈 때는 4 더 커야 한다.</summary>
        public float NatureLod0Below { get; private set; }
        /// <summary>숲 가장자리 덤불을 그리는지.</summary>
        public bool ForestBushes { get; private set; }
        /// <summary>꽃·키 큰 풀·풀포기까지 그리는지 (아니면 바위·덤불만: 바위는 유닛을 가리는 판정에 쓰여 늘 그린다).</summary>
        public bool SmallProps { get; private set; }
        /// <summary>화면 안 유닛이 이보다 많으면 한 단계 간단한 유닛 (<see cref="UnitRenderer.ChooseLod(float, int, int)"/>).</summary>
        public int Lod0MaxUnits { get; private set; }
        public int Lod1MaxUnits { get; private set; }
        /// <summary>유닛 1m 가 이 배만큼 더 크게 보여야 자세한 모양을 쓴다.</summary>
        public float UnitPixelsScale { get; private set; }
        /// <summary>한 틱에 새로 띄우는 전투 효과 수, 떠 있을 수 있는 알 수.</summary>
        public int EffectsPerTick { get; private set; }
        public int Particles { get; private set; }

        public const string SimpleTerrainKeyword = "PJ1_TERRAIN_SIMPLE";
        public const float NatureLodGap = 4f;

        public static readonly GraphicsLevel Low = new()
        {
            RenderScale = 0.8f, SimpleTerrain = true, NatureLod0Below = 0f, ForestBushes = false, SmallProps = false,
            Lod0MaxUnits = 150, Lod1MaxUnits = 800, UnitPixelsScale = 1.4f, EffectsPerTick = 30, Particles = 2000,
        };
        public static readonly GraphicsLevel Medium = new()
        {
            RenderScale = 0.9f, SimpleTerrain = false, NatureLod0Below = 16f, ForestBushes = true, SmallProps = true,
            Lod0MaxUnits = 250, Lod1MaxUnits = 1500, UnitPixelsScale = 1.15f, EffectsPerTick = 55, Particles = 4000,
        };
        public static readonly GraphicsLevel High = new()
        {
            RenderScale = 1f, SimpleTerrain = false, NatureLod0Below = 22f, ForestBushes = true, SmallProps = true,
            Lod0MaxUnits = UnitRenderer.Lod0MaxUnits, Lod1MaxUnits = UnitRenderer.Lod1MaxUnits, UnitPixelsScale = 1f,
            EffectsPerTick = FxEffects.MaxSpawnPerTick, Particles = SoftParticles.MaxParticles,
        };

        public static GraphicsLevel Of(int quality) => quality <= 0 ? Low : quality == 1 ? Medium : High;

        /// <summary>나무·소품 LOD: 앞에 쓰던 것(now)과 화면 크기로 고른다. 문턱을 둘로 나눠 깜빡이지 않는다.</summary>
        public int NatureLod(int now, float orthographicSize)
            => orthographicSize < NatureLod0Below ? 0 : now == 0 && NatureLod0Below > 0f && orthographicSize <= NatureLod0Below + NatureLodGap ? 0 : 1;
    }

    /// <summary>인스턴싱으로 그린 양 (<see cref="InstanceBatch"/>·<see cref="MultiMeshBatch"/>). 유니티 기록기가 이 그리기를 세지 않아 성능 측정 도구가 쓴다.</summary>
    public static class DrawTally
    {
        public static int Calls { get; private set; }
        public static long Triangles { get; private set; }

        public static void Reset() { Calls = 0; Triangles = 0; }
        internal static void Add(Mesh mesh, int instances) { Calls++; Triangles += (long)mesh.GetIndexCount(0) / 3 * instances; }
    }
}
