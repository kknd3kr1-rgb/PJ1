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
            int kinds = BuildingCatalog.All.Count;
            _batches = new InstanceBatch[kinds];
            _instances = new NativeArray<InstanceData>[kinds];
            for (int k = 0; k < kinds; k++)
            {
                _batches[k] = new InstanceBatch(BuildMesh((BuildingKind)k), material);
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
                int k = (int)b.Kind;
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
                default:   // 저장소
                    k.Prism(6, r * 0.95f, 0f, 3f, wood);
                    k.TeamTint = true;
                    k.Cone(6, r, 3f, 5f, Color.white);
                    break;
            }
            return k.ToMesh("Building_" + kind);
        }
    }
}
