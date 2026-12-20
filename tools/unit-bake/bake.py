# KayKit Adventurers(CC0) 사람 + Quaternius Horse(CC0) → PJ1 유닛 데이터 (units.bytes).
# 뼈 애니메이션을 텍스처 행으로 굽고(서기·걷기·달리기·공격), 부품 메시를 LOD 3단계로 저장한다.
# 사용: python -I bake.py <bake 폴더> <assets_dl 폴더> <출력 .bytes>
import sys, io, struct, colorsys
import numpy as np
sys.path.insert(0, sys.argv[1])
from gltf import Gltf, quat_to_mat, trs, slerp
from simplify import weld, simplify
from PIL import Image

A = sys.argv[2]
OUT = sys.argv[3]
K = A + '/kaykit/x/KayKit_Adventurers_2.0_FREE'
ANIM = A + '/kaykit_anim/x/KayKit_Character_Animations_1.1/Animations/gltf/Rig_Medium/'
FPS = 24
SH = 0.78            # 사람 크기 (KayKit 단위 → 모델 단위, 머리끝 ≈ 1.78)
SADDLE_Y = 1.15      # 말 등 높이 (모델 단위)
LOD_RATIO = [1.0, 0.22, 0.07]
COLOR_KEEP = 2e-3   # 줄일 때 색·팀 표시가 다른 정점끼리 합치는 비용 (클수록 색 경계를 지킨다)

# ── 사람 뼈대 ─────────────────────────────
knight = Gltf(K + '/Characters/gltf/Knight.glb')
kskin = knight.j['skins'][0]
BONES = [knight.nodes[j]['name'] for j in kskin['joints']]
NB = len(BONES)
KIDX = knight.name_index()
IBM_H = knight.acc(kskin['inverseBindMatrices']).reshape(-1, 4, 4).transpose(0, 2, 1).astype(np.float64)
kT, kR, kS = knight.rest_trs()
LOWER = {'root', 'hips', 'upperleg.l', 'lowerleg.l', 'foot.l', 'toes.l', 'upperleg.r', 'lowerleg.r', 'foot.r', 'toes.r'}

C_H = np.diag([-SH, SH, SH, 1.0])
C_Hi = np.linalg.inv(C_H)

_anim_cache = {}
def anim_file(name):
    if name not in _anim_cache:
        _anim_cache[name] = Gltf(ANIM + 'Rig_Medium_' + name + '.glb')
    return _anim_cache[name]


def human_local(file, clip, t):
    """이름 → 로컬 TRS (애니 파일에서)."""
    g = anim_file(file)
    a = g.anim(clip)
    T, R, S = g.pose(a, t)
    return {n.get('name'): (T[i], R[i], S[i]) for i, n in enumerate(g.nodes)}


def human_world(local):
    """기사 계층 위에서 뼈 월드 행렬 (KayKit 단위)."""
    T, R, S = list(kT), list(kR), list(kS)
    for i, n in enumerate(knight.nodes):
        nm = n.get('name')
        if nm in local and nm in BONES:
            T[i], R[i], S[i] = local[nm]
    W = knight.world(T, R, S)
    return [W[KIDX[b]] for b in BONES]


def human_skin(world):
    return [C_H @ (world[j] @ IBM_H[j]) @ C_Hi for j in range(NB)]


def clip_len(file, clip):
    g = anim_file(file)
    return g.anim_length(g.anim(clip))

# ── 말 ─────────────────────────────────
horse = Gltf(A + '/horse/horse.glb')
hskin = horse.j['skins'][0]
hIBM = horse.acc(hskin['inverseBindMatrices']).reshape(-1, 4, 4).transpose(0, 2, 1).astype(np.float64)
hmesh = horse.j['meshes'][0]
# 쓰이는 뼈만
used = set()
for pr in hmesh['primitives']:
    jj = horse.acc(pr['attributes']['JOINTS_0']); ww = horse.acc(pr['attributes']['WEIGHTS_0'])
    for k in range(4):
        used |= set(jj[ww[:, k] > 0.001, k].tolist())
