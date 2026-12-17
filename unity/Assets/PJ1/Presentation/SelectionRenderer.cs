using PJ1.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 선택 표시: 선택된 유닛 발밑의 초록 고리(인스턴싱 한 번), 마우스로 끄는 동안의 드래그 사각형.
    /// <see cref="SelectionController"/> 의 Selected·DragRect 를 읽기만 한다.
    /// </summary>
    public sealed class SelectionRenderer : MonoBehaviour
    {
        private static readonly Color RingColor = new(0.35f, 1f, 0.35f);
        private static readonly Color DragFill = new(0.35f, 1f, 0.35f, 0.12f);
        private static readonly Color DragEdge = new(0.45f, 1f, 0.45f, 0.9f);
        private static readonly Color AttackEdge = new(1f, 0.4f, 0.3f, 0.9f);

        private PlayGame _game;
        private TerrainRenderer _terrain;
        private InstanceBatch _rings;
        private NativeArray<InstanceData> _instances;
        private Texture2D _white;

        public void Init(PlayGame game, TerrainRenderer terrain)
        {
            _game = game;
            _terrain = terrain;
            var material = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Selection Rings" };
            material.SetFloat("_WalkFreq", 0f);
            _rings = new InstanceBatch(BuildRingMesh(), material);
            _white = Texture2D.whiteTexture;
        }

        private void LateUpdate()
        {
            var field = _game != null ? _game.Battlefield : null;
            var selection = _game != null ? _game.Selection : null;
            if (field == null || selection == null || _rings == null) return;
            var list = selection.Selected;
            if (list.Count == 0) return;
            if (!_instances.IsCreated || _instances.Length < list.Count)
            {
                if (_instances.IsCreated) _instances.Dispose();
                _instances = new NativeArray<InstanceData>(math.ceilpow2(math.max(list.Count, 64)), Allocator.Persistent);
            }

            var em = field.EntityManager;
            float alpha = _game.TickAlpha;
            int n = 0;
            float2 min = float.MaxValue, max = float.MinValue;
            var c = RingColor.linear;
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                if (!em.Exists(e) || !em.HasComponent<UnitCore>(e)) continue;   // 죽은 유닛 (선택 쪽이 곧 정리한다)
                float2 p = math.lerp(em.GetComponentData<TickStart>(e).Value, em.GetComponentData<Position>(e).Value, alpha);
                float radius = math.max(em.GetComponentData<UnitCore>(e).Stats.Radius, 0.3f);
                _instances[n++] = new InstanceData
                {
                    PosYaw = new float4(p.x, _terrain.HeightAt(p) + 0.06f, p.y, 0f),
                    Color = new float4(c.r, c.g, c.b, radius * 0.95f),
                    Anim = new float4(0f, 1f, 0f, 0f),
                };
                min = math.min(min, p); max = math.max(max, p);
            }
            if (n == 0) return;
            _rings.Upload(_instances, n);
            var center = (min + max) * 0.5f;
            _rings.Draw(new Bounds(new Vector3(center.x, 0, center.y), new Vector3(max.x - min.x + 4f, 200f, max.y - min.y + 4f)));
        }

        /// <summary>드래그 사각형 (화면 좌표, 왼쪽 아래 원점 → GUI 는 왼쪽 위 원점).</summary>
        private void OnGUI()
        {
            var selection = _game != null ? _game.Selection : null;
            if (selection == null || Event.current.type != EventType.Repaint) return;
            if (selection.DragRect is not Rect r) return;
            var g = new Rect(r.xMin, Screen.height - r.yMax, r.width, r.height);
            var edge = selection.PendingAttackMove ? AttackEdge : DragEdge;
            var old = GUI.color;
            GUI.color = DragFill;
            GUI.DrawTexture(g, _white);
            GUI.color = edge;
            const float t = 1.5f;
            GUI.DrawTexture(new Rect(g.xMin, g.yMin, g.width, t), _white);
            GUI.DrawTexture(new Rect(g.xMin, g.yMax - t, g.width, t), _white);
            GUI.DrawTexture(new Rect(g.xMin, g.yMin, t, g.height), _white);
            GUI.DrawTexture(new Rect(g.xMax - t, g.yMin, t, g.height), _white);
            GUI.color = old;
        }

        private void OnDestroy()
        {
            _rings?.Dispose();
            if (_instances.IsCreated) _instances.Dispose();
        }

        /// <summary>반지름 1m 의 얇은 고리 (바닥에 눕힘, 위아래 양면). 크기는 개체 배율로 유닛 반지름에 맞춘다.</summary>
        private static Mesh BuildRingMesh()
        {
            var k = new MeshKit { TeamTint = true };   // 개체 색(초록)으로 물들인다
            const int segs = 20;
            const float r0 = 0.86f, r1 = 1f;
            for (int i = 0; i < segs; i++)
            {
                float a0 = i * math.PI * 2f / segs, a1 = (i + 1) * math.PI * 2f / segs;
                var i0 = new Vector3(math.cos(a0) * r0, 0, math.sin(a0) * r0);
                var o0 = new Vector3(math.cos(a0) * r1, 0, math.sin(a0) * r1);
                var i1 = new Vector3(math.cos(a1) * r0, 0, math.sin(a1) * r0);
                var o1 = new Vector3(math.cos(a1) * r1, 0, math.sin(a1) * r1);
                k.Quad(i0, o0, o1, i1, Color.white);
                k.Quad(i0, i1, o1, o0, Color.white);
            }
            return k.ToMesh("SelectionRing");
        }
    }
}
