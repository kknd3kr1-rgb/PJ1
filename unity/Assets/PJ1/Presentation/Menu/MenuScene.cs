using System;
using System.Collections;
using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 첫 화면 메뉴 뒤에 보이는 살아 있는 장면 (기획 2026-12-27): 산성이 선 산을 두 무리가 돌며 행군하고, 카메라가 같은 길을 천천히 돈다.
    /// 게임과 같은 그리기(지형·숲·유닛·건물)를 쓰지만 판은 돌리지 않는다: 병사 자리는 <see cref="MenuSceneMap"/> 의 길에서 바로 계산한다 (AI·전투·소리·저장·도전과제 없음).
    /// 준비가 끝날 때까지는 메뉴가 정지 그림을 보이고, 다 되면 <see cref="Weight"/> 로 서서히 바뀐다. 진짜 판을 차리기 전에 <see cref="End"/> 로 치운다.
    /// </summary>
    public sealed class MenuScene : MonoBehaviour
    {
        const float FadeInSeconds = 1.2f, FadeOutSeconds = 0.3f;

        /// <summary>장면이 보이는 정도 (0 = 정지 그림만, 1 = 장면만).</summary>
        public float Weight { get; private set; }

        private Camera _cam;
        private bool _built, _ending;
        private float _time;
        private PlayGame _stage;
        private GameObject _root;
        private UnitRenderer _units;
        private RtsCameraController _rts;
        private Texture2D _shade;
        private readonly List<(Entity Unit, MenuSceneMap.Marcher Slot)> _march = new();

        public static MenuScene Begin(Camera cam)
        {
            var scene = Create(cam);
            scene.StartCoroutine(scene.Run());
            return scene;
        }

        /// <summary>한 번에 차린 장면 (촬영 도구).</summary>
        public static MenuScene BuildNow(Camera cam)
        {
            var scene = Create(cam);
            var steps = scene.Build(spread: false);
            while (steps.MoveNext()) { }
            scene.Weight = 1f;
            return scene;
        }

        private static MenuScene Create(Camera cam)
        {
            var scene = new GameObject("PJ1 Menu Scene").AddComponent<MenuScene>();
            scene._cam = cam;
            return scene;
        }

        private IEnumerator Run()
        {
            var steps = Build(spread: true);
            while (true)
            {
                bool more;
                try { more = steps.MoveNext(); }
                catch (Exception e)   // 배경 때문에 메뉴가 막히면 안 된다: 치우고 정지 그림으로 남는다
                {
                    Debug.LogException(e);
                    Clear();
                    _ending = _built = true;
                    yield break;
                }
                if (!more) break;
                yield return null;
            }
        }

        private IEnumerator<bool> Build(bool spread)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            UnitRenderer.SetTeamColors(null);
            var field = new Battlefield(MenuSceneMap.Create());
            _stage = PlayGame.ForScene(field);
            _stage.transform.SetParent(transform, false);
            field.SpawnBuilding(BuildingKind.Fortress, 0, MenuSceneMap.Fort);
            foreach (var (kind, at) in MenuSceneMap.Village) field.SpawnBuilding(kind, 0, at);
            for (int i = 0; i < 14; i++)   // 산성을 지키는 궁병
            {
                math.sincos(2f * math.PI * i / 14f, out float s, out float c);
                field.Spawn(UnitCatalog.Archer, 0, MenuSceneMap.Fort + new float2(s, c) * 7.6f, new float2(s, c));
            }
            foreach (var slot in MenuSceneMap.March(GraphicsOptions.Quality)) _march.Add((field.Spawn(UnitCatalog.ByKey(slot.Unit), 0, MenuSceneMap.Road(slot.Along).Position), slot));
            yield return true;

            var made = new PresentationBootstrap.Attached();
            var parts = PresentationBootstrap.AttachSteps(_cam, field, -1, made, null, spread);   // 보는 팀 없음 = 안개 없음, 병사는 내 스킨
            while (true)
            {
                bool more = parts.MoveNext();
                _root = made.Root;
                if (_cam.TryGetComponent(out _rts)) _rts.enabled = false;   // 메뉴에서는 마우스·키로 움직이지 않는다
                if (!more) break;
                yield return true;
            }
            _root.transform.SetParent(transform, false);
            _units = made.Units;
            var terrain = _root.GetComponentInChildren<TerrainRenderer>();
            _stage.HeightAt = terrain.HeightAt;
            var buildings = new GameObject("PJ1 Menu Buildings").AddComponent<BuildingRenderer>();
            buildings.transform.SetParent(transform, false);
            buildings.Init(_stage);
            UnitPortrait.ClearFog();
            _rts.Init(new float2(terrain.Map.HalfWidth, terrain.Map.HalfHeight), _ => 2f, float2.zero);   // 높이를 고정해 산 위를 지날 때 화면이 출렁이지 않게
            Pose(0f);
            Debug.Log($"[메뉴] 배경 장면 준비 {sw.ElapsedMilliseconds}ms, 병사 {_march.Count}기");
            _built = true;
        }

        /// <summary>t 초의 모습: 병사를 길 위에 놓고 카메라를 옮긴다.</summary>
        public void Pose(float t)
        {
            _time = t;
            var em = _stage.Battlefield.EntityManager;
            float walked = t * MenuSceneMap.MarchSpeed;
            foreach (var (unit, slot) in _march)
            {
                float along = slot.Along + walked;
                var (p, forward) = MenuSceneMap.Road(along);
                p += new float2(forward.y, -forward.x) * slot.Side;
                em.SetComponentData(unit, new Position { Value = p });
                em.SetComponentData(unit, new TickStart { Value = p });
                em.SetComponentData(unit, new Facing { Value = forward });
                em.SetComponentData(unit, new UnitMotion { IsMoving = true, DistanceTravelled = MenuSceneMap.RoadLength + along });
            }
            _units.TickAlpha = 1f;
            var (focus, size) = MenuSceneMap.Camera(t);
            _cam.orthographicSize = size;
            _rts.CenterOn(focus);
        }

        private void Update()
        {
            if (!_built) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, FadeState.MaxStep);
            Weight = Mathf.MoveTowards(Weight, _ending ? 0f : 1f, dt / (_ending ? FadeOutSeconds : FadeInSeconds));
            if (_stage != null) Pose((_time + dt) % (MenuSceneMap.CameraSeconds * LoopTurns));
        }

        /// <summary>카메라가 이만큼 돌 때마다 시각을 되감는다. 길 한 바퀴와 딱 맞지 않아 한 번 건너뛰므로 여섯 시간에 한 번으로 드물게.</summary>
        private const int LoopTurns = 225;

        /// <summary>정지 그림으로 돌아간 뒤 장면을 모두 치운다. 준비 중이면 끝나기를 기다린다 (만드는 도중의 작업을 버리지 않게). 이 뒤에 진짜 판을 차린다.</summary>
        public IEnumerator End()
        {
            while (!_built) yield return null;
            _ending = true;
            while (Weight > 0f) yield return null;
            Clear();
            yield return null;   // Destroy 는 프레임 끝에 된다
            Destroy(gameObject);
        }

        private void Clear()
        {
            Weight = 0f;
            if (_root != null) { _root.SetActive(false); Destroy(_root); }
            foreach (var b in GetComponentsInChildren<BuildingRenderer>()) { b.gameObject.SetActive(false); Destroy(b.gameObject); }
            if (_stage != null) Destroy(_stage.gameObject);   // 전장(World)도 함께 지운다
            _root = null;
            _stage = null;
            _units = null;
            _march.Clear();
            if (_rts != null) _cam.orthographicSize = _rts.DefaultSize;   // 게임은 가장 넓은 화면으로 시작한다
        }

        private void OnDestroy()
        {
            if (_shade != null) Destroy(_shade);
        }

        // ── 메뉴 글자가 읽히게 가리는 그늘 ──

        /// <summary>왼쪽 끝에서 이만큼 진하고 화면 너비의 <see cref="ShadeWidth"/> 에서 사라진다.</summary>
        public const float ShadeAlpha = 0.82f, ShadeWidth = 0.62f;

        /// <summary>그늘의 진하기 (x = 화면 너비 비율): 글자가 있는 왼쪽 1/4 은 고르게, 그다음 부드럽게 옅어진다.</summary>
        public static float ShadeAt(float x) => ShadeAlpha * (1f - math.smoothstep(0.22f, ShadeWidth, x));

        public void DrawShade(float w, float h)
        {
            if (Weight <= 0f) return;
            if (_shade == null)
            {
                _shade = new Texture2D(128, 1, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                for (int x = 0; x < 128; x++) _shade.SetPixel(x, 0, new Color(0.02f, 0.025f, 0.03f, ShadeAt((x + 0.5f) / 128f)));
                _shade.Apply();
            }
            var old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, Weight);
            GUI.DrawTexture(new Rect(0f, 0f, w, h), _shade, ScaleMode.StretchToFill, true);
            GUI.color = new Color(0f, 0f, 0f, 0.45f * Weight);   // 오른쪽 아래 판 번호
            GUI.DrawTexture(new Rect(w * 0.8f, h * 0.955f, w * 0.2f, h * 0.045f), Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
