# 보급 수레 3D 모델 (직접 만든 로우폴리, 외부 에셋 없음) → units.bytes 에 부품으로 더하기.
# 설계: docs/game-design.md 13-2 보급 수레 (비전투, 말 한 마리가 끄는 짐수레, 식량 100).
# 부품 (종류 2 = 말 뼈, 말 'Back' 뼈에 붙어 말과 함께 움직인다. 말 부품 Horse_* 와 함께 그린다):
#   Cart      : 바닥·옆판·바퀴 2개·끌채·멍에 (빈 수레도 늘 그림)
#   Cart_Load : 식량 자루·통 + 팀 색 덮개 (실은 식량이 있을 때만 그림, 덮개가 멀리서 팀 표시)
# 바퀴는 뼈가 없어 돌지 않는다 (기본 줌에서 유닛 약 11px 라 안 보임).
# 사용: python -I cart.py <units.bytes>   (bake.py 다음에 돌린다. 이미 있는 Cart* 부품은 바꿔 넣는다)
import sys, os, struct
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import preview

WOOD = np.array([0.50, 0.34, 0.20])
WOOD_D = np.array([0.36, 0.24, 0.14])
WOOD_L = np.array([0.60, 0.44, 0.27])
IRON = np.array([0.22, 0.21, 0.20])
SACK = np.array([0.78, 0.69, 0.50])
SACK_D = np.array([0.66, 0.57, 0.40])
CLOTH = np.array([0.85, 0.85, 0.85])   # 팀 색 면 (밝기만 씀)
LIFT = 0.03   # 말이 걸을 때 등뼈가 5~7cm 내려가므로 조금 올려 둔다


