using System;
using System.Collections.Generic;

namespace PJ1.Simulation
{
    /// <summary>도전과제 하나 (사용자 결정 2026-12-26, docs/achievements-plan.md). 이름·조건·판정을 <see cref="Achievements.All"/> 한 곳에 적는다.</summary>
    public sealed class Achievement
    {
        /// <summary>바꾸지 않는 이름: 기록 파일의 열쇠이자 스팀 API 이름 (스팀에 등록한 뒤에는 바꾸지 못한다).</summary>
        public string Key { get; }
        public string Name { get; }
        /// <summary>조건 한 줄.</summary>
        public string Text { get; }
        public string NameEn { get; }
        public string TextEn { get; }

        /// <summary>따기 전에는 이름과 조건을 가린다.</summary>
        public bool Hidden { get; }

        /// <summary>판을 넘어 쌓는 목표 (진행 막대). 0 이면 쌓지 않고 <see cref="Met"/> 로 판정한다.</summary>
        public int Goal { get; }

        readonly Func<AchievementFacts, bool> _met;

        internal Achievement(string key, string name, string text, string nameEn, string textEn, Func<AchievementFacts, bool> met, int goal = 0, bool hidden = false)
        {
            Key = key;
            Name = name;
            Text = text;
            NameEn = nameEn;
            TextEn = textEn;
            Goal = goal;
            Hidden = hidden;
            _met = met;
        }

        /// <summary>이 판의 값으로 조건을 채웠는지. 쌓는 도전과제(<see cref="Goal"/>)는 늘 false (<see cref="AchievementRecord.AddProgress"/> 가 준다).</summary>
        public bool Met(in AchievementFacts facts) => _met != null && _met(facts);
    }

    /// <summary>한 판에서 도전과제 판정에 쓰는 값 (플레이어 팀 기준). <see cref="AchievementWatcher"/> 가 채운다.</summary>
    public struct AchievementFacts
    {
        /// <summary>시작 병력: 0 이면 본 게임, 0 보다 크면 전투 연습.</summary>
        public int UnitsPerTeam;
        public int Teams;
        public int EasyAis, NormalAis, HardAis;

        public bool Won, WonByPoints;

        /// <summary>사령부를 모두 잃은 적이 있음.</summary>
        public bool LostCommand;

        /// <summary>판을 보기 시작한 뒤 부대나 전군 진형을 바꿨음.</summary>
        public bool FormationChanged;

        /// <summary>성채 하나의 목책 안에 있는 완성된 밭 수 (가장 많은 성채).</summary>
        public int FarmsInOneFort;

        /// <summary>보병·기병·궁병 연구 단계 가운데 가장 낮은 것.</summary>
        public int LowestResearch;

        /// <summary><see cref="AchievementRules.VeteranSquadSize"/> 기 이상인 부대의 가장 높은 숙련 단계.</summary>
        public int BestVeterancy;

        /// <summary>사령부까지 이어진 보급 거점 수.</summary>
        public int SupplyPoints;

        /// <summary>완성된 산성의 가장 높은 단계 (없으면 0).</summary>
        public int FortressLevel;

        public int PeakArmy, Kills, ScoutKills, CartKills, HillKills;

        public bool MainGame => UnitsPerTeam == 0;
        public int Ais => EasyAis + NormalAis + HardAis;
        public bool WonMain => MainGame && Won;
    }

    /// <summary>도전과제 수치 (모두 임시값).</summary>
    public static class AchievementRules
    {
        public const int FarmsInFort = 3;
        public const int Research = 2;
        public const int VeteranLevel = 3, VeteranSquadSize = 20;
        public const int TotalKills = 5000;
        public const int ScoutKills = 10, CartKills = 5, HillKills = 50;
        public const int SupplyPoints = 7;
        public const int FortressLevel = 3;
        public const int PeakArmy = 500;
        public const int BigBattleTeams = 4, BigBattleUnits = 2000, BigBattleKills = 1000;

        /// <summary>사면초가: 어려움 AI 수.</summary>
        public const int HardAis = 3;
    }

    /// <summary>
    /// 도전과제 목록 (화면에 보이는 순서). 전투 연습에서는 "팔천의 전장"만 준다.
    /// 출시한 뒤에는 Key 를 바꾸거나 지우지 않는다 (딴 기록을 잃는다).
    /// </summary>
    public static class Achievements
    {
        /// <summary>모든 판을 더해 쌓는 도전과제의 열쇠.</summary>
        public const string FieldMaster = "MASTER_OF_THE_FIELD";

