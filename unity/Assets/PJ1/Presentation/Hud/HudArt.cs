using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 인터페이스 일러스트 (사용자 요청 2026-12-18 "인터페이스 일러스트 추가"): 그림 파일 없이 코드로 한 번 그려 두는 패널 틀.
    /// 어두운 나무결 바탕 + 청동 테두리 + 모서리 징, 초상 틀(안쪽 그늘). 9조각 늘리기(GUIStyle.border)로 크기와 상관없이 같은 두께.
    /// 특정 게임 그림을 베끼지 않고 장르에서 흔한 "나무 판 + 금속 테두리" 표현만 쓴다 (CLAUDE.md 3번).
    /// </summary>
    public static class HudArt
    {
        const int Size = 64, Border = 14;
        static GUIStyle _panel, _portrait, _top;

        static readonly Color Wood = new(0.115f, 0.098f, 0.08f, 0.93f);
        static readonly Color WoodLight = new(0.155f, 0.13f, 0.1f, 0.93f);
        static readonly Color Bronze = new(0.66f, 0.52f, 0.3f, 1f);
        static readonly Color BronzeDark = new(0.33f, 0.25f, 0.14f, 1f);
        static readonly Color Edge = new(0.03f, 0.025f, 0.02f, 1f);

        /// <summary>패널 틀 (명령 패널·정보·카드 줄·미니맵·진형·스킬).</summary>
        public static void Panel(Rect r, float scale) => Draw(r, _panel ??= Make(PanelTexture(), Border), scale);

        /// <summary>위 줄 (아래 테두리만 굵게).</summary>
        public static void TopBar(Rect r, float scale) => Draw(r, _top ??= Make(TopTexture(), Border), scale);

        /// <summary>초상 틀: 안쪽이 어둡게 패인 청동 틀. 그 안에 그림을 그린다.</summary>
        public static void Portrait(Rect r, Texture picture, float scale, Rect? uv = null)
        {
            Draw(r, _portrait ??= Make(PortraitTexture(), Border), scale);
            if (picture == null) return;
            float pad = 5f * scale;
            var inner = new Rect(r.x + pad, r.y + pad, r.width - 2 * pad, r.height - 2 * pad);
            if (uv is Rect u) GUI.DrawTextureWithTexCoords(inner, picture, u);
            else GUI.DrawTexture(inner, picture, ScaleMode.ScaleToFit);
        }

        /// <summary>땅 위에 바로 뜨는 글자: 글자 크기만 한 반투명 어두운 판을 깔아 밝은 고지대·모래에서도 읽히게 한다 (2026-12-26).</summary>
        public static void FloatingLabel(Rect r, string text, GUIStyle style)
        {
            if (Event.current.type == EventType.Repaint)
            {
                var plate = PlateRect(r, style.CalcSize(new GUIContent(text)), style.alignment);
                var old = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, 0.7f * old.a);
                GUI.DrawTexture(plate, Texture2D.whiteTexture);
                GUI.color = old;
            }
            GUI.Label(r, text, style);
        }

        /// <summary>글자 상자 r 안에서 크기 size 인 글자가 정렬(anchor)대로 놓이는 자리 + 좌우 여백 4px.</summary>
        public static Rect PlateRect(Rect r, Vector2 size, TextAnchor anchor)
        {
            float x = r.x + (r.width - size.x) * ((int)anchor % 3) * 0.5f, y = r.y + (r.height - size.y) * ((int)anchor / 3) * 0.5f;
            return new Rect(x - 4f, y, size.x + 8f, size.y);
        }

        /// <summary>GUI.color 에 쓸 색: 선형 색 공간에서도 의도한 밝기로 보이게 바꾼다.</summary>
        public static Color Gui(Color c)
        {
            if (QualitySettings.activeColorSpace != ColorSpace.Linear) return c;
            var l = c.linear; l.a = c.a;
            return l;
        }

        static Texture2D _btnNormal, _btnHover, _btnActive;

        /// <summary>명령·진형·스킬 버튼: 어두운 나무 + 얇은 청동 테두리 (마우스 올림 = 밝게, 누름 = 금색 테두리·눌린 그늘).</summary>
        public static GUIStyle Button(GUIStyle baseStyle)
        {
            _btnNormal ??= ButtonTexture("PJ1 Hud Button", 0f, false);
            _btnHover ??= ButtonTexture("PJ1 Hud Button Hover", 0.35f, false);
            _btnActive ??= ButtonTexture("PJ1 Hud Button Active", 0.1f, true);
            var s = new GUIStyle(baseStyle) { border = new RectOffset(6, 6, 6, 6) };
            s.normal.background = _btnNormal; s.hover.background = _btnHover; s.active.background = _btnActive;
            s.focused.background = _btnNormal; s.onNormal.background = _btnActive; s.onHover.background = _btnActive; s.onActive.background = _btnActive;
            var text = new Color(0.93f, 0.89f, 0.8f);
            s.normal.textColor = s.hover.textColor = s.active.textColor = s.focused.textColor = text;
            return s;
        }

        static GUIStyle _tab, _tabOn, _section;
        static float _tabScale = -1f;

        /// <summary>
        /// 탭 단추 (옵션창·메뉴 공용, 2026-12-26): 안 고른 탭 = 보통 버튼, 고른 탭 = 눌린 그림(금색 테두리) + 금색 굵은 글자.
        /// 눌렀으면 true. 글자가 넓으면 줄여서 칸에 맞춘다.
        /// </summary>
        public static bool Tab(Rect r, string text, bool on, float scale)
        {
            TabStyles(scale);
            return GUI.Button(r, text, Fit(on ? _tabOn : _tab, text, r.width - 10f * scale));
        }

        /// <summary>패널 안 소제목 줄: 금색 굵은 글자 + 아래 청동 선 (옵션창·메뉴 공용, 2026-12-26).</summary>
        public static void Section(Rect r, string title, float scale)
        {
            TabStyles(scale);
            GUI.Label(r, title, _section);
            if (Event.current.type != EventType.Repaint) return;
            var old = GUI.color;
            GUI.color = Gui(Bronze);
            GUI.DrawTexture(new Rect(r.x, r.yMax - 2f * scale, r.width, Mathf.Max(1f, 1.5f * scale)), Texture2D.whiteTexture);
            GUI.color = Gui(new Color(0f, 0f, 0f, 0.6f));
            GUI.DrawTexture(new Rect(r.x, r.yMax - 0.5f * scale, r.width, Mathf.Max(1f, 1f * scale)), Texture2D.whiteTexture);
            GUI.color = old;
        }

        /// <summary>글자가 width 보다 넓으면 글자 크기를 줄인 사본 (최소 9). 맞으면 그대로.</summary>
        public static GUIStyle Fit(GUIStyle style, string text, float width)
        {
            if (string.IsNullOrEmpty(text) || style.CalcSize(new GUIContent(text)).x <= width) return style;
            var s = new GUIStyle(style);
            while (s.fontSize > 9 && s.CalcSize(new GUIContent(text)).x > width) s.fontSize--;
            return s;
        }

        /// <summary>고른 상태 버튼: 눌린 그림(금색 테두리) + 금색 글자. 켜기/끄기·품질처럼 하나를 고르는 단추에 쓴다.</summary>
        public static GUIStyle Selected(GUIStyle button)
        {
            var s = new GUIStyle(button);
            s.normal.background = s.hover.background = s.focused.background = button.onNormal.background;
            s.normal.textColor = s.hover.textColor = s.focused.textColor = s.active.textColor = new Color(1f, 0.86f, 0.5f);
            return s;
        }

        static void TabStyles(float scale)
        {
            if (_tab != null && Mathf.Approximately(_tabScale, scale)) return;
            _tabScale = scale;
            _tab = Button(new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(17f * scale), alignment = TextAnchor.MiddleCenter });
            _tabOn = Selected(_tab);
            _tabOn.fontStyle = FontStyle.Bold;
            _section = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(17f * scale), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            _section.normal.textColor = new Color(1f, 0.86f, 0.5f);
        }

        static Texture2D ButtonTexture(string name, float lift, bool pressed)
        {
            const int n = 24;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color[n * n];
            var top = Color.Lerp(new Color(0.24f, 0.2f, 0.15f, 0.97f), new Color(0.38f, 0.32f, 0.22f, 0.97f), lift);
            var bottom = Color.Lerp(new Color(0.13f, 0.11f, 0.085f, 0.97f), new Color(0.22f, 0.18f, 0.13f, 0.97f), lift);
            var rim = pressed ? new Color(0.98f, 0.8f, 0.35f) : Color.Lerp(Bronze, new Color(0.9f, 0.75f, 0.45f), lift);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int d = Mathf.Min(Mathf.Min(x, n - 1 - x), Mathf.Min(y, n - 1 - y));
                    float v = (float)y / (n - 1);   // 텍스처 y 큰 쪽이 화면 위
                    if (pressed) v = 1f - v;        // 눌리면 그늘이 위로
                    var c = Color.Lerp(bottom, top, v);
                    if (d == 0) c = Edge;
                    else if (d == 1) c = rim;
                    else if (d == 2) c = Color.Lerp(c, Edge, 0.35f);
                    px[y * n + x] = c;
                }
            Store(t, px);
            t.Apply(false, true);
            return t;
        }

        static void Draw(Rect r, GUIStyle style, float scale)
        {
            if (Event.current.type != EventType.Repaint) return;
            // 테두리 두께는 화면 크기를 따라 (작은 화면에서 틀이 너무 두껍지 않게)
            int b = Mathf.Clamp(Mathf.RoundToInt(Border * 0.75f * scale), 6, Border);
            if (style.border.left != b) style.border = new RectOffset(b, b, b, b);
            style.Draw(r, false, false, false, false);
        }

        static GUIStyle Make(Texture2D tex, int border) => new()
        {
            normal = { background = tex },
            border = new RectOffset(border, border, border, border),
        };

        // ── 텍스처 그리기 ──────────────────────────────────────

        static Texture2D New(string name)
            => new(Size, Size, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };

        /// <summary>나무결: 가로로 길게 늘어진 잡음 + 굵은 결 몇 줄.</summary>
        static Color Grain(int x, int y)
        {
            float n = Mathf.PerlinNoise(x * 0.05f, y * 0.45f) * 0.7f + Mathf.PerlinNoise(x * 0.21f, y * 1.3f) * 0.3f;
            return Color.Lerp(Wood, WoodLight, Mathf.SmoothStep(0.25f, 0.85f, n));
        }

        /// <summary>테두리 (d = 바깥에서 몇 픽셀 안쪽인지): 검은 선 · 청동(위가 밝은 빗면) · 검은 선 · 그늘.</summary>
        static Color Frame(int d, Color inside, float light)
        {
            if (d == 0) return Edge;
            if (d <= 3) return Color.Lerp(BronzeDark, Bronze, light * (d == 2 ? 1f : 0.75f));
            if (d == 4) return Edge;
            if (d <= 7) return Color.Lerp(inside, Edge, 0.5f - (d - 5) * 0.18f);   // 테두리 안쪽 그늘
            return inside;
        }

        /// <summary>모서리 징: 테두리 위 둥근 머리 (위 왼쪽이 밝게).</summary>
        static bool Rivet(int x, int y, out Color c)
        {
            c = default;
            int cx = x < Size / 2 ? 2 : Size - 3, cy = y < Size / 2 ? 2 : Size - 3;
            float dx = x - cx, dy = y - cy, r = Mathf.Sqrt(dx * dx + dy * dy);
            if (r > 2.6f) return false;
            float shade = Mathf.Clamp01(0.75f + (-dx + dy) * 0.12f);
            c = r > 2.1f ? Edge : Color.Lerp(BronzeDark, new Color(0.95f, 0.85f, 0.6f), shade);
            return true;
        }

        /// <summary>
        /// 이 프로젝트는 선형 색 공간이라 IMGUI 가 텍스처 값을 밝게 내보낸다 (0.12 → 약 0.38).
        /// 의도한 색(감마 값)이 그대로 보이게 선형 값으로 바꿔 넣는다.
        /// </summary>
        static void Store(Texture2D t, Color[] px)
        {
            if (QualitySettings.activeColorSpace == ColorSpace.Linear)
                for (int i = 0; i < px.Length; i++) { var c = px[i].linear; c.a = px[i].a; px[i] = c; }
            t.SetPixels(px);
        }

        static Texture2D PanelTexture()
        {
            var t = New("PJ1 Hud Panel");
            var px = new Color[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    int d = Mathf.Min(Mathf.Min(x, Size - 1 - x), Mathf.Min(y, Size - 1 - y));
                    float light = y > x && y > Size - 1 - x ? 1f : y < x && y < Size - 1 - x ? 0.35f : 0.65f;   // 위(텍스처 y 큰 쪽)는 밝게, 아래는 어둡게
                    var c = Frame(d, Grain(x, y), light);
                    if (Rivet(x, y, out var rc)) c = rc;
                    px[y * Size + x] = c;
                }
            Store(t, px);
            t.Apply(false, true);
            return t;
        }

        static Texture2D TopTexture()
        {
            var t = New("PJ1 Hud Top");
            var px = new Color[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    int d = y;   // 아래 테두리만 (텍스처 y=0 이 화면 아래)
                    px[y * Size + x] = Frame(d, Grain(x, y), 0.8f);
                }
            Store(t, px);
            t.Apply(false, true);
            return t;
        }

        static Texture2D PortraitTexture()
        {
            var t = New("PJ1 Hud Portrait");
            var px = new Color[Size * Size];
            var deep = new Color(0.05f, 0.055f, 0.06f, 1f);
            var glow = new Color(0.2f, 0.19f, 0.16f, 1f);
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    int d = Mathf.Min(Mathf.Min(x, Size - 1 - x), Mathf.Min(y, Size - 1 - y));
                    // 안쪽: 위가 조금 밝은 그늘진 바탕 (초상이 떠 보이게)
                    var inside = Color.Lerp(deep, glow, (float)y / Size * 0.8f);
                    float light = y > x && y > Size - 1 - x ? 1f : y < x && y < Size - 1 - x ? 0.35f : 0.65f;
                    var c = d <= 3 ? Frame(d, inside, light) : d <= 6 ? Color.Lerp(Edge, inside, (d - 3) / 4f) : inside;
                    px[y * Size + x] = c;
                }
            Store(t, px);
            t.Apply(false, true);
            return t;
        }
    }
}
