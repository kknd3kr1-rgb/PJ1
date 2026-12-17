# 간단한 QEM 메시 줄이기 (끝점으로 합치기: 정점 속성을 그대로 유지).
import heapq
import numpy as np


def weld(pos, tris, eps=1e-4):
    """같은 자리 정점을 하나로. 대표 정점(색·팀 표시를 물려받을 정점)은 둘레 면 넓이가 가장 큰 원래 정점
    (처음 나온 정점을 쓰면 투구 안감 같은 작은 면의 색이 겉으로 나온다)."""
    key = np.round(pos / eps).astype(np.int64)
    _, _, inv = np.unique(key, axis=0, return_index=True, return_inverse=True)
    inv = inv.reshape(-1)
    p = pos.astype(np.float64)
    area = np.linalg.norm(np.cross(p[tris[:, 1]] - p[tris[:, 0]], p[tris[:, 2]] - p[tris[:, 0]]), axis=1)
    va = np.zeros(len(pos))
    for k in range(3):
        np.add.at(va, tris[:, k], area)
    first = np.full(inv.max() + 1, -1, dtype=np.int64)
    best = np.full(inv.max() + 1, -1.0)
    for v in range(len(pos)):
        g = inv[v]
        if va[v] > best[g]:
            best[g] = va[v]; first[g] = v
    t = inv[tris]
    keep = (t[:, 0] != t[:, 1]) & (t[:, 1] != t[:, 2]) & (t[:, 0] != t[:, 2])
    return first, t[keep]


def simplify(pos, tris, target, attr=None, attr_weight=0.0):
    """pos (n,3), tris (m,3) 정점 번호 → (남은 정점 원래 번호 배열, 새 삼각형). 위치는 끝점 그대로.
    attr (n,k) 가 있으면 값이 다른 정점끼리 합칠 때 차이² × attr_weight 만큼 비용을 더한다 (색 경계 지키기)."""
    n = len(pos)
    P = pos.astype(np.float64)
    faces = [list(f) for f in tris]
    alive = [True] * len(faces)
    vf = [set() for _ in range(n)]
    for fi, f in enumerate(faces):
        for v in f:
            vf[v].add(fi)
    Q = np.zeros((n, 4, 4))

    def plane(f):
        a, b, c = P[f[0]], P[f[1]], P[f[2]]
        nn = np.cross(b - a, c - a)
        ar = np.linalg.norm(nn)
        if ar < 1e-12:
            return None, 0
        nn /= ar
        return np.append(nn, -np.dot(nn, a)), ar

    for f in faces:
        p, ar = plane(f)
        if p is None:
            continue
        K = np.outer(p, p) * ar
        for v in f:
            Q[v] += K
    # 가장자리(면 하나뿐인 변)는 수직 평면으로 붙잡는다
    ec = {}
    for fi, f in enumerate(faces):
        for i in range(3):
            e = (min(f[i], f[(i + 1) % 3]), max(f[i], f[(i + 1) % 3]))
            ec.setdefault(e, []).append(fi)
    for e, fl in ec.items():
        if len(fl) == 1:
            p, ar = plane(faces[fl[0]])
            if p is None:
                continue
            d = P[e[1]] - P[e[0]]
            nn = np.cross(d, p[:3])
            ln = np.linalg.norm(nn)
            if ln < 1e-12:
                continue
            nn /= ln
            pl = np.append(nn, -np.dot(nn, P[e[0]]))
            K = np.outer(pl, pl) * 50.0 * max(np.dot(d, d), 1e-6)
            Q[e[0]] += K
            Q[e[1]] += K

    ver = [0] * n
    heap = []

    def push(a, b):
        q = Q[a] + Q[b]
        va = np.append(P[a], 1); vb = np.append(P[b], 1)
        ca = va @ q @ va; cb = vb @ q @ vb
        if attr is not None:
            d = attr_weight * float(np.sum((attr[a] - attr[b]) ** 2))
            ca += d; cb += d
        if ca < cb:   # b 를 a 로
            heapq.heappush(heap, (ca, b, a, ver[b], ver[a]))
        else:
            heapq.heappush(heap, (cb, a, b, ver[a], ver[b]))

    for e in ec:
        push(*e)
    count = sum(alive)
    removed = [False] * n
    while count > target and heap:
        cost, src, dst, v1, v2 = heapq.heappop(heap)
        if removed[src] or removed[dst]:
            continue
        if (ver[src], ver[dst]) != (v1, v2):
            continue   # 그 뒤 바뀐 변 (새 값이 따로 들어가 있다)
        # 뒤집힘 검사
        bad = False
        for fi in vf[src]:
            if not alive[fi]:
                continue
            f = faces[fi]
            if dst in f:
                continue
            old = np.cross(P[f[1]] - P[f[0]], P[f[2]] - P[f[0]])
            nf = [dst if v == src else v for v in f]
            new = np.cross(P[nf[1]] - P[nf[0]], P[nf[2]] - P[nf[0]])
            if np.dot(old, new) < 0.2 * np.linalg.norm(old) * np.linalg.norm(new):
                bad = True
                break
        if bad:
            continue
        for fi in list(vf[src]):
            if not alive[fi]:
                continue
            f = faces[fi]
            if dst in f:
                alive[fi] = False
                count -= 1
                for v in f:
                    vf[v].discard(fi)
            else:
                faces[fi] = [dst if v == src else v for v in f]
                vf[dst].add(fi)
        vf[src].clear()
        removed[src] = True
        Q[dst] += Q[src]
        ver[dst] += 1
        nb = set()
        for fi in vf[dst]:
            for v in faces[fi]:
                if v != dst:
                    nb.add(v)
        for v in nb:
            push(dst, v)
    out = [faces[i] for i in range(len(faces)) if alive[i]]
    used = sorted({v for f in out for v in f})
    remap = {v: i for i, v in enumerate(used)}
    return np.array(used, dtype=np.int64), np.array([[remap[v] for v in f] for f in out], dtype=np.int64).reshape(-1, 3)
