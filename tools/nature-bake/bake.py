# Quaternius Stylized Nature MegaKit(CC0) glTF → PJ1 자연 메시 묶음 (nature.bytes).
# 텍스처 대신 정점 색(텍스처 샘플)과 정점 AO 를 굽는다. 입력은 읽기만 한다.
# 사용: python -I bake.py <원본 glTF 폴더> <출력 nature.bytes> [models.txt] [--rays N]
import sys, os, struct
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), 'unit-bake'))
import numpy as np
from PIL import Image
from gltf import Gltf, trs

MODELS = (['CommonTree_%d' % i for i in range(1, 6)] + ['Pine_%d' % i for i in range(1, 6)]
          + ['TwistedTree_1', 'TwistedTree_2', 'Bush_Common', 'Bush_Common_Flowers']
          + ['Rock_Medium_%d' % i for i in range(1, 4)]
          + ['Grass_Common_Tall', 'Fern_1', 'Plant_1_Big', 'Flower_3_Group'])
TEX_RES = 32   # 정점 색용 알파 가중 평균 텍스처 해상도 (잎 카드의 투명 가장자리 색 번짐을 막는다)


def blur_tex(path):
    """알파 가중 평균으로 줄인 (TEX_RES,TEX_RES,3) 색(0~1 sRGB), 칸별 불투명 비율, 전체 불투명 평균색, 전체 불투명 비율.
    잎 카드는 UV 모서리(투명)에 꼭짓점이 놓이므로, 칸 불투명 비율이 낮으면 전체 평균색으로 대체한다."""
    im = np.asarray(Image.open(path).convert('RGBA'), dtype=np.float64) / 255.0
    h, w = im.shape[:2]
    keep = (im[..., 3:4] >= 0.5).astype(np.float64)   # MASK 컷오프 0.5 기준
    gmean = (im[..., :3] * keep).sum((0, 1)) / max(keep.sum(), 1)
    ys = np.linspace(0, h, TEX_RES + 1).astype(int); xs = np.linspace(0, w, TEX_RES + 1).astype(int)
    out = np.zeros((TEX_RES, TEX_RES, 3)); cov = np.zeros((TEX_RES, TEX_RES))
    for j in range(TEX_RES):
        for i in range(TEX_RES):
            c = im[ys[j]:ys[j + 1], xs[i]:xs[i + 1]]; k = keep[ys[j]:ys[j + 1], xs[i]:xs[i + 1]]
            s = k.sum(); cov[j, i] = s / k.size
            wgt = min(1.0, cov[j, i] * 3)
            cell = (c[..., :3] * k).sum((0, 1)) / s if s > 0 else gmean
            out[j, i] = cell * wgt + gmean * (1 - wgt)
    return out, float(keep.mean())


def sample(tex, uv):
    """양선형 샘플 (UV 반복)."""
    n = tex.shape[0]
    u = (uv[:, 0] % 1.0) * n - 0.5; v = (uv[:, 1] % 1.0) * n - 0.5
    x0 = np.floor(u).astype(int); y0 = np.floor(v).astype(int)
    fx = (u - x0)[:, None]; fy = (v - y0)[:, None]
    g = lambda y, x: tex[y % n, x % n]
    return (g(y0, x0) * (1 - fx) * (1 - fy) + g(y0, x0 + 1) * fx * (1 - fy)
            + g(y0 + 1, x0) * (1 - fx) * fy + g(y0 + 1, x0 + 1) * fx * fy)


def hemi_dirs(n, rng):
    """단위 반구(+Y 기준) 방향 n 개, 코사인 가중, 층화."""
    k = int(np.ceil(np.sqrt(n))); d = []
    for i in range(k):
        for j in range(k):
            u = (i + rng.random()) / k; v = (j + rng.random()) / k
            r = np.sqrt(u); th = 2 * np.pi * v
            d.append([r * np.cos(th), np.sqrt(max(0.0, 1 - u)), r * np.sin(th)])
    return np.array(d[:n])


