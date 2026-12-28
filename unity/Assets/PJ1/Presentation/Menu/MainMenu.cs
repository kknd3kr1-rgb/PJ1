using System;
using System.Collections;
using System.Collections.Generic;
using PJ1.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PJ1.Presentation
{
    /// <summary>
    /// 게임 앞 화면 (IMGUI): 실행 로딩 → 첫 화면(제목·메뉴, 내 스킨으로 행군하는 병종 행렬) → 게임 설정 / 병종 스킨 → 전장 준비 로딩 → 게임.
    /// · 게임 설정: 게임 종류, 팀 수·색·난이도, 맵 크기·지형, 시작 자원, 요충지 승리, 지도 번호 → <see cref="PresentationBootstrap.StartGame"/>
    /// · 병종 스킨: 왼쪽 병종 목록, 가운데 돌아가는 3D 미리보기(실제 유닛 셰이더), 오른쪽 부위별 ◀ ▶ 고르기. 나갈 때 저장 (<see cref="SkinSettings"/>)
    /// 그림체는 게임 중 화면과 같은 나무·청동 틀(<see cref="HudArt"/>). 어느 화면이나 왼쪽 아래 "뒤로" = Esc, 주된 단추는 오른쪽 아래.
    /// </summary>
    public sealed class MainMenu : MonoBehaviour
    {
        /// <summary>게임 이름 (정해지면 바꾼다).</summary>
        public const string GameTitle = "PJ1";
        public static string Subtitle => Lang.T("대규모 전투 실시간 전략");
        /// <summary>첫 화면 오른쪽 아래의 버전. 출시 빌드 도구(tools/build)가 적는 게임 버전을 그대로 보인다 (버그 신고에 적는 값).</summary>
        public static string Version => Lang.F($"버전 {Application.version}");

        private enum Page { Boot, Title, Setup, Skins, Presets, Credits, Load, Achievements, Missions, Loading }

        private Page _page = Page.Boot;
        private Camera _cam;
        private float _bootProgress;
        private string _bootText = Lang.T("시작하는 중");
        private const float ShowSeconds = 0.2f;
        private float _show = 1f;      // 새 화면 내용이 나타난 정도 (0 → 1). 배경은 그대로 두고 어둡기만 이어서 바뀐다
        private float _dimFrom;        // 바뀌기 전 배경 어둡기
        private bool _titleStays;      // 첫 화면 ↔ 게임 설정: 제목과 행군 행렬은 그대로
        private float _loadProgress;   // 게임 준비 (로딩 화면 막대)
        private string _loadText = "";

        private static bool HasTitle(Page p) => p is Page.Title or Page.Setup;
        private static float DimOf(Page p) => HasTitle(p) ? 0f : p == Page.Boot ? 0.75f : 0.45f;
        private float Dim => Mathf.Lerp(_dimFrom, DimOf(_page) + (_page == Page.Setup ? 0.3f * Live : 0f), _show);   // 게임 설정은 글이 많아 장면을 조금 더 어둡게
        private MenuScene _scene;   // 뒤에 보이는 살아 있는 장면 (준비되기 전과 판을 차릴 때는 정지 그림)
        private float Live => _scene != null ? _scene.Weight : 0f;

        private Texture2D _backdrop, _white;
        private UnitPortrait _lineup, _portrait;
        private readonly Dictionary<(int, UnitSkin), Mesh> _meshes = new();
        private readonly List<(Mesh, InstanceData[])> _batches = new();

        // 게임 설정
        private static readonly int[] UnitChoices = { 200, 500, 1000, 2000 };   // 전투 연습만 (본 게임은 사령부·일꾼 숙소·정찰대로 시작)
        private static readonly StartResources[] ResourceOrder = { StartResources.Low, StartResources.Normal, StartResources.High };
        private static readonly AiDifficulty[] DifficultyOrder = { AiDifficulty.Easy, AiDifficulty.Normal, AiDifficulty.Hard, AiDifficulty.VeryHard };   // 매우 어려움: 식량 보너스 (2026-12-27)
        private int _teams = 2, _unitChoice = 0, _seed = 12345, _mapSize = GameSetup.MapSizes.Length - 1;
        private bool _practice, _pointVictory;
        private TerrainStyle _terrain;
        private StartResources _resources;
        private readonly AiDifficulty[] _difficulties = new AiDifficulty[4];   // 기본 보통
        private readonly int[] _colors = { 0, 1, 2, 3 };

        // 스킨 화면
        private int _type;
        private bool _dirty, _walkPreview = true;
        private float _portraitYaw = 200f;

        private static readonly string[] Tips =
        {
            "창병은 기병의 돌격을 막고, 단검병은 숲에서 궁병을 덮칩니다.",
            "고지대를 먼저 차지하면 궁병의 사거리가 늘어납니다.",
            "정찰병으로 적을 먼저 보는 쪽이 싸움을 고릅니다.",
            "보급 범위를 벗어난 부대는 식량을 먹고, 굶으면 약해집니다.",
            "오른쪽 버튼을 끌면 화면을 돌리고, 휠로 확대합니다.",
        };
        private string _tip;

        private SaveEntry _openFirst;   // 게임 중 "불러오기": 첫 화면 대신 바로 여는 저장

        public static MainMenu Show(Camera cam, SaveEntry open = null)
        {
            var m = new GameObject("PJ1 Menu").AddComponent<MainMenu>();
            m._cam = cam;
            m._openFirst = open;
            MenuMusic.Begin(cam, m);
            return m;
        }

        private IEnumerator Start()
        {
            float t0 = Time.realtimeSinceStartup;
            if (CaptureMode.MenuRequested)
            {
                Application.wantsToQuit += () => { Debug.Log($"[메뉴] 종료 요청 ({_page}, {Time.realtimeSinceStartup:F1}초)\n{Environment.StackTrace}"); return true; };
                Application.focusChanged += f => Debug.Log($"[메뉴] 창 포커스 {f} ({Time.realtimeSinceStartup:F1}초)");
            }
            _white = Texture2D.whiteTexture;
            UnitPortrait.ClearFog();
            Step(0.1f, Lang.T("화면 준비"));
            yield return null;   // 로딩 화면을 먼저 한 번 그린다
            if (CaptureMode.MenuRequested)
            {
                System.IO.Directory.CreateDirectory(CaptureMode.Folder);
                Step(0.4f, Lang.T("스킨 불러오기"));
                yield return new WaitForSecondsRealtime(0.3f);
                ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(CaptureMode.Folder, "boot.png"));
                yield return null;
            }

            LoadBackdrop();
            Step(0.35f, Lang.T("스킨 불러오기"));
            yield return null;

            var skins = SkinSettings.Player;
            Step(0.55f, Lang.T("병종 모양 만들기"));
            yield return null;
            for (int i = 0; i < UnitCatalog.All.Count; i++) MeshFor(i, skins[i]);

            Step(0.85f, Lang.T("미리보기 준비"));
            yield return null;
            _lineup = new UnitPortrait(1920, 600);
            _portrait = new UnitPortrait(768, 768);

            Step(1f, Lang.T("완료"));
            while (Time.realtimeSinceStartup - t0 < 0.9f) yield return null;   // 로딩 화면이 깜빡이고 사라지지 않게 잠깐 둔다
            if (_openFirst != null) { StartCoroutine(ContinueRoutine(_openFirst)); yield break; }
            if (Pending != PendingStart.None)   // 미션 끝 화면의 "다음 미션"·"다시 하기"·"처음 하기": 첫 화면을 거쳐 바로 시작
            {
                var (what, number) = (Pending, PendingMission);
                Pending = PendingStart.None;
                if (what == PendingStart.Mission) StartMission(number);
                else StartCoroutine(StartGameRoutine(guided: true));
                yield break;
            }
            Go(Page.Title);
            _scene = MenuScene.Begin(_cam);
            if (CaptureMode.MenuRequested) StartCoroutine(CaptureTour());
        }

        /// <summary>캡처 모드(-pj1-capture-menu): 화면마다 찍고 게임을 시작한다. 저장한 스킨은 바꾸지 않는다.</summary>
        private IEnumerator CaptureTour()
        {
            string dir = CaptureMode.Folder;
            System.IO.Directory.CreateDirectory(dir);
            int n = 0;
            IEnumerator Shot(string name, float wait)
            {
                yield return new WaitForSecondsRealtime(wait);
                ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(dir, $"menu{n++:D2}_{name}.png"));
                yield return null;
                yield return null;
            }
            yield return Shot("title", 1.5f);
            Go(Page.Setup);
            yield return Shot("setup", 0.8f);
            Go(Page.Skins);
            foreach (var t in new[] { UnitCatalog.Swordsman, UnitCatalog.HeavyCavalry, UnitCatalog.Longbowman })
            {
                _type = t.Id;
                yield return Shot($"skins_{t.Key}", 1.0f);
            }
            _dirty = false;
            Go(Page.Title);
            yield return new WaitForSecondsRealtime(0.5f);
            StartCoroutine(StartGameRoutine());
            yield return Shot("loading", 0.45f);
        }

        private bool _ownBackdrop;   // 코드로 만든 그림만 지운다 (읽어 온 그림은 지우면 안 됨)

        /// <summary>배경 그림. 그림 파일이 없으면 코드로 그린다.</summary>
        private void LoadBackdrop()
        {
            _backdrop = Resources.Load<Texture2D>("PJ1/menu_backdrop");
            _ownBackdrop = _backdrop == null;
            if (_ownBackdrop) _backdrop = MenuBackdrop.Make(960, 540, 20241217);
        }

        private void Step(float progress, string text) { _bootProgress = progress; _bootText = text; }

        private void Go(Page page)
        {
            if (_page == Page.Skins && page != Page.Skins && _dirty) { SkinSettings.Save(); _dirty = false; }
            _dimFrom = Dim;
            _titleStays = HasTitle(_page) && HasTitle(page);
            _show = 0f;
            _page = page;
            if (page == Page.Title)
            {
                var saves = SaveFiles.List();
                _hasSaves = saves.Count > 0;
                _slots = saves;
                DescribeSaves();
            }
            if (page == Page.Missions) { _missions = MissionInfo.All(); _missionsDone = MissionProgress.Load(); }
            if (page == Page.Achievements) _achievementRows = AchievementRow.All(AchievementStore.Record);
            if (page == Page.Load) { _saves.Open(saving: false, _loadError); _loadError = null; }
            if (CaptureMode.MenuRequested) Debug.Log($"[메뉴] 화면 {page} ({Time.realtimeSinceStartup:F1}초)");
        }

        /// <summary>앞 화면으로 ("뒤로" 단추와 Esc 가 같이 쓴다). 첫 화면과 로딩에서는 아무 일도 없다.</summary>
        private void Back()
        {
            if (_page == Page.Presets) Go(Page.Setup);
            else if (_page is Page.Setup or Page.Skins or Page.Credits or Page.Achievements or Page.Missions) Go(Page.Title);
            else if (_page == Page.Load && !_saves.Cancel()) Go(Page.Title);
        }

        private Mesh MeshFor(int type, UnitSkin skin)
        {
            if (!_meshes.TryGetValue((type, skin), out var mesh)) _meshes[(type, skin)] = mesh = UnitMeshes.Build(UnitCatalog.All[type], skin);
            return mesh;
        }

        private void Update()
        {
            _show = Mathf.Min(1f, _show + Mathf.Min(Time.unscaledDeltaTime, FadeState.MaxStep) / ShowSeconds);
            if (Keyboard.current != null && !KeyBindings.Capturing && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                if (_page == Page.Title && OptionsMenu.IsOpen) OptionsMenu.Toggle();
                else Back();
            }
            if (_page is Page.Title or Page.Setup) RenderLineup();
            if (_page == Page.Skins) RenderPortrait();
        }

        /// <summary>첫 화면 아래쪽: 내 스킨을 입은 14병종이 오른쪽으로 행군한다 (화면 끝에서 다시 왼쪽으로).</summary>
        private void RenderLineup()
        {
            if (_lineup == null || Live >= 1f) return;
            _batches.Clear();
            var skins = SkinSettings.Player;
            int n = UnitCatalog.All.Count;
            const float spacing = 1.6f, speed = 1.3f;
            float span = n * spacing, t = Time.unscaledTime * speed;
            for (int i = 0; i < n; i++)
            {
                float x = Mathf.Repeat(i * spacing + t, span) - span * 0.5f;
                float dist = t + i * 0.37f;
                var inst = UnitPortrait.Instance(new Vector3(x, 0, (i % 2) * 0.9f), Mathf.PI * 0.5f, 0, 1f, dist / 1.4f * Mathf.PI * 2f);
                _batches.Add((MeshFor(i, skins[i]), new[] { inst }));
            }
            _lineup.Render(_batches, new Vector3(0, 0.75f, 0.4f), 1.9f, -15f, new Color(0, 0, 0, 0), 18f);
        }

        /// <summary>스킨 화면 가운데: 고른 병종 하나를 천천히 돌리며 그린다.</summary>
        private void RenderPortrait()
        {
            if (_portrait == null) return;
            _portraitYaw += Time.unscaledDeltaTime * 25f;
            var type = UnitCatalog.All[_type];
            var skin = SkinSettings.Player[_type];
            bool mounted = type.Stats.Mounted;
            float phase = Time.unscaledTime * 1.3f / 1.4f * Mathf.PI * 2f;
            var inst = UnitPortrait.Instance(Vector3.zero, _portraitYaw * Mathf.Deg2Rad, 0, _walkPreview ? 1f : 0f, phase);
            _batches.Clear();
            _batches.Add((MeshFor(_type, skin), new[] { inst }));
            _portrait.Render(_batches, new Vector3(0, mounted ? 0.8f : 0.55f, mounted ? 0.2f : 0f), mounted ? 1.5f : 1.0f, 0f, new Color(0, 0, 0, 0), 22f);
        }

        private string _saveInfo, _loadError;   // 이어할 저장 설명, 열지 못한 이유
        private bool _hasSaves;
        private List<SaveEntry> _slots;
        private Language _saveInfoLanguage;

        /// <summary>이어할 저장의 설명을 지금 언어로 만든다.</summary>
        private void DescribeSaves()
        {
            _saveInfo = SaveFiles.Describe(_slots);
            _saveInfoLanguage = Lang.Current;
        }

        /// <summary>설정 창에서 언어를 바꾸면 저장 설명도 바로 따라간다 (설정 창은 첫 화면 위에 떠서 닫혀도 화면에 새로 들어오지 않는다).</summary>
        private void FollowLanguage()
        {
            if (_slots != null && _saveInfoLanguage != Lang.Current) DescribeSaves();
        }
        private readonly SaveListPanel _saves = new();
        private readonly AchievementPanel _achievements = new();
        private List<AchievementRow> _achievementRows = new();

        /// <summary>"이어하기"(slot 없음)는 가장 나중 저장을, "불러오기" 는 고른 저장을 연다. 못 열면 있던 화면으로 돌아와 이유를 보인다.</summary>
        private IEnumerator ContinueRoutine(SaveEntry slot = null)
        {
            _tip = Tips[UnityEngine.Random.Range(0, Tips.Length)];
            _continuing = true;
            yield return ShowLoading(Lang.T("저장 불러오기"));
            var session = slot == null ? SaveFiles.LoadNewest(out _loadError) : SaveFiles.Load(slot, out _loadError);
            if (session == null)
            {
                _continuing = false;
                Go(slot == null ? Page.Title : Page.Load);
                yield break;
            }
            yield return Prepare(null, session, guided: false);
        }
        private bool _continuing;

        private IEnumerator StartGameRoutine(bool guided = false)
        {
            _tip = Tips[UnityEngine.Random.Range(0, Tips.Length)];
            yield return ShowLoading(Lang.T("전장 만들기"));
            if (CaptureMode.MenuRequested) yield return new WaitForSecondsRealtime(0.6f);   // 캡처가 로딩 화면을 찍을 틈
            var options = guided ? FirstGameOptions() : SetupOptions();
            Debug.Log($"[메뉴] 게임 시작: 팀 {options.Teams}, 팀당 {options.UnitsPerTeam}기, 지도 {options.Seed}{(guided ? ", 첫 게임 안내" : "")}");
            yield return Prepare(options, null, guided);
        }

        /// <summary>로딩 화면을 다 나타나게 한다. 준비를 시작하면 화면이 멈추므로 그 전에 보여야 한다.</summary>
        private IEnumerator ShowLoading(string text)
        {
            _loadProgress = 0.03f;
            _loadText = text;
            Go(Page.Loading);
            while (_show < 1f) yield return null;
            yield return null;   // 다 나타난 모습을 한 번 그린 뒤
        }

        /// <summary>판을 나누어 차리며 진행을 보이고, 어두워졌다가 전장이 밝아지게 잇는다.</summary>
        private IEnumerator Prepare(PlaySession.Options options, PlaySession loaded, bool guided)
        {
            if (_scene != null) yield return _scene.End();   // 배경 장면을 치운 뒤에 진짜 판을 차린다
            var steps = PresentationBootstrap.StartSteps(_cam, options, loaded, spread: true);
            while (steps.MoveNext())
            {
                (_loadProgress, _loadText) = steps.Current;
                yield return null;
            }
            (_loadProgress, _loadText) = (1f, Lang.T("완료"));
            bool black = false;
            ScreenFade.Out(() => black = true);
            while (!black) yield return null;
            PresentationBootstrap.Begin(PlayGame.Current);
            if (guided) GuideOverlay.Attach(PlayGame.Current);
            if (PlayGame.Current.Session.Mission > 0) MissionOverlay.Attach(PlayGame.Current);   // 연습 미션 안내·표시한 곳·끝 화면
            ScreenFade.In(holdFrames: 3);   // 처음 몇 프레임은 HUD·그림자 준비로 느리다
            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (_dirty) SkinSettings.Save();
            if (_scene != null) Destroy(_scene.gameObject);
            _saves.Cancel();
            _lineup?.Dispose();
            _portrait?.Dispose();
            foreach (var m in _meshes.Values) Destroy(m);
            if (_ownBackdrop) Destroy(_backdrop);
        }

        // ── 그리기 ───────────────────────────────────────────

        private float S => AccessibilityOptions.MenuScale(GameHud.ScreenWidth, GameHud.ScreenHeight, _page == Page.Credits ? 960f : 860f);   // 만든 이 화면은 글이 길다
        private GUIStyle _title, _sub, _label, _small, _button, _big, _arrow, _listItem, _listOn, _header;
        private float _styleScale;

        private void Styles()
        {
            if (_title != null && Mathf.Approximately(_styleScale, S)) return;
            _styleScale = S;
            int F(float px) => Mathf.RoundToInt(px * S);
            _title = new GUIStyle(GUI.skin.label) { fontSize = F(110), fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperLeft };
            _title.normal.textColor = new Color(0.98f, 0.93f, 0.8f);
            _sub = new GUIStyle(_title) { fontSize = F(26), fontStyle = FontStyle.Normal };
            _sub.normal.textColor = new Color(0.9f, 0.85f, 0.74f);
            _label = new GUIStyle(GUI.skin.label) { fontSize = F(20), alignment = TextAnchor.MiddleLeft, wordWrap = true, richText = true };
            _label.normal.textColor = new Color(0.93f, 0.92f, 0.88f);
            _small = new GUIStyle(_label) { fontSize = F(15) };
            _small.normal.textColor = new Color(0.75f, 0.76f, 0.74f);
            _header = new GUIStyle(_label) { fontSize = F(16), fontStyle = FontStyle.Bold };
            _header.normal.textColor = new Color(0.85f, 0.72f, 0.45f);
            _big = new GUIStyle(_label) { clipping = TextClipping.Overflow, fontSize = F(34), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _big.normal.textColor = new Color(1f, 0.92f, 0.7f);

            _button = HudArt.Button(new GUIStyle(GUI.skin.button) { fontSize = F(24), alignment = TextAnchor.MiddleCenter });
            _arrow = new GUIStyle(_button) { fontSize = F(20) };
            _listItem = new GUIStyle(_button) { fontSize = F(19), alignment = TextAnchor.MiddleLeft, padding = new RectOffset(F(14), 4, 0, 0) };
            _listItem.normal.background = null;   // 고르지 않은 줄은 글자만
            _listOn = HudArt.Selected(_listItem);
        }

        private void OnGUI()
        {
            Styles();
            float w = GameHud.ScreenWidth, h = GameHud.ScreenHeight;   // 미리보기 도구가 크기를 바꿀 수 있게 HUD 와 같은 값
            DrawBackdrop(w, h, Dim);
            GUI.color = new Color(1f, 1f, 1f, _show);
            switch (_page)
            {
                case Page.Boot: DrawBoot(w, h); break;
                case Page.Title:
                    GUI.enabled = !OptionsMenu.IsOpen;   // 옵션창 뒤의 단추가 눌리지 않게
                    DrawTitle(w, h, true);
                    GUI.enabled = true;
                    break;
                case Page.Setup: DrawTitle(w, h, false); GUI.color = new Color(1f, 1f, 1f, _show); DrawSetup(w, h); break;
                case Page.Skins: DrawSkins(w, h); break;
                case Page.Presets: DrawPresets(w, h); break;
                case Page.Credits: DrawCredits(w, h); break;
                case Page.Load: DrawLoad(w, h); break;
                case Page.Achievements: DrawAchievements(w, h); break;
                case Page.Missions: DrawMissions(w, h); break;
                case Page.Loading: DrawLoading(w, h); break;
            }
            GUI.color = Color.white;
        }

        private void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            c.a *= old.a;   // 화면이 나타나는 중이면 함께 옅게
            GUI.color = HudArt.Gui(c);
            GUI.DrawTexture(r, _white);
            GUI.color = old;
        }

        private void DrawBackdrop(float w, float h, float dim)
        {
            float live = Live;
            if (live <= 0f) Fill(new Rect(0, 0, w, h), Color.black);
            if (live < 1f)
            {
                GUI.color = new Color(1f, 1f, 1f, 1f - live);
                if (_backdrop != null) GUI.DrawTexture(new Rect(0, 0, w, h), _backdrop, ScaleMode.ScaleAndCrop);
                GUI.color = Color.white;
            }
            if (_scene != null) _scene.DrawShade(w, h);   // 메뉴 글자가 읽히게 왼쪽을 어둡게
            if (dim > 0f) Fill(new Rect(0, 0, w, h), new Color(0, 0, 0, dim));
        }

        private void DrawBoot(float w, float h)
        {
            GUI.Label(new Rect(0, h * 0.36f, w, 140 * S), GameTitle, new GUIStyle(_title) { alignment = TextAnchor.UpperCenter });
            ProgressBar(new Rect(w * 0.3f, h * 0.62f, w * 0.4f, 10 * S), _bootProgress);
            GUI.Label(new Rect(w * 0.3f, h * 0.62f + 16 * S, w * 0.4f, 30 * S), Lang.F($"불러오는 중… {_bootText}"), new GUIStyle(_small) { alignment = TextAnchor.MiddleCenter });
        }

        private void ProgressBar(Rect r, float v)
        {
            Fill(r, new Color(0, 0, 0, 0.6f));
            Fill(new Rect(r.x, r.y, r.width * Mathf.Clamp01(v), r.height), new Color(0.85f, 0.66f, 0.3f));
        }

        private void DrawTitle(float w, float h, bool menu)
        {
            if (_titleStays) GUI.color = Color.white;
            // 아래쪽 행군 행렬 (투명 바탕 렌더 텍스처를 겹친다). 뒤 장면이 보이면 그쪽 병사가 행군하므로 옅어진다
            if (_lineup != null && Live < 1f)
            {
                var shown = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, shown.a * (1f - Live));
                float lh = w * _lineup.Texture.height / _lineup.Texture.width;
                GUI.DrawTexture(new Rect(0, h - lh * 0.98f, w, lh), _lineup.Texture, ScaleMode.StretchToFill, true);
                GUI.color = shown;
            }
            float x = 90 * S, y = 90 * S;
            Shadowed(new Rect(x, y, w, 140 * S), GameTitle, _title);
            Shadowed(new Rect(x + 6 * S, y + 128 * S, w, 40 * S), Subtitle, _sub);
            GUI.Label(new Rect(w - 260 * S, h - 40 * S, 240 * S, 30 * S), Version, new GUIStyle(_small) { alignment = TextAnchor.MiddleRight });
            if (!menu) return;
            GUI.color = new Color(1f, 1f, 1f, _show);

            FollowLanguage();
            float bw = 330 * S, bh = 58 * S, by = y + 230 * S, gap = 14 * S;
            if (CrashLog.PreviousRunCrashed)   // 지난 실행이 비정상 종료됨 (오류 기록은 저장 폴더의 Logs)
                Note(new Rect(x, by - 52 * S, 900 * S, 40 * S), _saveInfo != null ? Lang.T("지난번에 게임이 비정상 종료되었습니다. 이어하기로 마지막 저장을 열 수 있습니다.") : Lang.T("지난번에 게임이 비정상 종료되었습니다."));
            if (_saveInfo != null)   // 열 수 있는 저장이 있을 때만 맨 위에
            {
                if (GUI.Button(new Rect(x, by, bw, bh), Lang.T("이어하기"), _button)) StartCoroutine(ContinueRoutine());
                Note(new Rect(x + bw + 16 * S, by, 700 * S, bh), _loadError ?? _saveInfo);
                by += bh + gap;
            }
            if (_hasSaves)
            {
                if (GUI.Button(new Rect(x, by, bw, bh), Lang.T("불러오기"), _button)) Go(Page.Load);
                by += bh + gap;
            }
            float half = (bw - gap) / 2f;
            GUIStyle Narrow(string text) => HudArt.Fit(_button, text, half - 20 * S);   // 영어는 길어 반 너비 단추에서 글자를 줄인다
            if (GUI.Button(new Rect(x, by, half, bh), Lang.T("연습 미션"), Narrow(Lang.T("연습 미션")))) Go(Page.Missions);   // 짧은 미션 4개 (docs/tutorial-missions.md)
            if (GUI.Button(new Rect(x + half + gap, by, half, bh), Lang.T("처음 하기"), Narrow(Lang.T("처음 하기")))) StartCoroutine(StartGameRoutine(guided: true));   // 쉬움 AI 1팀 + 할 일 안내 (13-9)
            by += bh + gap;
            if (GUI.Button(new Rect(x, by, bw, bh), Lang.T("게임 시작"), _button)) Go(Page.Setup);
            if (GUI.Button(new Rect(x, by + (bh + gap), half, bh), Lang.T("병종 스킨"), Narrow(Lang.T("병종 스킨")))) Go(Page.Skins);
            if (GUI.Button(new Rect(x + half + gap, by + (bh + gap), half, bh), Lang.T("도전과제"), Narrow(Lang.T("도전과제")))) Go(Page.Achievements);
            if (GUI.Button(new Rect(x, by + 2 * (bh + gap), half, bh), Lang.T("설정"), Narrow(Lang.T("설정")))) OptionsMenu.Toggle();
            if (GUI.Button(new Rect(x + half + gap, by + 2 * (bh + gap), half, bh), Lang.T("만든 이"), Narrow(Lang.T("만든 이")))) Go(Page.Credits);
            if (GUI.Button(new Rect(x, by + 3 * (bh + gap), bw, bh), Lang.T("종료"), _button)) Quit();
        }

        /// <summary>배경 그림 위에 바로 뜨는 설명: 글자만큼 어두운 판을 깐다. 길면(저장을 못 연 까닭) 여러 줄로.</summary>
        private void Note(Rect r, string text)
        {
            float pad = 10 * S;
            var words = new GUIContent(text);
            _small.CalcMinMaxWidth(words, out _, out float want);
            float w = Mathf.Min(want + 2f, r.width - 2 * pad), h = _small.CalcHeight(words, w);
            var plate = new Rect(r.x, r.center.y - h * 0.5f - pad * 0.5f, w + 2 * pad, h + pad);
            Fill(plate, new Color(0, 0, 0, 0.6f));
            GUI.Label(new Rect(plate.x + pad, plate.y + pad * 0.5f, w, h), words, _small);
        }

        /// <summary>창 하나짜리 화면의 틀: 나무 판, 왼쪽 위 제목, 왼쪽 아래 "뒤로".</summary>
        private void Window(Rect r, string title)
        {
            Panel(r);
            GUI.Label(new Rect(r.x + 30 * S, r.y + 16 * S, r.width - 60 * S, 44 * S), title, new GUIStyle(_big) { alignment = TextAnchor.MiddleLeft });
            if (GUI.Button(Foot(r, 0), Lang.T("뒤로"), _button)) Back();
        }

        /// <summary>창 아래 단추 자리: 0 = 왼쪽 끝("뒤로"), 1 = 오른쪽 끝(주된 단추), 2 = 그 왼쪽.</summary>
        private Rect Foot(Rect r, int slot)
        {
            float bw = 240 * S, x = slot == 0 ? r.x + 30 * S : r.xMax - 30 * S - bw - (slot - 1) * (bw + 20 * S);
            return new Rect(x, r.yMax - 78 * S, bw, 54 * S);
        }

        /// <summary>불러오기: 저장 목록에서 골라 연다 (사용자 결정 2026-12-26).</summary>
        private void DrawLoad(float w, float h)
        {
            var r = new Rect(90 * S, 60 * S, Mathf.Min(1130 * S, w - 180 * S), h - 120 * S);
            Window(r, Lang.T("불러오기"));
            var area = new Rect(r.x + 30 * S, r.y + 76 * S, r.width - 60 * S, r.height - 76 * S - 94 * S);
            var open = _saves.Draw(area, slot => Foot(r, slot), S, null);
            if (open != null) StartCoroutine(ContinueRoutine(open));
        }

        /// <summary>연습 미션 고르기 (docs/tutorial-missions.md).</summary>
        private void DrawMissions(float w, float h)
        {
            var r = new Rect(90 * S, 60 * S, Mathf.Min(1100 * S, w - 180 * S), h - 120 * S);
            Window(r, Lang.T("연습 미션"));
            int pressed = _missionPanel.Draw(new Rect(r.x + 30 * S, r.y + 76 * S, r.width - 60 * S, r.height - 76 * S - 100 * S), _missions, _missionsDone, S);
            if (pressed > 0) StartMission(pressed);
        }

        private readonly MissionPanel _missionPanel = new();
        private MissionInfo[] _missions = MissionInfo.All();
        private int _missionsDone;

        /// <summary>미션 시작.</summary>
        private void StartMission(int number) => StartCoroutine(StartMissionRoutine(number));

        /// <summary>미션 판을 차린다 (<see cref="PlaySession.Options.Mission"/>, 고정 시드 지도). 안내 창은 <see cref="MissionOverlay"/>.</summary>
        private IEnumerator StartMissionRoutine(int number)
        {
            _tip = Tips[UnityEngine.Random.Range(0, Tips.Length)];
            yield return ShowLoading(Lang.T("전장 만들기"));
            Debug.Log($"[메뉴] 연습 미션 {number} 시작");
            yield return Prepare(new PlaySession.Options { Mission = number }, null, guided: false);
        }

        /// <summary>첫 화면을 다시 띄운 뒤 바로 시작할 판 (<see cref="MissionOverlay"/> 의 끝 화면 단추).</summary>
        public enum PendingStart : byte { None, Mission, FirstGame }
        public static PendingStart Pending;
        public static int PendingMission;

        /// <summary>도전과제 목록 (사용자 결정 2026-12-26, docs/achievements-plan.md).</summary>
        private void DrawAchievements(float w, float h)
        {
            var r = new Rect(90 * S, 60 * S, Mathf.Min(1300 * S, w - 180 * S), h - 120 * S);
            Window(r, Lang.T("도전과제"));
            _achievements.Draw(new Rect(r.x + 30 * S, r.y + 24 * S, r.width - 60 * S, r.height - 24 * S - 94 * S), _achievementRows, S);
        }

        /// <summary>만든 이·라이선스 (<see cref="Credits"/>).</summary>
        private void DrawCredits(float w, float h)
        {
            var r = new Rect(90 * S, 60 * S, Mathf.Min(1500 * S, w - 180 * S), h - 120 * S);
            Window(r, Lang.T("만든 이·라이선스"));
            float x = r.x + 30 * S;
            var head = new GUIStyle(_label) { fontStyle = FontStyle.Bold, wordWrap = true };
            head.normal.textColor = new Color(1f, 0.85f, 0.5f);
            var text = new GUIStyle(_small) { wordWrap = true, alignment = TextAnchor.UpperLeft };
            // 스크롤 없이 두 단: 왼쪽 = 그림 자료, 오른쪽 = 꼭 보여야 하는 출처·MIT 문구
            float gap = 40 * S, cw = (r.width - 60 * S - gap) * 0.5f, top = r.y + 84 * S, y = top;
            for (int i = 0; i < Credits.Sections.Length; i++)
            {
                string title = Lang.T(Credits.Sections[i].Title), words = Lang.T(Credits.Sections[i].Text);
                if (i == Credits.RightColumn) { x += cw + gap; y = top; }
                float hh = head.CalcHeight(new GUIContent(title), cw), th = text.CalcHeight(new GUIContent(words), cw);
                GUI.Label(new Rect(x, y, cw, hh), title, head);
                GUI.Label(new Rect(x, y + hh + 4 * S, cw, th), words, text);
                y += hh + th + 28 * S;
            }
        }

        private static void Quit()
        {
            Debug.Log("[메뉴] 종료 버튼");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void Shadowed(Rect r, string text, GUIStyle style)
        {
            var shadow = new GUIStyle(style);
            shadow.normal.textColor = new Color(0, 0, 0, 0.6f);
            GUI.Label(new Rect(r.x + 3 * S, r.y + 3 * S, r.width, r.height), text, shadow);
            GUI.Label(r, text, style);
        }

        private void Panel(Rect r) => HudArt.Panel(r, S);

        private void DrawSetup(float w, float h)
        {
            var r = new Rect(90 * S, 270 * S, 1130 * S, 580 * S);
            Window(r, Lang.T("게임 설정"));
            float x = r.x + 30 * S, top = r.y + 20 * S, rowH = 50 * S, col = 550 * S;
            float y = top + 56 * S;
            Rect Row()
            {
                var row = new Rect(x, y, col, rowH);
                y += rowH;
                return row;
            }
            _practice = Stepper(Row(), Lang.T("게임 종류"), _practice ? 1 : 0, 0, 1, v => v == 0 ? Lang.T("본 게임") : Lang.T("전투 연습")) == 1;
            if (_practice) _unitChoice = Stepper(Row(), Lang.T("팀당 연습 병력"), _unitChoice, 0, UnitChoices.Length - 1, v => Lang.F($"{UnitChoices[v]:N0}기"));
            _teams = Stepper(Row(), Lang.T("팀 수"), _teams, 2, 4, v => Lang.F($"{v}팀 (나 + AI {v - 1})"));
            _mapSize = Stepper(Row(), Lang.T("맵 크기"), _mapSize, 0, GameSetup.MapSizes.Length - 1, v => Lang.F($"{(v == 0 ? Lang.T("작게") : Lang.T("보통"))} ({GameSetup.MapSizes[v]}칸)"));
            _terrain = (TerrainStyle)Stepper(Row(), Lang.T("지형"), (int)_terrain, 0, 2, v => (TerrainStyle)v switch { TerrainStyle.Mountains => Lang.T("산악"), TerrainStyle.Plains => Lang.T("평야"), _ => Lang.T("균형") });
            _resources = ResourceOrder[Stepper(Row(), Lang.T("시작 자원"), Array.IndexOf(ResourceOrder, _resources), 0, 2, v => new[] { Lang.T("적음"), Lang.T("보통"), Lang.T("많음") }[v])];
            _pointVictory = Stepper(Row(), Lang.T("요충지 점령 승리"), _pointVictory ? 1 : 0, 0, 1, v => v == 0 ? Lang.T("끔") : Lang.T("켬 (절반 넘게 5분)")) == 1;
            var seedRow = Row();
            GUI.Label(new Rect(x, seedRow.y, 200 * S, rowH), Lang.T("지도 번호"), _label);
            GUI.Label(new Rect(x + 230 * S, seedRow.y, 180 * S, rowH), _seed.ToString(), new GUIStyle(_label) { alignment = TextAnchor.MiddleCenter });
            if (GUI.Button(new Rect(x + col - 130 * S, seedRow.y + 8 * S, 130 * S, rowH - 16 * S), Lang.T("무작위"), _arrow)) _seed = UnityEngine.Random.Range(1, 99999);

            DrawTeamRows(x + col + 40 * S, top + 56 * S, rowH);

            if (GUI.Button(Foot(r, 1), Lang.T("시작"), _button)) StartCoroutine(StartGameRoutine());
            GUI.enabled = !_practice;   // 전투 연습은 시작 군대 구성을 그대로 쓴다
            if (GUI.Button(Foot(r, 2), Lang.T("부대 프리셋"), _button)) Go(Page.Presets);
            GUI.enabled = true;
        }

        private readonly SquadPresetPanel _presetPanel = new();

        /// <summary>게임 시작 전 부대 프리셋 지정 (사용자 요청 2026-12-14). 바꿀 때마다 저장한다.</summary>
        private void DrawPresets(float w, float h)
        {
            var r = new Rect(90 * S, 60 * S, Mathf.Min(1200 * S, w - 180 * S), h - 120 * S);
            Window(r, Lang.T("부대 프리셋"));
            float x = r.x + 30 * S;
            GUI.Label(new Rect(x, r.y + 60 * S, r.width - 60 * S, 30 * S), Lang.T("새로 훈련한 병력이 앞 부대부터 여기 정한 병종과 수만큼 들어갑니다. 정하지 않은 부대는 아무 병종이나 받습니다."), _small);
            var body = new Rect(x, r.y + 104 * S, r.width - 60 * S, r.height - 200 * S);
            if (_presetPanel.Draw(body, SquadPresetSettings.Player, S) >= 0) SquadPresetSettings.Save();
        }

        /// <summary>팀마다 한 줄: 색 네모(누르면 다른 팀이 쓰지 않는 다음 색), 이름, AI 난이도.</summary>
        private void DrawTeamRows(float x, float y, float rowH)
        {
            GUI.Label(new Rect(x, y, 400 * S, rowH), Lang.T("팀 색 (누르면 바뀜) · AI 난이도"), _header);
            for (int t = 0; t < _teams; t++)
            {
                y += rowH;
                var swatch = new Rect(x, y + 9 * S, 44 * S, rowH - 18 * S);
                Fill(swatch, new Color(0.66f, 0.52f, 0.3f));   // 청동 테두리
                Fill(new Rect(swatch.x + 2f, swatch.y + 2f, swatch.width - 4f, swatch.height - 4f), UnitRenderer.Palette[_colors[t]].Color);
                if (GUI.Button(swatch, GUIContent.none, GUIStyle.none)) NextColor(t);
                string name = t == 0 ? Lang.T("나") : $"AI {t}";
                GUI.Label(new Rect(x + 56 * S, y, 130 * S, rowH), $"{name} · {Lang.T(UnitRenderer.Palette[_colors[t]].Name)}", _label);
                if (t == 0) continue;
                int at = Array.IndexOf(DifficultyOrder, _difficulties[t]);
                float ax = x + 190 * S, aw = 44 * S, vw = 150 * S;
                GUI.enabled = at > 0;
                if (GUI.Button(new Rect(ax, y + 6 * S, aw, rowH - 12 * S), "◀", _arrow)) at--;
                GUI.enabled = true;
                GUI.Label(new Rect(ax + aw, y, vw, rowH), new[] { Lang.T("쉬움"), Lang.T("보통"), Lang.T("어려움"), Lang.T("매우 어려움") }[at], new GUIStyle(_label) { alignment = TextAnchor.MiddleCenter });
                GUI.enabled = at < DifficultyOrder.Length - 1;
                if (GUI.Button(new Rect(ax + aw + vw, y + 6 * S, aw, rowH - 12 * S), "▶", _arrow)) at++;
                GUI.enabled = true;
                _difficulties[t] = DifficultyOrder[at];
            }
        }

        private void NextColor(int team)
        {
            int c = _colors[team];
            do c = (c + 1) % UnitRenderer.Palette.Length;
            while (Array.IndexOf(_colors, c) >= 0);   // 지금 안 보이는 팀의 색도 피해, 팀 수를 늘려도 겹치지 않게
            _colors[team] = c;
        }

        /// <summary>설정 화면에서 고른 값으로 만든 게임 옵션.</summary>
        /// <summary>"처음 하기" 판 (13-9): 기본 설정에 쉬움 AI 1팀, 시작 병력 없음.</summary>
        private static PlaySession.Options FirstGameOptions() => new PlaySession.Options
        {
            Teams = 2, UnitsPerTeam = 0, Difficulties = new[] { AiDifficulty.Easy, AiDifficulty.Easy },
        };

        private PlaySession.Options SetupOptions() => new PlaySession.Options
        {
            Seed = _seed, Teams = _teams, UnitsPerTeam = _practice ? UnitChoices[_unitChoice] : 0,
            MapCells = GameSetup.MapSizes[_mapSize], Terrain = _terrain, Resources = _resources, PointVictory = _pointVictory,
            Difficulties = (AiDifficulty[])_difficulties.Clone(), ColorIndices = (int[])_colors.Clone(),
            SquadPresets = (SquadPreset[])SquadPresetSettings.Player.Clone(),
        };

        /// <summary>"이름 ◀ 값 ▶" 한 줄 (정수).</summary>
        private int Stepper(Rect r, string name, int value, int min, int max, Func<int, string> text)
        {
            GUI.Label(new Rect(r.x, r.y, 220 * S, r.height), name, _label);
            float ax = r.x + 230 * S, aw = 44 * S, vw = r.width - 230 * S - 2 * aw;
            GUI.enabled = value > min;
            if (GUI.Button(new Rect(ax, r.y + 8 * S, aw, r.height - 16 * S), "◀", _arrow)) value--;
            GUI.enabled = true;
            string shown = text(value);
            GUI.Label(new Rect(ax + aw, r.y, vw, r.height), shown, HudArt.Fit(new GUIStyle(_label) { alignment = TextAnchor.MiddleCenter, wordWrap = false }, shown, vw));
            GUI.enabled = value < max;
            if (GUI.Button(new Rect(ax + aw + vw, r.y + 8 * S, aw, r.height - 16 * S), "▶", _arrow)) value++;
            GUI.enabled = true;
            return value;
        }

        /// <summary>"이름 ◀ 값 ▶" 한 줄 (선택지 배열, 끝에서 처음으로 돈다). 선택지가 하나면 고를 수 없음.</summary>
        private T Choice<T>(Rect r, string name, T[] options, T value, Func<T, string> text)
        {
            GUI.Label(new Rect(r.x, r.y, 120 * S, r.height), name, _label);
            float ax = r.x + 120 * S, aw = 44 * S, vw = r.width - 120 * S - 2 * aw;
            int i = Math.Max(0, Array.IndexOf(options, value));
            bool can = options.Length > 1;
            GUI.enabled = can;
            if (GUI.Button(new Rect(ax, r.y + 6 * S, aw, r.height - 12 * S), "◀", _arrow)) { i = (i + options.Length - 1) % options.Length; _dirty = true; }
            GUI.enabled = true;
            var style = new GUIStyle(_label) { alignment = TextAnchor.MiddleCenter };
            if (!can) style.normal.textColor = new Color(0.6f, 0.6f, 0.58f);
            GUI.Label(new Rect(ax + aw, r.y, vw, r.height), $"{text(options[i])}   <size={Mathf.RoundToInt(13 * S)}><color=#9a9a90>{i + 1}/{options.Length}</color></size>", style);
            GUI.enabled = can;
            if (GUI.Button(new Rect(ax + aw + vw, r.y + 6 * S, aw, r.height - 12 * S), "▶", _arrow)) { i = (i + 1) % options.Length; _dirty = true; }
            GUI.enabled = true;
            return options[i];
        }

        private void DrawSkins(float w, float h)
        {
            float m = 40 * S;
            var heading = new GUIStyle(_big) { alignment = TextAnchor.MiddleLeft };
            GUI.Label(new Rect(m, 20 * S, w, 60 * S), Lang.T("병종 스킨"), heading);
            float noteX = m + Mathf.Max(200 * S, heading.CalcSize(new GUIContent(Lang.T("병종 스킨"))).x + 24 * S);   // 제목이 긴 언어에서도 겹치지 않게
            GUI.Label(new Rect(noteX, 28 * S, w - noteX - m, 50 * S), Lang.T("내 팀 병종의 모양을 부위별로 고릅니다. 갑옷은 병종의 갑옷 무게 안에서만 고를 수 있고, 팀 색은 항상 남습니다. 바꾼 모양은 저절로 저장됩니다."), _small);

            // 왼쪽: 병종 목록
            var list = new Rect(m, 90 * S, 300 * S, h - 190 * S);
            Panel(list);
            float y = list.y + 10 * S, rowH = Mathf.Min(40 * S, (list.height - 100 * S) / 14f);
            UnitClass? last = null;
            for (int i = 0; i < UnitCatalog.All.Count; i++)
            {
                if (i == UnitCatalog.Worker.Id) continue;   // 일꾼은 없앴다 (13-18)
                var t = UnitCatalog.All[i];
                UnitClass? cls = t.Stats.Class;
                if (i == 0 || cls != last)
                {
                    string head = cls switch { UnitClass.Infantry => Lang.T("보병"), UnitClass.Archer => Lang.T("궁병", "class"), _ => Lang.T("기병") };
                    GUI.Label(new Rect(list.x + 14 * S, y, list.width, 24 * S), head, _header);
                    y += 24 * S;
                    last = cls;
                }
                if (GUI.Button(new Rect(list.x + 6 * S, y, list.width - 12 * S, rowH - 2 * S), t.Name, i == _type ? _listOn : _listItem)) _type = i;
                y += rowH;
            }

            // 가운데: 3D 미리보기
            var view = new Rect(list.xMax + 20 * S, 90 * S, Mathf.Min(h - 190 * S, w - list.xMax - 600 * S), h - 190 * S);
            Panel(view);
            if (_portrait != null)
            {
                float side = Mathf.Min(view.width, view.height);
                GUI.DrawTexture(new Rect(view.center.x - side * 0.5f, view.center.y - side * 0.5f, side, side), _portrait.Texture, ScaleMode.ScaleToFit, true);
            }
            var type = UnitCatalog.All[_type];
            GUI.Label(new Rect(view.x + 20 * S, view.y + 12 * S, view.width, 44 * S), type.Name, new GUIStyle(_big) { alignment = TextAnchor.MiddleLeft });
            if (!string.IsNullOrEmpty(type.Strength))
                GUI.Label(new Rect(view.x + 20 * S, view.yMax - 70 * S, view.width - 40 * S, 60 * S),
                    Lang.F($"<color=#a6d08a>강점</color> {type.Strength}\n<color=#e09070>약점</color> {type.Weakness}"), _small);
            if (GUI.Button(new Rect(view.xMax - 130 * S, view.y + 16 * S, 110 * S, 38 * S), _walkPreview ? Lang.T("세우기") : Lang.T("걷기"), _arrow)) _walkPreview = !_walkPreview;

            // 오른쪽: 부위 고르기
            var panel = new Rect(view.xMax + 20 * S, 90 * S, w - view.xMax - 20 * S - m, h - 190 * S);
            Panel(panel);
            var o = UnitSkinCatalog.ByType[_type];
            var s = SkinSettings.Player[_type];
            float px = panel.x + 20 * S, pw = panel.width - 40 * S, ry = panel.y + 20 * S, rh = 54 * S;
            s.Head = Choice(new Rect(px, ry, pw, rh), Lang.T("머리"), o.Heads, s.Head, UnitSkinCatalog.Name); ry += rh;
            s.Top = Choice(new Rect(px, ry, pw, rh), Lang.T("상의"), o.Tops, s.Top, UnitSkinCatalog.Name); ry += rh;
            s.Bottom = Choice(new Rect(px, ry, pw, rh), Lang.T("하의"), o.Bottoms, s.Bottom, UnitSkinCatalog.Name); ry += rh;
            s.Weapon = Choice(new Rect(px, ry, pw, rh), Lang.T("무기"), o.Weapons, s.Weapon, UnitSkinCatalog.Name); ry += rh;
            if (type.Stats.HasShield) { s.Shield = Choice(new Rect(px, ry, pw, rh), Lang.T("방패"), o.Shields, s.Shield, UnitSkinCatalog.Name); ry += rh; }
            if (type.Stats.Mounted) { s.Mount = Choice(new Rect(px, ry, pw, rh), Lang.T("말"), o.Mounts, s.Mount, UnitSkinCatalog.Name); ry += rh; }
            ry += 16 * S;
            float bw = (pw - 12 * S) * 0.5f;
            if (GUI.Button(new Rect(px, ry, bw, 48 * S), Lang.T("무작위"), _arrow))
            {
                var rng = new Unity.Mathematics.Random((uint)Environment.TickCount | 1u);
                s = SkinSettings.RandomSkin(o, ref rng);
                _dirty = true;
            }
            if (GUI.Button(new Rect(px + bw + 12 * S, ry, bw, 48 * S), Lang.T("기본값"), _arrow)) { s = o.Default; _dirty = true; }
            SkinSettings.Player[_type] = s;

            // 아래 버튼
            if (GUI.Button(new Rect(m, h - 80 * S, 240 * S, 54 * S), Lang.T("뒤로"), _button)) Back();   // 나갈 때 저장한다 (Go)
            if (GUI.Button(new Rect(w - m - 300 * S, h - 80 * S, 300 * S, 54 * S), Lang.T("모든 병종 기본값"), _button))
            {
                var d = SkinSettings.Defaults();
                for (int i = 0; i < d.Length; i++) SkinSettings.Player[i] = d[i];
                _dirty = true;
            }
        }

        private void DrawLoading(float w, float h)
        {
            Panel(new Rect(w * 0.3f, h * 0.4f - 30 * S, w * 0.4f, h * 0.15f + 82 * S));
            GUI.Label(new Rect(0, h * 0.4f, w, 60 * S), Lang.T("전장 준비 중…"), _big);
            GUI.Label(new Rect(0, h * 0.4f + 60 * S, w, 30 * S), _continuing ? _saveInfo : Lang.F($"{_teams}팀 · {(_practice ? Lang.F($"전투 연습 {UnitChoices[_unitChoice]:N0}기") : Lang.T("본 게임"))} · 지도 {_seed}"), new GUIStyle(_small) { alignment = TextAnchor.MiddleCenter });
            ProgressBar(new Rect(w * 0.35f, h * 0.55f, w * 0.3f, 8 * S), _loadProgress);
            GUI.Label(new Rect(w * 0.35f, h * 0.55f + 11 * S, w * 0.3f, 24 * S), _loadText, new GUIStyle(_small) { alignment = TextAnchor.MiddleCenter });
            GUI.Label(new Rect(w * 0.2f, h * 0.82f, w * 0.6f, 40 * S), Lang.F($"도움말: {Lang.T(_tip)}"), new GUIStyle(_small) { alignment = TextAnchor.MiddleCenter });
        }
    }
}
