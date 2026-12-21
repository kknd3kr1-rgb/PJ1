# nature.bytes 접촉 시트 (정점 색 × AO 만, 35° 내려다봄). 사용: python -I preview.py <nature.bytes> <그림.png>
import sys, os, struct
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), 'unit-bake'))
import numpy as np
from PIL import Image, ImageDraw
import preview as up   # unit-bake/preview.py 의 render 재사용


def load(path):
    b = open(path, 'rb').read(); o = 4
    ver, n = struct.unpack_from('<ii', b, o); o += 8; out = []
    for _ in range(n):
        l, = struct.unpack_from('<H', b, o); o += 2; nm = b[o:o + l].decode(); o += l
        bb = struct.unpack_from('<6f', b, o); o += 24
        ns, = struct.unpack_from('<i', b, o); o += 4; o += 12 * ns
        nv, ni = struct.unpack_from('<ii', b, o); o += 8
        P = np.frombuffer(b, '<f4', nv * 3, o).reshape(nv, 3); o += nv * 12
        N = np.frombuffer(b, '<f4', nv * 3, o).reshape(nv, 3); o += nv * 12
        C = np.frombuffer(b, 'u1', nv * 4, o).reshape(nv, 4); o += nv * 4
        I = np.frombuffer(b, '<i4', ni, o).reshape(-1, 3); o += ni * 4
        out.append((nm, bb, P, N, C, I))
    return out


if __name__ == '__main__':
    M = load(sys.argv[1]); cols = 6; cw, ch = 280, 300
    rows = (len(M) + cols - 1) // cols
    W, H = cols * cw, rows * ch
    img = np.zeros((H, W, 3)); img[:] = [0.42, 0.5, 0.36]; zb = np.full((H, W), 1e9)
    for k, (nm, bb, P, N, C, I) in enumerate(M):
        r, c = divmod(k, cols)
        height = bb[4] - bb[1]
        ext = max(height, bb[3] - bb[0], bb[5] - bb[2])
        sc = 200 / ext
        col = np.zeros((len(P), 4)); col[:, :3] = C[:, :3] * (0.25 + 0.75 * C[:, 3:4] / 255.0)   # AO 곱
        cx = c * cw + cw / 2; cy = r * ch + ch - 60
        Pc = P - np.array([(bb[0] + bb[3]) / 2, bb[1], (bb[2] + bb[5]) / 2])
        up.render(img, zb, Pc.astype(np.float64), N.astype(np.float64), col, I, -0.8, np.radians(35), sc, cx, cy)
        print(nm, flush=True)
    im = Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8)); d = ImageDraw.Draw(im)
    for k, (nm, bb, *_r) in enumerate(M):
        r, c = divmod(k, cols)
        d.text((c * cw + 6, r * ch + 6), '%s  %.1fm  %dtri' % (nm, bb[4] - bb[1], len(M[k][5])), fill=(255, 255, 255))
    os.makedirs(os.path.dirname(sys.argv[2]), exist_ok=True)
    im.save(sys.argv[2])
