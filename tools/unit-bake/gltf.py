# 최소 glTF 2.0 읽기 (glb / gltf+bin): 노드 계층, 메시, 스킨, 애니메이션 샘플링.
import json, struct, os
import numpy as np

CT = {5120: np.int8, 5121: np.uint8, 5122: np.int16, 5123: np.uint16, 5125: np.uint32, 5126: np.float32}
NC = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT4': 16}


class Gltf:
    def __init__(self, path):
        self.path = path
        self.dir = os.path.dirname(path)
        if path.endswith('.glb'):
            b = open(path, 'rb').read()
            jl = struct.unpack('<I', b[12:16])[0]
            self.j = json.loads(b[20:20 + jl])
            off = 20 + jl
            bl = struct.unpack('<I', b[off:off + 4])[0]
            self.bin = [b[off + 8:off + 8 + bl]]
        else:
            self.j = json.load(open(path))
            self.bin = [open(os.path.join(self.dir, bf['uri']), 'rb').read() for bf in self.j['buffers']]
        self.nodes = self.j.get('nodes', [])
        self.parent = [-1] * len(self.nodes)
        for i, n in enumerate(self.nodes):
            for c in n.get('children', []):
                self.parent[c] = i

    def acc(self, i):
        a = self.j['accessors'][i]
        bv = self.j['bufferViews'][a['bufferView']]
        dt = np.dtype(CT[a['componentType']])
        nc = NC[a['type']]
        cnt = a['count']
        buf = self.bin[bv.get('buffer', 0)]
        start = bv.get('byteOffset', 0) + a.get('byteOffset', 0)
        stride = bv.get('byteStride', 0) or dt.itemsize * nc
        raw = np.frombuffer(buf, dtype=np.uint8, count=stride * (cnt - 1) + dt.itemsize * nc, offset=start)
        out = np.lib.stride_tricks.as_strided(raw, shape=(cnt, dt.itemsize * nc), strides=(stride, 1)).copy()
        arr = out.view(dt).reshape(cnt, nc)
        if a.get('normalized'):
            arr = arr.astype(np.float32) / np.iinfo(dt).max
        return arr if nc > 1 else arr[:, 0]

    def name_index(self):
        return {n.get('name'): i for i, n in enumerate(self.nodes)}

    # ── 자세 (노드별 로컬 TRS) ──
    def rest_trs(self):
        T, R, S = [], [], []
        for n in self.nodes:
            if 'matrix' in n:
                m = np.array(n['matrix'], dtype=np.float64).reshape(4, 4).T
                t = m[:3, 3]; s = np.linalg.norm(m[:3, :3], axis=0)
                r = mat_to_quat(m[:3, :3] / s)
                T.append(t); R.append(r); S.append(s)
            else:
                T.append(np.array(n.get('translation', [0, 0, 0]), dtype=np.float64))
                R.append(np.array(n.get('rotation', [0, 0, 0, 1]), dtype=np.float64))
                S.append(np.array(n.get('scale', [1, 1, 1]), dtype=np.float64))
        return T, R, S

    def anim(self, name):
        for a in self.j.get('animations', []):
            if a.get('name') == name:
                return a
        raise KeyError(name)

    def anim_length(self, a):
        return max(float(self.acc(s['input']).max()) for s in a['samplers'])

    def pose(self, a, t):
        """애니메이션 a 의 시각 t 로컬 TRS (없는 채널은 기본 자세)."""
        T, R, S = self.rest_trs()
        if a is None:
            return T, R, S
        for ch in a['channels']:
            node = ch['target'].get('node')
            if node is None:
                continue
            path = ch['target']['path']
            s = a['samplers'][ch['sampler']]
            ts = self.acc(s['input']).astype(np.float64)
            vs = self.acc(s['output']).astype(np.float64)
            interp = s.get('interpolation', 'LINEAR')
            if interp == 'CUBICSPLINE':
                vs = vs.reshape(len(ts), 3, -1)[:, 1, :]
            v = sample(ts, vs, t, interp, path == 'rotation')
            if path == 'translation': T[node] = v
            elif path == 'rotation': R[node] = v
            elif path == 'scale': S[node] = v
        return T, R, S

    def world(self, T, R, S):
        W = [None] * len(self.nodes)
        def get(i):
            if W[i] is None:
                m = trs(T[i], R[i], S[i])
                W[i] = m if self.parent[i] < 0 else get(self.parent[i]) @ m
            return W[i]
        for i in range(len(self.nodes)):
            get(i)
        return W


def sample(ts, vs, t, interp, quat):
    if t <= ts[0]: return vs[0].copy()
    if t >= ts[-1]: return vs[-1].copy()
    k = int(np.searchsorted(ts, t, side='right')) - 1
    if interp == 'STEP': return vs[k].copy()
    u = (t - ts[k]) / max(1e-9, ts[k + 1] - ts[k])
    a, b = vs[k], vs[k + 1]
    if quat: return slerp(a, b, u)
    return a * (1 - u) + b * u


def slerp(a, b, u):
    d = float(np.dot(a, b))
    if d < 0: b = -b; d = -d
    if d > 0.9995:
        r = a * (1 - u) + b * u
        return r / np.linalg.norm(r)
    th = np.arccos(d)
    return (np.sin((1 - u) * th) * a + np.sin(u * th) * b) / np.sin(th)


def quat_to_mat(q):
    x, y, z, w = q
    return np.array([
        [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
        [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
        [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def mat_to_quat(m):
    t = m[0, 0] + m[1, 1] + m[2, 2]
    if t > 0:
        s = np.sqrt(t + 1) * 2
        return np.array([(m[2, 1] - m[1, 2]) / s, (m[0, 2] - m[2, 0]) / s, (m[1, 0] - m[0, 1]) / s, 0.25 * s])
    i = int(np.argmax([m[0, 0], m[1, 1], m[2, 2]]))
    if i == 0:
        s = np.sqrt(1 + m[0, 0] - m[1, 1] - m[2, 2]) * 2
        return np.array([0.25 * s, (m[0, 1] + m[1, 0]) / s, (m[0, 2] + m[2, 0]) / s, (m[2, 1] - m[1, 2]) / s])
    if i == 1:
        s = np.sqrt(1 + m[1, 1] - m[0, 0] - m[2, 2]) * 2
        return np.array([(m[0, 1] + m[1, 0]) / s, 0.25 * s, (m[1, 2] + m[2, 1]) / s, (m[0, 2] - m[2, 0]) / s])
    s = np.sqrt(1 + m[2, 2] - m[0, 0] - m[1, 1]) * 2
    return np.array([(m[0, 2] + m[2, 0]) / s, (m[1, 2] + m[2, 1]) / s, 0.25 * s, (m[1, 0] - m[0, 1]) / s])


def trs(t, r, s):
    m = np.eye(4)
    m[:3, :3] = quat_to_mat(r) * np.asarray(s)[None, :]
    m[:3, 3] = t
    return m
