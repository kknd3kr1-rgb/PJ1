using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>일꾼이 캐는 자원.</summary>
    public enum ResourceKind : byte { Wood, Stone }

    /// <summary>나무·돌 캐기 수치 (2026-12-16 1차, 임시값).</summary>
    public static class GatherRules
    {
        /// <summary>숲 한 칸에 든 나무. 다 베면 들판이 된다.</summary>
        public const float WoodPerForestCell = 150f;

        /// <summary>일꾼 한 기가 초당 캐는 양.</summary>
        public const float WoodPerSecond = 0.5f;
        public const float StonePerSecond = 0.35f;

        /// <summary>한 번에 지고 가는 양. 다 차면 가장 가까운 사령부·저장소에 내려놓고 돌아온다.</summary>
        public const float CarryCapacity = 10f;

        /// <summary>캐던 칸이 다하면 이 거리 안에서 같은 자원 칸을 새로 찾는다.</summary>
        public const float SearchRadius = 16f;

        /// <summary>캘 칸 중심에서 이 거리 안이면 도착으로 본다.</summary>
        public const float ArriveDistance = 2.5f;

        /// <summary>지형에서 캘 수 있는 자원: 숲 → 나무, 산 → 돌. 없으면 null.</summary>
        public static ResourceKind? KindOf(TerrainType type)
            => type == TerrainType.Forest ? ResourceKind.Wood : type == TerrainType.Mountain ? ResourceKind.Stone : (ResourceKind?)null;

        public static float RateOf(ResourceKind kind) => kind == ResourceKind.Wood ? WoodPerSecond : StonePerSecond;
    }

    /// <summary>
    /// 나무·돌 캐기 (2026-12-16 1차): 일꾼에게 숲·산 칸을 가리키면 그 칸으로 가서 캐고, 다 차면 가장 가까운 완성된 사령부·저장소에
    /// 내려놓은 뒤 돌아와 다시 캔다. 숲 칸은 <see cref="GatherRules.WoodPerForestCell"/> 만큼 베면 들판이 되고, 산의 돌은 줄지 않는다.
    /// 다른 명령(이동·공격·정지 등)을 받으면 그만둔다. 일꾼 수가 적어 관리 코드로 <see cref="EconomyRules.UpdateIntervalTicks"/> 마다 처리한다.
    /// </summary>
    public sealed partial class Battlefield
    {
        enum GatherPhase : byte { ToResource, Working, ToDrop }

        sealed class Gatherer
        {
            public ResourceKind Kind;
            public int2 Cell;
            public float Carry;
            public GatherPhase Phase;
            public Entity Drop;
        }

        readonly Dictionary<Entity, Gatherer> _gatherers = new Dictionary<Entity, Gatherer>();
        readonly Dictionary<int, float> _woodTaken = new Dictionary<int, float>();   // 숲 칸에서 벤 양 (칸 번호 → 양)

        /// <summary>
        /// 고른 유닛 중 일꾼에게 그 자리의 자원을 캐게 한다 (경제를 시작한 팀만). 그 자리가 숲·산이 아니면 아무것도 안 하고 false.
        /// </summary>
        public bool Gather(IEnumerable<Entity> units, float2 point)
        {
            var cell = Terrain.CellOf(point);
            if (!Terrain.InBounds(cell.x, cell.y) || GatherRules.KindOf(Terrain[cell.x, cell.y]) is not ResourceKind kind) return false;
            bool any = false;
            foreach (var unit in units.Where(IsAlive).ToList())
            {
                if (TypeOf(unit)?.Id != UnitCatalog.Worker.Id || EconomyOf(TeamOf(unit)) == null) continue;
                _gatherers.TryGetValue(unit, out var old);
                var g = new Gatherer { Kind = kind, Cell = cell, Carry = old != null && old.Kind == kind ? old.Carry : 0f, Phase = GatherPhase.ToResource };
                _gatherers[unit] = g;
                OrderGroupMove(new[] { unit }, Terrain.CenterOf(cell.x, cell.y), OrderKind.Move);
                any = true;
            }
            return any;
        }

        /// <summary>그 자리에서 캘 수 있는 자원 (숲 → 나무, 산 → 돌).</summary>
        public ResourceKind? ResourceAt(float2 point)
        {
            var c = Terrain.CellOf(point);
            return Terrain.InBounds(c.x, c.y) ? GatherRules.KindOf(Terrain[c.x, c.y]) : null;
        }

        /// <summary>일꾼이 캐는 자원 (캐지 않으면 null).</summary>
        public ResourceKind? GatheringOf(Entity unit) => _gatherers.TryGetValue(unit, out var g) ? g.Kind : (ResourceKind?)null;

        /// <summary>지금 캐는 중인(자원 칸에 닿아 일하는) 일꾼과 그 자원·칸 가운데를 into 에 채운다 (화면의 나무·돌 부스러기용).</summary>
        public void WorkingGatherers(List<(Entity Unit, ResourceKind Kind, float2 Spot)> into)
        {
            into.Clear();
            foreach (var kv in _gatherers)
                if (kv.Value.Phase == GatherPhase.Working && IsAlive(kv.Key))
                    into.Add((kv.Key, kv.Value.Kind, Terrain.CenterOf(kv.Value.Cell.x, kv.Value.Cell.y)));
        }

        /// <summary>일꾼이 지고 있는 양.</summary>
        public float CarryOf(Entity unit) => _gatherers.TryGetValue(unit, out var g) ? g.Carry : 0f;

        /// <summary>숲 칸에 남은 나무 (숲이 아니면 0).</summary>
        public float WoodLeftAt(int x, int y)
        {
            if (!Terrain.InBounds(x, y) || Terrain[x, y] != TerrainType.Forest) return 0f;
            _woodTaken.TryGetValue(y * Terrain.Width + x, out float taken);
            return GatherRules.WoodPerForestCell - taken;
        }

        /// <summary>팀에서 그 자원을 캐는 일꾼 수.</summary>
        public int GatherersOf(byte team, ResourceKind kind)
            => _gatherers.Count(kv => kv.Value.Kind == kind && IsAlive(kv.Key) && TeamOf(kv.Key) == team);

        void CancelGather(IEnumerable<Entity> units)
        {
            if (_gatherers.Count == 0) return;
            foreach (var u in units) _gatherers.Remove(u);
        }

        /// <summary>가장 가까운, 같은 팀의 완성된 사령부·저장소 (없으면 Null).</summary>
        Entity NearestDrop(byte team, float2 position)
        {
            var best = Entity.Null;
            float bestD = float.MaxValue;
            foreach (var b in AllBuildings())
            {
                if (b.Team != team || !b.Building.Complete) continue;
                if (b.Building.Kind != BuildingKind.CommandCenter && b.Building.Kind != BuildingKind.Storehouse) continue;
                float d = math.distancesq(b.Position, position);
                if (d < bestD)
                {
                    bestD = d;
                    best = b.Entity;
                }
            }
            return best;
        }

        /// <summary>from 에서 radius 안의 가장 가까운, 그 자원을 캘 수 있는 자리 (칸 중심). 없으면 null.</summary>
        public float2? FindResource(ResourceKind kind, float2 from, float radius)
            => NearestResourceCell(kind, from, radius) is int2 c ? Terrain.CenterOf(c.x, c.y) : (float2?)null;

        /// <summary>from 에서 가장 가까운, 그 자원을 캘 수 있는 칸 (radius 안, 기본 <see cref="GatherRules.SearchRadius"/>).</summary>
        int2? NearestResourceCell(ResourceKind kind, float2 from, float radius = GatherRules.SearchRadius)
        {
            var c = Terrain.CellOf(from);
            int r = (int)math.ceil(radius / Terrain.CellSize);
            int2? best = null;
            float bestD = float.MaxValue;
            for (int y = c.y - r; y <= c.y + r; y++)
                for (int x = c.x - r; x <= c.x + r; x++)
                {
                    if (!Terrain.InBounds(x, y) || GatherRules.KindOf(Terrain[x, y]) != kind || Terrain.IsBlocked(x, y)) continue;
                    float d = math.distancesq(Terrain.CenterOf(x, y), from);
                    if (d < bestD && d <= radius * radius)
                    {
                        bestD = d;
                        best = new int2(x, y);
                    }
                }
            return best;
        }

        float2 DropPoint(Entity drop, float2 from)
        {
            var p = PositionOf(drop);
            var toward = math.normalizesafe(from - p, new float2(0f, -1f));
            return p + toward * (BuildingOf(drop).Radius + 1f);
        }

        void UpdateGathering(float elapsed)
        {
            if (_gatherers.Count == 0) return;
            bool terrainChanged = false;
            foreach (var kv in _gatherers.ToList())
            {
                var unit = kv.Key;
                var g = kv.Value;
                if (!IsAlive(unit) || EconomyOf(TeamOf(unit)) is not TeamEconomy economy)
                {
                    _gatherers.Remove(unit);
                    continue;
                }
                byte team = TeamOf(unit);
                var pos = PositionOf(unit);
                bool idle = OrderOf(unit).Kind == OrderKind.None;

                // 캘 칸이 다했으면 근처에서 새로 찾는다
                if (g.Phase != GatherPhase.ToDrop && GatherRules.KindOf(Terrain[g.Cell.x, g.Cell.y]) != g.Kind)
                {
                    if (NearestResourceCell(g.Kind, Terrain.CenterOf(g.Cell.x, g.Cell.y)) is int2 next)
                    {
                        g.Cell = next;
                        g.Phase = GatherPhase.ToResource;
                        OrderGroupMove(new[] { unit }, Terrain.CenterOf(next.x, next.y), OrderKind.Move);
                        continue;
                    }
                    if (g.Carry <= 0f)
                    {
                        _gatherers.Remove(unit);   // 캘 곳이 없으면 그만둔다
                        continue;
                    }
                    g.Phase = GatherPhase.ToDrop;
                    g.Drop = Entity.Null;
                }

                var spot = Terrain.CenterOf(g.Cell.x, g.Cell.y);
                switch (g.Phase)
                {
                    case GatherPhase.ToResource:
                        if (math.distance(pos, spot) <= GatherRules.ArriveDistance)
                        {
                            g.Phase = GatherPhase.Working;
                            StopCore(new[] { unit });
                        }
                        else if (idle) OrderGroupMove(new[] { unit }, spot, OrderKind.Move);   // 밀려나 멈췄으면 다시 간다
                        break;

                    case GatherPhase.Working:
                        if (math.distance(pos, spot) > GatherRules.ArriveDistance * 2f)
                        {
                            g.Phase = GatherPhase.ToResource;
                            break;
                        }
                        float amount = math.min(GatherRules.RateOf(g.Kind) * elapsed, GatherRules.CarryCapacity - g.Carry);
                        if (g.Kind == ResourceKind.Wood)
                        {
                            int index = g.Cell.y * Terrain.Width + g.Cell.x;
                            _woodTaken.TryGetValue(index, out float taken);
                            amount = math.min(amount, GatherRules.WoodPerForestCell - taken);
                            taken += amount;
                            if (taken >= GatherRules.WoodPerForestCell - 1e-4f)
                            {
                                _woodTaken.Remove(index);
                                Terrain[g.Cell.x, g.Cell.y] = TerrainType.Field;   // 다 벤 숲은 들판이 된다
                                terrainChanged = true;
                            }
                            else _woodTaken[index] = taken;
                        }
                        g.Carry += amount;
                        if (g.Carry >= GatherRules.CarryCapacity - 1e-4f)
                        {
                            g.Phase = GatherPhase.ToDrop;
                            g.Drop = Entity.Null;
                        }
                        break;
                }

                if (g.Phase != GatherPhase.ToDrop) continue;
                if (g.Drop == Entity.Null || !IsBuilding(g.Drop) || TeamOf(g.Drop) != team)
                {
                    g.Drop = NearestDrop(team, pos);
                    if (g.Drop == Entity.Null) continue;   // 내려놓을 곳이 없으면 지고 기다린다
                    OrderGroupMove(new[] { unit }, DropPoint(g.Drop, pos), OrderKind.Move);
                    continue;
                }
                if (math.distance(pos, PositionOf(g.Drop)) <= BuildingOf(g.Drop).Radius + GatherRules.ArriveDistance + 0.5f)
                {
                    if (g.Kind == ResourceKind.Wood) economy.Wood += g.Carry;
                    else economy.Stone += g.Carry;
                    g.Carry = 0f;
                    g.Drop = Entity.Null;
                    g.Phase = GatherPhase.ToResource;
                    OrderGroupMove(new[] { unit }, spot, OrderKind.Move);
                }
                else if (idle) OrderGroupMove(new[] { unit }, DropPoint(g.Drop, pos), OrderKind.Move);
            }
            if (terrainChanged) RefreshTerrain();
        }
    }
}
