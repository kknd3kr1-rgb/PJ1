using System.Numerics;

namespace PJ1.Core;

/// <summary>
/// 플레이어가 아닌 팀의 기본 AI. 일정 주기마다 할 일 없는(대기) 유닛을 가장 가까운 적 무리로 공격 이동시킨다.
/// · 유닛과 적을 큰 칸(<see cref="ClusterSize"/>)으로 묶어, 대기 무리마다 가장 가까운 적 칸(그 칸 적들의 평균 위치)을 고른다.
///   비용은 유닛 수에 비례(O(n))하고, 칸 쌍 비교는 칸 수로만 늘어난다 — 모든 유닛 쌍을 보지 않는다.
/// · 같은 적 무리를 노리는 대기 무리는 한 번의 그룹 명령으로 묶는다: 흩어진 유닛이 대열로 모여 함께 가고,
///   흐름장도 목표마다 한 번만 만든다.
/// · 싸우는 중이거나 명령을 수행 중인 유닛은 건드리지 않는다.
/// </summary>
public sealed class TeamAi
{
    /// <summary>판단 주기 (게임 초).</summary>
    public const float DefaultInterval = 5f;

    /// <summary>유닛·적을 묶는 칸 크기 (m).</summary>
    public const float ClusterSize = 64f;

    private readonly GameWorld _world;
    private readonly float _interval;
    private float _timer;

    // 재사용 버퍼 (판단마다 새로 만들지 않음)
    private readonly Dictionary<int, (Vector2 Sum, int Count)> _enemyCells = new();
    private readonly Dictionary<int, List<Unit>> _idleCells = new();
    private readonly Dictionary<int, List<int>> _ordersByTarget = new();

    public TeamAi(GameWorld world, int team, float interval = DefaultInterval)
    {
        _world = world;
        Team = team;
        _interval = interval;
        // 팀마다 판단 시점을 조금씩 어긋나게 (여러 팀이 한 틱에 몰리지 않게)
        _timer = 0.5f + team * 0.37f;
    }

    public int Team { get; }

    /// <summary>지금까지 내린 그룹 명령 수 (확인용).</summary>
    public int OrdersIssued { get; private set; }

    /// <summary>지금까지 명령한 유닛 수 합계 (확인용).</summary>
    public int UnitsOrdered { get; private set; }

    /// <summary>판단 횟수 (확인용).</summary>
    public int Thinks { get; private set; }

    /// <summary>대기 유닛: 공격 대상도, 이동·공격 이동·순찰 명령도 없음.</summary>
    public static bool IsIdle(Unit u)
        => !u.IsDead && u.AttackTargetId is null && u.MoveTarget is null && u.AttackMoveTarget is null && !u.IsPatrolling;

    /// <summary>게임 시간 dt 만큼 진행. 주기가 되면 판단한다.</summary>
    public void Update(float dt)
    {
        _timer -= dt;
        if (_timer > 0f) return;
        _timer += _interval;
        Think();
    }

    /// <summary>바로 한 번 판단한다.</summary>
    public void Think()
    {
        Thinks++;
        float halfW = _world.Terrain.HalfWidth, halfH = _world.Terrain.HalfHeight;
        int cols = Math.Max(1, (int)MathF.Ceiling(2f * halfW / ClusterSize));
        int rows = Math.Max(1, (int)MathF.Ceiling(2f * halfH / ClusterSize));
        int CellOf(Vector2 p)
        {
            int cx = Math.Clamp((int)((p.X + halfW) / ClusterSize), 0, cols - 1);
            int cy = Math.Clamp((int)((p.Y + halfH) / ClusterSize), 0, rows - 1);
            return cy * cols + cx;
        }

        _enemyCells.Clear();
        foreach (var list in _idleCells.Values) list.Clear();

        foreach (var unit in _world.Units)
        {
            if (unit.IsDead) continue;
            int cell = CellOf(unit.Position);
            if (unit.Team != Team)
            {
                var e = _enemyCells.GetValueOrDefault(cell);
                _enemyCells[cell] = (e.Sum + unit.Position, e.Count + 1);
            }
            else if (IsIdle(unit))
            {
                if (!_idleCells.TryGetValue(cell, out var list)) _idleCells[cell] = list = new List<Unit>();
                list.Add(unit);
            }
        }
        if (_enemyCells.Count == 0) return;

        foreach (var list in _ordersByTarget.Values) list.Clear();
        // 칸 번호 순으로 처리해 결과가 항상 같게 (사전 순서에 기대지 않음)
        foreach (int cell in _idleCells.Keys.Order())
        {
            var units = _idleCells[cell];
            if (units.Count == 0) continue;
            var center = Vector2.Zero;
            foreach (var u in units) center += u.Position;
            center /= units.Count;

            int bestCell = -1;
            float best = float.MaxValue;
            foreach (var (enemyCell, e) in _enemyCells)
            {
                float d = Vector2.DistanceSquared(center, e.Sum / e.Count);
                if (d < best || (d == best && enemyCell < bestCell))
                {
                    best = d;
                    bestCell = enemyCell;
                }
            }

            if (!_ordersByTarget.TryGetValue(bestCell, out var ids)) _ordersByTarget[bestCell] = ids = new List<int>();
            foreach (var u in units) ids.Add(u.Id);
        }

        foreach (int target in _ordersByTarget.Keys.Order())
        {
            var ids = _ordersByTarget[target];
            if (ids.Count == 0) continue;
            var e = _enemyCells[target];
            _world.IssueAttackMove(ids.ToList(), e.Sum / e.Count);
            OrdersIssued++;
            UnitsOrdered += ids.Count;
        }
    }
}
