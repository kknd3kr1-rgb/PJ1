using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 자원·건물 1차 (사용자 결정 2026-12-16, docs/game-design.md 10장):
    /// · 식량만. 팀마다 <see cref="TeamEconomy"/> (경제를 시작한 팀만 — 시작하지 않은 팀은 보급 영향도 없다).
    /// · 건물은 탐색한 곳 어디든 자리를 정하면(비용 선불) 저절로 지어진다. 동시에 짓는 수는 완성된 일꾼 숙소 수 (13-18).
    /// · 밭은 지어 두면 저절로 식량이 쌓이고, 사령부·저장소가 최대 보유량을 정한다.
    /// · 벌목장·채석장은 지어 두면 저절로 나무·돌이 쌓인다. 병영은 전투 병종을 비용을 내고 만든다.
    /// · 보급: 사령부·저장소 반경 밖이고 주둔한 요충지도 아닌 유닛은 식량을 쓴다. 팀 식량이 모자라면 그 유닛들은 굶주려
    ///   이동 속도·공격력이 줄어든다.
    /// · 건물은 공격받는다: 근처에 적 유닛이 없으면 유닛이 적 건물을 노린다 (중장갑, 둔기에 약함). 체력이 0 이 되면 부서진다
    ///   — 대기열은 돌려받지 못하고, 최대 보유량이 줄어 넘치는 식량은 잃는다.
    /// 아직 없는 것: 건물이 길을 막기, 건물 시야, AI 의 건설.
    /// </summary>
    public sealed partial class Battlefield
    {
        readonly Dictionary<byte, TeamEconomy> _economies = new Dictionary<byte, TeamEconomy>();
        readonly Dictionary<Entity, Queue<int>> _trainQueues = new Dictionary<Entity, Queue<int>>();
        EntityQuery _buildingQuery, _supplyQuery, _unitQuery;
        bool _economyQueries;
        int _nextBuildingId;

        /// <summary>완성된 산성마다 목책으로 막은 칸 (증설·파괴 때 푼다).</summary>
        readonly Dictionary<Entity, List<int2>> _walls = new Dictionary<Entity, List<int2>>();

        /// <summary>사령부·병영·저장소마다 바닥으로 막은 칸 (부서지면 푼다).</summary>
        readonly Dictionary<Entity, List<int2>> _footprints = new Dictionary<Entity, List<int2>>();

        /// <summary>산성마다 성문 칸과 지금 성문 상태 (0 = 열림, 주인 팀 + 1 = 닫힘), 점령에 걸린 시간 (초).</summary>
        readonly Dictionary<Entity, List<int2>> _gateCells = new Dictionary<Entity, List<int2>>();
        readonly Dictionary<Entity, byte> _gateState = new Dictionary<Entity, byte>();
        readonly Dictionary<Entity, float> _captureTime = new Dictionary<Entity, float>();

        /// <summary>지금까지 점령된 산성 수 (확인용).</summary>
        public int FortressesCaptured { get; private set; }

        /// <summary>지난 주둔 갱신 때 산성마다 보너스를 받은 유닛 수.</summary>
        readonly Dictionary<Entity, int> _garrisonCounts = new Dictionary<Entity, int>();

        void EnsureEconomyQueries()
        {
            if (_economyQueries) return;
            var em = EntityManager;
            _buildingQuery = em.CreateEntityQuery(typeof(Building), typeof(Position), typeof(Team), typeof(Health));
            _supplyQuery = em.CreateEntityQuery(typeof(Position), typeof(Team), typeof(UnitStrategy), typeof(UnitCore), typeof(Health), typeof(UnitCombat));
            _unitQuery = em.CreateEntityQuery(typeof(Position), typeof(Team), typeof(UnitCore));
            _economyQueries = true;
        }

        /// <summary>팀의 경제를 시작한다 (식량을 주고, 보급 규칙이 적용되기 시작한다).</summary>
        public TeamEconomy StartEconomy(byte team, float food = EconomyRules.StartFood,
                                        float wood = EconomyRules.StartWood, float stone = EconomyRules.StartStone)
        {
            EnsureEconomyQueries();
            var economy = new TeamEconomy(team, food) { Wood = wood, Stone = stone };
            _economies[team] = economy;
            RecomputeCapacity();
            return economy;
        }

        /// <summary>팀의 식량 (경제를 시작하지 않았으면 null).</summary>
        public TeamEconomy EconomyOf(byte team) => _economies.TryGetValue(team, out var e) ? e : null;

        // ── 건물 ──────────────────────────────────────────────

        /// <summary>건물을 바로 만든다 (판 시작 배치용, 비용·자리 확인 없음).</summary>
        public Entity SpawnBuilding(BuildingKind kind, byte team, float2 position, bool complete = true)
        {
            EnsureEconomyQueries();
            var type = BuildingCatalog.Of(kind);
            var em = EntityManager;
            var entity = em.CreateEntity(typeof(Building), typeof(Position), typeof(TickStart), typeof(Team), typeof(Health), typeof(IncomingDamage));
            em.SetComponentData(entity, new Building
            {
                Kind = kind, Progress = complete ? 1f : 0f, Complete = complete, Radius = type.Radius, Level = 1, Training = -1, Id = _nextBuildingId, BuildOrder = _nextBuildingId++,
            });
            em.SetComponentData(entity, new Position { Value = position });
            em.SetComponentData(entity, new TickStart { Value = position });   // 건물은 움직이지 않으니 한 번만
            em.SetComponentData(entity, new Team { Value = team });
            em.SetComponentData(entity, new Health { Value = type.MaxHp });
            RecomputeCapacity();
            if (complete && type.Palisade)
            {
                SetWall(entity, position, type.Radius);
                RefreshTerrain();
            }
            if (complete && kind == BuildingKind.Bridge)
            {
                SetBridgeAt(position, true);
                RefreshTerrain();
            }
            if (type.Solid)   // 자리를 정한 때부터 바닥이 길을 막는다
            {
                var cells = EconomyRules.FootprintCells(Terrain, position, type.Radius);
                BlockCells(cells);
                _footprints[entity] = cells;
                RefreshTerrain();
            }
            return entity;
        }

        /// <summary>이 자리에 이 건물을 세울 수 있는지 (비용은 내지 않음).</summary>
        public PlaceResult CanPlace(byte team, BuildingKind kind, float2 position)
        {
            var economy = EconomyOf(team);
            if (economy == null) return PlaceResult.NoEconomy;
            var type = BuildingCatalog.Of(kind);
            var site = CheckSite(team, type, position, type.Radius, Entity.Null);
            if (site != PlaceResult.Ok) return site;
            if (type.MaxPerTeam > 0 && CountBuildings(team, kind) >= type.MaxPerTeam) return PlaceResult.TooMany;
            if (type.Needs is ResourceKind need && !ResourceNear(need, position, type.Radius + EconomyRules.ResourceReach)) return PlaceResult.NoResourceNear;
            return Afford(economy, type.Cost);
        }

        List<BuildingInfo> _siteBuildings;

        /// <summary>
        /// 자리 찾기 묶음: 끝날 때까지 건물 목록 하나를 함께 쓴다 (후보 자리마다 목록을 새로 만들고 정렬하면 AI 판단 한 번이 수십 ms 까지 튄다).
        /// 안에서는 자리를 확인만 하고 건물을 짓거나 부수지 않는다.
        /// </summary>
        public SiteSearch BeginSiteSearch() => new SiteSearch(this);

        public readonly struct SiteSearch : System.IDisposable
        {
            readonly Battlefield _field;
            readonly bool _outer;

            internal SiteSearch(Battlefield field)
            {
                _field = field;
                _outer = field._siteBuildings == null;   // 안쪽 묶음은 바깥 목록을 그대로 쓴다
                if (_outer) field._siteBuildings = field.AllBuildings();
            }

            public void Dispose()
            {
                if (_outer) _field._siteBuildings = null;
            }
        }

        /// <summary>팀의 이 종류 건물 수 (짓는 중 포함, completeOnly 면 완성된 것만).</summary>
        public int CountBuildings(byte team, BuildingKind kind, bool completeOnly = false)
        {
            int n = 0;
            foreach (var b in _siteBuildings ?? AllBuildings())
                if (b.Team == team && b.Building.Kind == kind && (b.Building.Complete || !completeOnly)) n++;
            return n;
        }

        /// <summary>팀이 동시에 지을 수 있는 건물 수 (13-18).</summary>
        public int BuildSlotsOf(byte team) => EconomyRules.BuildSlots(CountBuildings(team, BuildingKind.Lodge, completeOnly: true));

        /// <summary>지금 지어지는 중인 건물 (팀마다 정한 순서대로 동시 건설 수만큼). 나머지 미완성 건물은 차례를 기다린다.</summary>
        static HashSet<Entity> ActiveSites(List<BuildingInfo> buildings)
        {
            var active = new HashSet<Entity>();
            var used = new int[256];
            var orders = new HashSet<(byte, int)>();   // 같은 순서 번호(한 다리의 칸들)는 공사 하나: 한 칸씩
            foreach (var b in buildings.Where(b => !b.Building.Complete || b.Building.Upgrading).OrderBy(b => b.Building.BuildOrder))
            {
                if (!orders.Add((b.Team, b.Building.BuildOrder))) continue;
                int lodges = buildings.Count(o => o.Team == b.Team && o.Building.Kind == BuildingKind.Lodge && o.Building.Complete);
                if (used[b.Team] >= EconomyRules.BuildSlots(lodges)) continue;
                used[b.Team]++;
                active.Add(b.Entity);
            }
            return active;
        }

        /// <summary>짓기·증설이 지금 진행되는지 (false 면 앞 건물이 끝나기를 기다리는 중이거나 지을 것이 없음).</summary>
        public bool IsBeingBuilt(Entity building) => ActiveSites(AllBuildings()).Contains(building);

        /// <summary>팀의 초당 인컴 (완성된 밭·벌목장·채석장의 합, 보유 한도는 보지 않음).</summary>
        public Cost IncomeOf(byte team)
        {
            float food = 0f, wood = 0f, stone = 0f;
            var buildings = AllBuildings();
            var forts = buildings.Where(f => f.Building.Kind == BuildingKind.PlainFort && f.Building.Complete).ToList();
            foreach (var b in buildings)
            {
                if (b.Team != team || !b.Building.Complete) continue;
                var type = BuildingCatalog.Of(b.Building.Kind);
                food += type.FoodPerSecond * (type.FoodPerSecond > 0f && InPlainFort(b, forts) ? EconomyRules.PlainFortFarmBonus : 1f);
                wood += type.WoodPerSecond;
                stone += type.StonePerSecond;
            }
            return new Cost(food, wood, stone);
        }

        /// <summary>비용이 모자라면 모자란 자원의 결과 (식량 → 나무 → 돌), 아니면 Ok.</summary>
        static PlaceResult Afford(TeamEconomy economy, Cost cost) => economy.Lacks(cost) switch
        {
            Shortage.Food => PlaceResult.NotEnoughFood,
            Shortage.Wood => PlaceResult.NotEnoughWood,
            Shortage.Stone => PlaceResult.NotEnoughStone,
            _ => PlaceResult.Ok,
        };

        /// <summary>
        /// 반경 radius 의 자리가 지형·탐색·겹침 조건에 맞는지 (식량은 보지 않음). ignore 는 겹침에서 뺄 건물 (증설하는 자기 자신).
        /// </summary>
        PlaceResult CheckSite(byte team, BuildingType type, float2 position, float radius, Entity ignore)
        {
            if (type.AllowsInside) return CheckFortSite(team, type, position, radius, ignore);
            // 자리(원)가 덮는 칸이 모두 맵 안·지을 수 있는 지형·탐색한 곳이어야 한다
            var vision = VisionOf(team);
            var c0 = Terrain.CellOf(position - radius);
            var c1 = Terrain.CellOf(position + radius);
            bool unexplored = false;
            var centerCell = Terrain.CellOf(position);
            for (int y = c0.y; y <= c1.y; y++)
                for (int x = c0.x; x <= c1.x; x++)
                {
                    var center = Terrain.CenterOf(x, y);
                    var nearest = math.clamp(position, center - Terrain.CellSize / 2f, center + Terrain.CellSize / 2f);
                    if (math.distance(nearest, position) > radius) continue;   // 원에 닿지 않는 칸
                    if (!Terrain.InBounds(x, y)) return PlaceResult.BadTerrain;
                    if (type.MinMountainLevel > 0)
                    {
                        bool isCenter = x == centerCell.x && y == centerCell.y;
                        if (!EconomyRules.MountainBuildable(Terrain.MountainLevelAt(x, y), type.MinMountainLevel, isCenter))
                            return isCenter || Terrain[x, y] == TerrainType.Mountain ? PlaceResult.NotHighEnough : PlaceResult.BadTerrain;
                    }
                    else if (!EconomyRules.Buildable(Terrain[x, y])) return PlaceResult.BadTerrain;
                    if (vision.At(x, y) == Visibility.Unexplored) unexplored = true;
                }
            if (unexplored) return PlaceResult.Unexplored;

            return CheckOverlap(type, position, radius, ignore);
        }

        /// <summary>
        /// 평야 성채 자리: 한가운데 칸과 목책 둘레 칸이 모두 맵 안·들판·길·계곡·탐색한 곳 (안쪽 땅은 보지 않는다 — 밭이 있어도 됨),
        /// 다른 건물은 목책 둘레와 겹치지 않고 통째로 안이나 밖.
        /// </summary>
        PlaceResult CheckFortSite(byte team, BuildingType type, float2 position, float radius, Entity ignore)
        {
            float reach = radius + Terrain.CellSize * EconomyRules.PalisadeHalfThickness;
            var lo = Terrain.CellOf(position - reach);
            var hi = Terrain.CellOf(position + reach);
            if (!Terrain.InBounds(lo.x, lo.y) || !Terrain.InBounds(hi.x, hi.y)) return PlaceResult.BadTerrain;
            var vision = VisionOf(team);
            var cells = EconomyRules.RingBandCells(Terrain, position, radius);
            cells.Add(Terrain.CellOf(position));
            bool unexplored = false;
            foreach (var c in cells)
            {
                if (!EconomyRules.Buildable(Terrain[c.x, c.y])) return PlaceResult.BadTerrain;
                if (vision.At(c.x, c.y) == Visibility.Unexplored) unexplored = true;
            }
            if (unexplored) return PlaceResult.Unexplored;
            return CheckOverlap(type, position, radius, ignore);
        }

        /// <summary>
        /// 다른 건물과 겹치는지. 보통은 두 원이 1m 안으로 붙으면 겹침. 한쪽이 안에 건물을 둘 수 있는 성(평야 성채)이고
        /// 다른 쪽이 성이 아니면, 목책 둘레에 닿을 때만 겹침 (<see cref="EconomyRules.OverlapsFort"/>).
        /// </summary>
        PlaceResult CheckOverlap(BuildingType type, float2 position, float radius, Entity ignore)
        {
            bool newIsFort = EconomyRules.IsFort(type.Kind);
            foreach (var b in _siteBuildings ?? AllBuildings())
            {
                if (b.Entity == ignore) continue;
                var other = BuildingCatalog.Of(b.Building.Kind);
                bool otherIsFort = EconomyRules.IsFort(other.Kind);
                bool overlap;
                if (other.AllowsInside && !newIsFort)
                    overlap = EconomyRules.OverlapsFort(b.Position, math.max(b.Building.Radius, UpgradingRadius(b.Building)), position, radius, Terrain.CellSize);
                else if (type.AllowsInside && !otherIsFort)
                    overlap = EconomyRules.OverlapsFort(position, radius, b.Position, b.Building.Radius, Terrain.CellSize);
                else
                    overlap = math.distance(b.Position, position) < b.Building.Radius + radius + 1f;
                if (overlap) return PlaceResult.Overlap;
            }
            return PlaceResult.Ok;
        }

        /// <summary>증설 중인 성은 다 지으면 넓어질 반경 (아니면 0). 그 둘레에도 새 건물이 걸리지 않게.</summary>
        static float UpgradingRadius(in Building b) => b.Upgrading ? EconomyRules.FortRadius(b.Kind, b.Level + 1) : 0f;

        /// <summary>
        /// 산성을 한 단계 키울 수 있는지: 완성된 산성, 증설 중이 아님, 최고 단계 아님,
        /// 넓어진 목책 둘레도 산 위·탐색한 곳·다른 건물과 안 겹침 (산이 작으면 못 키운다), 증설 식량.
        /// </summary>
        public PlaceResult CanUpgrade(Entity building)
        {
            if (!IsBuilding(building)) return PlaceResult.NothingToBuild;
            var b = BuildingOf(building);
            byte team = TeamOf(building);
            var economy = EconomyOf(team);
            if (economy == null) return PlaceResult.NoEconomy;
            if (!EconomyRules.IsFort(b.Kind) || !b.Complete || b.Upgrading || b.Level >= EconomyRules.MaxFortressLevel) return PlaceResult.NothingToBuild;
            var next = EconomyRules.Fortress(b.Level + 1);
            var site = CheckSite(team, BuildingCatalog.Of(b.Kind), PositionOf(building), EconomyRules.FortRadius(b.Kind, b.Level + 1), building);
            if (site != PlaceResult.Ok) return site;
            return Afford(economy, next.UpgradeCost);
        }

        /// <summary>산성 증설을 시작한다: 비용을 내고, 차례가 되면 저절로 진행된다 (동시 건설 수에 든다). 그동안은 지금 단계로 지킨다.</summary>
        public PlaceResult Upgrade(Entity building)
        {
            var result = CanUpgrade(building);
            if (result != PlaceResult.Ok) return result;
            var b = BuildingOf(building);
            EconomyOf(TeamOf(building)).Pay(EconomyRules.Fortress(b.Level + 1).UpgradeCost);
            b.Upgrading = true;
            b.BuildOrder = _nextBuildingId++;
            b.Progress = 0f;
            EntityManager.SetComponentData(building, b);
            Changed();
            return PlaceResult.Ok;
        }

        /// <summary>산성 성문이 열려 있는지 (방어 병력이 없으면 열려 누구나 드나든다).</summary>
        public bool GateOpen(Entity building) => _gateState.TryGetValue(building, out var s) && s == 0;

        /// <summary>산성 점령 진행 0~1 (방어 병력 없이 적이 목책 안에 있는 동안 오른다).</summary>
        public float CaptureProgress(Entity building)
            => _captureTime.TryGetValue(building, out var t) ? math.saturate(t / EconomyRules.CaptureSeconds) : 0f;

        /// <summary>지난 주둔 갱신 때 이 산성의 목책 안 보너스를 받은 유닛 수.</summary>
        public int GarrisonCount(Entity building) => _garrisonCounts.TryGetValue(building, out var n) ? n : 0;

        /// <summary>목책 칸을 막는다 (이미 막은 것은 먼저 푼다). 막힌 칸에 서 있던 유닛은 가장 가까운 지나갈 수 있는 칸으로 옮긴다.</summary>
        void SetWall(Entity building, float2 position, float radius)
        {
            ClearWall(building);
            var cells = EconomyRules.PalisadeCells(Terrain, position, radius);
            _walls[building] = cells;
            _gateCells[building] = EconomyRules.GateCells(Terrain, position, radius);
            _gateState.Remove(building);
            SetGate(building, (byte)(TeamOf(building) + 1));   // 처음엔 닫고, 주둔 갱신에서 방어 병력이 없으면 연다
            BlockCells(cells);
        }

        /// <summary>칸을 막는다. 막힌 칸에 서 있던 유닛은 가장 가까운 지나갈 수 있는 칸으로 옮긴다 (지형 사본은 부른 쪽이 다시 만든다).</summary>
        void BlockCells(List<int2> cells)
        {
            foreach (var c in cells) Terrain.Block(c.x, c.y, true);
            var blocked = new HashSet<int2>(cells);
            var em = EntityManager;
            using var units = _unitQuery.ToEntityArray(Allocator.Temp);
            using var positions = _unitQuery.ToComponentDataArray<Position>(Allocator.Temp);
            for (int i = 0; i < units.Length; i++)
            {
                if (!blocked.Contains(Terrain.CellOf(positions[i].Value))) continue;
                var p = Terrain.NearestPassable(positions[i].Value);
                em.SetComponentData(units[i], new Position { Value = p });
                if (em.HasComponent<TickStart>(units[i])) em.SetComponentData(units[i], new TickStart { Value = p });
            }
        }

        /// <summary>건물 바닥이 막은 칸을 푼다. 푼 것이 있으면 true (지형을 다시 읽어야 함).</summary>
        bool ClearFootprint(Entity building)
        {
            if (!_footprints.Remove(building, out var cells)) return false;
            foreach (var c in cells) Terrain.Block(c.x, c.y, false);
            return true;
        }

        /// <summary>목책 칸을 푼다. 푼 것이 있으면 true (지형을 다시 읽어야 함).</summary>
        bool ClearWall(Entity building)
        {
            if (!_walls.Remove(building, out var cells)) return false;
            foreach (var c in cells) Terrain.Block(c.x, c.y, false);
            SetGate(building, 0);
            _gateCells.Remove(building);
            _gateState.Remove(building);
            _captureTime.Remove(building);
            return true;
        }

        /// <summary>성문 칸 상태를 바꾼다 (0 = 열림, 팀 + 1 = 그 팀만). 바뀌었으면 true (지형 사본을 다시 만들어야 함).</summary>
        bool SetGate(Entity building, byte state)
        {
            if (!_gateCells.TryGetValue(building, out var cells)) return false;
            if (_gateState.TryGetValue(building, out var old) && old == state) return false;
            foreach (var c in cells) Terrain.SetGate(c.x, c.y, state);
            _gateState[building] = state;
            return true;
        }

        /// <summary>점령에 셀 수 있는 팀 번호 상한 (팀은 최대 4).</summary>
        internal const int MaxCaptureTeams = 8;

        /// <summary>
        /// 주둔 갱신마다: 산성 목책 안에 방어 병력(주인 팀 유닛)이 있으면 성문을 주인 팀만 지나게 닫고, 없으면 연다.
        /// 방어 병력이 없고 적이 안에 있으면 점령 시간이 쌓이고, <see cref="EconomyRules.CaptureSeconds"/> 가 되면
        /// 안에 가장 많은 적 팀이 산성을 차지한다. defenders[k] = 산성 k 안 주인 팀 유닛 수, invaders[k * MaxCaptureTeams + 팀] = 다른 팀 유닛 수.
        /// </summary>
        internal void UpdateFortressControl(List<GarrisonInfo> garrisons, int[] defenders, int[] invaders, float elapsed)
        {
            bool changed = false;
            for (int k = 0; k < garrisons.Count; k++)
            {
                var g = garrisons[k];
                changed |= SetGate(g.Entity, defenders[k] > 0 ? (byte)(g.Team + 1) : (byte)0);

                int best = -1, bestCount = 0;
                for (int t = 0; t < MaxCaptureTeams; t++)
                    if (invaders[k * MaxCaptureTeams + t] > bestCount)
                    {
                        best = t;
                        bestCount = invaders[k * MaxCaptureTeams + t];
                    }
                if (defenders[k] > 0 || best < 0)
                {
                    _captureTime.Remove(g.Entity);
                    continue;
                }
                float time = (_captureTime.TryGetValue(g.Entity, out var t0) ? t0 : 0f) + elapsed;
                if (time < EconomyRules.CaptureSeconds)
                {
                    _captureTime[g.Entity] = time;
                    continue;
                }
                Capture(g.Entity, g.Team, (byte)best);
                changed = true;
            }
            if (changed) RefreshTerrain();
        }

        /// <summary>산성을 다른 팀이 차지한다: 팀이 바뀌고 성문은 새 주인만 지나게 닫히며, 옛 주인은 보유량을 잃는다 (넘치는 식량도).</summary>
        void Capture(Entity building, byte oldTeam, byte newTeam)
        {
            EntityManager.SetComponentData(building, new Team { Value = newTeam });
            _captureTime.Remove(building);
            SetGate(building, (byte)(newTeam + 1));
            FortressesCaptured++;
            RecomputeCapacity();
            if (_economies.TryGetValue(oldTeam, out var e) && e.Food > e.Capacity) e.Food = e.Capacity;
            Changed();
        }

        /// <summary>건물 자리를 정한다: 비용을 내고 짓기 시작 전 상태의 건물을 놓는다. 동시 건설 수 안이면 바로, 아니면 차례가 되면 지어진다.</summary>
        public PlaceResult PlaceBuilding(byte team, BuildingKind kind, float2 position, out Entity building)
        {
            building = Entity.Null;
            var result = CanPlace(team, kind, position);
            if (result != PlaceResult.Ok) return result;
            EconomyOf(team).Pay(BuildingCatalog.Of(kind).Cost);
            building = SpawnBuilding(kind, team, position, complete: false);
            return PlaceResult.Ok;
        }

        public bool IsBuilding(Entity entity) => EntityManager.Exists(entity) && EntityManager.HasComponent<Building>(entity);

        /// <summary>지금까지 부서진 건물 수 (확인용).</summary>
        public int BuildingsDestroyed { get; private set; }

        readonly List<DestroyedBuilding> _destroyedThisTick = new List<DestroyedBuilding>();

        /// <summary>
        /// 이번 틱에 부서져 지워진 건물 (위치·종류·팀·반경·완성 여부, 건물 Id 순). 화면의 잔해 표시용 읽기 전용, 다음 틱 시작에 비운다.
        /// <see cref="Ticked"/> 이벤트 때 채워져 있다.
        /// </summary>
        public IReadOnlyList<DestroyedBuilding> DestroyedBuildingsThisTick => _destroyedThisTick;

        /// <summary>체력이 0 이하인 건물을 없앤다 (틱마다, 건물이 있을 때만).</summary>
        void RemoveDestroyedBuildings()
        {
            if (_buildingQuery.IsEmpty) return;
            using (var hp = _buildingQuery.ToComponentDataArray<Health>(Allocator.Temp))
            {
                bool any = false;   // 부서진 건물이 없으면 나머지 배열·HashSet 을 만들지 않는다 (틱마다 불림)
                for (int i = 0; i < hp.Length && !any; i++) any = hp[i].Value <= 0f;
                if (!any) return;
            }
            using var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            using var healths = _buildingQuery.ToComponentDataArray<Health>(Allocator.Temp);
            using var buildings = _buildingQuery.ToComponentDataArray<Building>(Allocator.Temp);
            using var teams = _buildingQuery.ToComponentDataArray<Team>(Allocator.Temp);
            bool removed = false;
            var lostCapacity = new HashSet<byte>();
            bool wallsRemoved = false;
            for (int i = 0; i < entities.Length; i++)
            {
                if (healths[i].Value > 0f) continue;
                _destroyedThisTick.Add(new DestroyedBuilding
                {
                    Entity = entities[i], Id = buildings[i].Id, Kind = buildings[i].Kind, Team = teams[i].Value,
                    Position = EntityManager.GetComponentData<Position>(entities[i]).Value, Radius = buildings[i].Radius,
                    Complete = buildings[i].Complete, Level = buildings[i].Level,
                });
                if (buildings[i].Complete && EconomyRules.CapacityOf(buildings[i]) > 0f) lostCapacity.Add(teams[i].Value);
                wallsRemoved |= ClearWall(entities[i]);
                wallsRemoved |= ClearFootprint(entities[i]);
                if (buildings[i].Kind == BuildingKind.Bridge && buildings[i].Complete)
                {
                    SetBridgeAt(EntityManager.GetComponentData<Position>(entities[i]).Value, false);
                    wallsRemoved = true;
                }
                _garrisonCounts.Remove(entities[i]);
                _trainQueues.Remove(entities[i]);   // 대기열 비용은 돌려주지 않는다
                EntityManager.DestroyEntity(entities[i]);
                BuildingsDestroyed++;
                removed = true;
            }
            if (!removed) return;
            _destroyedThisTick.Sort((a, b) => a.Id.CompareTo(b.Id));
            if (wallsRemoved) RefreshTerrain();
            RecomputeCapacity();
            foreach (var e in _economies.Values)
                if (lostCapacity.Contains(e.Team) && e.Food > e.Capacity) e.Food = e.Capacity;   // 사령부·저장소가 부서지면 넘치는 식량을 잃는다
            Changed();
        }

        public Building BuildingOf(Entity building) => EntityManager.GetComponentData<Building>(building);

        /// <summary>모든 팀의 건물 (만든 순서).</summary>
        public List<Entity> AllBuildingEntities() => AllBuildings().Select(b => b.Entity).ToList();

        /// <summary>유닛·건물의 팀.</summary>
        public byte TeamOf(Entity entity) => EntityManager.GetComponentData<Team>(entity).Value;

        /// <summary>팀의 건물 (만든 순서).</summary>
        public List<Entity> BuildingsOf(byte team) => AllBuildings().Where(b => b.Team == team).Select(b => b.Entity).ToList();

        /// <summary>건물의 훈련 대기열 길이 (훈련 중인 것 포함).</summary>
        public int QueueLength(Entity building)
        {
            if (!IsBuilding(building)) return 0;
            int queued = _trainQueues.TryGetValue(building, out var q) ? q.Count : 0;
            return queued + (BuildingOf(building).Training >= 0 ? 1 : 0);
        }

        /// <summary>건물에서 병력을 만든다 (비용 선불, 대기열 순서대로 훈련). 전투 병종은 한 번에 <see cref="EconomyRules.BatchCount"/> 기 묶음.</summary>
        public TrainResult Train(Entity building, UnitType type)
        {
            if (!IsBuilding(building)) return TrainResult.NotABuilding;
            var b = BuildingOf(building);
            if (!b.Complete) return TrainResult.NotComplete;
            if (!BuildingCatalog.Of(b.Kind).CanTrain(type)) return TrainResult.WrongBuilding;
            if (QueueLength(building) >= EconomyRules.MaxQueue) return TrainResult.QueueFull;
            var economy = EconomyOf(EntityManager.GetComponentData<Team>(building).Value);
            var cost = EconomyRules.BatchPrice(type);
            if (economy == null) return TrainResult.NotEnoughFood;
            if (type.Stats.IsScout && !HasSpecialRoom(TeamOf(building), type.Id, type.Id)) return TrainResult.SpecialFull;
            switch (economy.Lacks(cost))
            {
                case Shortage.Food: return TrainResult.NotEnoughFood;
                case Shortage.Wood: return TrainResult.NotEnoughWood;
                case Shortage.Stone: return TrainResult.NotEnoughStone;
            }
            economy.Pay(cost);
            if (!_trainQueues.TryGetValue(building, out var queue)) _trainQueues[building] = queue = new Queue<int>();
            queue.Enqueue(type.Id);
            return TrainResult.Ok;
        }

        struct BuildingInfo
        {
            public Entity Entity;
            public Building Building;
            public float2 Position;
            public byte Team;
        }

        List<BuildingInfo> AllBuildings()
        {
            EnsureEconomyQueries();
            using var entities = _buildingQuery.ToEntityArray(Allocator.Temp);
            using var buildings = _buildingQuery.ToComponentDataArray<Building>(Allocator.Temp);
            using var positions = _buildingQuery.ToComponentDataArray<Position>(Allocator.Temp);
            using var teams = _buildingQuery.ToComponentDataArray<Team>(Allocator.Temp);
            var list = new List<BuildingInfo>(entities.Length);
            for (int i = 0; i < entities.Length; i++)
                list.Add(new BuildingInfo { Entity = entities[i], Building = buildings[i], Position = positions[i].Value, Team = teams[i].Value });
            list.Sort((a, b) => a.Building.Id.CompareTo(b.Building.Id));
            return list;
        }

        /// <summary>건물 시야 출처 (팀 시야 계산용, 건물이 없으면 빈 배열).</summary>
        NativeArray<SightSource> BuildingSightSources()
        {
            if (!_economyQueries || _buildingQuery.IsEmpty) return new NativeArray<SightSource>(0, Allocator.TempJob);
            var list = AllBuildings();
            var sources = new NativeArray<SightSource>(list.Count, Allocator.TempJob);
            for (int i = 0; i < list.Count; i++)
                sources[i] = new SightSource
                {
                    Position = list[i].Position, Team = list[i].Team,
                    Sight = list[i].Building.Complete ? BuildingCatalog.Of(list[i].Building.Kind).Sight : EconomyRules.UnfinishedSight,
                };
            return sources;
        }

        /// <summary>완성된 산성처럼 반경 안 같은 팀 유닛의 받는 피해를 줄이는 건물 (목책 안).</summary>
        internal struct GarrisonInfo
        {
            public Entity Entity;
            public int Garrison;
            public float2 Position;
            public float Radius;
            public byte Team;
            public float DamageTaken;
        }

        internal List<GarrisonInfo> GarrisonBuildings()
        {
            var list = new List<GarrisonInfo>();
            if (!_economyQueries || _buildingQuery.IsEmpty) return list;
            foreach (var b in AllBuildings())
            {
                var type = BuildingCatalog.Of(b.Building.Kind);
                if (b.Building.Complete && type.GarrisonDamageTaken < 1f)
                    list.Add(new GarrisonInfo
                    {
                        Entity = b.Entity, Garrison = EconomyRules.GarrisonOf(b.Building),
                        Position = b.Position, Radius = b.Building.Radius, Team = b.Team, DamageTaken = type.GarrisonDamageTaken,
                    });
            }
            return list;
        }

        bool HasGarrisonBuilding() => GarrisonBuildings().Count > 0;

        void RecomputeCapacity()
        {
            foreach (var e in _economies.Values) e.Capacity = 0f;
            foreach (var b in AllBuildings())
                if (b.Building.Complete && _economies.TryGetValue(b.Team, out var e))
                    e.Capacity += EconomyRules.CapacityOf(b.Building);
        }

        // ── 진행 ──────────────────────────────────────────────

        /// <summary>틱마다 부른다: 건설·생산·훈련은 <see cref="EconomyRules.UpdateIntervalTicks"/>, 보급은 <see cref="EconomyRules.SupplyIntervalTicks"/> 마다.</summary>
        void UpdateEconomy()
        {
            if (!_economyQueries) return;   // 경제도 건물도 없는 판
            RemoveDestroyedBuildings();
            if (TickNumber % EconomyRules.UpdateIntervalTicks == 0)
            {
                UpdateBuildings(SimTime.TickSeconds * EconomyRules.UpdateIntervalTicks);
                UpdateRoads(SimTime.TickSeconds * EconomyRules.UpdateIntervalTicks);
            }
            if (TickNumber % EconomyRules.SupplyIntervalTicks == SallyPhase) UpdateSallies();   // 투석기를 잡으러 나간 병력 돌려보내기
            // 부대 정리·정찰 팀 정리·보급 판정은 같은 0.5초 주기지만 서로 다른 틱에 돌려 한 틱에 몰려 튀지 않게 한다
            // (테스트 세션 측정 2026-12-23: 한 틱에 모으면 4팀×2,000기에서 +4.3~5.9ms). 다른 주기 일(경제 0·6·12·18·24, 시야 1·11·21,
            // 주둔 2, 부대 앞 4, 승패 5)과도 겹치지 않는 위상.
            if (_economies.Count > 0)
            {
                int phase = TickNumber % EconomyRules.SupplyIntervalTicks;
                if (phase == EconomyRules.SquadPhase) UpdateSquads();
                else if (phase == EconomyRules.ScoutTeamPhase) UpdateScoutTeams();
                else if (phase == SupplyCartRules.Phase) UpdateSupplyCarts(SimTime.TickSeconds * SupplyCartRules.IntervalTicks);
                else if (phase == EconomyRules.SupplyPhase) UpdateSupply(SimTime.TickSeconds * EconomyRules.SupplyIntervalTicks);
            }
        }

        void UpdateBuildings(float elapsed)
        {
            var buildings = AllBuildings();
            if (buildings.Count == 0) return;
            var em = EntityManager;

            var active = ActiveSites(buildings);

            bool completed = false, bridged = false;
            var walled = new List<BuildingInfo>();
            // 완성된 평야 성채 (목책 안 밭 생산 +50%)
            var plainForts = buildings.Where(f => f.Building.Kind == BuildingKind.PlainFort && f.Building.Complete).ToList();
            foreach (var info in buildings)
            {
                var b = info.Building;
                var type = BuildingCatalog.Of(b.Kind);
                var economy = EconomyOf(info.Team);
                if (!b.Complete)
                {
                    if (!active.Contains(info.Entity)) continue;   // 차례를 기다린다
                    b.Progress = math.min(1f, b.Progress + elapsed / type.BuildSeconds);
                    if (b.Progress >= 1f)
                    {
                        b.Complete = true;
                        CountBuilt(info.Team);   // 결과 화면 통계 (13-19, 코딩 세션)
                        completed = true;
                        if (type.Palisade) walled.Add(info);
                        if (b.Kind == BuildingKind.Bridge) { SetBridgeAt(info.Position, true); bridged = true; }
                    }
                }
                else if (b.Upgrading)
                {
                    // 산성 증설: 짓기와 같이 차례가 되면 진행, 다 되면 단계·반경이 오르고 목책을 넓게 다시 친다
                    if (active.Contains(info.Entity))
                    {
                        b.Progress = math.min(1f, b.Progress + elapsed / EconomyRules.UpgradeSecondsOf(b.Kind, b.Level + 1));
                        if (b.Progress >= 1f)
                        {
                            b.Level++;
                            b.Radius = EconomyRules.FortRadius(b.Kind, b.Level);
                            b.Upgrading = false;
                            completed = true;
                            walled.Add(new BuildingInfo { Entity = info.Entity, Position = info.Position, Team = info.Team, Building = b });
                        }
                    }
                }
                if (info.Building.Complete && economy != null)   // 이번에 막 완성된 건물은 다음 갱신부터 생산·훈련
                {
                    if (type.FoodPerSecond > 0f)
                    {
                        float rate = type.FoodPerSecond * (InPlainFort(info, plainForts) ? EconomyRules.PlainFortFarmBonus : 1f) * FoodBonusOf(info.Team);   // 매우 어려움 AI 만 1 이 아님
                        float add = math.min(rate * elapsed, math.max(0f, economy.Capacity - economy.Food));
                        economy.Food += add;
                        economy.Produced += add;
                    }
                    economy.Wood += type.WoodPerSecond * elapsed;
                    economy.Stone += type.StonePerSecond * elapsed;
                    AddGathered(info.Team, type.WoodPerSecond * elapsed, type.StonePerSecond * elapsed);   // 결과 화면 통계 (13-19, 코딩 세션)
                    Train(info, ref b, elapsed);
                }
                em.SetComponentData(info.Entity, b);
            }
            if (bridged) RefreshTerrain();
            if (completed) RecomputeCapacity();
            if (walled.Count > 0)
            {
                foreach (var w in walled) SetWall(w.Entity, w.Position, w.Building.Radius);
                RefreshTerrain();
            }
            Changed();
        }

        static bool InPlainFort(in BuildingInfo farm, List<BuildingInfo> forts)
        {
            foreach (var f in forts)
                if (f.Team == farm.Team && math.distance(f.Position, farm.Position) <= f.Building.Radius) return true;
            return false;
        }

        /// <summary>완성된 우리 평야 성채 목책 안에 있는 밭인지 (생산 +50%).</summary>
        public bool FarmInPlainFort(Entity farm)
        {
            if (!IsBuilding(farm) || BuildingOf(farm).Kind != BuildingKind.Farm) return false;
            var info = new BuildingInfo { Entity = farm, Position = PositionOf(farm), Team = TeamOf(farm), Building = BuildingOf(farm) };
            return InPlainFort(info, AllBuildings().Where(f => f.Building.Kind == BuildingKind.PlainFort && f.Building.Complete).ToList());
        }

        /// <summary>대기열 맨 앞 병력을 훈련하고, 시간이 차면 건물 앞에 만든다.</summary>
        void Train(in BuildingInfo info, ref Building b, float elapsed)
        {
            if (b.Training < 0)
            {
                if (!_trainQueues.TryGetValue(info.Entity, out var queue) || queue.Count == 0) return;
                b.Training = queue.Dequeue();
                b.TrainElapsed = 0f;
            }
            b.TrainElapsed += elapsed;
            if (b.TrainElapsed < QueuedSeconds(info.Team, b.Training)) return;
            if (IsResearch(b.Training))
            {
                if (IsTroopResearch(b.Training)) CompleteTroopResearch(info.Team, (FormationRole)(b.Training - TroopResearchId));   // 병영 연구 (13-6 B)
                else ScoutsOf(info.Team).TrainingLevel++;   // 정찰 훈련: 팀당 인원 상한이 오른다 (진영 전체, 사령부가 부서져도 남음)
                b.Training = -1;
                b.TrainElapsed = 0f;
                return;
            }
            if (SiegeRules.IsQueued(b.Training))
            {
                SpawnSiege(SiegeRules.KindOfQueue(b.Training), info.Team, info.Position + new float2(0f, -(b.Radius + 2f)), new float2(0f, -1f));
                b.Training = -1;
                b.TrainElapsed = 0f;
                return;
            }
            var type = UnitCatalog.All[b.Training];
            int count = EconomyRules.BatchCount(type);   // 묶음 생산: 문 앞에 옆으로 나란히
            for (int k = 0; k < count; k++)
            {
                var at = info.Position + new float2((k - (count - 1) * 0.5f) * 1.2f, -(b.Radius + 2f));
                var trained = Spawn(type, info.Team, at, new float2(0f, -1f));
                if (_economies.TryGetValue(info.Team, out var owner)) owner.UnitsTrained++;
                EnlistNewUnit(trained, info.Entity);   // 부대에 자동 편입해 그 부대로 뛰어간다 (부대 단위 운용)
            }
            b.Training = -1;
            b.TrainElapsed = 0f;
        }

        /// <summary>
        /// 보급망 (사용자 결정 2026-12-22, docs/game-design.md 13-2 B): 팀마다 완성된 사령부·저장소·성 중 보급 반경이 겹쳐
        /// 사령부까지 이어진 것만 보급원 (<see cref="EconomyRules.SupplyNetwork"/>). 가운데 건물을 부수면 그 너머가 끊긴다.
        /// 건물이 팀당 수십 개라 보급 판정 때마다 다시 계산해도 싸다.
        /// </summary>
        Dictionary<byte, List<(float2 Position, float Radius)>> SupplySources()
        {
            var nodes = new Dictionary<byte, List<(float2 Position, float Radius, bool Root)>>();
            foreach (var b in AllBuildings())
            {
                if (!b.Building.Complete) continue;
                float radius = EconomyRules.SupplyRadiusOf(b.Building.Kind, b.Building.Level);
                if (radius <= 0f) continue;
                if (!nodes.TryGetValue(b.Team, out var list)) nodes[b.Team] = list = new List<(float2, float, bool)>();
                list.Add((b.Position, radius, b.Building.Kind == BuildingKind.CommandCenter));
            }
            var sources = new Dictionary<byte, List<(float2 Position, float Radius)>>();
            foreach (var kv in nodes)
            {
                var linked = EconomyRules.SupplyNetwork(kv.Value);
                var list = new List<(float2 Position, float Radius)>();
                for (int i = 0; i < linked.Length; i++)
                    if (linked[i]) list.Add((kv.Value[i].Position, kv.Value[i].Radius));
                sources[kv.Key] = list;
            }
            return sources;
        }

        /// <summary>팀의 보급원 (사령부까지 이어진 보급망의 건물 위치·보급 반경). 화면·확인용.</summary>
        public IReadOnlyList<(float2 Position, float Radius)> SupplySourcesOf(byte team)
            => SupplySources().TryGetValue(team, out var list) ? list : new List<(float2 Position, float Radius)>();

        /// <summary>
        /// 보급 판정 (<see cref="EconomyRules.SupplyIntervalTicks"/> 마다):
        /// · 부대에 든 유닛: 보급 범위(사령부까지 이어진 보급망의 사령부·저장소·성, 주둔한 요충지) 밖이면 부대 식량을 쓰고, 부대 식량이 떨어지면 굶주린다.
        ///   부대원 절반 이상이 보급 범위 안이면 팀 식량으로, 자기 산성 목책 밖 <see cref="SquadRules.FortressReach"/> 안이면 산성 창고로 부대 식량을 채운다.
        /// · 부대 밖 유닛(특수 병종·미지정): 전처럼 보급 범위 밖이면 팀 식량을 쓰고, 팀 식량이 떨어지면 굶주린다.
        /// · 산성 창고는 포위(목책 밖 <see cref="SquadRules.SiegeReach"/> 안에 적)되지 않았으면 팀 식량에서 조금씩 채운다.
        /// </summary>
        void UpdateSupply(float elapsed)
        {
            var forts = new List<BuildingInfo>();
            foreach (var b in AllBuildings())
                if (b.Building.Complete && EconomyRules.IsFort(b.Building.Kind)) forts.Add(b);
            var sources = SupplySources();

            // 유닛별 거리 판정은 Burst 잡으로 (유닛 8,000기 × 보급원·성)
            using var positions = _supplyQuery.ToComponentDataArray<Position>(Allocator.TempJob);
            using var teamData = _supplyQuery.ToComponentDataArray<Team>(Allocator.TempJob);
            using var strategies = _supplyQuery.ToComponentDataArray<UnitStrategy>(Allocator.TempJob);
            int count = strategies.Length;
            using var sourceList = new NativeList<float3>(64, Allocator.TempJob);
            var ranges = new int2[256];
            for (int t = 0; t < ranges.Length; t++) ranges[t] = new int2(-1, 0);
            foreach (byte t in _economies.Keys)
            {
                int start = sourceList.Length;
                if (sources.TryGetValue(t, out var list))
                    foreach (var (at, radius) in list) sourceList.Add(new float3(at, radius));
                ranges[t] = new int2(start, sourceList.Length - start);
            }
            using var sourcesOf = new NativeArray<int2>(ranges, Allocator.TempJob);
            using var fortData = new NativeArray<SupplyFort>(forts.Select(f => new SupplyFort
            {
                Position = f.Position, Team = f.Team,
                ReachSq = (f.Building.Radius + SquadRules.FortressReach) * (f.Building.Radius + SquadRules.FortressReach),
                SiegeSq = (f.Building.Radius + SquadRules.SiegeReach) * (f.Building.Radius + SquadRules.SiegeReach),
            }).ToArray(), Allocator.TempJob);
            using var outData = new NativeArray<bool>(count, Allocator.TempJob);
            using var fortOfData = new NativeArray<int>(count, Allocator.TempJob);
            using var besiegedData = new NativeArray<bool>(forts.Count, Allocator.TempJob);
            new SupplyScanJob
            {
                Positions = positions, Teams = teamData, Strategies = strategies, Sources = sourceList.AsArray(), SourcesOf = sourcesOf,
                Forts = fortData, Out = outData, FortOf = fortOfData, Besieged = besiegedData,
            }.Schedule(count, 256).Complete();

            // 팀·부대별로 센다. 관리 배열로 옮겨 돌면 NativeArray 를 하나씩 읽는 것보다 싸다
            var besieged = besiegedData.ToArray();
            var isOut = outData.ToArray();
            var fortOf = fortOfData.ToArray();
            var teams = teamData.ToArray();
            Entity[] entities;
            using (var e = _supplyQuery.ToEntityArray(Allocator.Temp)) entities = e.ToArray();
            var outCount = new int[256];     // 부대 밖 보급 범위 밖 유닛 (팀 식량)
            var outTotal = new int[256];     // 확인용: 모든 보급 범위 밖 유닛
            var rosterOf = new SquadRoster[256];
            var firstState = new int[256];   // 팀의 첫 부대 상태 번호 (0~255 는 부대 밖 유닛이 따르는 팀 식량)
            int states = 256;
            foreach (var kv in _rosters)
            {
                rosterOf[kv.Key] = kv.Value;
                firstState[kv.Key] = states;
                states += kv.Value.Squads.Count;
            }
            var stateOf = new int[count];
            var squadStats = new (int Members, int Out, int InSupply, int AtFort, int Fort)[states];
            var joining = JoiningUnits();   // 부대로 가는 중인 병력: 앞 부대가 보급 밖인지 볼 때 뺀다
            var joinStats = joining != null ? new (int Members, int InSupply)[states] : null;
            var activeSquads = new List<(byte Team, Squad Squad, int State)>();
            for (int i = 0; i < count; i++)
            {
                byte team = teams[i].Value;
                stateOf[i] = team;
                if (ranges[team].x < 0) continue;   // 경제 없는 팀
                if (isOut[i]) outTotal[team]++;
                var roster = rosterOf[team];
                if (roster == null || !(roster.SquadOf(entities[i]) is int si))
                {
                    if (isOut[i]) outCount[team]++;
                    continue;
                }
                int state = stateOf[i] = firstState[team] + si;
                ref var st = ref squadStats[state];
                if (st.Members == 0)
                {
                    st.Fort = -1;
                    activeSquads.Add((team, roster.Squads[si], state));
                }
                st.Members++;
                if (joining != null && joining.Contains(entities[i]))
                {
                    joinStats[state].Members++;
                    if (!isOut[i]) joinStats[state].InSupply++;
                }
                if (isOut[i]) st.Out++;
                else st.InSupply++;
                if (fortOf[i] >= 0)
                {
                    st.AtFort++;
                    if (st.Fort < 0) st.Fort = fortOf[i];
                }
            }

            // 산성 창고: 포위되지 않았으면 팀 식량에서 채운다
            var stocks = forts.Select(f => f.Building.Stock).ToArray();
            for (int f = 0; f < forts.Count; f++)
            {
                if (besieged[f] || !_economies.TryGetValue(forts[f].Team, out var e)) continue;
                float add = math.min(SquadRules.FortressRefillPerSecond * elapsed, math.min(EconomyRules.StockCapacityOf(forts[f].Building) - stocks[f], e.Food));
                if (add <= 0f) continue;
                e.Food -= add;
                stocks[f] += add;
            }

            // 부대: 밖에 있는 부대원만큼 쓰고, 보급 범위·산성 근처면 채운다
            activeSquads.Sort((a, b) => a.State.CompareTo(b.State));   // 식량은 부대 번호 순으로 나눈다
            var starving = new bool[states];
            var stage = new byte[states];
            var starvingUnits = new int[256];
            foreach (var (team, squad, state) in activeSquads)
            {
                var st = squadStats[state];
                var economy = _economies[team];
                var (walking, walkingIn) = joinStats != null ? joinStats[state] : default;
                squad.BeyondSupply = (st.InSupply - walkingIn) * 2 < st.Members - walking && !(st.Fort >= 0 && st.AtFort * 2 >= st.Members);
                float need = st.Out * EconomyRules.SupplyFoodPerSecond * elapsed;
                float paid = math.min(need, squad.Food);
                squad.Food -= paid;
                economy.Consumed += paid;
                bool hungry = st.Out > 0 && paid < need;
                squad.StarvingSeconds = hungry ? (squad.Starving ? squad.StarvingSeconds + elapsed : 0f) : 0f;
                squad.Starving = hungry;
                squad.StarvationStage = EconomyRules.StarvationStage(hungry, squad.StarvingSeconds);
                starving[state] = hungry;
                stage[state] = squad.StarvationStage;
                if (hungry) starvingUnits[team] += st.Out;
                float room = squad.FoodCapacity - squad.Food;
                if (room <= 0f) continue;
                if (st.InSupply * 2 >= st.Members)
                {
                    float take = math.min(room, economy.Food);
                    economy.Food -= take;
                    squad.Food += take;
                }
                else if (st.Fort >= 0 && st.AtFort * 2 >= st.Members)
                {
                    float take = math.min(room, stocks[st.Fort]);
                    stocks[st.Fort] -= take;
                    squad.Food += take;
                }
            }
            for (int f = 0; f < forts.Count; f++)
            {
                if (stocks[f] == forts[f].Building.Stock) continue;
                var b = EntityManager.GetComponentData<Building>(forts[f].Entity);
                b.Stock = stocks[f];
                EntityManager.SetComponentData(forts[f].Entity, b);
            }

            // 부대 밖 유닛: 팀 식량
            foreach (var economy in _economies.Values)
            {
                int n = outCount[economy.Team];
                float need = n * EconomyRules.SupplyFoodPerSecond * elapsed;
                float paid = math.min(need, economy.Food);
                economy.Food -= paid;
                economy.Consumed += paid;
                bool hungry = n > 0 && paid < need;
                starving[economy.Team] = hungry;
                economy.StarvingSeconds = hungry ? (economy.StarvationStage > 0 ? economy.StarvingSeconds + elapsed : 0f) : 0f;
                economy.StarvationStage = EconomyRules.StarvationStage(hungry, economy.StarvingSeconds);
                economy.OutOfSupplyUnits = outTotal[economy.Team];
                stage[economy.Team] = economy.StarvationStage;
                economy.StarvingUnits = starvingUnits[economy.Team] + (hungry ? n : 0);
            }

            using (var stateData = new NativeArray<int>(stateOf, Allocator.TempJob))
            using (var starvingData = new NativeArray<bool>(starving, Allocator.TempJob))
            using (var stageData = new NativeArray<byte>(stage, Allocator.TempJob))
                new SupplyApplyJob { Strategies = strategies, Out = outData, StateOf = stateData, Starving = starvingData, Stage = stageData }
                    .Schedule(count, 256).Complete();
            _supplyQuery.CopyFromComponentDataArray(strategies);
            Recover(elapsed, outData, teams);
            Changed();
        }

        /// <summary>
        /// 부상 회복 (docs/game-design.md 13-4 A): 보급 범위 안에서 쉰 유닛의 체력을 채우고 팀 식량을 쓴다.
        /// 회복은 체력을 올리기만 하므로 화면의 맞음 번쩍임(체력 감소로 판정)을 일으키지 않는다.
        /// </summary>
        void Recover(float elapsed, NativeArray<bool> isOut, Team[] teams)
        {
            using var cores = _supplyQuery.ToComponentDataArray<UnitCore>(Allocator.TempJob);
            using var combats = _supplyQuery.ToComponentDataArray<UnitCombat>(Allocator.TempJob);
            var healths = _supplyQuery.ToComponentDataArray<Health>(Allocator.TempJob);
            using var found = new NativeList<int>(64, Allocator.TempJob);
            new RecoverScanJob { Cores = cores, Combats = combats, Healths = healths, Out = isOut, Found = found }.Run();
            bool any = false;
            for (int k = 0; k < found.Length; k++)
            {
                int i = found[k];
                if (!_economies.TryGetValue(teams[i].Value, out var economy)) continue;
                float hp = healths[i].Value;
                float add = EconomyRules.RecoveryAmount(hp, cores[i].Stats.MaxHp, elapsed, economy.Food);
                if (add <= 0f) continue;
                float food = add * EconomyRules.RecoveryFoodPerHp;
                economy.Food -= food;
                economy.Consumed += food;
                healths[i] = new Health { Value = hp + add };
                any = true;
            }
            if (any) _supplyQuery.CopyFromComponentDataArray(healths);
            healths.Dispose();
        }
    }
}
