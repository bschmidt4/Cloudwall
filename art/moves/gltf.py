"""Reads bones and clips of glTF binaries, and writes clips into them. Only numpy is needed, which Blender's Python has."""
import json, struct
import numpy as np

KIND = {5120: 'i1', 5121: 'u1', 5122: '<i2', 5123: '<u2', 5125: '<u4', 5126: '<f4'}
WIDE = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT4': 16}


def qmul(a, b):
    ax, ay, az, aw = np.moveaxis(a, -1, 0)
    bx, by, bz, bw = np.moveaxis(b, -1, 0)
    return np.stack([aw*bx+ax*bw+ay*bz-az*by, aw*by-ax*bz+ay*bw+az*bx, aw*bz+ax*by-ay*bx+az*bw, aw*bw-ax*bx-ay*by-az*bz], -1)


def qinv(q):
    return q * np.array([-1, -1, -1, 1.0])


def qrot(q, v):
    wide = np.broadcast_shapes(q.shape[:-1], np.shape(v)[:-1])
    q, v = np.broadcast_to(q, wide + (4,)), np.broadcast_to(v, wide + (3,))
    t = 2 * np.cross(q[..., :3], v)
    return v + q[..., 3:] * t + np.cross(q[..., :3], t)


def slerp(a, b, t):
    """Along the shorter way. t is a number or as many as there are turns."""
    a, b = np.broadcast_arrays(a, b)
    d = np.sum(a * b, -1, keepdims=True)
    b = np.where(d < 0, -b, b)
    d = np.clip(np.abs(d), 0, 1)
    t = np.asarray(t, float)
    t = t[..., None] if t.ndim else t
    th = np.arccos(d)
    s = np.sin(th)
    small = s < 1e-5
    s = np.where(small, 1, s)
    q = np.where(small, a * (1 - t) + b * t, np.sin((1 - t) * th) / s * a + np.sin(t * th) / s * b)
    return q / np.linalg.norm(q, axis=-1, keepdims=True)


def between(a, b):
    """The shortest turn that lays one direction onto another."""
    a = a / np.linalg.norm(a, axis=-1, keepdims=True)
    b = b / np.linalg.norm(b, axis=-1, keepdims=True)
    a, b = np.broadcast_arrays(a, b)
    q = np.concatenate([np.cross(a, b), 1 + np.sum(a * b, -1, keepdims=True)], -1)
    n = np.linalg.norm(q, axis=-1, keepdims=True)
    return np.where(n < 1e-6, np.array([1.0, 0, 0, 0]), q / np.maximum(n, 1e-6))


def around(axis, angle):
    angle = np.asarray(angle, float)[..., None]
    return np.concatenate([np.sin(angle / 2) * np.asarray(axis, float), np.cos(angle / 2)], -1)


def mat_q(m):
    """The turn of a matrix that has no shear."""
    m = m[..., :3, :3]
    m = m / np.linalg.norm(m, axis=-2, keepdims=True)
    k = np.zeros(m.shape[:-2] + (4, 4))
    a, b, c = m[..., 0, :], m[..., 1, :], m[..., 2, :]
    k[..., 0, 0] = a[..., 0]-b[..., 1]-c[..., 2]
    k[..., 1, 1] = b[..., 1]-a[..., 0]-c[..., 2]
    k[..., 2, 2] = c[..., 2]-a[..., 0]-b[..., 1]
    k[..., 3, 3] = a[..., 0]+b[..., 1]+c[..., 2]
    k[..., 1, 0] = k[..., 0, 1] = b[..., 0]+a[..., 1]
    k[..., 2, 0] = k[..., 0, 2] = c[..., 0]+a[..., 2]
    k[..., 2, 1] = k[..., 1, 2] = c[..., 1]+b[..., 2]
    k[..., 3, 0] = k[..., 0, 3] = c[..., 1]-b[..., 2]
    k[..., 3, 1] = k[..., 1, 3] = a[..., 2]-c[..., 0]
    k[..., 3, 2] = k[..., 2, 3] = b[..., 0]-a[..., 1]
    return np.linalg.eigh(k)[1][..., -1]


