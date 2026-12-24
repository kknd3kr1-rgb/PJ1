# 공성 병기 2종 3D 모델 (직접 만든 로우폴리, 외부 에셋 없음) + 움직임 → units.bytes 에 더하기.
# 설계: docs/game-design.md 13-11 (충차: 지붕 덮인 바퀴 수레에 매단 통나무 / 투석기: 바퀴 달린 받침 + 던지는 팔, 쏘기 전 세우기 3초).
#
# 뼈: 사람(NB)·말 탄 사람(NB)·말(NH) 뒤에 공성 뼈 SIEGE_BONES 를 더한다 (뼈 텍스처 폭이 늘어남, 파일 형식·판은 그대로).
#   번호 = 2*NB + NH + SIEGE_BONES.index(이름). 다른 동작 행(idle 등)에서는 모두 제자리(단위 행렬) = 쉬는 자세.
# 동작 (행 추가, 24fps):
#   siege_roll      : 바퀴 한 바퀴 (굴러간 거리 2π×WHEEL_R ≈ 2.83 m 에 한 번). 두 병기 이동에 함께 씀.
#   catapult_deploy : 세우기 3초. 쉬는 자세(팔이 앞 가로대에 기댐 = 접힘) → 팔을 뒤로 감아 내림(장전), 끝에 돌을 올림.
#   catapult_fire   : 장전 자세에서 시작 → 놓기(맞는 순간 = 돌이 떠나는 장면) → 다시 감아 장전. 반복 발사에 그대로 이어진다.
#   ram_hit         : 통나무를 뒤로 당겼다가 앞으로 쳐서(맞는 순간) 제자리로.
# 부품 (종류 2 = 뼈 번호를 그대로 쓰는 부품, 말과 같음):
#   Ram      : 충차 (바퀴 4·받침·기둥·생가죽 지붕·용마루 띠와 깃발(팀 색)·지붕 앞으로 길게 나온 굵은 통나무와 쇠 머리.
#              파란 지붕 수레는 보급 수레와 헷갈려 지붕을 가죽색으로 바꿈, 2026-12-24)
#   Catapult : 투석기 (바퀴 4·받침·기둥과 가로대·꼰 밧줄 묶음·던지는 팔·돌·앞 방패판(팀 색)·깃발(팀 색))
# 크기: 앞 = +z, 땅 = y 0, 모델 단위 ≈ m (말 키 1.54).
# 사용: python -I siege.py <units.bytes>   (bake.py → cart.py → siege.py 순서. 이미 있는 공성 뼈·동작·부품은 바꿔 넣는다)
import sys, os, struct
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from cart import Mesh, WOOD, WOOD_D, WOOD_L, IRON, CLOTH, part_bytes

FPS = 24
SIEGE_BONES = ['Siege_Body', 'Siege_Axle0', 'Siege_Axle1', 'Siege_Arm', 'Siege_Stone', 'Siege_Log']
SIEGE_CLIPS = ('siege_roll', 'catapult_deploy', 'catapult_fire', 'ram_hit')
SIEGE_PARTS = ('Ram', 'Catapult')

HIDE = np.array([0.55, 0.45, 0.36])
ROPE = np.array([0.62, 0.55, 0.40])
STONE = np.array([0.55, 0.54, 0.50])

WHEEL_R, WHEEL_W = 0.45, 0.1
WHEEL_X = 0.95
AXLE_Z = (1.1, -1.1)          # Axle0 = 앞, Axle1 = 뒤
DECK_Y = 0.62

# 투석기 팔: 축 위치, 쉬는(접힌) 각도, 장전 각도 (x 축 회전, + = 앞으로 기울기)
ARM_PIVOT = np.array([0.0, 0.82, -0.1])
ARM_LEN = 2.3
ARM_REST = np.radians(18.0)
ARM_COCK = np.radians(-95.0)   # 쉬는 자세에서 이만큼 뒤로 감는다
# 충차 통나무: 매단 점(지붕 보) 높이, 통나무 높이
LOG_PIVOT = np.array([0.0, 2.0, 0.2])
LOG_Y = 1.15


# ── 행렬 ─────────────────────────────────
def rot_x(a, c):
    c = np.asarray(c, np.float64)
    R = np.eye(4); ca, sa = np.cos(a), np.sin(a)
    R[1, 1], R[1, 2], R[2, 1], R[2, 2] = ca, -sa, sa, ca
    T = np.eye(4); T[:3, 3] = c
    Ti = np.eye(4); Ti[:3, 3] = -c
    return T @ R @ Ti