def bake_ao(P, N, F, rays, maxd):
    """정점 AO: 법선 반구 광선이 자기 메시 삼각형에 maxd 안에서 맞으면 가림. 0(어두움)~1."""
    rng = np.random.default_rng(1234)
    D0 = hemi_dirs(rays, rng)
    A = P[F[:, 0]]; E1 = P[F[:, 1]] - A; E2 = P[F[:, 2]] - A
    # 삼각형 경계 상자로 광선 길이 안에서 먼 삼각형을 거른다 (간이)
    tmin = np.minimum(np.minimum(P[F[:, 0]], P[F[:, 1]]), P[F[:, 2]]); tmax = np.maximum(np.maximum(P[F[:, 0]], P[F[:, 1]]), P[F[:, 2]])
    ao = np.ones(len(P))
    for vi in range(len(P)):
        n = N[vi]; n = n / max(np.linalg.norm(n), 1e-9)
        up = np.array([0, 1, 0]) if abs(n[1]) < 0.99 else np.array([1, 0, 0])
        t = np.cross(up, n); t /= np.linalg.norm(t); b = np.cross(n, t)
        D = D0[:, 0:1] * t + D0[:, 1:2] * n + D0[:, 2:3] * b      # (R,3) 월드 방향
        O = P[vi] + n * (maxd * 0.02)
        near = np.where(np.all(tmax >= O - maxd, 1) & np.all(tmin <= O + maxd, 1))[0]
        if len(near) == 0:
            continue
        a = A[near]; e1 = E1[near]; e2 = E2[near]
        # Möller–Trumbore, (R,T)
        pv = np.cross(D[:, None, :], e2[None, :, :])
        det = np.einsum('tj,rtj->rt', e1, pv)
        ok = np.abs(det) > 1e-12
        inv = np.where(ok, 1.0 / np.where(ok, det, 1), 0)
        tv = O[None, None, :] - a[None, :, :]
        u = np.einsum('rtj,rtj->rt', np.broadcast_to(tv, pv.shape), pv) * inv
        qv = np.cross(tv, e1[None, :, :])
        v = np.einsum('rj,rtj->rt', D, qv) * inv
        tt = np.einsum('tj,rtj->rt', e2, qv) * inv
        hit = ok & (u >= 0) & (v >= 0) & (u + v <= 1) & (tt > 0) & (tt < maxd)
        ao[vi] = 1.0 - hit.any(1).mean()
    return ao


def load_model(name, src, rays):
    g = Gltf(os.path.join(src, name + '.gltf'))
    T, R, S = g.rest_trs(); W = g.world(T, R, S)
    texcache = {}
    P, N, C, subs = [], [], [], []   # 서브메시: (마스크 여부, 인덱스 시작, 개수)
    F = []; base = 0; opaque = {}
    for ni, node in enumerate(g.nodes):
        if 'mesh' not in node:
            continue
        M = W[ni]; NM = np.linalg.inv(M[:3, :3]).T
        for prim in g.j['meshes'][node['mesh']]['primitives']:
            at = prim['attributes']
            p = g.acc(at['POSITION']).astype(np.float64); n = g.acc(at['NORMAL']).astype(np.float64)
            uv = g.acc(at['TEXCOORD_0']).astype(np.float64) if 'TEXCOORD_0' in at else np.zeros((len(p), 2))
            idx = g.acc(prim['indices']).astype(np.int64).reshape(-1, 3)
            mat = g.j['materials'][prim['material']]
            pbr = mat['pbrMetallicRoughness']; mask = mat.get('alphaMode') == 'MASK'
            if 'baseColorTexture' in pbr:
                uri = g.j['images'][g.j['textures'][pbr['baseColorTexture']['index']]['source']]['uri']
                if uri not in texcache:
                    texcache[uri] = blur_tex(os.path.join(src, uri))
                tex, cov = texcache[uri]
                col = sample(tex, uv)
                if mask:
                    opaque[prim['material']] = cov
            else:
                col = np.tile(np.array(pbr.get('baseColorFactor', [1, 1, 1, 1])[:3]), (len(p), 1))
            fac = np.array(pbr.get('baseColorFactor', [1, 1, 1, 1])[:3])
            col = np.clip(col * fac, 0, 1)
            p = p @ M[:3, :3].T + M[:3, 3]; n = n @ NM.T
            n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)
            P.append(p); N.append(n); C.append(col); F.append(idx + base)
            subs.append((int(mask), sum(len(f) for f in F[:-1]) * 3, len(idx) * 3))
            base += len(p)
    P = np.concatenate(P); N = np.concatenate(N); C = np.concatenate(C); F = np.concatenate(F)
    lo, hi = P.min(0), P.max(0)
    maxd = max(hi[1] - lo[1], 1e-3) * 0.3   # AO 광선 길이 = 키의 30%
    ao = bake_ao(P, N, F, rays, maxd)
    return dict(name=name, P=P, N=N, C=C, AO=ao, F=F, subs=subs, lo=lo, hi=hi,
                cov=min(opaque.values()) if opaque else 1.0)


