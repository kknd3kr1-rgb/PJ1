# units.bytes 확인용 소프트웨어 렌더러 (유니티 없이 자세·말 위치·LOD 보기).
import sys, struct
import numpy as np
from PIL import Image


def load(path):
    b = open(path, 'rb').read(); o = [0]
    def rd(fmt):
        v = struct.unpack_from('<' + fmt, b, o[0]); o[0] += struct.calcsize('<' + fmt); return v
    def rs():
        n, = rd('H'); s = b[o[0]:o[0] + n].decode(); o[0] += n; return s
    def arr(dt, n):
        a = np.frombuffer(b, dtype=dt, count=n, offset=o[0]); o[0] += a.nbytes; return a
    assert b[:4] == b'PJU1'; o[0] = 4
    ver, nb, nh = rd('iii')
    bones = [rs() for _ in range(nb)]; hb = [rs() for _ in range(nh)]
    bind = arr('<f4', nb * 12).reshape(nb, 3, 4)
    rows, width, fps = rd('iif')
    tex = arr('<f2', rows * width * 4).astype(np.float32).reshape(rows, width, 4)
    clips = {}
    for _ in range(rd('i')[0]):
        nm = rs(); clips[nm] = rd('iiff' if ver >= 2 else 'iif')   # 판 2: 마지막 = 맞는 순간(0~1)
    parts = {}
    for _ in range(rd('i')[0]):
        nm = rs(); kind, nl = rd('ii'); lods = []
        for _ in range(nl):
            nv, ni = rd('ii')
            p = arr('<f4', nv * 3).reshape(nv, 3); n = arr('<f4', nv * 3).reshape(nv, 3)
            c = arr('u1', nv * 4).reshape(nv, 4); bw = arr('u1', nv * 4).reshape(nv, 4); idx = arr('<i4', ni).reshape(-1, 3)
            lods.append((p, n, c, bw, idx))
        parts[nm] = (kind, lods)
    return dict(bones=bones, hb=hb, bind=bind, tex=tex, clips=clips, parts=parts, nb=nb)


def assemble(D, names, lod, mounted, slots):
    P, N, C, B, I = [], [], [], [], []
    base = 0
    nb = D['nb']
    for nm in names:
        slot = slots.get(nm)
        kind, lods = D['parts'][nm]
        p, n, c, bw, idx = lods[min(lod, len(lods) - 1)]
        p = p.astype(np.float64); n = n.astype(np.float64); bw = bw.astype(np.int64).copy()
        if kind == 1:
            bi = D['bones'].index(slot)
            M = D['bind'][bi]
            p = (M[:, :3] @ p.T).T + M[:, 3]; n = (M[:, :3] @ n.T).T
            bw[:, 0] = bi; bw[:, 1] = bi; bw[:, 2] = 255
        if kind != 2 and mounted:
            bw[:, 0] += nb; bw[:, 1] += nb
        P.append(p); N.append(n); C.append(c); B.append(bw); I.append(idx + base); base += len(p)
    return np.concatenate(P), np.concatenate(N), np.concatenate(C), np.concatenate(B), np.concatenate(I)


def skin(D, row, P, N, B):
    tex = D['tex'][row]
    def mat(i):
        return tex[i * 3:i * 3 + 3]   # (3,4)
    out = np.zeros_like(P); on = np.zeros_like(N)
    w0 = B[:, 2] / 255.0
    for k, w in ((0, w0), (1, 1 - w0)):
        M = np.stack([mat(i) for i in B[:, k]])
        out += w[:, None] * (np.einsum('nij,nj->ni', M[:, :, :3], P) + M[:, :, 3])
        on += w[:, None] * np.einsum('nij,nj->ni', M[:, :, :3], N)
    return out, on / np.maximum(np.linalg.norm(on, axis=1, keepdims=True), 1e-9)