HJ = sorted(used)                       # 스킨 joints 안의 번호
HBONES = [horse.nodes[hskin['joints'][k]]['name'] for k in HJ]
HMAP = {k: i for i, k in enumerate(HJ)}
hT, hR, hS = horse.rest_trs()
hW0 = horse.world(hT, hR, hS)
# 바인드 자세 위치 (스킨 적용)
def horse_bind_positions(pr):
    p = horse.acc(pr['attributes']['POSITION']).astype(np.float64)
    jj = horse.acc(pr['attributes']['JOINTS_0']); ww = horse.acc(pr['attributes']['WEIGHTS_0']).astype(np.float64)
    out = np.zeros_like(p)
    for k in range(4):
        for idx in np.unique(jj[:, k]):
            sel = jj[:, k] == idx
            M = hW0[hskin['joints'][idx]] @ hIBM[idx]
            out[sel] += (ww[sel, k:k + 1]) * ((M[:3, :3] @ p[sel].T).T + M[:3, 3])
    return out

allp = np.concatenate([horse_bind_positions(pr) for pr in hmesh['primitives'] if horse.j['materials'][pr['material']]['name'] == 'Main'])
torso_node = horse.name_index()['Torso']
tz = hW0[torso_node][2, 3]
zr = allp[:, 2].max() - allp[:, 2].min()
band = np.abs(allp[:, 2] - tz) < 0.08 * zr
back_top = allp[band, 1].max()
half_w = np.abs(allp[band, 0]).max()
SHR = SADDLE_Y / back_top
HORSE_WIDE = 1.5    # 큰머리 사람과 어울리게 말을 옆으로 통통하게
C_R = np.diag([-SHR * HORSE_WIDE, SHR, SHR, 1.0]); C_Ri = np.linalg.inv(C_R)
SADDLE_REST = np.array([0, SADDLE_Y, tz * SHR])
SADDLE_HALF_W = half_w * SHR * HORSE_WIDE
print('horse scale', SHR, 'saddle', SADDLE_REST, 'half w', SADDLE_HALF_W, 'horse len', (allp[:, 2].max() - allp[:, 2].min()) * SHR, 'height', allp[:, 1].max() * SHR)


def horse_world(clip, t):
    a = horse.anim(clip) if clip else None
    T, R, S = horse.pose(a, t)
    return horse.world(T, R, S)


def horse_skin(W):
    # 정점은 바인드 자세 월드 위치로 저장하므로, 바인드 월드 자세에서 지금 자세로 옮기는 행렬
    return [C_R @ (W[hskin['joints'][k]] @ np.linalg.inv(hW0[hskin['joints'][k]])) @ C_Ri for k in HJ]


def torso_frame(W):
    """말 몸통 뼈의 최종 공간 변환 (안장 위치·기울기)."""
    M = C_R @ W[torso_node] @ C_Ri
    R = M[:3, :3].copy()
    for c in range(3):
        R[:, c] /= np.linalg.norm(R[:, c])
    return M[:3, 3].copy(), R

T0, R0 = torso_frame(hW0)
SADDLE_OFF = R0.T @ (SADDLE_REST - T0)   # 몸통 뼈 기준 안장 자리

