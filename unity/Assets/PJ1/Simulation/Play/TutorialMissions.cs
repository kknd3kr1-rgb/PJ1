using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>연습 미션의 "표시한 곳" 하나 (땅의 고리·미니맵 점). Reached 면 이미 지난 곳이다.</summary>
    public struct MissionMark
    {
        public float2 At;
        public float Radius;
        public bool Reached;

        public MissionMark(float2 at, float radius, bool reached = false) { At = at; Radius = radius; Reached = reached; }
    }

    /// <summary>
    /// 연습 미션 네 개의 정의 (사용자 승인 2026-12-27 "이대로 4개", docs/tutorial-missions.md): 이름·배운 것·단계 글, 그리고 판 차리기.
    /// 자리는 <see cref="TutorialMaps"/> 의 "앞 몇 m, 왼쪽 몇 m". 상대는 AI 없이 정해진 자리에 선다. 진행은 <see cref="MissionRunner"/>.
    /// </summary>
    public static class TutorialMissions
    {
        public const int Count = TutorialMaps.Count;

        /// <summary>미션 1 의 적·자리 (앞 m).</summary>
        public const float M1Enemy = 190f;

        /// <summary>미션 2 의 집결 지점 고리와 적.</summary>
        public static float2 M2Rally => TutorialMaps.At(35f, 25f);
        public const float M2Enemy = 140f;

        /// <summary>미션 3 의 저장소 자리 두 곳, 부대가 갈 곳, 습격대가 나오는 곳.</summary>
        public const float M3Store1 = 60f, M3Store2 = 115f, M3Goal = 125f, M3Raid = 230f;

        /// <summary>
        /// 미션 3 부대 식량 (가득의 비율): 수레는 절반 아래일 때만 내려 준다. 보급 범위 안에서는 바로 가득 차므로
        /// 처음 범위를 벗어난 뒤 M3DrainSeconds 동안 빠르게 줄여 이만큼 남긴다 (<see cref="MissionRunner"/>).
        /// </summary>
        public const float M3SquadFood = 0.4f, M3DrainSeconds = 15f;

        /// <summary>표시한 곳 고리 반지름 (판정 반지름과 같다).</summary>
        public const float RingRadius = 10f;

        /// <summary>미션 이름.</summary>
        public static string Title(int mission) => mission switch
        {
            1 => Lang.T("첫걸음"),
            2 => Lang.T("부대 만들기"),
            3 => Lang.T("보급선"),
            _ => Lang.T("산성 공격"),
        };

        /// <summary>고르는 화면의 설명 한 줄 (배우는 것).</summary>
        public static string Teaches(int mission) => mission switch
        {
            1 => Lang.T("화면 움직이기, 부대 고르기, 이동과 뛰기, 명령 예약, 공격 이동"),
            2 => Lang.T("집결 지점, 편입 부대, 훈련, 진형, 두 부대로 싸우기"),
            3 => Lang.T("보급 범위, 보급 수레, 저장소 잇기와 지키기"),
            _ => Lang.T("투석기 쓰기, 투석기 지키기, 산성 점령"),
        };

        /// <summary>걸리는 시간 어림 (분).</summary>
        public static string Minutes(int mission) => mission switch { 1 => "5", 2 => "6~7", 3 => "7~8", _ => "6~8" };

        /// <summary>이겼을 때 덧붙일 도움말 (없으면 null).</summary>
        public static string Tip(int mission) => mission == 4 ? Lang.T("평지의 성채에는 충차도 좋습니다.") : null;

        /// <summary>단계 수.</summary>
        public static int StepCount(int mission) => mission switch { 1 => 8, 2 => 7, 3 => 5, _ => 5 };

        /// <summary>
        /// 단계 글 (제목, 안내). key 는 기본 키 이름(F1·F2·V·`) → 지금 키 설정의 이름 (없으면 기본값 그대로).
        /// </summary>
        public static (string Title, string How) StepText(int mission, int step, Func<string, string> key = null, int trained = 0)
        {
            string K(string k) => key?.Invoke(k) ?? k;
            switch (mission * 10 + step)
            {
                case 11: return (Lang.T("둘러보기"), Lang.T("방향키를 누르거나 마우스를 화면 끝에 대면 화면이 움직입니다. 휠로 가까이 볼 수 있습니다."));
                case 12: return (Lang.T("화면 돌리기"), Lang.T("오른쪽 버튼을 누른 채 좌우로 끌어 보세요."));
                case 13: return (Lang.T("부대 고르기"), Lang.F($"{K("F1")} 을 누르거나 병사를 왼쪽 클릭하세요. 한 명만 눌러도 부대가 모두 골라집니다."));
                case 14: return (Lang.T("이동"), Lang.T("표시한 곳을 오른쪽 클릭하세요. 줄을 맞춰 걸어갑니다."));
                case 15: return (Lang.T("뛰기"), Lang.T("다음 표시한 곳을 오른쪽 버튼으로 빠르게 두 번 클릭하세요. 뛰어갑니다."));
                case 16: return (Lang.T("명령 예약"), Lang.T("Shift 를 누른 채 표시한 세 곳을 차례로 오른쪽 클릭하세요. 찍은 순서대로 갑니다."));
                case 17: return (Lang.T("공격 이동"), Lang.T("A 를 누르고 적이 있는 곳을 왼쪽 클릭하세요. 가다가 만난 적과 싸웁니다."));
                case 18: return (Lang.T("적 물리치기"), Lang.T("적 8기를 모두 물리치세요."));

                case 21: return (Lang.T("집결 지점"), Lang.T("병영을 클릭하고, 표시한 곳을 오른쪽 클릭하세요. 새 병력이 깃발을 거쳐 갑니다."));
                case 22: return (Lang.T("편입 부대"), Lang.F($"병영을 고른 채 \"편입 부대\" 를 눌러 {K("F2")} 로 바꾸세요. 새 병력이 2번 부대로 들어갑니다."));
                case 23: return (Lang.T("창병 훈련"), Lang.T("병영에서 창병을 두 번 누르세요. 한 번에 4명씩 나옵니다."));
                case 24: return (Lang.T("궁병 훈련"), trained > 0
                    ? Lang.F($"이번에는 궁병을 두 번 누르세요. 궁병은 뒤에서 쏘므로 앞을 막아 줄 병사가 필요합니다. 병력이 나오는 중입니다 ({trained}/{M2Squad2Goal})")
                    : Lang.T("이번에는 궁병을 두 번 누르세요. 궁병은 뒤에서 쏘므로 앞을 막아 줄 병사가 필요합니다."));
                case 25: return (Lang.T("진형"), Lang.F($"{K("F2")} 로 2번 부대를 고르고 \"횡진\" 을 누르세요. 옆으로 넓게 서서 궁병이 함께 쏘기 좋습니다."));
                case 26: return (Lang.T("함께 싸우기"), Lang.F($"{K("F1")} 을 누르고 Shift 를 누른 채 {K("F2")} 를 누르면 두 부대가 함께 골라집니다. A 를 누르고 적을 왼쪽 클릭하세요."));
                case 27: return (Lang.T("적 물리치기"), Lang.T("적 14기를 모두 물리치세요."));

                case 31: return (Lang.T("보급 범위 밖으로"), Lang.T("1번 부대를 표시한 곳으로 보내세요. 사령부 둘레를 벗어나면 부대가 지닌 식량을 먹습니다."));
                case 32: return (Lang.T("보급 수레"), Lang.T("수레가 저절로 식량을 싣고 옵니다. 부대 카드의 식량이 차는지 보세요."));
                case 33: return (Lang.T("첫 저장소"), Lang.F($"건설 판에서 저장소({K("V")})를 고르고 표시한 곳을 클릭하세요. 저장소는 보급 범위를 넓힙니다."));
                case 34: return (Lang.T("앞까지 잇기"), Lang.T("저장소를 하나 더, 앞쪽 표시한 곳에 지으세요. 범위가 서로 닿아야 이어집니다."));
                case 35: return (Lang.T("보급선 지키기"), Lang.T("적이 저장소를 노립니다! 부대를 저장소 앞에 세워 막으세요. 저장소가 부서지면 보급이 끊깁니다."));

                case 41: return (Lang.T("앞줄 세우기"), Lang.F($"{K("F1")} 을 누르고 Shift 를 누른 채 {K("F2")} 를 누르세요. 두 부대를 산성 앞 표시한 곳으로 보내세요."));
                case 42: return (Lang.T("투석기 고르기"), Lang.F($"{K("`")} 를 누르고 1 을 누르면 투석기가 골라집니다. 투석기는 느리고 약하니 병사 뒤에 두세요."));
                case 43: return (Lang.T("산성 쏘기"), Lang.T("투석기를 고른 채 산성을 오른쪽 클릭하세요. 멀리서 멈춰 세우고 돌을 쏩니다. 병사만으로는 목책을 부수기 어렵습니다."));
                case 44: return (Lang.T("투석기 지키기"), Lang.F($"산성의 적이 투석기를 노리고 나옵니다. {K("F1")} 과 {K("F2")} 로 막으세요."));
                case 45: return (Lang.T("산성 차지하기"), Lang.T("산성을 무너뜨리거나, 적이 없을 때 부대를 성 안에 10초 동안 두면 빼앗습니다."));
            }
            return ("", "");
        }

        /// <summary>미션 3 에서 앞 저장소가 부서졌을 때의 안내.</summary>
        public static string RebuildText => Lang.T("저장소를 다시 지으세요");

        /// <summary>이겼을 때 보일 배운 것 세 줄.</summary>
        public static string[] Lessons(int mission) => mission switch
        {
            1 => new[] { Lang.T("부대는 통째로 움직인다"), Lang.T("Shift 로 명령을 예약한다"), Lang.T("싸우러 갈 때는 A") },
            2 => new[] { Lang.T("집결 지점과 편입 부대를 먼저 정한다"), Lang.T("진형마다 쓰임이 다르다"), Lang.T("부대는 함께 보낸다") },
            3 => new[] { Lang.T("저장소를 이어 지으면 앞에서도 굶지 않는다"), Lang.T("수레와 저장소는 적의 표적이다"), Lang.T("O 로 수레가 다닐 길을 고칠 수 있다") },
            _ => new[] { Lang.T("성은 투석기로 깬다"), Lang.T("투석기 앞에는 병사를 둔다"), Lang.T("지키는 적이 없으면 성을 빼앗을 수 있다") },
        };

        /// <summary>건설 판에서 켤 건물 (null = 모두 끔).</summary>
        public static BuildingKind[] Buildable(int mission) => mission == 3 ? new[] { BuildingKind.Storehouse } : null;

        /// <summary>미션 2 의 2번 부대가 채울 인원 (창병 8 + 궁병 8).</summary>
        public const int M2Squad2Goal = 16;

        // ── 판 차리기 ─────────────────────────────────────────

        /// <summary>
        /// 미션의 병력·건물·자원을 놓는다 (<see cref="PlaySession"/> 이 맵·전장을 만든 뒤 부른다). 우리 = 0번 팀, 적 = 1번 팀.
        /// 적은 부대에 넣고 앞을 우리 쪽으로 돌려 28m 안에 오면 싸우러 나온다 (<see cref="SquadRules.NoticeRange"/>).
        /// </summary>
        public static MissionSetup Setup(Battlefield field, int mission)
        {
            var s = new MissionSetup();
            var forward = math.normalize(-TutorialMaps.Start);
            switch (mission)
            {
                case 1:
                    s.Squad1 = Place(field, 0, 0, UnitCatalog.Spearman, 20, TutorialMaps.At(0f), forward);
                    s.Enemies = PlaceEnemies(field, UnitCatalog.Dagger, 8, TutorialMaps.At(M1Enemy), -forward);
                    break;
                case 2:
                {
                    field.StartEconomy(0, 500f, wood: 300f, stone: 150f);
                    foreach (var (kind, at) in TutorialMaps.BuildingsOf(2))
                    {
                        var b = field.SpawnBuilding(kind, 0, at);
                        if (kind == BuildingKind.Barracks) s.Barracks = b;
                    }
                    s.Squad1 = Place(field, 0, 0, UnitCatalog.Swordsman, 12, TutorialMaps.At(25f, -5f), forward);
                    s.Enemies = PlaceEnemies(field, UnitCatalog.Swordsman, 14, TutorialMaps.At(M2Enemy), -forward);
                    break;
                }
                case 3:
                {
                    field.StartEconomy(0, 500f, wood: 300f, stone: 0f);
                    foreach (var (kind, at) in TutorialMaps.BuildingsOf(3))
                        if (kind != BuildingKind.Storehouse) field.SpawnBuilding(kind, 0, at);   // 저장소 두 곳은 플레이어가 짓는다
                    s.Squad1 = Place(field, 0, 0, UnitCatalog.Spearman, 20, TutorialMaps.At(20f), forward);
                    s.Enemies = new List<Entity>();   // 습격대는 5단계에 나온다
                    break;
                }
                default:
                {
                    var fort = TutorialMaps.FindFort(field.Terrain) ?? throw new InvalidOperationException("미션 4 의 산성 자리가 없음");
                    s.Fort = field.SpawnBuilding(BuildingKind.Fortress, 1, fort.Fort);
                    s.FortAt = fort.Fort;
                    s.EscortAt = fort.Escort;
                    var toFort = math.normalizesafe(fort.Fort - TutorialMaps.Start, forward);
                    s.Squad1 = Place(field, 0, 0, UnitCatalog.Swordsman, 40, TutorialMaps.At(0f) + toFort * 6f, toFort);
                    s.Squad2 = Place(field, 0, 1, UnitCatalog.Archer, 20, TutorialMaps.At(0f) - toFort * 6f, toFort);
                    s.Catapults = new List<Entity>();
                    var side = new float2(-toFort.y, toFort.x);
                    for (int i = 0; i < 3; i++)
                        s.Catapults.Add(field.SpawnSiege(SiegeKind.Catapult, 0, TutorialMaps.At(0f) - toFort * 16f + side * ((i - 1) * 4f), toFort));
                    s.Enemies = PlaceEnemies(field, UnitCatalog.Spearman, 6, fort.Fort, -toFort, squadded: false);
                    s.Enemies.AddRange(PlaceEnemies(field, UnitCatalog.Archer, 6, fort.Fort - toFort * 3f, -toFort, squadded: false));
                    foreach (var sq in field.SquadsOf(0).Squads.Take(2)) sq.SetFood(sq.FoodCapacity);
                    break;
                }
            }
            return s;
        }

        /// <summary>count 기를 center 에 네모 대열로 세우고 squad 번 부대에 넣는다.</summary>
        static List<Entity> Place(Battlefield field, byte team, int squad, UnitType type, int count, float2 center, float2 forward)
        {
            var list = new List<Entity>();
            foreach (var offset in Formation.Grid(count, PlaySession.FormationSpacing, forward))
            {
                var u = field.Spawn(type, team, field.Terrain.NearestPassable(center + offset), forward);
                field.SquadsOf(team).EnlistNew(u, x => x.Index == squad, squad);
                list.Add(u);
            }
            field.SetSquadFront(list, forward);
            return list;
        }

        static List<Entity> PlaceEnemies(Battlefield field, UnitType type, int count, float2 center, float2 facing, bool squadded = true)
        {
            if (squadded) return Place(field, 1, 0, type, count, center, facing);
            var list = new List<Entity>();
            foreach (var offset in Formation.Grid(count, PlaySession.FormationSpacing, facing))
                list.Add(field.Spawn(type, 1, field.Terrain.NearestPassable(center + offset), facing));
            return list;
        }
    }

    /// <summary><see cref="TutorialMissions.Setup"/> 이 놓은 것 (진행 판정이 쓴다).</summary>
    public sealed class MissionSetup
    {
        public List<Entity> Squad1, Squad2, Enemies, Catapults;
        public Entity Barracks = Entity.Null, Fort = Entity.Null;
        public float2 FortAt, EscortAt;
    }
}
