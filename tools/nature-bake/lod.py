# bake.py 가 만든 전체 nature.bytes(AO 포함)에서 숲에 쓸 모델만 골라 삼각형을 줄인 LOD0·LOD1 판을 만든다 (AO 를 다시 굽지 않음).
# 사용: python -I lod.py <전체 nature.bytes> <출력 nature.bytes>
# 출력 모델 이름 = "<원래이름>@0"(LOD0, 약 750 삼각형), "<원래이름>@1"(LOD1, 약 200). 형식은 PJN1 그대로.
import sys, os
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), 'unit-bake'))
import numpy as np
import simplify as sp

KEEP = ['CommonTree_1', 'CommonTree_2', 'CommonTree_5', 'Pine_1', 'Pine_2', 'Pine_5', 'Bush_Common_Flowers']
TARGET = {'0': 750, '1': 200}
BUSH_TARGET = {'0': 400, '1': 120}


def simplify_model(m, target):
    nm, bb, P, N, C, I = m[:6]
    subs = m[6]
    outP, outN, outC, outF = [], [], [], []
    base = 0
    for mask, start, cnt in subs:
        tris = I[start // 3:(start + cnt) // 3]
        ntri = len(tris)
        # 삼각형 배분: 원래 비율은 줄기(가지가 많음)가 잎보다 커서 쓰지 않는다. 잎(초록) 서브메시 75%, 줄기·꽃잎 25%
        v0 = np.unique(tris)
        leaf = (C[v0, 1] > C[v0, 0]).mean() > 0.5
        tgt = max(12, int(round(target * (0.75 if leaf else 0.25))))
        if len(subs) == 1: tgt = target
        if ntri > tgt:
            first, t = sp.weld(P, tris)
            # weld 는 대표 정점 번호(first[g]) 를 돌려준다: 합쳐진 정점 그룹 → 대표 원래 정점
            wp = P[first]
            used, nt = sp.simplify(wp, t, tgt)
            orig = first[used]
        else:
            used0 = np.unique(tris)
            remap0 = -np.ones(len(P), np.int64); remap0[used0] = np.arange(len(used0))
            orig = used0; nt = remap0[tris]
        outP.append(P[orig]); outN.append(N[orig]); outC.append(C[orig])
        outF.append(nt.astype(np.int64) + base)
        base += len(orig)
    # 서브메시 인덱스 범위 다시 계산
    subs_out, pos = [], 0
    for (mask, _, _), f in zip(subs, outF):
        subs_out.append((mask, pos, len(f) * 3)); pos += len(f) * 3
    return dict(P=np.concatenate(outP), N=np.concatenate(outN), C=np.concatenate(outC),
                F=np.concatenate(outF), subs=subs_out)


def read_full(path):
    import struct
    b = open(path, 'rb').read(); o = 4
    ver, n = struct.unpack_from('<ii', b, o); o += 8; out = []
    for _ in range(n):
        l, = struct.unpack_from('<H', b, o); o += 2; nm = b[o:o + l].decode(); o += l
        bb = struct.unpack_from('<6f', b, o); o += 24
        ns, = struct.unpack_from('<i', b, o); o += 4
        subs = [struct.unpack_from('<iii', b, o + 12 * i) for i in range(ns)]; o += 12 * ns
        nv, ni = struct.unpack_from('<ii', b, o); o += 8
        P = np.frombuffer(b, '<f4', nv * 3, o).reshape(nv, 3); o += nv * 12
        N = np.frombuffer(b, '<f4', nv * 3, o).reshape(nv, 3); o += nv * 12
        C = np.frombuffer(b, 'u1', nv * 4, o).reshape(nv, 4); o += nv * 4
        I = np.frombuffer(b, '<i4', ni, o).reshape(-1, 3); o += ni * 4
        out.append((nm, bb, P, N, C, I, subs))
    return out


def write(path, items):
    import struct
    with open(path, 'wb') as f:
        f.write(b'PJN1'); f.write(struct.pack('<ii', 1, len(items)))
        for name, bb, d in items:
            nb = name.encode('utf-8'); f.write(struct.pack('<H', len(nb))); f.write(nb)
            f.write(struct.pack('<6f', *bb))
            f.write(struct.pack('<i', len(d['subs'])))
            for s in d['subs']:
                f.write(struct.pack('<iii', *s))
            f.write(struct.pack('<ii', len(d['P']), len(d['F']) * 3))
            f.write(d['P'].astype('<f4').tobytes()); f.write(d['N'].astype('<f4').tobytes())
            f.write(np.ascontiguousarray(d['C'], np.uint8).tobytes()); f.write(d['F'].astype('<i4').tobytes())


if __name__ == '__main__':
    models = {m[0]: m for m in read_full(sys.argv[1])}
    items = []
    for nm in KEEP:
        m = models[nm]
        tg = BUSH_TARGET if nm.startswith('Bush') else TARGET
        for lod in ('0', '1'):
            d = simplify_model(m, tg[lod])
            bb = tuple(m[1])   # 원래 바운드 유지 (LOD 끼리 키가 같아야 한다)
            items.append(('%s@%s' % (nm, lod), bb, d))
            print('%s@%s v=%d tri=%d' % (nm, lod, len(d['P']), len(d['F'])), flush=True)
    write(sys.argv[2], items)
    print('총 삼각형', sum(len(d['F']) for _, _, d in items), '파일', os.path.getsize(sys.argv[2]), '바이트')
