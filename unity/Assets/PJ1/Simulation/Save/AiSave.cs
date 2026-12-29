namespace PJ1.Simulation
{
    // AI·적 목격 기록·정찰 자동 탐색의 저장

    public sealed partial class TeamAi
    {
        internal void SaveState(SaveWriter w)
        {
            w.Byte(Team);
            w.Float(_interval);
            w.Float(_timer);
            w.Float(_huntTimer);
            w.Bool(UseFog);
            w.Bool(SeizeStrategicPoints);
            w.Byte((byte)Difficulty);
            w.Bool(AllowRetreat);
            w.Bool(AllowFrontStorehouses);
            w.Bool(HasAttacked);
            w.Int(RetreatsIssued);
            w.Int(FrontStorehousesPlaced);
            w.Int(FlanksIssued);
            w.Int(ResearchStarted);
            w.Bool(_sightings != null);
            _sightings?.SaveState(w);
            w.Map(_huntTargetOf, w.Ref, h =>
            {
                w.Ref(h.Target);
                w.Float2(h.Start);
            });
            w.Map(_garrisonOrders, w.Int, x => w.List(x, w.Ref));
            w.Int(GarrisonUnitsSent);
            w.Int(KnownEnemyGroups);
            w.Int(OrdersIssued);
            w.Int(UnitsOrdered);
            w.Int(Thinks);
            w.Int(HuntersSent);
            w.Int(ScoutsSent);

            // 경제 (TeamAiEconomy.cs)
            w.List(_roadTargets, w.Float2);
            w.Int(_trainIndex);
            w.Int(_stableIndex);
            w.Map(_knownBuildings, w.Ref, w.Float2);
            w.Map(_fortressOrders, w.Ref, x => w.List(x, w.Ref));
            w.Int(RoadsPlaced);
            w.Int(BuildingsPlaced);
            w.Int(FortressesPlaced);
            w.Int(FortressUpgrades);
            w.Int(PlainFortsPlaced);
            w.Int(CommandCentersRebuilt);
            w.Int(CaptureUnitsSent);
            w.Int(UnitsTrained);

            // 집결 부대·첫 공격 비교 (TeamAiRally.cs)
            w.Int(_gatherSquad);
            w.Float(_gatherStart);
            w.Float(_firstAttackWaitStart);
            w.Int(RallySquadsSent);
            w.Int(FirstAttackHolds);

            // 본진 방어의 기억 (TeamAiDefense.cs): 빠지면 불러온 AI 가 보던 적을 처음 본 것으로 여겨 판단을 앞당긴다
            w.Float(_clock);
            w.List(_homes, w.Float2);
            w.Map(_homeSeen, w.Ref, s =>
            {
                w.Float(s.Time);
                w.Float2(s.Position);
            });
            // 같은 틱의 타격은 병렬로 모아 순서가 매번 다르다. 쓰는 쪽은 순서를 보지 않으므로 저장할 때만 맞춘다
            _homeHits.Sort((a, b) => a.Time != b.Time ? a.Time.CompareTo(b.Time)
                : a.Position.x != b.Position.x ? a.Position.x.CompareTo(b.Position.x) : a.Position.y.CompareTo(b.Position.y));
            w.List(_homeHits, h =>
            {
                w.Float(h.Time);
                w.Float2(h.Position);
            });
            w.Int(HomeDefendersSent);

            // 단계 전진 (TeamAiAdvance.cs)
            w.Float(_advanceWaitStart);
            w.Int(_advanceSources);
            w.Bool(_advanceAim.HasValue);
            w.Float2(_advanceAim ?? default);
            w.Map(_forwardScouts, w.Ref, w.Float2);
            w.Map(_guardOrders, w.Ref, x => w.List(x, w.Ref));
            w.Int(AdvanceHolds);
            w.Int(AdvanceGiveUps);
            w.Int(ForwardScoutsSent);
            w.Int(FrontGuardsSent);

            // 본진 파수 (TeamAiSentry.cs)
            w.Bool(AllowSentries);
            w.Map(_sentries, w.Ref, w.Int);
            w.Int(SentriesSent);

            // 상성 생산이 기억하는 본 적 병종 (TeamAiCounter.cs, 저장 형식 14)
            w.Map(_enemyMemory, w.Ref, m =>
            {
                w.Int(m.TypeId);
                w.Float(m.SeenAt);
                w.Float2(m.At);
            });

            // 주둔 풀기 (TeamAiFinish.cs, 저장 형식 15)
            w.Bool(_garrisonsReleased);

            // 어려움의 산성 (TeamAiFort.cs, 저장 형식 18)
            w.Float(_fortSaveStart);
            w.Float(_fortRetryAt);
            w.Float(_fortSearchAt);
            w.Bool(_fortSite.HasValue);
            w.Float2(_fortSite ?? default);
        }

        internal static TeamAi LoadFrom(Battlefield world, SaveReader r)
        {
            var ai = new TeamAi(world, r.Byte(), r.Float());
            ai.LoadState(r);
            return ai;
        }

        void LoadState(SaveReader r)
        {
            _timer = r.Float();
            _huntTimer = r.Float();
            UseFog = r.Bool();
            SeizeStrategicPoints = r.Bool();
            Difficulty = (AiDifficulty)r.Byte();   // 아래 두 값을 함께 바꾸므로 먼저
            AllowRetreat = r.Bool();
            AllowFrontStorehouses = r.Bool();
            HasAttacked = r.Bool();
            RetreatsIssued = r.Int();
            FrontStorehousesPlaced = r.Int();
            FlanksIssued = r.Int();
            ResearchStarted = r.Int();
            if (r.Bool())
            {
                _sightings = new EnemySightings(_world, _world.VisionOf(Team));
                _sightings.LoadState(r);
            }
            r.Map(_huntTargetOf, r.Ref, () => (r.Ref(), r.Float2()));
            r.Map(_garrisonOrders, r.Int, () => r.List(r.Ref));
            GarrisonUnitsSent = r.Int();
            KnownEnemyGroups = r.Int();
            OrdersIssued = r.Int();
            UnitsOrdered = r.Int();
            Thinks = r.Int();
            HuntersSent = r.Int();
            ScoutsSent = r.Int();

            _roadTargets.AddRange(r.List(r.Float2));
            _trainIndex = r.Int();
            _stableIndex = r.Int();
            r.Map(_knownBuildings, r.Ref, r.Float2);
            r.Map(_fortressOrders, r.Ref, () => r.List(r.Ref));
            RoadsPlaced = r.Int();
            BuildingsPlaced = r.Int();
            FortressesPlaced = r.Int();
            FortressUpgrades = r.Int();
            PlainFortsPlaced = r.Int();
            CommandCentersRebuilt = r.Int();
            CaptureUnitsSent = r.Int();
            UnitsTrained = r.Int();

            _gatherSquad = r.Int();
            _gatherStart = r.Float();
            _firstAttackWaitStart = r.Float();
            RallySquadsSent = r.Int();
            FirstAttackHolds = r.Int();

            _clock = r.Float();
            _homes.AddRange(r.List(r.Float2));
            r.Map(_homeSeen, r.Ref, () => (r.Float(), r.Float2()));
            _homeHits.AddRange(r.List(() => (r.Float(), r.Float2())));
            HomeDefendersSent = r.Int();

            _advanceWaitStart = r.Float();
            _advanceSources = r.Int();
            bool aims = r.Bool();
            var aim = r.Float2();
            _advanceAim = aims ? aim : (Unity.Mathematics.float2?)null;
            r.Map(_forwardScouts, r.Ref, r.Float2);
            r.Map(_guardOrders, r.Ref, () => r.List(r.Ref));
            AdvanceHolds = r.Int();
            AdvanceGiveUps = r.Int();
            ForwardScoutsSent = r.Int();
            FrontGuardsSent = r.Int();

            AllowSentries = r.Bool();
            r.Map(_sentries, r.Ref, r.Int);
            SentriesSent = r.Int();

            r.Map(_enemyMemory, r.Ref, () => (r.Int(), r.Float(), r.Float2()));

            _garrisonsReleased = r.Bool();

            if (r.Format >= 18)   // 옛 저장은 처음 값 그대로
            {
                _fortSaveStart = r.Float();
                _fortRetryAt = r.Float();
                _fortSearchAt = r.Float();
                bool sited = r.Bool();
                var site = r.Float2();
                _fortSite = sited ? site : (Unity.Mathematics.float2?)null;
            }
        }
    }

    public sealed partial class EnemySightings
    {
        internal void SaveState(SaveWriter w)
        {
            w.Map(_records, w.Long, s =>
            {
                w.Int(s.Team);
                w.Float2(s.Position);
                w.Int(s.Count);
                w.Float(s.SeenAt);
            });
            w.Float(_timer);
            w.Float(Time);
            w.Float(LastRefresh);
        }

        internal void LoadState(SaveReader r)
        {
            r.Map(_records, r.Long, () => new Sighting { Team = r.Int(), Position = r.Float2(), Count = r.Int(), SeenAt = r.Float() });
            _timer = r.Float();
            Time = r.Float();
            LastRefresh = r.Float();
        }
    }

    public sealed partial class ScoutExplorer
    {
        internal void SaveState(SaveWriter w)
        {
            w.Byte(Team);
            w.List(_lastVisit, w.Float);
            w.Map(_jobs, w.Ref, j =>
            {
                w.Int(j.Region);
                w.Float2(j.Target);
                w.Float(j.Deadline);
            });
            w.Map(_followers, w.Ref, x => w.List(x, w.Ref));
            w.List(_danger, w.Int);
            w.Float(_time);
            w.Float(_timer);
            w.Int(Trips);
            w.Int(Duels);
            w.Int(Evasions);
        }

        internal static ScoutExplorer LoadFrom(Battlefield world, SaveReader r)
        {
            var e = new ScoutExplorer(world, r.Byte());
            e.LoadState(r);
            return e;
        }

        void LoadState(SaveReader r)
        {
            var visits = r.List(r.Float);
            if (visits.Count != _lastVisit.Length) throw new System.IO.InvalidDataException(Lang.T("저장한 정찰 구역 수가 맞지 않음"));
            visits.CopyTo(_lastVisit);
            r.Map(_jobs, r.Ref, () => new Job { Region = r.Int(), Target = r.Float2(), Deadline = r.Float() });
            r.Map(_followers, r.Ref, () => r.List(r.Ref));
            _danger.UnionWith(r.List(r.Int));
            _time = r.Float();
            _timer = r.Float();
            Trips = r.Int();
            Duels = r.Int();
            Evasions = r.Int();
        }
    }
}
