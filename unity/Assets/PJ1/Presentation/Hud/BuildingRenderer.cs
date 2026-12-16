using PJ1.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 건물 그리기 (1차, 단순한 모양): 종류마다 메시 하나(벽 + 팀 색 지붕), 인스턴싱으로 한 번에. 짓는 중이면 작고 어둡게.
    /// 내 건물은 늘, 적 건물은 내 시야 안일 때만 그린다.
    /// </summary>
    public sealed class BuildingRenderer : MonoBehaviour
    {
        private PlayGame _game;
        private InstanceBatch[] _batches;
        private NativeArray<InstanceData>[] _instances;

        public void Init(PlayGame game)
        {
            _game = game;
            var material = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Buildings" };
            material.SetFloat("_WalkFreq", 0f);
            // 종류마다 하나 + 산성 2단계 이상은 반경이 달라 단계마다 하나 더
            int kinds = BuildingCatalog.All.Count, batches = kinds + EconomyRules.MaxFortressLevel - 1;
            _batches = new InstanceBatch[batches];
            _instances = new NativeArray<InstanceData>[batches];
            for (int k = 0; k < batches; k++)
            {
                var mesh = k < kinds ? BuildMesh((BuildingKind)k) : FortressMesh(k - kinds + 2);
                _batches[k] = new InstanceBatch(mesh, material);
                _instances[k] = new NativeArray<InstanceData>(64, Allocator.Persistent);
            }
        }

        private void LateUpdate()
        {
            var field = _game != null ? _game.Battlefield : null;
            if (field == null || _batches == null) return;
            var vision = field.VisionOf(_game.PlayerTeam);
            var counts = new int[_batches.Length];
            float2 min = float.MaxValue, max = float.MinValue;
            foreach (var e in field.AllBuildingEntities())
            {
                var b = field.BuildingOf(e);
                byte team = field.TeamOf(e);
                var p = field.PositionOf(e);
                if (team != _game.PlayerTeam && !vision.IsVisible(p)) continue;
                int k = b.Kind == BuildingKind.Fortress && b.Level >= 2 ? BuildingCatalog.All.Count + b.Level - 2 : (int)b.Kind;
                if (counts[k] == _instances[k].Length)
                {
                    var bigger = new NativeArray<InstanceData>(_instances[k].Length * 2, Allocator.Persistent);
                    NativeArray<InstanceData>.Copy(_instances[k], bigger, _instances[k].Length);
                    _instances[k].Dispose();
                    _instances[k] = bigger;
                }
                var c = (Color)UnitRenderer.TeamColors[math.min(team, UnitRenderer.TeamColors.Length - 1)];
                if (!b.Complete) c = Color.Lerp(c, Color.gray, 0.5f) * 0.8f;
                c = c.linear;
                float scale = b.Complete ? 1f : 0.35f + 0.65f * b.Progress;
                _instances[k][counts[k]++] = new InstanceData
                {
                    PosYaw = new float4(p.x, _game.HeightAt(p), p.y, 0f),
                    Color = new float4(c.r, c.g, c.b, scale),
                    Anim = new float4(0f, 1f, 0f, 0f),
                };
                min = math.min(min, p);
                max = math.max(max, p);
            }
            var center = (min + max) * 0.5f;
            var bounds = new Bounds(new Vector3(center.x, 0, center.y), new Vector3(max.x - min.x + 20f, 200f, max.y - min.y + 20f));
            for (int k = 0; k < _batches.Length; k++)
            {
                _batches[k].Upload(_instances[k], counts[k]);
                if (counts[k] > 0) _batches[k].Draw(bounds);
            }
        }

        private void OnDestroy()
        {
            if (_batches == null) return;
            foreach (var b in _batches) b.Dispose();
            foreach (var i in _instances) if (i.IsCreated) i.Dispose();
        }

        /// <summary>종류별 모양: 벽은 고정 색, 지붕(깃발)은 팀 색으로 물든다. 크기는 건물 반경에 맞춘다.</summary>
        private static Mesh BuildMesh(BuildingKind kind)
        {
            var k = new MeshKit();
            float r = BuildingCatalog.Of(kind).Radius;
            var stone = new Color(0.62f, 0.58f, 0.52f);
            var wood = new Color(0.52f, 0.38f, 0.24f);
            switch (kind)
            {
                case BuildingKind.CommandCenter:
                    k.Prism(8, r * 0.95f, 0f, 5f, stone);
                    k.TeamTint = true;
                    k.Cone(8, r, 5f, 9.5f, Color.white);
                    break;
                case BuildingKind.Barracks:
                    k.Prism(4, r * 0.95f, 0f, 3.5f, wood);
                    k.TeamTint = true;
                    k.Cone(4, r, 3.5f, 6.5f, Color.white);
                    break;
                case BuildingKind.Farm:
                    k.Prism(4, r, 0f, 0.3f, new Color(0.72f, 0.62f, 0.3f));   // 밭: 낮은 경작지
                    k.Prism(6, 0.6f, 0.3f, 1.6f, wood);                       // 작은 창고
                    k.TeamTint = true;
                    k.Cone(6, 0.8f, 1.6f, 2.6f, Color.white);
                    break;
                case BuildingKind.Fortress:
                    return FortressMesh(1);
                default:   // 저장소
                    k.Prism(6, r * 0.95f, 0f, 3f, wood);
                    k.TeamTint = true;
                    k.Cone(6, r, 3f, 5f, Color.white);
                    break;
            }
            return k.ToMesh("Building_" + kind);
        }

        /// <summary>
        /// 산성: 반경 둘레에 뾰족한 나무 기둥(목책)을 촘촘히 세우고 동서남북에 성문, 한가운데 높은 망루와 팀 색 지붕.
        /// 산은 계단식이라 둘레가 한가운데보다 한 단계쯤 낮으므로 기둥을 땅속 깊이 내려 뜨지 않게 한다.
        /// </summary>
        private static Mesh FortressMesh(int level)
        {
            var k = new MeshKit();
            Fortress(k, EconomyRules.Fortress(level).Radius, new Color(0.52f, 0.38f, 0.24f), level);
            return k.ToMesh("Building_Fortress" + level);
        }

        private static void Fortress(MeshKit k, float r, Color wood, int level)
        {
            var dark = wood * 0.75f;
            dark.a = 1f;
            int posts = (int)(r * 7.2f);   // 기둥 간격 약 0.87m
            for (int i = 0; i < posts; i++)
            {
                float a = i * Mathf.PI * 2f / posts;
                var d = new Vector3(Mathf.Sin(a), 0f, -Mathf.Cos(a));   // i = 0 이 앞쪽(-z)
                var p = d * r;
                if (Mathf.Abs(p.x) < 2.4f || Mathf.Abs(p.z) < 2.4f) continue;   // 동서남북 성문 자리 (시뮬레이션 성문 2~3칸)
                k.Bar(p + Vector3.down * 6f, p + Vector3.up * 2.6f, 0.45f, i % 2 == 0 ? wood : dark);
                k.Bar(p + Vector3.up * 2.6f, p + Vector3.up * 3.1f, 0.2f, dark);   // 뾰족한 끝
            }
            // 동서남북 성문 기둥과 위 가로대
            for (int g = 0; g < 4; g++)
            {
                var rot = Quaternion.Euler(0f, 90f * g, 0f);
                var gl = rot * new Vector3(-2.4f, 0f, -r); var gr = rot * new Vector3(2.4f, 0f, -r);
                k.Bar(gl + Vector3.down * 6f, gl + Vector3.up * 3.4f, 0.6f, dark);
                k.Bar(gr + Vector3.down * 6f, gr + Vector3.up * 3.4f, 0.6f, dark);
                k.Bar(gl + Vector3.up * 3.2f, gr + Vector3.up * 3.2f, 0.5f, wood);
            }
            // 망루: 네 기둥, 엇갈린 버팀대, 발판, 팀 색 지붕
            float s = 1.3f + 0.2f * (level - 1), top = 7f + 2f * (level - 1);   // 단계가 오를수록 망루가 크고 높다
            var legs = new[] { new Vector3(-s, 0, -s), new Vector3(s, 0, -s), new Vector3(s, 0, s), new Vector3(-s, 0, s) };
            for (int i = 0; i < 4; i++)
            {
                var a = legs[i]; var b = legs[(i + 1) % 4];
                k.Bar(a * 1.25f + Vector3.down * 2f, a * 0.85f + Vector3.up * top, 0.35f, dark);
                k.Bar(a * 1.15f + Vector3.up * 1f, b * 0.95f + Vector3.up * 5f, 0.15f, wood);
            }
            k.Prism(4, s * 1.6f, top, top + 0.5f, wood);
            k.Cone(4, s * 1.6f, top + 0.5f, top + 0.55f, wood);   // 발판 윗면
            k.TeamTint = true;
            k.Cone(4, s * 1.9f, top + 1.6f, top + 3.4f, Color.white);
        }
    }
}
