using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>
    /// 연습 미션 진행 (docs/tutorial-missions.md): 단계마다 해낸 것을 감지해 다음 단계로, 건너뛰면 다음 단계에 꼭 필요한 결과를 만들어 준다.
    /// 마지막 단계는 건너뛸 수 없고, 해내면 이긴다. 우리 병력이 전멸하면(미션 4 는 투석기를 모두 잃어도) 진다. 판은 <see cref="Battlefield.EndGameNow"/> 로 끝낸다.
    /// 전장은 읽기만 하고 판정한다 (<see cref="FirstGameGuide"/> 와 같은 방식, 같은 판정 <see cref="GuideChecks"/>).
    /// 시뮬레이션이 모르는 카메라·고르기는 화면이 <see cref="NoteCamera"/>·<see cref="NoteSelection"/> 로 알려 준다.
    /// </summary>
    public sealed class MissionRunner : IDisposable
    {
        public const int CheckIntervalTicks = 10;
        public const byte Me = 0, Enemy = 1;

        /// <summary>미션 1 의 둘러보기·돌리기 기준.</summary>
        public const float PanGoal = 20f, RotateGoal = 30f;

        readonly Battlefield _field;
        readonly MissionSetup _setup;
        readonly Dictionary<Entity, UnitOrder> _marching = new Dictionary<Entity, UnitOrder>();
        readonly bool[] _reached = new bool[3];
        readonly List<MissionMark> _marks = new List<MissionMark>();
        float _panned, _rotated;
        bool _zoomed, _sprinted, _queued, _raidSent, _drained, _fed;
        float _lastFood = -1f;
        /// <summary>미션 2 에서 더 채워 줄 수 있는 자원: 시킬 네 묶음(창병 둘, 궁병 둘) 값까지. 다 쓰면 "건너뛰기" 로 넘어갈 수 있다.</summary>
        Cost _trainingAid = TrainingAid();
        IReadOnlyList<Entity> _selected = Array.Empty<Entity>();

        public MissionRunner(Battlefield field, int mission, MissionSetup setup)
        {
            _field = field;
            Mission = mission;
            _setup = setup;
            _field.Ticked += OnTick;
            StartStep();
        }

        public void Dispose() => _field.Ticked -= OnTick;

        public int Mission { get; }

        /// <summary>지금 단계 (1 부터). 끝나면 <see cref="StepCount"/> + 1.</summary>
        public int Step { get; private set; } = 1;
        public int StepCount => TutorialMissions.StepCount(Mission);
        public bool Finished => Step > StepCount || _field.GameOver;

        /// <summary>판이 끝났으면 이겼는지 (끝나기 전엔 false).</summary>
        public bool Won => _field.GameOver && _field.Winner == Me;

        /// <summary>진 까닭 (지지 않았으면 null).</summary>
        public string LossReason { get; private set; }

        /// <summary>미션 3: 앞 저장소가 부서져 다시 지어야 하는지 (안내 글이 <see cref="TutorialMissions.RebuildText"/> 로 바뀐다).</summary>
        public bool NeedsRebuild { get; private set; }

        /// <summary>미션 2 의 4단계: 2번 부대에 든 인원 (안내 글의 n/16).</summary>
        public int Squad2Count => _field.SquadsOf(Me).Squads.Count > 1 ? _field.SquadsOf(Me).Squads[1].Units.Count(_field.IsAlive) : 0;

        /// <summary>단계를 해냈을 때 (방금 해낸 단계 번호).</summary>
        public event Action<int> Completed;

        /// <summary>지금 표시한 곳들 (없으면 빈 목록).</summary>
        public IReadOnlyList<MissionMark> Marks => _marks;

        /// <summary>지금 단계의 글.</summary>
        public (string Title, string How) Text(Func<string, string> key = null)
        {
            if (NeedsRebuild) return (TutorialMissions.StepText(Mission, Step, key).Title, TutorialMissions.RebuildText);
            return TutorialMissions.StepText(Mission, math.min(Step, StepCount), key, Mission == 2 && Step == 4 ? Squad2Count : 0);
        }

        // ── 화면이 알려 주는 것 ─────────────────────────────────

        /// <summary>카메라: 이번에 움직인 거리(m), 확대했는지, 돌린 각도(도).</summary>
        public void NoteCamera(float panned, bool zoomed, float rotatedDegrees)
        {
            _panned += math.abs(panned);
            _zoomed |= zoomed;
            _rotated += math.abs(rotatedDegrees);
        }

        /// <summary>지금 고른 유닛.</summary>
        public void NoteSelection(IReadOnlyList<Entity> selected) => _selected = selected ?? Array.Empty<Entity>();

        /// <summary>지금 단계를 건너뛸 수 있는지: 마지막 단계는 직접 해내야 한다 (건너뛰면 싸우지 않고 이긴다).</summary>
        public bool CanSkip => !Finished && Step < StepCount;

        /// <summary>지금 단계를 건너뛴다 (다음 단계에 꼭 필요한 결과는 만들어 준다).</summary>
        public void Skip()
        {
            if (!CanSkip) return;
            DoSkip();
            Advance();
        }

        // ── 진행 ──────────────────────────────────────────────

        void OnTick()
        {
            if (Finished) return;
            if (Lost() is string reason)
            {
                LossReason = reason;
                _field.EndGameNow(Enemy);
                return;
            }
            if (Mission == 3 && !_drained) DrainSquadFood();
            bool everyTick = Mission == 1 && Step == 5;   // 뛰기는 두 번 클릭 사이의 행군 상태를 봐야 한다
            if (everyTick && GuideChecks.AnySprint(_field, Me, _marching)) _sprinted = true;
            if (!everyTick && _field.TickNumber % CheckIntervalTicks != 0) return;
            UpdateMarks();
            if (Mission == 2 && (Step == 3 || Step == 4)) HelpTraining();
            if (Mission == 3 && Step <= 2) NoteFed();
            if (Mission == 4 && Step < StepCount && FortFallen()) Step = StepCount;   // 산성을 먼저 차지했으면 남은 단계 없이 이긴다
            if (!IsDone()) return;
            int done = Step;
            Advance();
            Completed?.Invoke(done);
        }

        void Advance()
        {
            Step++;
            if (Step > StepCount) { _field.EndGameNow(Me); return; }
            StartStep();
        }

        void StartStep()
        {
            _marching.Clear();
            Array.Clear(_reached, 0, _reached.Length);
            if (Mission == 3 && Step == 5 && !_raidSent) SendRaid();
            UpdateMarks();
        }

        string Lost()
        {
            if (Soldiers().Count == 0) return Lang.T("우리 병력이 모두 쓰러졌습니다");
            if (Mission == 4 && _setup.Catapults != null && !_setup.Catapults.Any(_field.IsAlive)) return Lang.T("투석기를 모두 잃었습니다");
            return null;
        }

        List<Entity> Soldiers() => _field.UnitsOf(Me).Where(u => !_field.IsSiege(u) && !_field.IsSupplyCart(u) && _field.TypeOf(u)?.Id != UnitCatalog.Worker.Id).ToList();

        List<Entity> SquadUnits(int index)
        {
            var roster = _field.SquadsOf(Me);
            return index < roster.Squads.Count ? roster.Squads[index].Units.Where(_field.IsAlive).ToList() : new List<Entity>();
        }

        float2? CenterOf(List<Entity> units)
        {
            if (units.Count == 0) return null;
            var c = float2.zero;
            foreach (var u in units) c += _field.PositionOf(u);
            return c / units.Count;
        }

        bool SquadIn(int index, float2 at, float radius) => CenterOf(SquadUnits(index)) is float2 c && math.distance(c, at) <= radius;

        bool EnemiesGone() => _field.UnitsOf(Enemy).Count == 0;

        bool Selected(List<Entity> units) => units.Count > 0 && _selected.Count > 0 && units.All(u => _selected.Contains(u));

        /// <summary>표시한 곳 15m 안의 완성된 저장소. 여럿이면 보급망에 이어진 것 먼저.</summary>
        Entity StoreNear(float2 at)
        {
            var found = Entity.Null;
            foreach (var b in _field.BuildingsOf(Me))
            {
                var info = _field.BuildingOf(b);
                if (info.Kind != BuildingKind.Storehouse || !info.Complete || math.distance(_field.PositionOf(b), at) > 15f) continue;
                if (Connected(b)) return b;
                found = b;
            }
            return found;
        }

        /// <summary>
        /// 건너뛰기: 표시한 곳에 완성된 저장소가 있게 한다. 앞 보급원(from, 반지름 fromRadius)에 닿는 저장소가 이미 있으면 그것을 쓰고
        /// (짓는 중이면 바로 완성), 없으면 새로 놓는다. 놓은 저장소의 자리를 돌려준다.
        /// </summary>
        float2 EnsureStore(float2 at, float2 from, float fromRadius)
        {
            float own = BuildingCatalog.Storehouse.SupplyRadius, size = BuildingCatalog.Storehouse.Radius;
            var best = Entity.Null;
            foreach (var b in _field.BuildingsOf(Me))
            {
                if (_field.BuildingOf(b).Kind != BuildingKind.Storehouse) continue;
                float2 p = _field.PositionOf(b);
                float off = math.distance(p, at);
                bool overlaps = off < size * 2f + 1f;   // 겹치는 자리에는 하나 더 놓지 않는다
                if (off > 15f || (!overlaps && math.distance(p, from) >= own + fromRadius)) continue;
                if (best == Entity.Null || _field.BuildingOf(b).Complete && !_field.BuildingOf(best).Complete) best = b;
            }
            if (best == Entity.Null) best = _field.SpawnBuilding(BuildingKind.Storehouse, Me, at);
            _field.CompleteNow(best);
            return _field.PositionOf(best);
        }

        float2 EnsureFirstStore()
        {
            float2 home = TutorialMaps.Start;
            foreach (var b in _field.BuildingsOf(Me))
                if (_field.BuildingOf(b).Kind == BuildingKind.CommandCenter) home = _field.PositionOf(b);
            return EnsureStore(At(TutorialMissions.M3Store1), home, BuildingCatalog.CommandCenter.SupplyRadius);
        }

        bool Connected(Entity store)
        {
            if (store == Entity.Null) return false;
            var at = _field.PositionOf(store);
            foreach (var s in _field.SupplySourcesOf(Me))
                if (math.distance(s.Position, at) < 0.5f) return true;
            return false;
        }

        bool InSupply(float2 p)
        {
            foreach (var s in _field.SupplySourcesOf(Me))
                if (math.distance(s.Position, p) <= s.Radius) return true;
            return false;
        }

        static float2 At(float ahead, float left = 0f) => TutorialMaps.At(ahead, left);

        static readonly (float Ahead, float Left)[] QueueRings = { (100f, 30f), (125f, 0f), (100f, -30f) };

        bool IsDone()
        {
            switch (Mission * 10 + Step)
            {
                case 11: return _panned > PanGoal && _zoomed;
                case 12: return _rotated > RotateGoal;
                case 13: return Selected(SquadUnits(0));
                case 14: return SquadIn(0, At(40f), TutorialMissions.RingRadius);
                case 15: return _sprinted && SquadIn(0, At(80f), TutorialMissions.RingRadius);
                case 16:
                {
                    foreach (var u in SquadUnits(0))
                        if (_field.QueueOf(u) is OrderQueue q && q.Steps.Count >= 2) { _queued = true; break; }   // 첫 곳을 Shift 없이 눌렀으면 예약은 둘뿐이다
                    for (int i = 0; i < QueueRings.Length; i++)
                        _reached[i] |= SquadIn(0, At(QueueRings[i].Ahead, QueueRings[i].Left), TutorialMissions.RingRadius);
                    return _queued && _reached.All(r => r);
                }
                case 17: return GuideChecks.AnyAttackMove(_field, Me);
                case 18: return EnemiesGone();

                case 21: return _field.RallyPointOf(_setup.Barracks) is float2 p && math.distance(p, TutorialMissions.M2Rally) <= TutorialMissions.RingRadius;
                case 22: return _field.RallySquadOf(_setup.Barracks) == 1;
                case 23:
                {
                    int spears = _field.UnitsOf(Me).Count(u => _field.TypeOf(u)?.Id == UnitCatalog.Spearman.Id);
                    return spears + _field.QueuedBatches(_setup.Barracks, UnitCatalog.Spearman) * EconomyRules.BatchSize >= 8;
                }
                case 24: return SquadUnits(1).Count >= TutorialMissions.M2Squad2Goal && !SquadUnits(1).Any(_field.IsJoining) && !SquadUnits(1).Any(_field.IsGoingToRally);
                case 25: return _field.SquadsOf(Me).Squads.Count > 1 && _field.SquadsOf(Me).Squads[1].Formation == FormationKind.Line;
                case 26: return AttackMoving(SquadUnits(0)) && AttackMoving(SquadUnits(1));
                case 27: return EnemiesGone();

                case 31: return SquadIn(0, At(TutorialMissions.M3Goal), TutorialMissions.RingRadius);
                case 32: return _fed;
                case 33: return Connected(StoreNear(At(TutorialMissions.M3Store1)));
                case 34: return Connected(StoreNear(At(TutorialMissions.M3Store2))) && CenterOf(SquadUnits(0)) is float2 c && InSupply(c);
                case 35:
                {
                    bool front = Connected(StoreNear(At(TutorialMissions.M3Store2)));
                    NeedsRebuild = !front;
                    return EnemiesGone() && front;
                }

                case 41: return SquadIn(0, _setup.EscortAt, TutorialMaps.EscortRadius) && SquadIn(1, _setup.EscortAt, TutorialMaps.EscortRadius);
                case 42: return _setup.Catapults.Any(_field.IsAlive) && _selected.Count > 0 && _selected.All(_field.IsSiege);
                case 43: return _setup.Catapults.Any(u => _field.IsAlive(u) && _field.TargetOf(u) == _setup.Fort);
                case 44: return FortFallen() || EnemiesGone();
                case 45: return FortFallen();
            }
            return false;
        }

        bool AttackMoving(List<Entity> units) => units.Count > 0 && units.Any(u => _field.OrderOf(u).Kind == OrderKind.AttackMove && !_field.OrderOf(u).Patrolling);

        /// <summary>
        /// 미션 2 의 훈련 돕기: 편입 부대를 바꾸기 전에 뽑은 병력을 2번 부대로 옮기고, 다음 한 묶음 값이 모자라면 채운다
        /// (다른 데 썼거나 수레가 식량을 싣고 나가도 막히지 않게). 시킬 만큼 시켰거나, 모두 합쳐 네 묶음 값을 채웠으면
        /// 더 채우지 않는다 (식량이 끝없이 생기지 않게).
        /// </summary>
        void HelpTraining()
        {
            var roster = _field.SquadsOf(Me);
            foreach (var u in _field.UnitsOf(Me).Where(u => _field.TypeOf(u)?.Id == UnitCatalog.Spearman.Id || _field.TypeOf(u)?.Id == UnitCatalog.Archer.Id).ToList())
                roster.MoveTo(u, 1);
            bool spears = Step == 3;
            int coming = _field.QueueLength(_setup.Barracks) * EconomyRules.BatchSize;
            if (spears || Squad2Count + coming < TutorialMissions.M2Squad2Goal)
                _trainingAid = _field.TopUp(Me, EconomyRules.BatchPrice(spears ? UnitCatalog.Spearman : UnitCatalog.Archer), _trainingAid);
        }

        static Cost TrainingAid()
        {
            Cost spear = EconomyRules.BatchPrice(UnitCatalog.Spearman) * 2f, archer = EconomyRules.BatchPrice(UnitCatalog.Archer) * 2f;
            return new Cost(spear.Food + archer.Food, spear.Wood + archer.Wood, spear.Stone + archer.Stone);
        }

        /// <summary>
        /// 미션 3: 부대가 처음 보급 범위를 벗어나면 식량을 빠르게 줄여 수레가 내려 줄 만큼만 남긴다 (범위 안에서는 팀 식량으로 바로 가득 찬다).
        /// </summary>
        void DrainSquadFood()
        {
            var squad = _field.SquadsOf(Me).Squads[0];
            if (!squad.BeyondSupply) return;
            float goal = squad.FoodCapacity * TutorialMissions.M3SquadFood;
            float step = squad.FoodCapacity * (1f - TutorialMissions.M3SquadFood) * SimTime.TickSeconds / TutorialMissions.M3DrainSeconds;
            if (squad.Food > goal) squad.SetFood(math.max(goal, squad.Food - step));
            _drained = squad.Food <= goal;
        }

        /// <summary>미션 3: 범위 밖에서 부대 식량이 늘었으면 수레가 내린 것이다. 가는 길에 만나도 되게 1단계부터 본다.</summary>
        void NoteFed()
        {
            var squad = _field.SquadsOf(Me).Squads[0];
            _fed |= squad.BeyondSupply && _lastFood >= 0f && squad.Food > _lastFood + 1f;
            _lastFood = squad.BeyondSupply ? squad.Food : -1f;
        }

        /// <summary>산성이 무너졌거나 우리 것이 됐는지.</summary>
        bool FortFallen() => !_field.IsBuilding(_setup.Fort) || _field.TeamOf(_setup.Fort) == Me;

        void DoSkip()
        {
            switch (Mission * 10 + Step)
            {
                case 22: _field.SetRallySquad(_setup.Barracks, 1); break;
                case 23: case 24: FillSquad2(Mission * 10 + Step == 23); break;
                case 25: _field.ApplyFormation(Me, SquadUnits(1), FormationKind.Line); break;
                case 31: _field.IssueMoveKeepingFormation(Me, SquadUnits(0), At(TutorialMissions.M3Goal)); break;
                case 33: EnsureFirstStore(); break;
                case 34: EnsureStore(At(TutorialMissions.M3Store2), EnsureFirstStore(), BuildingCatalog.Storehouse.SupplyRadius); break;   // 첫 저장소가 그사이 부서졌어도 이어지게
                case 43: _field.IssueAttack(_setup.Catapults.Where(_field.IsAlive).ToList(), _setup.Fort); break;
            }
        }

        /// <summary>미션 2: 모자란 창병(spearsOnly 면 창병만)·궁병을 집결 지점에 바로 놓아 2번 부대에 넣는다.</summary>
        void FillSquad2(bool spearsOnly)
        {
            HelpTraining();   // 1번 부대로 간 병력부터 옮긴다
            var roster = _field.SquadsOf(Me);
            var at = _field.RallyPointOf(_setup.Barracks) ?? TutorialMissions.M2Rally;
            var forward = math.normalize(-TutorialMaps.Start);
            foreach (var (type, goal) in new[] { (UnitCatalog.Spearman, 8), (UnitCatalog.Archer, spearsOnly ? 0 : 8) })
            {
                int have = _field.UnitsOf(Me).Count(u => _field.TypeOf(u)?.Id == type.Id) + _field.QueuedBatches(_setup.Barracks, type) * EconomyRules.BatchSize;
                for (int i = have; i < goal; i++)
                {
                    var u = _field.Spawn(type, Me, _field.Terrain.NearestPassable(at + new float2(i % 4, i / 4) * PlaySession.FormationSpacing), forward);
                    roster.EnlistNew(u, s => s.Index == 1, 1);
                }
            }
        }

        /// <summary>미션 3 의 5단계: 단검병 8기가 앞 230m 에 나타나 앞 저장소로 공격 이동한다.</summary>
        void SendRaid()
        {
            _raidSent = true;
            var forward = math.normalize(-TutorialMaps.Start);
            var raid = new List<Entity>();
            foreach (var offset in Formation.Grid(8, PlaySession.FormationSpacing, -forward))
                raid.Add(_field.Spawn(UnitCatalog.Dagger, Enemy, _field.Terrain.NearestPassable(At(TutorialMissions.M3Raid) + offset), -forward));
            _setup.Enemies.AddRange(raid);
            _field.IssueAttackMove(raid, At(TutorialMissions.M3Store2));
        }

        void UpdateMarks()
        {
            _marks.Clear();
            float r = TutorialMissions.RingRadius;
            switch (Mission * 10 + Step)
            {
                case 14: _marks.Add(new MissionMark(At(40f), r)); break;
                case 15: _marks.Add(new MissionMark(At(80f), r)); break;
                case 16:
                    for (int i = 0; i < QueueRings.Length; i++) _marks.Add(new MissionMark(At(QueueRings[i].Ahead, QueueRings[i].Left), r, _reached[i]));
                    break;
                case 17: _marks.Add(new MissionMark(At(TutorialMissions.M1Enemy), r)); break;
                case 21: _marks.Add(new MissionMark(TutorialMissions.M2Rally, r)); break;
                case 26: _marks.Add(new MissionMark(At(TutorialMissions.M2Enemy), r)); break;
                case 31: _marks.Add(new MissionMark(At(TutorialMissions.M3Goal), r)); break;
                case 33: _marks.Add(new MissionMark(At(TutorialMissions.M3Store1), r)); break;
                case 34: _marks.Add(new MissionMark(At(TutorialMissions.M3Store2), r)); break;
                case 35: if (NeedsRebuild) _marks.Add(new MissionMark(At(TutorialMissions.M3Store2), r)); break;
                case 41: _marks.Add(new MissionMark(_setup.EscortAt, TutorialMaps.EscortRadius)); break;
            }
        }
    }
}