class Glb:
    def __init__(self, path):
        raw = open(path, 'rb').read()
        size, = struct.unpack('<I', raw[12:16])
        self.j = json.loads(raw[20:20 + size])
        self.b = bytearray(raw[28 + size:])
        nodes = self.j['nodes']
        self.names = [n.get('name', '') for n in nodes]
        self.parent = [-1] * len(nodes)
        for i, n in enumerate(nodes):
            for c in n.get('children', []):
                self.parent[c] = i
        self.sort()
        self.t = np.array([n.get('translation', [0, 0, 0]) for n in nodes], float)
        self.r = np.array([n.get('rotation', [0, 0, 0, 1]) for n in nodes], float)
        self.s = np.array([n.get('scale', [1, 1, 1]) for n in nodes], float)
        for i, n in enumerate(nodes):
            if 'matrix' in n:
                m = np.array(n['matrix'], float).reshape(4, 4).T
                self.t[i], self.s[i], self.r[i] = m[:3, 3], np.linalg.norm(m[:3, :3], axis=0), mat_q(m)
        self.at = {n: i for i, n in enumerate(self.names)}

    def sort(self):
        """Every node after the one that it hangs on"""
        self.order = []
        def down(i):
            self.order.append(i)
            for c in self.j['nodes'][i].get('children', []):
                down(c)
        for i, p in enumerate(self.parent):
            if p < 0:
                down(i)

    def data(self, i):
        a = self.j['accessors'][i]
        v = self.j['bufferViews'][a['bufferView']]
        kind, wide = np.dtype(KIND[a['componentType']]), WIDE[a['type']]
        start, step = v.get('byteOffset', 0) + a.get('byteOffset', 0), v.get('byteStride', 0)
        if step and step != kind.itemsize * wide:
            rows = [np.frombuffer(self.b, kind, wide, start + k * step) for k in range(a['count'])]
            return np.stack(rows)
        return np.frombuffer(self.b, kind, a['count'] * wide, start).reshape(a['count'], wide)

    def clips(self):
        return {a['name'].split('|')[-1]: a for a in self.j.get('animations', [])}

    def sample(self, clip, times):
        """Where each node is and how it is turned from its parent, at each time."""
        n = len(times)
        t, r, s = (np.repeat(x[None], n, 0).copy() for x in (self.t, self.r, self.s))
        for c in clip['channels']:
            what, node = c['target']['path'], c['target'].get('node')
            sm = clip['samplers'][c['sampler']]
            keys, vals = self.data(sm['input'])[:, 0].astype(float), self.data(sm['output']).astype(float)
            if sm.get('interpolation') == 'CUBICSPLINE':
                vals = vals.reshape(len(keys), 3, -1)[:, 1]
            k = np.clip(np.searchsorted(keys, times, 'right') - 1, 0, max(0, len(keys) - 2))
            k2 = np.minimum(k + 1, len(keys) - 1)
            f = np.clip((times - keys[k]) / np.maximum(keys[k2] - keys[k], 1e-9), 0, 1)
            if what == 'rotation':
                r[:, node] = slerp(vals[k], vals[k2], f)
            elif what in ('translation', 'scale'):
                (t if what == 'translation' else s)[:, node] = vals[k] * (1 - f[:, None]) + vals[k2] * f[:, None]
        return t, r, s

    def length(self, clip):
        return max(float(self.data(s['input']).max()) for s in clip['samplers'])

    def world(self, t, r, s):
        """The matrices of all nodes as seen from outside."""
        x, y, z, w = np.moveaxis(r, -1, 0)
        m = np.zeros(r.shape[:-1] + (4, 4))
        m[..., 0, 0], m[..., 0, 1], m[..., 0, 2] = 1-2*(y*y+z*z), 2*(x*y-z*w), 2*(x*z+y*w)
        m[..., 1, 0], m[..., 1, 1], m[..., 1, 2] = 2*(x*y+z*w), 1-2*(x*x+z*z), 2*(y*z-x*w)
        m[..., 2, 0], m[..., 2, 1], m[..., 2, 2] = 2*(x*z-y*w), 2*(y*z+x*w), 1-2*(x*x+y*y)
        m[..., :3, :3] *= s[..., None, :]
        m[..., :3, 3], m[..., 3, 3] = t, 1
        for i in self.order:
            if self.parent[i] >= 0:
                m[..., i, :, :] = m[..., self.parent[i], :, :] @ m[..., i, :, :]
        return m

    def rest(self):
        return self.world(self.t, self.r, self.s)

    def bound(self):
        """The matrices that the skin was put on with, or how its nodes stand for all others."""
        m = self.rest()
        for sk in self.j.get('skins', []):
            inv = self.data(sk['inverseBindMatrices']).reshape(-1, 4, 4).transpose(0, 2, 1).astype(float)
            for k, node in enumerate(sk['joints']):
                m[node] = np.linalg.inv(inv[k])
        return m

    def points(self):
        """All corners of its skin, as they are when it stands at rest, with the bones that hold them."""
        out = []
        rest, inv = self.rest(), {}
        for n in self.j['nodes']:
            if 'mesh' not in n or 'skin' not in n:
                continue
            sk = self.j['skins'][n['skin']]
            inv = self.data(sk['inverseBindMatrices']).reshape(-1, 4, 4).transpose(0, 2, 1)
            for p in self.j['meshes'][n['mesh']]['primitives']:
                a = p['attributes']
                at, jo, we = self.data(a['POSITION']), self.data(a['JOINTS_0']), self.data(a['WEIGHTS_0']).astype(float)
                we = we / np.maximum(we.sum(1, keepdims=True), 1e-9)
                m = np.stack([rest[sk['joints'][k]] @ inv[k] for k in range(len(sk['joints']))])
                h = np.concatenate([at, np.ones((len(at), 1))], 1)
                out.append((np.einsum('vk,vkij,vj->vi', we, m[jo], h)[:, :3], np.array(sk['joints'])[jo], we))
        return out

    def add(self, arr, kind, width):
        arr = np.asarray(arr, '<f4')
        while len(self.b) % 4:
            self.b.append(0)
        self.j['bufferViews'].append({'buffer': 0, 'byteOffset': len(self.b), 'byteLength': arr.nbytes})
        self.b += arr.tobytes()
        acc = {'bufferView': len(self.j['bufferViews']) - 1, 'componentType': 5126, 'count': len(arr), 'type': kind}
        if kind == 'SCALAR':
            acc['min'], acc['max'] = [float(arr.min())], [float(arr.max())]
        self.j['accessors'].append(acc)
        return len(self.j['accessors']) - 1

    def animate(self, name, times, turns, places):
        """Adds a clip. Turns and places are by node, for as many moments as there are times."""
        at = self.add(times[:, None], 'SCALAR', 1)
        clip = {'name': name, 'samplers': [], 'channels': []}
        for what, kind, all_ in (('rotation', 'VEC4', turns), ('translation', 'VEC3', places)):
            for node, vals in all_.items():
                clip['samplers'].append({'input': at, 'output': self.add(vals, kind, 4), 'interpolation': 'LINEAR'})
                clip['channels'].append({'sampler': len(clip['samplers']) - 1, 'target': {'node': int(node), 'path': what}})
        self.j.setdefault('animations', []).append(clip)

    def save(self, path):
        while len(self.b) % 4:
            self.b.append(0)
        self.j['buffers'][0]['byteLength'] = len(self.b)
        self.j['buffers'][0].pop('uri', None)
        text = json.dumps(self.j, separators=(',', ':')).encode()
        text += b' ' * (-len(text) % 4)
        with open(path, 'wb') as f:
            f.write(struct.pack('<III', 0x46546C67, 2, 28 + len(text) + len(self.b)) + struct.pack('<II', len(text), 0x4E4F534A) + text + struct.pack('<II', len(self.b), 0x004E4942) + self.b)
