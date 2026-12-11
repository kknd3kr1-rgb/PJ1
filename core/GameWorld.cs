using System.Numerics;

namespace PJ1.Core;

/// <summary>
/// 게임 규칙 전체 상태. 엔진은 매 프레임 <see cref="Tick"/> 을 호출하고
/// 결과를 읽어 화면에 그리기만 한다.
/// </summary>
public sealed class GameWorld
{
    /// <summary>추격 중 경로를 다시 계산하는 간격 (초).</summary>
    private const float RepathInterval = 0.5f;

    /// <summary>자동 공격 대상을 더 가까운 적으로 바꿀지 확인하는 간격 (초).</summary>
    private const float RetargetInterval = 0.5f;

    /// <summary>아군이 맞으면 이 거리 안의 쉬고 있는 아군도 반응한다 (m).</summary>
    private const float AllyAlertRadius = 10f;

    private readonly List<Unit> _units = new();
    private readonly Dictionary<int, Unit> _byId = new();
    private readonly List<Projectile> _projectiles = new();

    /// <summary>
    /// 이번 틱에 발생한 피해. 모든 유닛이 행동한 뒤 한꺼번에 적용해
    /// 목록 순서(스폰 순서)에 따른 선제 이점을 없앤다.
    /// </summary>
    private readonly List<(Unit Target, float Damage, int AttackerId)> _pendingDamage = new();

    private readonly Dictionary<int, int> _teamCounts = new();
    private int _nextId = 1;

    public GameWorld(TerrainMap terrain)
    {
        Terrain = terrain;
    }

    public TerrainMap Terrain { get; }

    /// <summary>살아 있는 유닛.</summary>
    public IReadOnlyList<Unit> Units => _units;

    public IReadOnlyList<Projectile> Projectiles => _projectiles;

    public Unit Spawn(UnitStats stats, int team, Vector2 position, Vector2? facing = null)
    {
        int teamIndex = _teamCounts.GetValueOrDefault(team);
        _teamCounts[team] = teamIndex + 1;
        var unit = new Unit(_nextId++, team, teamIndex, stats, Terrain.NearestPassable(position), facing ?? Vector2.UnitY);
        _units.Add(unit);
        _byId[unit.Id] = unit;
        return unit;
    }

    /// <summary>살아 있는 유닛을 찾는다. 죽었으면 null.</summary>
    public Unit? Find(int id) => _byId.GetValueOrDefault(id);

    public int CountAlive(int team) => _units.Count(u => u.Team == team);

    // ── 명령 ──────────────────────────────────────────────

    /// <summary>
    /// 이동 명령. 격자 대열로 가장 느린 유닛 속도에 맞춰 이동하며, 가는 동안 적을 무시한다.
    /// </summary>
    public void IssueMove(IEnumerable<int> unitIds, Vector2 target) => OrderGroupMove(unitIds, target, attackMove: false);

    /// <summary>
    /// 공격 이동 명령. 대열로 이동하다 시야 안에 적이 들어오면 싸우고,
    /// 주변 적을 다 잡으면 다시 목표 지점으로 간다.
    /// </summary>
    public void IssueAttackMove(IEnumerable<int> unitIds, Vector2 target) => OrderGroupMove(unitIds, target, attackMove: true);

    /// <summary>공격 명령. 대상이 죽으면 근처의 다른 적을 자동으로 공격한다.</summary>
    public void IssueAttack(IEnumerable<int> unitIds, int targetId)
    {
        var target = Find(targetId);
        if (target is null) return;

        foreach (var unit in unitIds.Select(Find).OfType<Unit>())
        {
            if (unit.Team == target.Team) continue;
            ClearOrders(unit);
            unit.AttackTargetId = targetId;
            unit.TargetIsManual = true;
            unit.RepathTimer = 0;
        }
    }

    public void Stop(IEnumerable<int> unitIds)
    {
        foreach (var unit in unitIds.Select(Find).OfType<Unit>())
        {
            ClearOrders(unit);
            unit.AttackTargetId = null;
            unit.HasEngaged = false;
        }
    }

