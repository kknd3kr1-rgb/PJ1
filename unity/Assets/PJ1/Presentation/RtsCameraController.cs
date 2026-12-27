using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PJ1.Presentation
{
    /// <summary>
    /// 쿼터뷰 직교 카메라. 비스듬히(35°) 내려다보고, 마우스 오른쪽 버튼을 누른 채 좌우로 끌어 돌리고, 휠로 줌인만 한다 (기본 크기보다 넓게 줌아웃하지 않음).
    /// 방향키·화면 가장자리로 움직이고, 맵 밖으로 나가지 않는다. 카메라는 바라보는 지면 점(Focus)을 기준으로 놓인다.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class RtsCameraController : MonoBehaviour
    {
        /// <summary>내려다보는 각도 (도).</summary>
        public float Pitch = 35f;
        /// <summary>기본(가장 넓은) 화면 세로 절반 크기 (m).</summary>
        public float DefaultSize = 40f;   // 기본(가장 넓은) 줌: 60 은 1m≈7.5px 라 그림이 평균색 얼룩이 됨 → 40 (graphics-rebuild.md 9장 결정 1, 2026-12-21)
        /// <summary>가장 가까운 줌 (m).</summary>
        public float MinSize = 12f;
        /// <summary>오른쪽 끌기 회전 감도 (도/픽셀). 끌지 않고 떼면 오른쪽 클릭 명령이다 (<see cref="SelectionController.DragThreshold"/>).</summary>
        public float RotateDegreesPerPixel = 0.3f;
        /// <summary>화면 이동 속도 (화면 세로 크기 배수/초).</summary>
        public float PanSpeed = 1.4f;
        /// <summary>가장자리 스크롤 판정 폭 (픽셀). 0 이면 끈다.</summary>
        public float EdgePixels = 6f;

        /// <summary>정방향(처음) 회전 각도 (도). 오른쪽 클릭을 두 번 빠르게 하면 이 각도로 돌아온다.</summary>
        public const float DefaultYaw = 45f;
        /// <summary>두 번 클릭으로 볼 시간 간격 (초)·거리 (픽셀).</summary>
        public const float DoubleClickSeconds = 0.35f, DoubleClickPixels = 12f;

        public Camera Camera { get; private set; }
        public float3 Focus { get; private set; }
        public float Yaw { get; private set; } = DefaultYaw;

        /// <summary>고른 유닛이 있으면 오른쪽 클릭 두 번은 뛰기라 화면을 되돌리지 않는다 (SelectionController.Init 이 채운다).</summary>
        public SelectionController Selection;

        private float _lastRightClickTime = -10f;
        private Vector2 _lastRightClickPos;

        private float _targetSize;
        private float2 _mapHalf = new float2(256, 256);
        private System.Func<float2, float> _heightAt = _ => 0f;
        private Vector2? _rotateStart;   // 오른쪽 버튼을 누른 화면 지점 (HUD 위에서 누르면 null)
        private float _rotateLastX;
        private bool _rotating;

        /// <summary>지금 오른쪽 끌기로 돌리는 중인지 (선택 쪽이 이때 오른쪽 클릭 명령을 내지 않는다).</summary>
        public bool Rotating => _rotating;

        private void Awake()
        {
            Camera = GetComponent<Camera>();
            Camera.orthographic = true;
            Camera.orthographicSize = _targetSize = DefaultSize;
            Camera.nearClipPlane = 1f;
            Camera.farClipPlane = 2000f;
        }

        public void Init(float2 mapHalf, System.Func<float2, float> heightAt, float2 start)
        {
            _mapHalf = mapHalf;
            _heightAt = heightAt;
            CenterOn(start);
        }

        /// <summary>줌 목표 (직교 크기, MinSize~DefaultSize 로 자른다). 캡처 등 코드에서 줌할 때.</summary>
        public void SetZoom(float size) => _targetSize = math.clamp(size, MinSize, DefaultSize);

        /// <summary>미끄러지는 빠르기 (1/초): 0.2초면 98% 를 간다.</summary>
        public const float GlideRate = 20f;
        private float2? _glide;

        /// <summary>미끄러져 가는 중이면 그 목적지, 아니면 지금 바라보는 곳.</summary>
        public float2 Destination => _glide ?? Focus.xz;

        /// <summary>그 자리로 짧게(약 0.2초) 미끄러져 간다. 다시 부르면 목적지만 바뀌므로 미니맵을 끌어도 곧바로 따라간다.</summary>
        public void GlideTo(float2 ground) => _glide = math.clamp(ground, -_mapHalf, _mapHalf);

        /// <summary>dt 초 뒤의 자리. 25cm 안이면 목적지에 선다.</summary>
        public static float2 GlideStep(float2 from, float2 to, float dt)
        {
            var next = math.lerp(from, to, 1f - math.exp(-GlideRate * dt));
            return math.distancesq(next, to) < 0.0625f ? to : next;
        }

        /// <summary>그 자리로 바로 옮긴다 (미끄러지던 것은 그만둔다).</summary>
        public void CenterOn(float2 ground)
        {
            _glide = null;
            ground = math.clamp(ground, -_mapHalf, _mapHalf);
            Focus = new float3(ground.x, _heightAt(ground), ground.y);
            Place();
        }

        private void Update()
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            float dt = Time.unscaledDeltaTime;
            if (_glide is float2 to)
            {
                var next = GlideStep(Focus.xz, to, dt);
                CenterOn(next);
                if (math.any(next != to)) _glide = to;
            }
            if (OptionsMenu.Paused || KeyBindings.Capturing)   // 일시정지 중에는 보기만 (13-20): 화면 이동·회전·줌 안 함
            {
                _rotateStart = null;
                _rotating = false;
                return;
            }

            if (mouse != null) RotateByRightDrag(mouse);

            if (mouse != null)
            {
                float wheel = mouse.scroll.ReadValue().y;
                if (wheel != 0f) _targetSize = math.clamp(_targetSize * CameraOptions.ZoomStep(wheel), MinSize, DefaultSize);
            }
            Camera.orthographicSize = Mathf.Lerp(Camera.orthographicSize, _targetSize, 1f - Mathf.Exp(-12f * dt));

            // 화면 이동: 방향키 + 가장자리
            float2 move = float2.zero;
            if (kb != null)
            {
                if (kb.leftArrowKey.isPressed) move.x -= 1;
                if (kb.rightArrowKey.isPressed) move.x += 1;
                if (kb.upArrowKey.isPressed) move.y += 1;
                if (kb.downArrowKey.isPressed) move.y -= 1;
            }
            if (mouse != null && EdgePixels > 0 && CameraOptions.EdgeScroll && Application.isFocused)
            {
                var p = mouse.position.ReadValue();
                if (p.x <= EdgePixels) move.x -= 1;
                if (p.x >= Screen.width - EdgePixels) move.x += 1;
                if (p.y <= EdgePixels) move.y -= 1;
                if (p.y >= Screen.height - EdgePixels) move.y += 1;
            }
            if (math.any(move != 0))
            {
                // 화면 기준 방향을 지면 방향으로 (카메라가 Yaw 만큼 돌아 있다)
                float r = math.radians(Yaw);
                float2 right = new float2(math.cos(r), -math.sin(r));
                float2 forward = new float2(math.sin(r), math.cos(r));
                float2 delta = (right * move.x + forward * move.y) * (Camera.orthographicSize * PanSpeed * CameraOptions.Pan * dt);
                CenterOn(Focus.xz + delta);
            }
            Place();
        }

        /// <summary>오른쪽 버튼을 누른 채 좌우로 문턱 넘게 끌면 돌린다. HUD 위(미니맵 등)에서 누른 것은 돌리지 않는다.</summary>
        private void RotateByRightDrag(Mouse mouse)
        {
            var p = mouse.position.ReadValue();
            if (mouse.rightButton.wasPressedThisFrame)
            {
                _rotateStart = GameHud.TakesClick(p) ? null : p;
                _rotateLastX = p.x;
                _rotating = false;
            }
            if (mouse.rightButton.wasReleasedThisFrame && _rotateStart is { } clicked && !_rotating && (Selection == null || Selection.Selected.Count == 0))
                RightClick(clicked, Time.unscaledTime);
            if (!mouse.rightButton.isPressed)
            {
                _rotateStart = null;
                _rotating = false;
                return;
            }
            if (_rotateStart is not { } start) return;
            if (!_rotating && Mathf.Abs(p.x - start.x) >= SelectionController.DragThreshold) _rotating = true;
            if (_rotating) Yaw = Mathf.Repeat(Yaw + (p.x - _rotateLastX) * RotateDegreesPerPixel * CameraOptions.Rotate, 360f);
            _rotateLastX = p.x;
        }

        /// <summary>
        /// 끌지 않은 오른쪽 클릭 하나를 알린다. 바로 앞 클릭과 가깝고(시간·자리) 빠르면 화면 회전을 정방향으로 되돌리고 true.
        /// 세 번째 클릭이 또 되돌리지 않도록 되돌린 뒤엔 기록을 지운다.
        /// </summary>
        public bool RightClick(Vector2 screen, float now)
        {
            bool twice = now - _lastRightClickTime <= DoubleClickSeconds && (screen - _lastRightClickPos).magnitude <= DoubleClickPixels;
            if (twice)
            {
                Yaw = DefaultYaw;
                Place();
                _lastRightClickTime = -10f;
                return true;
            }
            _lastRightClickTime = now;
            _lastRightClickPos = screen;
            return false;
        }

        /// <summary>회전 각도를 직접 정한다 (테스트·캡처용).</summary>
        public void SetYaw(float yaw) { Yaw = Mathf.Repeat(yaw, 360f); Place(); }

        /// <summary>Focus 를 바라보도록 카메라를 놓는다 (직교라 거리는 가리기만 피하면 된다).</summary>
        private void Place()
        {
            var rot = Quaternion.Euler(Pitch, Yaw, 0f);
            transform.SetPositionAndRotation((Vector3)Focus - rot * Vector3.forward * 400f, rot);
        }

        /// <summary>화면에 보이는 지면 사각형 (여유 margin m 포함). 화면 안 유닛만 그릴 때 쓴다.</summary>
        public Rect VisibleGround(float margin)
        {
            float2 min = new float2(float.MaxValue), max = new float2(float.MinValue);
            var plane = new Plane(Vector3.up, new Vector3(0, Focus.y, 0));
            for (int i = 0; i < 4; i++)
            {
                var ray = Camera.ViewportPointToRay(new Vector3(i & 1, i >> 1, 0));
                if (!plane.Raycast(ray, out float t)) t = 400f;
                var hit = ray.GetPoint(t);
                min = math.min(min, new float2(hit.x, hit.z));
                max = math.max(max, new float2(hit.x, hit.z));
            }
            // 높낮이(최고 7m)로 화면 위아래가 더 보일 수 있어 높이만큼 더 넓힌다
            float extra = margin + TerrainRenderer.CliffHeight / math.tan(math.radians(Pitch));
            return Rect.MinMaxRect(min.x - extra, min.y - extra, max.x + extra, max.y + extra);
        }
    }
}
