using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>짓는 중 비계와 손상 단계의 모양·자리 (값은 <see cref="BuildingLook"/>).</summary>
    public sealed partial class BuildingRenderer
    {
        /// <summary>건물 메시에서 잰 몸집: 지붕 꼭대기 높이(깃대 빼고)와 벽·지붕이 덮는 네모 (마당·깃발 빼고).</summary>
        private struct Body { public float Top; public float2 Center, Half; }

        private static Body Measure(Mesh mesh)
        {
            var v = mesh.vertices; var uv = new List<Vector2>(); mesh.GetUVs(0, uv);
            float top = 0f; float2 lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; i + 2 < v.Length; i += 3)
            {
                int mat = (int)((uv[i].y + 0.01f) * 0.5f);
                float slope = math.abs(math.normalizesafe(math.cross(v[i + 1] - v[i], v[i + 2] - v[i])).y);
                bool roof = (mat == 1 || mat == 3 || mat == 5) && slope > 0.3f && slope < 0.95f;
                if (!roof && mat != 2) continue;   // 2 = 회벽
                for (int j = i; j < i + 3; j++)
                {
                    if (roof) top = math.max(top, v[j].y);
                    if (v[j].y < 1f) continue;
                    lo = math.min(lo, new float2(v[j].x, v[j].z)); hi = math.max(hi, new float2(v[j].x, v[j].z));
                }
            }
            var b = mesh.bounds;
            if (top < 1f) top = math.max(1f, b.max.y * 0.8f);
            if (lo.x > hi.x) { lo = new float2(b.min.x, b.min.z); hi = new float2(b.max.x, b.max.z); }
            return new Body { Top = top, Center = (lo + hi) * 0.5f, Half = (hi - lo) * 0.5f };
        }

        /// <summary>건물 둘레에 비계를 height 까지 쌓는다.</summary>
        private void Scaffold(float2 p, float y, in Body body, float height, int[] counts)
        {
            int levels = BuildingLook.ScaffoldLevels(height, body.Top, math.cmax(body.Half));
            for (int side = 0; side < 4; side++)
            {
                float along = side % 2 == 0 ? body.Half.x : body.Half.y, off = (side % 2 == 0 ? body.Half.y : body.Half.x) + 0.2f;
                int bays = math.max(1, (int)math.round(along * 2f / BuildingLook.ScaffoldBay));
                float yaw = side * math.PI * 0.5f, step = along * 2f / bays;
                for (int i = 0; i < bays; i++)
                {
                    var at = p + body.Center + Rotate(new float2((i + 0.5f) * step - along, -off), yaw);
                    for (int l = 0; l < levels; l++)
                        Add(_scaffold, counts, new float4(at.x, y + l * BuildingLook.ScaffoldLevel, at.y, yaw), new float4(1f, 1f, 1f, 1f));
                }
            }
        }

        /// <summary>발치에 떨어진 기와·들보 더미. 자리는 건물 자리에서 정해 프레임마다 같다.</summary>
        private void Debris(float2 p, in Body body, int stage, int[] counts)
        {
            uint seed = math.hash(new int2((int)(p.x * 10f), (int)(p.y * 10f)));
            for (int i = 0; i < BuildingLook.DebrisPiles(stage); i++)
            {
                uint h = math.hash(new uint2(seed, (uint)i));
                float along = (h % 1000) / 500f - 1f, yaw = (h / 1000 % 628) / 100f;
                int side = (int)((seed + (uint)i) % 4);   // 네 면에 고루
                var local = side % 2 == 0 ? new float2(along * body.Half.x, body.Half.y + 0.5f) : new float2(body.Half.x + 0.5f, along * body.Half.y);
                var at = p + body.Center + (side < 2 ? -local : local);
                Add(_debris, counts, new float4(at.x, _game.HeightAt(at), at.y, yaw), new float4(1f, 1f, 1f, (stage == 1 ? 0.8f : 1.15f) + (h >> 24) / 900f), stage == 1 ? 0.35f : 0.6f);
            }
        }

        private static Mesh Make(string name, System.Action<MeshKit> shape) { var k = NewKit(); shape(k); return k.ToMesh(name); }

        /// <summary>비계 한 칸 (바깥이 -z): 통나무 기둥 둘, 가로대, 어긋난 버팀대, 안쪽 발판.</summary>
        private static void ScaffoldShape(MeshKit k)
        {
            const float w = BuildingLook.ScaffoldBay, h = BuildingLook.ScaffoldLevel;
            k.Bar(new Vector3(-w * 0.5f, 0, 0), new Vector3(-w * 0.5f, h, 0), 0.13f, TimberCol);
            k.Bar(new Vector3(-w * 0.5f, h - 0.1f, 0), new Vector3(w * 0.5f, h - 0.1f, 0), 0.1f, TimberCol);
            k.Bar(new Vector3(-w * 0.5f, 0.1f, -0.04f), new Vector3(w * 0.5f, h - 0.15f, -0.04f), 0.07f, TimberDark);
            k.Quad(new Vector3(-w * 0.5f, h - 0.03f, 0), new Vector3(-w * 0.5f, h - 0.03f, 0.34f), new Vector3(w * 0.5f, h - 0.03f, 0.34f), new Vector3(w * 0.5f, h - 0.03f, 0), PlankCol);   // 발판
            k.Quad(new Vector3(-w * 0.5f, h - 0.03f, 0), new Vector3(w * 0.5f, h - 0.03f, 0), new Vector3(w * 0.5f, h - 0.16f, 0), new Vector3(-w * 0.5f, h - 0.16f, 0), PlankCol);
        }

        private static readonly Color PlankCol = new(0.64f, 0.5f, 0.32f);   // 새로 켠 널 (묵은 기둥보다 밝게)

        /// <summary>떨어진 기와·돌·숯이 된 들보 더미 (지름 약 1.8m).</summary>
        private static void DebrisShape(MeshKit k)
        {
            var rng = new Unity.Mathematics.Random(20261227);
            Cone(k, Vector3.zero, 7, 0.85f, -0.05f, 0.34f, StoneDark);
            for (int i = 0; i < 9; i++)   // 깨진 기와
            {
                float a = rng.NextFloat(0f, 6.28f), d = rng.NextFloat(0.15f, 0.95f), r = rng.NextFloat(0f, 3.1f), s = rng.NextFloat(0.16f, 0.27f);
                var c = new Vector3(math.cos(a) * d, 0.08f + 0.3f * (1f - d), math.sin(a) * d);
                var u = new Vector3(math.cos(r), rng.NextFloat(-0.4f, 0.4f), math.sin(r)) * s; var v = new Vector3(-math.sin(r), 0.25f, math.cos(r)) * s * 0.7f;
                k.Quad(c - u - v, c - u + v, c + u + v, c + u - v, i % 3 == 0 ? RidgeCol : TileCol);
            }
            for (int i = 0; i < 3; i++)   // 돌
            {
                float a = i * 2.1f + 0.4f;
                Box(k, new Vector3(math.cos(a) * 0.6f, 0.1f, math.sin(a) * 0.6f), new Vector3(0.36f, 0.28f, 0.3f), GraniteCol);
            }
            k.Bar(new Vector3(-0.9f, 0.05f, -0.3f), new Vector3(0.5f, 0.62f, 0.25f), 0.13f, CharCol);
            k.Bar(new Vector3(0.75f, 0.04f, -0.55f), new Vector3(-0.35f, 0.5f, 0.4f), 0.12f, TimberDark);
        }

        private static readonly Color CharCol = new(0.13f, 0.1f, 0.08f);

        /// <summary>
        /// 무너진 성벽 조각 (<see cref="WallMesh"/> 와 같은 자리·길이): 여장이 떨어지고 윗단이 이 빠진 모양, 바깥 발치에 떨어진 돌.
        /// 규칙으로는 여전히 막힌 벽이라 지나갈 수 있어 보이지 않게 몸체는 1.3m 까지 남긴다.
        /// </summary>
        private static void WallBrokenShape(MeshKit k)
        {
            const float w = WallPiece;
            void Block(float x0, float x1, float top, float z0, float z1) => Box(k, new Vector3((x0 + x1) * 0.5f, (top - 2.4f) * 0.5f, (z0 + z1) * 0.5f), new Vector3(x1 - x0, top + 2.4f, z1 - z0), GraniteCol);
            Block(-w * 0.5f, -0.3f, 2.1f, -0.75f, 0.75f);
            Block(-0.3f, 0.3f, 1.65f, -0.6f, 0.75f);
            Block(0.3f, w * 0.5f, 1.3f, -0.7f, 0.75f);
            Box(k, new Vector3(0.2f, 1.72f, 0.45f), new Vector3(0.7f, 0.45f, 0.5f), StoneCol);                 // 남은 안쪽 돌
            Box(k, new Vector3(-0.58f, 2.35f, -0.52f), new Vector3(0.4f, 0.5f, 0.4f), GraniteCol);             // 반쯤 남은 여장
            foreach (var (x, z, s) in new[] { (-0.45f, -1.15f, 0.42f), (0.25f, -1.35f, 0.55f), (0.6f, -1.0f, 0.38f), (0.0f, -1.8f, 0.3f) })
                Box(k, new Vector3(x, s * 0.3f, z), new Vector3(s * 1.25f, s, s), z < -1.5f ? StoneDark : GraniteCol);
            k.Quad(new Vector3(-0.3f, 0.75f, -0.95f), new Vector3(0.25f, 0.55f, -1.2f), new Vector3(0.35f, 0.1f, -1.6f), new Vector3(-0.35f, 0.25f, -1.45f), RidgeCol);   // 미끄러진 덮개 기와
        }

        /// <summary>부러진 통나무 울타리 조각 (<see cref="LogWallMesh"/> 와 같은 자리): 들쭉날쭉 부러지고 하나는 밖으로 넘어졌다.</summary>
        private static void LogBrokenShape(MeshKit k)
        {
            const float w = WallPiece; const int logs = 4;
            Box(k, new Vector3(0, -0.95f, 0), new Vector3(w, 2.5f, 0.9f), StoneCol);
            float[] tops = { 2.5f, 1.35f, 1.0f, 1.9f };
            for (int i = 0; i < logs; i++)
            {
                float x = (i - (logs - 1) * 0.5f) * w / logs, h = tops[i], e = w / logs * 0.5f;
                Box(k, new Vector3(x, (h + 0.2f) * 0.5f, 0), new Vector3(w / logs, h - 0.2f, 0.4f), i % 2 == 0 ? TimberCol : TimberDark);
                k.Tri(new Vector3(x - e, h, -0.2f), new Vector3(x + e, h, -0.2f), new Vector3(x + e * 0.6f, h + 0.45f, 0.15f), CharCol);   // 쪼개진 끝
                k.Tri(new Vector3(x + e, h, 0.2f), new Vector3(x - e, h, 0.2f), new Vector3(x - e * 0.5f, h + 0.3f, 0f), CharCol);
            }
            k.Bar(new Vector3(-0.1f, 1.0f, -0.3f), new Vector3(0.75f, 0.15f, -1.9f), 0.34f, TimberCol);
            k.Bar(new Vector3(-w * 0.5f, 1.75f, -0.25f), new Vector3(-0.1f, 1.45f, -0.3f), 0.16f, TimberDark);
        }
    }
}