    private void OrderGroupMove(IEnumerable<int> unitIds, Vector2 target, bool attackMove)
    {
        var units = unitIds.Select(Find).OfType<Unit>().ToList();
        if (units.Count == 0) return;

        if (units.Count == 1)
        {
            StartMove(units[0], target, null, attackMove);
            return;
        }

        float groupSpeed = units.Min(u => u.Stats.MoveSpeed);
        var center = units.Aggregate(Vector2.Zero, (sum, u) => sum + u.Position) / units.Count;
        float spacing = units.Max(u => u.Stats.Radius) * 2.4f;
        var slots = Formation.Grid(units.Count, spacing, target - center);

        // 슬롯마다 가장 가까운 미배정 유닛을 고르는 단순 탐욕 배정
        var unassigned = new List<Unit>(units);
        foreach (var offset in slots)
        {
            var slot = target + offset;
            var best = unassigned.MinBy(u => Vector2.DistanceSquared(u.Position, slot))!;
            unassigned.Remove(best);
            StartMove(best, slot, groupSpeed, attackMove);
        }
    }

    private void StartMove(Unit unit, Vector2 target, float? groupSpeed, bool attackMove)
    {
        ClearOrders(unit);
        unit.AttackTargetId = null;
        unit.HasEngaged = false;
        unit.Path = Pathfinder.FindPath(Terrain, unit.Position, target, unit.Stats.Mounted);
        unit.PathIndex = 0;
        unit.PathIsOrder = true;
        if (unit.Path.Count == 0) return;

        unit.GroupSpeed = groupSpeed;
        unit.MoveTarget = unit.Path[^1];
        if (attackMove) unit.AttackMoveTarget = unit.Path[^1];
        else unit.ManualMove = true;
    }

    private static void ClearOrders(Unit unit)
    {
        unit.ManualMove = false;
        unit.MoveTarget = null;
        unit.AttackMoveTarget = null;
        unit.GroupSpeed = null;
        unit.TargetIsManual = false;
        unit.Path.Clear();
        unit.PathIndex = 0;
    }

    // ── 진행 ──────────────────────────────────────────────

    /// <summary>시간을 dt 초만큼 진행한다.</summary>
    public void Tick(float dt)
    {
        if (dt <= 0) return;

        // 갱신 순서가 승패에 영향을 주지 않도록:
        //  · 다른 유닛의 위치는 틱 시작 시점 값(TickStartPosition)으로만 본다
        //  · 피해는 모았다가 ResolveDamage 에서 한꺼번에 적용한다
        //  · 동점 판정은 팀 안 순번(TeamIndex)으로 한다
        foreach (var unit in _units)
        {
            unit.IsMoving = false;
            unit.Cooldown -= dt;
            unit.TimeSinceAttack += dt;
            unit.TickStartPosition = unit.Position;
        }

        foreach (var unit in _units)
        {
            if (unit.IsDead) continue;
            UpdateUnit(unit, dt);
        }

        UpdateProjectiles(dt);
        ResolveDamage();
        SeparateUnits();

        // 죽은 유닛 제거 (화면 쪽은 Unit 참조의 IsDead 로 사망 연출)
        _units.RemoveAll(u => u.IsDead);
        foreach (var id in _byId.Where(kv => kv.Value.IsDead).Select(kv => kv.Key).ToList())
            _byId.Remove(id);
    }

    private void UpdateUnit(Unit unit, float dt)
    {
        if (unit.ManualMove)
        {
            FollowPath(unit, dt, useGroupSpeed: true);
            if (!unit.HasPath) ClearOrders(unit);
        }
        else
        {
            var target = CurrentTarget(unit, dt);
            if (target is not null) UpdateCombat(unit, target, dt);
            else if (unit.AttackMoveTarget is { } destination) ContinueAttackMove(unit, destination, dt);
        }

        if (!unit.IsMoving) unit.RunDistance = 0;
    }

