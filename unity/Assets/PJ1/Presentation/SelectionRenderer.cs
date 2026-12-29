using PJ1.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 선택 표시: 선택된 유닛 발밑의 초록 고리(인스턴싱 한 번), 머리 위 체력 막대(인스턴싱 한 번, 고른 유닛만, 많이 고르면 다친 유닛만), 마우스로 끄는 동안의 드래그 사각형.
    /// <see cref="SelectionController"/> 의 Selected·DragRect 를 읽기만 한다.
    /// </summary>
    public sealed class SelectionRenderer : MonoBehaviour
    {
        // 색약용 색에서는 풀밭의 초록과 갈리게 밝은 하늘색
        public static Color RingColor => AccessibilityOptions.SafeColors ? new(0.45f, 0.95f, 1f) : new(0.35f, 1f, 0.35f);
        private static Color DragFill => AccessibilityOptions.SafeColors ? new(0.45f, 0.95f, 1f, 0.12f) : new(0.35f, 1f, 0.35f, 0.12f);
        private static Color DragEdge => AccessibilityOptions.SafeColors ? new(0.55f, 0.97f, 1f, 0.9f) : new(0.45f, 1f, 0.45f, 0.9f);
        private static readonly Color AttackEdge = new(1f, 0.4f, 0.3f, 0.9f);

        private PlayGame _game;
        private TerrainRenderer _terrain;
        private InstanceBatch _rings, _bars;
        private Material _barMaterial;
        private NativeArray<InstanceData> _instances, _barInstances;

        /// <summary>체력 막대 높이 (발밑에서, m): 보병·기병.</summary>
        public const float BarHeight = 1.25f, MountedBarHeight = 1.9f;

        /// <summary>이만큼 넘게 고르면 체력이 <see cref="HealthyRatio"/> 이상인 유닛의 막대는 그리지 않는다 (막대가 무리를 덮지 않게, 부대 체력은 부대 카드에 있다).</summary>
        public const int CrowdedCount = 25;
        public const float HealthyRatio = 0.9f;

        public static bool ShowBar(int selected, float hp) => selected < CrowdedCount || hp < HealthyRatio;

        /// <summary>체력 막대 크기 (1080p 픽셀). 유닛 한 명 폭(약 1m)을 넘지 않게 줌에 맞춘다: 기본 줌(40) 12×3, 줌 20 부터 24×4, 가장 커도 26×4.</summary>
        public static Vector2 BarPixels(float orthographicSize)
        {
            float width = Mathf.Clamp(540f / Mathf.Max(orthographicSize, 1f) * 0.9f, 10f, 26f);
            return new Vector2(Mathf.Round(width), width < 18f ? 3f : 4f);
        }

        /// <summary>남은 체력 비율 → 막대 색 (초록 → 노랑 → 빨강, sRGB). 색약용 색에서는 파랑 → 노랑 → 어두운 빨강.</summary>
        public static Color HealthColor(float f)
        {
            bool safe = AccessibilityOptions.SafeColors;
            var half = new Color(0.95f, 0.85f, 0.2f);
            return f > 0.5f
                ? Color.Lerp(half, safe ? new Color(0.35f, 0.62f, 1f) : new Color(0.3f, 0.9f, 0.3f), (f - 0.5f) * 2f)
                : Color.Lerp(safe ? new Color(0.75f, 0.1f, 0.08f) : new Color(0.9f, 0.2f, 0.15f), half, f * 2f);
        }
        private static readonly int BarSizeId = Shader.PropertyToID("_Size");
        private Texture2D _white;

        public void Init(PlayGame game, TerrainRenderer terrain)
        {
            _game = game;
            _terrain = terrain;
            var material = new Material(Resources.Load<Shader>("PJ1/Instanced")) { name = "PJ1 Selection Rings" };
            material.SetFloat("_WalkFreq", 0f);
            _rings = new InstanceBatch(BuildRingMesh(), material);
            // 부대 테두리(FormationOutline)보다 나중에: 선이 막대를 가리지 않게
            _barMaterial = new Material(Resources.Load<Shader>("PJ1/HealthBar")) { name = "PJ1 Health Bars", renderQueue = FormationOutline.Queue + 1 };
            _bars = new InstanceBatch(BuildBarMesh(), _barMaterial);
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
                if (_instances.IsCreated) { _instances.Dispose(); _barInstances.Dispose(); }
                _instances = new NativeArray<InstanceData>(math.ceilpow2(math.max(list.Count, 64)), Allocator.Persistent);
                _barInstances = new NativeArray<InstanceData>(_instances.Length, Allocator.Persistent);
            }

            var em = field.EntityManager;
            float alpha = _game.TickAlpha;
            int n = 0, bars = 0;
            float2 min = float.MaxValue, max = float.MinValue;
            var c = RingColor.linear;
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                if (!em.Exists(e) || !em.HasComponent<UnitCore>(e)) continue;   // 죽은 유닛 (선택 쪽이 곧 정리한다)
                float2 p = math.lerp(em.GetComponentData<TickStart>(e).Value, em.GetComponentData<Position>(e).Value, alpha);
                var stats = em.GetComponentData<UnitCore>(e).Stats;
                float radius = math.max(stats.Radius, 0.3f);
                float ground = _terrain.HeightAt(p);
                float hp = stats.MaxHp > 0 ? math.saturate(em.GetComponentData<Health>(e).Value / stats.MaxHp) : 1f;
                if (ShowBar(list.Count, hp))
                {
                    var hc = HealthColor(hp).linear;
                    _barInstances[bars++] = new InstanceData
                    {
                        PosYaw = new float4(p.x, ground + (stats.Mounted ? MountedBarHeight : BarHeight), p.y, 0f),
                        Color = new float4(hc.r, hc.g, hc.b, 1f),
                        Anim = new float4(hp, 0f, 0f, 0f),
                    };
                }
                _instances[n++] = new InstanceData
                {
                    PosYaw = new float4(p.x, ground + 0.06f, p.y, 0f),
                    Color = new float4(c.r, c.g, c.b, radius * 0.95f),
                    Anim = new float4(0f, 1f, 0f, 0f),
                };
                min = math.min(min, p); max = math.max(max, p);
            }
            if (n == 0) return;
            _rings.Upload(_instances, n);
            var center = (min + max) * 0.5f;
            var bounds = new Bounds(new Vector3(center.x, 0, center.y), new Vector3(max.x - min.x + 4f, 200f, max.y - min.y + 4f));
            _rings.Draw(bounds);
            if (bars == 0) return;
            var cam = selection.Camera != null ? selection.Camera : Camera.main;
            if (cam != null && cam.orthographic) _barMaterial.SetVector(BarSizeId, BarPixels(cam.orthographicSize));
            _bars.Upload(_barInstances, bars);
            _bars.Draw(bounds);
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
            float t = Mathf.Max(1.5f, 1.5f * Screen.height / 1080f);   // 4K 에서도 보이게
            GUI.DrawTexture(new Rect(g.xMin, g.yMin, g.width, t), _white);
            GUI.DrawTexture(new Rect(g.xMin, g.yMax - t, g.width, t), _white);
            GUI.DrawTexture(new Rect(g.xMin, g.yMin, t, g.height), _white);
            GUI.DrawTexture(new Rect(g.xMax - t, g.yMin, t, g.height), _white);
            GUI.color = old;
        }

        private void OnDestroy()
        {
            _rings?.Dispose();
            _bars?.Dispose();
            if (_instances.IsCreated) { _instances.Dispose(); _barInstances.Dispose(); }
        }

        /// <summary>체력 막대: uv 0~1 네모 하나 (위치는 셰이더가 화면 픽셀로 정한다).</summary>
        private static Mesh BuildBarMesh()
        {
            var m = new Mesh { name = "HealthBar" };
            m.SetVertices(new[] { Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero });
            m.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) });
            m.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 1000f);
            return m;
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
