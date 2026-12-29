using System.Collections.Generic;
using System.Linq;
using PJ1.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PJ1.Presentation
{
    /// <summary>
    /// 유닛 선택과 명령 (Godot SelectionController 의 1차 옮김).
    /// · 왼쪽 드래그: 사각형 안 내 유닛 선택 (Shift: 더하기) · 왼쪽 클릭: 가까운 내 유닛 하나 (Shift: 더하기/빼기)
    /// · 오른쪽 클릭(누른 뒤 끌지 않고 뗌): 적 위면 공격, 땅이면 이동. 좌우로 끌면 카메라 회전(<see cref="RtsCameraController"/>)이라 명령하지 않는다
    /// · A 다음 왼쪽 클릭: 공격 이동 · S: 정지 · Esc: A 취소 · Ctrl+A: 전군 선택 (보급 수레 빼고 내 병력 전부)
    /// 실제 마우스·키보드 처리는 <see cref="Update"/> 에만 있고, 판정·명령은 화면 좌표를 받는 공개 메서드라
    /// 자동 테스트가 마우스 없이 같은 경로를 부른다.
    /// </summary>
    public sealed class SelectionController : MonoBehaviour
    {
        /// <summary>이만큼(픽셀) 움직여야 클릭이 아니라 드래그로 본다.</summary>
        public const float DragThreshold = 6f;

        /// <summary>클릭으로 유닛을 고를 때 화면 거리 (픽셀).</summary>
        public const float PickRadius = 14f;

        /// <summary>선택된 내 유닛 (죽은 유닛은 매 프레임 빠진다).</summary>
        public IReadOnlyList<Entity> Selected => _selected;

        /// <summary>드래그 중인 화면 사각형 (화면 좌표, 왼쪽 아래 원점). 끌고 있지 않으면 null.</summary>
        public Rect? DragRect { get; private set; }

        /// <summary>A 를 눌러 공격 이동 지점을 기다리는 중.</summary>
        public bool PendingAttackMove { get; private set; }

        public Camera Camera { get; private set; }

        private PlayGame _game;
        private readonly List<Entity> _selected = new List<Entity>();
        private readonly HashSet<Entity> _selectedSet = new HashSet<Entity>();
        private Vector2? _dragStart;
        private Vector2? _rightStart;    // 오른쪽 버튼을 누른 화면 지점 (HUD 가 가져갔으면 null)
        private bool _rightDragged;      // 누른 뒤 좌우로 문턱을 넘게 끌었는지 (= 카메라 회전)
        private float _lastCommandTime = -10f;   // 뛰기 판정: 바로 앞 명령의 시각·화면 자리·버튼(왼쪽 = A+클릭)
        private Vector2 _lastCommandPos;
        private bool _lastCommandLeft;

        /// <summary>명령 두 번(뛰기)으로 볼 시간 간격 (초)·거리 (픽셀) — 설계 12장 "행군과 뛰기".</summary>
        public const float SprintClickSeconds = 0.35f, SprintClickPixels = 30f;

        public void Init(PlayGame game, Camera camera)
        {
            _game = game;
            Camera = camera;
            if (camera != null && camera.TryGetComponent(out RtsCameraController rts)) rts.Selection = this;   // 고른 유닛이 있으면 우클릭 두 번 = 뛰기 (화면 되돌리기 아님)
        }

        private Battlefield Field => _game != null ? _game.Battlefield : null;

        // ── 화면 ↔ 지면 ───────────────────────────────────────

        /// <summary>지면 위치(높이 포함)의 화면 좌표. 카메라 뒤면 null.</summary>
        public Vector2? ScreenOf(float2 ground)
        {
            var p = Camera.WorldToScreenPoint(new Vector3(ground.x, _game.HeightAt(ground), ground.y));
            return p.z > 0 ? new Vector2(p.x, p.y) : null;
        }

        /// <summary>화면 좌표가 가리키는 지면 위치. 높이를 반영해 몇 번 다시 맞춘다.</summary>
        public float2? GroundAt(Vector2 screen)
        {
            var ray = Camera.ScreenPointToRay(new Vector3(screen.x, screen.y, 0f));
            float h = 0f;
            float2 hit = default;
            for (int i = 0; i < 4; i++)
            {
                if (!new Plane(Vector3.up, new Vector3(0, h, 0)).Raycast(ray, out float t)) return null;
                var p = ray.GetPoint(t);
                hit = new float2(p.x, p.z);
                h = _game.HeightAt(hit);
            }
            var map = _game.Map;
            return math.clamp(hit, new float2(-map.HalfWidth, -map.HalfHeight), new float2(map.HalfWidth, map.HalfHeight));
        }

        // ── 선택 ─────────────────────────────────────────────

        /// <summary>화면 사각형 안의 내 유닛을 고른다. additive 면 지금 선택에 더한다. 고른 수를 돌려준다.</summary>
        public int SelectInRect(Rect screenRect, bool additive)
        {
            if (!additive) ClearSelection();
            Version++;
            int added = 0;
            foreach (var u in Field.Units())
            {
                if (u.Team != _game.PlayerTeam) continue;
                if (ScreenOf(u.Position) is not { } s || !screenRect.Contains(s)) continue;
                if (_selectedSet.Add(u.Entity))
                {
                    _selected.Add(u.Entity);
                    added++;
                }
            }
            return added;
        }

        /// <summary>
        /// 화면 지점에 가장 가까운 내 유닛 하나를 고른다 (<see cref="PickRadius"/> 안). additive 면 더하거나(없으면) 뺀다(있으면).
        /// 아무것도 없으면 additive 가 아닐 때 선택을 비운다.
        /// </summary>
        public Entity ClickSelect(Vector2 screen, bool additive)
        {
            var hit = Pick(screen, mine: true);
            if (!additive) ClearSelection();
            Version++;
            if (hit == Entity.Null) return hit;
            if (_selectedSet.Add(hit)) _selected.Add(hit);
            else if (additive)
            {
                _selectedSet.Remove(hit);
                _selected.Remove(hit);
            }
            return hit;
        }

        public void ClearSelection()
        {
            _selected.Clear();
            _selectedSet.Clear();
            Version++;
        }

        /// <summary>선택이 바뀔 때마다 오르는 번호 (HUD 가 부대 단위로 넓힐 때를 알기 위해).</summary>
        public int Version { get; private set; }

        /// <summary>전군 선택: 보급 수레를 뺀 내 병력 전부를 고른다. 고른 수를 돌려준다.</summary>
        public int SelectArmy()
        {
            SetSelection(Field.Units()
                .Where(u => u.Team == _game.PlayerTeam && u.Core.TypeId != SupplyCartRules.TypeId)
                .Select(u => u.Entity));
            return _selected.Count;
        }

        /// <summary>선택을 이 유닛들로 바꾼다 (부대 단위 선택·부대 카드).</summary>
        public void SetSelection(IEnumerable<Entity> units)
        {
            _selected.Clear();
            _selectedSet.Clear();
            foreach (var u in units)
                if (_selectedSet.Add(u)) _selected.Add(u);
            Version++;
        }

        /// <summary>화면 지점에 가장 가까운 유닛 (mine: 내 유닛만 / 아니면 적만). 없으면 Entity.Null.</summary>
        public Entity Pick(Vector2 screen, bool mine)
        {
            var best = Entity.Null;
            float bestDist = PickRadius * PickRadius;
            byte me = _game.PlayerTeam;
            var vision = Field.VisionOf(me);
            foreach (var u in Field.Units())
            {
                if ((u.Team == me) != mine) continue;
                // 안개 속·숨은 적은 고르지 않는다 (미니맵과 같은 판정) — 우클릭이 공격 대신 이동이 되게
                if (!mine && (!vision.IsVisible(u.Position) || u.IsHiddenFrom(me))) continue;
                if (ScreenOf(u.Position) is not { } s) continue;
                float d = (s - screen).sqrMagnitude;
                if (d < bestDist)
                {
                    bestDist = d;
                    best = u.Entity;
                }
            }
            return best;
        }

        // ── 명령 ─────────────────────────────────────────────

        /// <summary>오른쪽 클릭: 적 위면 그 적을 공격, 아니면 그 지점으로 이동. 명령을 내렸으면 true.</summary>
        public bool CommandAt(Vector2 screen)
        {
            PruneDead();
            if (_selected.Count == 0)   // 병영·마구간을 골랐으면 집결 지점 (13-20)
                return GameHud.Instance != null && GroundAt(screen) is { } point && GameHud.Instance.SetRallyAt(point);
            if (_selected.All(Field.IsSupplyCart)) return false;   // 보급 수레는 스스로 움직인다
            var enemy = Pick(screen, mine: false);
            if (enemy != Entity.Null)
            {
                OrderAttack(_selected, enemy);
                return true;
            }
            if (GroundAt(screen) is not { } ground) return false;
            // 공성 병기를 골랐고 보이는 적 건물을 가리키면 모두 그 건물을 친다
            if (_selected.Any(Field.IsSiege) && EnemyBuildingAt(ground) is var target && target != Entity.Null)
            {
                OrderAttack(_selected, target);
                CommandMarkers.Notify(ground, CommandMarkKind.AttackMove, _selected);
                return true;
            }
            OrderMove(_selected, ground, attackMove: false);   // 부대 단위로 골랐으면 부대·전군 진형을 지킨다
            CommandMarkers.Notify(ground, CommandMarkKind.Move, _selected);
            return true;
        }

        /// <summary>Shift 를 누르고 있는지: 누르고 내린 명령은 차례 끝에 붙는다 (명령 예약, 13-20).</summary>
        public static bool ShiftHeld => Keyboard.current != null && (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);

        /// <summary>이동·공격 이동: Shift 면 차례 끝에, 아니면 바로 (차례는 지워진다). 진형은 그대로 지킨다.</summary>
        public void OrderMove(IReadOnlyList<Entity> units, float2 ground, bool attackMove)
        {
            if (ShiftHeld) Field.QueueOrder(_game.PlayerTeam, units, new QueuedOrder { Kind = attackMove ? QueuedOrderKind.AttackMove : QueuedOrderKind.Move, At = ground });
            else Field.IssueMoveKeepingFormation(_game.PlayerTeam, units, ground, attackMove);
        }

        /// <summary>대상 공격: Shift 면 차례 끝에, 아니면 바로.</summary>
        public void OrderAttack(IReadOnlyList<Entity> units, Entity target)
        {
            if (ShiftHeld) Field.QueueOrder(_game.PlayerTeam, units, new QueuedOrder { Kind = QueuedOrderKind.Attack, Target = target });
            else Field.IssueAttack(units, target);
        }

        /// <summary>이 지면 위의 지금 보이는 적 건물 (가장 가까운 것). 없으면 Entity.Null.</summary>
        Entity EnemyBuildingAt(Unity.Mathematics.float2 ground)
        {
            var vision = Field.VisionOf(_game.PlayerTeam);
            var best = Entity.Null;
            float bestDist = float.MaxValue;
            foreach (var b in Field.AllBuildingEntities())
            {
                if (Field.TeamOf(b) == _game.PlayerTeam) continue;
                float d = Unity.Mathematics.math.distance(Field.PositionOf(b), ground);
                if (d > Field.BuildingOf(b).Radius || d >= bestDist || !vision.IsVisible(Field.PositionOf(b))) continue;
                bestDist = d;
                best = b;
            }
            return best;
        }

        /// <summary>공격 이동 (가는 길에 만난 적과 싸우며 간다). 명령을 내렸으면 true.</summary>
        public bool AttackMoveAt(Vector2 screen)
        {
            PendingAttackMove = false;
            PruneDead();
            if (_selected.Count == 0 || GroundAt(screen) is not { } ground) return false;
            OrderMove(_selected, ground, attackMove: true);
            CommandMarkers.Notify(ground, CommandMarkKind.AttackMove, _selected);
            return true;
        }

        /// <summary>
        /// 끌지 않은 오른쪽 클릭 (A 대기 중의 왼쪽 클릭은 left): 바로 앞 명령과 같은 버튼으로 가깝고 빠르게 다시 눌렀으면
        /// 그 명령을 뛰기로 바꾸고(새 명령 없음), 아니면 새 명령을 낸다. 세 번째 클릭은 다시 새 명령. 명령·뛰기를 했으면 true.
        /// </summary>
        public bool ClickCommand(Vector2 screen, bool left, float now)
        {
            if (!ShiftHeld && SecondClick(screen, left, now)) return SprintSelected();   // Shift 로 가까운 곳을 잇달아 찍으면 예약 (뛰기 아님)
            if (!(left ? AttackMoveAt(screen) : CommandAt(screen))) return false;
            _lastCommandTime = now;
            _lastCommandPos = screen;
            _lastCommandLeft = left;
            return true;
        }

        /// <summary>바로 앞 명령과 같은 버튼으로 가깝고 빠르게 다시 눌렀는지. 보고 나면 기록을 지운다.</summary>
        bool SecondClick(Vector2 screen, bool left, float now)
        {
            bool twice = left == _lastCommandLeft && now - _lastCommandTime <= SprintClickSeconds && (screen - _lastCommandPos).magnitude <= SprintClickPixels;
            _lastCommandTime = -10f;
            return twice;
        }

        /// <summary>뛰기: 고른 유닛이 받은 이동·공격 이동을 각자 속도로 바꾼다 (적 공격은 원래 각자 속도).</summary>
        public bool SprintSelected()
        {
            PruneDead();
            if (_selected.Count == 0) return false;
            Field.Sprint(_selected);
            GameSound.Play(SoundKind.Charge, 0.7f);
            CommandMarkers.NotifySprint();
            return true;
        }

        /// <summary>A 를 누르고 지점을 기다리던 것을 그만둔다 (ESC, GameHud 가 부른다).</summary>
        public void CancelAttackMove() => PendingAttackMove = false;

        public void StopSelected()
        {
            PruneDead();
            if (_selected.Count > 0) Field.Stop(_selected);
        }

        /// <summary>자리 지키기 (H): Shift 면 예약 차례 끝에 (각자 제자리에 닿으면 켜짐), 아니면 바로 그 자리에서.</summary>
        public void HoldSelected()
        {
            PruneDead();
            if (_selected.Count == 0) return;
            if (ShiftHeld) Field.QueueOrder(_game.PlayerTeam, _selected, new QueuedOrder { Kind = QueuedOrderKind.Hold });
            else Field.HoldPosition(_selected);
        }

        /// <summary>고른 병력이 모두 지키는 중(또는 닿으면 지킬 예정)인지 (단추를 초록으로).</summary>
        public bool SelectedHolding => _selected.Count > 0 && _selected.All(Field.IsHolding);


        /// <summary>고른 부대(통째로 고른 것만)를 가장 가까운 보급원으로 후퇴시킨다. 안내 글자를 돌려준다 (13-16).</summary>
        public string RetreatSelected()
        {
            PruneDead();
            if (_selected.Count == 0) return null;
            var squads = Field.SplitBySquad(_game.PlayerTeam, _selected).Squads;
            if (squads.Count == 0) return Lang.T("후퇴: 부대 단위로만 할 수 있음");
            int done = 0;
            string reason = null;
            foreach (var squad in squads)
                switch (Field.Retreat(_game.PlayerTeam, squad.Index))
                {
                    case RetreatResult.Ok: done++; break;
                    case RetreatResult.Cooldown: reason = Lang.F($"{Mathf.CeilToInt(Field.RetreatCooldownLeft(squad))}초 뒤에 다시 할 수 있음"); break;
                    case RetreatResult.NoSupply: reason = Lang.T("물러날 보급원이 없음"); break;
                }
            PendingAttackMove = false;
            return done > 0 ? Lang.F($"부대 {done}개 후퇴") : Lang.F($"후퇴: {reason}");
        }

        /// <summary>죽은 유닛을 선택에서 뺀다.</summary>
        public void PruneDead()
        {
            if (Field == null) return;
            for (int i = _selected.Count - 1; i >= 0; i--)
            {
                if (Field.IsAlive(_selected[i])) continue;
                _selectedSet.Remove(_selected[i]);
                _selected.RemoveAt(i);
            }
        }

        // ── 실제 입력 ────────────────────────────────────────

        private void Update()
        {
            if (Field == null || Camera == null) return;
            if (Field.GameOver) { PendingAttackMove = false; return; }   // 판이 끝나면 고르기·명령 불가 (결과 화면 "계속 보기", 13-19)
            if (OptionsMenu.Paused) return;   // 일시정지 중에는 보기만 (13-20)
            PruneDead();
            var mouse = Mouse.current;
            var kb = Keyboard.current;
            bool shift = kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed);

            if (kb != null && !KeyBindings.Capturing)
            {
                bool ctrl = kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
                if (kb.aKey.wasPressedThisFrame && ctrl)
                {
                    SelectArmy();
                    PendingAttackMove = false;
                }
                else if (kb.aKey.wasPressedThisFrame && _selected.Count > 0) PendingAttackMove = true;
                if (kb.sKey.wasPressedThisFrame) StopSelected();
                if (KeyBindings.Pressed(GameKey.Retreat) && RetreatSelected() is { } retreat) GameHud.Announce(retreat);
                if (KeyBindings.Pressed(GameKey.Hold)) HoldSelected();
            }
            if (mouse == null) return;
            var pos = mouse.position.ReadValue();
            UpdateRightClick(mouse, pos);
            // HUD(미니맵·명령 패널·자리 고르기·건물 클릭)가 가져간 클릭은 선택·명령으로 쓰지 않는다
            if ((mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame) && GameHud.TakesClick(pos)) return;
            if (mouse.leftButton.wasPressedThisFrame && !PendingAttackMove && SquadBanners.TryClick(pos, shift)) return;   // 전장 부대 깃발 누르기 = 그 부대 고르기 (graphics-plan 7단계 18번)

            if (mouse.leftButton.wasPressedThisFrame)
            {
                if (PendingAttackMove) ClickCommand(pos, left: true, Time.unscaledTime);
                else if (SecondClick(pos, left: true, Time.unscaledTime)) SprintSelected();   // A+클릭 뒤 빠르게 한 번 더 = 돌격
                else _dragStart = pos;
            }
            if (_dragStart is { } start)
            {
                if (mouse.leftButton.isPressed)
                {
                    if ((pos - start).magnitude >= DragThreshold)
                        DragRect = Rect.MinMaxRect(Mathf.Min(start.x, pos.x), Mathf.Min(start.y, pos.y), Mathf.Max(start.x, pos.x), Mathf.Max(start.y, pos.y));
                }
                else
                {
                    if (DragRect is { } rect) SelectInRect(rect, shift);
                    else ClickSelect(pos, shift);
                    DragRect = null;
                    _dragStart = null;
                }
            }

            if (mouse.rightButton.wasPressedThisFrame && PendingAttackMove)
            {
                PendingAttackMove = false;   // 오른쪽 클릭은 A 취소
                _rightStart = null;
            }
        }

        /// <summary>오른쪽 클릭 명령은 버튼을 뗄 때, 누른 자리에서 좌우로 끌지 않았을 때만 낸다 (끌면 카메라 회전).</summary>
        private void UpdateRightClick(Mouse mouse, Vector2 pos)
        {
            if (mouse.rightButton.wasPressedThisFrame)
            {
                _rightStart = GameHud.TakesClick(pos) ? null : pos;
                _rightDragged = false;
            }
            if (_rightStart is not { } start) return;
            if (Mathf.Abs(pos.x - start.x) >= DragThreshold) _rightDragged = true;
            if (mouse.rightButton.isPressed) return;
            _rightStart = null;
            if (!_rightDragged && !PendingAttackMove) ClickCommand(start, left: false, Time.unscaledTime);
        }
    }
}
