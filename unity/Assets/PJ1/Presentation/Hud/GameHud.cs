using System.Collections.Generic;
using System.Linq;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PJ1.Presentation
{
    /// <summary>
    /// 게임 화면 인터페이스 (1차, IMGUI):
    /// · 위: 동시 건설 수·병력 수, 게임 시간, 알림 / 오른쪽 위: 식량(최대 보유량)·나무·돌과 초당 인컴
    /// · 왼쪽 아래 미니맵: 지형·안개·건물·유닛 점·카메라 영역. 왼쪽 클릭(끌기) = 카메라 이동, 오른쪽 클릭 = 선택 유닛 이동
    /// · 가운데 아래: 선택 정보 (유닛 수·병종 / 건물 체력·대기열)
    /// · 오른쪽 아래 명령 패널: 버튼과 단축키
    ///   유닛 선택: A 공격 이동, S 정지, Ctrl+A 전군 선택, O 보급 경로
    ///   아무것도 고르지 않음: 건설 판 (일꾼 없음, 13-18) — F 밭, J 벌목장, K 채석장, L 일꾼 숙소, B 병영, M 기마병영, V 저장소, C 사령부, G 산성, H 평야 성채, R 흙길, T 돌길, N 다리
    ///   명령 패널 위 스킬 줄: 병종 스킬 Q·W·E·R (<see cref="UnitSkills"/>, 예: 정찰병 Q 순찰). 버튼 오른쪽 클릭 = 자동 사용 켜기/끄기
    ///   건물 선택(내 건물 클릭): 사령부 E 정찰 훈련 / 병영 1~7 병종 / 기마병영 1~6 병종
    /// 자리를 고르는 명령(공격 이동·스킬·건설·길)은 땅이나 미니맵을 왼쪽 클릭해 정하고, 오른쪽 클릭·Esc 로 취소한다.
    /// 판단·명령은 모두 Simulation(Battlefield) 공개 API 를 부른다.
    /// </summary>
    public sealed partial class GameHud : MonoBehaviour
    {
        /// <summary>미니맵 그림 한 변의 픽셀 수: 화면에 보이는 크기와 같게 (줄여 그리면 유닛 점이 통째로 빠진다).</summary>
        private int MinimapPixels => math.max(64, (int)math.round(MinimapRect.width));

        /// <summary>지금 화면에 떠 있는 HUD (없으면 null).</summary>
        public static GameHud Instance { get; private set; }

        /// <summary>
        /// 이 화면 지점(왼쪽 아래 원점)의 이번 프레임 클릭을 HUD 가 가져가는지 (HUD 위, 자리 고르기 중, 내 건물 클릭).
        /// <see cref="SelectionController"/> 가 선택·명령 처리 전에 묻는다.
        /// </summary>
        public static bool TakesClick(Vector2 screen) => Instance != null && Instance.Takes(screen);

        /// <summary>짓기 자리를 고르는 중이면 그 건물 종류 (짓기 자리 칸을 그리는 CommandMarkers 가 읽는다).</summary>
        public BuildingKind? PlacingKind => _pending == Pending.Build ? _buildKind : (BuildingKind?)null;

        /// <summary>짓기 자리를 고르는 중 마우스 아래 땅 (HUD 위거나 땅이 없으면 null). 커서 안내를 만들 때 함께 정한다.</summary>
        public float2? PlacingGround { get; private set; }

        private enum Pending { None, AttackMove, Skill, Build, Road, Bridge, SupplyRoute }

        /// <summary>숫자 키를 HUD 가 쓰는 중인지 (병영·기마병영을 고르면 숫자가 훈련). 이때 <see cref="ControlGroups"/> 는 숫자로 고르지 않는다.</summary>
        public static bool UsesDigitKeys => Instance != null && Instance.DigitKeysTaken;

        /// <summary>이 HUD 가 숫자 키를 쓰는 중인지 (병영 훈련, 특수 칸을 고른 뒤 1~9).</summary>
        public bool DigitKeysTaken => BarracksSelected || ScoutPicking || _scoutDigitFrame == Time.frameCount;

        private PlayGame _game;
        private RtsCameraController _rts;
        private Texture2D _minimap;
        private Color32[] _base, _pixels;
        private ushort[] _minimapWork;
        private byte[] _baseCells;
        private readonly List<(float2, byte)> _minimapUnits = new();
        private readonly List<int> _supplyLine = new(), _minimapTouched = new();
        private int _supplyKey;
        private int _baseVersion = -1;
        private float _minimapTimer;
        private Texture2D _white;

        private Pending _pending;
        private BuildingKind _buildKind;
        private TerrainType _roadKind;
        private SkillInfo _skill;
        private float2? _roadStart;
        private Entity _building = Entity.Null;
        private string _notice;
        private float _noticeTimer;
        private string _cursorHint;
        /// <summary>땅에 마우스를 이만큼(초) 멈추면 칸 정보가 나온다 (사용자 지시 2026-12-29 "지형을 이용한 전투": 지형 효과를 화면에서 알 수 있게).</summary>
        public const float GroundTipDelay = 0.5f;
        private int2 _groundCell = new int2(-1, -1);
        private float _groundTimer;
        private HudTip _groundTip;
        private Vector2 _groundMouse;   // GUI 좌표
        private bool _minimapDrag;
        private int _panelCount;   // 지금 명령 패널의 단추 수 (칸 너비를 정한다)

        private static readonly UnitType[] BarracksUnits =
        {
            UnitCatalog.Spearman, UnitCatalog.Swordsman, UnitCatalog.Dagger, UnitCatalog.Hammerman,
            UnitCatalog.Archer, UnitCatalog.Longbowman, UnitCatalog.Crossbowman,
        };

        /// <summary>기마병영 단추 순서 (숫자 1~6).</summary>
        private static readonly UnitType[] StableUnits =
        {
            UnitCatalog.Scout, UnitCatalog.ScoutCavalry, UnitCatalog.Lancer, UnitCatalog.HorseArcher, UnitCatalog.HeavyCavalry, UnitCatalog.SwordCavalry,
        };

        /// <summary>이 건물에서 숫자 키로 훈련하는 병종 (병영·기마병영이 아니면 null).</summary>
        private static UnitType[] TrainUnits(BuildingKind kind)
            => kind == BuildingKind.Barracks ? BarracksUnits : kind == BuildingKind.Stable ? StableUnits : null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Application.isBatchMode) return;
            new GameObject("PJ1 Hud").AddComponent<GameHud>();
        }

        /// <summary>미리보기·시험용 화면 크기 (batchmode 에서는 Screen 크기를 바꿀 수 없다). null 이면 실제 화면.</summary>
        public static Vector2Int? ScreenOverride;
        public static int ScreenWidth => ScreenOverride?.x ?? Screen.width;
        public static int ScreenHeight => ScreenOverride?.y ?? Screen.height;

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_minimap != null) Destroy(_minimap);
        }

        private Battlefield Field => _game != null ? _game.Battlefield : null;
        private SelectionController Selection => _game != null ? _game.Selection : null;
        private float Scale => AccessibilityOptions.HudScale(ScreenWidth, ScreenHeight);

        // ── 배치 (GUI 좌표: 왼쪽 위 원점) ─────────────────────────

        /// <summary>아래 띠 높이 (1080p 기준 px): 미니맵·부대 카드+정보·명령판의 윗변을 한 줄로 맞춘다 (사용자 요청 2026-12-20 "높낮이 일정하게").</summary>
        public const float BandHeight = 220f;
        private const float InfoHeight = 84f, CardAspect = 0.68f;   // 부대 카드는 세로 초상 카드 (너비 = 높이 × 0.68)

        private Rect MinimapRect { get { float s = Mathf.Round(BandHeight * Scale), m = Mathf.Round(10f * Scale); return new Rect(m, ScreenHeight - m - s, s, s); } }
        /// <summary>명령판. 단추가 네 줄을 넘으면(병영) 칸 크기는 그대로 두고 위로 늘어난다 (건물을 고르면 그 위 스킬·진형 줄이 없다).</summary>
        public Rect PanelRect { get { float w = 3 * 72f * Scale + 16f * Scale, h = (16f + (BandHeight - 16f) / 4f * PanelRows) * Scale, m = 10f * Scale; return new Rect(ScreenWidth - m - w, ScreenHeight - m - h, w, h); } }
        private Rect InfoRect { get { var mm = MinimapRect; var p = PanelRect; float h = InfoHeight * Scale; return new Rect(mm.xMax + 10f * Scale, ScreenHeight - 10f * Scale - h, p.xMin - mm.xMax - 20f * Scale, h); } }
        private Rect TopRect => new Rect(0, 0, ScreenWidth, 30f * Scale);
        /// <summary>부대 카드 줄: 정보판 위, 윗변은 아래 띠와 같다. 카드 수만큼만 넓다 (남는 자리는 전장 클릭).</summary>
        public Rect SquadBarRect
        {
            get
            {
                var i = InfoRect;
                float pad = 4f * Scale, h = BandHeight * Scale - i.height - 6f * Scale;
                float need = pad + CardCount * ((h - 2f * pad) * CardAspect + pad);
                return new Rect(i.x, ScreenHeight - 10f * Scale - BandHeight * Scale, Mathf.Min(i.width, need), h);
            }
        }
        private int CardCount => Field != null ? Roster.Squads.Count + 2 : SquadRoster.DefaultSquadCount + 2;   // [대기][정찰][F1…]
        /// <summary>카드 줄의 n번째 칸 (0 = 대기, 1 = 정찰, 2 = F1 …).</summary>
        public Rect CardRect(int cell)
        {
            var r = SquadBarRect;
            float pad = 4f * Scale, w = (r.width - pad) / CardCount;
            return new Rect(r.x + pad + cell * w, r.y + pad, w - pad, r.height - 2f * pad);
        }
        private Rect SkillBarRect { get { var p = PanelRect; float h = 52f * Scale; return new Rect(p.x, p.y - h - 6f * Scale, p.width, h); } }
        private Rect FormationBarRect { get { var k = SkillBarRect; float h = 112f * Scale; return new Rect(k.x, k.y - h - 6f * Scale, k.width, h); } }   // 진형 7가지를 3칸씩 3줄 (4칸씩이면 이름이 잘림)
        private int PanelColumns => _panelCount > 12 ? 4 : 3;   // 병영은 단추가 많아 좁게 네 칸씩
        private int PanelRows => Mathf.Max(4, (_panelCount + PanelColumns - 1) / PanelColumns);

        /// <summary>명령판 i번째 단추 (3칸 × 4줄, 병영은 4칸 × 5줄).</summary>
        public Rect PanelCell(int i)
        {
            var r = PanelRect;
            int columns = PanelColumns;
            float pad = 8f * Scale, bw = 216f * Scale / columns, bh = (r.height - 2f * pad) / PanelRows;
            return new Rect(r.x + pad + i % columns * bw, r.y + pad + i / columns * bh, bw - 4f * Scale, bh - 4f * Scale);
        }
        /// <summary>진형 줄 i번째 단추 (3칸씩).</summary>
        public Rect FormationCell(int i)
        {
            var r = FormationBarRect;
            float pad = 5f * Scale, w = (r.width - pad) / 3f, h = (r.height - 26f * Scale - pad) / 3f;
            return new Rect(r.x + pad + i % 3 * w, r.y + 25f * Scale + i / 3 * h, w - pad, h - pad * 0.6f);
        }

        private static Rect Gui(Vector2 screen) => new Rect(screen.x, ScreenHeight - screen.y, 0, 0);

        private bool OverHud(Vector2 screen)
        {
            var g = new Vector2(screen.x, ScreenHeight - screen.y);
            return GuideOverlay.Contains(g) || MissionOverlay.Contains(g) || OverPresets(g) || MinimapRect.Contains(g) || PanelRect.Contains(g) || InfoRect.Contains(g) || TopRect.Contains(g) || SquadBarRect.Contains(g)
                || (ShowsOrderBars && (SkillBarRect.Contains(g) || FormationBarRect.Contains(g))) || (ShowsIdle && IdleRect.Contains(g));
        }

        // ── 클릭 가져가기 ──────────────────────────────────────

        private int _takesFrame = -1;
        private bool _takes;

        private bool Takes(Vector2 screen)
        {
            if (_takesFrame == Time.frameCount) return _takes;
            _takesFrame = Time.frameCount;
            _takes = Field != null && (OptionsMenu.IsOpen || HelpOverlay.IsOpen || OverHud(screen) || _pending != Pending.None || OwnBuildingAt(screen) != Entity.Null);
            return _takes;
        }

        /// <summary>왼쪽 클릭 지점의 내 건물 (그 자리에 내 유닛이 있으면 유닛을 먼저 고르게 Null).</summary>
        private Entity OwnBuildingAt(Vector2 screen)
        {
            var mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame || Selection == null) return Entity.Null;
            if (Selection.Pick(screen, mine: true) != Entity.Null) return Entity.Null;
            if (Selection.GroundAt(screen) is not { } ground) return Entity.Null;
            foreach (var b in Field.BuildingsOf(_game.PlayerTeam))
            {
                var info = Field.BuildingOf(b);
                float pick = EconomyRules.IsFort(info.Kind) ? 4f : info.Radius;   // 산성·평야 성채는 망루만 (목책 안 땅을 누르면 산성이 골라지지 않게)
                if (math.distance(Field.PositionOf(b), ground) <= pick) return b;
            }
            return Entity.Null;
        }

        // ── 매 프레임 ──────────────────────────────────────────

        private void Update()
        {
            if (_game == null)
            {
                if (PlayGame.Current == null || !PlayGame.Current.enabled) return;   // 로딩이 끝나야 붙는다 (PresentationBootstrap.Begin)
                Attach(PlayGame.Current);
                new GameObject("PJ1 Buildings").AddComponent<BuildingRenderer>().Init(_game);
                new GameObject("PJ1 Building Rubble").AddComponent<BuildingRubble>().Init(_game);   // 부서진 건물 잔해 30초
            }
            if (Field == null) return;
            RefreshIdle();   // 노는 생산 건물 (GameHudIdle.cs)
            if (_noticeTimer > 0f) _noticeTimer -= Time.unscaledDeltaTime;
            _alertAge += Time.unscaledDeltaTime;
            _cardGlow.Advance(Time.unscaledDeltaTime);
            Result.Advance(Field.GameOver, Time.unscaledDeltaTime);
            if (_building != Entity.Null && (!Field.IsBuilding(_building) || Field.TeamOf(_building) != _game.PlayerTeam))
            {
                if (Field.IsBuilding(_building)) Notice(Lang.T("산성을 빼앗겼다"));   // 점령당한 산성
                _building = Entity.Null;
            }
            ExpandSelectionToSquads();
            if (Selection != null && Selection.Selected.Count > 0) _building = Entity.Null;

            if (Field.GameOver)   // 판이 끝나면 명령 불가 (결과 화면 13-19): 고르던 것·자리 고르기를 지운다
            {
                _pending = Pending.None;
                _building = Entity.Null;
                _cursorHint = null;
            }
            else if (OptionsMenu.Paused)   // 일시정지 중에는 보기만 (13-20): ESC·Pause·속도 키만 받고 명령·고르기는 안 함
            {
                HandleSpeedKeys();
                var kb = Keyboard.current;
                if (kb != null && !KeyBindings.Capturing && kb.escapeKey.wasPressedThisFrame) Escape();
                _cursorHint = null;
            }
            else
            {
                if (Mouse.current != null) Takes(Mouse.current.position.ReadValue());   // 이번 프레임 판정을 먼저 정해 둔다 (선택 쪽과 같은 답)
                HandleSpeedKeys();
                HandleKeys();
                HandleSquadKeys();
                HandleMouse();
                UpdateCursorHint();
            }
            UpdateGroundTip();

            _minimapTimer -= Time.unscaledDeltaTime;
            if (_minimapTimer <= 0f)
            {
                _minimapTimer = 0.2f;
                RedrawMinimap();
            }
        }

        /// <summary>플레이에 붙인다 (보통 Update 가 알아서 부른다. 창 없는 자동 테스트는 직접 부른다).</summary>
        public void Attach(PlayGame game)
        {
            _game = game;
            var cam = game.Selection != null ? game.Selection.Camera : Camera.main;
            _rts = cam != null ? cam.GetComponent<RtsCameraController>() : null;
            _white = Texture2D.whiteTexture;
            AttachAlerts();   // 경고 알림 (13-15)
            game.SpeedAutoLowered -= OnSpeedAutoLowered;
            game.SpeedAutoLowered += OnSpeedAutoLowered;
        }

        private void OnSpeedAutoLowered(GameSpeed speed) => Notice(Lang.F($"화면이 느려 속도를 {GameSpeed.FactorText(speed.Factor)} 로 낮춤"));

        /// <summary>
        /// 게임 속도 (13-20): Pause 키 = 일시정지/풀기, + (= 키·숫자판 +) 한 단계 빠르게, - (숫자판 - 포함) 한 단계 느리게.
        /// 설계의 F3 는 부대 3 키(F1~F9)와 겹쳐 쓰지 않는다. 옵션창이 열려 있으면 받지 않는다.
        /// </summary>
        private void HandleSpeedKeys()
        {
            var kb = Keyboard.current;
            if (kb == null || OptionsMenu.IsOpen) return;   // 새 키를 기다리는 동안은 옵션창이 열려 있다
            if (kb.pauseKey.wasPressedThisFrame) OptionsMenu.SetPaused(!OptionsMenu.Paused);
            bool faster = KeyBindings.Pressed(GameKey.Faster), slower = KeyBindings.Pressed(GameKey.Slower);
            if (!faster && !slower) return;
            var speed = _game.Speed;
            if (!speed.Allowed) { Notice(Lang.T("이 판에서는 속도를 바꿀 수 없음")); return; }
            if (faster ? speed.Faster() : speed.Slower()) Notice(Lang.F($"게임 속도 {GameSpeed.FactorText(speed.Factor)}"));
        }

        /// <summary>위쪽 가운데 속도 글자 (알림이 없을 때): "속도 ×1.5", 자동으로 낮췄으면 표시.</summary>
        public static string SpeedText(GameSpeed speed)
            => Lang.F($"속도 {GameSpeed.FactorText(speed.Factor)}{(speed.AutoLowered ? Lang.T(" <color=#ffb060>(느려서 낮춤)</color>") : "")}");

        private void HandleKeys()
        {
            var kb = Keyboard.current;
            if (kb == null || KeyBindings.Capturing) return;   // 조작 탭에서 새 키를 기다리는 중
            if (kb.escapeKey.wasPressedThisFrame) Escape();
            if (kb.spaceKey.wasPressedThisFrame) JumpToAlert();
            if (KeyBindings.Pressed(GameKey.IdleProducer)) JumpToIdleProducer();   // 노는 생산 건물 차례로 (GameHudIdle.cs)
            if (HasUnits)
            {
                var skills = SkillSlots;
                for (int i = 0; i < UnitSkills.SlotCount; i++)
                    if (KeyBindings.Pressed(GameKey.Skill1 + i) && skills[i].Kind != SkillKind.None) PressSkill(i);
                if (kb.oKey.wasPressedThisFrame) BeginSupplyRoute();
                // A·S 는 SelectionController 가 처리한다
            }
            else if (_building != Entity.Null)
            {
                var b = Field.BuildingOf(_building);
                if (b.Kind == BuildingKind.CommandCenter && kb.eKey.wasPressedThisFrame) ResearchScoutTraining();
                if (EconomyRules.IsFort(b.Kind) && kb.uKey.wasPressedThisFrame) UpgradeFortress();
                if (TrainUnits(b.Kind) is { } trained)
                {
                    var digits = new[] { kb.digit1Key, kb.digit2Key, kb.digit3Key, kb.digit4Key, kb.digit5Key, kb.digit6Key, kb.digit7Key, kb.digit8Key };
                    for (int i = 0; i < trained.Length; i++)
                        if (digits[i].wasPressedThisFrame) Train(trained[i]);
                }
                if (b.Kind == BuildingKind.Barracks)
                {
                    if (kb.digit9Key.wasPressedThisFrame) TrainSiege(SiegeKind.Ram);
                    if (kb.digit0Key.wasPressedThisFrame) TrainSiege(SiegeKind.Catapult);
                }
                var research = new[] { kb.qKey, kb.wKey, kb.eKey };   // 보병 Q·궁병 E 는 병영, 기병 W 는 기마병영
                for (int i = 0; i < research.Length; i++)
                    if (b.Kind == TroopResearch.PlaceOf(TroopResearch.Groups[i]) && research[i].wasPressedThisFrame) ResearchTroops(TroopResearch.Groups[i]);
            }
            else if (Field.EconomyOf(_game.PlayerTeam) != null)   // 건설 판
            {
                foreach (var kind in PanelBuildKinds)
                    if (KeyBindings.BuildKey(kind) is { } key && KeyBindings.Pressed(key)) BeginBuild(kind);
                if (_game.Session.Mission > 0) return;   // 연습 미션: 길·다리는 없다
                if (KeyBindings.Pressed(GameKey.DirtRoad)) BeginRoad(TerrainType.DirtRoad);
                if (KeyBindings.Pressed(GameKey.PavedRoad)) BeginRoad(TerrainType.PavedRoad);
                if (KeyBindings.Pressed(GameKey.Bridge)) Begin(Pending.Bridge);
            }
        }

        /// <summary>지금 건설 판에 보일 건물: 연습 미션은 미션이 켠 것만 (<see cref="TutorialMissions.Buildable"/>, 없으면 빈 판).</summary>
        private BuildingKind[] PanelBuildKinds => _game.Session.Mission > 0 ? TutorialMissions.Buildable(_game.Session.Mission) ?? System.Array.Empty<BuildingKind>() : BuildKinds;

        /// <summary>건설 판의 건물 (놓인 차례대로, 단축키는 <see cref="KeyBindings.BuildKey"/>).</summary>
        private static readonly BuildingKind[] BuildKinds =
        {
            BuildingKind.Farm, BuildingKind.LumberCamp, BuildingKind.Quarry, BuildingKind.Lodge, BuildingKind.Barracks, BuildingKind.Stable,
            BuildingKind.Storehouse, BuildingKind.CommandCenter, BuildingKind.Fortress, BuildingKind.PlainFort,
        };

        private void HandleMouse()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            var screen = mouse.position.ReadValue();
            var g = new Vector2(screen.x, ScreenHeight - screen.y);
            bool left = mouse.leftButton.wasPressedThisFrame, right = mouse.rightButton.wasPressedThisFrame;

            // 미니맵
            var mm = MinimapRect;
            if (!mouse.leftButton.isPressed) _minimapDrag = false;
            if (mm.Contains(g) || _minimapDrag)
            {
                var uv = new float2((g.x - mm.xMin) / mm.width, 1f - (g.y - mm.yMin) / mm.height);
                var ground = MinimapImage.GroundOf(_game.Map, uv);
                if (left && _pending != Pending.None) ApplyPending(ground);
                else if (left || _minimapDrag)
                {
                    _minimapDrag = true;
                    MinimapClick(uv);
                }
                else if (right && HasUnits)
                {
                    if (_pending != Pending.None) CancelPending();
                    else { Selection.OrderMove(Selection.Selected, ground, attackMove: false); CommandMarkers.Notify(ground, CommandMarkKind.Move, Selection.Selected); }
                }
                return;
            }
            if (OverHud(screen) || !(left || right)) return;   // 버튼은 OnGUI 가 받는다

            if (_pending != Pending.None)
            {
                if (right) CancelPending();
                else if (Selection.GroundAt(screen) is { } ground) ApplyPending(ground);
                return;
            }
            if (left && OwnBuildingAt(screen) is var b && b != Entity.Null)
            {
                Selection.ClearSelection();
                _building = b;
            }
            else if (left) _building = Entity.Null;
        }

        /// <summary>미니맵 왼쪽 클릭: 그 자리로 화면을 옮긴다. uv 는 미니맵 안 (0,0)=왼쪽 아래 ~ (1,1)=오른쪽 위. 옮긴 지면 위치를 돌려준다.</summary>
        public float2 MinimapClick(float2 uv)
        {
            var ground = MinimapImage.GroundOf(_game.Map, uv);
            _rts?.GlideTo(ground);
            return ground;
        }

        // ── 스킬 (Q·W·E·R, 병종 스킬만) ─────────────────────────

        /// <summary>지금 선택의 스킬 네 칸 (빈 칸은 Kind == None).</summary>
        public SkillInfo[] SkillSlots => HasUnits
            ? UnitSkills.ForGroup(Selection.Selected.Where(Field.IsAlive).Select(e => Field.TypeOf(e)).Where(t => t != null).Distinct().Select(t => t.Stats))
            : new SkillInfo[UnitSkills.SlotCount];

        /// <summary>스킬 칸을 누른다: 자리를 찍는 스킬이면 자리 고르기를 시작하고, 아니면 바로 쓴다.</summary>
        public void PressSkill(int slot)
        {
            var skill = SkillSlots[slot];
            if (skill.Kind == SkillKind.None) return;
            _skill = skill;
            Begin(Pending.Skill);
        }

        /// <summary>스킬 칸의 자동 사용을 켜고 끈다 (버튼 오른쪽 클릭). 바뀐 뒤 켜져 있는지를 돌려준다.</summary>
        public bool ToggleSkillAuto(int slot)
        {
            var skill = SkillSlots[slot];
            if (!skill.HasAuto) return false;
            bool on = !Field.IsSkillAuto(Selection.Selected, skill.Kind);
            Field.SetSkillAuto(Selection.Selected, skill.Kind, on);
            string state = on ? Lang.T("켬") : Lang.T("끔");
            Notice(skill.Kind == SkillKind.Patrol ? Lang.F($"자동 정찰 {state}") : Lang.F($"{skill.Name} 자동 사용 {state}"));
            return on;
        }

        /// <summary>스킬 자리 고르기 중이면 그 스킬.</summary>
        public SkillKind PendingSkill => _pending == Pending.Skill ? _skill.Kind : SkillKind.None;

        /// <summary>자리 고르기 중인 명령을 이 지면 위치에 낸다 (자동 테스트용, 땅 클릭과 같다).</summary>
        public void ApplyPendingAt(float2 ground) => ApplyPending(ground);

        /// <summary>오른쪽 위 자원 글 (식량·나무·돌).</summary>
        public string ResourceText
        {
            get
            {
                var e = Field?.EconomyOf(_game.PlayerTeam);
                if (e == null) return Lang.T("식량 -   나무 -   돌 -");
                var income = Field.IncomeOf(_game.PlayerTeam);
                return Lang.F($"식량 {e.Food:0} / {e.Capacity:0} {Income(income.Food)}   나무 {e.Wood:0} {Income(income.Wood)}   돌 {e.Stone:0} {Income(income.Stone)}");
            }
        }

        private static string Income(float perSecond) => Lang.F($"(+{perSecond:0.#}/초)");

        /// <summary>고른 내 건물 (없으면 Entity.Null).</summary>
        public Entity SelectedBuilding => _building;

        /// <summary>병영·마구간을 골랐으면 집결 지점을 그곳으로 (오른쪽 클릭, 13-20). 정했으면 true.</summary>
        public bool SetRallyAt(float2 ground)
        {
            if (Field == null || HasUnits || _building == Entity.Null || !Field.IsBuilding(_building)) return false;
            var kind = Field.BuildingOf(_building).Kind;
            if (kind != BuildingKind.Barracks && kind != BuildingKind.Stable) return false;
            Field.SetRallyPoint(_building, ground);
            CommandMarkers.Notify(Field.RallyPointOf(_building) ?? ground, CommandMarkKind.Move, null);
            return true;
        }

        private bool BarracksSelected => Field != null && !HasUnits && _building != Entity.Null && Field.IsBuilding(_building)
            && TrainUnits(Field.BuildingOf(_building).Kind) != null;

        // ── 명령 ─────────────────────────────────────────────

        private bool HasUnits => Selection != null && Selection.Selected.Count > 0;
        private bool OnlyCarts => HasUnits && Selection.Selected.All(Field.IsSupplyCart);
        /// <summary>진형 줄·스킬 줄을 그리는지 (보급 수레는 스스로 움직이므로 수레만 고르면 숨긴다).</summary>
        private bool ShowsOrderBars => HasUnits && !OnlyCarts;

        // ── 보급 경로 (13-18): 고른 부대의 자동 보급 수레가 지날 자리를 플레이어가 찍는다 ──
        private readonly List<float2> _routePoints = new();

        /// <summary>고른 병력이 속한 부대 (번호 순).</summary>
        public List<Squad> SelectedSquads => HasUnits
            ? Selection.Selected.Select(u => Roster.SquadOf(u)).Where(s => s.HasValue).Select(s => s.Value).Distinct().OrderBy(s => s).Select(s => Roster.Squads[s]).ToList()
            : new List<Squad>();

        /// <summary>고른 부대의 보급 경로 자리 찍기를 시작한다. 땅을 클릭할 때마다 지날 자리가 하나씩 늘고, 오른쪽 클릭으로 끝낸다.</summary>
        public void BeginSupplyRoute()
        {
            if (Field.EconomyOf(_game.PlayerTeam) == null || SelectedSquads.Count == 0) return;
            _routePoints.Clear();
            Begin(Pending.SupplyRoute);
        }

        /// <summary>고른 부대의 보급 경로를 자동으로 되돌린다.</summary>
        public void ClearSupplyRoute()
        {
            foreach (var s in SelectedSquads) Field.SetSupplyWaypoints(_game.PlayerTeam, s.Index, null);
            if (_pending == Pending.SupplyRoute) CancelPending();
            Notice(Lang.T("보급 경로: 자동 (길 우선)"));
        }

        private void AddRoutePoint(float2 ground)
        {
            _routePoints.Add(ground);
            foreach (var s in SelectedSquads) Field.SetSupplyWaypoints(_game.PlayerTeam, s.Index, _routePoints);
            if (_routePoints.Count >= SupplyCartRules.MaxWaypoints) { CancelPending(); Notice(Lang.T("보급 경로를 정했습니다")); }
        }

        private void TrainSiege(SiegeKind kind)
        {
            if (_building == Entity.Null) return;
            var result = Field.TrainSiege(_building, kind);
            if (result == TrainResult.QueueFull && Field.QueueLength(_building) < EconomyRules.MaxQueue) Notice(Lang.F($"공성 병기는 {SiegeRules.MaxPerTeam}대까지"));
            else if (result != TrainResult.Ok) Notice(TrainText(result));
        }

        private HudTip SiegeTip(SiegeKind kind, string key)
        {
            var s = SiegeRules.StatsOf(kind);
            var tip = new HudTip(SiegeRules.NameOf(kind), key).WithCost(SiegeRules.PriceOf(kind))
                .Line(Lang.F($"만드는 시간 {SiegeRules.SecondsOf(kind):0}초 · 체력 {s.MaxHp} · 이동 {s.MoveSpeed:0.#}m/초 · 팀당 {SiegeRules.MaxPerTeam}대"))
                .Line(Lang.F($"건물 피해 {s.Damage * SiegeRules.BuildingMultiplier:0} ({s.AttackCooldown:0.#}초마다)"));
            return kind == SiegeKind.Ram
                ? tip.Line(Lang.T("건물만 공격함. 화살에 강하고 근접에 약함")).Line(Lang.F($"산 {SiegeRules.RamMaxClimb + 1}단계 이상은 오르지 못함"))
                : tip.Line(Lang.F($"사거리 {s.AttackRange:0}m (최소 {SiegeRules.MinRange:0}m) · 멈춰서 {SiegeRules.SetupSeconds:0}초 세운 뒤 쏨"))
                    .Line(Lang.F($"떨어진 자리 {SiegeRules.SplashRadius:0}m 안의 적도 다침"));
        }

        private void Begin(Pending p)
        {
            _pending = p;
            _roadStart = null;
        }

        private void BeginBuild(BuildingKind kind)
        {
            _buildKind = kind;
            Begin(Pending.Build);
        }

        private void BeginRoad(TerrainType road)
        {
            _roadKind = road;
            Begin(Pending.Road);
        }

        private void CancelPending()
        {
            _pending = Pending.None;
            _roadStart = null;
            if (Selection != null) Selection.CancelAttackMove();
        }

        /// <summary>ESC (사용자 결정 2026-12-27): 떠 있는 창을 한 겹 닫거나 고르던 명령·자리 고르기를 취소하고, 아무것도 없을 때만 메뉴를 연다.</summary>
        public void Escape()
        {
            if (OptionsMenu.IsOpen) OptionsMenu.Toggle();
            else if (HelpOverlay.IsOpen) HelpOverlay.Close();
            else if (_pending != Pending.None || (Selection != null && Selection.PendingAttackMove)) CancelPending();
            else if (PresetsOpen) TogglePresets();
            else OptionsMenu.Toggle();
        }

        private void ApplyPending(float2 ground)
        {
            var units = Selection.Selected.ToList();
            bool keep = Keyboard.current != null && Keyboard.current.shiftKey.isPressed;   // Shift: 같은 명령을 이어서
            switch (_pending)
            {
                case Pending.AttackMove:
                    if (units.Count > 0) { Selection.OrderMove(units, ground, attackMove: true); CommandMarkers.Notify(ground, CommandMarkKind.AttackMove, units); }
                    break;
                case Pending.Skill:
                    if (_skill.Kind == SkillKind.Patrol && keep)   // Shift+순찰 = 차례 끝에 (13-20)
                    {
                        if (Field.QueueOrder(_game.PlayerTeam, units, new QueuedOrder { Kind = QueuedOrderKind.Patrol, At = ground })) CommandMarkers.Notify(ground, CommandMarkKind.Patrol, units);
                        break;
                    }
                    if (Field.UseSkill(units, _skill.Kind, ground) == 0) Notice(Lang.F($"{_skill.Name}: 쓸 수 있는 유닛이 없음"));
                    else if (_skill.Kind == SkillKind.Patrol) CommandMarkers.Notify(ground, CommandMarkKind.Patrol, units);
                    break;
                case Pending.Build:
                {
                    var result = Field.PlaceBuilding(_game.PlayerTeam, _buildKind, ground, out _);
                    if (result != PlaceResult.Ok)
                    {
                        Notice(PlaceText(result));
                        return;   // 다시 고르게 모드를 유지
                    }
                    break;
                }
                case Pending.SupplyRoute:
                    AddRoutePoint(ground);
                    return;   // 오른쪽 클릭까지 이어서 찍는다
                case Pending.Road:
                    if (_roadStart is not { } start)
                    {
                        _roadStart = ground;   // 시작점 → 다음 클릭이 끝점
                        return;
                    }
                    var roadResult = Field.PlaceRoad(_game.PlayerTeam, _roadKind, start, ground, out _);
                    if (roadResult != PlaceResult.Ok)
                    {
                        Notice(roadResult == PlaceResult.BadTerrain ? Lang.T("길을 낼 수 없는 곳 (산·절벽·협곡·물줄기·건물)") : PlaceText(roadResult));
                        _roadStart = null;
                        return;
                    }
                    break;
                case Pending.Bridge:
                    if (_roadStart is not { } bank)
                    {
                        _roadStart = ground;
                        return;
                    }
                    var bridgeResult = Field.PlaceBridge(_game.PlayerTeam, bank, ground, out _);
                    if (bridgeResult != PlaceResult.Ok)
                    {
                        Notice(bridgeResult == PlaceResult.NothingToBuild ? Lang.T("강 물줄기를 가로질러야 함") : PlaceText(bridgeResult));
                        _roadStart = null;
                        return;
                    }
                    break;
            }
            if (keep && _pending != Pending.Road && _pending != Pending.Bridge) return;
            CancelPending();
        }

        private void Train(UnitType type)
        {
            if (_building == Entity.Null) return;
            var result = Field.Train(_building, type);
            if (result != TrainResult.Ok) Notice(TrainText(result));
        }

        /// <summary>사령부에서 "정찰 훈련" 다음 단계를 연구한다 (정찰대 팀당 인원 상한).</summary>
        public void ResearchScoutTraining()
        {
            if (_building == Entity.Null) return;
            var result = Field.ResearchScoutTraining(_building);
            Notice(result == TrainResult.Ok ? Lang.T("정찰 훈련 연구 시작") : TrainText(result));
        }

        private static readonly string[] ResearchKeys = { "Q", "W", "E" };

        /// <summary>병영에서 병종 무리의 무기·갑옷을 다음 단계로 연구한다 (13-6 B).</summary>
        public void ResearchTroops(FormationRole group)
        {
            if (_building == Entity.Null) return;
            var result = Field.ResearchTroops(_building, group);
            Notice(result == TrainResult.Ok ? Lang.F($"{TroopResearch.Name(group)} 연구 시작") : TrainText(result));
        }

        private void UpgradeFortress()
        {
            if (_building == Entity.Null) return;
            var result = Field.Upgrade(_building);
            Notice(result == PlaceResult.Ok ? Lang.T("증설 시작") : Lang.T("증설할 수 없음: ") + PlaceText(result));
        }

        /// <summary>HUD 밖(단축키)에서 낸 명령의 안내 글자.</summary>
        public static void Announce(string text)
        {
            if (Instance != null) Instance.Notice(text);
        }

        private const float NoticeSeconds = 2.5f;

        private void Notice(string text)
        {
            _notice = text;
            _noticeTimer = NoticeSeconds - HudMotion.Restart(NoticeSeconds - _noticeTimer, NoticeSeconds);
        }

        private void UpdateCursorHint()
        {
            _cursorHint = null;
            if (Mouse.current == null) return;
            var screen = Mouse.current.position.ReadValue();
            if (_pending == Pending.None)
            {
                return;
            }
            switch (_pending)
            {
                case Pending.AttackMove: _cursorHint = Lang.T("공격 이동: 땅을 클릭"); break;
                case Pending.Skill: _cursorHint = _skill.Kind == SkillKind.Patrol ? Lang.T("순찰: 반대쪽 끝을 클릭") : Lang.F($"{_skill.Name}: 땅을 클릭"); break;
                case Pending.Build:
                {
                    var type = BuildingCatalog.Of(_buildKind);
                    PlacingGround = OverHud(screen) ? null : Selection.GroundAt(screen);
                    var r = PlacingGround is not { } g ? PlaceResult.Ok : Field.CanPlace(_game.PlayerTeam, _buildKind, g);
                    _cursorHint = $"{type.Name} ({type.Cost}): " + (r == PlaceResult.Ok ? Lang.T("클릭해 짓기") : PlaceText(r));
                    break;
                }
                case Pending.SupplyRoute:
                    _cursorHint = Lang.F($"보급 경로: 수레가 지날 자리를 차례로 클릭 ({_routePoints.Count}/{SupplyCartRules.MaxWaypoints}) · 오른쪽 클릭으로 끝");
                    break;
                case Pending.Road:
                    _cursorHint = (_roadKind == TerrainType.PavedRoad ? Lang.T("돌길") : Lang.T("흙길")) + (_roadStart == null ? Lang.T(": 시작점을 클릭") : Lang.T(": 끝점을 클릭"));
                    break;
                case Pending.Bridge:
                    _cursorHint = _roadStart == null ? Lang.T("다리: 이쪽 강가를 클릭") : Lang.T("다리: 건너편 강가를 클릭");
                    break;
            }
        }

        /// <summary>땅의 한 칸에 마우스를 멈추면 칸 정보를 띄운다. 칸을 옮기거나 누르거나 명령·짓기 자리를 고르는 중이면 거둔다. 일시정지 중에도 나온다.</summary>
        private void UpdateGroundTip()
        {
            var mouse = Mouse.current;
            float2? ground = null;
            if (mouse != null && _cursorHint == null && _pending == Pending.None && !Field.GameOver && !OptionsMenu.IsOpen && !HelpOverlay.IsOpen
                && !mouse.leftButton.isPressed && !mouse.rightButton.isPressed && !(StrategicOverlay.Current != null && StrategicOverlay.Current.ShowsPointName))
            {
                var screen = mouse.position.ReadValue();
                bool inside = screen.x >= 0f && screen.y >= 0f && screen.x < ScreenWidth && screen.y < ScreenHeight;
                if (inside && !OverHud(screen) && Selection != null) ground = Selection.GroundAt(screen);
                _groundMouse = new Vector2(screen.x, ScreenHeight - screen.y);
            }
            var cell = ground is { } g ? Field.Terrain.CellOf(g) : new int2(-1, -1);
            if (!cell.Equals(_groundCell)) { _groundCell = cell; _groundTimer = 0f; _groundTip = null; }
            if (ground == null) return;
            float before = _groundTimer;
            _groundTimer += Time.unscaledDeltaTime;
            if (before < GroundTipDelay && _groundTimer >= GroundTipDelay) _groundTip = GroundTip(Field.Terrain, Field.VisionOf(_game.PlayerTeam), cell);
        }

        /// <summary>한 칸의 지형 이름과 효과. 아직 탐색하지 않은 곳은 지형을 알려 주지 않고, 건물이 선 칸과 맵 밖은 null.</summary>
        public static HudTip GroundTip(TerrainMap map, VisionMap vision, int2 cell)
        {
            if (!map.InBounds(cell.x, cell.y)) return null;
            if (vision != null && vision.At(cell.x, cell.y) == Visibility.Unexplored) return new HudTip(Lang.T("탐색하지 않은 곳"));
            if (map.IsBlocked(cell.x, cell.y)) return null;
            var info = map.InfoAt(cell.x, cell.y);
            var tip = new HudTip(TerrainTable.Name(info, map.WaterAt(cell.x, cell.y)));
            foreach (string line in TerrainTable.Effects(info)) tip.Line(line);
            return tip;
        }

        /// <summary>미리보기용: 마우스가 없는 곳(batchmode)에서 이 칸의 정보를 GUI 좌표 at 에 띄운다. cell 이 없으면 거둔다.</summary>
        public void ShowGroundTip(int2? cell, Vector2 at)
        {
            _groundTip = cell is { } c ? GroundTip(Field.Terrain, Field.VisionOf(_game.PlayerTeam), c) : null;
            _groundMouse = at;
        }

        public static string PlaceText(PlaceResult r) => r switch
        {
            PlaceResult.Ok => Lang.T("가능"),
            PlaceResult.NoEconomy => Lang.T("경제가 없음"),
            PlaceResult.Unexplored => Lang.T("탐색하지 않은 곳"),
            PlaceResult.BadTerrain => Lang.T("지을 수 없는 지형 (풀밭·흙바닥만)"),
            PlaceResult.NotHighEnough => Lang.F($"산 {BuildingCatalog.Fortress.MinMountainLevel}단계 이상 꼭대기에만 (둘레는 {BuildingCatalog.Fortress.MinMountainLevel - 1}단계까지)"),
            PlaceResult.Overlap => Lang.T("다른 건물과 겹침"),
            PlaceResult.NotEnoughFood => Lang.T("식량이 모자람"),
            PlaceResult.NotEnoughWood => Lang.T("나무가 모자람"),
            PlaceResult.NotEnoughStone => Lang.T("돌이 모자람"),
            PlaceResult.NothingToBuild => Lang.T("지을 것이 없음 (이미 지었거나 최고 단계·증설 중)"),
            PlaceResult.NoResourceNear => Lang.T("숲(벌목장)·산(채석장) 가까이에만"),
            PlaceResult.TooMany => Lang.F($"더 지을 수 없음 (최대 {EconomyRules.MaxLodges}개)"),
            PlaceResult.TooLong => Lang.T("길이 너무 김"),
            _ => r.ToString(),
        };

        public static string TrainText(TrainResult r) => r switch
        {
            TrainResult.NotComplete => Lang.T("아직 짓는 중"),
            TrainResult.WrongBuilding => Lang.T("여기서 만들 수 없음"),
            TrainResult.QueueFull => Lang.T("대기열이 가득 참"),
            TrainResult.SpecialFull => Lang.F($"특수 병종 부대 {ScoutRules.MaxTeams}개가 가득 참"),
            TrainResult.NotEnoughFood => Lang.T("식량이 모자람"),
            TrainResult.NotEnoughWood => Lang.T("나무가 모자람"),
            TrainResult.NotEnoughStone => Lang.T("돌이 모자람"),
            TrainResult.AlreadyResearched => Lang.T("이미 연구했거나 연구 중"),
            _ => r.ToString(),
        };

        // ── 미니맵 ───────────────────────────────────────────

        private void RedrawMinimap()
        {
            var map = _game.Map;
            int size = MinimapPixels;
            if (_minimap == null || _minimap.width != size)   // 해상도·글자 크기를 바꾸면 다시 만든다
            {
                if (_minimap != null) { if (Application.isPlaying) Destroy(_minimap); else DestroyImmediate(_minimap); }
                _baseVersion = -1;
                _baseCells = null;
                _supplyKey = 0;
                _minimap = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                _base = new Color32[size * size];
                _pixels = new Color32[size * size];
            }
            if (_baseVersion != map.Version)
            {
                MinimapImage.UpdateBase(map, size, _base, ref _baseCells);
                _baseVersion = map.Version;
            }
            byte me = _game.PlayerTeam;
            var vision = Field.VisionOf(me);
            MinimapImage.ApplyFog(map, size, _base, vision, _pixels);

            var supply = Field.SupplySourcesOf(me);
            int key = supply.Count + 1;
            foreach (var (at, radius) in supply) key = key * 31 + (int)math.hash(new float3(at, radius));
            if (key != _supplyKey) { MinimapImage.SupplyOutline(map, size, supply, _supplyLine); _supplyKey = key; }
            MinimapImage.Supply(_pixels, _supplyLine);

            var colors = new Color32[UnitRenderer.TeamColors.Length];
            for (int t = 0; t < colors.Length; t++) colors[t] = MinimapImage.DotColor(UnitRenderer.TeamColors[t]);
            _minimapUnits.Clear();
            foreach (var u in Field.Units())
            {
                if (u.Team != me && (!vision.IsVisible(u.Position) || u.IsHiddenFrom(me))) continue;
                _minimapUnits.Add((u.Position, u.Team));
            }
            MinimapImage.Units(_pixels, size, map, _minimapUnits, colors, ref _minimapWork, _minimapTouched);

            // 건물은 유닛 점 위에 (본진에 병력이 몰려도 사령부가 보이게)
            var shown = new List<(Building Building, float2 At, byte Team)>();
            foreach (var e in Field.AllBuildingEntities())
            {
                byte team = Field.TeamOf(e);
                var p = Field.PositionOf(e);
                if (team == me || vision.IsVisible(p)) shown.Add((Field.BuildingOf(e), p, team));
            }
            shown.Sort((a, b) => MinimapImage.BuildingOrder(a.Building.Kind).CompareTo(MinimapImage.BuildingOrder(b.Building.Kind)));
            foreach (var (b, at, team) in shown)
                MinimapImage.Building(_pixels, size, map, b.Kind, b.Radius, b.Complete, at, colors[math.min(team, colors.Length - 1)]);
            StrategicOverlay.Current?.DrawMinimap(_pixels, size, map);   // 요충지 ▲◆·적 목격 고리 (graphics-plan 2단계)
            MissionMarkers.Current?.DrawMinimap(_pixels, size, map);   // 연습 미션의 표시한 곳
            _minimap.SetPixels32(_pixels);
            _minimap.Apply(false);
        }

        // ── 그리기 ───────────────────────────────────────────

        private GUIStyle _label, _button, _buttonCaption, _small, _smallRight, _tiny, _tinyWrap, _tinyLine, _labelRight;

        private GUIStyle _line, _lineCenter;

        private void Styles()
        {
            int fs = Mathf.RoundToInt(17 * Scale);   // 글자 크기 한 단계 키움 (사용자 요청 2026-12-20: 1600×900 에서 9~10px 로 너무 작았음)
            if (_label != null && _label.fontSize == fs) return;
            _label = new GUIStyle(GUI.skin.label) { fontSize = fs, richText = true };
            _label.normal.textColor = Color.white;
            // 한 줄 글자: 한글은 줄 높이가 커서 작은 화면에서 칸 아래가 잘리므로 칸 밖으로도 그린다
            _line = new GUIStyle(_label) { alignment = TextAnchor.MiddleLeft, wordWrap = false, clipping = TextClipping.Overflow };
            _lineCenter = new GUIStyle(_line) { alignment = TextAnchor.MiddleCenter };
            _small = new GUIStyle(_label) { fontSize = Mathf.RoundToInt(14 * Scale) };
            _smallRight = new GUIStyle(_small) { alignment = TextAnchor.UpperRight };
            _labelRight = new GUIStyle(_label) { alignment = TextAnchor.LowerRight };
            _tiny = new GUIStyle(_label) { fontSize = Mathf.RoundToInt(13 * Scale) };
            _tinyLine = new GUIStyle(_tiny) { wordWrap = false, padding = new RectOffset(1, 0, 0, 0), clipping = TextClipping.Overflow };
            _tinyWrap = new GUIStyle(_tiny) { wordWrap = true };
            _buttonCaption = new GUIStyle(_small) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(13 * Scale), clipping = TextClipping.Clip };
            _button = HudArt.Button(new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(14 * Scale), wordWrap = true, alignment = TextAnchor.MiddleCenter, richText = true });   // 청동 테두리 나무 버튼
        }

        /// <summary>이번 OnGUI 에서 마우스를 올린 버튼의 설명 (버튼이 있는 패널 위에 띄운다).</summary>
        private (HudTip Tip, Rect Anchor)? _tip;

        private void Hover(Rect cell, Rect panel, HudTip tip)
        {
            if (tip != null && cell.Contains(Event.current.mousePosition)) _tip = (tip, panel);
        }

        private void Panel(Rect r) => HudArt.Panel(r, Scale);   // 나무결 바탕 + 청동 테두리 (인터페이스 일러스트)

        // OnGUI 은 한 프레임에 여러 번(이벤트마다) 불리므로 무거운 세기는 프레임·선택 번호마다 한 번만 한다
        private int _guiFrame = -1, _guiVersion = -1, _guiUnits, _guiSlots, _guiBuilding, _guiWaiting;
        private Cost _guiIncome;
        private bool _guiHasSquad, _guiHasRoute;
        private SkillInfo[] _guiSkills;
        private UnitType _guiLead;
        private Texture _guiMachine;
        private string _guiInfo;

        private Texture MachineIcon(Entity e) => Field.IsSupplyCart(e) ? HudIcons.Cart
            : Field.IsSiege(e) ? HudIcons.ForPanelLabel(SiegeRules.NameOf(Field.SiegeOf(e))) : null;

        private void RefreshGuiCache()
        {
            int version = Selection != null ? Selection.Version : -1;
            if (_guiFrame == Time.frameCount && _guiVersion == version) return;
            _guiFrame = Time.frameCount;
            _guiVersion = version;
            var units = Field.UnitsOf(_game.PlayerTeam);
            _guiUnits = units.Count(u => !Field.IsSupplyCart(u));
            _guiSlots = Field.BuildSlotsOf(_game.PlayerTeam);
            int sites = Field.AllBuildingEntities().Where(e => Field.TeamOf(e) == _game.PlayerTeam).Select(Field.BuildingOf).Where(b => !b.Complete || b.Upgrading).Select(b => b.BuildOrder).Distinct().Count();
            _guiBuilding = math.min(sites, _guiSlots);
            _guiWaiting = sites - _guiBuilding;
            _guiIncome = Field.IncomeOf(_game.PlayerTeam);
            var chosen = SelectedSquads;
            _guiHasSquad = chosen.Count > 0;
            _guiHasRoute = chosen.Any(s => s.SupplyWaypoints.Count > 0);
            _guiSkills = SkillSlots;
            _guiLead = null;
            _guiMachine = null;
            _guiInfo = null;
            if (!HasUnits) return;
            _guiLead = Selection.Selected.Where(Field.IsAlive).Select(Field.TypeOf).Where(t => t != null)
                .GroupBy(t => t.Id).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.First()).FirstOrDefault();
            if (_guiLead == null) _guiMachine = Selection.Selected.Where(Field.IsAlive).Select(MachineIcon).FirstOrDefault(i => i != null);
            var groups = Selection.Selected.Where(Field.IsAlive).GroupBy(e => Field.TypeOf(e)?.Name ?? (Field.IsSupplyCart(e) ? Lang.F($"{SupplyCartRules.Name} (식량 {Field.CartLoad(e):0}/{SupplyCartRules.Capacity:0})") : Field.IsSiege(e) ? SiegeRules.NameOf(Field.SiegeOf(e)) : "?"))
                .OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}");
            var roster = Roster;
            var squadNames = Selection.Selected.Select(u => roster.SquadOf(u)).Where(s => s.HasValue).Select(s => s.Value).Distinct().OrderBy(s => s)
                .Select(s => { var q = roster.Squads[s]; return Lang.F($"{KeyBindings.SquadName(s)} 식량 {(q.FoodCapacity > 0f ? q.Food / q.FoodCapacity * 100f : 0f):0}%{(q.Starving ? Lang.T(" <color=#ff7060>굶주림</color>") : "")}"); });
            _guiInfo = Lang.F($"<b>선택 {Selection.Selected.Count}기</b>   {string.Join("  ", squadNames)}\n") + string.Join("   ", groups);
        }

        private void OnGUI()
        {
            if (Field == null || _white == null) return;
            Styles();
            RefreshGuiCache();
            _tip = null;
            DrawTop();
            DrawMinimap();
            if (Field.GameOver) { DrawVictory(); return; }   // 결과 화면 (13-19): 명령 판·부대 줄은 그리지 않는다
            DrawSquadBar();
            DrawInfo();
            DrawPanel();
            DrawSkillBar();
            DrawFormationBar();
            DrawVictory();
            DrawAlert();
            DrawIdleProducers();
            DrawPointVictory();
            DrawPresetWindow();
            if (_tip != null) HudTip.Draw(_tip.Value.Tip, _tip.Value.Anchor, Event.current.mousePosition, Scale, Field.EconomyOf(_game.PlayerTeam));   // 마우스를 올린 버튼의 이름·비용·설명
            else if (_groundTip != null)   // 땅의 칸 정보: 마우스 위쪽에, 위가 모자라면 아래쪽에
                HudTip.Draw(_groundTip, new Rect(_groundMouse.x, _groundMouse.y - 6f * Scale, 1f, 34f * Scale), _groundMouse, Scale, null);
            if (_cursorHint != null && Mouse.current != null)
            {
                var g = Gui(Mouse.current.position.ReadValue());
                var size = new Vector2(_label.CalcSize(new GUIContent(_cursorHint)).x + 4f, 26f * Scale);
                HudArt.FloatingLabel(AccessibilityOptions.BesideMouse(new Vector2(g.x, g.y), size, Scale, ScreenWidth, ScreenHeight), _cursorHint, _label);
            }
        }

        /// <summary>결과 화면 상태 (판이 끝난 뒤 결과 창 / 둘러보기, 13-19).</summary>
        public ResultScreen Result { get; } = new ResultScreen();

        /// <summary>
        /// 승리·패배 (사용자 결정 2026-12-22, docs/game-design.md 13-1 B): 사령부를 잃으면 패배까지 남은 시간을 경고하고,
        /// 판이 끝나면 결과 화면(13-19, <see cref="ResultScreen"/>)을 띄운다. "계속 보기" 뒤에는 위쪽 "결과 보기" 로 다시 연다.
        /// </summary>
        private void DrawVictory()
        {
            var f = Field;
            byte me = _game.PlayerTeam;
            var r = TopRect;
            if (!f.GameOver && f.DefeatCountdown(me) is float left)
                HudArt.FloatingLabel(new Rect(r.width * 0.5f - 260f * Scale, r.height + 6f * Scale, 520f * Scale, 26f * Scale),
                    Lang.F($"<color=#ff7060>사령부가 없습니다: {Mathf.CeilToInt(Mathf.Max(0f, left))}초 안에 새 사령부를 짓기 시작하지 않으면 패배</color>"), _lineCenter);
            if (_game.Session.Mission > 0) return;   // 연습 미션은 결과 화면 대신 미션 끝 화면 (MissionOverlay)
            switch (Result.ViewFor(f.GameOver))
            {
                case ResultScreen.View.Open:
                    if (OptionsMenu.IsOpen) return;   // ESC 옵션창이 위에 있으면 그쪽 먼저
                    int action = Result.Draw(_game.Session, me, Scale, ScreenWidth, ScreenHeight);
                    if (action == 1) PresentationBootstrap.ReturnToMenu();
                    else if (action == 2) Result.Dismiss();
                    break;
                case ResultScreen.View.Watching:
                    if (Result.DrawReopen(Scale, ScreenWidth, r.height + 6f * Scale)) Result.Reopen();
                    break;
            }
        }

        private void DrawTop()
        {
            var r = TopRect;
            HudArt.TopBar(r, Scale);
            byte me = _game.PlayerTeam;
            var economy = Field.EconomyOf(me);
            string starving = economy != null && economy.StarvingUnits > 0 ? Lang.F($"   <color=#ff7060>굶주림 {economy.StarvingUnits}기</color>") : "";
            int t = (int)_game.Session.GameTime;
            GUI.Label(new Rect(10f * Scale, 0f, r.width, r.height - 4f * Scale), Lang.F($"동시 건설 {_guiBuilding}/{_guiSlots}{(_guiWaiting > 0 ? Lang.F($" (기다림 {_guiWaiting})") : "")}   병력 {_guiUnits}{starving}   {t / 60:00}:{t % 60:00}"), _line);
            DrawResources(r);
            if (_noticeTimer > 0f && _notice != null)
            {
                float alpha = HudMotion.Alpha(NoticeSeconds - _noticeTimer, NoticeSeconds);
                var old = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, alpha);
                GUI.Label(new Rect(r.width * 0.5f - 150f * Scale, 0f, 300f * Scale, r.height - 4f * Scale), $"<color={HudMotion.Tint("#ffd060", alpha)}>{_notice}</color>", _lineCenter);
                GUI.color = old;
            }
            else if (_game.Speed.Allowed)   // 지금 게임 속도 (13-20)
                GUI.Label(new Rect(r.width * 0.5f - 150f * Scale, 0f, 300f * Scale, r.height - 4f * Scale), SpeedText(_game.Speed), _lineCenter);
        }

        /// <summary>오른쪽 위 자원: [식량 아이콘] 식량/최대  [나무] 나무  [돌] 돌 (글 내용은 <see cref="ResourceText"/> 와 같다).</summary>
        private void DrawResources(Rect top)
        {
            var e = Field.EconomyOf(_game.PlayerTeam);
            var items = new (Texture2D Icon, string Text, float Width)[]
            {
                (HudIcons.Food, e == null ? "-" : $"{e.Food:0} / {e.Capacity:0} <color=#9be08a>{Income(_guiIncome.Food)}</color>", 225f),
                (HudIcons.Wood, e == null ? "-" : $"{e.Wood:0} <color=#9be08a>{Income(_guiIncome.Wood)}</color>", 160f),
                (HudIcons.Stone, e == null ? "-" : $"{e.Stone:0} <color=#9be08a>{Income(_guiIncome.Stone)}</color>", 160f),
            };
            float icon = top.height - 8f * Scale, x = top.width - 10f * Scale;
            for (int i = items.Length - 1; i >= 0; i--)
            {
                float w = items[i].Width * Scale;
                x -= w;
                GUI.DrawTexture(new Rect(x, top.y + 2f * Scale, icon, icon), items[i].Icon);
                GUI.Label(new Rect(x + icon + 4f * Scale, top.y, w - icon - 4f * Scale, top.height - 4f * Scale), items[i].Text, _line);   // 왼쪽 글과 같은 높이 (아래 테두리에 닿지 않게)
            }
        }

        private void DrawMinimap()
        {
            var r = MinimapRect;
            Panel(new Rect(r.x - 3, r.y - 3, r.width + 6, r.height + 6));
            if (_minimap != null) GUI.DrawTexture(r, _minimap);
            DrawAlertBlink(r);
            if (_rts == null) return;

            // 카메라가 보는 지면: 화면 네 귀퉁이가 닿는 땅을 이은 네모 (화면을 돌리면 함께 돈다)
            var map = _game.Map;
            var plane = new Plane(Vector3.up, new Vector3(0f, _rts.Focus.y, 0f));
            var corners = new float2[4];
            for (int i = 0; i < 4; i++)
            {
                var ray = _rts.Camera.ViewportPointToRay(new Vector3(i == 1 || i == 2 ? 1f : 0f, i >= 2 ? 1f : 0f, 0f));
                if (!plane.Raycast(ray, out float t)) return;
                var hit = ray.GetPoint(t);
                corners[i] = (new float2(hit.x, hit.z) + new float2(map.HalfWidth, map.HalfHeight)) / new float2(2f * map.HalfWidth, 2f * map.HalfHeight);
            }
            float thick = Mathf.Max(1f, Mathf.Round(Scale));
            foreach (var (color, width) in new[] { (new Color(0f, 0f, 0f, 0.55f), thick + 2f), (Color.white, thick) })   // 밝은 땅에서도 보이게 어두운 선 위에
                for (int i = 0; i < 4; i++)
                {
                    float2 a = corners[i], b = corners[(i + 1) % 4];
                    if (MinimapImage.Clip(ref a, ref b))
                        Line(new Vector2(r.xMin + a.x * r.width, r.yMax - a.y * r.height), new Vector2(r.xMin + b.x * r.width, r.yMax - b.y * r.height), width, color);
                }
        }

        /// <summary>두 점을 잇는 비스듬한 선.</summary>
        private void Line(Vector2 a, Vector2 b, float width, Color color)
        {
            var (matrix, old, mouse) = (GUI.matrix, GUI.color, Event.current.mousePosition);
            GUI.color = color;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg, a);
            GUI.DrawTexture(new Rect(a.x, a.y - width / 2f, (b - a).magnitude, width), _white);
            (GUI.matrix, GUI.color) = (matrix, old);
            Event.current.mousePosition = mouse;   // matrix 를 바꾸면 마우스 자리가 다시 계산된다: 뒤에 그리는 단추의 설명 상자가 같은 자리를 보게
        }

        private void DrawInfo()
        {
            var r = InfoRect;
            if (r.width < 60f) return;
            Panel(r);
            var inner = new Rect(r.x + 10f * Scale, r.y + 8f * Scale, r.width - 20f * Scale, r.height - 16f * Scale);
            // 왼쪽 초상 (고른 유닛 중 가장 많은 병종의 3D 초상, 건물은 건물 그림)
            var portrait = new Rect(inner.x, inner.y, inner.height, inner.height);
            if (HasUnits || _building != Entity.Null)
            {
                if (HasUnits)
                {
                    var lead = _guiLead;
                    if (lead != null)
                    {
                        float k = lead.Stats.Mounted ? 0.6f : 0.62f;
                        HudArt.Portrait(portrait, UnitIcons.For(lead), Scale, new Rect(0.5f - k / 2f, 0.5f - k / 2f + 0.04f, k, k));
                    }
                    else HudArt.Portrait(portrait, _guiMachine, Scale);   // 병종이 없는 보급 수레·공성 병기
                }
                else HudArt.Portrait(portrait, HudIcons.Building(Field.BuildingOf(_building).Kind), Scale);
                inner = new Rect(portrait.xMax + 10f * Scale, inner.y, inner.xMax - portrait.xMax - 10f * Scale, inner.height);
            }
            if (HasUnits)
            {
                GUI.Label(inner, _guiInfo, _label);
            }
            else if (_building != Entity.Null)
            {
                var b = Field.BuildingOf(_building);
                var type = BuildingCatalog.Of(b.Kind);
                string state = !b.Complete ? Lang.F($"{(Field.IsBeingBuilt(_building) ? Lang.T("짓는 중") : Lang.T("차례를 기다리는 중"))} {b.Progress * 100f:0}% (동시에 {_guiSlots}곳)")
                    : b.Upgrading ? Lang.F($"체력 {Field.HealthOf(_building):0} / {type.MaxHp:0} · 증설 {(Field.IsBeingBuilt(_building) ? Lang.T("중") : Lang.T("차례 기다림"))} {b.Progress * 100f:0}%")
                    : Lang.F($"체력 {Field.HealthOf(_building):0} / {type.MaxHp:0}");
                string queue = Field.QueueLength(_building) > 0
                    ? Lang.F($"\n훈련: {(b.Training >= 0 ? Field.QueuedName(_game.PlayerTeam, b.Training) : "-")} {Field.TrainingProgress(_building) * 100f:0}% · 대기 {Field.QueueLength(_building)}/{EconomyRules.MaxQueue}")
                    : "";
                string title = type.Name;
                if (type.WoodPerSecond > 0f) queue += Lang.F($"\n나무 초당 +{type.WoodPerSecond:0.##}");
                if (type.StonePerSecond > 0f) queue += Lang.F($"\n돌 초당 +{type.StonePerSecond:0.##}");
                if (b.Kind == BuildingKind.Lodge) queue += Lang.F($"\n완성된 숙소 수만큼 건물을 동시에 짓습니다 (최대 {EconomyRules.MaxLodges})");
                if (TrainUnits(b.Kind) != null)
                    queue += Lang.F($"\n새 병력 → {RallyText(Field.RallySquadOf(_building))} 부대 (먼 부대는 걸어가 합류, 모두 가득 차면 대기)");
                if (EconomyRules.IsFort(b.Kind))
                {
                    var level = EconomyRules.Fortress(b.Level);
                    title += Lang.F($" {b.Level}단계");
                    string gate = !b.Complete ? ""
                        : Field.CaptureProgress(_building) > 0f ? Lang.F($" · <color=#ff7060>방어 병력 없음, 적이 점령 중 {Field.CaptureProgress(_building) * 100f:0}%</color>")
                        : Field.GateOpen(_building) ? Lang.T(" · <color=#ffd060>성문 열림 (방어 병력이 없어 적도 들어옴)</color>")
                        : Lang.T(" · 성문 닫힘 (우리 편만)");
                    queue += b.Complete
                        ? Lang.F($"\n주둔 {Field.GarrisonCount(_building)}/{level.Garrison}기 (받는 피해 ×{type.GarrisonDamageTaken:0.##}) · 창고 식량 {b.Stock:0}/{level.Capacity:0} · 목책 반경 {EconomyRules.FortRadius(b.Kind, b.Level):0}m{gate}")
                        : Lang.F($"\n완성하면 주둔 {level.Garrison}기 받는 피해 ×{type.GarrisonDamageTaken:0.##} · 창고 {level.Capacity:0} (주변 부대 식량 충전) · 망루 시야 {type.Sight:0}m");
                    if (b.Kind == BuildingKind.PlainFort) queue += Lang.F($" · 목책 안 밭 생산 ×{EconomyRules.PlainFortFarmBonus:0.#}");
                }
                if (b.Kind == BuildingKind.Farm && Field.FarmInPlainFort(_building))
                    queue += Lang.F($"\n성채 목책 안: 생산 ×{EconomyRules.PlainFortFarmBonus:0.#}");
                GUI.Label(inner, $"<b>{title}</b>   {state}{queue}", _label);
            }
            else GUI.Label(inner, (PanelBuildKinds.Length > 0 ? Lang.T("오른쪽 판에서 건물을 골라 바로 지으세요. 부대는 끌거나 부대 카드(") : Lang.T("부대는 끌거나 부대 카드(")) + KeyBindings.SquadName(0) + Lang.T("…)로, 내 건물은 클릭해 고릅니다."), _small);
        }

        // ── 부대 (부대 단위 운용, 사용자 결정 2026-12-16) ───────────

        private int _selectionVersion = -1;
        private int _lastSquadKey = -1;
        private float _lastSquadKeyTime;

        private SquadRoster Roster => Field.SquadsOf(_game.PlayerTeam);
        private ScoutRoster ScoutRoster => Field.ScoutsOf(_game.PlayerTeam);

        // ── 특수 병종 칸 (사용자 결정 2026-12-24, 13-18): ` 로 특수 칸을 고른 뒤 1~9 로 1-n부대 ──
        private const float ScoutPickSeconds = 3f;
        private float _scoutPickUntil = -1f;
        private int _scoutDigitFrame = -1;

        /// <summary>특수 칸을 고른 상태 (다음 1~9 가 작은 부대 고르기).</summary>
        public bool ScoutPicking => Time.unscaledTime < _scoutPickUntil;

        /// <summary>특수 칸을 고른다: 특수 병종 전부를 고르고, <see cref="ScoutPickSeconds"/> 초 안의 1~9 는 그 작은 부대만 고른다.</summary>
        public void PickScoutSlot()
        {
            if (Selection == null) return;
            var all = ScoutRoster.AllTeams.SelectMany(t => t.Units).Where(Field.IsAlive).ToList();
            if (all.Count > 0) Selection.SetSelection(all);
            _selectionVersion = Selection.Version;
            _building = Entity.Null;
            _scoutPickUntil = Time.unscaledTime + ScoutPickSeconds;
        }

        /// <summary>특수 병종 1-n부대(0부터)를 고른다 (additive 면 더한다). 없는 번호면 false.</summary>
        public bool SelectScoutTeam(int index, bool additive)
        {
            if (Selection == null || ScoutRoster[index] is not ScoutTeam team) return false;
            var members = team.Units.Where(Field.IsAlive).ToList();
            if (members.Count == 0) return false;
            Selection.SetSelection(additive ? Selection.Selected.Concat(members).Distinct().ToList() : members);
            _selectionVersion = Selection.Version;
            return true;
        }

        /// <summary>
        /// 병력은 부대 단위로만 움직인다: 선택이 바뀌면 고른 병력의 부대 전체로 넓힌다.
        /// 부대에 들지 않은 병력(사령부 근처에서 편입을 기다리는 중)은 고를 수 없다.
        /// </summary>
        private void ExpandSelectionToSquads()
        {
            if (Selection == null || Selection.Version == _selectionVersion) return;
            var roster = Roster;
            var result = new List<Entity>();
            var squads = new HashSet<int>();
            var scoutRoster = ScoutRoster;
            var scoutTeams = new HashSet<int>();
            var carts = new List<Entity>();
            foreach (var u in Selection.Selected)
            {
                if (!Field.IsAlive(u)) continue;
                if (Field.IsSupplyCart(u)) carts.Add(u);
                else if (roster.SquadOf(u) is int s && squads.Add(s)) result.AddRange(roster.Squads[s].Units.Where(Field.IsAlive));
                else if (scoutRoster.TeamOf(u) is ScoutTeam t && scoutTeams.Add(t.Index)) result.AddRange(t.Units.Where(Field.IsAlive));   // 특수 병종은 작은 부대째로
                else if (Field.IsSiege(u) && scoutRoster.TeamOf(u) == null) result.Add(u);   // 9칸이 모두 차서 못 든 공성 병기
            }
            if (result.Count == 0) result.AddRange(carts);   // 보급 수레는 수레만 골랐을 때만 (병력과 함께 끌면 뺀다)
            if (!result.SequenceEqual(Selection.Selected)) Selection.SetSelection(result);
            _selectionVersion = Selection.Version;
        }

        /// <summary>부대를 고른다 (additive 면 더한다). 같은 부대를 곧바로 다시 고르면 그 부대로 화면을 옮긴다.</summary>
        public void SelectSquad(int index, bool additive)
        {
            if (Selection == null) return;
            var squad = Roster.Squads[index];
            var members = squad.Units.Where(Field.IsAlive).ToList();
            if (members.Count == 0) return;
            var list = additive ? Selection.Selected.Concat(members).Distinct().ToList() : members;
            Selection.SetSelection(list);
            _selectionVersion = Selection.Version;
            if (_lastSquadKey == index && Time.unscaledTime - _lastSquadKeyTime < 0.4f && Field.SquadCenter(squad) is float2 c) _rts?.GlideTo(c);
            _lastSquadKey = index;
            _lastSquadKeyTime = Time.unscaledTime;
        }

        private void HandleSquadKeys()
        {
            var kb = Keyboard.current;
            if (kb == null || KeyBindings.Capturing) return;
            HandlePresetKey();
            for (int i = 0; i < SquadRoster.DefaultSquadCount; i++)
                if (KeyBindings.Pressed(GameKey.Squad1 + i)) SelectSquad(i, kb.shiftKey.isPressed);
            if (kb.backquoteKey.wasPressedThisFrame) PickScoutSlot();
            else if (ScoutPicking)
                for (int i = 0; i < ScoutRules.MaxTeams; i++)
                    if (KeyBindings.Pressed(GameKey.Scout1 + i))
                    {
                        SelectScoutTeam(i, kb.shiftKey.isPressed);
                        _scoutPickUntil = -1f;
                        _scoutDigitFrame = Time.frameCount;   // 이 프레임의 숫자는 부대 지정(ControlGroups)이 쓰지 않게
                    }
        }

        /// <summary>
        /// 부대 카드 줄: [대기] [F1] … [F9]. 카드마다 번호·구성 이름·인원, 진형, 병종별 인원(보병 흰색·궁병 초록·기병 금색), 식량 막대.
        /// 선택한 부대는 금색 테두리, 굶주리면 빨간 테두리. 누르면 그 부대 선택 (Shift = 더하기).
        /// </summary>
        private void DrawSquadBar()
        {
            var r = SquadBarRect;
            Panel(r);
            var roster = Roster;
            if (Event.current.type != EventType.Repaint)   // 그리지 않는 사건에는 누르는 자리만 (순서는 아래 그리기와 같아야 한다)
            {
                if (GUI.Button(CardRect(0), GUIContent.none, GUIStyle.none)) TogglePresets();
                DrawScoutCell(CardRect(1), null);
                for (int i = 0; i < roster.Squads.Count; i++)
                    if (GUI.Button(CardRect(i + 2), GUIContent.none, GUIStyle.none)) SelectSquad(i, Event.current.shift);
                return;
            }
            // 고른 유닛 집합·대기 칸은 10프레임마다(고른 유닛이 바뀌면 바로), 부대 체력·교전은 한 프레임에 한 부대씩 돌아가며 다시 센다 — 카드 줄 그리기 1ms 이하
            bool refresh = _cardCache.Begin(Selection != null ? Selection.Version : 0, roster.Squads.Count);
            if (refresh || _cardSelected == null || ++_waitFrame % 10 == 0)
            {
                _cardSelected = Selection != null ? new HashSet<Entity>(Selection.Selected) : new HashSet<Entity>();
                var waitingUnits = roster.Unassigned.ToList();
                var waitCounts = new Dictionary<string, int>();
                foreach (var u in waitingUnits) if (Field.TypeOf(u) is UnitType t) waitCounts[t.Key] = waitCounts.TryGetValue(t.Key, out int k) ? k + 1 : 1;
                _waitCard = new SquadCard
                {
                    Title = Lang.T("대기", "card"), Lead = SquadCardMath.Lead(waitCounts), Count = waitingUnits.Count, Health = -1f, Food = -1f,
                    Selected = waitingUnits.Count > 0 && waitingUnits.All(_cardSelected.Contains),
                };
            }
            var selected = _cardSelected;

            // 대기 칸: 부대에 들지 않은 병사, 같은 카드 모양 (graphics-plan 7단계 17번)
            var wait = CardRect(0);
            SquadCardView.Draw(wait, _waitCard, Scale);
            if (wait.Contains(Event.current.mousePosition)) Hover(wait, r, new HudTip(Lang.T("대기")).Line(Lang.T("어느 부대에도 들지 않은 병사")).Line(Lang.F($"{_waitCard.Count}기")).Line(Lang.T("누르면 부대 프리셋 창 (P)")));
            GUI.Button(wait, GUIContent.none, GUIStyle.none);

            DrawScoutCell(CardRect(1), selected);

            var em = Field.EntityManager;
            for (int i = 0; i < roster.Squads.Count; i++)
            {
                var squad = roster.Squads[i];
                var cell = CardRect(i + 2);
                var (health, combat, hill, hillFighting, all) = squad.Count > 0 ? _cardCache.Get(em, i, squad.Units, selected) : (0f, false, 0, false, false);
                var card = new SquadCard
                {
                    Title = squad.Veterancy > 0 ? KeyBindings.SquadName(i) + new string('★', squad.Veterancy) : KeyBindings.SquadName(i),   // 부대 숙련 별 (13-6 A)
                    Name = Lang.T(squad.Preset?.Name),
                    Lead = SquadCardMath.Lead(squad.CountsByType),
                    Count = squad.Count,
                    Capacity = squad.Preset != null ? squad.Preset.Total : SquadRoster.MaxSquadSize,
                    Health = health,
                    Food = squad.FoodCapacity > 0f ? Mathf.Clamp01(squad.Food / squad.FoodCapacity) : 0f,
                    Formation = squad.Formation,
                    Selected = all, Changing = _cardGlow.Left(i, all), Starving = squad.Starving, Starvation = squad.StarvationStage, InCombat = combat,
                    HillGuard = hill, HillFighting = hillFighting,
                    RearHit = RearHitMarks.Current != null ? RearHitMarks.Current.SquadFlash(i) : 0f,
                };
                SquadCardView.Draw(cell, card, Scale);
                if (cell.Contains(Event.current.mousePosition)) Hover(cell, r, SquadCardView.Tip(card, squad));   // 설명 글은 마우스를 올린 카드만 만든다
                GUI.Button(cell, GUIContent.none, GUIStyle.none);
            }
        }

        private HashSet<Entity> _cardSelected;
        private readonly CardGlow _cardGlow = new();   // 고를 때 테두리가 부드럽게 바뀜
        private SquadCard _waitCard;
        private int _waitFrame;
        private readonly SquadCardCache _cardCache = new();

        /// <summary>
        /// 특수 병종 칸 (13-18): "특수 `" 아래 1~9 작은 번호 칸 3×3. 칸마다 번호와 "정3"(정찰병)·"기3"(기병 정찰대)·"충2"·"투2".
        /// 번호 칸을 누르면 그 작은 부대, 제목을 누르면 특수 병종 전부 (Shift = 더하기).
        /// </summary>
        private void DrawScoutCell(Rect cell, HashSet<Entity> selected)
        {
            var scouts = ScoutRoster;
            if (Event.current.type != EventType.Repaint)   // 누르는 자리만
            {
                for (int i = 0; i < ScoutRules.MaxTeams; i++)
                    if (scouts[i] != null && GUI.Button(ScoutSlot(cell, i), GUIContent.none, GUIStyle.none)) SelectScoutTeam(i, Event.current.shift);
                if (GUI.Button(cell, GUIContent.none, GUIStyle.none)) PickScoutSlot();
                return;
            }
            var teams = scouts.AllTeams.ToList();
            bool any = teams.Count > 0 && teams.All(t => t.Units.All(u => !Field.IsAlive(u) || selected.Contains(u)));
            var border = ScoutPicking ? new Color(0.55f, 0.8f, 0.95f) : any ? new Color(0.98f, 0.78f, 0.3f) : HudArt.Gui(new Color(0.42f, 0.34f, 0.2f));
            int slots = 0;   // 번호 칸마다 0 빈 칸, 1 부대, 2 고른 부대
            for (int i = ScoutRules.MaxTeams - 1; i >= 0; i--)
                slots = slots * 3 + (scouts[i] == null ? 0 : scouts[i].Units.All(u => !Field.IsAlive(u) || selected.Contains(u)) ? 2 : 1);
            var key = (cell, border, -1f, slots);   // 두께 -1 = 특수 칸 (부대 카드와 섞이지 않게)
            if (!HudPlate.TryDraw(key))
            {
                HudPlate.Begin(true, cell);
                float t = (ScoutPicking || any ? 2.5f : 1.2f) * Scale;
                HudPlate.Fill(cell, border);
                HudPlate.Fill(new Rect(cell.x + t, cell.y + t, cell.width - 2 * t, cell.height - 2 * t), HudArt.Gui(new Color(0.13f, 0.115f, 0.095f, 0.96f)));
                for (int i = 0, s = slots; i < ScoutRules.MaxTeams; i++, s /= 3)
                    HudPlate.Fill(ScoutSlot(cell, i), s % 3 == 2 ? new Color(0.98f, 0.78f, 0.3f, 0.35f) : new Color(0f, 0f, 0f, s % 3 == 1 ? 0.45f : 0.2f));
                HudPlate.End(key);
            }
            SquadCardView.Text(new Rect(cell.x + 5f * Scale, cell.y + 2f * Scale, cell.width - 10f * Scale, 26f * Scale), Lang.T("<b>특수 `</b>"), _small);
            for (int i = 0; i < ScoutRules.MaxTeams; i++)
            {
                var slot = ScoutSlot(cell, i);
                var team = scouts[i];
                var (number, count) = ScoutTexts(i, team);
                SquadCardView.Text(slot, number, _tinyLine);
                // 칸이 좁아 번호는 위에 작게, 병종과 인원은 아래 줄에 (한 줄이면 인원이 밀려 잘렸다, 2026-12-25)
                if (team == null) continue;
                SquadCardView.Text(new Rect(slot.x, slot.y + 11f * Scale, slot.width + 2f * Scale, slot.height - 11f * Scale), count, _tinyLine);
                if (slot.Contains(Event.current.mousePosition)) Hover(slot, SquadBarRect, new HudTip(team.Name).Line($"{team.TypeName} {team.Count} / {scouts.CapOf(team.TypeId)}")
                    .Line(Lang.F($"누르면 이 부대만 선택 (` 다음 {i + 1})")));
                GUI.Button(slot, GUIContent.none, GUIStyle.none);
            }
            GUI.Button(cell, GUIContent.none, GUIStyle.none);
        }

        /// <summary>특수 칸 안의 번호 칸 자리 (3×3).</summary>
        private Rect ScoutSlot(Rect cell, int i)
        {
            float x = cell.x + 5f * Scale, top = cell.y + 26f * Scale, w = (cell.width - 10f * Scale) / 3f, h = (cell.yMax - 4f * Scale - top) / 3f;
            return new Rect(x + i % 3 * w, top + i / 3 * h, w - 1.5f * Scale, h - 1.5f * Scale);
        }

        private readonly (int Type, int Count, float Scale, string Number, string Text)[] _scoutTexts = new (int, int, float, string, string)[ScoutRules.MaxTeams];

        /// <summary>번호 칸 글자 (번호, 병종과 인원). 병종·인원·화면 크기가 바뀔 때만 새로 만든다.</summary>
        private (string Number, string Text) ScoutTexts(int i, ScoutTeam team)
        {
            ref var t = ref _scoutTexts[i];
            int type = team == null ? -1 : team.TypeId, n = team == null ? 0 : team.Count;
            if (t.Number != null && t.Type == type && t.Count == n && t.Scale == Scale) return (t.Number, t.Text);
            string color = team == null ? "#606060" : !team.IsScout ? "#e0a070" : team.Mounted ? "#e8c860" : "#e8e8e0";
            string number = team == null ? $"<color={color}>{i + 1}</color>" : $"<size={Mathf.RoundToInt(9 * Scale)}><color={color}>{i + 1}</color></size>";
            string text = team == null ? null : $"<size={Mathf.RoundToInt(12 * Scale)}><color={color}><b>{SpecialShort(team)}{team.Count}</b></color></size>";
            t = (type, n, Scale, number, text);
            return (number, text);
        }

        private static string SpecialShort(ScoutTeam t)
            => t.TypeId == SiegeRules.RamTypeId ? Lang.T("충", "short") : t.TypeId == SiegeRules.CatapultTypeId ? Lang.T("투", "short") : t.Mounted ? Lang.T("기", "short") : Lang.T("정", "short");

        /// <summary>병종별 인원 "창60 검50 궁40" (병종 순서, 보병 흰색·궁병 초록·기병 금색).</summary>
        private static string TypeCounts(Squad squad)
        {
            var parts = new List<string>();
            foreach (var t in UnitCatalog.All)
            {
                if (!squad.CountsByType.TryGetValue(t.Key, out int n) || n <= 0) continue;
                string color = t.Stats.Mounted ? "#e8c860" : t.Stats.IsRanged ? "#9ed88a" : "#e8e8e0";
                parts.Add($"<color={color}>{ShortName(t.Key)}{n}</color>");
            }
            return string.Join(" ", parts);
        }

        private static string ShortName(string key) => key switch
        {
            "spearman" => Lang.T("창", "short"), "swordsman" => Lang.T("검", "short"), "dagger" => Lang.T("단검", "short"), "hammer" => Lang.T("망치", "short"), "scout" => Lang.T("정찰", "short"),
            "archer" => Lang.T("궁", "short"), "longbow" => Lang.T("장궁", "short"), "crossbow" => Lang.T("석궁", "short"),
            "sword_cav" => Lang.T("기검", "short"), "lancer" => Lang.T("창기", "short"), "horse_archer" => Lang.T("기궁", "short"), "heavy_cav" => Lang.T("중기", "short"), "scout_cav" => Lang.T("기정", "short"),
            _ => key,
        };

        /// <summary>특수 칸 바탕: 부대 카드(SquadCardView)와 같은 나무색·청동 테두리 (선형 색 공간 보정).</summary>
        private void Card(Rect r, Color border, bool thick)
        {
            float t = (thick ? 2.5f : 1.2f) * Scale;
            Fill(r, border);
            Fill(new Rect(r.x + t, r.y + t, r.width - 2 * t, r.height - 2 * t), HudArt.Gui(new Color(0.13f, 0.115f, 0.095f, 0.96f)));
        }

        private void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, _white);
            GUI.color = old;
        }

        // ── 진형 ─────────────────────────────────────────

        private int _formationFrame = -1;
        private string _formationTitle;
        private FormationKind? _formationNow;

        /// <summary>지금 고른 것이 부대 하나 / 부대 여럿(전군) / 그 밖인지와 지금 진형 (프레임마다 한 번 계산).</summary>
        private void FormationState()
        {
            if (_formationFrame == Time.frameCount) return;
            _formationFrame = Time.frameCount;
            var (squads, rest) = Field.SplitBySquad(_game.PlayerTeam, Selection.Selected);
            if (squads.Count == 1 && rest.Count == 0) { _formationTitle = Lang.F($"{KeyBindings.SquadName(squads[0].Index)} 부대 진형"); _formationNow = squads[0].Formation; }
            else if (squads.Count >= 2) { _formationTitle = Lang.F($"전군 진형 (부대 {squads.Count}개)"); _formationNow = Roster.ArmyFormation; }
            else { _formationTitle = Lang.T("진형 (고른 무리)"); _formationNow = null; }
        }

        /// <summary>
        /// 진형 버튼 (스킬 줄 위): 방진·횡진·직진·추행진·학익진·어린진·원진. 누르면 그 자리에서 바로 고쳐 서고,
        /// 부대 하나면 그 부대 진형, 부대 여럿이면 부대 덩어리 배치(전군 진형)로 기억해 다음 이동에도 지킨다.
        /// </summary>
        private void DrawFormationBar()
        {
            if (!ShowsOrderBars) return;
            FormationState();
            var r = FormationBarRect;
            Panel(r);
            GUI.Label(new Rect(r.x + 5f * Scale, r.y + 2f * Scale, r.width, 24f * Scale), $"<b>{_formationTitle}</b>", _small);
            var kinds = Formation.All;
            for (int i = 0; i < kinds.Length; i++)
            {
                var cell = FormationCell(i);
                var old = GUI.backgroundColor;
                if (_formationNow == kinds[i]) GUI.backgroundColor = new Color(0.4f, 1f, 0.4f);
                // 아이콘(실제 진형 계산으로 찍은 점, FormationIcons) 왼쪽 + 이름 한 줄 (칸이 좁으면 글자를 줄여 잘리지 않게)
                bool pressed = GUI.Button(cell, GUIContent.none, _button);
                float icon = cell.height - 6f * Scale;
                GUI.DrawTexture(new Rect(cell.x + 3f * Scale, cell.y + 3f * Scale, icon, icon), FormationIcons.Of(kinds[i]), ScaleMode.ScaleToFit);
                HudTip.FitLabel(new Rect(cell.x + icon + 5f * Scale, cell.y, cell.width - icon - 7f * Scale, cell.height), Formation.ButtonName(kinds[i]), _buttonCaption);
                if (pressed)
                {
                    Field.ApplyFormation(_game.PlayerTeam, Selection.Selected, kinds[i]);
                    _formationFrame = -1;
                    Notice($"{Formation.Name(kinds[i])}: {Formation.Description(kinds[i])}");
                }
                GUI.backgroundColor = old;
                Hover(cell, r, new HudTip(Formation.Name(kinds[i])).Line(Formation.Description(kinds[i])).Line(_formationNow == kinds[i] ? Lang.T("<color=#9be08a>지금 진형</color>") : null));
            }
        }

        /// <summary>병영의 편입 부대를 차례로 바꾼다: 지정 없음 → F1 … F9 → 지정 없음.</summary>
        private void CycleRallySquad()
        {
            if (_building == Entity.Null) return;
            int? now = Field.RallySquadOf(_building);
            int? next = now is int n ? (n + 1 < Roster.Squads.Count ? n + 1 : (int?)null) : 0;
            Field.SetRallySquad(_building, next);
        }

        private static string RallyText(int? squad) => squad is int s ? KeyBindings.SquadName(s) : Lang.T("자동");

        private void DrawPanel()
        {
            var buttons = PanelButtons();
            _panelCount = buttons.Count;   // 판 크기를 정하므로 먼저
            var r = PanelRect;
            Panel(r);
            for (int i = 0; i < buttons.Count; i++)
            {
                var cell = PanelCell(i);
                var (label, active, action, tip) = buttons[i];
                var old = GUI.backgroundColor;
                if (active) GUI.backgroundColor = new Color(0.4f, 1f, 0.4f);
                // 병영 훈련 버튼은 병종 아이콘(내 스킨의 3D 모델, UnitIcons)을 글자 왼쪽에
                Texture icon = _building != Entity.Null && !HasUnits && TrainUnits(Field.BuildingOf(_building).Kind) is { } trained && i < trained.Length
                    ? UnitIcons.For(trained[i]) : HudIcons.ForPanelLabel(label);   // 나머지는 글자로 고른 명령·건물·길 아이콘 (그래픽)
                // 버튼은 아이콘 + 이름 + 단축키만 (비용·설명은 마우스를 올리면 설명 상자로)
                string[] parts = label.Split('\n');
                string name = parts[0];
                string key = parts.Length > 1 && parts[1].StartsWith("(") ? parts[1].Trim('(', ')', ' ') : null;   // "(A)" 꼴만 단축키
                if (icon == null)
                {
                    if (GUI.Button(cell, GUIContent.none, _button)) action();
                    float top = string.IsNullOrEmpty(key) ? 0f : 14f * Scale;   // 단축키가 있으면 이름은 그 아래 줄에
                    HudTip.FitLabel(new Rect(cell.x + 2f * Scale, cell.y + top, cell.width - 4f * Scale, cell.height - top), name, _buttonCaption);
                }
                else
                {
                    if (GUI.Button(cell, GUIContent.none, _button)) action();
                    float size = cell.height - 20f * Scale;
                    GUI.DrawTexture(new Rect(cell.center.x - size / 2f, cell.y + 3f * Scale, size, size), icon, ScaleMode.ScaleToFit);
                    HudTip.FitLabel(new Rect(cell.x + 2f * Scale, cell.yMax - 17f * Scale, cell.width - 4f * Scale, 16f * Scale), name, _buttonCaption);
                }
                if (!string.IsNullOrEmpty(key))   // 바꾼 키는 "숫자판 1" 처럼 길 수 있어 칸 너비에 맞춘다
                    HudTip.FitLabel(new Rect(cell.x + 3f * Scale, cell.y + 1f * Scale, cell.width - 6f * Scale, 18f * Scale), key.Length <= 2 ? $"<b>{key}</b>" : key, _small);
                GUI.backgroundColor = old;
                Hover(cell, r, tip);
            }
        }

        /// <summary>스킬 줄: Q·W·E·R 네 칸. 왼쪽 클릭 = 쓰기, 오른쪽 클릭 = 자동 사용 켜기/끄기 (켜지면 초록·"자동").</summary>
        private void DrawSkillBar()
        {
            if (!ShowsOrderBars) return;
            var r = SkillBarRect;
            Panel(r);
            var skills = _guiSkills;
            float pad = 6f * Scale, w = (r.width - pad) / UnitSkills.SlotCount;
            for (int i = 0; i < UnitSkills.SlotCount; i++)
            {
                var cell = new Rect(r.x + pad + i * w, r.y + pad, w - pad, r.height - 2f * pad);
                var skill = skills[i];
                string slotKey = KeyBindings.Label(GameKey.Skill1 + i);
                if (skill.Kind == SkillKind.None)
                {
                    GUI.Label(cell, $"<color=#707070>{slotKey}</color>", _small);
                    continue;
                }
                bool auto = skill.HasAuto && Field.IsSkillAuto(Selection.Selected, skill.Kind);
                var ev = Event.current;
                if (ev.type == EventType.MouseDown && ev.button == 1 && cell.Contains(ev.mousePosition))
                {
                    ToggleSkillAuto(i);
                    ev.Use();
                }
                var old = GUI.backgroundColor;
                if (_pending == Pending.Skill && _skill.Kind == skill.Kind) GUI.backgroundColor = new Color(0.4f, 1f, 0.4f);
                else if (auto) GUI.backgroundColor = new Color(0.5f, 0.85f, 1f);
                if (GUI.Button(cell, GUIContent.none, _button)) PressSkill(i);
                Hover(cell, r, new HudTip(skill.Name, slotKey).Line(skill.HasAuto ? (skill.Kind == SkillKind.Patrol ? Lang.T("오른쪽 클릭: 자동 정찰 켜기/끄기 (스스로 맵을 살핌)") : Lang.T("오른쪽 클릭: 자동 사용 켜기/끄기")) + (auto ? Lang.T(" (<color=#80d0ff>켜짐</color>)") : "") : null));
                GUI.backgroundColor = old;
                float icon = Mathf.Min(cell.width, cell.height) - 8f * Scale;
                GUI.DrawTexture(new Rect(cell.center.x - icon / 2f, cell.center.y - icon / 2f, icon, icon), HudIcons.Skill(skill.Kind));
                HudTip.FitLabel(new Rect(cell.x + 3f * Scale, cell.y + 1f * Scale, cell.width - 6f * Scale, 18f * Scale), slotKey.Length <= 2 ? $"<b>{slotKey}</b>" : slotKey, _small);
                if (auto) HudIcons.DrawAutoMark(cell);
            }
        }

        /// <summary>지금 명령 패널 버튼의 (글자, 설명 상자) — 시험용.</summary>
        public List<(string Label, HudTip Tip)> PanelTips => PanelButtons().Select(b => (b.Label, b.Tip)).ToList();

        private List<(string Label, bool Active, System.Action Action, HudTip Tip)> PanelButtons()
        {
            var list = new List<(string, bool, System.Action, HudTip)>();
            if (OnlyCarts) { }   // 보급 수레는 스스로 움직인다
            else if (HasUnits)
            {
                list.Add((Lang.T("공격 이동\n(A)"), _pending == Pending.AttackMove || Selection.PendingAttackMove, () => Begin(Pending.AttackMove),
                    new HudTip(Lang.T("공격 이동"), "A").Line(Lang.T("땅을 고르면 가는 길에 만난 적과 싸우며 이동"))));
                list.Add((Lang.T("정지\n(S)"), false, () => Selection.StopSelected(), new HudTip(Lang.T("정지"), "S").Line(Lang.T("하던 이동·공격을 멈춤"))));
                string holdKey = KeyBindings.Label(GameKey.Hold);
                list.Add((Lang.F($"자리 지키기\n({holdKey})"), Selection.SelectedHolding, () => Selection.HoldSelected(),
                    new HudTip(Lang.T("자리 지키기"), holdKey).Line(Lang.T("제자리에서 닿는 적만 칩니다. 쫓아가지 않습니다."))
                        .Line(Lang.T("Shift 와 함께: 예약한 이동을 마치고 각자 자리에 닿으면 지킴 · 정지(S)나 다른 명령으로 풂"))));

                string retreatKey = KeyBindings.Label(GameKey.Retreat);
                list.Add((Lang.F($"후퇴\n({retreatKey})"), false, () => { if (Selection.RetreatSelected() is { } text) Notice(text); },
                    new HudTip(Lang.T("후퇴"), retreatKey).Line(Lang.T("고른 부대가 반격하지 않고 가장 가까운 보급원으로 빠르게 물러남"))
                        .Line(Lang.F($"이동 속도 ×{SquadRules.RetreatSpeed} · {SquadRules.RetreatLockSeconds:0}초 동안 다른 명령 불가 · 쿨타임 {SquadRules.RetreatCooldownSeconds:0}초"))));
                if (_guiHasSquad && Field.EconomyOf(_game.PlayerTeam) != null)
                {
                    list.Add((Lang.T("보급 경로\n(O)"), _pending == Pending.SupplyRoute, BeginSupplyRoute,
                        new HudTip(Lang.T("보급 경로"), "O").Line(Lang.T("보급 범위 밖으로 나간 부대에는 수레가 저절로 생겨 식량을 나릅니다")).Line(Lang.T("길이 있으면 길로, 없으면 들판으로 갑니다"))
                            .Line(Lang.F($"지날 자리를 차례로 클릭하면 그 길로 다닙니다 (최대 {SupplyCartRules.MaxWaypoints}곳, 오른쪽 클릭으로 끝)"))));
                    if (_guiHasRoute)
                        list.Add((Lang.T("자동 경로"), false, ClearSupplyRoute, new HudTip(Lang.T("자동 경로")).Line(Lang.T("찍어 둔 자리를 지우고 수레가 스스로 길을 고릅니다"))));
                }
            }
            else if (_building != Entity.Null)
            {
                var b = Field.BuildingOf(_building);
                if (b.Kind == BuildingKind.CommandCenter)
                {
                    var scouts = Field.ScoutsOf(_game.PlayerTeam);
                    if (scouts.TrainingLevel < ScoutRules.MaxTrainingLevel)
                    {
                        int next = scouts.TrainingLevel + 1;
                        list.Add((Lang.F($"정찰 훈련 {next}\n(E)"), Field.ScoutTrainingPending(_game.PlayerTeam), ResearchScoutTraining,
                            new HudTip(Lang.F($"정찰 훈련 {next}단계"), "E").WithCost(ScoutRules.TrainingCost(next))
                                .Line(Lang.F($"연구 시간 {ScoutRules.TrainingSeconds(next):0}초"))
                                .Line(Lang.F($"정찰대 팀당 인원 {scouts.Cap} → {ScoutRules.CapFor(next)}명 (진영 전체, 사령부가 부서져도 남음)"))));
                    }
                }
                else if (TrainUnits(b.Kind) is { } trained)
                {
                    for (int i = 0; i < trained.Length; i++)
                    {
                        var t = trained[i];
                        list.Add(($"{t.ButtonName}\n({i + 1})", false, () => Train(t), HudTip.ForUnit(t, (i + 1).ToString())));
                    }
                    if (b.Kind == BuildingKind.Barracks)
                    {
                        list.Add(($"{SiegeRules.NameOf(SiegeKind.Ram)}\n(9)", false, () => TrainSiege(SiegeKind.Ram), SiegeTip(SiegeKind.Ram, "9")));
                        list.Add(($"{SiegeRules.NameOf(SiegeKind.Catapult)}\n(0)", false, () => TrainSiege(SiegeKind.Catapult), SiegeTip(SiegeKind.Catapult, "0")));
                    }
                    for (int i = 0; i < TroopResearch.Groups.Length; i++)
                    {
                        var group = TroopResearch.Groups[i];
                        if (TroopResearch.PlaceOf(group) != b.Kind) continue;
                        int next = Field.ResearchLevel(_game.PlayerTeam, group) + 1;
                        if (next > TroopResearch.MaxLevel) continue;
                        list.Add((Lang.F($"{TroopResearch.Name(group)} 연구 {next}\n({ResearchKeys[i]})"), Field.ResearchPending(_game.PlayerTeam, group), () => ResearchTroops(group),
                            new HudTip(Lang.F($"{TroopResearch.Name(group)} 무기·갑옷 {next}단계"), ResearchKeys[i]).WithCost(TroopResearch.CostOf(next))
                                .Line(Lang.F($"연구 시간 {TroopResearch.SecondsOf(next):0}초"))
                                .Line(Lang.F($"{TroopResearch.Name(group)} 전체 공격 +{TroopResearch.Step * next * 100f:0}% · 받는 피해 -{TroopResearch.Step * next * 100f:0}%"))));
                    }
                    list.Add((Lang.F($"편입 부대\n{RallyText(Field.RallySquadOf(_building))}"), false, CycleRallySquad,
                        new HudTip(Lang.T("편입 부대")).Line(Lang.F($"지금: {RallyText(Field.RallySquadOf(_building))}")).Line(Lang.T("누를 때마다 훈련한 병사가 들어갈 부대를 차례로 바꿈"))));
                }
                else if (EconomyRules.IsFort(b.Kind) && b.Level < EconomyRules.MaxFortressLevel)
                {
                    var next = EconomyRules.Fortress(b.Level + 1);
                    list.Add((Lang.F($"증설 {b.Level + 1}단계\n(U)"), b.Upgrading, UpgradeFortress,
                        new HudTip(Lang.F($"증설 {b.Level + 1}단계"), "U").WithCost(next.UpgradeCost)
                            .Line(Lang.F($"걸리는 시간 {EconomyRules.UpgradeSecondsOf(b.Kind, b.Level + 1):0}초"))
                            .Line(Lang.F($"창고 식량 {next.Capacity:0} · 주둔 {next.Garrison}기"))));
                }
            }
            else if (Field.EconomyOf(_game.PlayerTeam) != null)
            {
                // 건설 판: 아무것도 고르지 않았을 때 (일꾼 없이 바로 짓는다, 13-18)
                foreach (var k in PanelBuildKinds)
                {
                    string key = KeyBindings.BuildKey(k) is { } bound ? KeyBindings.Label(bound) : null;
                    var type = BuildingCatalog.Of(k);
                    list.Add(($"{type.ButtonName}\n({key})", _pending == Pending.Build && _buildKind == k, () => BeginBuild(k), HudTip.ForBuilding(type, key)));
                }
                if (_game.Session.Mission > 0) return list;   // 연습 미션: 길·다리는 없다
                string dirt = KeyBindings.Label(GameKey.DirtRoad), paved = KeyBindings.Label(GameKey.PavedRoad), bridge = KeyBindings.Label(GameKey.Bridge);
                list.Add((Lang.F($"흙길\n({dirt})"), _pending == Pending.Road && _roadKind == TerrainType.DirtRoad, () => BeginRoad(TerrainType.DirtRoad),
                    new HudTip(Lang.T("흙길"), dirt).WithCost(EconomyRules.RoadCellPrice(TerrainType.DirtRoad), Lang.T("칸당")).Line(Lang.T("두 점을 찍어 길을 깖. 보급 수레도 길로 다님"))));
                list.Add((Lang.F($"돌길\n({paved})"), _pending == Pending.Road && _roadKind == TerrainType.PavedRoad, () => BeginRoad(TerrainType.PavedRoad),
                    new HudTip(Lang.T("돌길"), paved).WithCost(EconomyRules.RoadCellPrice(TerrainType.PavedRoad), Lang.T("칸당")).Line(Lang.T("두 점을 찍어 길을 깖. 보급 수레도 길로 다님"))));
                list.Add((Lang.F($"다리\n({bridge})"), _pending == Pending.Bridge, () => Begin(Pending.Bridge),
                    new HudTip(Lang.T("다리"), bridge).WithCost(BuildingCatalog.Bridge.Cost, Lang.T("칸당")).Line(Lang.T("강 양쪽을 찍어 놓음")).Line(Lang.T("물줄기는 느리고 피해 +15%, 여울은 그냥 건넘"))));
            }
            return list;
        }
    }
}
