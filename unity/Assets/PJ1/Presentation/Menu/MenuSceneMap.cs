using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Mathematics;

namespace PJ1.Presentation
{
    /// <summary>
    /// 첫 화면 뒤 장면의 땅과 길 (계산만, 화면 없이 시험한다). 무작위 맵이 아니라 구도를 정해 놓고 그린다:
    /// 왼쪽(메뉴 자리)은 잔잔한 강, 오른쪽은 산성이 선 산, 그 산을 도는 행군로. 자리는 화면 기준 (오른쪽 u, 안쪽 v, 미터)으로 적는다.
    /// </summary>
    public static class MenuSceneMap
    {
        public const int Cells = 144;   // 288m: 가장 넓은 21:9 화면에서도 맵 끝이 안 보인다 (시험이 지킨다)
        public const float Cell = 2f;

        /// <summary>카메라 방향 45도(<see cref="RtsCameraController.DefaultYaw"/>)에서 화면 오른쪽·안쪽.</summary>
        static readonly float2 Right = math.normalize(new float2(1f, -1f)), Ahead = math.normalize(new float2(1f, 1f));
        public static float2 At(float u, float v) => Right * u + Ahead * v;
        public static float2 ToScreen(float2 p) => new float2(math.dot(p, Right), math.dot(p, Ahead));

        /// <summary>산성 자리와 산의 단계별 반지름 (꼭대기 4단은 산성 바닥 10m 가 들어가고도 남는다).</summary>
        public static readonly float2 Fort = At(17f, 15f);
        static readonly float[] HillRadius = { 27f, 22.5f, 18f, 13.5f };
        public const float FortRadius = 10f;

        /// <summary>산 앞자락의 마을 (건물 반지름 4m 안팎).</summary>
        public static readonly (BuildingKind Kind, float2 At)[] Village =
        {
            (BuildingKind.Farm, At(1f, -14.5f)), (BuildingKind.Farm, At(10f, -17f)), (BuildingKind.Storehouse, At(20f, -17.5f)), (BuildingKind.Lodge, At(29f, -15f)),
        };

        // ── 행군로: 산을 도는 닫힌 길 ──
        const int Steps = 720;
        public const float RoadHalfWidth = 3.2f;
        static readonly float2 RoadCenter = At(16f, 9f);
        static readonly float2[] _road = new float2[Steps + 1];
        static readonly float[] _length = new float[Steps + 1];

        /// <summary>한 바퀴 길이 (m).</summary>
        public static float RoadLength => _length[Steps];

        static MenuSceneMap()
        {
            for (int i = 0; i <= Steps; i++)
            {
                float a = -2f * math.PI * i / Steps;   // 앞쪽을 오른쪽에서 왼쪽으로 지난다
                float wave = 1f + 0.035f * math.sin(3f * a + 0.6f);   // 자로 그은 타원으로 안 보이게
                _road[i] = RoadCenter + At(39f * math.cos(a) * wave, 38f * math.sin(a) * wave);
                if (i > 0) _length[i] = _length[i - 1] + math.distance(_road[i - 1], _road[i]);
            }
        }

        /// <summary>길을 따라 distance m 간 자리와 가는 방향 (한 바퀴를 넘으면 이어서 돈다).</summary>
        public static (float2 Position, float2 Forward) Road(float distance)
        {
            distance -= math.floor(distance / RoadLength) * RoadLength;
            int lo = 0, hi = Steps;
            while (hi - lo > 1) { int mid = (lo + hi) / 2; if (_length[mid] <= distance) lo = mid; else hi = mid; }
            float t = (distance - _length[lo]) / (_length[hi] - _length[lo]);
            float2 Dir(int i) => math.normalize(_road[(i + 1) % Steps] - _road[(i - 1 + Steps) % Steps]);
            return (math.lerp(_road[lo], _road[hi], t), math.normalize(math.lerp(Dir(lo), Dir(hi % Steps), t)));
        }

        public static float RoadDistance(float2 p)
        {
            float best = float.MaxValue;
            for (int i = 0; i < Steps; i += 3) best = math.min(best, math.distancesq(p, _road[i]));
            return math.sqrt(best);
        }

        /// <summary>강 가운데 선: 화면 안쪽으로 갈수록 왼쪽으로 휘어 간다.</summary>
        public static float RiverU(float v) => -42f - 0.10f * v + 5f * math.sin(v * 0.055f) + 2f * math.sin(v * 0.13f + 1f);