def smooth(t):
    t = np.clip(t, 0, 1); return t * t * (3 - 2 * t)


def arm_dir(a):
    """x 축 회전 a (0 = 위, + = 앞) 의 팔 방향."""
    return np.array([0.0, np.cos(a), np.sin(a)])


STONE_CUP = None   # 쉬는 자세에서 숟가락 안 돌 자리 (build_catapult 가 정함). 돌은 평소 밧줄 묶음 속(ARM_PIVOT)에 숨겨 둔다.
LOG_L = LOG_PIVOT[1] - LOG_Y   # 줄 길이


def pose(arm=0.0, stone=1.0, log=0.0, wheel=0.0, body=0.0):
    """공성 뼈 행렬 (최종 공간, 바인드 = 쉬는 자세). arm: 쉬는 자세에서 더 돌린 각, wheel: 바퀴 회전각."""
    M = {}
    M['Siege_Body'] = rot_x(body, [0, 0, AXLE_Z[1] - WHEEL_R])
    for k, z in enumerate(AXLE_Z):
        M['Siege_Axle%d' % k] = rot_x(wheel, [0, WHEEL_R, z])
    A = M['Siege_Body'] @ rot_x(arm, ARM_PIVOT)
    M['Siege_Arm'] = A
    # 돌: 0 = 밧줄 묶음 속에 숨김(쉬는 자세 그대로), 1 = 팔의 숟가락 안
    S = np.eye(4)
    if stone > 0.5: S[:3, 3] = STONE_CUP - ARM_PIVOT; S = A @ S
    M['Siege_Stone'] = S
    # 통나무: 앞뒤 두 줄에 매달려 기울지 않고 호를 그리며 옮겨 간다 (+ = 뒤로 당김)
    L = np.eye(4); L[1, 3] = LOG_L * (1 - np.cos(log)); L[2, 3] = -LOG_L * np.sin(log)
    M['Siege_Log'] = L
    return [M[b] for b in SIEGE_BONES]


def clip_frames():
    clips = []
    # 바퀴 한 바퀴 (앞으로 굴러감 = x 축 + 회전)
    n = 24
    clips.append(('siege_roll', [pose(wheel=2 * np.pi * f / n) for f in range(n)], 0.0))
    # 세우기 3초: 0~0.85 감아 내림, 0.9 돌 올림
    n = 72
    fr = []
    for f in range(n):
        t = f / (n - 1)
        fr.append(pose(arm=ARM_COCK * smooth(t / 0.85), stone=1.0 if t >= 0.9 else 0.0))
    clips.append(('catapult_deploy', fr, 0.0))
    # 발사 2.5초: 0~0.12 장전 유지, 0.12~0.2 놓기(가속), 0.2 가로대에 부딪혀 몸체가 들썩, 0.3~0.95 감아 내림, 0.92 돌 올림
    n = 60
    fr = []
    for f in range(n):
        t = f / (n - 1)
        if t < 0.12: a = ARM_COCK
        elif t < 0.2: u = (t - 0.12) / 0.08; a = ARM_COCK * (1 - u * u)
        elif t < 0.3: a = np.radians(-4.0) * np.sin((t - 0.2) / 0.1 * np.pi)   # 가로대에서 조금 튕김
        else: a = ARM_COCK * smooth((t - 0.3) / 0.65)
        jolt = np.radians(1.5) * np.exp(-((t - 0.21) / 0.04) ** 2)
        fr.append(pose(arm=a, stone=1.0 if (t < 0.19 or t >= 0.92) else 0.0, body=jolt))
    clips.append(('catapult_fire', fr, 0.19))
    # 충차 치기 1.75초: 0~0.5 뒤로 당김(+), 0.5~0.6 앞으로 침(-), 맞는 순간 0.58, 0.6~1 흔들리며 제자리
    n = 42
    fr = []
    back, fwd = np.radians(28), np.radians(-12)
    for f in range(n):
        t = f / (n - 1)
        if t < 0.5: a = back * smooth(t / 0.5)
        elif t < 0.6: u = (t - 0.5) / 0.1; a = back + (fwd - back) * u * u
        else: u = (t - 0.6) / 0.4; a = fwd * np.cos(u * np.pi * 1.5) * (1 - u)
        fr.append(pose(log=a))
    clips.append(('ram_hit', fr, 0.58))
    return clips


# ── 모델 ─────────────────────────────────
class SMesh(Mesh):
    def at(self, name):
        self.bone = BASE + SIEGE_BONES.index(name); return self


