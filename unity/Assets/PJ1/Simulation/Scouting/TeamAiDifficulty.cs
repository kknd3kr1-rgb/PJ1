using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>AI 난이도 (사용자 결정 2026-12-22, docs/game-design.md 13-5). 자원·시야 보너스는 없고 판단만 바뀐다.</summary>
    public enum AiDifficulty : byte
    {
        /// <summary>기본값: 공격 12기, 병영 4.</summary>
        Normal,

        /// <summary>판단 주기 2배, 공격 24기, 병영 2, 산성·평야 성채 없음, 정찰 차단·후퇴·전선 저장소 안 함.</summary>
        Easy,

        /// <summary>판단 주기 절반, 첫 공격은 12기, 그 뒤는 병력이 아는 적의 1.3배 이상일 때만, 적 저장소를 먼저 노림, 아는 적에 맞춰 병종을 고르고 대기열 두 칸 (TeamAiCounter.cs).</summary>
        Hard,

        /// <summary>판단은 어려움과 같고 식량 수입 +<see cref="TeamAi.VeryHardFoodBonus"/> 배 (사용자 결정 2026-12-27, 보너스가 있는 유일한 단계).</summary>
        VeryHard,
    }

    public sealed partial class TeamAi
    {
        public const int EasyAttackArmySize = 24;
        public const int EasyMaxBarracks = 2;

        /// <summary>어려움: 첫 공격 뒤에는 우리 병력이 아는 적 병력(가장 큰 팀)의 이 배 이상일 때만 공격한다.</summary>
        public const float HardAttackRatio = 1.3f;

        /// <summary>어려움: 병력이 모자라 공격을 미뤄도 사령부에서 이 거리 안에 온 적은 막는다.</summary>
        public const float HardDefendRadius = 80f;

        /// <summary>어려움: 가장 가까운 적까지 거리의 이 배 안에 아는 적 저장소가 있으면 그쪽을 먼저 친다.</summary>
        public const float HardSupplyDetour = 1.5f;

        /// <summary>매우 어려움: 식량 수입 배수 (임시값, 측정 뒤 정함). 다른 단계는 1.</summary>
        public const float VeryHardFoodBonus = 1.2f;

        /// <summary>어려움 판단을 쓰는지 (어려움·매우 어려움).</summary>
        bool HardLike => _difficulty == AiDifficulty.Hard || _difficulty == AiDifficulty.VeryHard;

        AiDifficulty _difficulty;

        /// <summary>난이도. 바꾸면 딸린 판단(후퇴·전선 저장소)도 함께 바뀐다. 판단 주기는 생성자에 <see cref="IntervalFor"/> 로 넘긴다.</summary>
        public AiDifficulty Difficulty
        {
            get => _difficulty;
            set
            {
                _difficulty = value;
                AllowRetreat = AllowFrontStorehouses = value != AiDifficulty.Easy;
                _world.SetFoodBonus(Team, value == AiDifficulty.VeryHard ? VeryHardFoodBonus : 1f);   // 불러올 때도 이 줄로 되살아나 저장하지 않는다
            }
        }

        /// <summary>경제 모드에서 첫 공격을 이미 보냈는지 (어려움의 병력 비교는 그 뒤부터).</summary>
        public bool HasAttacked { get; private set; }

        public static float IntervalFor(AiDifficulty difficulty) => DefaultInterval * difficulty switch
        {
            AiDifficulty.Easy => 2f,
            AiDifficulty.Hard or AiDifficulty.VeryHard => 0.5f,
            _ => 1f,
        };

        int ArmyToAttack => _difficulty == AiDifficulty.Easy ? EasyAttackArmySize : AttackArmySize;
        int BarracksLimit => _difficulty == AiDifficulty.Easy ? EasyMaxBarracks : MaxBarracks;
        bool BuildsForts => _difficulty != AiDifficulty.Easy;
        bool HuntsScouts => _difficulty != AiDifficulty.Easy;

        /// <summary>병력 army 로 적 enemy 를 칠 만한지 (어려움의 첫 공격 뒤 규칙).</summary>
        public static bool WorthAttacking(int army, int enemy) => army >= enemy * HardAttackRatio - 1e-3f;

        /// <summary>어려움: 첫 공격 뒤 병력이 모자라 공격을 미뤄야 하는지. 여러 적 팀은 합치지 않고 가장 큰 팀과 비교한다.</summary>
        bool Outnumbered(int army, IReadOnlyList<UnitView> units)
        {
            if (!HardLike || !HasAttacked || Economy == null) return false;
            var known = new Dictionary<int, int>();
            foreach (var u in units)
                if (u.Team != Team && !u.Stats.IsScout && !IsWorker(u) && Knows(u))
                    known[u.Team] = known.TryGetValue(u.Team, out int n) ? n + 1 : 1;
            if (Sightings is EnemySightings sightings)
                foreach (var s in sightings.All)
                    if (sightings.IsStale(s)) known[s.Team] = known.TryGetValue(s.Team, out int n) ? n + s.Count : s.Count;
            return known.Count > 0 && !WorthAttacking(army, known.Values.Max());
        }

        /// <summary>공격을 미룰 때: 사령부 근처에 온 적 무리만 남긴다.</summary>
        void KeepOnlyNearHome(Dictionary<int, (float2 Sum, int Count)> enemyCells)
        {
            var homes = _world.BuildingsOf(Team).Where(b => _world.BuildingOf(b).Kind == BuildingKind.CommandCenter).Select(b => _world.PositionOf(b)).ToList();
            foreach (int cell in enemyCells.Keys.ToList())
            {
                var at = enemyCells[cell].Sum / enemyCells[cell].Count;
                if (!homes.Any(h => math.distance(h, at) <= HardDefendRadius)) enemyCells.Remove(cell);
            }
        }

        /// <summary>어려움: from 에서 enemyDistance 의 <see cref="HardSupplyDetour"/> 배 안에 있는 가장 가까운 아는 적 저장소 (보급망 끊기).</summary>
        float2? SupplyTarget(float2 from, float enemyDistance)
        {
            if (!HardLike) return null;
            float2? best = null;
            float limit = enemyDistance * HardSupplyDetour;
            foreach (var kv in _knownBuildings.OrderBy(k => k.Value.x).ThenBy(k => k.Value.y))
            {
                if (!_world.IsBuilding(kv.Key) || _world.BuildingOf(kv.Key).Kind != BuildingKind.Storehouse) continue;
                float d = math.distance(from, kv.Value);
                if (d > limit) continue;
                limit = d;
                best = kv.Value;
            }
            return best;
        }
    }
}