        public static TerrainMap Create()
        {
            var map = new TerrainMap(Cells, Cells, Cell, TerrainType.Field);
            for (int y = 0; y < Cells; y++)
                for (int x = 0; x < Cells; x++)
                {
                    float2 p = map.CenterOf(x, y), s = ToScreen(p);
                    float bump = noise.snoise(p * 0.06f) * 2.2f + noise.snoise(p * 0.17f + 9f) * 0.8f;   // 산자락·물가가 반듯하지 않게
                    if (math.abs(s.x - RiverU(s.y)) < 8f + bump * 0.6f) { map[x, y] = TerrainType.Valley; continue; }
                    float road = RoadDistance(p);
                    float hill = math.distance(p, Fort);
                    float edge = hill + bump * math.saturate((hill - FortRadius - 1f) / 8f);   // 산성 바닥은 고르게
                    if (edge < HillRadius[0] && road > RoadHalfWidth + 1f)
                    {
                        map[x, y] = TerrainType.Mountain;
                        int level = 1;
                        while (level < HillRadius.Length && edge < HillRadius[level]) level++;
                        map.SetMountainLevel(x, y, level);
                        continue;
                    }
                    if (road < 2.2f) { map[x, y] = TerrainType.DirtRoad; continue; }
                    if (road < RoadHalfWidth + 2.5f) continue;
                    if (NearVillage(p, 7f)) continue;
                    // 숲: 길 바깥은 빽빽하게, 카메라 앞쪽(아래)은 행군을 가리지 않게 성기게, 산 기슭 뒤쪽은 조금
                    bool outside = math.distance(p, RoadCenter) > 38f;
                    float wood = noise.snoise(p * 0.028f + 40f) * 0.7f + noise.snoise(p * 0.09f) * 0.3f;
                    float need = !outside ? (s.y > Screen(Fort).y ? 0.15f : 0.55f) : s.y < -28f ? 0.3f : s.x < -20f ? 0.35f : -0.05f;
                    if (wood > need) map[x, y] = TerrainType.Forest;
                }
            return map;
        }

        static float2 Screen(float2 p) => ToScreen(p);
        static bool NearVillage(float2 p, float reach)
        {
            foreach (var b in Village) if (math.distance(p, b.At) < reach) return true;
            return false;
        }

        // ── 카메라: 같은 타원을 천천히 돈다 ──
        public const float CameraSeconds = 96f, CameraSize = 27f;

        /// <summary>t 초의 화면 가운데(지면)와 크기(세로 절반, m). <see cref="CameraSeconds"/> 마다 같은 자리로 돌아온다.</summary>
        public static (float2 Focus, float Size) Camera(float t)
        {
            float a = 2f * math.PI * t / CameraSeconds;
            return (At(2f + 7f * math.sin(a), 6.2f + 3f * math.cos(a)), CameraSize + 2f * math.sin(a + 0.9f));
        }

        // ── 행군하는 무리 ──
        public const float MarchSpeed = 2.4f;   // m/초

        /// <summary>무리 하나: 길을 따라 앞에서부터 줄지어 간다.</summary>
        public readonly struct Column
        {
            public readonly float Start, RowGap, FileGap;
            public readonly int Files;
            public readonly (string Unit, int Rows)[] Blocks;
            public Column(float start, int files, float rowGap, float fileGap, params (string, int)[] blocks) { Start = start; Files = files; RowGap = rowGap; FileGap = fileGap; Blocks = blocks; }
        }

        public readonly struct Marcher
        {
            public readonly string Unit; public readonly float Along, Side;
            public Marcher(string unit, float along, float side) { Unit = unit; Along = along; Side = side; }
        }

        /// <summary>보병대 맨 앞이 처음 서는 곳: 장면이 밝아질 때 산 앞쪽 길을 지나고 있게 (길 오른쪽 끝에서 잰 거리, m).</summary>
        const float Front = 72f;

        /// <summary>두 무리: 보병대(검·창·활)와 기병대가 길 반대편에서 돈다. 품질 "낮음"(0)은 줄 수를 줄인다.</summary>
        public static List<Marcher> March(int quality)
        {
            float half = RoadLength * 0.5f;
            var columns = new[]
            {
                new Column(Front, 4, 1.35f, 1.15f, ("swordsman", 12), ("spearman", 14), ("longbow", 10)),
                new Column(Front + half, 3, 2.7f, 1.7f, ("lancer", 6), ("sword_cav", 7)),
            };
            var list = new List<Marcher>();
            var jitter = new Unity.Mathematics.Random(20261227u);
            foreach (var c in columns)
            {
                float back = 0f;
                foreach (var (unit, full) in c.Blocks)
                {
                    int rows = quality <= 0 ? (full + 1) / 2 : full;
                    for (int r = 0; r < rows; r++, back += c.RowGap)
                        for (int f = 0; f < c.Files; f++)
                        {
                            float2 off = jitter.NextFloat2(-0.13f, 0.13f);   // 자로 잰 줄로 안 보이게
                            list.Add(new Marcher(unit, c.Start - back + off.x, (f - (c.Files - 1) * 0.5f) * c.FileGap + off.y));
                        }
                    back += 2.2f;   // 병종 사이 틈
                }
            }
            return list;
        }
    }
}