def wheels(m, seg):
    for k, z in enumerate(AXLE_Z):
        m.at('Siege_Axle%d' % k)
        m.box([-WHEEL_X, WHEEL_R - 0.045, z - 0.045], [WHEEL_X, WHEEL_R + 0.045, z + 0.045], WOOD_D, skip_bottom=False)
        for s in (-1, 1):
            m.wheel(s * WHEEL_X, WHEEL_R, z, WHEEL_R, WHEEL_W, seg, seg >= 8)


def chassis(m, lod, z0=-1.75, z1=1.75, hw=0.72):
    m.at('Siege_Body')
    for s in (-1, 1):   # 긴 옆 들보
        m.box([s * hw - 0.09, DECK_Y - 0.1, z0], [s * hw + 0.09, DECK_Y + 0.08, z1], WOOD_D, top=WOOD)
    for z in ((z0 + 0.1, z1 - 0.1, AXLE_Z[0], AXLE_Z[1]) if lod < 2 else (z0 + 0.1, z1 - 0.1)):   # 가로 들보
        m.box([-hw, DECK_Y - 0.08, z - 0.08], [hw, DECK_Y + 0.06, z + 0.08], WOOD_D, top=WOOD)


def build_ram(lod):
    m = SMesh()
    seg = (12, 8, 6)[lod]
    wheels(m, seg)
    chassis(m, lod, -1.9, 1.9, 0.78)
    m.at('Siege_Body')
    hw, z0, z1 = 0.8, -1.9, 1.9
    top, eave = 2.35, 1.45
    rz1 = 1.35   # 지붕 앞 끝: 받침보다 짧게 해서 통나무 머리가 길게 드러난다
    # 모서리 기둥 + 가운데 기둥, 지붕 보
    posts = (z0 + 0.08, -0.2 if lod < 2 else None, rz1 - 0.08)
    for z in posts:
        if z is None: continue
        for s in (-1, 1):
            m.box([s * hw - 0.07, DECK_Y, z - 0.07], [s * hw + 0.07, eave, z + 0.07], WOOD_D)
    m.box([-0.08, top - 0.12, z0], [0.08, top, rz1], WOOD_D)     # 용마루
    # 지붕: 화살을 막는 두꺼운 생가죽 덮개 (팀 색 아님). 용마루 쪽 띠만 팀 색이라 멀리서 편이 보인다.
    zb, zf = z0 - 0.15, rz1 + 0.15
    ex, ey, ry = hw + 0.18, eave - 0.08, top + 0.06
    band = 0.3   # 비탈에서 팀 색 띠가 차지하는 몫 (용마루부터)
    for s in (-1, 1):
        at = lambda t, z, up=0.0: [s * ex * (1 - t), ey + (ry - ey) * t + up, z]   # t 0 = 처마, 1 = 용마루
        m.poly([at(0, zb), at(0, zf), at(1 - band, zf), at(1 - band, zb)], HIDE, False, [0, 0.5, 0])
        m.poly([at(1 - band, zb), at(1 - band, zf), at(1, zf), at(1, zb)], CLOTH, True, [0, 0.5, 0])
        if lod < 2:
            m.poly([at(0, zb, -0.12), at(0, zf, -0.12), at(0, zf), at(0, zb)], WOOD_D, False, [0, eave, 0])
            # 덮개 이음 띠 (가죽 조각 경계)
            for z in np.linspace(zb + 0.55, zf - 0.55, 4):
                m.poly([at(0, z - 0.03, 0.02), at(0, z + 0.03, 0.02), at(1 - band, z + 0.03, 0.02), at(1 - band, z - 0.03, 0.02)], HIDE * 0.6, False, [0, 0.5, z])
    # 앞·뒤 박공 (나무판, 통나무가 나오는 앞은 아래가 열림)
    for z, dz in ((zf, 1), (zb, -1)):
        m.poly([[-ex, ey, z], [ex, ey, z], [0, ry, z]], WOOD, False, [0, eave, z - dz])
    # 깃발 (팀 색): 지붕 뒤 끝
    if lod < 2:
        m.beam([0, top, z0 + 0.1], [0, top + 1.0, z0 + 0.1], 0.04, 0.04, WOOD_D)
        m.poly([[0, top + 0.98, z0 + 0.1], [0, top + 0.5, z0 + 0.1], [0, top + 0.74, z0 - 0.65]], CLOTH, True, [1, top, z0])
    # 통나무 (매단 점 아래), 쇠 머리, 매단 줄
    m.at('Siege_Log')
    r = 0.25
    lz0, lz1 = -1.6, 3.2
    segl = 8 if lod < 2 else 5
    ang = [2 * np.pi * (k + 0.5) / segl for k in range(segl)]
    ring = lambda z, rr: [[rr * np.cos(t), LOG_Y + rr * np.sin(t), z] for t in ang]
    a, b = ring(lz0, r), ring(lz1 - 0.75, r)
    for k in range(segl):
        j = (k + 1) % segl
        m.poly([a[k], a[j], b[j], b[k]], WOOD_L if k % 2 else WOOD, False, [0, LOG_Y, (lz0 + lz1) / 2])
    m.poly(a, WOOD_D, False, [0, LOG_Y, lz0 + 1])
    # 쇠 머리 (뭉툭한 뿔)
    n0, h = ring(lz1 - 0.75, r * 1.4), ring(lz1 - 0.2, r * 1.4); tip = [0, LOG_Y, lz1]
    for k in range(segl):
        j = (k + 1) % segl
        m.poly([h[k], h[j], tip], IRON, False, [0, LOG_Y, lz1 - 0.5])
        m.poly([n0[k], n0[j], h[j], h[k]], IRON, False, [0, LOG_Y, lz1 - 0.5])
        m.poly([b[k], b[j], n0[j], n0[k]], IRON, False, [0, LOG_Y, lz1])
    if lod < 2:   # 통나무를 감은 쇠 띠
        for z in (1.75, 2.1):
            q0, q1 = ring(z, r * 1.1), ring(z + 0.12, r * 1.1)
            for k in range(segl):
                j = (k + 1) % segl
                m.poly([q0[k], q0[j], q1[j], q1[k]], IRON, False, [0, LOG_Y, z + 0.06])
    # 줄 (매단 점 → 통나무)
    for z in ((-0.9, 1.1) if lod < 2 else (0.2,)):
        for s in (-1, 1):
            m.beam([s * 0.12, LOG_PIVOT[1], z], [s * 0.1, LOG_Y + r * 0.8, z], 0.035, 0.035, ROPE)
    return m


