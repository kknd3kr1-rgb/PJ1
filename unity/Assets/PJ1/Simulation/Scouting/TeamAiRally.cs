using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// AI 집결 부대와 첫 공격 비교 (사용자 결정 2026-12-26 "가 + 나", docs/game-design.md 13-17 아래, 수치는 임시값).
    /// 가. 병영·마구간이 새 병력을 본진의 집결 부대 하나로 보낸다 (<see cref="Battlefield.SetRallySquad"/>). 그 부대가 사령부 근처에
    ///    <see cref="ArmyToAttack"/> 기 모이거나, 첫 병력이 온 뒤 <see cref="RallyMaxWait"/> 초가 지나면 내보내고 다음 부대로 바꾼다.
    ///    모이는 중인 부대는 본진 방어에만 쓰고 공격·주둔에는 쓰지 않는다. 빈 부대가 없을 때만 집에 있는 부대를 집결 부대로 쓴다.
    ///    (전에는 모든 병력이 0번 부대 하나에 들어, 공격 나간 부대까지 새 병력이 한 기씩 맵을 가로질러 뛰어갔다.)
    /// 나. 첫 공격 비교: 첫 공격 전에는 목표 둘레 <see cref="FirstAttackRadius"/> m 안의 아는 적과, 이 부대 둘레
    ///    <see cref="FirstAttackGatherRadius"/> m 안의 대기 아군을 비교한다 (보통 1.0배·어려움 1.3배, 쉬움은 비교 안 함).
    ///    모자라면 13-17 단계 전진과 같은 자리(보급망 끝 + <see cref="FrontStandOff"/>)에서 기다려 다음 부대와 합친다.
    ///    <see cref="FirstAttackMaxWait"/> 초 넘게 기다리면 그냥 공격한다 (서로 끝없이 기다리는 판 막기).
    /// </summary>
    public sealed partial class TeamAi
    {
        /// <summary>집결 부대에 첫 병력이 온 뒤 이만큼 지나면 모인 만큼 내보낸다.</summary>
        public const float RallyMaxWait = 90f;

        /// <summary>첫 공격 비교: 목표 둘레 이 반경 안의 아는 적을 센다.</summary>
        public const float FirstAttackRadius = 60f;

        /// <summary>첫 공격 비교: 이 부대 둘레 이 반경 안의 대기 아군을 함께 센다 (기다리던 부대와 합치기).</summary>
        public const float FirstAttackGatherRadius = 40f;

        /// <summary>첫 공격 비교로 이만큼 넘게 기다리면 그냥 공격한다.</summary>
        public const float FirstAttackMaxWait = 180f;

        /// <summary>첫 공격 비교에서 보통 난이도가 바라는 병력 배수 (어려움은 <see cref="HardAttackRatio"/>).</summary>
        public const float NormalFirstAttackRatio = 1f;

        int _gatherSquad = -1;
        readonly List<float2> _rallyHomes = new List<float2>();   // 이번 판단의 완성된 사령부 자리

        /// <summary><see cref="Battlefield.NearHome"/> 과 같지만 판단 처음에 모은 사령부 자리로 잰다.</summary>
        bool AtHome(float2 p)
        {
            foreach (var h in _rallyHomes)
                if (math.distancesq(h, p) <= SquadRules.HomeRadius * SquadRules.HomeRadius) return true;
            return false;
        }
        float _gatherStart = -1f;
        float _firstAttackWaitStart = -1f;

        /// <summary>집결 부대를 내보낸 수.</summary>
        public int RallySquadsSent { get; private set; }

        /// <summary>첫 공격 비교로 기다린 판단 수.</summary>
        public int FirstAttackHolds { get; private set; }

        /// <summary>지금 병력을 모으는 부대 번호 (없으면 -1).</summary>
        public int GatherSquad => _gatherSquad;

        /// <summary>
        /// 가. 집결 부대 운용 (경제가 있는 팀만). 모이는 중인 부대 번호를 돌려준다 (없으면 -1).
        /// 판단마다 부대 아홉 개와 병영 몇 채만 본다.
        /// </summary>
        int ManageRally()
        {
            if (Economy == null) return -1;
            _rallyHomes.Clear();
            foreach (var e in _world.BuildingsOf(Team))
            {
                var b = _world.BuildingOf(e);
                if (b.Kind == BuildingKind.CommandCenter && b.Complete) _rallyHomes.Add(_world.PositionOf(e));
            }
            var roster = _world.SquadsOf(Team);
            if (_gatherSquad >= 0 && !CanGather(roster.Squads[_gatherSquad])) _gatherSquad = -1;   // 플레이어가 프리셋을 넣은 경우 등
            if (_gatherSquad < 0) PickGatherSquad(roster);
            if (_gatherSquad >= 0)
            {
                var (gathered, members) = Gathered(roster.Squads[_gatherSquad]);
                if (members > 0 && _gatherStart < 0f) _gatherStart = Now;
                if (gathered >= ArmyToAttack || (gathered > 0 && _gatherStart >= 0f && Now - _gatherStart >= RallyMaxWait))
                {
                    RallySquadsSent++;
                    int sent = _gatherSquad;
                    _gatherSquad = -1;
                    PickGatherSquad(roster, sent);
                }
            }
            foreach (var b in _world.BuildingsOf(Team))
            {
                var kind = _world.BuildingOf(b).Kind;
                if (kind != BuildingKind.Barracks && kind != BuildingKind.Stable) continue;
                int? want = _gatherSquad >= 0 ? _gatherSquad : (int?)null;
                if (_world.RallySquadOf(b) != want) _world.SetRallySquad(b, want);
            }
            return _gatherSquad;
        }

        /// <summary>프리셋이 없고 부대원(합류 중 빼고)이 모두 사령부 근처인 부대만 집결 부대가 된다 (빈 부대 포함).</summary>
        bool CanGather(Squad squad)
        {
            if (squad.Preset != null || squad.Count >= SquadRoster.MaxSquadSize) return false;
            foreach (var u in squad.Units)
                if (_world.IsAlive(u) && !_world.IsJoining(u) && !AtHome(_world.PositionOf(u))) return false;
            return true;
        }

        /// <summary>
        /// 앞 번호 빈 부대를 고르고, 빈 부대가 없으면 집에 있는 부대(부대원이 많은 순)를 고른다. 방금 내보낸 부대는 빼고.
        /// (빈 부대를 먼저 쓰는 까닭: 이미 모여 있는 부대를 붙잡아 공격을 늦추지 않게.)
        /// </summary>
        void PickGatherSquad(SquadRoster roster, int skip = -1)
        {
            _gatherStart = -1f;
            int best = -1, bestCount = -1;
            foreach (var squad in roster.Squads)
            {
                if (squad.Index == skip || !CanGather(squad)) continue;
                int alive = squad.Units.Count(_world.IsAlive);
                if (alive == 0)
                {
                    _gatherSquad = squad.Index;
                    return;
                }
                if (alive > bestCount) { best = squad.Index; bestCount = alive; }
            }
            _gatherSquad = best;
        }

        /// <summary>집결 부대의 사령부 근처에 닿은 부대원 수와 살아 있는 부대원 수.</summary>
        (int Gathered, int Members) Gathered(Squad squad)
        {
            int gathered = 0, members = 0;
            foreach (var u in squad.Units)
            {
                if (!_world.IsAlive(u)) continue;
                members++;
                if (!_world.IsJoining(u) && AtHome(_world.PositionOf(u))) gathered++;
            }
            return (gathered, members);
        }

        /// <summary>
        /// 나. 첫 공격 전 병력 비교: 이 부대 둘레 대기 아군이 목표 둘레 아는 적의 배수보다 적으면 true (기다린다).
        /// 쉬움·첫 공격 뒤·경제 없는 팀·<see cref="FirstAttackMaxWait"/> 초 넘게 기다린 뒤에는 false.
        /// </summary>
        bool HoldsFirstAttack(float2 center, float2 target, List<UnitView> idle, Dictionary<int, (float2 Sum, int Count)> enemyCells, int targetKey, AttackGround ground = AttackGround.Even)
        {
            if (Economy == null || HasAttacked || _difficulty == AiDifficulty.Easy) return false;
            if (_firstAttackWaitStart >= 0f && Now - _firstAttackWaitStart > FirstAttackMaxWait) return false;
            var (ours, enemies) = LocalForces(center, target, idle, enemyCells, targetKey);
            if (ground == AttackGround.Even ? FirstAttackStrongEnough(ours, enemies, _difficulty) : GroundStrongEnough(ours, enemies, ground)) return false;   // 땅에 따른 문턱 (TeamAiGround.cs)
            if (_firstAttackWaitStart < 0f) _firstAttackWaitStart = Now;
            FirstAttackHolds++;
            return true;
        }

        /// <summary>이 부대 둘레 <see cref="FirstAttackGatherRadius"/> m 의 대기 아군과, 목표 둘레 <see cref="FirstAttackRadius"/> m 의 아는 적.</summary>
        static (int Ours, int Enemies) LocalForces(float2 center, float2 target, List<UnitView> idle, Dictionary<int, (float2 Sum, int Count)> enemyCells, int targetKey)
        {
            int enemies = 0;
            foreach (var kv in enemyCells)
            {
                if (!SameEnemyTeam(kv.Key, targetKey)) continue;   // 여러 팀 판: 목표 팀만 센다 (곁에서 싸우는 다른 팀은 빼고, TeamAiFfa.cs)
                var e = kv.Value;
                if (math.distancesq(e.Sum / e.Count, target) <= FirstAttackRadius * FirstAttackRadius) enemies += e.Count;
            }
            int ours = 0;
            foreach (var u in idle)
                if (math.distancesq(u.Position, center) <= FirstAttackGatherRadius * FirstAttackGatherRadius) ours++;
            return (ours, enemies);
        }

        /// <summary>첫 공격에 나설 만한지: 아군이 아는 적 × 배수(보통 1.0·어려움 1.3) 이상이면 true. 쉬움은 늘 true.</summary>
        public static bool FirstAttackStrongEnough(int ours, int enemies, AiDifficulty difficulty) => difficulty switch
        {
            AiDifficulty.Easy => true,
            AiDifficulty.Hard or AiDifficulty.VeryHard => ours >= enemies * HardAttackRatio - 1e-3f,
            _ => ours >= enemies * NormalFirstAttackRatio - 1e-3f,
        };

        /// <summary>
        /// 첫 공격을 미룬 부대가 기다릴 자리: 13-17 단계 전진과 같은 자리 (목표에 가장 가까운 보급원 끝에서 목표 쪽 <see cref="FrontStandOff"/>).
        /// 목표가 이미 그 자리보다 가깝거나 보급원이 없으면 null (그 자리에 그대로 있는다).
        /// </summary>
        static float2? FirstAttackHoldSpot(IReadOnlyList<(float2 Position, float Radius)> sources, float2 target)
        {
            var (gap, at) = EdgeGap(sources, target);
            if (at < 0 || gap <= FrontStandOff) return null;
            var s = sources[at];
            return s.Position + math.normalizesafe(target - s.Position) * (s.Radius + FrontStandOff);
        }
    }
}