    /// <summary>공격 대상을 정리하고 돌려준다. 없으면 새로 찾고, 자동 대상이면 더 가까운 적으로 바꾼다.</summary>
    private Unit? CurrentTarget(Unit unit, float dt)
    {
        var target = unit.AttackTargetId is { } id ? Find(id) : null;
        if (target is null || target.IsDead || target.Team == unit.Team)
        {
            unit.AttackTargetId = null;
            unit.TargetIsManual = false;
            // 공격 이동 중이면 시야 안만, 이미 싸운 유닛은 남은 적이 어디 있든 찾아간다
            float range = unit.AttackMoveTarget is null && unit.HasEngaged ? float.MaxValue : unit.Stats.SightRange;
            target = FindNearestEnemy(unit, range);
            if (target is not null) SetAutoTarget(unit, target);
            return target;
        }

        if (!unit.TargetIsManual)
        {
            unit.RetargetTimer -= dt;
            if (unit.RetargetTimer <= 0)
            {
                unit.RetargetTimer = RetargetInterval;
                var nearest = FindNearestEnemy(unit, unit.Stats.SightRange);
                if (nearest is not null && nearest != target
                    && Vector2.Distance(unit.TickStartPosition, nearest.TickStartPosition)
                       < Vector2.Distance(unit.TickStartPosition, target.TickStartPosition) - 1f)
                {
                    SetAutoTarget(unit, nearest);
                    target = nearest;
                }
            }
        }
        return target;
    }

    private void ContinueAttackMove(Unit unit, Vector2 destination, float dt)
    {
        // 싸우느라 추격 경로로 바뀌었으면 목표 지점까지 경로를 다시 잡는다
        if (!unit.PathIsOrder)
        {
            unit.Path = Pathfinder.FindPath(Terrain, unit.Position, destination, unit.Stats.Mounted);
            unit.PathIndex = 0;
            unit.PathIsOrder = true;
        }

        FollowPath(unit, dt, useGroupSpeed: true);
        if (!unit.HasPath) ClearOrders(unit);
    }

    private static void SetAutoTarget(Unit unit, Unit target)
    {
        unit.AttackTargetId = target.Id;
        unit.TargetIsManual = false;
        unit.RepathTimer = 0;
        unit.RetargetTimer = RetargetInterval;
    }

    private void UpdateCombat(Unit unit, Unit target, float dt)
    {
        if (InRange(unit, target))
        {
            unit.Path.Clear();
            unit.PathIndex = 0;
            unit.PathIsOrder = false;
            FaceTowards(unit, target.TickStartPosition);
            if (unit.Cooldown <= 0)
                PerformAttack(unit, target, Terrain.InfoAt(unit.TickStartPosition), Terrain.InfoAt(target.TickStartPosition));
            return;
        }

        // 추격 (자기 속도로)
        unit.RepathTimer -= dt;
        if (unit.RepathTimer <= 0 || !unit.HasPath || unit.PathIsOrder)
        {
            unit.Path = Pathfinder.FindPath(Terrain, unit.Position, target.TickStartPosition, unit.Stats.Mounted);
            unit.PathIndex = 0;
            unit.PathIsOrder = false;
            unit.RepathTimer = RepathInterval;
        }
        FollowPath(unit, dt, useGroupSpeed: false);
    }

    /// <summary>틱 시작 시점 위치 기준으로 사거리 안인지.</summary>
    private bool InRange(Unit unit, Unit target)
    {
        var a = unit.TickStartPosition;
        var b = target.TickStartPosition;
        float gap = Vector2.Distance(a, b) - unit.Stats.Radius - target.Stats.Radius;
        float range = CombatRules.EffectiveRange(unit.Stats, Terrain.InfoAt(a), Terrain.InfoAt(b));
        return gap <= range;
    }

    private void PerformAttack(Unit unit, Unit target, TerrainInfo myTerrain, TerrainInfo targetTerrain)
    {
        unit.Cooldown = unit.Stats.AttackCooldown;
        unit.TimeSinceAttack = 0;
        unit.HasEngaged = true;

        if (unit.Stats.IsRanged)
        {
            float damage = CombatRules.ComputeDamage(unit.Stats, target.Stats, myTerrain, targetTerrain, charging: false);
            _projectiles.Add(new Projectile(unit.Id, target.Id, unit.Position, target.TickStartPosition, unit.Stats.ProjectileSpeed, damage));
        }
        else
        {
            bool charging = unit.RunDistance >= CombatRules.ChargeDistance;
            float damage = CombatRules.ComputeDamage(unit.Stats, target.Stats, myTerrain, targetTerrain, charging);
            _pendingDamage.Add((target, damage, unit.Id));
        }

        unit.RunDistance = 0;
    }