def build_catapult(lod):
    m = SMesh()
    seg = (12, 8, 6)[lod]
    wheels(m, seg)
    chassis(m, lod, -1.7, 1.7, 0.72)
    m.at('Siege_Body')
    # 바닥 판자 (뒤쪽 일꾼 자리)
    m.box([-0.62, DECK_Y + 0.06, -1.6], [0.62, DECK_Y + 0.1, -0.55], WOOD_D, top=WOOD_L)
    # 앞 기둥 2개 + 가로대 (팔이 부딪혀 멈추는 곳, 가죽을 감음)
    stop_y = ARM_PIVOT[1] + 1.55 * np.cos(ARM_REST)
    stop_z = ARM_PIVOT[2] + 1.55 * np.sin(ARM_REST) + 0.12
    for s in (-1, 1):
        m.beam([s * 0.6, DECK_Y, stop_z - 0.05], [s * 0.6, stop_y + 0.25, stop_z], 0.13, 0.13, WOOD_D)
        if lod < 2:   # 버팀대 (앞으로)
            m.beam([s * 0.62, DECK_Y + 0.05, 1.45], [s * 0.6, stop_y - 0.2, stop_z + 0.04], 0.08, 0.08, WOOD_D)
    m.beam([-0.68, stop_y, stop_z], [0.68, stop_y, stop_z], 0.14, 0.14, WOOD)
    if lod < 2:
        m.beam([-0.25, stop_y, stop_z - 0.03], [0.25, stop_y, stop_z - 0.03], 0.2, 0.2, HIDE)   # 가죽 완충
    # 꼰 밧줄 묶음 (팔 축): 옆 들보 사이 가로 원기둥 + 양쪽 쇠 고리
    segr = 10 if lod < 2 else 6
    ang = [2 * np.pi * k / segr for k in range(segr)]
    px, py, pz = ARM_PIVOT
    ring = lambda x, rr: [[x, py + rr * np.cos(t), pz + rr * np.sin(t)] for t in ang]
    a, b = ring(-0.62, 0.2), ring(0.62, 0.2)
    for k in range(segr):
        j = (k + 1) % segr
        m.poly([a[k], a[j], b[j], b[k]], ROPE if k % 2 else ROPE * 0.85, False, [0, py, pz])
    for s in (-1, 1):
        m.box([s * 0.64 - 0.03, py - 0.22, pz - 0.22], [s * 0.64 + 0.03, py + 0.22, pz + 0.22], WOOD_D, skip_bottom=False)
    # 감개 (뒤쪽, 팔을 감아 내리는 굴대와 손잡이)
    if lod < 2:
        wz = -1.45
        m.beam([-0.7, DECK_Y + 0.35, wz], [0.7, DECK_Y + 0.35, wz], 0.12, 0.12, WOOD)
        for s in (-1, 1):
            m.beam([s * 0.66, DECK_Y, wz], [s * 0.66, DECK_Y + 0.42, wz], 0.08, 0.08, WOOD_D)
            m.beam([s * 0.76, DECK_Y + 0.15, wz], [s * 0.76, DECK_Y + 0.55, wz], 0.05, 0.05, WOOD_D)
    # 앞 방패판 (팀 색): 일꾼을 가리는 판, 쿼터뷰에서 넓게 보임
    fz = 1.78
    m.poly([[-0.85, DECK_Y - 0.05, fz], [0.85, DECK_Y - 0.05, fz], [0.85, DECK_Y + 0.75, fz + 0.06], [-0.85, DECK_Y + 0.75, fz + 0.06]], CLOTH, True, [0, DECK_Y, 0])
    if lod < 2:
        for x in (-0.55, 0.0, 0.55):   # 세로 판자 띠
            m.box([x - 0.03, DECK_Y - 0.05, fz + 0.005], [x + 0.03, DECK_Y + 0.76, fz + 0.075], WOOD_D)
    # 깃발 (팀 색): 오른쪽 기둥 위
    if lod < 2:
        fx, fy = 0.6, stop_y + 0.25
        m.beam([fx, fy, stop_z], [fx, fy + 0.7, stop_z], 0.035, 0.035, WOOD_D)
        m.poly([[fx, fy + 0.68, stop_z], [fx, fy + 0.36, stop_z], [fx, fy + 0.52, stop_z - 0.55]], CLOTH, True, [fx + 1, fy, stop_z])
    # 던지는 팔 (쉬는 자세 = 앞 가로대에 기댐)
    m.at('Siege_Arm')
    d = arm_dir(ARM_REST)
    tip = ARM_PIVOT + d * ARM_LEN
    m.beam(ARM_PIVOT - d * 0.25, tip - d * 0.1, 0.16, 0.16, WOOD_L)
    # 숟가락 (돌 담는 곳): 팔 끝 앞면(쉬는 자세에서 앞, 장전하면 위)에 붙은 열린 상자
    nrm = np.array([0.0, -np.sin(ARM_REST), np.cos(ARM_REST)])   # 팔에 수직, 앞쪽
    cup = tip - d * 0.12 + nrm * 0.08
    side = np.array([1.0, 0, 0])
    w, l, h = 0.22, 0.22, 0.12
    bs = [cup + side * sx * w + d * sz * l for sx, sz in ((-1, -1), (1, -1), (1, 1), (-1, 1))]   # 바닥
    cs = [c + nrm * h for c in bs]                                                                 # 테두리
    m.poly(bs, WOOD_D, False, cup - nrm)
    for k in range(4):
        m.poly([bs[k], bs[(k + 1) % 4], cs[(k + 1) % 4], cs[k]], WOOD, False, cup + nrm * h / 2)
    if lod < 2:   # 쇠 띠
        for t in (0.35, 0.7):
            c = ARM_PIVOT + d * (ARM_LEN * t)
            m.box([c[0] - 0.1, c[1] - 0.05, c[2] - 0.1], [c[0] + 0.1, c[1] + 0.05, c[2] + 0.1], IRON, skip_bottom=False)
    # 돌 (숟가락 안, 쏘고 나면 사라짐)
    m.at('Siege_Stone')
    global STONE_CUP
    STONE_CUP = cup + nrm * 0.15
    sc = ARM_PIVOT.copy()   # 바인드 자리 = 밧줄 묶음 속 (묶음 반지름 0.2 안에 숨음)
    r = 0.15
    oct_ = [[r, 0, 0], [-r, 0, 0], [0, r, 0], [0, -r, 0], [0, 0, r], [0, 0, -r]]
    for i in (0, 1):
        for j in (2, 3):
            for k in (4, 5):
                m.poly([sc + oct_[i], sc + oct_[j], sc + oct_[k]], STONE, False, sc)
    return m