# ── 동작 묶음 ────────────────────────────
# (이름, 서기 (파일, 클립), 탄 사람 윗몸 (파일, 클립) 또는 None=앉기, 말 클립, 방식, 길이(초))
SIT = ('Simulation', 'Sit_Chair_Idle')
BLOCKS = [
    ('idle', ('General', 'Idle_A'), None, 'Idle', 'time', 3.2),
    ('idle_2h', ('CombatMelee', 'Melee_2H_Idle'), None, 'Idle', 'time', 3.2),
    ('idle_bow', ('CombatRanged', 'Ranged_Bow_Idle'), None, 'Idle', 'time', 3.14),
    ('walk', ('MovementBasic', 'Walking_A'), None, 'Walk', 'frac', 1.07),
    ('ride', ('MovementBasic', 'Running_A'), None, 'Gallop', 'frac', 0.58),
    ('atk_1h_chop', ('CombatMelee', 'Melee_1H_Attack_Chop'), 'same', None, 'frac', 1.0),
    ('atk_1h_slice', ('CombatMelee', 'Melee_1H_Attack_Slice_Diagonal'), 'same', None, 'frac', 1.0),
    ('atk_1h_stab', ('CombatMelee', 'Melee_1H_Attack_Stab'), 'same', None, 'frac', 1.0),
    ('atk_2h_chop', ('CombatMelee', 'Melee_2H_Attack_Chop'), 'same', None, 'frac', 1.0),
    ('atk_2h_stab', ('CombatMelee', 'Melee_2H_Attack_Stab'), 'same', None, 'frac', 1.0),
    ('atk_dual', ('CombatMelee', 'Melee_Dualwield_Attack_Chop'), 'same', None, 'frac', 1.0),
    ('atk_bow', ('CombatRanged', 'Ranged_Bow_Release'), 'same', None, 'frac', 1.0),
    ('atk_xbow', ('CombatRanged', 'Ranged_2H_Shoot'), 'same', None, 'frac', 1.0),
    ('atk_xbow1', ('CombatRanged', 'Ranged_1H_Shoot'), 'same', None, 'frac', 1.0),
    ('death', ('General', 'Death_A'), 'same', 'Death', 'frac', 1.0),   # 쓰러지기 (마지막 장면에서 멈춰 누워 있다)
    ('hit', ('General', 'Hit_A'), 'same', None, 'frac', 1.0),   # 맞고 움찔
]

# 근접 공격은 윗몸 회전을 첫 장면 자세에서 이 배율만큼 더 크게 (뒤로 더 젖혔다가 더 크게 휘두른다)
MELEE_AMP = 1.2
HIT_AMP = 2.0   # Hit_A 는 움찔이 작아 두 배로
HAND = BONES.index('hand.r')


def amplify(loc, ref, k):
    out = dict(loc)
    for b in BONES:
        if b not in LOWER and b in loc and b in ref:
            T, R, S = loc[b]
            out[b] = (T, slerp(np.asarray(ref[b][1], float), np.asarray(R, float), k), S)
    return out


def sample_t(file, clip, u, mode, secs):
    L = clip_len(file, clip)
    if mode == 'time':
        return (u * secs) % L if L > 0 else 0
    return u * L


rows = []      # 행마다 [사람 23][탄 사람 23][말 N] 3x4 행렬
clips = []
for name, stand, upper, hclip, mode, secs in BLOCKS:
    frames = max(4, int(round(secs * FPS))) if mode == 'time' else max(8, int(round(clip_len(*stand) * FPS)))
    start = len(rows)
    hlen = horse.anim_length(horse.anim(hclip)) if hclip else 0
    amp = MELEE_AMP if name.startswith('atk_') and 'bow' not in name else HIT_AMP if name == 'hit' else 1.0
    ref = human_local(stand[0], stand[1], 0.0)
    hand = []
    for f in range(frames):
        u = f / frames
        # 서 있는 사람
        loc = human_local(stand[0], stand[1], sample_t(stand[0], stand[1], u, mode, secs))
        if amp != 1.0: loc = amplify(loc, ref, amp)
        Wst = human_world(loc)
        hand.append(Wst[HAND][:3, 3])
        Ks = human_skin(Wst)
        # 말
        if hclip:
            ht = (u * secs) % hlen if mode == 'time' else u * hlen
            HW = horse_world(hclip, ht)
        else:
            HW = horse_world('Idle', 0.0)
        Kh = horse_skin(HW)
        # 탄 사람: 아랫몸은 앉기, 윗몸은 공격 클립(또는 앉기)
        sit = human_local(SIT[0], SIT[1], sample_t(SIT[0], SIT[1], u, 'time', secs) if mode == 'time' else 0.0)
        mix = dict(sit)
        if upper == 'same':
            up = human_local(stand[0], stand[1], sample_t(stand[0], stand[1], u, mode, secs))
            if amp != 1.0: up = amplify(up, ref, amp)
            for b in BONES:
                if b not in LOWER and b in up:
                    mix[b] = up[b]
        Wm = human_world(mix)
        Km = human_skin(Wm)
        hips_final = (C_H @ Wm[BONES.index('hips')])[:3, 3]
        tp, tr = torso_frame(HW)
        saddle = tp + tr @ SADDLE_OFF
        Rd = tr @ R0.T
        place = np.eye(4); place[:3, :3] = Rd; place[:3, 3] = saddle + np.array([0, 0.1, 0])
        shift = np.eye(4); shift[:3, 3] = -hips_final
        Km = [place @ shift @ k for k in Km]
        rows.append(Ks + Km + Kh)
    # 맞는 순간: 오른손이 몸 앞으로 가장 멀리 나간 장면 (휘두르기·찌르기 끝). 활·석궁은 시위를 놓는 첫 장면. 게임은 이 장면을 피해 순간에 맞춘다
    impact = 0.0
    if name.startswith('atk_'):
        impact = 0.0 if 'bow' in name else int(np.argmax([h[2] for h in hand])) / frames
    clips.append((name, start, frames, secs if mode == 'time' else clip_len(*stand), impact))
    print('clip', name, start, frames, 'impact', round(impact, 2))