class Mesh:
    def __init__(self):
        self.P, self.N, self.C, self.T, self.I = [], [], [], [], []
        self.B, self.bone = [], 0   # 정점마다 뼈 번호 (siege.py 가 bone 을 바꿔 가며 쓴다)

    def poly(self, vs, col, team=False, out=None):
        """볼록 다각형 한 면 (평면 음영). out: 이 점에서 바깥쪽을 향하게 뒤집는다."""
        vs = [np.asarray(v, np.float64) for v in vs]
        n = np.cross(vs[1] - vs[0], vs[2] - vs[0])
        c = np.mean(vs, axis=0)
        if out is not None and np.dot(n, c - np.asarray(out)) < 0:
            vs = vs[::-1]; n = -n
        n = n / max(np.linalg.norm(n), 1e-9)
        b = len(self.P)
        for v in vs:
            self.P.append(v); self.N.append(n); self.C.append(col); self.T.append(team); self.B.append(self.bone)
        # 저장 규칙은 말 부품과 같게: 바깥 노멀 기준 반시계 (bake.py 가 x 를 뒤집고 순서를 바꿔 둔 결과)
        for k in range(1, len(vs) - 1):
            self.I.append([b, b + k, b + k + 1])

    def box(self, lo, hi, col, team=False, top=None, skip_bottom=True):
        x0, y0, z0 = lo; x1, y1, z1 = hi
        c = [(x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2]
        tc = col if top is None else top
        self.poly([[x0, y1, z0], [x1, y1, z0], [x1, y1, z1], [x0, y1, z1]], tc, team, c)
        if not skip_bottom:
            self.poly([[x0, y0, z0], [x1, y0, z0], [x1, y0, z1], [x0, y0, z1]], col * 0.7, team, c)
        self.poly([[x0, y0, z0], [x0, y1, z0], [x0, y1, z1], [x0, y0, z1]], col, team, c)
        self.poly([[x1, y0, z0], [x1, y1, z0], [x1, y1, z1], [x1, y0, z1]], col, team, c)
        self.poly([[x0, y0, z0], [x1, y0, z0], [x1, y1, z0], [x0, y1, z0]], col, team, c)
        self.poly([[x0, y0, z1], [x1, y0, z1], [x1, y1, z1], [x0, y1, z1]], col, team, c)

    def beam(self, a, b, w, h, col):
        """a→b 로 가는 각목 (단면 w×h, 위쪽은 대략 +y)."""
        a = np.asarray(a, np.float64); b = np.asarray(b, np.float64)
        d = b - a; d /= np.linalg.norm(d)
        s = np.cross([0, 1, 0], d)
        if np.linalg.norm(s) < 1e-6: s = np.array([1.0, 0, 0])   # 세로 각목
        s /= np.linalg.norm(s)
        u = np.cross(d, s)
        cs = [(-1, -1), (1, -1), (1, 1), (-1, 1)]
        ra = [a + s * x * w / 2 + u * y * h / 2 for x, y in cs]
        rb = [b + s * x * w / 2 + u * y * h / 2 for x, y in cs]
        c = (a + b) / 2
        for k in range(4):
            self.poly([ra[k], ra[(k + 1) % 4], rb[(k + 1) % 4], rb[k]], col, False, c)
        self.poly(ra, col, False, c); self.poly(rb, col, False, c)

    def wheel(self, cx, cy, cz, r, w, seg, inner_side):
        """x 축으로 도는 바퀴: 나무 원판 + 쇠 테 + 바깥 바퀴통."""
        ang = [2 * np.pi * (k + 0.5) / seg for k in range(seg)]
        ring = lambda x, rr: [[x, cy + rr * np.cos(t), cz + rr * np.sin(t)] for t in ang]
        xo, xi = cx + w / 2 * np.sign(cx), cx - w / 2 * np.sign(cx)
        o, i = ring(xo, r), ring(xi, r)
        ctr = [cx, cy, cz]
        for k in range(seg):   # 쇠 테 (바퀴 둘레)
            self.poly([o[k], o[(k + 1) % seg], i[(k + 1) % seg], i[k]], IRON, False, ctr)
        # 원판: 바깥쪽 = 테 띠(어두운 나무) + 안쪽 판
        r2 = r * 0.8
        o2 = ring(xo, r2)
        for k in range(seg):
            self.poly([o[k], o[(k + 1) % seg], o2[(k + 1) % seg], o2[k]], WOOD_D, False, [cx - np.sign(cx), cy, cz])
        self.poly(o2, WOOD, False, [cx - np.sign(cx), cy, cz])
        if inner_side:
            self.poly(i, WOOD_D, False, [cx + np.sign(cx), cy, cz])
        # 바퀴통
        hx = xo + 0.06 * np.sign(cx)
        self.box([min(xo, hx), cy - 0.07, cz - 0.07], [max(xo, hx), cy + 0.07, cz + 0.07], IRON, skip_bottom=False)
        # 바퀴살 (판 위에 어두운 십자)
        if seg >= 10:
            x = xo + 0.004 * np.sign(cx)
            for t in (0.0, np.pi / 2, np.pi / 4, 3 * np.pi / 4):
                dy, dz = np.cos(t), np.sin(t)
                py, pz = -dz * 0.025, dy * 0.025
                self.poly([[x, cy + dy * r2 + py, cz + dz * r2 + pz], [x, cy + dy * r2 - py, cz + dz * r2 - pz],
                           [x, cy - dy * r2 - py, cz - dz * r2 - pz], [x, cy - dy * r2 + py, cz - dz * r2 + pz]],
                          WOOD_D * 0.85, False, [cx - np.sign(cx), cy, cz])

    def sack(self, c, sx, sy, sz, col, yaw=0.0):
        """둥근 자루: 위아래가 좁은 팔각 덩어리."""
        cy, sy_ = np.cos(yaw), np.sin(yaw)
        rot = lambda v: [c[0] + v[0] * cy - v[2] * sy_, c[1] + v[1], c[2] + v[0] * sy_ + v[2] * cy]
        mid = [rot([sx * np.cos(t), 0, sz * np.sin(t)]) for t in np.linspace(0, 2 * np.pi, 8, endpoint=False)]
        top = [rot([sx * 0.6 * np.cos(t), sy * 0.5, sz * 0.6 * np.sin(t)]) for t in np.linspace(0, 2 * np.pi, 8, endpoint=False)]
        bot = [rot([sx * 0.8 * np.cos(t), -sy * 0.5, sz * 0.8 * np.sin(t)]) for t in np.linspace(0, 2 * np.pi, 8, endpoint=False)]
        tip = rot([0, sy * 0.62, 0])
        for k in range(8):
            j = (k + 1) % 8
            self.poly([mid[k], mid[j], top[j], top[k]], col, False, c)
            self.poly([bot[k], bot[j], mid[j], mid[k]], col * 0.88, False, c)
            self.poly([top[k], top[j], tip], col * 1.05, False, c)

    def barrel(self, c, r, h, seg):
        x, y, z = c
        ang = [2 * np.pi * k / seg for k in range(seg)]
        lvl = [(-h / 2, r * 0.85), (0, r), (h / 2, r * 0.85)]
        rings = [[[x + rr * np.cos(t), y + yy, z + rr * np.sin(t)] for t in ang] for yy, rr in lvl]
        for a in range(2):
            for k in range(seg):
                j = (k + 1) % seg
                self.poly([rings[a][k], rings[a][j], rings[a + 1][j], rings[a + 1][k]], WOOD_L if a == 0 else WOOD, False, c)
        self.poly(rings[2], WOOD_D, False, c)

    def arrays(self):
        return (np.array(self.P), np.array(self.N), np.array(self.C, np.float32), np.array(self.T, bool), np.array(self.I, np.int64))


# 치수 (모델 단위 ≈ m). 말: z -0.71(엉덩이)~1.11(머리), 반폭 0.34, 등 높이 1.15.
BED_X = 0.55
BED_Z0, BED_Z1 = -2.45, -1.0
BED_Y = 0.62
WHEEL_R, WHEEL_W = 0.44, 0.08
WHEEL_X = BED_X + 0.1
AXLE_Z = (BED_Z0 + BED_Z1) / 2 - 0.05


def build_cart(lod):
    m = Mesh()
    seg = (12, 8, 6)[lod]
    y0 = BED_Y
    # 바닥 (판자 3장 색 번갈아)
    xs = np.linspace(-BED_X, BED_X, 4 if lod < 2 else 2)
    for k in range(len(xs) - 1):
        col = WOOD if k % 2 == 0 else WOOD_L
        m.box([xs[k], y0, BED_Z0], [xs[k + 1], y0 + 0.08, BED_Z1], WOOD_D, top=col)
    # 옆판·앞판·뒤판
    sh = 0.32 if lod < 2 else 0.3
    t = 0.05
    for s in (-1, 1):
        x = s * BED_X
        m.box([min(x, x - s * t), y0 + 0.08, BED_Z0], [max(x, x - s * t), y0 + 0.08 + sh, BED_Z1], WOOD, top=WOOD_L)
    m.box([-BED_X, y0 + 0.08, BED_Z1 - t], [BED_X, y0 + 0.08 + sh * 0.8, BED_Z1], WOOD, top=WOOD_L)
    m.box([-BED_X, y0 + 0.08, BED_Z0], [BED_X, y0 + 0.08 + sh * 0.8, BED_Z0 + t], WOOD, top=WOOD_L)
    if lod < 2:
        # 옆판 기둥 (어두운 세로 띠)
        for s in (-1, 1):
            for z in np.linspace(BED_Z0 + 0.1, BED_Z1 - 0.1, 4):
                x = s * (BED_X + 0.012)
                m.box([min(x, x - s * 0.03), y0 + 0.04, z - 0.03], [max(x, x - s * 0.03), y0 + 0.1 + sh, z + 0.03], WOOD_D)
    # 굴대·바퀴
    m.box([-WHEEL_X, WHEEL_R - 0.04, AXLE_Z - 0.05], [WHEEL_X, WHEEL_R + 0.04, AXLE_Z + 0.05], WOOD_D, skip_bottom=False)
    for s in (-1, 1):
        m.wheel(s * WHEEL_X, WHEEL_R, AXLE_Z, WHEEL_R, WHEEL_W, seg, lod < 2)
    # 끌채 2개: 수레 앞 → 말 어깨 옆, 멍에 가로대
    fz, fy = 0.45, 0.88
    for s in (-1, 1):
        m.beam([s * 0.36, y0 + 0.02, BED_Z0 + 0.3], [s * 0.42, fy, fz], 0.06, 0.06, WOOD_D)
    if lod < 2:
        m.beam([-0.42, fy + 0.02, fz - 0.05], [0.42, fy + 0.02, fz - 0.05], 0.05, 0.05, WOOD_D)
        m.beam([-0.36, y0 + 0.1, BED_Z1 - 0.2], [0.36, y0 + 0.1, BED_Z1 - 0.2], 0.05, 0.05, WOOD_D)
    return m


def build_load(lod):
    m = Mesh()
    y0 = BED_Y + 0.08
    zc = (BED_Z0 + BED_Z1) / 2
    if lod < 2:
        # 자루·통: 덮개 앞뒤로 삐져나와 보이게
        m.sack([-0.24, y0 + 0.24, BED_Z1 - 0.2], 0.2, 0.48, 0.16, SACK, 0.3)
        m.sack([0.22, y0 + 0.22, BED_Z1 - 0.18], 0.19, 0.44, 0.15, SACK_D, -0.4)
        m.sack([0.2, y0 + 0.24, BED_Z0 + 0.2], 0.2, 0.48, 0.16, SACK, 0.8)
        m.barrel([-0.24, y0 + 0.26, BED_Z0 + 0.22], 0.17, 0.52, 10 if lod == 0 else 6)
    # 덮개 (팀 색): 짐 위로 둥글게 덮여 옆판 위까지 늘어진 천, 앞뒤는 열림. 쿼터뷰 위에서 넓게 보이게 크고 높게.
    zs = (BED_Z1 - 0.36, BED_Z0 + 0.36) if lod < 2 else (BED_Z1 - 0.05, BED_Z0 + 0.05)
    hw = BED_X + 0.03
    prof = [(-hw, y0 + 0.26), (-hw * 0.8, y0 + 0.62), (-hw * 0.35, y0 + 0.8), (hw * 0.35, y0 + 0.8), (hw * 0.8, y0 + 0.62), (hw, y0 + 0.26)]
    if lod == 2:
        prof = [prof[0], prof[1], prof[4], prof[5]]
    ctr = [0, y0, zc]
    for k in range(len(prof) - 1):
        (xa, ya), (xb, yb) = prof[k], prof[k + 1]
        m.poly([[xa, ya, zs[0]], [xb, yb, zs[0]], [xb, yb, zs[1]], [xa, ya, zs[1]]], CLOTH, True, ctr)
    if lod == 2:   # 멀리서는 앞뒤도 막아 덩어리로
        for z, dz in ((zs[0], 1), (zs[1], -1)):
            m.poly([[x, y, z] for x, y in prof], CLOTH * 0.8, True, [0, y0, z - dz])
    else:
        # 덮개를 묶은 끈 (어두운 띠)
        for z in np.linspace(zs[0] - 0.05, zs[1] + 0.05, 3):
            for k in range(len(prof) - 1):
                (xa, ya), (xb, yb) = prof[k], prof[k + 1]
                m.poly([[xa, ya + 0.012, z - 0.025], [xb, yb + 0.012, z - 0.025], [xb, yb + 0.012, z + 0.025], [xa, ya + 0.012, z + 0.025]],
                       WOOD_D, False, ctr)
    return m


def part_bytes(name, kind, lods):
    out = bytearray()
    b = name.encode('utf-8'); out += struct.pack('<H', len(b)) + b
    out += struct.pack('<ii', kind, len(lods))
    for p, n, c, t, b0, idx in lods:
        nv = len(p)
        out += struct.pack('<ii', nv, len(idx) * 3)
        out += np.asarray(p, '<f4').tobytes() + np.asarray(n, '<f4').tobytes()
        c8 = np.clip(np.asarray(c) * 255 + 0.5, 0, 255).astype(np.uint8)
        out += np.concatenate([c8, (np.asarray(t) * 255).astype(np.uint8)[:, None]], axis=1).tobytes()
        bw = np.zeros((nv, 4), np.uint8); bw[:, 0] = b0; bw[:, 1] = b0; bw[:, 2] = 255
        out += bw.tobytes()
        out += np.asarray(idx).reshape(-1).astype('<i4').tobytes()
    return bytes(out)


def parts_offset(b):
    """units.bytes 안 부품 개수 위치와 부품마다 (이름, 시작, 끝)."""
    o = [4]
    def rd(fmt):
        v = struct.unpack_from('<' + fmt, b, o[0]); o[0] += struct.calcsize('<' + fmt); return v
    def rs():
        n, = rd('H'); s = b[o[0]:o[0] + n].decode(); o[0] += n; return s
    ver, nb, nh = rd('iii')
    for _ in range(nb + nh): rs()
    o[0] += nb * 12 * 4
    rows, width, fps = rd('iif'); o[0] += rows * width * 4 * 2
    for _ in range(rd('i')[0]):
        rs(); rd('iiff' if ver >= 2 else 'iif')
    at = o[0]
    spans = []
    for _ in range(rd('i')[0]):
        s0 = o[0]; nm = rs(); kind, nl = rd('ii')
        for _ in range(nl):
            nv, ni = rd('ii'); o[0] += nv * (12 + 12 + 4 + 4) + ni * 4
        spans.append((nm, s0, o[0]))
    assert o[0] == len(b), (o[0], len(b))
    return at, spans, nb, nh


if __name__ == '__main__':
    path = sys.argv[1]
    b = open(path, 'rb').read()
    at, spans, nb, nh = parts_offset(b)
    D = preview.load(path)
    back = 2 * nb + D['hb'].index('Back')
    # 감김 방향 확인: 말 부품의 저장 노멀과 삼각형 방향이 이 스크립트 규칙과 같아야 한다
    hp, hn, _, _, hi = D['parts']['Horse_bay'][1][0]
    fn = np.cross(hp[hi[:, 1]] - hp[hi[:, 0]], hp[hi[:, 2]] - hp[hi[:, 0]])
    agree = np.mean(np.einsum('ij,ij->i', fn, hn[hi[:, 0]]) > 0)
    print('winding agree', round(float(agree), 3))
    assert agree > 0.8
    new = []
    for nm, builder in (('Cart', build_cart), ('Cart_Load', build_load)):
        lods = []
        for lod in range(3):
            p, n, c, t, idx = builder(lod).arrays()
            p = p + [0, LIFT, 0]
            lods.append((p, n, c, t, np.full(len(p), back), idx))
        print(nm, 'tris', [len(l[5]) for l in lods])
        new.append(part_bytes(nm, 2, lods))
    keep = [b[s0:s1] for nm, s0, s1 in spans if not nm.startswith('Cart')]
    out = b[:at] + struct.pack('<i', len(keep) + len(new)) + b''.join(keep) + b''.join(new)
    open(path, 'wb').write(out)
    print('parts', len(keep) + len(new), 'bytes', len(b), '->', len(out))