def render(img, zb, P, N, C, I, yaw, pitch, scale, cx, cy, team=(0.12, 0.28, 0.85)):
    cyw, syw = np.cos(yaw), np.sin(yaw)
    R1 = np.array([[cyw, 0, -syw], [0, 1, 0], [syw, 0, cyw]])
    cp, sp = np.cos(pitch), np.sin(pitch)
    R2 = np.array([[1, 0, 0], [0, cp, -sp], [0, sp, cp]])
    V = (R2 @ R1 @ P.T).T
    L = np.array([-0.45, 0.8, -0.4]); L /= np.linalg.norm(L)
    shade = 0.6 + 0.52 * np.maximum(N @ L, 0)
    col = C[:, :3] / 255.0
    t = C[:, 3:4] / 255.0
    col = col * (1 - t) + col * np.array(team) * 1.3 * t
    col = np.clip(col * shade[:, None], 0, 1)
    sx = cx + V[:, 0] * scale; sy = cy - V[:, 1] * scale; sz = V[:, 2]
    H, W = zb.shape
    for f in I:
        xs, ys = sx[f], sy[f]
        x0, x1 = int(max(0, np.floor(xs.min()))), int(min(W - 1, np.ceil(xs.max())))
        y0, y1 = int(max(0, np.floor(ys.min()))), int(min(H - 1, np.ceil(ys.max())))
        if x1 < x0 or y1 < y0: continue
        d = (ys[1] - ys[2]) * (xs[0] - xs[2]) + (xs[2] - xs[1]) * (ys[0] - ys[2])
        if abs(d) < 1e-9: continue
        gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
        a = ((ys[1] - ys[2]) * (gx - xs[2]) + (xs[2] - xs[1]) * (gy - ys[2])) / d
        b = ((ys[2] - ys[0]) * (gx - xs[2]) + (xs[0] - xs[2]) * (gy - ys[2])) / d
        c = 1 - a - b
        m = (a >= 0) & (b >= 0) & (c >= 0)
        if not m.any(): continue
        z = a * sz[f[0]] + b * sz[f[1]] + c * sz[f[2]]
        sub = zb[y0:y1 + 1, x0:x1 + 1]
        m &= z < sub
        if not m.any(): continue
        sub[m] = z[m]
        cc = a[..., None] * col[f[0]] + b[..., None] * col[f[1]] + c[..., None] * col[f[2]]
        img[y0:y1 + 1, x0:x1 + 1][m] = cc[m]