NBT = NB * 2 + len(HBONES)
tex = np.zeros((len(rows), NBT * 3, 4), dtype=np.float32)
for r, mats in enumerate(rows):
    for b, m in enumerate(mats):
        tex[r, b * 3:b * 3 + 3, :] = m[:3, :4]

# ── 부품 ─────────────────────────────────
_img_cache = {}
def image(g, tex_index):
    key = (g.path, tex_index)
    if key not in _img_cache:
        src = g.j['textures'][tex_index]['source']
        im = g.j['images'][src]
        if 'uri' in im:
            data = open(g.dir + '/' + im['uri'], 'rb').read()
        else:
            bv = g.j['bufferViews'][im['bufferView']]
            data = g.bin[bv.get('buffer', 0)][bv.get('byteOffset', 0):bv.get('byteOffset', 0) + bv['byteLength']]
        img = Image.open(io.BytesIO(data)).convert('RGB')
        _img_cache[key] = (np.asarray(img).astype(np.float32) / 255.0, im.get('uri', im.get('name', '')))
    return _img_cache[key]


def accent(rgb, texname):
    h, s, v = colorsys.rgb_to_hsv(*rgb)
    h *= 360
    t = texname.lower()
    if 'knight' in t: return s > 0.6 and (h > 335 or h < 10)
    if 'rogue' in t: return s > 0.8 and 145 < h < 178
    if 'ranger' in t: return s > 0.7 and 195 < h < 215
    if 'mage' in t: return s > 0.3 and 235 < h < 255
    return False


def prim_colors(g, pr, force_team=False):
    mat = g.j['materials'][pr['material']] if 'material' in pr else {}
    pbr = mat.get('pbrMetallicRoughness', {})
    n = g.j['accessors'][pr['attributes']['POSITION']]['count']
    col = np.ones((n, 3), dtype=np.float32); team = np.zeros(n, dtype=bool)
    if 'baseColorTexture' in pbr and 'TEXCOORD_0' in pr['attributes']:
        img, nm = image(g, pbr['baseColorTexture']['index'])
        uv = g.acc(pr['attributes']['TEXCOORD_0'])
        H, W, _ = img.shape
        x = np.clip((uv[:, 0] % 1.0) * W, 0, W - 1).astype(int)
        y = np.clip((uv[:, 1] % 1.0) * H, 0, H - 1).astype(int)
        col = img[y, x]
        for i in range(n):
            if force_team or accent(col[i], nm):
                team[i] = True
    else:
        c = np.array(pbr.get('baseColorFactor', [1, 1, 1, 1])[:3], dtype=np.float32)
        col[:] = np.power(c, 1 / 2.2)
    if force_team:
        team[:] = True
    v = col.max(axis=1, keepdims=True)
    col = np.where(team[:, None], np.repeat(v, 3, axis=1), col)
    return col, team


PARTS = []   # (이름, 종류 0=사람 뼈 1=손 고정(로컬) 2=말, lods[(pos,nrm,col,team,b0,b1,w0,idx)])