        public static readonly IReadOnlyList<Achievement> All = new[]
        {
            // 처음 하기
            new Achievement("FORM_UP", "대열을 갖춰라", "부대의 진형을 바꾼다.",
                "Form Up", "Change a squad's formation.",
                f => f.MainGame && f.FormationChanged),
            new Achievement("FIRST_VICTORY", "첫 승리", "본 게임에서 이긴다.",
                "First Victory", "Win a main game.",
                f => f.WonMain),

            // 경제
            new Achievement("BREADBASKET", "들판의 곡창", $"성채 하나의 목책 안에 밭 {AchievementRules.FarmsInFort}개를 둔다.",
                "Breadbasket", $"Have {AchievementRules.FarmsInFort} farms inside the palisade of one citadel.",
                f => f.MainGame && f.FarmsInOneFort >= AchievementRules.FarmsInFort),
            new Achievement("HONED_TO_PERFECTION", "갈고닦은 군대", "한 판에서 보병·기병·궁병 연구를 모두 마친다.",
                "Honed to Perfection", "Complete all infantry, cavalry and archer research in one game.",
                f => f.MainGame && f.LowestResearch >= AchievementRules.Research),

            // 전투
            new Achievement("BATTLE_HARDENED", "역전의 부대", $"{AchievementRules.VeteranSquadSize}명 이상인 부대를 숙련 {AchievementRules.VeteranLevel}단계로 키운다.",
                "Battle-Hardened", $"Raise a squad of {AchievementRules.VeteranSquadSize} or more soldiers to veteran level {AchievementRules.VeteranLevel}.",
                f => f.MainGame && f.BestVeterancy >= AchievementRules.VeteranLevel),
            new Achievement(FieldMaster, "전장의 지배자", $"끝까지 마친 본 게임을 모두 더해 적 {N(AchievementRules.TotalKills)}명을 쓰러뜨린다.",
                "Master of the Field", $"Defeat {N(AchievementRules.TotalKills)} enemies in total across completed main games.",
                null, goal: AchievementRules.TotalKills),

            // 정찰·보급
            new Achievement("BLIND_THE_ENEMY", "눈을 가리다", $"한 판에서 적 정찰병 {AchievementRules.ScoutKills}명을 잡는다.",
                "Blind the Enemy", $"Defeat {AchievementRules.ScoutKills} enemy scouts in one game.",
                f => f.MainGame && f.ScoutKills >= AchievementRules.ScoutKills),
            new Achievement("SEVERED_SUPPLY", "끊어진 보급로", $"한 판에서 식량을 실은 적 수레 {AchievementRules.CartKills}대를 부순다.",
                "Severed Supply", $"Destroy {AchievementRules.CartKills} enemy carts carrying food in one game.",
                f => f.MainGame && f.CartKills >= AchievementRules.CartKills),
            new Achievement("LIFELINE", "이어진 보급망", $"사령부와 이어진 보급 거점을 한꺼번에 {AchievementRules.SupplyPoints}곳 갖는다.",
                "Lifeline", $"Hold {AchievementRules.SupplyPoints} supply points linked to your headquarters at once.",
                f => f.MainGame && f.SupplyPoints >= AchievementRules.SupplyPoints),

            // 요충지·언덕·산성
            new Achievement("HOLDING_THE_KEYS", "길목의 주인", "요충지를 점령해 이긴다.",
                "Holding the Keys", "Win by holding key points.",
                f => f.WonMain && f.WonByPoints),
            new Achievement("HOLD_THE_HILL", "물러서지 않는 언덕", $"한 판에서 언덕을 지키는 병사들이 적 {AchievementRules.HillKills}명을 쓰러뜨린다.",
                "Hold the Hill", $"Have soldiers guarding a hill defeat {AchievementRules.HillKills} enemies in one game.",
                f => f.MainGame && f.HillKills >= AchievementRules.HillKills),
            new Achievement("CASTLE_IN_THE_CLOUDS", "구름 위의 성", $"산성을 {AchievementRules.FortressLevel}단계까지 증설한다.",
                "Castle in the Clouds", $"Upgrade a fortress to level {AchievementRules.FortressLevel}.",
                f => f.MainGame && f.FortressLevel >= AchievementRules.FortressLevel),

            // AI 난이도: 이기기만 하면 된다. 시간·병력 조건은 붙이지 않는다 (확정 2026-12-26, 근거는 docs/achievements-plan.md 4장)
            new Achievement("WORTHY_OPPONENT", "호적수", "모든 상대가 보통 이상인 본 게임에서 이긴다.",
                "Worthy Opponent", "Win a main game where every opponent is Normal or harder.",
                f => f.WonMain && f.Ais > 0 && f.EasyAis == 0),
            new Achievement("SEASONED_COMMANDER", "노련한 지휘관", "모든 상대가 어려움 이상인 본 게임에서 이긴다.",
                "Seasoned Commander", "Win a main game where every opponent is Hard or harder.",
                f => f.WonMain && f.Ais > 0 && f.HardAis == f.Ais),
            new Achievement("AGAINST_ALL_ODDS", "사면초가", "어려움 이상인 상대 세 팀과 겨룬 본 게임에서 이긴다.",
                "Against All Odds", "Win a main game against three opponents on Hard or harder.",
                f => f.WonMain && f.HardAis >= AchievementRules.HardAis),
            new Achievement("NOT_OVER_YET", "아직 끝나지 않았다", "사령부를 모두 잃은 뒤 다시 세워 이긴다.",
                "Not Over Yet", "Lose every headquarters, rebuild and win.",
                f => f.WonMain && f.LostCommand, hidden: true),

            // 대규모
            new Achievement("A_MIGHTY_HOST", "구름 같은 대군", $"본 게임에서 전투 병력 {AchievementRules.PeakArmy}명을 한꺼번에 거느린다.",
                "A Mighty Host", $"Command {AchievementRules.PeakArmy} combat troops at once in a main game.",
                f => f.MainGame && f.PeakArmy >= AchievementRules.PeakArmy),
            new Achievement("EIGHT_THOUSAND_STRONG", "팔천의 전장", $"네 팀이 {N(AchievementRules.BigBattleUnits)}명씩 싸우는 전투 연습에서 적 {N(AchievementRules.BigBattleKills)}명을 쓰러뜨린다.",
                "Eight Thousand Strong", $"Defeat {N(AchievementRules.BigBattleKills)} enemies in a battle practice with four teams of {N(AchievementRules.BigBattleUnits)}.",
                f => f.Teams == AchievementRules.BigBattleTeams && f.UnitsPerTeam >= AchievementRules.BigBattleUnits && f.Kills >= AchievementRules.BigBattleKills),
        };

