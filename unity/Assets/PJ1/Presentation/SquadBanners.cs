using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 전장 부대 깃발 (graphics-plan 7단계 18번, 2026-12-18): 부대마다 무리 중심 위에 팀 색 세로 깃발 + 번호 판.
    /// 우리 부대는 F 번호(1~9), 우리 정찰대는 작은 깃발에 정찰대 번호, 적 부대는 지금 보이는 부대원이 있는 부대만 번호 없이 팀 색으로.
    /// 고른 부대는 금색 테두리, 굶주린 부대는 깃발 아래 점 (1단계 노랑, 2단계 빨강·조금 크게). 깃발을 누르면 그 부대를 고른다 (Shift = 더하기).
    /// 언덕 지킴 보너스 자리의 우리 부대는 깃발 오른쪽에 방패 (싸우는 중 금색, 준비 중 흐림 — 부대 카드와 같은 그림).
    /// 요충지 깃발(땅에 꽂힌 삼각/마름모, StrategicOverlay)과 헷갈리지 않게 세로로 긴 사각 깃발 + 둥근 번호 판.
    /// 고른 부대가 여러 덩어리로 갈라졌으면 빈 땅이 아니라 가장 많이 모인 덩어리 위에 서고, 고른 부대의 깃발을 맨 위에 그린다 (2026-12-29).
    /// 화면 크기는 거의 일정 (줌인하면 조금만 작아짐). 부대 중심·보임은 몇 프레임마다 다시 세고, 그 사이는 부드럽게 따라간다.
    /// </summary>
    public sealed class SquadBanners : MonoBehaviour
    {
        public static SquadBanners Current { get; private set; }

        /// <summary>깃발 하나 (시험·미리보기용으로 공개).</summary>
        public struct Banner
        {
            public byte Team;
            public int Index;          // 부대 번호(0부터) 또는 정찰대 번호
            public bool Scout, Mine, Selected, Starving;
            public byte Starvation;    // 굶주림 단계 0·1·2 (점 색: 1 노랑, 2 빨강)
            public byte HillGuard;     // 언덕 지킴: 0 없음, 1 준비 중, 2 싸우는 중 (우리 부대만)
            public float2 Target;      // 이번에 센 중심
            public Vector3 Shown;      // 부드럽게 따라가는 그릴 자리 (월드)
            public Rect Screen;        // 지난번 그린 깃발 자리 (GUI 좌표, 클릭 판정)
            public bool OnScreen;
        }

        const int RefreshEvery = 4, Samples = 40;
        const float BaseW = 22f, BaseH = 46f, Lift = 2.2f;

        PlayGame _game;
        TerrainRenderer _terrain;
        readonly List<Banner> _banners = new();
        readonly Dictionary<(byte, int, bool), Vector3> _lastShown = new();
        readonly Dictionary<(byte, int, bool), (Rect, bool)> _lastScreen = new();
        readonly HashSet<Entity> _selected = new();
        readonly List<float2> _points = new();                  // 이번에 센 부대원 자리 (표본)
        readonly Dictionary<int, float2> _clumps = new();       // 우리 부대 번호 → 지난번에 고른 덩어리
        int _clumpTurn, _pickedSquads;                          // 이번에 덩어리를 찾을 차례, 지난번에 센 고른 부대 수
        int _selectionVersion = -1, _frame;
        float _layoutHeight;

        public IReadOnlyList<Banner> Banners => _banners;

        public void Init(PlayGame game, TerrainRenderer terrain)
        {
            _game = game;
            _terrain = terrain;
            Current = this;
        }

        void OnDestroy() { if (Current == this) Current = null; }

        Battlefield Field => _game != null ? _game.Battlefield : null;
        float HeightAt(float2 p) => _terrain != null ? _terrain.HeightAt(p) : 0f;
        Camera Cam => _game != null && _game.Selection != null && _game.Selection.Camera != null ? _game.Selection.Camera : Camera.main;

        void LateUpdate()
        {
            if (Field == null) return;
            if (_frame++ % RefreshEvery == 0) Refresh();
            Follow(Time.unscaledDeltaTime);
        }

        /// <summary>부대 중심·보임·고름·굶주림을 다시 센다 (몇 프레임마다).</summary>
        public void Refresh()
        {
            var field = Field;
            if (field == null) return;
            byte me = _game.PlayerTeam;
            var sel = _game.Selection;
            if (sel != null && sel.Version != _selectionVersion)
            {
                _selectionVersion = sel.Version;
                _selected.Clear();
                foreach (var e in sel.Selected) _selected.Add(e);
            }

            // 다시 세도 지난번 그린 자리(클릭 판정)는 다음 그리기까지 그대로 쓴다
            _lastScreen.Clear();
            foreach (var b in _banners) _lastScreen[(b.Team, b.Index, b.Scout)] = (b.Screen, b.OnScreen);
            _banners.Clear();
            // 우리 부대
            var roster = field.SquadsOf(me);
            int turn = _pickedSquads > 0 ? _clumpTurn++ % _pickedSquads : 0, picked = 0;
            for (int i = 0; i < roster.Squads.Count; i++)
            {
                var squad = roster.Squads[i];
                if (!Center(squad.Units, -1, out var c, out bool selected)) { _clumps.Remove(i); continue; }
                if (!selected) _clumps.Remove(i);
                else
                {
                    // 덩어리는 다시 셀 때마다 고른 부대 하나씩 돌아가며 찾는다 (모두 골라도 0.3ms 안). 차례가 아니면 지난번 덩어리를 쓴다
                    if (picked++ == turn)
                    {
                        if (Clump(_points, c, _clumps.TryGetValue(i, out var old) ? old : null) is { } found) _clumps[i] = found;
                        else _clumps.Remove(i);
                    }
                    if (_clumps.TryGetValue(i, out var clump)) c = clump;
                }
                Add(new Banner { Team = me, Index = i, Mine = true, Selected = selected, Starving = squad.Starving, Starvation = squad.StarvationStage, HillGuard = (byte)SquadCardMath.HillGuardState(field.EntityManager, squad.Units), Target = c });
            }
            _pickedSquads = picked;
            // 우리 특수 병종 (정찰대·공성 병기)
            foreach (var team in field.ScoutsOf(me).AllTeams)
                if (Center(team.Units, -1, out var c, out bool selected))
                    Add(new Banner { Team = me, Index = team.Index, Scout = true, Mine = true, Selected = selected, Target = c });
            // 적 부대: 지금 보이는 부대원만으로 중심을 센다 (안 보이는 자리는 알리지 않음)
            var vision = field.VisionOf(me);
            for (int t = 0; t < _game.Session.Teams; t++)
            {
                if (t == me) continue;
                var enemy = field.SquadsOf((byte)t);
                for (int i = 0; i < enemy.Squads.Count; i++)
                    if (Center(enemy.Squads[i].Units, me, out var c, out _, vision))
                        Add(new Banner { Team = (byte)t, Index = i, Target = c });
            }
        }

        void Add(Banner b)
        {
            var key = (b.Team, b.Index, b.Scout);
            var target = new Vector3(b.Target.x, HeightAt(b.Target) + Lift, b.Target.y);
            // 처음 보는 깃발이거나 멀리 떨어졌으면 바로 그 자리로, 아니면 지난 자리에서 따라간다
            if (_lastScreen.TryGetValue(key, out var seen)) (b.Screen, b.OnScreen) = seen;
            b.Shown = _lastShown.TryGetValue(key, out var last) && (last - target).sqrMagnitude < 30f * 30f ? last : target;
            _banners.Add(b);
        }

        /// <summary>적 병사를 깃발 자리에 셀지: 지금 보이는 칸에 있고 숲에 숨지 않았을 때만 (세면 깃발이 숨은 자리를 알려 준다). 병사 그림(<see cref="UnitRenderer"/>)과 같은 판정.</summary>
        public static bool Seen(Battlefield field, Entity unit, byte viewer, VisionMap vision)
            => (vision == null || vision.IsVisible(field.PositionOf(unit))) && !field.IsHiddenFrom(unit, viewer);

        /// <summary>살아 있는 (적이면 보이는) 부대원의 평균 자리. 우리 부대는 전원이 골라졌는지도.</summary>
        bool Center(IReadOnlyList<Entity> units, int viewer, out float2 center, out bool allSelected, VisionMap vision = null)
        {
            var field = Field;
            var sum = float2.zero;
            int n = 0;
            _points.Clear();
            allSelected = true;
            // 큰 부대는 고르게 뽑은 40명 정도로 센다 (부대 9 × 200기 × 팀 4 에서도 다시 세기가 가볍게)
            int stride = math.max(1, units.Count / Samples);
            for (int i = 0; i < units.Count; i += stride)
            {
                var u = units[i];
                if (!field.IsAlive(u)) continue;
                if (viewer >= 0 && !Seen(field, u, (byte)viewer, vision)) continue;
                var p = field.PositionOf(u);
                sum += p;
                n++;
                _points.Add(p);
                if (viewer < 0 && allSelected && !_selected.Contains(u)) allSelected = false;
            }
            center = n > 0 ? sum / n : float2.zero;
            if (n == 0) allSelected = false;
            return n > 0;
        }

        /// <summary>덩어리 하나로 보는 둘레 (m).</summary>
        public const float ClumpRadius = 6f;

        /// <summary>
        /// 부대가 갈라져 평균 자리(mean)가 비었으면 가장 많이 모인 덩어리의 가운데, 아니면 null (평균 자리를 쓴다).
        /// 비슷한 두 덩어리 사이를 왔다 갔다 하지 않게 지난 덩어리(last)를 조금 우대한다. 표본끼리 모두 견준다 (<see cref="Samples"/> 의 두 배를 넘지 않는다).
        /// </summary>
        public static float2? Clump(List<float2> points, float2 mean, float2? last)
        {
            const float R2 = ClumpRadius * ClumpRadius;
            float best = 0f; int at = -1, atMean = 0;
            for (int i = 0; i < points.Count; i++)
            {
                var p = points[i];
                if (math.distancesq(p, mean) < R2) atMean++;
                int near = 0;
                for (int j = 0; j < points.Count; j++) if (math.distancesq(p, points[j]) < R2) near++;
                float score = last is { } l && math.distancesq(p, l) < R2 ? near * 1.3f : near;
                if (score > best) { best = score; at = i; }
            }
            // 평균 자리에도 병사가 넉넉하면 그대로. 갈라진 것으로 보던 부대는 더 확실히 모여야 돌아온다
            if (at < 0 || atMean >= best * (last.HasValue ? 0.7f : 0.5f)) return null;
            var sum = float2.zero; int n = 0;
            foreach (var q in points) if (math.distancesq(points[at], q) < R2) { sum += q; n++; }
            return sum / n;
        }

        /// <summary>그릴 자리를 센 중심 쪽으로 부드럽게 옮긴다.</summary>
        public void Follow(float dt)
        {
            float k = 1f - Mathf.Exp(-dt * 10f);
            for (int i = 0; i < _banners.Count; i++)
            {
                var b = _banners[i];
                var target = new Vector3(b.Target.x, HeightAt(b.Target) + Lift, b.Target.y);
                b.Shown = Vector3.Lerp(b.Shown, target, k);
                _lastShown[(b.Team, b.Index, b.Scout)] = b.Shown;
                _banners[i] = b;
            }
        }

        // ── 그리기 (IMGUI, HUD 아래) ─────────────────────────────

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            GUI.depth = 10;   // HUD(0) 아래
            Draw();
        }

        /// <summary>깃발마다 화면 자리(GUI 좌표)를 센다 (그리기·클릭 판정). GUI 밖에서도 부를 수 있다.</summary>
        public void Layout()
        {
            var cam = Cam;
            if (cam == null) return;
            // 카메라 화면 크기로 뒤집는다 (실제 게임은 화면과 같고, 미리보기·시험은 렌더 텍스처 크기)
            float screenH = _layoutHeight = cam.pixelHeight, screenW = cam.pixelWidth;
            float ui = AccessibilityOptions.HudScale(screenW, screenH);
            // 기본 줌(직교 54~60)에서 1, 줌인(14)에서 0.82 — 화면 크기 거의 일정
            float zoom = cam.orthographic ? Mathf.Lerp(0.82f, 1f, Mathf.InverseLerp(14f, 54f, cam.orthographicSize)) : 1f;
            for (int i = 0; i < _banners.Count; i++)
            {
                var b = _banners[i];
                var sp = cam.WorldToScreenPoint(b.Shown);
                float s = ui * zoom * (b.Scout ? 0.72f : b.Mine ? 1f : 0.85f);
                float w = BaseW * s, h = BaseH * s;
                var rect = new Rect(sp.x - w * 0.12f, screenH - sp.y - h, w, h);   // 깃대 밑이 무리 중심 위
                b.OnScreen = sp.z > 0f && rect.xMax > 0 && rect.x < screenW && rect.yMax > 0 && rect.y < screenH;
                b.Screen = rect;
                _banners[i] = b;
            }
        }

        /// <summary>깃발을 모두 그린다 (Repaint 에서). 미리보기·성능 재기에서도 부른다.</summary>
        public void Draw()
        {
            if (_banners.Count == 0) return;
            Layout();
            var old = GUI.color;
            for (int k = 0; k < _banners.Count * 2; k++)   // 고른 부대의 깃발은 두 번째 바퀴에 (맨 위)
            {
                var b = _banners[k % _banners.Count];
                if (!b.OnScreen || b.Selected != k >= _banners.Count) continue;
                var rect = b.Screen;
                float s = rect.width / BaseW;
                var team = (Color)UnitRenderer.TeamColors[math.min(b.Team, UnitRenderer.TeamColors.Length - 1)];
                if (b.Selected)
                {
                    GUI.color = HudArt.Gui(new Color(1f, 0.82f, 0.3f));
                    GUI.DrawTexture(new Rect(rect.x - 2f * s, rect.y - 2f * s, rect.width + 4f * s, rect.height + 2f * s), BannerArt.Outline);
                }
                GUI.color = HudArt.Gui(b.Mine ? team : Color.Lerp(team, Color.black, 0.15f));
                GUI.DrawTexture(rect, BannerArt.Cloth);
                GUI.color = Color.white;
                if (b.Mine)
                {
                    if (b.Scout) GUI.color = HudArt.Gui(new Color(0.7f, 0.88f, 1f));   // 정찰대 번호 판은 하늘색 (F 번호와 구분)
                    float plate = rect.width * 0.78f;
                    GUI.DrawTexture(new Rect(rect.x + rect.width * 0.2f, rect.y + rect.height * 0.12f, plate, plate * 1.25f), BannerArt.Number(b.Index + 1));
                }
                if (b.HillGuard > 0)
                {
                    float d = 20f * s;
                    SquadCardView.DrawHillGuard(new Rect(rect.xMax + 1f * s, rect.y + 5f * s, d, d), b.HillGuard == 2);
                }
                if (b.Starving)
                {
                    int stage = b.Starvation > 0 ? b.Starvation : 1;
                    GUI.color = HudArt.Gui(SquadCardView.HungerColor(stage));
                    float d = (stage >= 2 ? 8.5f : 7f) * s;   // 심한 굶주림은 조금 크게
                    GUI.DrawTexture(new Rect(rect.x - d * 0.5f + 1f, rect.yMax + 1f, d, d), BannerArt.Dot);
                }
            }
            GUI.color = old;
        }

        // ── 클릭 ─────────────────────────────────────────────

        /// <summary>
        /// 화면 좌표(아래 원점) 클릭이 우리 깃발 위면 그 부대(정찰대)를 고르고 true. 적 깃발·빈 곳은 false (평소 클릭으로).
        /// 위에 그린 깃발(고른 부대, 그다음 목록 뒤쪽)이 먼저.
        /// </summary>
        public static bool TryClick(Vector2 screen, bool additive)
        {
            var me = Current;
            if (me == null || GameHud.Instance == null) return false;
            var g = new Vector2(screen.x, me._layoutHeight - screen.y);
            int count = me._banners.Count;
            for (int k = count * 2 - 1; k >= 0; k--)
            {
                var b = me._banners[k % count];
                if (b.Selected != k >= count || !b.Mine || !b.OnScreen || !b.Screen.Contains(g)) continue;
                if (b.Scout) GameHud.Instance.SelectScoutTeam(b.Index, additive);
                else GameHud.Instance.SelectSquad(b.Index, additive);
                return true;
            }
            return false;
        }
    }

    /// <summary>깃발 그림 (코드로 한 번 그림): 세로로 긴 사각 천 + 깃대·가로대, 번호 판(둥근 양피지 판 + 숫자 획).</summary>
    static class BannerArt
    {
        const int W = 32, H = 64;
        static Texture2D _cloth, _outline, _dot;
        static readonly Texture2D[] _numbers = new Texture2D[10];

        public static Texture2D Cloth => _cloth ??= MakeCloth(false);
        public static Texture2D Outline => _outline ??= MakeCloth(true);
        public static Texture2D Dot => _dot ??= MakeDot();

        public static Texture2D Number(int n)
        {
            n = math.clamp(n, 0, 9);
            return _numbers[n] ??= MakeNumber(n);
        }

        static Texture2D New(int w, int h, string name)
            => new(w, h, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };

        static void Store(Texture2D t, Color[] px)
        {
            t.SetPixels(px);   // 색 그대로 (HudArt.Gui)
            t.Apply(false, true);
        }

        /// <summary>
        /// 깃발 (GUI.color 로 팀 색을 입힘): 왼쪽 깃대(흰색 → 팀 색에 곱해져 어둡게 보이도록 회색), 위 가로대, 천은 아래가 제비 꼬리.
        /// outline = 같은 모양을 조금 두껍게 (고름 테두리).
        /// </summary>
        static Texture2D MakeCloth(bool outline)
        {
            var t = New(W, H, outline ? "PJ1 Banner Outline" : "PJ1 Banner Cloth");
            var px = new Color[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int gy = H - 1 - y;   // 위에서부터
                    var c = new Color(0, 0, 0, 0);
                    bool pole = x >= 2 && x <= 4;
                    bool bar = gy >= 3 && gy <= 5 && x >= 2 && x <= 30;
                    // 천: 가로대 아래 x 6~29, 아래 끝은 가운데가 파인 제비 꼬리
                    int bottom = 50 - (int)(6f * (1f - math.abs((x - 17.5f) / 11.5f)));
                    bool cloth = x >= 6 && x <= 29 && gy >= 6 && gy <= bottom;
                    if (outline)
                    {
                        // 천·깃대 둘레 2픽셀 (안은 비움 → 천 그림이 덮는다)
                        bool near = false;
                        for (int dy = -2; dy <= 2 && !near; dy++)
                            for (int dx = -2; dx <= 2 && !near; dx++)
                            {
                                int xx = x + dx, yy = gy + dy;
                                int bb = 50 - (int)(6f * (1f - math.abs((xx - 17.5f) / 11.5f)));
                                near = (xx >= 6 && xx <= 29 && yy >= 6 && yy <= bb) || (xx >= 2 && xx <= 4 && yy >= 3);
                            }
                        if (near) c = Color.white;
                    }
                    else if (cloth)
                    {
                        // 접힌 주름 그늘 + 가장자리 어둡게 (천 느낌)
                        float fold = 0.88f + 0.12f * math.cos((x - 6) * 0.55f);
                        bool edge = x == 6 || x == 29 || gy == 6 || gy == bottom;
                        float v = edge ? 0.55f : fold * (1f - (gy - 6) * 0.004f);
                        c = new Color(v, v, v, 1f);
                    }
                    else if (bar) c = new Color(0.55f, 0.5f, 0.45f, 1f);
                    else if (pole) c = new Color(0.45f, 0.4f, 0.34f, 1f);
                    if (!outline && pole && gy <= 2) c = new Color(0.85f, 0.75f, 0.45f, 1f);   // 깃대 끝 장식
                    px[y * W + x] = c;
                }
            Store(t, px);
            return t;
        }

        static Texture2D MakeDot()
        {
            const int n = 16;
            var t = New(n, n, "PJ1 Banner Dot");
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = math.length(new float2(x + 0.5f - n / 2f, y + 0.5f - n / 2f));
                    px[y * n + x] = new Color(1, 1, 1, math.saturate(n / 2f - 0.5f - d));
                }
            Store(t, px);
            return t;
        }

        // 숫자 획 (가로 0~10, 세로 0~16, 위가 0)
        static readonly float2[][] Digits =
        {
            new float2[] { new(5, 1), new(8, 3), new(9, 8), new(8, 13), new(5, 15), new(2, 13), new(1, 8), new(2, 3), new(5, 1) },
            new float2[] { new(2, 4), new(5, 1), new(5, 15) },
            new float2[] { new(1, 4), new(3, 1.5f), new(7, 1.5f), new(9, 4), new(9, 6), new(1, 15), new(9.5f, 15) },
            new float2[] { new(1, 1.5f), new(9, 1.5f), new(5, 7), new(8, 8.5f), new(9, 11), new(8, 14), new(5, 15), new(1, 14) },
            new float2[] { new(7, 15), new(7, 1), new(1, 11), new(10, 11) },
            new float2[] { new(9, 1.5f), new(2.5f, 1.5f), new(1.5f, 7), new(6, 6.5f), new(9, 9), new(9, 12), new(6, 15), new(1, 14) },
            new float2[] { new(8, 1.5f), new(4, 2.5f), new(1.5f, 7), new(1.5f, 12), new(4, 15), new(7, 15), new(9, 12.5f), new(9, 10), new(7, 7.5f), new(4, 7.5f), new(1.5f, 10) },
            new float2[] { new(1, 1.5f), new(9.5f, 1.5f), new(4, 15) },
            new float2[] { new(5, 7.5f), new(2.5f, 5.5f), new(2.5f, 3.5f), new(5, 1.5f), new(7.5f, 3.5f), new(7.5f, 5.5f), new(5, 7.5f), new(1.5f, 10.5f), new(1.5f, 13), new(5, 15), new(8.5f, 13), new(8.5f, 10.5f), new(5, 7.5f) },
            new float2[] { new(9, 6), new(6.5f, 8.5f), new(3.5f, 8.5f), new(1.5f, 6), new(1.5f, 3.5f), new(4, 1.5f), new(7, 1.5f), new(9, 4), new(9, 9), new(6.5f, 13.5f), new(2, 15) },
        };

        /// <summary>번호 판: 둥근 양피지 판(어두운 테두리) + 검은 숫자 획. 32×40.</summary>
        static Texture2D MakeNumber(int n)
        {
            const int w = 32, h = 40;
            var t = New(w, h, $"PJ1 Banner Number {n}");
            var px = new Color[w * h];
            var stroke = Digits[n];
            var paper = new Color(0.95f, 0.91f, 0.8f, 1f);
            var rim = new Color(0.2f, 0.16f, 0.1f, 1f);
            var ink = new Color(0.1f, 0.08f, 0.06f, 1f);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var p = new float2(x + 0.5f, h - 1 - y + 0.5f);   // 위가 0
                    // 둥근 모서리 판
                    var q = math.abs(p - new float2(w / 2f, h / 2f)) - new float2(w / 2f - 6f, h / 2f - 6f);
                    float box = math.length(math.max(q, 0f)) + math.min(math.max(q.x, q.y), 0f) - 5f;
                    if (box > 0.5f) { px[y * w + x] = new Color(0, 0, 0, 0); continue; }
                    var c = box > -2f ? rim : paper;
                    // 숫자: 판 가운데 20×28 영역에 획
                    var g = (p - new float2(w / 2f - 9f, h / 2f - 13.5f)) / new float2(1.8f, 1.7f);
                    float d = float.MaxValue;
                    for (int i = 0; i + 1 < stroke.Length; i++) d = math.min(d, Segment(g, stroke[i], stroke[i + 1]));
                    float a = math.saturate(1.45f - d * 1.6f);
                    c = Color.Lerp(c, ink, a);
                    c.a = math.saturate(0.5f - box);
                    px[y * w + x] = c;
                }
            Store(t, px);
            return t;
        }

        static float Segment(float2 p, float2 a, float2 b)
        {
            var pa = p - a; var ba = b - a;
            float k = math.saturate(math.dot(pa, ba) / math.dot(ba, ba));
            return math.length(pa - ba * k);
        }
    }
}