if __name__ == '__main__':
    D = load(sys.argv[1])
    out = sys.argv[2]
    Wd, Ht = 1500, 900
    img = np.full((Ht, Wd, 3), 0.45); img[:, :] = [0.42, 0.5, 0.36]
    zb = np.full((Ht, Wd), 1e9)
    knight = ['Knight_Body', 'Knight_ArmLeft', 'Knight_ArmRight', 'Knight_LegLeft', 'Knight_LegRight', 'Knight_Head', 'Knight_Helmet', 'Knight_HelmetVisor', 'Knight_Cape', 'sword_1handed', 'shield_round_color']
    slots = {'sword_1handed': 'handslot.r', 'shield_round_color': 'handslot.l', 'bow_withString': 'handslot.l', 'axe_2handed': 'handslot.r'}
    ranger = ['Ranger_Body', 'Ranger_ArmLeft', 'Ranger_ArmRight', 'Ranger_LegLeft', 'Ranger_LegRight', 'Ranger_Head', 'Ranger_Cape', 'Ranger_Quiver', 'bow_withString']
    rogue = ['Rogue_Body', 'Rogue_ArmLeft', 'Rogue_ArmRight', 'Rogue_LegLeft', 'Rogue_LegRight', 'Rogue_Head', 'Rogue_Cape', 'axe_2handed']
    c = D['clips']
    scenes = [
        (knight, 0, False, c['idle'][0], -0.8, 150),
        (knight, 0, False, c['walk'][0] + 5, -0.8, 330),
        (knight, 0, False, c['atk_1h_chop'][0] + 10, -0.8, 510),
        (ranger, 0, False, c['atk_bow'][0] + 12, -0.8, 690),
        (rogue, 0, False, c['atk_2h_chop'][0] + 14, -0.8, 870),
        (knight + ['Horse_bay', 'Saddle'], 0, True, c['ride'][0] + 4, -1.3, 1120),
        (knight, 1, False, c['idle'][0], -0.8, 1330),
        (knight, 2, False, c['idle'][0], -0.8, 1440),
    ]
    if len(sys.argv) > 3 and sys.argv[3] == 'mounted':
        kn = knight + ['Horse_bay', 'Saddle']
        rg = ranger + ['Horse_white', 'Saddle']
        scenes = [
            (kn, 0, True, c['idle'][0], -1.57, 180),
            (kn, 0, True, c['ride'][0] + 3, -1.57, 520),
            (kn, 0, True, c['atk_1h_chop'][0] + 10, -0.7, 850),
            (rg, 0, True, c['atk_bow'][0] + 12, -1.0, 1150),
            (kn, 2, True, c['ride'][0] + 9, -1.57, 1380),
        ]
    if len(sys.argv) > 3 and sys.argv[3] == 'cart':   # 보급 수레 (cart.py): 실은 수레 옆·비스듬히·걷기, 빈 수레, LOD 1·2
        full = ['Horse_bay', 'Cart', 'Cart_Load']
        scenes = [
            (full, 0, True, c['idle'][0], -1.57, 230, 380),
            (full, 0, True, c['walk'][0] + 6, -0.6, 640, 380),
            (['Horse_dun', 'Cart'], 0, True, c['walk'][0] + 12, 2.4, 1150, 380),
            (full, 0, True, c['idle'][0], 0.0, 230, 800),
            (full, 1, True, c['walk'][0], -0.8, 700, 800),
            (full, 2, True, c['walk'][0], -0.8, 1150, 800),
        ]
    if len(sys.argv) > 3 and sys.argv[3] == 'siege':   # 공성 병기 (siege.py): 위 = 충차, 아래 = 투석기
        r = lambda nm, t: c[nm][0] + int(round(t * (c[nm][1] - 1)))
        scenes = [
            (['Ram'], 0, True, c['idle'][0], -1.57, 170, 330),
            (['Ram'], 0, True, r('ram_hit', 0.5), -1.57, 470, 330),
            (['Ram'], 0, True, r('ram_hit', 0.58), -1.57, 770, 330),
            (['Ram'], 0, True, r('siege_roll', 0.3), -0.7, 1050, 330),
            (['Ram'], 2, True, c['idle'][0], -0.7, 1330, 330),
            (['Catapult'], 0, True, c['idle'][0], -1.57, 170, 760),
            (['Catapult'], 0, True, r('catapult_deploy', 1.0), -1.57, 470, 760),
            (['Catapult'], 0, True, r('catapult_fire', 0.16), -1.57, 770, 760),
            (['Catapult'], 0, True, r('catapult_fire', 0.24), -0.7, 1050, 760),
            (['Catapult'], 2, True, r('catapult_deploy', 1.0), -0.7, 1330, 760),
        ]
    if len(sys.argv) > 3 and sys.argv[3] == 'strip':   # strip <동작> [<동작>...]: 동작마다 한 줄에 8장면, 맞는 장면은 빨간 밑줄
        names = sys.argv[4:]
        Ht = 300 * len(names)
        img = np.full((Ht, Wd, 3), 0.45); img[:, :] = [0.42, 0.5, 0.36]
        zb = np.full((Ht, Wd), 1e9)
        scenes = []
        for k, nm in enumerate(names):
            st, fr = c[nm][0], c[nm][1]
            imp = c[nm][3] if len(c[nm]) > 3 else 0
            who = ranger if 'bow' in nm else rogue if '2h' in nm else knight
            for j in range(8):
                f = int(round(j * (fr - 1) / 7))
                scenes.append((who, 0, False, st + f, -1.1, 95 + j * 185, 260 + k * 300))
                if imp and abs(f / fr - imp) < 0.5 / 7 * (fr - 1) / fr + 1e-9:
                    img[268 + k * 300:274 + k * 300, 30 + j * 185:160 + j * 185] = [0.85, 0.1, 0.1]
    for sc in scenes:
        names, lod, mounted, row, yaw, x = sc[:6]
        y = sc[6] if len(sc) > 6 else 640
        P, N, C, B, I = assemble(D, names, lod, mounted, slots)
        P, N = skin(D, row, P, N, B)
        render(img, zb, P, N, C, I, yaw, 0.45, 95 if len(sc) < 7 else 75, x, y)
        print(names[0], 'lod', lod, 'tris', len(I), 'height', round(P[:, 1].max(), 2))
    Image.fromarray((img * 255).astype(np.uint8)).save(out)
