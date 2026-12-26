# units.bytes 의 사람 비율 바꾸기: 머리를 줄이고 다리·몸통·팔을 늘린다 (2.5등신 → 약 6등신). 원본 모델 없이 뼈 행렬만 다시 쓴다.
# 사용: python -I proportion.py <입력 units.bytes> <출력 units.bytes>   (bake.py → cart.py → siege.py 다음, 한 번만)
# 부품 메시·바인드 자세·말·수레·공성 병기는 그대로다. 모자·투구는 머리 뼈를, 무기는 손잡이 뼈를 따라간다.
import sys, struct
import numpy as np

HEAD = 0.36              # 머리 크기
LEG, TORSO, ARM = 2.65, 1.06, 1.38   # 길이 배율
LEG_W, TORSO_W, ARM_W = 0.8, 0.72, 0.72   # 굵기 배율 (TORSO_W 는 어깨·골반 폭에도)
HAND, FOOT = 0.68, 0.6   # 손·발 크기
SHIN_W = 0.66            # 정강이(장화) 굵기
PARENT = {'hips': 'root', 'spine': 'hips', 'chest': 'spine', 'head': 'chest'}
for s in '.l', '.r':
    PARENT.update({'upperarm' + s: 'chest', 'lowerarm' + s: 'upperarm' + s, 'wrist' + s: 'lowerarm' + s, 'hand' + s: 'wrist' + s, 'handslot' + s: 'hand' + s,
                   'upperleg' + s: 'hips', 'lowerleg' + s: 'upperleg' + s, 'foot' + s: 'lowerleg' + s, 'toes' + s: 'foot' + s})


def offset_scale(b):
    """부모 뼈에서 이 뼈까지 거리 배율."""
    n = b.split('.')[0]
    return {'spine': TORSO, 'chest': TORSO, 'head': TORSO, 'upperarm': TORSO_W, 'upperleg': TORSO_W, 'lowerarm': ARM, 'wrist': ARM, 'hand': HAND, 'handslot': HAND,
            'lowerleg': LEG, 'foot': LEG, 'toes': FOOT}.get(n, 1.0)


def mesh_scale(b):
    """(뼈 방향 길이, 굵기) 배율."""
    n = b.split('.')[0]
    if n == 'head': return HEAD, HEAD
    if n in ('hips', 'spine', 'chest'): return TORSO, TORSO_W
    if n in ('upperarm', 'lowerarm'): return ARM, ARM_W
    if n == 'upperleg': return LEG, LEG_W
    if n == 'lowerleg': return LEG, SHIN_W
    if n in ('wrist', 'hand'): return HAND, HAND
    if n in ('foot', 'toes'): return FOOT, FOOT
    return 1.0, 1.0


def main(src, dst):
    raw = bytearray(open(src, 'rb').read()); o = 4
    assert raw[:4] == b'PJU1'
    ver, nb, nh = struct.unpack_from('<iii', raw, o); o += 12
    names = []
    for _ in range(nb + nh):
        n, = struct.unpack_from('<H', raw, o); names.append(raw[o + 2:o + 2 + n].decode()); o += 2 + n
    bones = names[:nb]
    B = np.tile(np.eye(4), (nb, 1, 1))
    B[:, :3] = np.frombuffer(raw, '<f4', nb * 12, o).reshape(nb, 3, 4); o += nb * 48
    rows, width, fps = struct.unpack_from('<iif', raw, o); o += 12
    tex = np.frombuffer(raw, '<f2', rows * width * 4, o).astype(np.float64).reshape(rows, width, 4).copy()
    Bi = np.linalg.inv(B)
    if '-v' in sys.argv: print({b: B[i, :3, 3].round(2).tolist() for i, b in enumerate(bones)})
    kids = {b: [c for c in bones if PARENT.get(c) == b] for b in bones}
    order = []
    def walk(b):
        order.append(b)
        for c in kids[b]: walk(c)
    walk('root')
    assert set(order) == set(bones), set(bones) - set(order)
    I = {b: i for i, b in enumerate(bones)}
    # 뼈 로컬 크기 행렬: 자식 쪽 축으로 길이, 나머지로 굵기
    S = np.tile(np.eye(4), (nb, 1, 1))
    for b in bones:
        L, W = mesh_scale(b)
        main_kid = {'chest': 'head', 'hips': 'spine'}.get(b) or (kids[b][0] if kids[b] else None)
        ax = (Bi[I[b]] @ B[I[main_kid]][:, 3])[:3] if main_kid and b != 'head' else np.array([0, 1.0, 0])
        ax = ax / max(np.linalg.norm(ax), 1e-9)
        S[I[b]][:3, :3] = W * np.eye(3) + (L - W) * np.outer(ax, ax)
    for block in (0, 1):   # 0 = 선 사람, 1 = 말 탄 사람
        K = np.tile(np.eye(4), (rows, nb, 1, 1))
        base = block * nb * 3
        K[:, :, :3] = tex[:, base:base + nb * 3].reshape(rows, nb, 3, 4)
        if np.linalg.det(K[0, I['head'], :3, :3]) < 0.9: sys.exit('이미 비율을 바꾼 파일입니다')
        W = K @ B
        P = W[:, :, :3, 3]; Q = P.copy()
        for b in order[1:]:
            i, p = I[b], I[PARENT[b]]
            if b == 'hips' and block == 1: continue   # 말 탄 사람은 안장 자리 그대로
            d = P[:, i] - P[:, p]
            Q[:, i] = Q[:, p] + d * offset_scale(b)
        if block == 0:   # 선 사람: 가장 낮은 뼈(서면 발, 누우면 등)의 높이를 원래대로 → 다리가 길어져도 땅에 닿고 시체도 뜨지 않는다
            low = [I[b] for b in bones if b.split('.')[0] in ('hips', 'chest', 'head', 'foot', 'toes', 'lowerleg')]
            Q[:, 1:, 1] += (P[:, low, 1].min(1) - Q[:, low, 1].min(1))[:, None]
        N = W.copy(); N[:, :, :3, 3] = Q
        K2 = N @ S @ Bi
        tex[:, base:base + nb * 3] = K2[:, :, :3].reshape(rows, nb * 3, 4)
    raw[o:o + tex.size * 2] = tex.astype('<f2').tobytes()
    open(dst, 'wb').write(raw)


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2])