# ── units.bytes 읽기·쓰기 ─────────────────
def read(b):
    o = [4]
    def rd(fmt):
        v = struct.unpack_from('<' + fmt, b, o[0]); o[0] += struct.calcsize('<' + fmt); return v
    def rs():
        n, = rd('H'); s = b[o[0]:o[0] + n].decode(); o[0] += n; return s
    ver, nb, nh = rd('iii')
    for _ in range(nb + nh): rs()
    o[0] += nb * 12 * 4
    head_end = o[0]
    rows, width, fps = rd('iif')
    tex = np.frombuffer(b, '<f2', rows * width * 4, o[0]).reshape(rows, width, 4).copy(); o[0] += rows * width * 8
    clips = []
    for _ in range(rd('i')[0]):
        nm = rs(); clips.append((nm,) + rd('iiff' if ver >= 2 else 'iif'))
    spans = []
    for _ in range(rd('i')[0]):
        s0 = o[0]; nm = rs(); kind, nl = rd('ii')
        for _ in range(nl):
            nv, ni = rd('ii'); o[0] += nv * 32 + ni * 4
        spans.append((nm, s0, o[0]))
    assert o[0] == len(b)
    return dict(ver=ver, nb=nb, nh=nh, head=b[:head_end], fps=fps, tex=tex, clips=clips, spans=spans)