def make_lods(pos, nrm, col, team, b0, b1, w0, tris, ratios=LOD_RATIO):
    lods = [(pos, nrm, col, team, b0, b1, w0, tris)]
    first, wt = weld(pos, tris)
    for r in ratios[1:]:
        target = max(12, int(len(tris) * r))
        if len(wt) <= target:
            keep, nt = np.arange(len(first)), wt
        else:
            attr = np.concatenate([np.asarray(col[first], np.float64), np.asarray(team[first], np.float64)[:, None] * 2.0], axis=1)
            keep, nt = simplify(pos[first], wt, target, attr, COLOR_KEEP)
        src = first[keep]
        p = pos[src]
        nn = np.zeros_like(p)
        for f in nt:
            fn = np.cross(p[f[1]] - p[f[0]], p[f[2]] - p[f[0]])
            nn[f] += fn
        nn /= np.maximum(np.linalg.norm(nn, axis=1, keepdims=True), 1e-9)
        lods.append((p, nn, col[src], team[src], b0[src], b1[src], w0[src], nt))
    return lods


def top2(jj, ww, remap):
    o = np.argsort(-ww, axis=1)
    j0 = jj[np.arange(len(jj)), o[:, 0]]; j1 = jj[np.arange(len(jj)), o[:, 1]]
    w0 = ww[np.arange(len(jj)), o[:, 0]]; w1 = ww[np.arange(len(jj)), o[:, 1]]
    s = np.maximum(w0 + w1, 1e-6)
    return np.array([remap[x] for x in j0]), np.array([remap[x] for x in j1]), w0 / s


def add_skinned_human(path, team_parts=()):
    g = Gltf(path)
    sk = g.j['skins'][0]
    ibm = g.acc(sk['inverseBindMatrices']).reshape(-1, 4, 4).transpose(0, 2, 1)
    names = [g.nodes[j]['name'] for j in sk['joints']]
    for k, nm in enumerate(names):
        assert np.allclose(ibm[k], IBM_H[BONES.index(nm)], atol=1e-3), (path, nm)
    remap = {k: BONES.index(nm) for k, nm in enumerate(names)}
    for node in g.nodes:
        if 'mesh' not in node:
            continue
        nm = node['name']
        m = g.j['meshes'][node['mesh']]
        P, N, Cc, Tm, B0, B1, W0, I = [], [], [], [], [], [], [], []
        base = 0
        for pr in m['primitives']:
            p = g.acc(pr['attributes']['POSITION']).astype(np.float64)
            n = g.acc(pr['attributes']['NORMAL']).astype(np.float64)
            c, t = prim_colors(g, pr, force_team=any(x in nm for x in team_parts))
            b0, b1, w0 = top2(g.acc(pr['attributes']['JOINTS_0']).astype(int), g.acc(pr['attributes']['WEIGHTS_0']).astype(np.float64), remap)
            idx = g.acc(pr['indices']).astype(np.int64).reshape(-1, 3)
            P.append(p); N.append(n); Cc.append(c); Tm.append(t); B0.append(b0); B1.append(b1); W0.append(w0); I.append(idx + base)
            base += len(p)
        P = np.concatenate(P) * [-SH, SH, SH]; N = np.concatenate(N) * [-1, 1, 1]
        I = np.concatenate(I)[:, [0, 2, 1]]
        PARTS.append((nm, 0, make_lods(P, N, np.concatenate(Cc), np.concatenate(Tm), np.concatenate(B0), np.concatenate(B1), np.concatenate(W0), I)))


def add_rigid(path, name, team_all=False, scale=1.0):
    """손에 쥐는 물건: 손잡이 뼈(handslot) 로컬 좌표로 저장."""
    g = Gltf(path)
    P, N, Cc, Tm, I = [], [], [], [], []
    base = 0
    T, R, S = g.rest_trs(); W = g.world(T, R, S)
    for ni, node in enumerate(g.nodes):
        if 'mesh' not in node:
            continue
        M = W[ni]
        for pr in g.j['meshes'][node['mesh']]['primitives']:
            p = g.acc(pr['attributes']['POSITION']).astype(np.float64)
            n = g.acc(pr['attributes']['NORMAL']).astype(np.float64)
            p = (M[:3, :3] @ p.T).T + M[:3, 3]; n = (M[:3, :3] @ n.T).T
            c, t = prim_colors(g, pr, force_team=team_all)
            # 방패 등의 빨강·노랑 칸도 팀 색으로
            idx = g.acc(pr['indices']).astype(np.int64).reshape(-1, 3)
            P.append(p); N.append(n); Cc.append(c); Tm.append(t); I.append(idx + base)
            base += len(p)
    P = np.concatenate(P) * [-SH * scale, SH * scale, SH * scale]; N = np.concatenate(N) * [-1, 1, 1]
    N /= np.maximum(np.linalg.norm(N, axis=1, keepdims=True), 1e-9)
    I = np.concatenate(I)[:, [0, 2, 1]]
    z = np.zeros(len(P), dtype=np.int64)
    PARTS.append((name, 1, make_lods(P, N, np.concatenate(Cc), np.concatenate(Tm), z, z, np.ones(len(P)), I)))