        /// <summary>천 단위 쉼표 (컴퓨터 언어 설정과 상관없이 같은 글).</summary>
        static string N(int n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>열쇠로 찾는다 (없으면 null).</summary>
        public static Achievement Find(string key)
        {
            foreach (var a in All) if (a.Key == key) return a;
            return null;
        }
    }

    /// <summary>플레이어 한 명의 도전과제 기록. 판 저장과 따로이고 판을 넘어 남는다 (파일은 화면 쪽 AchievementStore).</summary>
    public sealed class AchievementRecord
    {
        readonly HashSet<string> _unlocked = new HashSet<string>();
        readonly Dictionary<string, int> _progress = new Dictionary<string, int>();

        /// <summary>방금 딴 도전과제. 여러 개면 하나씩 차례로 부른다. 이미 딴 것과 파일에서 읽은 것은 부르지 않는다.</summary>
        public event Action<Achievement> Unlocked;

        /// <summary>기록이 바뀜 (저장할 때).</summary>
        public event Action Changed;

        /// <summary>딴 열쇠와 쌓은 값 (저장용). 목록에 없는 열쇠도 그대로 지닌다 (나중 버전의 기록을 지우지 않게).</summary>
        public IReadOnlyCollection<string> UnlockedKeys => _unlocked;
        public IReadOnlyDictionary<string, int> ProgressValues => _progress;

        public bool IsUnlocked(string key) => _unlocked.Contains(key);

        /// <summary>쌓은 값 (목표를 넘을 수 있다).</summary>
        public int Progress(string key) => _progress.TryGetValue(key, out int n) ? n : 0;

        /// <summary>파일에서 읽은 값을 알림 없이 넣는다.</summary>
        public void Restore(IEnumerable<string> unlocked, IEnumerable<KeyValuePair<string, int>> progress)
        {
            foreach (string key in unlocked) if (!string.IsNullOrEmpty(key)) _unlocked.Add(key);
            foreach (var p in progress) if (!string.IsNullOrEmpty(p.Key)) _progress[p.Key] = Math.Max(0, p.Value);
        }

        /// <summary>도전과제를 준다. 이미 땄으면 아무 일도 없고 false.</summary>
        public bool Unlock(Achievement a)
        {
            if (!_unlocked.Add(a.Key)) return false;
            Changed?.Invoke();   // 알림보다 먼저 저장한다
            Unlocked?.Invoke(a);
            return true;
        }

        /// <summary>쌓는 도전과제에 더한다. 목표를 채우면 준다.</summary>
        public void AddProgress(string key, int amount)
        {
            var a = Achievements.Find(key);
            if (a == null || a.Goal <= 0 || amount <= 0) return;
            _progress[key] = (int)Math.Min(int.MaxValue, (long)Progress(key) + amount);
            if (Progress(key) < a.Goal || !Unlock(a)) Changed?.Invoke();
        }

        /// <summary>이 판의 값으로 조건을 채운 도전과제를 모두 준다.</summary>
        public void Check(in AchievementFacts facts)
        {
            foreach (var a in Achievements.All)
                if (!IsUnlocked(a.Key) && a.Met(facts)) Unlock(a);
        }
    }
}