def bone_tex_rows(frames):
    """프레임마다 공성 뼈 행렬 → (n, len(SIEGE_BONES)*3, 4)."""
    out = np.zeros((len(frames), len(SIEGE_BONES) * 3, 4), np.float32)
    for f, mats in enumerate(frames):
        for k, M in enumerate(mats):
            out[f, k * 3:k * 3 + 3] = M[:3, :4]
    return out


if __name__ == '__main__':
    path = sys.argv[1]
    b = open(path, 'rb').read()
    U = read(b)
    assert U['ver'] >= 2
    BASE = 2 * U['nb'] + U['nh']
    tex = U['tex'][:, :BASE * 3]                               # 이전 공성 뼈 열 빼기
    clips = [c for c in U['clips'] if c[0] not in SIEGE_CLIPS]
    rows = max(c[1] + c[2] for c in clips)
    tex = tex[:rows]                                           # 이전 공성 동작 행 빼기 (늘 맨 뒤)
    # 공성 뼈 열: 기존 행은 모두 쉬는 자세(단위 행렬)
    ident = bone_tex_rows([[np.eye(4)] * len(SIEGE_BONES)])[0]
    tex = np.concatenate([tex, np.repeat(ident[None], rows, axis=0)], axis=1)
    models = [('Ram', build_ram), ('Catapult', build_catapult)]
    built = {nm: [f(l) for l in range(3)] for nm, f in models}   # 돌 자리(STONE_CUP)가 정해진 뒤 동작을 만든다
    for nm, frames, impact in clip_frames():
        n = len(frames)
        block = np.repeat(tex[:1] * 0, n, axis=0)
        # 사람·말 뼈는 첫 행(idle 첫 장면) 그대로, 공성 뼈만 움직임
        block[:, :BASE * 3] = tex[0, :BASE * 3]
        block[:, BASE * 3:] = bone_tex_rows(frames)
        clips.append((nm, len(tex), n, n / FPS, impact))
        tex = np.concatenate([tex, block], axis=0)
        print('clip', nm, 'rows', n, 'impact', impact)
    width = tex.shape[1]
    out = bytearray(U['head'])
    out += struct.pack('<iif', len(tex), width, U['fps'])
    out += tex.astype('<f2').tobytes()
    out += struct.pack('<i', len(clips))
    for nm, st, fr, secs, imp in clips:
        e = nm.encode('utf-8'); out += struct.pack('<H', len(e)) + e + struct.pack('<iiff', st, fr, secs, imp)
    keep = [b[s0:s1] for nm, s0, s1 in U['spans'] if nm not in SIEGE_PARTS]
    new = []
    for nm, lods in built.items():
        L = []
        for m in lods:
            p, n, c, t, idx = m.arrays()
            L.append((p, n, c, t, np.array(m.B), idx))
        print(nm, 'tris', [len(l[5]) for l in L], 'size', L[0][0].min(0).round(2), L[0][0].max(0).round(2))
        new.append(part_bytes(nm, 2, L))
    out += struct.pack('<i', len(keep) + len(new)) + b''.join(keep) + b''.join(new)
    open(path, 'wb').write(bytes(out))
    print('bones', BASE, '+', len(SIEGE_BONES), 'width', width, 'rows', len(tex), 'bytes', len(b), '->', len(out))
