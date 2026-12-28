using System;
using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace PJ1.Presentation
{
    /// <summary>
    /// 연습 미션의 "표시한 곳" (docs/tutorial-missions.md): 땅에는 천천히 도는 금색 점선 고리와 위에서 까딱이는 화살표, 미니맵에는 깜빡이는 점.
    /// 어디를 표시할지는 <see cref="Source"/> 가 프레임마다 알려 주고 여기서는 그리기만 한다. 고리 반지름은 판정 반지름 그대로다.
    /// </summary>
    public sealed class MissionMarkers : MonoBehaviour
    {
        public const int MaxMarks = 8, MinDashes = 12, MaxDashes = 64;
        const float DashFill = 0.62f, SpinRadiansPerSecond = 0.25f, BlinkSeconds = 1.2f;

        public static readonly Color MarkColor = new(1f, 0.8f, 0.25f), ReachedColor = new(0.45f, 0.8f, 0.45f);

        /// <summary>지금 판의 표시 (미션이 아니면 null).</summary>
        public static MissionMarkers Current { get; private set; }

        /// <summary>지금 표시할 곳들. null 을 돌려주면 아무것도 그리지 않는다.</summary>
        public Func<IReadOnlyList<MissionMark>> Source { get; set; }

        /// <summary>시계 (초). 미리보기·시험은 정해진 시간을 넣는다.</summary>
        public Func<float> Clock { get; set; }
        float Now => Clock?.Invoke() ?? Time.unscaledTime;   // 일시정지 중에도 갈 곳이 살아 있게

        /// <summary>지난 프레임에 그린 고리 조각·화살표 수 (시험용).</summary>
        public int DashCount { get; private set; }
        public int ArrowCount { get; private set; }

        PlayGame _game;
        InstanceBatch _dashes, _arrows;
        NativeArray<InstanceData> _dashData, _arrowData;
        Mesh _dashMesh, _arrowMesh;
        Material _dashMaterial, _arrowMaterial;

        /// <summary>판을 차린 뒤 한 번 부른다. 판의 화면 묶음과 함께 지워지게 하려면 parent 를 준다.</summary>
        public static MissionMarkers Attach(PlayGame game, Func<IReadOnlyList<MissionMark>> source, Transform parent = null)
        {
            var m = new GameObject("PJ1 Mission Marks").AddComponent<MissionMarkers>();
            if (parent != null) m.transform.SetParent(parent, false);
            m._game = game;
            m.Source = source;
            m.Build();
            Current = m;
            return m;
        }

        void Build()
        {
            var shader = Resources.Load<Shader>("PJ1/Instanced");
            _dashMaterial = new Material(shader) { name = "PJ1 Mission Ring" };
            _dashMaterial.SetFloat("_WalkFreq", 0f);
            _arrowMaterial = new Material(shader) { name = "PJ1 Mission Arrow", renderQueue = 3100 };
            _arrowMaterial.SetFloat("_WalkFreq", 0f);
            _arrowMaterial.SetFloat("_ZTest", (float)CompareFunction.Always);   // 나무·언덕에 가려도 갈 곳이 보이게
            _dashes = new InstanceBatch(_dashMesh = BuildDashMesh(), _dashMaterial);
            _arrows = new InstanceBatch(_arrowMesh = BuildArrowMesh(), _arrowMaterial);
            _dashData = new NativeArray<InstanceData>(MaxMarks * MaxDashes, Allocator.Persistent);
            _arrowData = new NativeArray<InstanceData>(MaxMarks, Allocator.Persistent);
        }

        /// <summary>고리를 나눌 조각 수: 멀리서 볼수록(줌 배율이 클수록) 굵고 성기게.</summary>
        public static int DashesFor(float radius, float zoom)
            => math.clamp((int)math.round(2f * math.PI * radius / (1.6f * zoom)), MinDashes, MaxDashes);

        /// <summary>미니맵 점이 켜진 때인지 (1.2초마다 짧게 꺼진다).</summary>
        public static bool BlinkOn(float now) => math.frac(now / BlinkSeconds) < 0.7f;

        float HeightAt(float2 p) => _game != null && _game.HeightAt != null ? _game.HeightAt(p) : 0f;

        /// <summary>명령 고리(<see cref="CommandMarkers"/>)와 같은 줌 배율.</summary>
        float ZoomScale()
        {
            var cam = _game != null && _game.Selection != null ? _game.Selection.Camera : null;
            if (cam == null) cam = Camera.main;
            return cam != null && cam.orthographic ? math.max(1f, cam.orthographicSize / 24f) : 1f;
        }

        void LateUpdate()
        {
            DashCount = ArrowCount = 0;
            if (_dashes == null) return;
            var marks = Source?.Invoke();
            if (marks == null || marks.Count == 0) return;
            float now = Now, zoom = ZoomScale(), reach = 0f;
            float2 lo = float.MaxValue, hi = float.MinValue;
            for (int m = 0; m < marks.Count && m < MaxMarks; m++)
            {
                var mark = marks[m];
                float r = math.max(mark.Radius, 1f);
                var c = (mark.Reached ? ReachedColor : MarkColor).linear;
                int n = DashesFor(r, zoom);
                float step = 2f * math.PI / n, length = step * r * DashFill, spin = mark.Reached ? 0f : now * SpinRadiansPerSecond;
                for (int i = 0; i < n; i++)
                {
                    float a = i * step + spin;
                    var dir = new float2(math.cos(a), math.sin(a));
                    var p = mark.At + dir * r;
                    var half = new float2(-dir.y, dir.x) * (0.5f * length);
                    float y = math.max(HeightAt(p), math.max(HeightAt(p - half), HeightAt(p + half))) + 0.12f;   // 비탈에서도 조각이 묻히지 않게
                    _dashData[DashCount++] = new InstanceData { PosYaw = new float4(p.x, y, p.y, -a), Color = new float4(c.r, c.g, c.b, length), Anim = new float4(0f, 1f, 0f, 0f) };
                }
                if (!mark.Reached)
                {
                    float bob = 0.5f + 0.5f * math.sin(now * 4f);
                    _arrowData[ArrowCount++] = new InstanceData
                    {
                        PosYaw = new float4(mark.At.x, HeightAt(mark.At) + (1.2f + 0.7f * bob) * zoom, mark.At.y, now),
                        Color = new float4(c.r, c.g, c.b, 1.5f * zoom),
                        Anim = new float4(0f, 1f, 0f, 0f),
                    };
                }
                lo = math.min(lo, mark.At); hi = math.max(hi, mark.At); reach = math.max(reach, r);
            }
            var center = (lo + hi) * 0.5f;
            float pad = 2f * reach + 8f * zoom;
            var bounds = new Bounds(new Vector3(center.x, 0f, center.y), new Vector3(hi.x - lo.x + pad, 400f, hi.y - lo.y + pad));
            _dashes.Upload(_dashData, DashCount);
            _dashes.Draw(bounds);
            _arrows.Upload(_arrowData, ArrowCount);
            _arrows.Draw(bounds);
        }

        /// <summary>미니맵 그림에 갈 곳을 찍는다 (<see cref="GameHud"/> 가 미니맵을 다시 그릴 때 부른다). 지난 곳은 찍지 않는다.</summary>
        public void DrawMinimap(Color32[] pixels, int size, TerrainMap map)
        {
            var marks = Source?.Invoke();
            if (marks != null && BlinkOn(Now)) DrawMinimap(pixels, size, map, marks);
        }

        /// <summary>검은 테두리를 두른 금색 네모 (테두리까지 7칸, 256칸 미니맵 기준).</summary>
        public static void DrawMinimap(Color32[] pixels, int size, TerrainMap map, IReadOnlyList<MissionMark> marks)
        {
            int r = math.max(1, (int)math.round(size / 128f));   // 미니맵 그림이 화면 크기를 따라가도 1080p(220)에서 크기 유지 (세션 7)
            foreach (var mark in marks)
            {
                if (mark.Reached) continue;
                var p = MinimapImage.PixelOf(map, size, mark.At);
                MinimapImage.Square(pixels, size, p, r + 1, new Color32(20, 14, 4, 255));
                MinimapImage.Square(pixels, size, p, r, MarkColor);
            }
        }

        void OnDestroy()
        {
            if (Current == this) Current = null;
            _dashes?.Dispose();
            _arrows?.Dispose();
            if (_dashData.IsCreated) _dashData.Dispose();
            if (_arrowData.IsCreated) _arrowData.Dispose();
            foreach (var o in new UnityEngine.Object[] { _dashMesh, _arrowMesh, _dashMaterial, _arrowMaterial })
                if (o != null) { if (Application.isPlaying) Destroy(o); else DestroyImmediate(o); }
        }

        /// <summary>길이 1m(앞뒤) 폭 0.24m 의 납작한 막대 (양면). 개체 배율 = 조각 길이.</summary>
        static Mesh BuildDashMesh()
        {
            var k = new MeshKit { TeamTint = true };
            const float w = 0.12f, l = 0.5f;
            Vector3 a = new(-w, 0, -l), b = new(-w, 0, l), c = new(w, 0, l), d = new(w, 0, -l);
            k.Quad(a, b, c, d, Color.white);
            k.Quad(a, d, c, b, Color.white);
            return k.ToMesh("MissionDash");
        }

        /// <summary>아래를 가리키는 네모뿔: 꼭짓점이 원점, 높이 1m, 폭 0.9m.</summary>
        static Mesh BuildArrowMesh()
        {
            var k = new MeshKit { TeamTint = true };
            const float w = 0.45f;
            var top = new[] { new Vector3(-w, 1f, -w), new Vector3(-w, 1f, w), new Vector3(w, 1f, w), new Vector3(w, 1f, -w) };
            k.Quad(top[0], top[1], top[2], top[3], Color.white);
            for (int i = 0; i < 4; i++) k.Tri(Vector3.zero, top[(i + 1) % 4], top[i], new Color(0.8f, 0.8f, 0.8f));
            return k.ToMesh("MissionArrow");
        }
    }
}
