using System.Collections.Generic;
using System.Linq;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 도움말 화면 (사용자 결정 2026-12-27): 게임 중 ESC 메뉴의 "도움말" 로 연다. 두 쪽이고 위의 단추로 바꾼다.
    /// 둘째 쪽 "지형" (2026-12-29) = 높은 곳·숲·물·돌격·자리 지키기 (<see cref="TerrainNotes"/>).
    /// 첫 쪽 왼쪽 = 기본 조작·보급·요충지, 오른쪽 = 병종 상성(<see cref="UnitCatalog"/> 의 설명 그대로)·단축키(지금 키 설정). 게임은 멈추지 않는다.
    /// 떠 있는 동안 HUD 가 클릭을 가져가고(<see cref="IsOpen"/>), ESC·닫기 단추로 닫으면 메뉴로 돌아간다.
    /// </summary>
    public sealed class HelpOverlay : MonoBehaviour
    {
        public static bool IsOpen => _instance != null && _instance._open;
        private static HelpOverlay _instance;
        private bool _open;
        private int _page;   // 0 = 조작·병종, 1 = 지형
        private GUIStyle _tabOn, _note, _title, _key, _text, _small, _good, _bad, _para, _button;
        private float _styleScale = -1f;

        /// <summary>창 크기 (배율 1 기준).</summary>
        private const float BaseW = 1600f, BaseH = 850f;

        public static void Open()
        {
            if (_instance == null) _instance = new GameObject("PJ1 Help").AddComponent<HelpOverlay>();
            _instance._open = true;
            _instance._page = 0;
        }

        /// <summary>쪽 바꾸기 (0 = 조작·병종, 1 = 지형). 열려 있을 때만.</summary>
        public static void ShowPage(int page) { if (IsOpen) _instance._page = page; }

        /// <summary>닫고 메뉴로 돌아간다.</summary>
        public static void Close()
        {
            if (!IsOpen) return;
            _instance._open = false;
            OptionsMenu.OpenMenu();
        }

        private void Update()
        {
            if (_open && (PlayGame.Current == null || PlayGame.Current.Battlefield == null || PlayGame.Current.Battlefield.GameOver)) _open = false;   // 판이 끝나면 결과 화면이 보이게
        }

        private void OnDestroy() { if (_instance == this) _instance = null; }

        private static float K => Mathf.Min(AccessibilityOptions.HudScale(GameHud.ScreenWidth, GameHud.ScreenHeight),
            Mathf.Min(GameHud.ScreenWidth / (BaseW + 30f), GameHud.ScreenHeight / (BaseH + 20f)));

        // ── 내용 ─────────────────────────────────────────────

        /// <summary>기본 조작: 묶음 이름과 (누르는 것, 하는 일).</summary>
        public static IEnumerable<(string Title, (string Key, string Text)[] Rows)> Controls()
        {
            yield return (Lang.T("고르기"), new[]
            {
                (Lang.T("왼쪽 클릭·끌기"), Lang.T("병력 고르기 (부대원이면 부대째)")),
                (Lang.T("Shift + 고르기"), Lang.T("고른 것에 더하기")),
                (Lang.T("부대 깃발·카드 클릭"), Lang.T("그 부대 고르기")),
            });
            yield return (Lang.T("명령"), new[]
            {
                (Lang.T("오른쪽 클릭"), Lang.T("이동, 적 병사 위에서는 공격")),
                (Lang.T("오른쪽 두 번 클릭"), Lang.T("뛰기 (저마다 가장 빠르게)")),
                (Lang.T("A 다음 왼쪽 클릭"), Lang.T("공격 이동: 만난 적과 적 건물을 치며 감")),
                (Lang.T("Shift + 오른쪽 클릭"), Lang.F($"명령 예약: 차례대로 함 ({Battlefield.MaxQueuedOrders}개까지)")),
                (Lang.T("Shift 없이 명령"), Lang.T("예약을 지우고 바로 함")),
                (Lang.T("병영을 고르고 오른쪽 클릭"), Lang.T("집결 지점: 새 병력이 거쳐 감 (기마병영도)")),
            });
            yield return (Lang.T("카메라"), new[]
            {
                (Lang.T("방향키·화면 가장자리"), Lang.T("화면 이동")),
                (Lang.T("오른쪽 누른 채 좌우로 끌기"), Lang.T("화면 돌리기")),
                (Lang.T("마우스 휠"), Lang.T("가까이·멀리 보기")),
                (Lang.T("미니맵 클릭"), Lang.T("그곳으로 가기")),
            });
        }

        /// <summary>보급·요충지 설명. 수치는 규칙에서 읽는다.</summary>
        public static IEnumerable<(string Title, string[] Lines)> Notes()
        {
            yield return (Lang.T("보급"), new[]
            {
                Lang.T("사령부에서 저장소·성으로 이어진 보급 범위 안에서는 식량 걱정이 없습니다. 저장소를 앞쪽에 지으면 범위가 넓어집니다."),
                Lang.T("범위 밖의 부대는 지닌 식량을 먹습니다. 수레가 저절로 식량을 나르지만, 적이 수레를 노릴 수 있습니다."),
                Lang.F($"식량이 떨어지면 공격이 느려집니다. 보급 범위 안에서 {EconomyRules.RecoveryRestSeconds:0}초 쉬면 식량을 조금 쓰며 다친 병력이 회복합니다."),
            });
            yield return (Lang.T("요충지"), new[]
            {
                Lang.F($"고지와 좁은 길목입니다. 둘레 {StrategicPoints.HoldRadius:0}m 안에 {StrategicPoints.HoldMinUnits}기 이상, 적보다 많이 두면 차지하고, 그 병력은 보급도 받습니다."),
                Lang.F($"고지를 지키면 시야 +{StrategicPoints.HighGroundSightBonus * 100f:0}%, 길목을 지키면 받는 피해 -{StrategicPoints.PassDamageReduction * 100f:0}%."),
            });
        }

        /// <summary>
        /// 지형 쪽의 글 (지형 점검 라-3, 2026-12-29). 수치는 모두 규칙에서 읽는다. 한 줄은 화면에서 두 줄을 넘지 않게 짧게 쓴다.
        /// 앞의 <see cref="TerrainLeft"/> 묶음은 왼쪽 칸, 나머지는 오른쪽 칸이다.
        /// </summary>
        public static IEnumerable<(string Title, string[] Lines)> TerrainNotes(KeyMap map)
        {
            var stream = TerrainTable.WithWater(TerrainTable.Of(TerrainType.Valley), WaterKind.Stream);
            var forest = TerrainTable.Of(TerrainType.Forest);
            yield return (Lang.T("높은 곳"), new[]
            {
                Lang.F($"높은 곳에서 치면 한 단계마다 피해 +{CombatRules.HighGroundBonusPerLevel * 100f:0}%, 낮은 곳에서 치면 -{CombatRules.LowGroundPenaltyPerLevel * 100f:0}%입니다 (최대 {CombatRules.MaxHeightLevels}단계)."),
                Lang.F($"궁병은 한 단계 높을 때마다 {UnitCatalog.Archer.Stats.HighGroundRangeBonus:0}m 더 멀리 쏩니다 (장궁병 {UnitCatalog.Longbowman.Stats.HighGroundRangeBonus:0}m, 최대 {CombatRules.MaxRangeBonusLevels}단계)."),
                Lang.F($"산에서는 단계마다 시야 +{CombatRules.SightBonusPerLevel * 100f:0}%, 대신 이동이 느립니다. 기병은 {TerrainTable.MaxCavalryMountainLevel}단계까지만 오릅니다."),
            });
            yield return (Lang.T("숲"), new[]
            {
                Lang.F($"숲에서는 화살에 받는 피해가 {(1f - forest.RangedDamageTaken) * 100f:0}% 줄어듭니다. 이동은 느려지고 기병이 더 느립니다."),
                Lang.F($"숲에서 {ForestStealth.InfantryConcealDelay:0}초 멈춘 보병은 숨습니다. 적은 {ForestStealth.InfantryRevealRange:0}m, 적 정찰대는 {ForestStealth.InfantryScoutRevealRange:0}m 안에 와야 봅니다."),
                Lang.F($"숨은 보병은 {ForestStealth.AmbushRange:0}m 안에 온 적을 덮칩니다. 싸우면 드러나고, {ForestStealth.InfantryQuietSeconds:0}초 동안 싸우지 않고 멈춰 있어야 다시 숨습니다."),
                Lang.T("기병과 공성 병기는 숨지 못합니다. 정찰대는 기병 정찰대도 숨습니다."),
            });
            yield return (Lang.T("물과 여울"), new[]
            {
                Lang.F($"물줄기에서는 이동이 보병 {stream.InfantrySpeed * 100f:0}%, 기병 {stream.CavalrySpeed * 100f:0}%로 느려지고, 받는 피해가 +{(stream.DamageTaken - 1f) * 100f:0}%입니다."),
                Lang.T("얕은 여울이나 다리로 건너면 거의 느려지지 않습니다. 물을 건너는 적을 노리세요."),
            });
            yield return (Lang.T("기병 돌격"), new[]
            {
                Lang.F($"창기병이 {CombatRules.ChargeDistance:0}m 넘게 달려와 치는 첫 타는 피해가 {UnitCatalog.Lancer.Stats.ChargeMultiplier:0.#}배입니다. 창병에게는 통하지 않습니다."),
                Lang.T("숲·산·협곡·물줄기에서는 돌격할 수 없습니다. 들판과 길에서 싸우세요."),
                Lang.T("숲이나 산에 선 적에게도 통하지 않으니 평지로 꾀어내세요. 물에 든 적에게는 통합니다."),
            });
            yield return (Lang.T("자리 지키기"), new[]
            {
                Lang.F($"{KeyMap.Label(map[GameKey.Hold])} 키를 누르면 고른 병력이 제자리에서 닿는 적만 치고 쫓아가지 않습니다. 다른 명령을 내리면 풀립니다."),
                Lang.T("높은 곳의 궁병이나 좁은 길목의 창병에게 알맞습니다."),
            });
        }

        /// <summary>지형 쪽 왼쪽 칸에 넣는 묶음 수.</summary>
        public const int TerrainLeft = 2;

        /// <summary>단축키 세 줄기: 지금 키 설정(map)의 값. 바꿀 수 없는 키는 정해진 대로.</summary>
        public static IEnumerable<(string Title, (string Key, string Text)[] Rows)> Shortcuts(KeyMap map)
        {
            (string, string) Of(GameKey k) => (KeyMap.Label(map[k]), KeyMap.NameOf(k));
            yield return (Lang.T("부대를 골랐을 때"), new[]
            {
                (KeyMap.Label(map[GameKey.Skill1]), Lang.T("순찰 (정찰대)")), Of(GameKey.Retreat), Of(GameKey.Hold),   // 지금 있는 스킬은 순찰 하나 (UnitSkills)

                ("A", Lang.T("공격 이동")), ("S", Lang.T("정지")), ("O", Lang.T("보급 경로")),
            });
            yield return (Lang.T("고르기·게임"), new[]
            {
                (Row(map, GameKey.Squad1), Lang.T("부대 고르기 (두 번: 그곳으로)")),
                ("` → " + Row(map, GameKey.Scout1), Lang.T("특수 칸")),
                ("Ctrl + 0–9", Lang.T("무리로 지정")), ("0–9", Lang.T("지정한 무리 고르기")), ("Ctrl + A", Lang.T("전군 고르기")),
                ("Space", Lang.T("경고 자리로")), Of(GameKey.IdleProducer), ("P", Lang.T("부대 프리셋")), ("Pause", Lang.T("일시정지")),
                (KeyMap.Label(map[GameKey.Faster]) + "  " + KeyMap.Label(map[GameKey.Slower]), Lang.T("게임 빠르게·느리게")),
                ("ESC", Lang.T("취소·메뉴")),
            });
            yield return (Lang.T("짓기 (아무것도 안 골랐을 때)"), Enumerable.Range((int)GameKey.Farm, KeyMap.Count - (int)GameKey.Farm).Select(i => Of((GameKey)i)).ToArray());
        }

        /// <summary>병종 상성표에 보이는 병종: 없앤 일꾼(13-18)은 뺀다.</summary>
        public static UnitType[] Matchups() => UnitCatalog.All.Where(u => u.Id != UnitCatalog.Worker.Id).ToArray();

        /// <summary>아홉 칸의 키: 기본값 그대로면 "F1–F9", 바꿨으면 모두 늘어놓는다 (비운 칸은 "·").</summary>
        private static string Row(KeyMap map, GameKey first)
        {
            var keys = Enumerable.Range((int)first, 9).Select(i => (GameKey)i).ToArray();
            return keys.All(k => map[k] == KeyMap.DefaultOf(k)) ? KeyMap.Label(map[first]) + "–" + KeyMap.Label(map[keys[8]])
                : string.Join(" ", keys.Select(k => map[k] == "" ? "·" : KeyMap.Label(map[k])));
        }

        // ── 그리기 ────────────────────────────────────────────

        private void OnGUI()
        {
            if (!_open) return;
            Styles();
            GUI.depth = -90;   // 옵션창(-100)보다는 뒤
            GUI.color = new Color(0, 0, 0, 0.45f);
            GUI.DrawTexture(new Rect(0, 0, GameHud.ScreenWidth, GameHud.ScreenHeight), Texture2D.whiteTexture);
            GUI.color = Color.white;
            float k = K, w = BaseW * k, h = BaseH * k;
            var r = new Rect(Mathf.Round((GameHud.ScreenWidth - w) / 2f), Mathf.Round((GameHud.ScreenHeight - h) / 2f), w, h);
            HudArt.Panel(r, k);
            float edge = 5f * k;   // 뒤의 전장이 비쳐 글자를 가리지 않게
            Fill(new Rect(r.x + edge, r.y + edge, r.width - 2f * edge, r.height - 2f * edge), new Color(0.09f, 0.07f, 0.05f, 0.85f));

            float pad = 24f * k, x = r.x + pad, y = r.y + 14f * k, cw = r.width - 2f * pad;
            GUI.Label(new Rect(x, y, cw * 0.4f, 38f * k), Lang.T("도움말"), _title);
            float bw = 130f * k, bh = 34f * k;
            if (GUI.Button(new Rect(r.xMax - pad - bw, y + 2f * k, bw, bh), Lang.T("뒤로"), _button)) Close();
            float tabX = x + 170f * k, tabW = 190f * k;
            if (GUI.Button(new Rect(tabX, y + 2f * k, tabW, bh), Lang.T("조작·병종"), _page == 0 ? _tabOn : _button)) _page = 0;
            if (GUI.Button(new Rect(tabX + tabW + 8f * k, y + 2f * k, tabW, bh), Lang.T("지형"), _page == 1 ? _tabOn : _button)) _page = 1;
            string hint = _page == 1 ? Lang.T("땅에 마우스를 멈추면 그 자리의 효과가 나옵니다") : Lang.T("단축키는 설정의 [단축키] 탭에서 바꿀 수 있습니다");
            float hintW = cw - bw - 170f * k - 2f * tabW - 40f * k;
            GUI.Label(new Rect(r.xMax - pad - bw - 16f * k - hintW, y, hintW, 38f * k), hint, HudArt.Fit(_small, hint, hintW));
            y += 50f * k;

            float gap = 32f * k, leftW = 560f * k;
            if (_page == 1) Terrain(new Rect(x, y, cw, r.yMax - pad - y));
            else
            {
                Left(new Rect(x, y, leftW, r.yMax - pad - y));
                Right(new Rect(x + leftW + gap, y, cw - leftW - gap, r.yMax - pad - y));
            }

            var e = Event.current;   // 창 둘레를 눌러도 뒤의 HUD 단추가 눌리지 않게
            if (e.type == EventType.MouseDown || e.type == EventType.MouseUp) e.Use();
        }

        private void Left(Rect r)
        {
            float k = K, y = r.y;
            foreach (var (title, rows) in Controls()) y = Rows(new Rect(r.x, y, r.width, 0f), title, rows, 210f * k, 25f * k) + 10f * k;
            foreach (var (title, lines) in Notes()) y = Paragraphs(r.x, y, r.width, title, lines, _para, 4f * k) + 8f * k;
        }

        /// <summary>지형 쪽: 두 칸. 첫 쪽보다 글이 적어 글자를 조금 키운다.</summary>
        private void Terrain(Rect r)
        {
            float k = K, gap = 40f * k, w = (r.width - gap) / 2f, left = r.y, right = r.y;
            int i = 0;
            foreach (var (title, lines) in TerrainNotes(KeyBindings.Map))
            {
                if (i++ < TerrainLeft) left = Paragraphs(r.x, left, w, title, lines, _note, 9f * k) + 20f * k;
                else right = Paragraphs(r.x + w + gap, right, w, title, lines, _note, 9f * k) + 20f * k;
            }
        }

        /// <summary>소제목과 줄바꿈하는 글들. 끝난 y 를 돌려준다.</summary>
        private static float Paragraphs(float x, float y, float width, string title, string[] lines, GUIStyle style, float space)
        {
            float k = K;
            HudArt.Section(new Rect(x, y, width, 28f * k), title, k);
            y += 34f * k;
            foreach (string line in lines)
            {
                float h = style.CalcHeight(new GUIContent(line), width);
                GUI.Label(new Rect(x, y, width, h), line, style);
                y += h + space;
            }
            return y;
        }

        private void Right(Rect r)
        {
            float k = K, y = r.y, row = 25f * k, nameW = 150f * k, goodW = (r.width - nameW) * 0.6f, badW = r.width - nameW - goodW;
            HudArt.Section(new Rect(r.x, y, r.width, 28f * k), Lang.T("병종 상성"), k);
            Cell(new Rect(r.x + nameW, y, goodW, 26f * k), Lang.T("강점"), _good);
            Cell(new Rect(r.x + nameW + goodW, y, badW, 26f * k), Lang.T("약점"), _bad);
            y += 33f * k;
            var types = Matchups();
            for (int i = 0; i < types.Length; i++)
            {
                var u = types[i];
                if (i % 2 == 0) Fill(new Rect(r.x, y, r.width, row), new Color(1f, 0.9f, 0.7f, 0.05f));
                Cell(new Rect(r.x + 6f * k, y, nameW - 14f * k, row), u.Name, _key);
                Cell(new Rect(r.x + nameW, y, goodW - 10f * k, row), u.Strength, _text);
                Cell(new Rect(r.x + nameW + goodW, y, badW, row), u.Weakness, _text);
                y += row;
            }
            y += 16f * k;
            float gap = 24f * k, colW = (r.width - 2f * gap) / 3f, x = r.x;
            foreach (var (title, rows) in Shortcuts(KeyBindings.Map))
            {
                Rows(new Rect(x, y, colW, 0f), title, rows, 90f * k, 24f * k);
                x += colW + gap;
            }
        }

        /// <summary>소제목과 (누르는 것 · 하는 일) 줄들. 끝난 y 를 돌려준다.</summary>
        private float Rows(Rect r, string title, (string Key, string Text)[] rows, float keyW, float row)
        {
            float k = K, y = r.y;
            HudArt.Section(new Rect(r.x, y, r.width, 28f * k), title, k);
            y += 33f * k;
            foreach (var (key, text) in rows)
            {
                Cell(new Rect(r.x, y, keyW - 8f * k, row), key, _key);
                Cell(new Rect(r.x + keyW, y, r.width - keyW, row), text, _text);
                y += row;
            }
            return y;
        }

        private static void Cell(Rect r, string text, GUIStyle style) => GUI.Label(r, text, HudArt.Fit(style, text, r.width));

        private static void Fill(Rect r, Color c)
        {
            if (Event.current.type != EventType.Repaint) return;
            var old = GUI.color;
            GUI.color = HudArt.Gui(c);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private void Styles()
        {
            if (_title != null && Mathf.Approximately(_styleScale, K)) return;
            float k = _styleScale = K;
            _title = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(26f * k), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, wordWrap = false };
            _title.normal.textColor = new Color(1f, 0.92f, 0.7f);
            _text = new GUIStyle(GUI.skin.label) { fontSize = Mathf.Max(11, Mathf.RoundToInt(16f * k)), alignment = TextAnchor.MiddleLeft, wordWrap = false, clipping = TextClipping.Overflow, padding = new RectOffset() };
            _text.normal.textColor = new Color(0.94f, 0.93f, 0.88f);
            _key = Tinted(new Color(1f, 0.86f, 0.5f));
            _good = Tinted(new Color(0.61f, 0.88f, 0.54f));
            _bad = Tinted(new Color(1f, 0.62f, 0.5f));
            _small = new GUIStyle(_text) { alignment = TextAnchor.MiddleRight };
            _small.normal.textColor = new Color(0.86f, 0.82f, 0.72f);
            _para = new GUIStyle(_text) { wordWrap = true, alignment = TextAnchor.UpperLeft };
            _note = new GUIStyle(_para) { fontSize = Mathf.Max(12, Mathf.RoundToInt(18f * k)) };
            _button = HudArt.Button(new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(17f * k), alignment = TextAnchor.MiddleCenter, wordWrap = false });
            _tabOn = HudArt.Selected(_button);
        }

        private GUIStyle Tinted(Color c)
        {
            var s = new GUIStyle(_text);
            s.normal.textColor = c;
            return s;
        }
    }
}
