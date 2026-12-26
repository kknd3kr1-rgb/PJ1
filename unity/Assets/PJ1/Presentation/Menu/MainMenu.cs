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
    /// Esc = 뒤로.
    /// </summary>
    public sealed class MainMenu : MonoBehaviour
    {
        /// <summary>게임 이름 (정해지면 바꾼다).</summary>
        public const string GameTitle = "PJ1";
        public const string Subtitle = "대규모 전투 실시간 전략";
        public const string Version = "개발판 0.1";

        private enum Page { Boot, Title, Setup, Skins, Presets, Credits, Loading }

        private Page _page = Page.Boot;
        private Camera _cam;
        private float _bootProgress;
        private string _bootText = "시작하는 중";
        private float _fade;   // 화면이 바뀔 때 검은 막이 걷히는 정도 (1 → 0)

        private Texture2D _backdrop, _white;
        private UnitPortrait _lineup, _portrait;
        private readonly Dictionary<(int, UnitSkin), Mesh> _meshes = new();
        private readonly List<(Mesh, InstanceData[])> _batches = new();

        // 게임 설정
        private static readonly int[] UnitChoices = { 200, 500, 1000, 2000 };   // 전투 연습만 (본 게임은 사령부·일꾼 숙소·정찰대로 시작)
        private static readonly StartResources[] ResourceOrder = { StartResources.Low, StartResources.Normal, StartResources.High };
        private static readonly AiDifficulty[] DifficultyOrder = { AiDifficulty.Easy, AiDifficulty.Normal, AiDifficulty.Hard };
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

        public static MainMenu Show(Camera cam)
        {
            var m = new GameObject("PJ1 Menu").AddComponent<MainMenu>();
            m._cam = cam;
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
            Step(0.1f, "화면 준비");
            yield return null;   // 로딩 화면을 먼저 한 번 그린다
            if (CaptureMode.MenuRequested)
            {
                System.IO.Directory.CreateDirectory(CaptureMode.Folder);
                Step(0.4f, "스킨 불러오기");
                yield return new WaitForSecondsRealtime(0.3f);
                ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(CaptureMode.Folder, "boot.png"));
                yield return null;
            }

            LoadBackdrop();
            Step(0.35f, "스킨 불러오기");
            yield return null;

            var skins = SkinSettings.Player;
            Step(0.55f, "병종 모양 만들기");
            yield return null;
            for (int i = 0; i < UnitCatalog.All.Count; i++) MeshFor(i, skins[i]);

            Step(0.85f, "미리보기 준비");
            yield return null;
            _lineup = new UnitPortrait(1920, 600);
            _portrait = new UnitPortrait(768, 768);

            Step(1f, "완료");
            while (Time.realtimeSinceStartup - t0 < 0.9f) yield return null;   // 로딩 화면이 깜빡이고 사라지지 않게 잠깐 둔다
            Go(Page.Title);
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

        private void Step(float progress, string text) { _bootProgress = progress; _bootText = text; }

        private void Go(Page page)
        {
            if (_page == Page.Skins && page != Page.Skins && _dirty) { SkinSettings.Save(); _dirty = false; }
            _page = page;
            if (page == Page.Title) _saveInfo = SaveFiles.Describe();
            _fade = 1f;
            if (CaptureMode.MenuRequested) Debug.Log($"[메뉴] 화면 {page} ({Time.realtimeSinceStartup:F1}초)");
        }

        private Mesh MeshFor(int type, UnitSkin skin)
        {
            if (!_meshes.TryGetValue((type, skin), out var mesh)) _meshes[(type, skin)] = mesh = UnitMeshes.Build(UnitCatalog.All[type], skin);
            return mesh;
        }

        private void Update()
        {
            _fade = Mathf.Max(0f, _fade - Time.unscaledDeltaTime * 3f);
            if (Keyboard.current != null && !KeyBindings.Capturing && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                if (_page == Page.Title && OptionsMenu.IsOpen) OptionsMenu.Toggle();
                else if (_page is Page.Setup or Page.Skins or Page.Credits) Go(Page.Title);
                else if (_page == Page.Presets) Go(Page.Setup);
            }
            if (_page is Page.Title or Page.Setup) RenderLineup();
            if (_page == Page.Skins) RenderPortrait();
        }

        /// <summary>첫 화면 아래쪽: 내 스킨을 입은 14병종이 오른쪽으로 행군한다 (화면 끝에서 다시 왼쪽으로).</summary>
        private void RenderLineup()
        {
            if (_lineup == null) return;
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

        /// <summary>첫 화면 "이어하기": 가장 나중 저장을 연다. 못 열면 첫 화면으로 돌아와 이유를 보인다.</summary>
        private IEnumerator ContinueRoutine()
        {
            _tip = Tips[UnityEngine.Random.Range(0, Tips.Length)];
            _continuing = true;
            Go(Page.Loading);
            yield return null;
            yield return null;
            var session = SaveFiles.LoadNewest(out _loadError);
            if (session == null)
            {
                _continuing = false;
                Go(Page.Title);
                yield break;
            }
            PresentationBootstrap.StartGame(_cam, null, session);
            Destroy(gameObject);
        }
        private bool _continuing;

        private IEnumerator StartGameRoutine(bool guided = false)
        {
            _tip = Tips[UnityEngine.Random.Range(0, Tips.Length)];
            Go(Page.Loading);
            yield return null;   // 로딩 화면을 그린 뒤
            yield return null;
            if (CaptureMode.MenuRequested) yield return new WaitForSecondsRealtime(0.6f);   // 캡처가 로딩 화면을 찍을 틈
            var options = guided ? FirstGameOptions() : SetupOptions();
            Debug.Log($"[메뉴] 게임 시작: 팀 {options.Teams}, 팀당 {options.UnitsPerTeam}기, 지도 {options.Seed}{(guided ? ", 첫 게임 안내" : "")}");
            var game = PresentationBootstrap.StartGame(_cam, options);
            if (guided) GuideOverlay.Attach(game);
            Destroy(gameObject);
        }

        private bool _ownBackdrop;   // 코드로 만든 그림만 지운다 (읽어 온 그림은 지우면 안 됨)

        /// <summary>배경 그림. 그림 파일이 없으면 코드로 그린다.</summary>
        private void LoadBackdrop()
        {
            _backdrop = Resources.Load<Texture2D>("PJ1/menu_backdrop");
            _ownBackdrop = _backdrop == null;
            if (_ownBackdrop) _backdrop = MenuBackdrop.Make(960, 540, 20241217);
        }

        private void OnDestroy()
        {
            if (_dirty) SkinSettings.Save();
            _lineup?.Dispose();
            _portrait?.Dispose();
            foreach (var m in _meshes.Values) Destroy(m);
            if (_ownBackdrop) Destroy(_backdrop);
        }

        // ── 그리기 ───────────────────────────────────────────

        private float S => Mathf.Clamp(GameHud.ScreenHeight / 1080f, 0.75f, 2f);
        private GUIStyle _toggle, _title, _sub, _label, _small, _button, _big, _arrow, _listItem, _listOn, _header;
        private float _styleScale;
        private readonly Dictionary<Color, Texture2D> _solid = new();

        private Texture2D Solid(Color c)
        {
            if (!_solid.TryGetValue(c, out var t))
            {
                t = new Texture2D(1, 1) { hideFlags = HideFlags.DontSave };
                t.SetPixel(0, 0, c);
                t.Apply();
                _solid[c] = t;
            }
            return t;
        }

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
            _toggle = new GUIStyle(GUI.skin.toggle) { fontSize = F(18) };
            _toggle.normal.textColor = _toggle.onNormal.textColor = _toggle.hover.textColor = _toggle.onHover.textColor = new Color(0.93f, 0.92f, 0.88f);
            _big = new GUIStyle(_label) { fontSize = F(34), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };

            _button = new GUIStyle(GUI.skin.button) { fontSize = F(24), alignment = TextAnchor.MiddleCenter, border = new RectOffset(0, 0, 0, 0) };
            _button.normal.background = Solid(new Color(0.1f, 0.1f, 0.09f, 0.78f));
            _button.hover.background = Solid(new Color(0.55f, 0.42f, 0.2f, 0.92f));
            _button.active.background = Solid(new Color(0.7f, 0.55f, 0.25f, 1f));
            _button.normal.textColor = new Color(0.95f, 0.92f, 0.85f);
            _button.hover.textColor = Color.white;
            _button.active.textColor = Color.white;
            _arrow = new GUIStyle(_button) { fontSize = F(20) };
            _listItem = new GUIStyle(_button) { fontSize = F(19), alignment = TextAnchor.MiddleLeft, padding = new RectOffset(F(14), 4, 0, 0) };
            _listItem.normal.background = Solid(new Color(0, 0, 0, 0));
            _listOn = new GUIStyle(_listItem);
            _listOn.normal.background = Solid(new Color(0.55f, 0.42f, 0.2f, 0.85f));
            _listOn.normal.textColor = Color.white;
        }

        private void OnGUI()
        {
            Styles();
            float w = GameHud.ScreenWidth, h = GameHud.ScreenHeight;   // 미리보기 도구가 크기를 바꿀 수 있게 HUD 와 같은 값
            DrawBackdrop(w, h, _page == Page.Title || _page == Page.Setup ? 0f : 0.45f);
            switch (_page)
            {
                case Page.Boot: DrawBoot(w, h); break;
                case Page.Title:
                    GUI.enabled = !OptionsMenu.IsOpen;   // 옵션창 뒤의 단추가 눌리지 않게
                    DrawTitle(w, h, true);
                    GUI.enabled = true;
                    break;
                case Page.Setup: DrawTitle(w, h, false); DrawSetup(w, h); break;
                case Page.Skins: DrawSkins(w, h); break;
                case Page.Presets: DrawPresets(w, h); break;
                case Page.Credits: DrawCredits(w, h); break;
                case Page.Loading: DrawLoading(w, h); break;
            }
            if (_fade > 0f) Fill(new Rect(0, 0, w, h), new Color(0, 0, 0, _fade));
        }

        private void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, _white);
            GUI.color = old;
        }

        private void DrawBackdrop(float w, float h, float dim)
        {
            Fill(new Rect(0, 0, w, h), Color.black);
            if (_backdrop != null) GUI.DrawTexture(new Rect(0, 0, w, h), _backdrop, ScaleMode.ScaleAndCrop);
            if (dim > 0f) Fill(new Rect(0, 0, w, h), new Color(0, 0, 0, dim));
        }

        private void DrawBoot(float w, float h)
        {
            Fill(new Rect(0, 0, w, h), new Color(0, 0, 0, 0.55f));
            GUI.Label(new Rect(0, h * 0.36f, w, 140 * S), GameTitle, new GUIStyle(_title) { alignment = TextAnchor.UpperCenter });
            ProgressBar(new Rect(w * 0.3f, h * 0.62f, w * 0.4f, 10 * S), _bootProgress);
            GUI.Label(new Rect(w * 0.3f, h * 0.62f + 16 * S, w * 0.4f, 30 * S), $"불러오는 중… {_bootText}", new GUIStyle(_small) { alignment = TextAnchor.MiddleCenter });
        }

        private void ProgressBar(Rect r, float v)
        {
            Fill(r, new Color(0, 0, 0, 0.6f));
            Fill(new Rect(r.x, r.y, r.width * Mathf.Clamp01(v), r.height), new Color(0.85f, 0.66f, 0.3f));
        }

        private void DrawTitle(float w, float h, bool menu)
        {
            // 아래쪽 행군 행렬 (투명 바탕 렌더 텍스처를 겹친다)
            if (_lineup != null)
            {
                float lh = w * _lineup.Texture.height / _lineup.Texture.width;
                GUI.DrawTexture(new Rect(0, h - lh * 0.98f, w, lh), _lineup.Texture, ScaleMode.StretchToFill, true);
            }
            float x = 90 * S, y = 90 * S;
            Shadowed(new Rect(x, y, w, 140 * S), GameTitle, _title);
            Shadowed(new Rect(x + 6 * S, y + 128 * S, w, 40 * S), Subtitle, _sub);
            GUI.Label(new Rect(w - 260 * S, h - 40 * S, 240 * S, 30 * S), Version, new GUIStyle(_small) { alignment = TextAnchor.MiddleRight });
            if (!menu) return;

            float bw = 330 * S, bh = 58 * S, by = y + 230 * S, gap = 14 * S;
            if (_saveInfo != null)   // 저장한 판이 있을 때만 맨 위에
            {
                if (GUI.Button(new Rect(x, by, bw, bh), "이어하기", _button)) StartCoroutine(ContinueRoutine());
                GUI.Label(new Rect(x + bw + 16 * S, by, 700 * S, bh), _loadError ?? _saveInfo, _small);
                by += bh + gap;
            }
            if (GUI.Button(new Rect(x, by, bw, bh), "처음 하기", _button)) StartCoroutine(StartGameRoutine(guided: true));   // 쉬움 AI 1팀 + 할 일 안내 (13-9)
            by += bh + gap;
            if (GUI.Button(new Rect(x, by, bw, bh), "게임 시작", _button)) Go(Page.Setup);
            if (GUI.Button(new Rect(x, by + (bh + gap), bw, bh), "병종 스킨", _button)) Go(Page.Skins);
            float half = (bw - gap) / 2f;
            if (GUI.Button(new Rect(x, by + 2 * (bh + gap), half, bh), "옵션", _button)) OptionsMenu.Toggle();
            if (GUI.Button(new Rect(x + half + gap, by + 2 * (bh + gap), half, bh), "만든 이", _button)) Go(Page.Credits);
            if (GUI.Button(new Rect(x, by + 3 * (bh + gap), bw, bh), "종료", _button)) Quit();
        }


        /// <summary>만든 이·라이선스 (<see cref="Credits"/>): 휠로 넘겨 읽는다.</summary>
        private void DrawCredits(float w, float h)
        {
            var r = new Rect(90 * S, 60 * S, Mathf.Min(1500 * S, w - 180 * S), h - 120 * S);
            Panel(r);
            float x = r.x + 30 * S;
            GUI.Label(new Rect(x, r.y + 16 * S, r.width, 44 * S), "만든 이·라이선스", new GUIStyle(_big) { alignment = TextAnchor.MiddleLeft });
            var head = new GUIStyle(_label) { fontStyle = FontStyle.Bold, wordWrap = true };
            head.normal.textColor = new Color(1f, 0.85f, 0.5f);
            var text = new GUIStyle(_small) { wordWrap = true, alignment = TextAnchor.UpperLeft };
            // 스크롤 없이 두 단: 왼쪽 = 그림 자료, 오른쪽 = 꼭 보여야 하는 출처·MIT 문구
            float gap = 40 * S, cw = (r.width - 60 * S - gap) * 0.5f, top = r.y + 84 * S, y = top;
            for (int i = 0; i < Credits.Sections.Length; i++)
            {
                var (title, words) = Credits.Sections[i];
                if (i == Credits.RightColumn) { x += cw + gap; y = top; }
                float hh = head.CalcHeight(new GUIContent(title), cw), th = text.CalcHeight(new GUIContent(words), cw);
                GUI.Label(new Rect(x, y, cw, hh), title, head);
                GUI.Label(new Rect(x, y + hh + 4 * S, cw, th), words, text);
                y += hh + th + 28 * S;
            }
            x = r.x + 30 * S;
            if (GUI.Button(new Rect(x, r.yMax - 78 * S, 240 * S, 58 * S), "뒤로", _button)) Go(Page.Title);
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

        private void Panel(Rect r) => Fill(r, new Color(0.06f, 0.06f, 0.05f, 0.86f));

        private void DrawSetup(float w, float h)
        {
            var r = new Rect(90 * S, 270 * S, 1080 * S, 560 * S);
            Panel(r);
            float x = r.x + 30 * S, top = r.y + 20 * S, rowH = 50 * S, col = 500 * S;
            GUI.Label(new Rect(x, top, r.width, 44 * S), "게임 설정", new GUIStyle(_big) { alignment = TextAnchor.MiddleLeft });
            float y = top + 56 * S;
            Rect Row()
            {
                var row = new Rect(x, y, col, rowH);
                y += rowH;
                return row;
            }
            _practice = Stepper(Row(), "게임 종류", _practice ? 1 : 0, 0, 1, v => v == 0 ? "본 게임" : "전투 연습") == 1;
            if (_practice) _unitChoice = Stepper(Row(), "팀당 연습 병력", _unitChoice, 0, UnitChoices.Length - 1, v => $"{UnitChoices[v]:N0}기");
            _teams = Stepper(Row(), "팀 수", _teams, 2, 4, v => $"{v}팀 (나 + AI {v - 1})");
            _mapSize = Stepper(Row(), "맵 크기", _mapSize, 0, GameSetup.MapSizes.Length - 1, v => $"{(v == 0 ? "작게" : "보통")} ({GameSetup.MapSizes[v]}칸)");
            _terrain = (TerrainStyle)Stepper(Row(), "지형", (int)_terrain, 0, 2, v => (TerrainStyle)v switch { TerrainStyle.Mountains => "산악", TerrainStyle.Plains => "평야", _ => "균형" });
            _resources = ResourceOrder[Stepper(Row(), "시작 자원", Array.IndexOf(ResourceOrder, _resources), 0, 2, v => new[] { "적음", "보통", "많음" }[v])];
            _pointVictory = Stepper(Row(), "요충지 점령 승리", _pointVictory ? 1 : 0, 0, 1, v => v == 0 ? "끔" : "켬 (절반 넘게 5분)") == 1;
            var seedRow = Row();
            GUI.Label(new Rect(x, seedRow.y, 200 * S, rowH), "지도 번호", _label);
            GUI.Label(new Rect(x + 230 * S, seedRow.y, 120 * S, rowH), _seed.ToString(), new GUIStyle(_label) { alignment = TextAnchor.MiddleCenter });
            if (GUI.Button(new Rect(x + 370 * S, seedRow.y + 6 * S, 130 * S, rowH - 12 * S), "무작위", _arrow)) _seed = UnityEngine.Random.Range(1, 99999);

            DrawTeamRows(x + col + 40 * S, top + 56 * S, rowH);

            float by = r.yMax - 78 * S;
            if (GUI.Button(new Rect(x, by, 240 * S, 58 * S), "시작", _button)) StartCoroutine(StartGameRoutine());
            if (GUI.Button(new Rect(x + 260 * S, by, 240 * S, 58 * S), "뒤로", _button)) Go(Page.Title);
            GUI.enabled = !_practice;   // 전투 연습은 시작 군대 구성을 그대로 쓴다
            if (GUI.Button(new Rect(x + 540 * S, by, 240 * S, 58 * S), "부대 프리셋", _button)) Go(Page.Presets);
            GUI.enabled = true;
        }

        private readonly SquadPresetPanel _presetPanel = new();

        /// <summary>게임 시작 전 부대 프리셋 지정 (사용자 요청 2026-12-14). 바꿀 때마다 저장한다.</summary>
        private void DrawPresets(float w, float h)
        {
            var r = new Rect(90 * S, 60 * S, Mathf.Min(1200 * S, w - 180 * S), h - 120 * S);
            Panel(r);
            float x = r.x + 30 * S;
            GUI.Label(new Rect(x, r.y + 16 * S, r.width, 44 * S), "부대 프리셋", new GUIStyle(_big) { alignment = TextAnchor.MiddleLeft });
            GUI.Label(new Rect(x, r.y + 60 * S, r.width - 60 * S, 30 * S), "새로 훈련한 병력이 앞 부대부터 여기 정한 병종과 수만큼 들어갑니다. 정하지 않은 부대는 아무 병종이나 받습니다.", _small);
            var body = new Rect(x, r.y + 104 * S, r.width - 60 * S, r.height - 200 * S);
            if (_presetPanel.Draw(body, SquadPresetSettings.Player, S) >= 0) SquadPresetSettings.Save();
            if (GUI.Button(new Rect(x, r.yMax - 78 * S, 240 * S, 58 * S), "뒤로", _button)) Go(Page.Setup);
        }

        /// <summary>팀마다 한 줄: 색 네모(누르면 다른 팀이 쓰지 않는 다음 색), 이름, AI 난이도.</summary>
        private void DrawTeamRows(float x, float y, float rowH)
        {
            GUI.Label(new Rect(x, y, 400 * S, rowH), "팀 색 (누르면 바뀜) · AI 난이도", _header);
            for (int t = 0; t < _teams; t++)
            {
                y += rowH;
                var swatch = new Rect(x, y + 9 * S, 44 * S, rowH - 18 * S);
                Fill(swatch, UnitRenderer.Palette[_colors[t]].Color);
                if (GUI.Button(swatch, GUIContent.none, GUIStyle.none)) NextColor(t);
                string name = t == 0 ? "나" : $"AI {t}";
                GUI.Label(new Rect(x + 56 * S, y, 130 * S, rowH), $"{name} · {UnitRenderer.Palette[_colors[t]].Name}", _label);
                if (t == 0) continue;
                int at = Array.IndexOf(DifficultyOrder, _difficulties[t]);
                float ax = x + 190 * S, aw = 44 * S, vw = 150 * S;
                GUI.enabled = at > 0;
                if (GUI.Button(new Rect(ax, y + 6 * S, aw, rowH - 12 * S), "◀", _arrow)) at--;
                GUI.enabled = true;
                GUI.Label(new Rect(ax + aw, y, vw, rowH), new[] { "쉬움", "보통", "어려움" }[at], new GUIStyle(_label) { alignment = TextAnchor.MiddleCenter });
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
            GUI.Label(new Rect(ax + aw, r.y, vw, r.height), text(value), new GUIStyle(_label) { alignment = TextAnchor.MiddleCenter });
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
            GUI.Label(new Rect(m, 20 * S, w, 60 * S), "병종 스킨", new GUIStyle(_big) { alignment = TextAnchor.MiddleLeft });
            GUI.Label(new Rect(m + 200 * S, 28 * S, w, 50 * S), "내 팀 병종의 모양을 부위별로 고릅니다. 갑옷은 병종의 갑옷 무게 안에서만 고를 수 있고, 팀 색은 항상 남습니다.", _small);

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
                    string head = cls switch { UnitClass.Infantry => "보병", UnitClass.Archer => "궁병", _ => "기병" };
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
                    $"<color=#a6d08a>강점</color> {type.Strength}\n<color=#e09070>약점</color> {type.Weakness}", _small);
            _walkPreview = GUI.Toggle(new Rect(view.xMax - 130 * S, view.y + 20 * S, 120 * S, 30 * S), _walkPreview, " 걷기", _toggle);

            // 오른쪽: 부위 고르기
            var panel = new Rect(view.xMax + 20 * S, 90 * S, w - view.xMax - 20 * S - m, h - 190 * S);
            Panel(panel);
            var o = UnitSkinCatalog.ByType[_type];
            var s = SkinSettings.Player[_type];
            float px = panel.x + 20 * S, pw = panel.width - 40 * S, ry = panel.y + 20 * S, rh = 54 * S;
            s.Head = Choice(new Rect(px, ry, pw, rh), "머리", o.Heads, s.Head, UnitSkinCatalog.Name); ry += rh;
            s.Top = Choice(new Rect(px, ry, pw, rh), "상의", o.Tops, s.Top, UnitSkinCatalog.Name); ry += rh;
            s.Bottom = Choice(new Rect(px, ry, pw, rh), "하의", o.Bottoms, s.Bottom, UnitSkinCatalog.Name); ry += rh;
            s.Weapon = Choice(new Rect(px, ry, pw, rh), "무기", o.Weapons, s.Weapon, UnitSkinCatalog.Name); ry += rh;
            if (type.Stats.HasShield) { s.Shield = Choice(new Rect(px, ry, pw, rh), "방패", o.Shields, s.Shield, UnitSkinCatalog.Name); ry += rh; }
            if (type.Stats.Mounted) { s.Mount = Choice(new Rect(px, ry, pw, rh), "말", o.Mounts, s.Mount, UnitSkinCatalog.Name); ry += rh; }
            ry += 16 * S;
            float bw = (pw - 12 * S) * 0.5f;
            if (GUI.Button(new Rect(px, ry, bw, 48 * S), "무작위", _arrow))
            {
                var rng = new Unity.Mathematics.Random((uint)Environment.TickCount | 1u);
                s = SkinSettings.RandomSkin(o, ref rng);
                _dirty = true;
            }
            if (GUI.Button(new Rect(px + bw + 12 * S, ry, bw, 48 * S), "기본값", _arrow)) { s = o.Default; _dirty = true; }
            SkinSettings.Player[_type] = s;

            // 아래 버튼
            if (GUI.Button(new Rect(m, h - 80 * S, 300 * S, 56 * S), "저장하고 뒤로", _button)) Go(Page.Title);
            if (GUI.Button(new Rect(m + 320 * S, h - 80 * S, 300 * S, 56 * S), "모든 병종 기본값", _button))
            {
                var d = SkinSettings.Defaults();
                for (int i = 0; i < d.Length; i++) SkinSettings.Player[i] = d[i];
                _dirty = true;
            }
        }

        private void DrawLoading(float w, float h)
        {
            GUI.Label(new Rect(0, h * 0.4f, w, 60 * S), "전장 준비 중…", _big);
            GUI.Label(new Rect(0, h * 0.4f + 60 * S, w, 30 * S), _continuing ? _saveInfo : $"{_teams}팀 · {(_practice ? $"전투 연습 {UnitChoices[_unitChoice]:N0}기" : "본 게임")} · 지도 {_seed}", new GUIStyle(_small) { alignment = TextAnchor.MiddleCenter });
            float t = Time.unscaledTime;
            var bar = new Rect(w * 0.35f, h * 0.55f, w * 0.3f, 8 * S);
            Fill(bar, new Color(0, 0, 0, 0.6f));
            float p = Mathf.Repeat(t * 0.8f, 1.3f) - 0.3f;
            Fill(new Rect(bar.x + bar.width * Mathf.Max(0, p), bar.y, bar.width * 0.3f * Mathf.Clamp01(1.3f - p), bar.height), new Color(0.85f, 0.66f, 0.3f));
            GUI.Label(new Rect(w * 0.2f, h * 0.82f, w * 0.6f, 40 * S), $"도움말: {_tip}", new GUIStyle(_small) { alignment = TextAnchor.MiddleCenter });
        }
    }
}