COATS = {
    'bay': None,
    'black': (np.array([0.2, 0.18, 0.17]), np.array([0.1, 0.09, 0.09])),
    'white': (np.array([0.86, 0.84, 0.8]), np.array([0.62, 0.6, 0.58])),
    'dun': (np.array([0.74, 0.6, 0.4]), np.array([0.22, 0.17, 0.12])),
}


def add_horse():
    P, N, Cc, MatN, B0, B1, W0, I = [], [], [], [], [], [], [], []
    base = 0
    remap = {k: HMAP.get(k, 0) for k in range(len(hskin['joints']))}
    for pr in hmesh['primitives']:
        p = horse_bind_positions(pr)
        n = horse.acc(pr['attributes']['NORMAL']).astype(np.float64)
        # 노멀도 바인드 자세로 (뼈 회전만)
        jj = horse.acc(pr['attributes']['JOINTS_0']).astype(int); ww = horse.acc(pr['attributes']['WEIGHTS_0']).astype(np.float64)
        M0 = np.stack([(hW0[hskin['joints'][j]] @ hIBM[j])[:3, :3] for j in jj[:, 0]])
        n = np.einsum('nij,nj->ni', M0, n)
        n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)
        c, _ = prim_colors(horse, pr)
        b0, b1, w0 = top2(jj, ww, remap)
        idx = horse.acc(pr['indices']).astype(np.int64).reshape(-1, 3)
        mname = horse.j['materials'][pr['material']]['name']
        P.append(p); N.append(n); Cc.append(c); MatN += [mname] * len(p); B0.append(b0); B1.append(b1); W0.append(w0); I.append(idx + base)
        base += len(p)
    P = np.concatenate(P) * [-SHR * HORSE_WIDE, SHR, SHR]; N = np.concatenate(N) * [-1 / HORSE_WIDE, 1, 1]
    N /= np.maximum(np.linalg.norm(N, axis=1, keepdims=True), 1e-9)
    I = np.concatenate(I)[:, [0, 2, 1]]
    C0 = np.concatenate(Cc); B0 = np.concatenate(B0) + 2 * NB; B1 = np.concatenate(B1) + 2 * NB; W0 = np.concatenate(W0)
    MatN = np.array(MatN)
    team = np.zeros(len(P), dtype=bool)
    for coat, rep in COATS.items():
        c = C0.copy()
        if rep is not None:
            main, hair = rep
            for mn, f in (('Main', 1.0), ('Main_Dark', 0.75), ('Main_Light', 1.15)):
                c[MatN == mn] = np.clip(main * f, 0, 1)
            c[MatN == 'Hair'] = hair
        PARTS.append(('Horse_' + coat, 2, make_lods(P, N, c, team, B0, B1, W0, I)))
    # 안장 천 (팀 색): 몸통 뼈에 붙인 상자
    tb = 2 * NB + HBONES.index('Torso') if 'Torso' in HBONES else 2 * NB
    hx, hz = SADDLE_HALF_W, 0.3
    y0, y1 = SADDLE_Y - 0.3, SADDLE_Y + 0.02
    cz = SADDLE_REST[2]
    v = []
    for sx in (-1, 1):
        x = sx * (hx + 0.02)
        v += [[x, y1, cz - hz], [x, y1, cz + hz], [x, y0, cz + hz], [x, y0, cz - hz]]
    v += [[-hx - 0.02, y1 + 0.01, cz - hz], [hx + 0.02, y1 + 0.01, cz - hz], [hx + 0.02, y1 + 0.01, cz + hz], [-hx - 0.02, y1 + 0.01, cz + hz]]
    v = np.array(v, dtype=np.float64)
    n = np.array([[-1, 0, 0]] * 4 + [[1, 0, 0]] * 4 + [[0, 1, 0]] * 4, dtype=np.float64)
    q = [[0, 1, 2], [0, 2, 3], [4, 6, 5], [4, 7, 6], [8, 10, 9], [8, 11, 10]]
    col = np.full((12, 3), 0.85, dtype=np.float32)
    bb = np.full(12, tb)
    PARTS.append(('Saddle', 2, [(v, n, col, np.ones(12, bool), bb, bb, np.ones(12), np.array(q))] * 3))