def wstr(f, s):
    b = s.encode('utf-8'); f.write(struct.pack('<H', len(b))); f.write(b)


def write(path, models):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'wb') as f:
        f.write(b'PJN1'); f.write(struct.pack('<ii', 1, len(models)))
        for m in models:
            wstr(f, m['name'])
            f.write(struct.pack('<6f', *m['lo'], *m['hi']))
            f.write(struct.pack('<i', len(m['subs'])))
            for s in m['subs']:
                f.write(struct.pack('<iii', *s))
            nv = len(m['P']); f.write(struct.pack('<ii', nv, len(m['F']) * 3))
            f.write(m['P'].astype('<f4').tobytes()); f.write(m['N'].astype('<f4').tobytes())
            rgba = np.zeros((nv, 4), np.uint8)
            rgba[:, :3] = np.round(np.clip(m['C'], 0, 1) * 255); rgba[:, 3] = np.round(np.clip(m['AO'], 0, 1) * 255)
            f.write(rgba.tobytes()); f.write(m['F'].astype('<i4').tobytes())


if __name__ == '__main__':
    a = [x for x in sys.argv[1:]]
    rays = 16
    if '--rays' in a:
        i = a.index('--rays'); rays = int(a[i + 1]); del a[i:i + 2]
    if '--models' in a:   # 쉼표로 고른 모델만 굽기 (지형 소품 R8: props.py 의 원본 props_full.bytes)
        i = a.index('--models'); MODELS = a[i + 1].split(','); del a[i:i + 2]
    src, out = a[0], a[1]
    txt = a[2] if len(a) > 2 else os.path.join(HERE, 'models.txt')
    models, lines = [], ['모델  정점  삼각형  키(m)  가로x깊이(m)  최소y  AO평균  잎카드불투명비율  서브메시(마스크,삼각형)']
    for nm in MODELS:
        m = load_model(nm, src, rays); models.append(m)
        h = m['hi'] - m['lo']
        lines.append('%-20s v=%5d tri=%5d 키=%.2f 크기=%.2fx%.2f miny=%.2f AO=%.2f 불투명=%.2f 서브=%s' % (
            nm, len(m['P']), len(m['F']), h[1], h[0], h[2], m['lo'][1], m['AO'].mean(), m['cov'],
            [(s[0], s[2] // 3) for s in m['subs']]))
        print(lines[-1], flush=True)
    write(out, models)
    tot = sum(len(m['F']) for m in models)
    lines.append('총 삼각형 %d, 파일 %d 바이트' % (tot, os.path.getsize(out)))
    print(lines[-1])
    open(txt, 'w', encoding='utf-8').write('\n'.join(lines) + '\n')