    /// <summary>
    /// 이번 틱에 모인 피해를 한꺼번에 적용한다: ① 체력 차감 ② 사망 판정 ③ 살아남은 유닛의 반격·아군 반응.
    /// 같은 틱에 서로 때린 두 유닛은 둘 다 피해를 받는다.
    /// </summary>
    private void ResolveDamage()
    {
        if (_pendingDamage.Count == 0) return;

        foreach (var (target, damage, _) in _pendingDamage)
        {
            if (target.IsDead) continue;
            target.Hp -= damage;
            target.HasEngaged = true;
        }

        foreach (var (target, _, _) in _pendingDamage)
        {
            if (!target.IsDead && target.Hp <= 0)
            {
                target.Hp = 0;
                target.IsDead = true;
            }
        }

        // 맞은 유닛마다 반응할 공격자 하나를 순서와 무관하게 고른다:
        // 사거리 안의 공격자 우선 → 가까운 순 → 팀 안 순번
        var reactions = new Dictionary<Unit, Unit>();
        foreach (var (target, _, attackerId) in _pendingDamage)
        {
            if (target.IsDead) continue;
            var attacker = Find(attackerId);
            if (attacker is null || attacker.IsDead) continue;
            if (!reactions.TryGetValue(target, out var chosen) || PreferAttacker(target, attacker, chosen))
                reactions[target] = attacker;
        }

        foreach (var (target, attacker) in reactions)
            React(target, attacker);

        // 근처에서 쉬고 있는 아군은 가장 가까이에서 맞은 아군의 공격자에게 반응한다
        foreach (var ally in _units)
        {
            if (ally.IsDead || ally.ManualMove || ally.AttackTargetId is not null) continue;

            Unit? nearestVictim = null;
            float nearestDist = AllyAlertRadius;
            foreach (var victim in reactions.Keys)
            {
                if (victim == ally || victim.Team != ally.Team) continue;
                float d = Vector2.Distance(ally.Position, victim.Position);
                if (d < nearestDist || (nearestVictim is not null && d == nearestDist && victim.TeamIndex < nearestVictim.TeamIndex))
                {
                    nearestDist = d;
                    nearestVictim = victim;
                }
            }

            if (nearestVictim is null) continue;
            ally.HasEngaged = true;
            SetAutoTarget(ally, reactions[nearestVictim]);
        }

        _pendingDamage.Clear();
    }

    /// <summary>맞은 유닛이 반응할 공격자로 candidate 가 current 보다 나은지.</summary>
    private bool PreferAttacker(Unit victim, Unit candidate, Unit current)
    {
        bool candidateInRange = InRange(victim, candidate);
        bool currentInRange = InRange(victim, current);
        if (candidateInRange != currentInRange) return candidateInRange;

        float dc = Vector2.Distance(victim.TickStartPosition, candidate.TickStartPosition);
        float du = Vector2.Distance(victim.TickStartPosition, current.TickStartPosition);
        if (dc != du) return dc < du;
        return candidate.TeamIndex < current.TeamIndex;
    }

    /// <summary>
    /// 맞은 유닛의 반격. 이동 명령 중이면 무시하고, 대상이 없으면 공격자를 노린다.
    /// 지정 대상이 사거리 밖인데 공격자가 사거리 안이면 공격자부터 처리한다.
    /// </summary>
    private void React(Unit unit, Unit attacker)
    {
        if (unit.ManualMove) return;

        var current = unit.AttackTargetId is { } id ? Find(id) : null;
        if (current is null || current.IsDead)
        {
            SetAutoTarget(unit, attacker);
            return;
        }

        if (current != attacker && !InRange(unit, current) && InRange(unit, attacker))
            SetAutoTarget(unit, attacker);
    }

    private void UpdateProjectiles(float dt)
    {
        foreach (var p in _projectiles)
        {
            var target = Find(p.TargetId);
            if (target is null || target.IsDead)
            {
                p.Done = true;   // 대상이 사라지면 빗나간 것으로 처리
                continue;
            }

            p.TargetPosition = target.Position;
            var toTarget = target.Position - p.Position;
            float distance = toTarget.Length();
            float step = p.Speed * dt;
            if (distance <= step)
            {
                p.Position = target.Position;
                _pendingDamage.Add((target, p.Damage, p.OwnerId));
                p.Done = true;
            }
            else
            {
                p.Position += toTarget / distance * step;
            }
        }
        _projectiles.RemoveAll(p => p.Done);
    }