for ch in ['Knight', 'Barbarian', 'Mage', 'Ranger', 'Rogue', 'Rogue_Hooded']:
    add_skinned_human(K + '/Characters/gltf/' + ch + '.glb', team_parts=('Cape',))
for w in ['sword_1handed', 'sword_2handed', 'axe_1handed', 'axe_2handed', 'dagger', 'bow_withString', 'crossbow_1handed', 'crossbow_2handed', 'quiver']:
    add_rigid(K + '/Assets/gltf/' + w + '.gltf', w)
for s in ['shield_round_color', 'shield_badge_color', 'shield_square_color']:
    add_rigid(K + '/Assets/gltf/' + s + '.gltf', s)
add_horse()

# 뼈 바인드 자세 (최종 공간, 손에 쥐는 물건 붙이기용)
bindW = human_world({})
BIND = [C_H @ bindW[j] @ C_Hi for j in range(NB)]
# 탄 사람의 바인드: 같은 뼈 (부품은 사람 바인드 위치 그대로 쓰고 행렬이 옮긴다)
HB_BIND = [np.eye(4)] * len(HBONES)

# ── 쓰기 ─────────────────────────────────
def wstr(f, s):
    b = s.encode('utf-8'); f.write(struct.pack('<H', len(b))); f.write(b)

with open(OUT, 'wb') as f:
    f.write(b'PJU1'); f.write(struct.pack('<iii', 2, NB, len(HBONES)))
    for b in BONES: wstr(f, b)
    for b in HBONES: wstr(f, b)
    for m in BIND: f.write(m[:3, :4].astype('<f4').tobytes())
    f.write(struct.pack('<iif', len(rows), NBT * 3, FPS))
    f.write(tex.astype('<f2').tobytes())   # 반정밀도 (RGBAHalf 텍스처 그대로)
    f.write(struct.pack('<i', len(clips)))
    for name, start, frames, secs, impact in clips:
        wstr(f, name); f.write(struct.pack('<iiff', start, frames, secs, impact))
    f.write(struct.pack('<i', len(PARTS)))
    tot = [0, 0, 0]
    for name, kind, lods in PARTS:
        wstr(f, name); f.write(struct.pack('<ii', kind, len(lods)))
        for li, (p, n, c, t, b0, b1, w0, idx) in enumerate(lods):
            nv = len(p)
            f.write(struct.pack('<ii', nv, len(idx) * 3))
            f.write(np.asarray(p, '<f4').tobytes()); f.write(np.asarray(n, '<f4').tobytes())
            c8 = np.clip(np.asarray(c) * 255 + 0.5, 0, 255).astype(np.uint8)
            rgba = np.concatenate([c8, (np.asarray(t) * 255).astype(np.uint8)[:, None]], axis=1)
            f.write(rgba.tobytes())
            bw = np.stack([np.asarray(b0), np.asarray(b1), np.clip(np.asarray(w0) * 255 + 0.5, 0, 255), np.zeros(nv)], axis=1).astype(np.uint8)
            f.write(bw.tobytes())
            f.write(np.asarray(idx).reshape(-1).astype('<i4').tobytes())
            tot[li] += len(idx)
        print('part', name, kind, [len(l[7]) for l in lods])
print('rows', len(rows), 'width', NBT * 3, 'tris per lod', tot)
