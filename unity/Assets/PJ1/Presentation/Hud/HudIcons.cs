using System;
using System.Collections.Generic;
using PJ1.Simulation;
using Unity.Mathematics;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// HUD 아이콘 (스킬 칸·자원). 그림 파일 없이 코드로 그린다: 도형마다 거리 함수(SDF)로 테두리를 부드럽게 칠하고,
    /// 어두운 외곽선 + 위쪽 밝은 면으로 작은 크기에서도 모양이 또렷하게 한다. 처음 요청할 때 한 번 만들어 둔다.
    /// 쓰는 법: GUI.DrawTexture(rect, HudIcons.Food) / HudIcons.Skill(kind) / HudIcons.DrawAutoMark(rect).
    /// </summary>
    public static class HudIcons
    {
        public const int Size = 64;

        private static Texture2D _food, _wood, _stone, _auto, _blank;
        private static readonly Dictionary<SkillKind, Texture2D> _skills = new();

        private static readonly Color Outline = new(0.12f, 0.09f, 0.06f, 1f);

        /// <summary>식량: 밀 이삭 다발.</summary>
        public static Texture2D Food => _food ??= DrawFood();

        /// <summary>나무: 통나무 (나이테가 보이는 단면 + 껍질).</summary>
        public static Texture2D Wood => _wood ??= DrawWood();

        /// <summary>돌: 각진 바위 덩어리.</summary>
        public static Texture2D Stone => _stone ??= DrawStone();

        /// <summary>자동 사용 표시: 초록 둥근 화살표 (칸 오른쪽 위에 작게).</summary>
        public static Texture2D AutoMark => _auto ??= DrawAuto();

        /// <summary>스킬 아이콘. 그림이 없는 스킬은 빈 칸 (투명).</summary>
        public static Texture2D Skill(SkillKind kind)
        {
            if (_skills.TryGetValue(kind, out var tex)) return tex;
            tex = kind switch
            {
                SkillKind.Patrol => DrawPatrol(),
                _ => _blank ??= new Canvas().ToTexture("PJ1 Icon Blank"),
            };
            _skills[kind] = tex;
            return tex;
        }

        // ---------------- 명령·건물 아이콘 (graphics-plan 5단계: 글자 버튼을 아이콘으로) ----------------

        private static readonly Dictionary<string, Texture2D> _commands = new();

        public static Texture2D AttackMove => Command("attack", DrawAttackMove);
        public static Texture2D Stop => Command("stop", DrawStop);
        public static Texture2D Retreat => Command("retreat", DrawRetreat);
        public static Texture2D DirtRoad => Command("dirtroad", () => DrawRoad(false));
        public static Texture2D PavedRoad => Command("pavedroad", () => DrawRoad(true));
        public static Texture2D Upgrade => Command("upgrade", DrawUpgrade);
        public static Texture2D Rally => Command("rally", DrawRally);
        public static Texture2D Ram => Command("ram", DrawRam);
        public static Texture2D Cart => Command("cart", DrawCart);
        public static Texture2D Catapult => Command("catapult", DrawCatapult);
        public static Texture2D Building(BuildingKind kind) => Command("b" + (int)kind, () => DrawBuilding(kind));

        private static Texture2D Command(string key, Func<Texture2D> draw)
        {
            if (_commands.TryGetValue(key, out var t) && t != null) return t;
            return _commands[key] = draw();
        }

        /// <summary>
        /// 명령 패널 버튼 글자로 아이콘을 고른다 (공격 이동·정지·흙길·돌길·증설·편입 부대·건물 이름·병종 이름·공성 병기). 모르는 글자면 null.
        /// 병종은 내 스킨 3D 모델 아이콘(<see cref="UnitIcons"/>)을 쓴다.
        /// </summary>
        public static Texture ForPanelLabel(string label)
        {
            if (string.IsNullOrEmpty(label)) return null;
            string head = label.Split('\n')[0].Trim();
            if (head.StartsWith(Lang.T("공격 이동"))) return AttackMove;
            if (head.StartsWith(Lang.T("정지"))) return Stop;
            if (head.StartsWith(Lang.T("후퇴"))) return Retreat;
            if (head.StartsWith(Lang.T("흙길", "button"))) return DirtRoad;
            if (head.StartsWith(Lang.T("돌길", "button"))) return PavedRoad;
            if (head.StartsWith(Lang.T("증설", "button"))) return Upgrade;
            if (head.StartsWith(Lang.T("편입 부대", "button"))) return Rally;
            if (head == SiegeRules.NameOf(SiegeKind.Ram)) return Ram;
            if (head == SiegeRules.NameOf(SiegeKind.Catapult)) return Catapult;
            foreach (var b in BuildingCatalog.All)
                if (head == b.Name || head == b.ButtonName) return Building(b.Kind);
            foreach (var t in UnitCatalog.All)
                if (head == t.Name || head == t.ButtonName) return UnitIcons.For(t);
            return null;
        }

        /// <summary>공격 이동: 비스듬한 칼 + 앞으로 가는 화살표.</summary>
        private static Texture2D DrawAttackMove()
        {
            var c = new Canvas();
            var blade = new Color(0.85f, 0.87f, 0.9f);
            var hilt = new Color(0.55f, 0.38f, 0.2f);
            var red = new Color(0.9f, 0.3f, 0.25f);
            c.Shape(p => Sdf.Segment(p, new float2(14, 14), new float2(42, 50)) - 3.2f, blade);
            c.Shape(p => Sdf.Segment(p, new float2(10, 24), new float2(24, 10)) - 2.4f, hilt);   // 가로막이
            c.Shape(p => Sdf.Segment(p, new float2(8, 8), new float2(14, 14)) - 2.6f, hilt);
            c.Shape(p => Sdf.Segment(p, new float2(30, 16), new float2(50, 16)) - 2.6f, red);
            float2[] head = { new(58, 16), new(48, 25), new(48, 7) };
            c.Shape(p => Sdf.Polygon(p, head), red);
            return c.ToTexture("PJ1 Icon AttackMove");
        }

        /// <summary>후퇴: 세로 막대(보급원)로 돌아가는 왼쪽 화살표.</summary>
        private static Texture2D DrawRetreat()
        {
            var c = new Canvas();
            var wood = new Color(0.55f, 0.38f, 0.2f);
            var blue = new Color(0.45f, 0.7f, 0.95f);
            c.Shape(p => Sdf.Segment(p, new float2(10, 12), new float2(10, 52)) - 3f, wood);
            c.Shape(p => Sdf.Segment(p, new float2(32, 32), new float2(54, 32)) - 4f, blue);
            float2[] head = { new(18, 32), new(34, 46), new(34, 18) };
            c.Shape(p => Sdf.Polygon(p, head), blue);
            return c.ToTexture("PJ1 Icon Retreat");
        }

        /// <summary>바퀴: 나무 테와 가운데 축.</summary>
        private static void Wheel(Canvas c, float x, float y, float r)
        {
            c.Shape(p => Sdf.Circle(p, new float2(x, y), r), new Color(0.42f, 0.28f, 0.16f));
            c.Shape(p => Sdf.Circle(p, new float2(x, y), r * 0.62f), new Color(0.66f, 0.48f, 0.3f), outline: false);
            c.Shape(p => Sdf.Circle(p, new float2(x, y), r * 0.25f), new Color(0.2f, 0.2f, 0.22f), outline: false);
        }

        /// <summary>충차: 맞배지붕 아래 쇠머리 통나무가 앞(오른쪽)으로 나온 수레.</summary>
        private static Texture2D DrawRam()
        {
            var c = new Canvas();
            var wood = new Color(0.55f, 0.38f, 0.22f);
            var iron = new Color(0.62f, 0.64f, 0.7f);
            foreach (float x in new[] { 12f, 40f }) c.Shape(p => Sdf.Segment(p, new float2(x, 14), new float2(x, 40)) - 2f, wood);   // 기둥
            c.Shape(p => Sdf.Segment(p, new float2(8, 28), new float2(50, 28)) - 4.5f, new Color(0.7f, 0.5f, 0.3f));   // 통나무
            float2[] head = { new(48, 21), new(56, 21), new(62, 28), new(56, 35), new(48, 35) };
            c.Shape(p => Sdf.Polygon(p, head), iron);
            c.Shape(p => Sdf.Box(p, new float2(26, 15), new float2(22, 3)), wood);   // 바닥 틀
            float2[] roof = { new(2, 38), new(50, 38), new(42, 56), new(10, 56) };
            c.Shape(p => Sdf.Polygon(p, roof), new Color(0.25f, 0.42f, 0.88f));
            Wheel(c, 13, 9, 7);
            Wheel(c, 39, 9, 7);
            return c.ToTexture("PJ1 Icon Ram");
        }

        /// <summary>보급 수레: 큰 바퀴 위 나무 짐칸에 곡식 자루, 앞(오른쪽)으로 끌채.</summary>
        private static Texture2D DrawCart()
        {
            var c = new Canvas();
            var wood = new Color(0.55f, 0.38f, 0.22f);
            var sack = new Color(0.86f, 0.74f, 0.5f);
            c.Shape(p => Sdf.Circle(p, new float2(16, 38), 9f), sack);   // 곡식 자루 셋
            c.Shape(p => Sdf.Circle(p, new float2(34, 38), 9f), sack);
            c.Shape(p => Sdf.Circle(p, new float2(25, 47), 9f), sack);
            c.Shape(p => Sdf.Segment(p, new float2(42, 24), new float2(60, 32)) - 2f, wood);   // 끌채
            c.Shape(p => Sdf.Box(p, new float2(25, 28), new float2(21, 7)), new Color(0.7f, 0.5f, 0.3f));   // 짐칸
            Wheel(c, 25, 14, 11);
            return c.ToTexture("PJ1 Icon Cart");
        }

        /// <summary>투석기: 받침틀에 비스듬히 선 던지는 팔, 끝에 돌 바구니.</summary>
        private static Texture2D DrawCatapult()
        {
            var c = new Canvas();
            var wood = new Color(0.55f, 0.38f, 0.22f);
            var arm = new Color(0.72f, 0.53f, 0.32f);
            c.Shape(p => Sdf.Segment(p, new float2(20, 16), new float2(34, 38)) - 2.4f, wood);   // 받침 두 다리
            c.Shape(p => Sdf.Segment(p, new float2(48, 16), new float2(34, 38)) - 2.4f, wood);
            c.Shape(p => Sdf.Segment(p, new float2(50, 22), new float2(16, 50)) - 2.8f, arm);   // 던지는 팔
            c.Shape(p => Sdf.Box(p, new float2(51, 21), new float2(5, 5)), new Color(0.42f, 0.42f, 0.45f));   // 무게추
            c.Shape(p => Sdf.Circle(p, new float2(13, 54), 7.5f), new Color(0.72f, 0.72f, 0.74f));   // 돌
            c.Shape(p => Sdf.Box(p, new float2(32, 15), new float2(26, 3)), wood);
            Wheel(c, 14, 9, 7);
            Wheel(c, 50, 9, 7);
            return c.ToTexture("PJ1 Icon Catapult");
        }

        /// <summary>정지: 빨간 팔각형 안 흰 가로 막대.</summary>
        private static Texture2D DrawStop()
        {
            var c = new Canvas();
            var oct = new float2[8];
            for (int i = 0; i < 8; i++)
            {
                float a = math.PI * 2f * (i + 0.5f) / 8f;
                oct[i] = new float2(32 + math.cos(a) * 26f, 32 + math.sin(a) * 26f);
            }
            c.Shape(p => Sdf.Polygon(p, oct), new Color(0.82f, 0.2f, 0.18f));
            c.Shape(p => Sdf.Box(p, new float2(32, 32), new float2(15, 4.5f)), new Color(0.97f, 0.95f, 0.92f), outline: false);
            return c.ToTexture("PJ1 Icon Stop");
        }

        /// <summary>길: 멀어지며 좁아지는 길 (흙길 = 갈색 바퀴 자국, 돌길 = 회색 포장돌).</summary>
        private static Texture2D DrawRoad(bool paved)
        {
            var c = new Canvas();
            var grass = new Color(0.45f, 0.62f, 0.3f);
            c.Shape(p => Sdf.Box(p, new float2(32, 30), new float2(27, 22)), grass);
            float2[] road = { new(14, 8), new(50, 8), new(38, 52), new(26, 52) };
            c.Shape(p => Sdf.Polygon(p, road), paved ? new Color(0.72f, 0.7f, 0.66f) : new Color(0.7f, 0.55f, 0.35f));
            if (paved)
                for (int row = 0; row < 4; row++)   // 포장돌 줄눈
                {
                    float y = 14 + row * 10, half = 16 - row * 3f;
                    c.Shape(p => Sdf.Segment(p, new float2(32 - half, y), new float2(32 + half, y)) - 0.7f, new Color(0.45f, 0.43f, 0.4f), outline: false);
                }
            else
                foreach (float s in new[] { -1f, 1f })   // 바퀴 자국
                    c.Shape(p => Sdf.Segment(p, new float2(32 + s * 9, 10), new float2(32 + s * 3, 50)) - 1.1f, new Color(0.52f, 0.38f, 0.22f), outline: false);
            return c.ToTexture(paved ? "PJ1 Icon PavedRoad" : "PJ1 Icon DirtRoad");
        }

        /// <summary>증설: 목책 위 초록 위 화살표.</summary>
        private static Texture2D DrawUpgrade()
        {
            var c = new Canvas();
            var wood = new Color(0.6f, 0.43f, 0.26f);
            for (int i = 0; i < 6; i++)
            {
                float x = 9 + i * 9.2f;
                c.Shape(p => Sdf.Segment(p, new float2(x, 6), new float2(x, 26)) - 3.2f, wood);
                float2[] tip = { new(x - 3.6f, 26), new(x + 3.6f, 26), new(x, 32) };
                c.Shape(p => Sdf.Polygon(p, tip), wood);
            }
            var green = new Color(0.35f, 0.85f, 0.35f);
            c.Shape(p => Sdf.Box(p, new float2(32, 40), new float2(5, 9)), green);
            float2[] head = { new(32, 60), new(18, 46), new(46, 46) };
            c.Shape(p => Sdf.Polygon(p, head), green);
            return c.ToTexture("PJ1 Icon Upgrade");
        }

        /// <summary>편입 부대: 깃대와 파란 깃발 + 아래 모이는 점 셋.</summary>
        private static Texture2D DrawRally()
        {
            var c = new Canvas();
            c.Shape(p => Sdf.Segment(p, new float2(22, 14), new float2(22, 58)) - 1.8f, new Color(0.45f, 0.32f, 0.2f));
            float2[] flag = { new(23, 58), new(23, 40), new(50, 49) };
            c.Shape(p => Sdf.Polygon(p, flag), new Color(0.25f, 0.5f, 0.95f));
            foreach (float x in new[] { 14f, 30f, 46f })
                c.Shape(p => Sdf.Circle(p, new float2(x, 9), 5f), new Color(0.92f, 0.9f, 0.85f));
            return c.ToTexture("PJ1 Icon Rally");
        }

        /// <summary>
        /// 동아시아 기와지붕 앞모습: 처마 x0~x1 (높이 y), 양 끝이 들린 휜 처마, 위로 높이 h 의 경사면과 검은 용마루.
        /// </summary>
        private static void TileRoof(Canvas c, float x0, float x1, float y, float h, Color col)
        {
            float w = x1 - x0, inset = w * 0.22f, lift = h * 0.35f, over = w * 0.08f;
            float2[] roof = { new(x0 - over, y + lift), new(x0 + w * 0.12f, y), new(x1 - w * 0.12f, y), new(x1 + over, y + lift), new(x1 - inset, y + h), new(x0 + inset, y + h) };
            c.Shape(p => Sdf.Polygon(p, roof), col);
            c.Shape(p => Sdf.Segment(p, new float2(x0 + inset, y + h), new float2(x1 - inset, y + h)) - 1.4f, new Color(0.22f, 0.22f, 0.25f), outline: false);   // 용마루
        }

        /// <summary>팀 색 깃발: 깃대 x (아래 y0 ~ 위 y1), 오른쪽으로 len 만큼 나부끼는 제비꼬리 천.</summary>
        private static void Flag(Canvas c, float x, float y0, float y1, float len, Color col)
        {
            c.Shape(p => Sdf.Segment(p, new float2(x, y0), new float2(x, y1)) - 1.2f, new Color(0.35f, 0.24f, 0.14f));
            float2[] cloth = { new(x + 1, y1), new(x + len, y1 - 1), new(x + len * 0.75f, y1 - 5.5f), new(x + len, y1 - 10), new(x + 1, y1 - 11) };
            c.Shape(p => Sdf.Polygon(p, cloth), col);
        }

        /// <summary>벽에 드리운 팀 색 천 (윗변 가운데 x, y).</summary>
        private static void Cloth(Canvas c, float x, float y, float w, float h, Color col)
        {
            float2[] cloth = { new(x - w * 0.5f, y), new(x + w * 0.5f, y), new(x + w * 0.5f, y - h * 0.75f), new(x, y - h), new(x - w * 0.5f, y - h * 0.75f) };
            c.Shape(p => Sdf.Polygon(p, cloth), col);
        }

        /// <summary>건물 아이콘 (동아시아 목조·석축 양식, BuildingRenderer 와 같은 인상): 기와는 먹회색, 깃발과 드리운 천이 파란 팀 색.</summary>
        private static Texture2D DrawBuilding(BuildingKind kind)
        {
            var c = new Canvas();
            var granite = new Color(0.74f, 0.72f, 0.67f);
            var plaster = new Color(0.92f, 0.88f, 0.76f);
            var lacquer = new Color(0.68f, 0.24f, 0.18f);
            var wood = new Color(0.55f, 0.38f, 0.22f);
            var roof = new Color(0.45f, 0.47f, 0.52f);
            var thatch = new Color(0.82f, 0.68f, 0.36f);
            var shingle = new Color(0.62f, 0.38f, 0.26f);
            var team = new Color(0.25f, 0.42f, 0.88f);
            var door = new Color(0.35f, 0.24f, 0.14f);
            switch (kind)
            {
                case BuildingKind.CommandCenter:
                    c.Shape(p => Sdf.Box(p, new float2(32, 9), new float2(28, 6)), granite);                       // 석축 기단
                    c.Shape(p => Sdf.Box(p, new float2(32, 22), new float2(17, 8)), plaster);                      // 1층
                    foreach (float x in new[] { 17f, 27f, 37f, 47f }) c.Shape(p => Sdf.Segment(p, new float2(x, 15), new float2(x, 29)) - 1.3f, lacquer, outline: false);
                    TileRoof(c, 9, 55, 30, 8, roof);                                                               // 아래 처마
                    c.Shape(p => Sdf.Box(p, new float2(32, 41), new float2(10, 4)), plaster);                     // 2층
                    TileRoof(c, 15, 49, 44, 9, roof);                                                              // 팔작지붕
                    foreach (float x in new[] { 22f, 42f }) Cloth(c, x, 27, 5, 12, team);
                    Flag(c, 32, 50, 63, 16, team);
                    break;
                case BuildingKind.Barracks:
                    c.Shape(p => Sdf.Box(p, new float2(32, 9), new float2(28, 4)), granite);
                    c.Shape(p => Sdf.Box(p, new float2(32, 21), new float2(24, 9)), plaster);
                    for (int i = 0; i < 6; i++) { float x = 9 + i * 9.2f; c.Shape(p => Sdf.Segment(p, new float2(x, 13), new float2(x, 30)) - 1.3f, lacquer, outline: false); }
                    c.Shape(p => Sdf.Box(p, new float2(32, 19), new float2(4, 6)), door);
                    TileRoof(c, 2, 62, 30, 12, roof);
                    foreach (float s in new[] { -1f, 1f })   // 엇갈린 창 두 자루 + 둥근 방패 (깃발 단 사령부와 다르게, 2026-12-26)
                    {
                        c.Shape(p => Sdf.Segment(p, new float2(32 - 22 * s, 8), new float2(32 + 17 * s, 50)) - 1.7f, wood);
                        float2[] tip = { new(32 + 25 * s, 61), new(32 + 14 * s, 53), new(32 + 20 * s, 47) };
                        c.Shape(p => Sdf.Polygon(p, tip), new Color(0.86f, 0.87f, 0.9f));
                    }
                    c.Shape(p => Sdf.Circle(p, new float2(32, 29), 11f), team);
                    c.Shape(p => Sdf.Circle(p, new float2(32, 29), 3.5f), new Color(0.86f, 0.87f, 0.9f));
                    break;
                case BuildingKind.Stable:   // 앞이 트인 마구간 + 편자
                    c.Shape(p => Sdf.Box(p, new float2(32, 7), new float2(28, 3)), granite);
                    c.Shape(p => Sdf.Box(p, new float2(32, 21), new float2(25, 11)), door);
                    foreach (float x in new[] { 8f, 56f }) c.Shape(p => Sdf.Segment(p, new float2(x, 10), new float2(x, 32)) - 1.8f, wood);
                    c.Shape(p => math.max(math.abs(Sdf.Circle(p, new float2(32, 21), 8f)) - 2.2f, 14.5f - p.y), new Color(0.86f, 0.87f, 0.9f));
                    TileRoof(c, 3, 61, 33, 12, shingle);   // 붉은 갈색 너와지붕 (병영·일꾼 숙소와 다르게)
                    Flag(c, 32, 43, 62, 18, team);
                    break;
                case BuildingKind.Farm:
                    c.Shape(p => Sdf.Box(p, new float2(32, 18), new float2(27, 13)), new Color(0.5f, 0.36f, 0.22f));
                    for (int row = 0; row < 3; row++)   // 이랑마다 곡식 포기
                        for (int i = 0; i < 5; i++)
                        {
                            float x = 11 + i * 10.5f, y = 24 - row * 7.5f;
                            float2[] clump = { new(x - 2f, y - 3f), new(x + 2f, y - 3f), new(x + 3.6f, y + 2f), new(x, y + 6f), new(x - 3.6f, y + 2f) };
                            c.Shape(p => Sdf.Polygon(p, clump), new Color(0.9f, 0.76f, 0.34f));
                        }
                    c.Shape(p => Sdf.Ellipse(p, new float2(47, 40), 0f, 12f, 8f), thatch);   // 초가지붕
                    c.Shape(p => Sdf.Box(p, new float2(47, 32), new float2(7, 4)), wood);
                    Flag(c, 14, 28, 58, 17, team);
                    break;
                case BuildingKind.Storehouse:
                    foreach (float x in new[] { 16f, 32f, 48f }) c.Shape(p => Sdf.Segment(p, new float2(x, 4), new float2(x, 18)) - 1.8f, wood);   // 높은 기둥
                    c.Shape(p => Sdf.Box(p, new float2(32, 27), new float2(20, 9)), wood);
                    for (int i = 0; i < 4; i++) { float x = 18 + i * 9.3f; c.Shape(p => Sdf.Segment(p, new float2(x, 19), new float2(x, 35)) - 0.6f, new Color(0.35f, 0.24f, 0.14f), outline: false); }
                    foreach (float x in new[] { 22f, 42f }) Cloth(c, x, 34, 6, 12, team);
                    TileRoof(c, 6, 58, 36, 17, roof);
                    foreach (float x in new[] { 14f, 34f })   // 앞의 둥근 짚 뒤주 둘
                    {
                        c.Shape(p => Sdf.Box(p, new float2(x, 9), new float2(7, 6)), new Color(0.86f, 0.72f, 0.36f));
                        float2[] cap = { new(x - 10, 15), new(x + 10, 15), new(x, 27) };
                        c.Shape(p => Sdf.Polygon(p, cap), thatch);
                    }
                    break;
                case BuildingKind.Lodge:   // 초가 두 채 + 팀 색 깃발
                    foreach (float x in new[] { 19f, 43f })
                    {
                        c.Shape(p => Sdf.Box(p, new float2(x, 17), new float2(9, 9)), plaster);
                        c.Shape(p => Sdf.Box(p, new float2(x, 14), new float2(3, 6)), door);
                        float2[] straw = { new(x - 14, 25), new(x + 14, 25), new(x + 6, 41), new(x - 6, 41) };
                        c.Shape(p => Sdf.Polygon(p, straw), thatch);
                    }
                    Flag(c, 31, 8, 61, 18, team);
                    break;
                case BuildingKind.LumberCamp:   // 쌓은 통나무 + 도끼
                    foreach (var at in new[] { new float2(14, 14), new float2(32, 14), new float2(50, 14), new float2(23, 29), new float2(41, 29) })
                    {
                        c.Shape(p => Sdf.Ellipse(p, at, 0f, 9f, 9f), wood);
                        c.Shape(p => Sdf.Ellipse(p, at, 0f, 5.5f, 5.5f), new Color(0.86f, 0.7f, 0.46f), outline: false);
                    }
                    c.Shape(p => Sdf.Segment(p, new float2(20, 40), new float2(44, 58)) - 2f, door);
                    float2[] axe = { new(38, 58), new(46, 48), new(56, 56), new(48, 62) };
                    c.Shape(p => Sdf.Polygon(p, axe), new Color(0.82f, 0.84f, 0.88f));
                    break;
                case BuildingKind.Quarry:   // 다듬은 돌 + 곡괭이
                    foreach (var at in new[] { new float2(17, 12), new float2(45, 12), new float2(31, 27) })
                        c.Shape(p => Sdf.Box(p, at, new float2(12, 6)), granite);
                    c.Shape(p => Sdf.Segment(p, new float2(18, 36), new float2(42, 56)) - 2f, wood);
                    float2[] pick = { new(26, 60), new(44, 58), new(54, 40), new(42, 51) };
                    c.Shape(p => Sdf.Polygon(p, pick), new Color(0.72f, 0.75f, 0.8f));
                    break;
                case BuildingKind.Bridge:
                    c.Shape(p => Sdf.Box(p, new float2(32, 9), new float2(30, 5)), new Color(0.32f, 0.55f, 0.75f), outline: false);   // 물
                    foreach (float x in new[] { 14f, 32f, 50f }) c.Shape(p => Sdf.Segment(p, new float2(x, 8), new float2(x, 40)) - 2f, wood);   // 말뚝·난간 기둥
                    c.Shape(p => Sdf.Box(p, new float2(32, 26), new float2(29, 3.5f)), wood);   // 바닥
                    c.Shape(p => Sdf.Segment(p, new float2(4, 40), new float2(60, 40)) - 1.6f, door);   // 손잡이
                    break;
                default:   // 산성 = 여장 올린 석축 성벽, 평야 성채 = 통나무 울타리와 볏단. 둘 다 가운데 문루
                    if (kind == BuildingKind.Fortress)
                    {
                        c.Shape(p => Sdf.Box(p, new float2(32, 15), new float2(30, 12)), granite);
                        foreach (float x in new[] { 6f, 15f, 49f, 58f }) c.Shape(p => Sdf.Box(p, new float2(x, 30), new float2(3.2f, 3.5f)), granite);
                    }
                    else
                    {
                        foreach (float x in new[] { 8f, 56f })
                        {
                            float2[] sheaf = { new(x - 6, 26), new(x + 6, 26), new(x + 2.5f, 42), new(x - 2.5f, 42) };
                            c.Shape(p => Sdf.Polygon(p, sheaf), new Color(0.92f, 0.77f, 0.34f));
                        }
                        foreach (float x in new[] { 5f, 11f, 17f, 47f, 53f, 59f })
                        {
                            float2[] log = { new(x - 3, 3), new(x + 3, 3), new(x + 3, 24), new(x, 30), new(x - 3, 24) };
                            c.Shape(p => Sdf.Polygon(p, log), wood);
                        }
                        foreach (float x in new[] { 22f, 42f }) c.Shape(p => Sdf.Box(p, new float2(x, 15), new float2(3f, 12)), granite);
                    }
                    c.Shape(p => Sdf.Box(p, new float2(32, 13), new float2(7, 11)), door);                       // 성문
                    c.Shape(p => Sdf.Box(p, new float2(32, 32), new float2(13, 5)), plaster);                    // 문루
                    foreach (float x in new[] { 20f, 28f, 36f, 44f }) c.Shape(p => Sdf.Segment(p, new float2(x, 27), new float2(x, 37)) - 1.3f, lacquer, outline: false);
                    TileRoof(c, 14, 50, 37, 11, kind == BuildingKind.Fortress ? roof : shingle);
                    Flag(c, 32, 46, 63, 17, team);
                    break;
            }
            return c.ToTexture("PJ1 Icon Building " + kind);
        }

        /// <summary>칸 오른쪽 위 모서리에 자동 사용 표시를 그린다 (칸 크기의 40%).</summary>
        public static void DrawAutoMark(Rect cell)
        {
            float s = math.min(cell.width, cell.height) * 0.4f;
            GUI.DrawTexture(new Rect(cell.xMax - s - 2f, cell.yMin + 2f, s, s), AutoMark);
        }

        // ---------------- 그림 ----------------

        private static Texture2D DrawFood()
        {
            var c = new Canvas();
            var stalk = new Color(0.72f, 0.58f, 0.25f);
            var grain = new Color(0.93f, 0.76f, 0.32f);
            var tie = new Color(0.55f, 0.3f, 0.18f);
            // 줄기 세 가닥 (아래에서 모여 위로 벌어짐)
            float2 root = new(32, 6);
            float2[] tops = { new(18, 44), new(32, 50), new(46, 44) };
            foreach (var t in tops) c.Shape(p => Sdf.Segment(p, root, t) - 1.6f, stalk);
            // 이삭: 줄기 끝 쪽에 낟알 타원을 양쪽으로
            foreach (var t in tops)
            {
                float2 dir = math.normalize(t - root), side = new(-dir.y, dir.x);
                for (int k = 0; k < 4; k++)
                {
                    float2 at = t - dir * (k * 5.5f);
                    for (int sgn = -1; sgn <= 1; sgn += 2)
                    {
                        float2 center = at + side * (sgn * 3.2f);
                        float ang = math.atan2(dir.y, dir.x) + sgn * 0.5f;
                        c.Shape(p => Sdf.Ellipse(p, center, ang, 3.6f, 2.1f), grain);
                    }
                }
                float2 tip = t + dir * 3f;
                c.Shape(p => Sdf.Ellipse(p, tip, math.atan2(dir.y, dir.x), 3.4f, 2f), grain);
            }
            // 묶은 끈
            c.Shape(p => Sdf.Box(p, new float2(32, 20), new float2(7.5f, 2.4f)), tie);
            return c.ToTexture("PJ1 Icon Food");
        }

        private static Texture2D DrawWood()
        {
            var c = new Canvas();
            var bark = new Color(0.45f, 0.29f, 0.16f);
            var barkDark = new Color(0.33f, 0.2f, 0.11f);
            var cut = new Color(0.86f, 0.68f, 0.42f);
            var ring = new Color(0.66f, 0.47f, 0.26f);
            float ang = 0.35f;
            float2 a = new(14, 22), b = new(46, 40);   // 통나무 축 (왼쪽 아래 → 오른쪽 위)
            c.Shape(p => Sdf.Segment(p, a, b) - 11f, bark);
            // 껍질 결 (축 방향 줄 몇 개)
            float2 dir = math.normalize(b - a), side = new(-dir.y, dir.x);
            for (int k = -1; k <= 1; k++)
            {
                float2 o = side * (k * 5f);
                c.Shape(p => Sdf.Segment(p, a + o + dir * 4f, b + o - dir * 10f) - 0.7f, barkDark, outline: false);
            }
            // 오른쪽 위 단면 (타원) + 나이테
            c.Shape(p => Sdf.Ellipse(p, b, ang + math.PI / 2f, 11f, 8f), cut);
            c.Shape(p => math.abs(Sdf.Ellipse(p, b, ang + math.PI / 2f, 7f, 5f)) - 0.7f, ring, outline: false);
            c.Shape(p => math.abs(Sdf.Ellipse(p, b, ang + math.PI / 2f, 3.5f, 2.5f)) - 0.7f, ring, outline: false);
            return c.ToTexture("PJ1 Icon Wood");
        }

        private static Texture2D DrawStone()
        {
            var c = new Canvas();
            var rock = new Color(0.58f, 0.58f, 0.6f);
            var rockDark = new Color(0.42f, 0.42f, 0.45f);
            var rockLight = new Color(0.74f, 0.74f, 0.76f);
            // 뒤 작은 돌, 앞 큰 돌 (볼록 다각형)
            float2[] back = { new(36, 14), new(56, 16), new(58, 30), new(48, 38), new(38, 32) };
            float2[] front = { new(8, 10), new(40, 8), new(46, 24), new(36, 42), new(18, 44), new(6, 28) };
            c.Shape(p => Sdf.Polygon(p, back), rockDark);
            c.Shape(p => Sdf.Polygon(p, front), rock);
            // 윗면 밝은 면
            float2[] top = { new(18, 44), new(36, 42), new(32, 32), new(16, 34) };
            c.Shape(p => Sdf.Polygon(p, top), rockLight, outline: false);
            return c.ToTexture("PJ1 Icon Stone");
        }

        /// <summary>순찰: 두 깃발 사이를 오가는 화살표 두 개 (위 →, 아래 ←).</summary>
        private static Texture2D DrawPatrol()
        {
            var c = new Canvas();
            var pole = new Color(0.4f, 0.3f, 0.2f);
            var flag = new Color(0.25f, 0.5f, 0.95f);
            var arrow = new Color(0.95f, 0.9f, 0.75f);
            foreach (float x in new[] { 12f, 52f })
            {
                float px = x;
                c.Shape(p => Sdf.Segment(p, new float2(px, 8), new float2(px, 52)) - 1.6f, pole);
                float2[] f = { new(px, 52), new(px, 40), new(px + (px < 32 ? 12 : -12), 46) };
                c.Shape(p => Sdf.Polygon(p, f), flag);
            }
            // 위: 오른쪽으로, 아래: 왼쪽으로 가는 화살표 (오간다)
            c.Shape(p => Sdf.Segment(p, new float2(19, 34), new float2(40, 34)) - 2.2f, arrow);
            c.Shape(p => Sdf.Segment(p, new float2(24, 20), new float2(45, 20)) - 2.2f, arrow);
            float2[] headR = { new(47, 34), new(38, 41), new(38, 27) };
            float2[] headL = { new(17, 20), new(26, 27), new(26, 13) };
            c.Shape(p => Sdf.Polygon(p, headR), arrow);
            c.Shape(p => Sdf.Polygon(p, headL), arrow);
            return c.ToTexture("PJ1 Icon Patrol");
        }

        /// <summary>자동 표시: 초록 원 안의 둥근 화살표.</summary>
        private static Texture2D DrawAuto()
        {
            var c = new Canvas();
            var green = new Color(0.25f, 0.75f, 0.3f);
            var white = new Color(0.95f, 1f, 0.95f);
            c.Shape(p => Sdf.Circle(p, new float2(32, 32), 28f), green);
            c.Shape(p => math.abs(Sdf.Circle(p, new float2(32, 32), 15f)) - 3.5f, white, outline: false,
                    clip: p => !(p.x > 32f && p.y > 32f));   // 오른쪽 위 1/4 비움
            float2[] head = { new(32, 56), new(32, 37), new(44, 47) };
            c.Shape(p => Sdf.Polygon(p, head) - 0.5f, white, outline: false);
            return c.ToTexture("PJ1 Icon Auto");
        }

        // ---------------- 그리기 도구 ----------------

        /// <summary>64×64 RGBA 캔버스 (y 위쪽). 도형을 차례로 덮어 칠한다.</summary>
        private sealed class Canvas
        {
            private readonly Color[] _px = new Color[Size * Size];

            /// <summary>
            /// 거리 함수 sdf(p) &lt; 0 인 곳을 color 로 칠한다 (가장자리 1px 부드럽게).
            /// outline: 바깥 1.6px 어두운 테두리. 위쪽은 조금 밝게, 아래쪽은 조금 어둡게 (빛이 위에서).
            /// clip: false 를 돌려주는 곳은 칠하지 않는다.
            /// </summary>
            public void Shape(Func<float2, float> sdf, Color color, bool outline = true, Func<float2, bool> clip = null)
            {
                const float edge = 1.6f;
                for (int y = 0; y < Size; y++)
                    for (int x = 0; x < Size; x++)
                    {
                        var p = new float2(x + 0.5f, y + 0.5f);
                        if (clip != null && !clip(p)) continue;
                        float d = sdf(p);
                        if (d > edge + 1f) continue;
                        int i = y * Size + x;
                        if (outline)
                        {
                            float oa = math.saturate(edge + 0.5f - d);
                            Blend(i, Outline, oa);
                        }
                        float fa = math.saturate(0.5f - d);
                        if (fa <= 0f) continue;
                        float shade = 0.85f + 0.3f * (y / (float)Size);   // 위가 밝게
                        var c = new Color(color.r * shade, color.g * shade, color.b * shade, color.a);
                        Blend(i, c, fa * color.a);
                    }
            }

            private void Blend(int i, Color c, float a)
            {
                var dst = _px[i];
                float outA = a + dst.a * (1f - a);
                if (outA <= 1e-4f) return;
                _px[i] = new Color(
                    (c.r * a + dst.r * dst.a * (1f - a)) / outA,
                    (c.g * a + dst.g * dst.a * (1f - a)) / outA,
                    (c.b * a + dst.b * dst.a * (1f - a)) / outA,
                    outA);
            }

            public Texture2D ToTexture(string name)
            {
                var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true, false)
                { name = name, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
                tex.SetPixels(_px);
                tex.Apply(true, false);   // 작아서 읽기 가능하게 둔다 (미리보기 PNG 저장용)
                return tex;
            }
        }

        /// <summary>2D 거리 함수 (밖 +, 안 −, 단위 px).</summary>
        private static class Sdf
        {
            public static float Circle(float2 p, float2 c, float r) => math.length(p - c) - r;

            public static float Segment(float2 p, float2 a, float2 b)
            {
                float2 pa = p - a, ba = b - a;
                float h = math.saturate(math.dot(pa, ba) / math.dot(ba, ba));
                return math.length(pa - ba * h);
            }

            public static float Box(float2 p, float2 c, float2 half)
            {
                float2 d = math.abs(p - c) - half;
                return math.length(math.max(d, 0f)) + math.min(math.max(d.x, d.y), 0f);
            }

            /// <summary>회전한 타원 (근사: 축을 늘린 원 거리 × 짧은 반지름).</summary>
            public static float Ellipse(float2 p, float2 c, float angle, float ra, float rb)
            {
                float s = math.sin(angle), co = math.cos(angle);
                float2 q = p - c;
                q = new float2(q.x * co + q.y * s, -q.x * s + q.y * co);
                return (math.length(q / new float2(ra, rb)) - 1f) * math.min(ra, rb);
            }

            /// <summary>단순 다각형 (꼭짓점 순서 무관, 짝홀 규칙).</summary>
            public static float Polygon(float2 p, float2[] v)
            {
                float d = math.dot(p - v[0], p - v[0]);
                float sign = 1f;
                for (int i = 0, j = v.Length - 1; i < v.Length; j = i, i++)
                {
                    float2 e = v[j] - v[i], w = p - v[i];
                    float2 b = w - e * math.saturate(math.dot(w, e) / math.dot(e, e));
                    d = math.min(d, math.dot(b, b));
                    bool c1 = p.y >= v[i].y, c2 = p.y < v[j].y, c3 = e.x * w.y > e.y * w.x;
                    if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) sign = -sign;
                }
                return sign * math.sqrt(d);
            }
        }
    }
}
