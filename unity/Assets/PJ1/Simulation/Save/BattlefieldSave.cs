using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 전장의 저장·불러오기. 틱과 틱 사이에만 부른다. 이번 틱의 화면용 목록(죽음·맞음·파괴)과 틱마다 다시 만드는 격자는 저장하지 않는다.
    /// </summary>
    public sealed partial class Battlefield
    {
        /// <summary>저장하는 유닛·건물 컴포넌트 (<see cref="Spawn(UnitType, byte, float2, float2?)"/>·<see cref="SpawnBuilding"/> 과 같아야 한다).</summary>
        public static readonly Type[] SavedUnitComponents =
        {
            typeof(Position), typeof(Team), typeof(Health), typeof(UnitCore), typeof(Facing), typeof(UnitMotion), typeof(UnitOrder),
            typeof(IncomingDamage), typeof(TickStart), typeof(UnitCombat), typeof(UnitStealth), typeof(UnitStrategy),
        };

        public static readonly Type[] SavedBuildingComponents =
        {
            typeof(Building), typeof(Position), typeof(TickStart), typeof(Team), typeof(Health), typeof(IncomingDamage),
        };

        internal void SaveState(SaveWriter w)
        {
            var flowWatch = System.Diagnostics.Stopwatch.StartNew();
            EntityManager.CompleteAllTrackedJobs();
            SaveGame.LastJobWaitMs = flowWatch.Elapsed.TotalMilliseconds;
            SaveGame.LastGridCompareMs = 0;   // 지형이 그대로면 사본을 만들지 않아 비교도 없음
            RefreshTerrain();
            SaveGame.LastTerrainMs = flowWatch.Elapsed.TotalMilliseconds - SaveGame.LastJobWaitMs;
            ClearUnusedFlows();
            RebuildFlows();
            SaveGame.LastFlowMs = flowWatch.Elapsed.TotalMilliseconds;

            w.Int(TickNumber);
            w.Int(FlowBuilds);
            w.Int(ChaseBuilds);
            w.Int(_nextWidenTick);
            w.Int(_nextId);
            w.Int(_nextBuildingId);
            w.Map(_teamCounts, w.Byte, w.Int);

            SaveEntities(w);
            SaveFlows(w);
            SaveScouting(w);
            SaveEconomy(w);
            SaveVictory(w);
            SaveStats(w);   // 결과 화면 통계 (13-19)
            w.Map(_rosters, w.Byte, x => x.SaveState(w));
            w.Map(_rallySquads, w.Ref, w.Int);
            w.Map(_scoutRosters, w.Byte, x => x.SaveState(w));
            SaveOrderQueues(w);   // 명령 예약·집결 지점 (13-20)
        }

        /// <summary>갓 만든 빈 전장에 저장한 상태를 채운다.</summary>
        internal void LoadState(SaveReader r)
        {
            r.Begin(EntityManager);
            TickNumber = r.Int();
            FlowBuilds = r.Int();
            ChaseBuilds = r.Int();
            _nextWidenTick = r.Int();
            _nextId = r.Int();
            _nextBuildingId = r.Int();
            r.Map(_teamCounts, r.Byte, r.Int);

            LoadEntities(r);
            LoadFlows(r);
            LoadScouting(r);
            LoadEconomy(r);
            LoadVictory(r);
            LoadStats(r);
            r.Map(_rosters, r.Byte, () => SquadRoster.LoadFrom(this, r));
            r.Map(_rallySquads, r.Ref, r.Int);
            r.Map(_scoutRosters, r.Byte, () => ScoutRoster.LoadFrom(this, r));
            LoadOrderQueues(r);

            Changed();
            UpdateContext();
        }

        // ── 엔티티 ────────────────────────────────────────────

        void SaveEntities(SaveWriter w)
        {
            var em = EntityManager;
            var units = Sorted(_unitTeams, e => em.GetComponentData<UnitCore>(e).Id);
            var buildings = _economyQueries ? Sorted(_buildingQuery, e => em.GetComponentData<Building>(e).Id) : new Entity[0];
            using var projectileQuery = em.CreateEntityQuery(typeof(Projectile));
            Entity[] projectiles;
            using (var found = projectileQuery.ToEntityArray(Allocator.Temp))   // 순서는 뜻이 없다 (피해는 정렬해서 준다). 같은 상태면 같은 바이트가 되게
                projectiles = found.ToArray().Select(e => (Entity: e, Shot: em.GetComponentData<Projectile>(e)))
                    .OrderBy(x => x.Shot.OwnerTeam).ThenBy(x => x.Shot.OwnerTeamIndex)
                    .ThenBy(x => x.Shot.Position.x).ThenBy(x => x.Shot.Position.y).Select(x => x.Entity).ToArray();

            w.Bool(_economyQueries);
            w.Int(units.Length);
            w.Int(buildings.Length);
            w.Int(projectiles.Length);
            foreach (var e in units) w.Register(e);
            foreach (var e in buildings) w.Register(e);
            foreach (var e in projectiles) w.Register(e);

            SaveComponents<Position>(w, units);
            SaveComponents<Team>(w, units);
            SaveComponents<Health>(w, units);
            SaveComponents<UnitCore>(w, units);
            SaveComponents<Facing>(w, units);
            SaveComponents<UnitMotion>(w, units);
            SaveComponents<UnitOrder>(w, units);
            SaveComponents<IncomingDamage>(w, units);
            SaveComponents<TickStart>(w, units);
            SaveComponents<UnitCombat>(w, units, c => MapEntities(c, w.Encode));
            SaveComponents<UnitStealth>(w, units);
            SaveComponents<UnitStrategy>(w, units);

            SaveComponents<Building>(w, buildings);
            SaveComponents<Position>(w, buildings);
            SaveComponents<TickStart>(w, buildings);
            SaveComponents<Team>(w, buildings);
            SaveComponents<Health>(w, buildings);
            SaveComponents<IncomingDamage>(w, buildings);

            SaveComponents<Projectile>(w, projectiles, p => MapEntities(p, w.Encode));

            using (var damage = new NativeArray<DamageEvent>(_damage.AsArray(), Allocator.Temp)) w.Structs(Mapped(damage, d =>
            {
                d.Target = w.Encode(d.Target);
                d.Attacker = w.Encode(d.Attacker);
                return d;
            }));
            using (var chase = new NativeArray<ChaseRequest>(_chaseRequests.AsArray(), Allocator.Temp)) w.Structs(Mapped(chase, c =>
            {
                c.Unit = w.Encode(c.Unit);
                return c;
            }));
        }

        void LoadEntities(SaveReader r)
        {
            if (r.Bool()) EnsureEconomyQueries();
            int unitCount = r.Int(), buildingCount = r.Int(), projectileCount = r.Int();
            var units = CreateEntities(r, SavedUnitComponents, unitCount);
            var buildings = CreateEntities(r, SavedBuildingComponents, buildingCount);
            var projectiles = CreateEntities(r, new[] { typeof(Projectile) }, projectileCount);

            LoadComponents<Position>(r, units);
            LoadComponents<Team>(r, units);
            LoadComponents<Health>(r, units);
            LoadComponents<UnitCore>(r, units);
            LoadComponents<Facing>(r, units);
            LoadComponents<UnitMotion>(r, units);
            LoadComponents<UnitOrder>(r, units);
            LoadComponents<IncomingDamage>(r, units);
            LoadComponents<TickStart>(r, units);
            LoadComponents<UnitCombat>(r, units, c => MapEntities(c, r.Decode));
            LoadComponents<UnitStealth>(r, units);
            LoadComponents<UnitStrategy>(r, units);

            LoadComponents<Building>(r, buildings);
            LoadComponents<Position>(r, buildings);
            LoadComponents<TickStart>(r, buildings);
            LoadComponents<Team>(r, buildings);
            LoadComponents<Health>(r, buildings);
            LoadComponents<IncomingDamage>(r, buildings);

            LoadComponents<Projectile>(r, projectiles, p => MapEntities(p, r.Decode));

            using (var damage = r.Structs<DamageEvent>(Allocator.Temp)) _damage.CopyFrom(Mapped(damage, d =>
            {
                d.Target = r.Decode(d.Target);
                d.Attacker = r.Decode(d.Attacker);
                return d;
            }));
            using (var chase = r.Structs<ChaseRequest>(Allocator.Temp)) _chaseRequests.CopyFrom(Mapped(chase, c =>
            {
                c.Unit = r.Decode(c.Unit);
                return c;
            }));
        }

        static UnitCombat MapEntities(UnitCombat c, Func<Entity, Entity> map)
        {
            c.Target = map(c.Target);
            c.LastAttacker = map(c.LastAttacker);
            c.ChaseTarget = map(c.ChaseTarget);
            c.Ignored.A = map(c.Ignored.A);
            c.Ignored.B = map(c.Ignored.B);
            c.Ignored.C = map(c.Ignored.C);
            return c;
        }

        static Projectile MapEntities(Projectile p, Func<Entity, Entity> map)
        {
            p.Owner = map(p.Owner);
            p.Target = map(p.Target);
            return p;
        }

        static NativeArray<T> Mapped<T>(NativeArray<T> items, Func<T, T> map) where T : unmanaged
        {
            for (int i = 0; i < items.Length; i++) items[i] = map(items[i]);
            return items;
        }

        static Entity[] Sorted(EntityQuery query, Func<Entity, int> id)
        {
            using var entities = query.ToEntityArray(Allocator.Temp);
            return entities.ToArray().OrderBy(id).ToArray();
        }

        Entity[] CreateEntities(SaveReader r, Type[] components, int count)
        {
            var archetype = EntityManager.CreateArchetype(components.Select(t => new ComponentType(t)).ToArray());
            using var created = new NativeArray<Entity>(count, Allocator.Temp);
            EntityManager.CreateEntity(archetype, created);
            foreach (var e in created) r.Register(e);
            return created.ToArray();
        }

        void SaveComponents<T>(SaveWriter w, Entity[] entities, Func<T, T> map = null) where T : unmanaged, IComponentData
        {
            var em = EntityManager;
            using var items = new NativeArray<T>(entities.Length, Allocator.Temp);
            var write = items;   // using 변수에는 바로 쓸 수 없다
            for (int i = 0; i < entities.Length; i++)
            {
                var c = em.GetComponentData<T>(entities[i]);
                write[i] = map != null ? map(c) : c;
            }
            w.Structs(items);
        }

        void LoadComponents<T>(SaveReader r, Entity[] entities, Func<T, T> map = null) where T : unmanaged, IComponentData
        {
            var em = EntityManager;
            using var items = r.Structs<T>(Allocator.Temp);
            if (items.Length != entities.Length) throw new System.IO.InvalidDataException(Lang.T("저장한 유닛 수가 맞지 않음"));
            for (int i = 0; i < entities.Length; i++) em.SetComponentData(entities[i], map != null ? map(items[i]) : items[i]);
        }

        // ── 흐름장 (목표만 저장하고 다시 계산) ────────────────

        /// <summary>한꺼번에 다시 계산하는 흐름장 수 (하나에 칸 수 × 4바이트를 임시로 쓴다).</summary>
        const int FlowRebuildBatch = 16;

        /// <summary>
        /// 지형 사본의 번호. 내용이 바뀐 지형으로 <see cref="RefreshTerrain"/> 할 때만 늘어난다
        /// (성문 여닫기처럼 TerrainMap 버전을 올리지 않는 변화도 내용으로 비교해 잡는다).
        /// </summary>
        int _gridSerial;

        /// <summary>지금 지형 사본을 만든 때의 <see cref="TerrainMap.ContentVersion"/> (생성자에서 처음 사본과 함께 정함).</summary>
        int _gridMapVersion = -1;

        /// <summary><see cref="RefreshTerrain"/> 가 지형 사본을 실제로 다시 만든 횟수 (확인용).</summary>
        public int TerrainRebuilds { get; private set; }

        /// <summary>흐름장 번호 → 그 흐름장을 계산한 지형 사본 번호. 지금 지형으로 계산한 흐름장은 저장할 때 다시 계산하지 않는다.</summary>
        readonly Dictionary<int, int> _flowGrid = new Dictionary<int, int>();

        /// <summary>마지막 저장·불러오기에서 다시 계산한 흐름장 수 (확인용).</summary>
        public int LastFlowRebuilds { get; private set; }

        /// <summary>slot 의 흐름장을 지금 지형 사본으로 계산했다고 적는다.</summary>
        void NoteFlowGrid(int slot) => _flowGrid[slot] = _gridSerial;

        /// <summary>slot 의 흐름장이 지금 지형 사본으로 계산한 것인지 (그렇다면 다시 계산해도 똑같다).</summary>
        bool FlowIsCurrent(int slot) => _flowGrid.TryGetValue(slot, out int g) && g == _gridSerial;

        /// <summary>두 지형 사본의 내용이 같은지. 배열을 메모리째 비교한다 (512×512×5 칸을 하나씩 비교하면 에디터에서 느림). 걸린 시간은 <see cref="SaveGame.LastGridCompareMs"/>.</summary>
        static bool SameGrid(in TerrainGrid a, in TerrainGrid b)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            bool same = a.IsCreated && b.IsCreated && a.Width == b.Width && a.Height == b.Height && a.CellSize == b.CellSize
                        && SameBytes(a.Types, b.Types) && SameBytes(a.Levels, b.Levels) && SameBytes(a.Blocked, b.Blocked)
                        && SameBytes(a.Gates, b.Gates) && SameBytes(a.Water, b.Water);
            SaveGame.LastGridCompareMs = watch.Elapsed.TotalMilliseconds;
            return same;
        }

        static unsafe bool SameBytes(NativeArray<byte> a, NativeArray<byte> b)
        {
            if (!a.IsCreated || !b.IsCreated || a.Length != b.Length) return false;
            if (a.Length == 0) return true;
            return Unity.Collections.LowLevel.Unsafe.UnsafeUtility.MemCmp(
                       Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(a),
                       Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(b), a.Length) == 0;
        }

        /// <summary>아무도 따르지 않는 흐름장을 비운다.</summary>
        void ClearUnusedFlows()
        {
            var used = new bool[_flowHeaders.Length];
            using (var orders = _orders.ToComponentDataArray<UnitOrder>(Allocator.Temp))
                foreach (var o in orders)
                {
                    if (o.Kind != OrderKind.None && o.FlowSlot >= 0 && o.FlowSlot < used.Length) used[o.FlowSlot] = true;
                    if (o.Patrolling && o.PatrolFlow >= 0 && o.PatrolFlow < used.Length) used[o.PatrolFlow] = true;
                }
            using (var chase = _chaseCache.GetValueArray(Allocator.Temp))
                foreach (var e in chase) used[e.Slot] = true;
            for (int i = 0; i < used.Length; i++)
                if (!used[i] || !_flowHeaders[i].Ready) _flowHeaders[i] = default;
        }

        /// <summary>
        /// 쓰는 흐름장과 만들던 흐름장을 지금 지형으로 다시 계산한다 (저장할 때와 불러올 때 똑같이).
        /// 이미 지금 지형으로 계산한 것은 다시 계산해도 같으므로 건너뛴다 (불러온 판은 기록이 없어 모두 계산).
        /// </summary>
        void RebuildFlows()
        {
            var slots = Enumerable.Range(0, _flowHeaders.Length).Where(i => _flowHeaders[i].Ready && !FlowIsCurrent(i)).ToList();
            LastFlowRebuilds = slots.Count;
            for (int start = 0; start < slots.Count; start += FlowRebuildBatch)
            {
                int n = math.min(FlowRebuildBatch, slots.Count - start);
                var jobs = new FlowFieldJob[n];
                var handles = new JobHandle[n];
                for (int k = 0; k < n; k++)
                {
                    jobs[k] = FlowJobFor(_flowHeaders[slots[start + k]],
                                         new NativeArray<float>(_cells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                                         new NativeArray<FlowFieldHeader>(1, Allocator.Persistent));
                    handles[k] = jobs[k].Schedule();
                }
                JobHandle.ScheduleBatchedJobs();
                for (int k = 0; k < n; k++)
                {
                    handles[k].Complete();
                    NativeArray<float>.Copy(jobs[k].Cost, 0, _flowCosts, slots[start + k] * _cells, _cells);
                    _flowHeaders[slots[start + k]] = jobs[k].Header[0];
                    NoteFlowGrid(slots[start + k]);
                    jobs[k].Cost.Dispose();
                    jobs[k].Header.Dispose();
                }
            }

            for (int i = 0; i < _pending.Count; i++)
            {
                var p = _pending[i];
                p.Handle.Complete();
                if (FlowIsCurrent(p.Slot)) continue;
                p.Handle = FlowJobFor(p.Header[0], p.Cost, p.Header).Schedule();
                _pending[i] = p;
                NoteFlowGrid(p.Slot);
                LastFlowRebuilds++;
            }
            foreach (var p in _pending) p.Handle.Complete();
        }

        FlowFieldJob FlowJobFor(FlowFieldHeader h, NativeArray<float> cost, NativeArray<FlowFieldHeader> result)
            => new FlowFieldJob { Terrain = _grid, Goal = h.Goal, Mounted = h.Mounted, MaxCost = h.MaxCost, Cost = cost, Header = result };

        static void SaveFlowGoal(SaveWriter w, FlowFieldHeader h)
        {
            w.Float2(h.Goal);
            w.Bool(h.Mounted);
            w.Float(h.MaxCost);
        }

        static FlowFieldHeader LoadFlowGoal(SaveReader r)
            => new FlowFieldHeader { Goal = r.Float2(), Mounted = r.Bool(), MaxCost = r.Float(), Ready = true };

        void SaveFlows(SaveWriter w)
        {
            w.Int(_flowHeaders.Length);
            foreach (var h in _flowHeaders)
            {
                w.Bool(h.Ready);
                if (h.Ready) SaveFlowGoal(w, h);
            }
            w.List(_pending, p =>
            {
                w.Int(p.Slot);
                w.Int(p.ApplyTick);
                SaveFlowGoal(w, p.Header[0]);
            });
            using var keys = _chaseCache.GetKeyArray(Allocator.Temp);
            w.List(keys.ToArray().OrderBy(k => k).ToList(), k =>
            {
                w.Long(k);
                w.Int(_chaseCache[k].Slot);
                w.Int(_chaseCache[k].BuiltTick);
            });
        }

        void LoadFlows(SaveReader r)
        {
            int count = r.Int();
            _flowHeaders.Dispose();
            _flowCosts.Dispose();
            _flowHeaders = new NativeArray<FlowFieldHeader>(count, Allocator.Persistent);
            _flowCosts = new NativeArray<float>(checked(count * _cells), Allocator.Persistent);
            for (int i = 0; i < count; i++)
                if (r.Bool()) _flowHeaders[i] = LoadFlowGoal(r);
            int pending = r.Int();
            for (int i = 0; i < pending; i++)
            {
                var p = new PendingFlow { Slot = r.Int(), ApplyTick = r.Int() };
                var goal = LoadFlowGoal(r);
                p.Cost = new NativeArray<float>(_cells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                p.Header = new NativeArray<FlowFieldHeader>(1, Allocator.Persistent);
                p.Header[0] = goal;
                _pending.Add(p);
            }
            int chase = r.Int();
            for (int i = 0; i < chase; i++)
            {
                long key = r.Long();
                _chaseCache.Add(key, new ChaseEntry { Slot = r.Int(), BuiltTick = r.Int() });
            }
            RebuildFlows();
        }

        // ── 시야·요충지 ───────────────────────────────────────

        void SaveScouting(SaveWriter w)
        {
            w.Map(_visions, w.Byte, v => v.SaveState(w));
            w.Bool(Strategic != null);
            if (Strategic != null)
                w.List(Strategic.Points, p =>
                {
                    w.Int(p.Index);
                    w.Int((int)p.Kind);
                    w.Float2(p.Position);
                    w.Int(p.Value);
                });
            w.List(StrategicHolders, w.Int);
            w.Bool(_garrisonApplied);
        }

        void LoadScouting(SaveReader r)
        {
            int visions = r.Int();
            for (int i = 0; i < visions; i++)
            {
                byte team = r.Byte();
                var vision = _visions[team] = new VisionMap(Terrain, team);   // 먼저 넣어 두어 읽다 실패해도 함께 정리된다
                vision.LoadState(r);
            }
            Strategic = r.Bool() ? new StrategicPoints(r.List(() => new StrategicPoint(r.Int(), (StrategicKind)r.Int(), r.Float2(), r.Int()))) : null;
            StrategicHolders = r.List(r.Int).ToArray();
            _garrisonApplied = r.Bool();
        }

        // ── 경제·건물 ─────────────────────────────────────────

        void SaveEconomy(SaveWriter w)
        {
            w.Map(_economies, w.Byte, e =>
            {
                w.Float(e.Food);
                w.Float(e.Wood);
                w.Float(e.Stone);
                w.Float(e.Capacity);
                w.Float(e.Produced);
                w.Float(e.Consumed);
                w.Int(e.UnitsTrained);
                w.Int(e.UnitsLost);
                w.Int(e.OutOfSupplyUnits);
                w.Int(e.StarvingUnits);
                w.Float(e.StarvingSeconds);
                w.Byte(e.StarvationStage);
                w.Int(e.ResearchBits);
            });
            w.Map(_trainQueues, w.Ref, q => w.List(q, w.Int));
            w.Map(_walls, w.Ref, c => w.List(c, w.Int2));
            w.Map(_footprints, w.Ref, c => w.List(c, w.Int2));
            w.Map(_gateCells, w.Ref, c => w.List(c, w.Int2));
            w.Map(_gateState, w.Ref, w.Byte);
            w.Map(_captureTime, w.Ref, w.Float);
            w.Map(_garrisonCounts, w.Ref, w.Int);
            w.Int(FortressesCaptured);
            w.Int(BuildingsDestroyed);
            w.List(_roadSites, s =>
            {
                w.Byte(s.Team);
                w.Byte((byte)s.Road);
                w.List(s.Cells, w.Int2);
                foreach (float p in s.Progress) w.Float(p);
                w.Int(s.BuiltCells);
            });
            void Route((byte Team, int Squad) key, SupplyRoute route, List<float2> path)
            {
                w.Byte(key.Team);
                w.Int(key.Squad);
                w.List(path, w.Float2);
                w.Float2(route.Source);
                w.Float2(route.Goal);
                w.Bool(route.Terrain == Terrain.ContentVersion);   // 지형 번호는 불러오면 새로 매겨진다: 그 뒤 바뀌었는지만
                w.Int(route.Tick);
            }
            w.List(_supplyRoutes.OrderBy(k => k.Key.Team).ThenBy(k => k.Key.Squad).ToList(), k => Route(k.Key, k.Value, k.Value.Path));
            w.Bool(_routeSearch != null);
            if (_routeSearch != null) Route(_routeSearch.Key, _routeSearch.Route, _routeSearch.Path.Result);
        }

        void LoadEconomy(SaveReader r)
        {
            int economies = r.Int();
            for (int i = 0; i < economies; i++)
            {
                byte team = r.Byte();
                _economies.Add(team, new TeamEconomy(team, r.Float())
                {
                    Wood = r.Float(), Stone = r.Float(), Capacity = r.Float(), Produced = r.Float(), Consumed = r.Float(),
                    UnitsTrained = r.Int(), UnitsLost = r.Int(), OutOfSupplyUnits = r.Int(), StarvingUnits = r.Int(),
                    StarvingSeconds = r.Float(), StarvationStage = r.Byte(), ResearchBits = r.Int(),
                });
            }
            r.Map(_trainQueues, r.Ref, () => new Queue<int>(r.List(r.Int)));
            r.Map(_walls, r.Ref, () => r.List(r.Int2));
            r.Map(_footprints, r.Ref, () => r.List(r.Int2));
            r.Map(_gateCells, r.Ref, () => r.List(r.Int2));
            r.Map(_gateState, r.Ref, r.Byte);
            r.Map(_captureTime, r.Ref, r.Float);
            r.Map(_garrisonCounts, r.Ref, r.Int);
            FortressesCaptured = r.Int();
            BuildingsDestroyed = r.Int();
            _roadSites.AddRange(r.List(() =>
            {
                var site = new RoadSite(r.Byte(), (TerrainType)r.Byte(), r.List(r.Int2));
                for (int i = 0; i < site.Progress.Length; i++) site.Progress[i] = r.Float();
                site.BuiltCells = r.Int();
                return site;
            }));
            ((byte, int) Key, SupplyRoute Route) Route() => ((r.Byte(), r.Int()), new SupplyRoute
                { Path = r.List(r.Float2), Source = r.Float2(), Goal = r.Float2(), Terrain = r.Bool() ? Terrain.ContentVersion : -1, Tick = r.Int() });
            foreach (var (key, route) in r.List(Route)) _supplyRoutes[key] = route;
            if (r.Bool())
            {
                var (key, route) = Route();
                _routeSearch = new RouteSearch { Key = key, Route = route, Path = System.Threading.Tasks.Task.FromResult(route.Path) };
            }
        }

        // ── 승리·패배 ─────────────────────────────────────────

        void SaveVictory(SaveWriter w)
        {
            w.Bool(VictoryRulesOn);
            w.Map(_noCommandSeconds, w.Byte, w.Float);
            w.List(_defeated, w.Byte);
            w.Bool(GameOver);
            w.Int(Winner);
            w.Float(GameOverTime);
            w.Bool(PointVictoryOn);
            w.Int(PointLeader);
            w.Float(PointHeldSeconds);
        }

        void LoadVictory(SaveReader r)
        {
            VictoryRulesOn = r.Bool();
            r.Map(_noCommandSeconds, r.Byte, r.Float);
            _defeated.UnionWith(r.List(r.Byte));
            GameOver = r.Bool();
            Winner = r.Int();
            GameOverTime = r.Float();
            PointVictoryOn = r.Bool();
            PointLeader = r.Int();
            PointHeldSeconds = r.Float();
        }
    }
}