    /// <summary>경로를 따라 이동. useGroupSpeed 면 그룹 속도(가장 느린 유닛)에 맞춘다.</summary>
    private void FollowPath(Unit unit, float dt, bool useGroupSpeed)
    {
        float speed = unit.Stats.MoveSpeed;
        if (useGroupSpeed && unit.GroupSpeed is { } groupSpeed) speed = MathF.Min(speed, groupSpeed);
        float step = speed * Terrain.InfoAt(unit.Position).SpeedFor(unit.Stats.Mounted) * dt;
        float moved = 0;

        while (step > 1e-6f && unit.HasPath)
        {
            var waypoint = unit.Path[unit.PathIndex];
            var toWaypoint = waypoint - unit.Position;
            float distance = toWaypoint.Length();

            if (distance > 1e-4f) unit.Facing = toWaypoint / distance;

            if (distance <= step)
            {
                unit.Position = waypoint;
                step -= distance;
                moved += distance;
                unit.PathIndex++;
            }
            else
            {
                unit.Position += toWaypoint / distance * step;
                moved += step;
                step = 0;
            }
        }

        if (moved > 0)
        {
            unit.IsMoving = true;
            unit.DistanceTravelled += moved;
            unit.RunDistance += moved;
        }
    }

    private Unit? FindNearestEnemy(Unit unit, float range)
    {
        Unit? best = null;
        float bestDist = range;
        foreach (var other in _units)
        {
            if (other.Team == unit.Team || other.IsDead) continue;
            float d = Vector2.Distance(unit.TickStartPosition, other.TickStartPosition) - other.Stats.Radius;
            // 거리가 같으면 팀 안 순번이 작은 쪽 (전역 Id 는 스폰 순서라 팀 간 대칭이 깨진다)
            if (d < bestDist || (best is not null && d == bestDist && other.TeamIndex < best.TeamIndex))
            {
                bestDist = d;
                best = other;
            }
        }
        return best;
    }

    private static void FaceTowards(Unit unit, Vector2 point)
    {
        var dir = point - unit.Position;
        if (dir.LengthSquared() > 1e-6f) unit.Facing = Vector2.Normalize(dir);
    }

    /// <summary>
    /// 겹친 유닛끼리 서로 밀어낸다. 밀림량은 유닛마다 따로 계산해 동시에 적용하고,
    /// 더하는 순서도 (같은 팀 먼저, 팀 안 순번) 으로 고정해 소수점 반올림까지 팀 간 대칭이 되게 한다.
    /// 밀린 자리가 통행 불가면 밀지 않는다.
    /// </summary>
    private void SeparateUnits()
    {
        var pushes = new Vector2[_units.Count];
        var contributions = new List<(int Key, Vector2 Push)>();

        for (int i = 0; i < _units.Count; i++)
        {
            var self = _units[i];
            contributions.Clear();

            foreach (var other in _units)
            {
                if (other == self) continue;
                var away = self.Position - other.Position;
                float minDistance = self.Stats.Radius + other.Stats.Radius;
                float distSq = away.LengthSquared();
                if (distSq >= minDistance * minDistance) continue;

                float distance = MathF.Sqrt(distSq);
                // 완전히 겹치면 자기 진행 방향의 반대로 물러난다 (팀 간 대칭)
                var normal = distance > 1e-4f ? away / distance : -self.Facing;
                float overlap = minDistance - distance;

                int key = (other.Team == self.Team ? 0 : 1_000_000) + other.TeamIndex;
                contributions.Add((key, normal * (overlap * PushShare(self, other))));
            }

            contributions.Sort((x, y) => x.Key.CompareTo(y.Key));
            foreach (var (_, push) in contributions) pushes[i] += push;
        }

        for (int i = 0; i < _units.Count; i++)
        {
            if (pushes[i] == Vector2.Zero) continue;
            var moved = _units[i].Position + pushes[i];
            if (Terrain.IsPassable(moved)) _units[i].Position = moved;
        }
    }

    /// <summary>겹침 해소에서 self 가 떠안는 몫. 정지한 유닛이 길을 비켜준다.</summary>
    private static float PushShare(Unit self, Unit other)
    {
        if (self.IsMoving && !other.IsMoving) return 0.2f;
        if (!self.IsMoving && other.IsMoving) return 0.8f;
        return 0.5f;
    }
}
