using System.Numerics;

namespace PJ1.Core;

/// <summary>
/// 게임 규칙 전체 상태. 엔진은 매 프레임 <see cref="Tick"/> 을 호출하고
/// 결과 좌표를 읽어 화면에 그리기만 한다.
/// </summary>
public sealed class GameWorld
{
    /// <summary>도착으로 판정하는 거리 (m).</summary>
    private const float ArriveEpsilon = 0.05f;

    private readonly List<Unit> _units = new();
    private readonly Dictionary<int, Unit> _byId = new();
    private int _nextId = 1;

    /// <param name="halfSize">맵은 원점을 중심으로 한 정사각형이며, 이 값은 한 변의 절반 (m).</param>
    public GameWorld(float halfSize)
    {
        HalfSize = halfSize;
    }

    public float HalfSize { get; }

    public IReadOnlyList<Unit> Units => _units;

    public Unit Spawn(UnitStats stats, int team, Vector2 position)
    {
        var unit = new Unit(_nextId++, team, stats, ClampToMap(position, stats.Radius));
        _units.Add(unit);
        _byId[unit.Id] = unit;
        return unit;
    }

    public Unit? Find(int id) => _byId.GetValueOrDefault(id);

    /// <summary>
    /// 유닛 묶음에 이동 명령. 그룹 중심에서 목표를 향하는 방향으로 격자 대열을 만들고,
    /// 각 슬롯에 가장 가까운 유닛을 배정한다.
    /// </summary>
    public void IssueMove(IEnumerable<int> unitIds, Vector2 target)
    {
        var units = unitIds.Select(Find).OfType<Unit>().ToList();
        if (units.Count == 0) return;

        if (units.Count == 1)
        {
            units[0].MoveTarget = ClampToMap(target, units[0].Stats.Radius);
            return;
        }

        var center = units.Aggregate(Vector2.Zero, (sum, u) => sum + u.Position) / units.Count;
        float spacing = units.Max(u => u.Stats.Radius) * 2.4f;
        var slots = Formation.Grid(units.Count, spacing, target - center);

        // 슬롯마다 가장 가까운 미배정 유닛을 고르는 단순 탐욕 배정 (유닛 수가 적을 때 충분)
        var unassigned = new List<Unit>(units);
        foreach (var offset in slots)
        {
            var slot = target + offset;
            var best = unassigned.MinBy(u => Vector2.DistanceSquared(u.Position, slot))!;
            unassigned.Remove(best);
            best.MoveTarget = ClampToMap(slot, best.Stats.Radius);
        }
    }

    public void Stop(IEnumerable<int> unitIds)
    {
        foreach (var unit in unitIds.Select(Find).OfType<Unit>())
            unit.MoveTarget = null;
    }

    /// <summary>시간을 dt 초만큼 진행한다.</summary>
    public void Tick(float dt)
    {
        if (dt <= 0) return;

        MoveUnits(dt);
        SeparateUnits();

        foreach (var unit in _units)
            unit.Position = ClampToMap(unit.Position, unit.Stats.Radius);
    }

    private void MoveUnits(float dt)
    {
        foreach (var unit in _units)
        {
            if (unit.MoveTarget is not { } target) continue;

            var toTarget = target - unit.Position;
            float distance = toTarget.Length();
            float step = unit.Stats.MoveSpeed * dt;

            if (distance <= MathF.Max(step, ArriveEpsilon))
            {
                unit.Position = target;
                unit.DistanceTravelled += distance;
                unit.MoveTarget = null;
                continue;
            }

            var direction = toTarget / distance;
            unit.Position += direction * step;
            unit.Facing = direction;
            unit.DistanceTravelled += step;
        }
    }

    /// <summary>겹친 유닛끼리 서로 밀어낸다. 이동 중인 유닛은 정지한 유닛보다 덜 밀린다.</summary>
    private void SeparateUnits()
    {
        for (int i = 0; i < _units.Count; i++)
        {
            for (int j = i + 1; j < _units.Count; j++)
            {
                var a = _units[i];
                var b = _units[j];
                var delta = b.Position - a.Position;
                float minDistance = a.Stats.Radius + b.Stats.Radius;
                float distSq = delta.LengthSquared();
                if (distSq >= minDistance * minDistance) continue;

                float distance = MathF.Sqrt(distSq);
                var normal = distance > 1e-4f ? delta / distance : new Vector2(1, 0);
                float overlap = minDistance - distance;

                // 정지한 유닛이 길을 비켜주도록 비중을 나눈다
                float weightA = a.IsMoving && !b.IsMoving ? 0.2f : !a.IsMoving && b.IsMoving ? 0.8f : 0.5f;
                a.Position -= normal * overlap * weightA;
                b.Position += normal * overlap * (1 - weightA);
            }
        }
    }

    private Vector2 ClampToMap(Vector2 p, float radius)
    {
        float limit = HalfSize - radius;
        return new Vector2(Math.Clamp(p.X, -limit, limit), Math.Clamp(p.Y, -limit, limit));
    }
}
