using System;
using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace PJ1.Simulation
{
    /// <summary>첫 게임 안내의 할 일 (순서대로).</summary>
    public enum GuideTask : byte
    {
        Farm, Barracks, Train, Formation, AttackMove, Sprint, Fortress, Supply, DestroyCommand,
        Done,
    }

    /// <summary>
    /// 첫 게임 안내 (사용자 결정 2026-12-23, docs/game-design.md 13-9 A): 할 일을 한 줄씩 보여 주고, 해낸 것을 감지하면 다음 줄로 넘어간다.
    /// 전장을 읽기만 한다 (<see cref="Battlefield.Ticked"/> 구독). 이미 해낸 일은 차례가 오면 바로 넘어간다.
    /// </summary>
    public sealed class FirstGameGuide : IDisposable
    {
        public const int TrainGoal = 5;
        public const int CheckIntervalTicks = 10;

        readonly Battlefield _field;
        readonly byte _team;
        readonly Dictionary<Entity, UnitOrder> _marching = new Dictionary<Entity, UnitOrder>();
        FormationKind[] _formations;
        FormationKind _armyFormation;

        public FirstGameGuide(Battlefield field, byte team)
        {
            _field = field;
            _team = team;
            _field.Ticked += OnTick;
        }

        public void Dispose() => _field.Ticked -= OnTick;

        /// <summary>지금 할 일.</summary>
        public GuideTask Step { get; private set; } = GuideTask.Farm;
        public bool Finished => Step == GuideTask.Done;

        /// <summary>할 일 수 (Done 은 빼고).</summary>
        public static int StepCount => (int)GuideTask.Done;

        /// <summary>할 일이 넘어갈 때 (방금 해낸 일).</summary>
        public event Action<GuideTask> Completed;

        /// <summary>이 할 일을 건너뛴다 (화면의 "건너뛰기").</summary>
        public void Skip() => Advance();

        void OnTick()
        {
            if (Finished) return;
            // 뛰기는 두 번 클릭 사이(0.3초 남짓)의 행군 상태를 봐야 해서 매 틱, 나머지는 가끔 본다
            if (Step != GuideTask.Sprint && _field.TickNumber % CheckIntervalTicks != 0) return;
            if (!IsDone(Step)) return;
            var done = Step;
            Advance();
            Completed?.Invoke(done);
        }

        void Advance()
        {
            if (Finished) return;
            Step++;
            _marching.Clear();
            _formations = null;
        }

        bool IsDone(GuideTask task)
        {
            switch (task)
            {
                case GuideTask.Farm: return HasBuilding(BuildingKind.Farm);
                case GuideTask.Barracks: return HasBuilding(BuildingKind.Barracks);
                case GuideTask.Train: return SoldierCount() >= TrainGoal;
                case GuideTask.Formation: return FormationChanged();
                case GuideTask.AttackMove: return AnyAttackMove();
                case GuideTask.Sprint: return AnySprint();
                case GuideTask.Fortress: return HasBuilding(BuildingKind.Fortress, complete: false);   // 짓기 시작하면 된다 (완성은 오래 걸림)
                case GuideTask.Supply: return HasBuilding(BuildingKind.Storehouse);
                case GuideTask.DestroyCommand: return _field.GameOver && _field.Winner == _team;
                default: return false;
            }
        }

        bool HasBuilding(BuildingKind kind, bool complete = true)
        {
            foreach (var e in _field.BuildingsOf(_team))
            {
                var b = _field.BuildingOf(e);
                if (b.Kind == kind && (b.Complete || !complete)) return true;
            }
            return false;
        }

        bool IsSoldier(Entity unit) => _field.TypeOf(unit)?.Id != UnitCatalog.Worker.Id && !_field.IsScoutUnit(unit) && !_field.IsSupplyCart(unit) && !_field.IsSiege(unit);

        int SoldierCount()
        {
            int n = 0;
            foreach (var u in _field.UnitsOf(_team))
                if (IsSoldier(u)) n++;
            return n;
        }

        /// <summary>이 할 일이 시작된 뒤 부대 진형이나 전군 진형을 바꿨는지.</summary>
        bool FormationChanged()
        {
            var roster = _field.SquadsOf(_team);
            if (_formations == null)
            {
                _formations = new FormationKind[roster.Squads.Count];
                for (int i = 0; i < _formations.Length; i++) _formations[i] = roster.Squads[i].Formation;
                _armyFormation = roster.ArmyFormation;
                return false;
            }
            if (roster.ArmyFormation != _armyFormation) return true;
            for (int i = 0; i < _formations.Length && i < roster.Squads.Count; i++)
                if (roster.Squads[i].Formation != _formations[i]) return true;
            return false;
        }

        bool AnyAttackMove()
        {
            foreach (var u in _field.UnitsOf(_team))
                if (_field.OrderOf(u).Kind == OrderKind.AttackMove && !_field.OrderOf(u).Patrolling && !_field.IsJoining(u) && !_field.OrderOf(u).Sally && !_field.OrderOf(u).Returning && IsSoldier(u)) return true;
            return false;
        }

        /// <summary>함께 행군하던(속도 제한이 있던) 유닛이 같은 명령 그대로 제한만 풀렸으면 뛰기다 (<see cref="Battlefield.Sprint"/>).</summary>
        bool AnySprint()
        {
            foreach (var u in _field.UnitsOf(_team))
            {
                var order = _field.OrderOf(u);
                bool moving = order.Kind == OrderKind.Move || order.Kind == OrderKind.AttackMove;
                if (moving && order.GroupSpeed > 0f) { _marching[u] = order; continue; }
                if (!_marching.TryGetValue(u, out var before)) continue;
                if (moving && !order.Retreating && order.Kind == before.Kind && math.all(order.Slot == before.Slot)) return true;
                _marching.Remove(u);
            }
            return false;
        }

        /// <summary>화면에 띄우는 한 줄 (무엇을, 어떻게). keyOf = 짓는 건물의 지금 단축키, squadKey = 첫 부대를 고르는 키 (키 설정 13-21, 없으면 기본 키).</summary>
        public static (string Title, string How) Text(GuideTask task, System.Func<BuildingKind, string> keyOf = null, string squadKey = "F1") => task switch
        {
            GuideTask.Farm => (Lang.T("밭 짓기"), Lang.F($"오른쪽 아래 건설 판에서 밭({keyOf?.Invoke(BuildingKind.Farm) ?? "F"})을 고르고, 사령부 근처 풀밭을 클릭하세요. 밭은 저절로 식량을 만듭니다.")),
            GuideTask.Barracks => (Lang.T("병영 짓기"), Lang.F($"건설 판에서 병영({keyOf?.Invoke(BuildingKind.Barracks) ?? "B"})을 고르고, 빈 풀밭을 클릭하세요. 병력은 병영에서 나옵니다.")),
            GuideTask.Train => (Lang.F($"병력 {TrainGoal}기 훈련"), Lang.T("완성된 병영을 클릭하고 오른쪽 아래에서 병종을 고르세요.")),
            GuideTask.Formation => (Lang.T("부대 진형 바꾸기"), Lang.F($"{squadKey} 로 첫 부대를 고르고, 진형 버튼을 하나 눌러 보세요.")),
            GuideTask.AttackMove => (Lang.T("공격 이동"), Lang.T("부대를 고르고 A, 가려는 곳을 왼쪽 클릭하세요. 가다가 적을 만나면 싸웁니다.")),
            GuideTask.Sprint => (Lang.T("행군과 뛰기"), Lang.T("부대를 고르고 땅을 오른쪽 클릭하면 줄을 맞춰 걷고, 빠르게 두 번 클릭하면 뛰어갑니다. 두 번 클릭해 보세요.")),
            GuideTask.Fortress => (Lang.T("산성 짓기"), Lang.F($"건설 판에서 산성({keyOf?.Invoke(BuildingKind.Fortress) ?? "G"})을 고르고, 높은 산 위를 클릭하세요. 성 안 아군은 피해를 덜 받습니다.")),
            GuideTask.Supply => (Lang.T("보급 범위 넓히기"), Lang.F($"건설 판에서 저장소({keyOf?.Invoke(BuildingKind.Storehouse) ?? "V"})를 골라 지으세요. 보급 범위 밖 부대에는 수레가 저절로 식량을 나르지만, 끊기면 굶주립니다.")),
            GuideTask.DestroyCommand => (Lang.T("적 사령부 부수기"), Lang.T("정찰대로 적 본진을 찾고, 부대를 모아 사령부를 부수세요.")),
            _ => (Lang.T("안내를 모두 마쳤습니다"), Lang.T("이제 자유롭게 플레이하세요.")),
        };
    }
}
