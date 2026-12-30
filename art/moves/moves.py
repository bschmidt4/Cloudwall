"""
Gives our animals the clips that Quaternius made for his (CC0), and stands those up straight that were modelled looking to one side.

  python art/moves/moves.py <folder with the raw models> <folder with his models> [wolf horse ...]

Every animal reads <raw>/<name>-rig.glb and becomes <raw>/<name>-set.glb: the same skin on the same bones, with all clips in it.
His bones are others than ours and so are the lengths of the legs. So the trunk, neck and tail turn as his do at the same share of their length, the feet go
where his go as measured in legs, and the legs are bent so that they get there.
"""
import os, re, sys
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from gltf import *
from beasts import BEASTS
from bones import bone

FPS = 30
UP, SIDE, AHEAD = np.array([0, 1.0, 0]), np.array([1.0, 0, 0]), np.array([0, 0, 1.0])


def unit(v):
    return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-9)


# ---------------------------------------------------------------- Standing up straight

def mind(g, c):
    """The face of some hangs on the bones of the neck as well, which pulls it out of shape as soon as that bends. All of it goes to the head."""
    sk = g.j['skins'][0]
    rest, js, h = g.rest(), sk['joints'], g.at[c['head']]
    family = {h}
    for i in g.order:
        if g.parent[i] in family:
            family.add(i)
    mine = np.isin(js, list(family))
    (y0, z0), (y1, z1), soft = c['cut']
    back = around(UP, -np.radians(c.get('looks', 0.0)))
    seen = set()
    for n in g.j['nodes']:
        if 'mesh' not in n or 'skin' not in n:
            continue
        for p in g.j['meshes'][n['mesh']]['primitives']:
            a = p['attributes']
            if a['WEIGHTS_0'] in seen:
                continue
            seen.add(a['WEIGHTS_0'])
            at, jo, we = g.data(a['POSITION']), g.data(a['JOINTS_0']).copy(), g.data(a['WEIGHTS_0']).astype('<f4').copy()
            v = qrot(back, at - rest[h, :3, 3])
            line = z0 + (z1 - z0) * np.clip((v[:, 1] - y0) / (y1 - y0), 0, 1.6)
            x = np.clip((v[:, 2] - line) / soft / 2 + 0.5, 0, 1)
            # Nothing that is further away than its face is long belongs to it.
            x = x * x * (3 - 2 * x) * np.clip((-1.5 * y1 - np.linalg.norm(v, axis=1)) / 0.04, 0, 1)
            for k in np.nonzero(x > 0)[0]:
                other = ~mine[jo[k]]
                loose = we[k][other].sum() * x[k]
                if loose <= 0:
                    continue
                we[k][other] *= 1 - x[k]
                own = np.nonzero(jo[k] == js.index(h))[0]
                slot = own[0] if len(own) else int(np.argmin(np.where(other, we[k], 9)))
                if not len(own):
                    loose += we[k][slot]
                    jo[k][slot], we[k][slot] = js.index(h), 0
                we[k][slot] += loose
            put(g, a['WEIGHTS_0'], we)
            put(g, a['JOINTS_0'], jo, jo.dtype)


def gather(g):
    """Every loose bit of skin moves with whatever part of the body is closest to it, all of it alike. Otherwise it is torn off as soon as that moves."""
    done = set()
    for n in g.j['nodes']:
        if 'mesh' not in n or 'skin' not in n:
            continue
        for p in g.j['meshes'][n['mesh']]['primitives']:
            a = p['attributes']
            if a['WEIGHTS_0'] in done:
                continue
            done.add(a['WEIGHTS_0'])
            at, jo, we = g.data(a['POSITION']).astype(float), g.data(a['JOINTS_0']).copy(), g.data(a['WEIGHTS_0']).astype('<f4').copy()
            _, same = np.unique(np.round(at, 5), axis=0, return_inverse=True)
            part = same.reshape(-1).copy()
            faces = part[g.data(p['indices']).reshape(-1, 3).astype(int)]
            lead = np.arange(part.max() + 1)
            while True:
                low = lead[faces].min(1)
                new = lead.copy()
                for k in range(3):
                    np.minimum.at(new, faces[:, k], low)
                new = new[new]
                if (new == lead).all():
                    break
                lead = new
            part = lead[part]
            ids, count = np.unique(part, return_counts=True)
            body = np.nonzero(np.isin(part, ids[count > 150]))[0]
            for i in ids[count <= 150]:
                bit = np.nonzero(part == i)[0]
                far = np.linalg.norm(at[bit][:, None] - at[body][None], axis=2)
                to = body[np.unravel_index(far.argmin(), far.shape)[1]]
                jo[bit], we[bit] = jo[to], we[to]
            put(g, a['WEIGHTS_0'], we)
            put(g, a['JOINTS_0'], jo, jo.dtype)


def straighten(g, c):
    """Models that look over their shoulder do so in every clip. They are turned to look ahead, and the skin goes along with its bones."""
    rest = g.rest()
    at = rest[:, :3, 3].copy()
    chain = [g.at[n] for n in c['spine'] + c['neck'] + [c['head']]]
    trunk = len(c['spine'])
    middle = np.mean(at[[g.at[n] for n in c['spine']], 0]) if 'middle' not in c else c['middle']
    turn = {}
    look = np.radians(c.get('looks', 0.0))
    # How far along the neck each bone is
    far = np.cumsum([0] + [np.linalg.norm(at[b] - at[a]) for a, b in zip(chain[trunk - 1:], chain[trunk:])])
    for k, i in enumerate(chain):
        if k < trunk - 1:
            turn[i] = np.array([0, 0, 0, 1.0])
            continue
        share = far[k - trunk + 1] / far[-1]
        yaw = around(UP, -look * share)
        if k + 1 < len(chain):
            d = at[chain[k + 1]] - at[i]
            want = np.array([0, d[1], np.sqrt(d[0]**2 + d[2]**2) * (1 if k >= trunk else np.sign(d[2]))])
            if k == trunk - 1:
                # The last bone of the trunk holds the forelegs as well, so it stays.
                turn[i] = np.array([0, 0, 0, 1.0])
                continue
            turn[i] = qmul(between(qrot(yaw, d), want), yaw)
        else:
            turn[i] = qmul(around(SIDE, np.radians(c.get('chin', 0.0))), yaw)
    tail = [g.at[n] for n in c['tail']]
    for k, i in enumerate(tail):
        if k + 1 < len(tail):
            d = at[tail[k + 1]] - at[i]
            want = np.array([0, d[1], -np.sqrt(d[0]**2 + d[2]**2)])
            turn[i] = between(d, want)
        else:
            turn[i] = turn[tail[k - 1]] if k else np.array([0, 0, 0, 1.0])
    # What hangs on them goes along.
    new = rest.copy()
    done = {}
    for i in g.order:
        p = g.parent[i]
        d = done[i] = turn.get(i, done.get(p, np.array([0, 0, 0, 1.0])))
        r = np.eye(4)
        r[:3, :3] = np.stack([qrot(d, e) for e in np.eye(3)], 1)
        new[i, :3, :3] = r[:3, :3] @ rest[i, :3, :3]
        new[i, :3, 3] = at[i] if p < 0 else new[p, :3, 3] + qrot(done[p], at[i] - at[p])
    js = g.j['skins'][0]['joints']
    shift = np.array([-middle, 0, 0])
    for i in js:
        new[i, :3, 3] += shift
    skin = [n for n in g.j['nodes'] if 'mesh' in n and 'skin' in n]
    inv_i = g.j['skins'][0]['inverseBindMatrices']
    inv = g.data(inv_i).reshape(-1, 4, 4).transpose(0, 2, 1).astype(float)
    m = np.stack([new[j] @ inv[k] for k, j in enumerate(js)])
    seen = set()
    for n in skin:
        for p in g.j['meshes'][n['mesh']]['primitives']:
            a = p['attributes']
            if a['POSITION'] in seen:
                continue
            seen.add(a['POSITION'])
            jo, we = g.data(a['JOINTS_0']), g.data(a['WEIGHTS_0']).astype(float)
            we = we / np.maximum(we.sum(1, keepdims=True), 1e-9)
            mm = np.einsum('vk,vkij->vij', we, m[jo])
            for what in ('POSITION', 'NORMAL', 'TANGENT'):
                if what not in a:
                    continue
                old = g.data(a[what]).astype(float)
                v = np.einsum('vij,vj->vi', mm[:, :3, :3], old[:, :3])
                v = v + mm[:, :3, 3] if what == 'POSITION' else unit(v)
                put(g, a[what], np.concatenate([v, old[:, 3:]], 1))
                if what == 'POSITION':
                    g.j['accessors'][a[what]]['min'], g.j['accessors'][a[what]]['max'] = v.min(0).tolist(), v.max(0).tolist()
    put(g, inv_i, np.stack([np.linalg.inv(new[j]).T.reshape(16) for j in js]))
    for i in g.order:
        if i in js:
            local = np.linalg.inv(new[g.parent[i]]) @ new[i] if g.parent[i] >= 0 else new[i]
            g.t[i], g.r[i], g.s[i] = local[:3, 3], mat_q(local), np.linalg.norm(local[:3, :3], axis=0)
            node = g.j['nodes'][i]
            node.pop('matrix', None)
            node['translation'], node['rotation'], node['scale'] = g.t[i].tolist(), g.r[i].tolist(), g.s[i].tolist()


def plain(g):
    """His skeletons are a hundred times as large as they seem, and lie on their backs. This takes that out, so that skin and bones are as they look from outside."""
    sk = g.j['skins'][0]
    js, rest = sk['joints'], g.rest()
    inv = g.data(sk['inverseBindMatrices']).reshape(-1, 4, 4).transpose(0, 2, 1).astype(float)
    m = np.stack([rest[j] @ inv[k] for k, j in enumerate(js)])
    q = mat_q(rest)
    for n in g.j['nodes']:
        if 'mesh' not in n or 'skin' not in n:
            continue
        for p in g.j['meshes'][n['mesh']]['primitives']:
            a = p['attributes']
            jo, we = g.data(a['JOINTS_0']), g.data(a['WEIGHTS_0']).astype(float)
            we = we / np.maximum(we.sum(1, keepdims=True), 1e-9)
            mm = np.einsum('vk,vkij->vij', we, m[jo])
            for what in ('POSITION', 'NORMAL'):
                v = np.einsum('vij,vj->vi', mm[:, :3, :3], g.data(a[what]).astype(float))
                v = v + mm[:, :3, 3] if what == 'POSITION' else unit(v)
                put(g, a[what], v)
                if what == 'POSITION':
                    g.j['accessors'][a[what]]['min'], g.j['accessors'][a[what]]['max'] = v.min(0).tolist(), v.max(0).tolist()
    new = np.repeat(np.eye(4)[None], len(rest), 0)
    for i in range(len(rest)):
        if i in js:
            x, y, z, w = q[i]
            new[i, :3, :3] = [[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)], [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)], [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]]
            new[i, :3, 3] = rest[i, :3, 3]
    put(g, sk['inverseBindMatrices'], np.stack([np.linalg.inv(new[j]).T.reshape(16) for j in js]))
    # His feet hang on nothing, and stay behind where one clip goes over into another. Here each hangs on the leg that ends at it.
    nodes = g.j['nodes']
    for i in js:
        if re.match(r'(IK|\w*Foot2?\.[LR]$)', g.names[i]):
            what, side = re.match(r'(?:IK)?(\w+?)(?:Leg|Foot2?)\.([LR])', g.names[i]).groups()
            shin = next(g.at[f'{what}{low}.{side}'] for low in ('LowerLeg', 'LowLeg', 'Leg3') if f'{what}{low}.{side}' in g.at)
            nodes[g.parent[i]]['children'].remove(i)
            nodes[shin].setdefault('children', []).append(i)
            g.parent[i] = shin
            g.hung = getattr(g, 'hung', []) + [i]
            print('  ', g.names[i], 'hangs on', g.names[shin])
    g.sort()
    for i in g.order:
        up = g.parent[i]
        local = np.linalg.inv(new[up]) @ new[i] if up >= 0 else new[i]
        g.t[i], g.r[i], g.s[i] = local[:3, 3], mat_q(local), 1
        node = g.j['nodes'][i]
        for k in ('matrix', 'scale'):
            node.pop(k, None)
        node['translation'], node['rotation'] = g.t[i].tolist(), g.r[i].tolist()


def put(g, i, vals, kind='<f4'):
    """Writes numbers over those that were there."""
    a = g.j['accessors'][i]
    v = g.j['bufferViews'][a['bufferView']]
    vals = np.asarray(vals, kind)
    start, step = v.get('byteOffset', 0) + a.get('byteOffset', 0), v.get('byteStride', 0) or vals.shape[1] * vals.itemsize
    for k, row in enumerate(vals):
        g.b[start + k * step:start + k * step + row.nbytes] = row.tobytes()


# ---------------------------------------------------------------- What his animal does

class Source:
    """One of his animals: how far everything has turned and moved from how it stands, as seen from outside."""
    def __init__(self, path, c):
        self.g, self.c = Glb(path), c
        self.rest = self.g.rest()
        self.q0 = mat_q(self.rest)
        self.p0 = self.rest[:, :3, 3]

    def at(self, name):
        return self.g.at[name]

    def clip(self, name, times):
        t, r, s = self.g.sample(self.g.clips()[name], times)
        m = self.g.world(t, r, s)
        return mat_q(m), m[..., :3, 3]


def spread(places, turns, wanted):
    """Turns at some shares of a length, read at others. turns: [frames, bones, 4]"""
    places = np.asarray(places, float)
    out = []
    for w in wanted:
        k = int(np.clip(np.searchsorted(places, w, 'right') - 1, 0, len(places) - 2)) if len(places) > 1 else 0
        if len(places) == 1:
            out.append(turns[:, 0])
            continue
        f = np.clip((w - places[k]) / max(places[k + 1] - places[k], 1e-9), 0, 1)
        out.append(slerp(turns[:, k], turns[:, k + 1], f))
    return np.stack(out, 1)


def lengthwise(p, chain, end=None):
    """Where the middle of each bone of a chain is, as a share of its length."""
    pts = [p[i] for i in chain] + ([end] if end is not None else [])
    d = np.cumsum([0] + [np.linalg.norm(b - a) for a, b in zip(pts, pts[1:])])
    d = d / max(d[-1], 1e-9)
    return [(d[k] + d[min(k + 1, len(d) - 1)]) / 2 for k in range(len(chain))]


def scaled(q, by):
    """More or less of a turn."""
    q = np.where(q[..., 3:] < 0, -q, q)
    a = 2 * np.arctan2(np.linalg.norm(q[..., :3], axis=-1), q[..., 3])
    return around_v(unit(q[..., :3]), a * by)


def around_v(axis, angle):
    return np.concatenate([np.sin(angle / 2)[..., None] * axis, np.cos(angle / 2)[..., None]], -1)


# ---------------------------------------------------------------- Making ours do it

class Maker:
    def __init__(self, g, c):
        self.g, self.c = g, c
        self.rest = g.rest()
        self.q0, self.p0 = mat_q(self.rest), self.rest[:, :3, 3].copy()
        self.joints = [i for i in g.order if i in set(g.j['skins'][0]['joints'])]
        pts = g.points()
        self.skin = [(p, j, w) for p, j, w in pts]
        self.floor = min(p[:, 1].min() for p, _, _ in pts)
        self.legs = c['legs']
        # Both feet of a pair stand side by side, wherever they were when it was modelled.
        self.foot = {}
        for a, b in c['pairs']:
            pa, pb = self.p0[g.at[self.legs[a]['bones'][-1]]], self.p0[g.at[self.legs[b]['bones'][-1]]]
            z, y, x = (pa[2] + pb[2]) / 2 + c.get('feet', {}).get(a[:1], 0), (pa[1] + pb[1]) / 2, max(abs(pa[0]), abs(pb[0])) * c.get('apart', 1)
            for n, p in ((a, pa), (b, pb)):
                self.foot[n] = np.array([x * np.sign(p[0]), y, z])
        self.stood = self.foot
        held = {}
        for n, leg in self.legs.items():
            low = set()
            def under(i):
                low.add(i)
                for ch in g.j['nodes'][i].get('children', []):
                    under(ch)
            under(g.at[leg['bones'][-1]])
            held[n] = []
            shares = [(w * np.isin(j, list(low))).sum(1) for p, j, w in self.skin]
            # Some feet are so small that no corner is theirs alone.
            held[n] = [x > min(0.6, 0.7 * max(y.max() for y in shares)) for x in shares]
        self.held = held

    def make(self, src, spec):
        """One clip of ours from one of his."""
        g, c, sc = self.g, self.c, src.c
        name = spec['of']
        length = src.g.length(src.g.clips()[name]) if name else spec['seconds']
        a, b = spec.get('from', 0.0), spec.get('to', length)
        speed = spec.get('speed', 1.0)
        n = max(3, int(round((b - a) / speed * FPS)) + 1)
        times = np.linspace(a, b, n)
        out = np.linspace(0, (b - a) / speed, n)
        Q, P = src.clip(name, times)
        D = qmul(Q, qinv(src.q0)[None])
        legs_time = {}
        if 'phases' in spec:
            # Another gait: every leg does the same as before, only at other moments.
            for leg, (shift, share) in spec['phases'].items():
                legs_time[leg] = src.clip(name, a + self.warp(src, spec, leg, np.linspace(0, 1, n), shift, share) * (b - a))
        hipS = np.mean([src.p0[src.at(sc['legs'][l]['bones'][0])] for l in sc['rear']], 0)
        hipT = np.mean([self.p0[g.at[self.legs[l]['bones'][0]]] for l in c['rear']], 0)
        scale = 1.0 if c.get('kin') else (hipT[1] - self.floor) / hipS[1]
        self.scale = scale
        self.foot = self.stood if c.get('own') else self.stance(src, scale)
        amp = spec.get('trunk', 1.0)

        # The trunk
        world = {}
        sb = [src.at(x) for x in sc['spine']]
        root = sb[0]
        Dr = scaled(D[:, sb], amp)
        if 'bob' in spec:
            Dr = scaled(Dr, spec.get('still', 0.4))
        spineT = [g.at[x] for x in c['spine']]
        zs = [src.p0[i][2] for i in sb] + [src.p0[src.at(sc['neck'][0])][2]]
        placesS = [((zs[k] + zs[k + 1]) / 2 - zs[0]) / (zs[-1] - zs[0]) for k in range(len(sb))]
        zt = [self.p0[i][2] for i in spineT] + [self.p0[g.at[c['neck'][0]]][2]]
        placesT = [((zt[k] + zt[k + 1]) / 2 - zt[0]) / (zt[-1] - zt[0]) for k in range(len(spineT))]
        placesT[0] = 0.0
        S = spread(placesS, Dr, placesT)
        for k, i in enumerate(spineT):
            world[i] = S[:, k]
        # Where the hips are: that place on his body, moved along with it
        pivot = hipS + (self.p0[spineT[0]] - hipT) / scale
        moved = P[:, root] + qrot(D[:, root], pivot - src.p0[root]) - pivot
        moved = moved * np.array(spec.get('moves', [1, 1, 1]))
        if 'bob' in spec:
            high, late = spec['bob']
            moved = np.stack([0 * times, high * hipS[1] * (0.5 - 0.5 * np.cos(2 * np.pi * (2 * np.linspace(0, 1, n) - late))) - spec.get('sinks', 0) * hipS[1], 0 * times], 1)
        elif 'sinks' in spec:
            moved = moved - np.array([0, spec['sinks'] * hipS[1], 0])
        moved = moved * scale
        # Neck and head
        nb = [src.at(x) for x in sc['neck']]
        nT = [g.at[x] for x in c['neck']]
        gain = spec.get('neck', 1.0)
        base = S[:, -1]
        headS, headT = src.at(sc['head']), g.at[c['head']]
        NS = np.stack([base] + [D[:, i] for i in nb], 1)
        pls = [0.0] + lengthwise(src.p0, nb, src.p0[headS])
        N = spread(pls, NS, lengthwise(self.p0, nT, self.p0[headT]))
        rel = lambda q, by: qmul(scaled(qmul(q, qinv(base)[:, None] if q.ndim == 3 else qinv(base)), by), base[:, None] if q.ndim == 3 else base)
        N, H = rel(N, gain), rel(D[:, headS], spec.get('head', 1.0) if gain == 1.0 else spec.get('head', gain))
        # The lower he holds his head, the more ours points where his does rather than turning as far, since not every neck rises as steeply as his.
        drop = src.p0[headS][1] - P[:, headS, 1]
        w = np.clip(drop / (0.45 * src.p0[headS][1]) * spec.get('dips', 1.0), 0, 1) if spec.get('dips', 1.0) else 0 * times
        w = w * w * (3 - 2 * w)
        if w.max() > 0.05:
            ends = nb + [headS]
            wayS = np.stack([unit(P[:, b] - P[:, a]) for a, b in zip(ends, ends[1:])], 1)
            wayS = unit(np.stack([np.stack([np.interp(x, lengthwise(src.p0, nb, src.p0[headS]), wayS[f, :, k]) for x in lengthwise(self.p0, nT, self.p0[headT])]) for f in range(n) for k in range(3)]).reshape(n, 3, len(nT)).transpose(0, 2, 1))
            ends = nT + [headT]
            for k, (i, j) in enumerate(zip(ends, ends[1:])):
                now = qrot(N[:, k], self.p0[j] - self.p0[i])
                N[:, k] = qmul(slerp(np.array([[0, 0, 0, 1.0]]), between(now, wayS[:, k]), w), N[:, k])
            snout = np.array([0, *self.c['snout']]) if 'snout' in self.c else None
            if snout is not None:
                want = unit(qrot(D[:, headS], unit(np.array([0, *sc['snout']]))))
                H = qmul(slerp(np.array([[0, 0, 0, 1.0]]), between(qrot(H, unit(snout)), want), w), H)
        for k, i in enumerate(nT):
            world[i] = N[:, k]
        world[headT] = H
        # Tail
        tb, tT = [src.at(x) for x in sc['tail']], [g.at[x] for x in c['tail']]
        if tb and tT:
            T = spread(lengthwise(src.p0, tb[:-1], src.p0[tb[-1]]), D[:, tb[:-1]], lengthwise(self.p0, tT))
            wag = spec.get('tail', c.get('wags', 1.0))
            hip = world[spineT[0]]
            T = qmul(scaled(qmul(T, qinv(hip)[:, None]), wag), hip[:, None])
            for k, i in enumerate(tT):
                # A heavy tail stays on the ground, whatever the hips do.
                world[i] = slerp(T[:, k], np.repeat(np.array([[0, 0, 0, 1.0]]), n, 0), (0.5 if k == 0 else 1.0) if c.get('drags') and not spec.get('falls') else 0.0)
        if 'sways' in spec:
            # Lizards bend from side to side, with each hind foot that they set down.
            turn = np.linspace(0, 2 * np.pi, n) + spec.get('late', 0.0)
            chain = spineT + nT + [headT]
            for k, i in enumerate(chain):
                x = min(1, k / max(1, len(spineT) - 1))
                bow = np.radians(spec['sways']) * (1 - 2 * x if k < len(spineT) else -0.2)
                world[i] = qmul(around(UP, bow * np.sin(turn)), world[i])
            for k, i in enumerate(tT):
                world[i] = qmul(around(UP, np.radians(spec['sways']) * (1.1 + 0.25 * k) * np.sin(turn - 0.75 * (k + 1))), world[i])
        if 'stinger' in c:
            bows = np.interp(np.linspace(0, 1, n), *zip(*spec.get('sting', [(0, 0), (1, 0)])))
            flat = np.interp(np.linspace(0, 1, n), *zip(*spec.get('uncurls', [(0, 0), (1, 0)])))
            for k, x in enumerate(c['stinger']):
                world[g.at[x]] = qmul(world[spineT[0]], around(SIDE, np.radians(bows * (0.6, 0.9, 1, 1, 0.85, 0.6)[k] - flat * (10, 20, 55, 105, 160, 205)[k])))
        # Ears and jaws
        for ours, his in c.get('follow', {}).items():
            if his in src.g.at:
                world[g.at[ours]] = qmul(H, qmul(qinv(D[:, headS]), D[:, src.at(his)]))
        if 'jaw' in spec and 'jaw' in c:
            opens = np.interp(np.linspace(0, 1, n), *zip(*spec['jaw']))
            jaw = g.at[c['jaw']]
            hq = world[headT]
            world[jaw] = qmul(hq, around(SIDE, np.radians(opens)))

        # The feet are where his are, as measured in legs.
        goals, steps = {}, {}
        for l, leg in self.legs.items():
            sl = sc['legs'][leg.get('like', l)]
            Dq, Pq = (D, P) if l not in legs_time else (qmul(legs_time[l][0], qinv(src.q0)[None]), legs_time[l][1])
            end = src.at(sl['foot'])
            way = Pq[:, end] - src.p0[end]
            way = way * np.array([spec.get('wide', c.get('wide', 1.0)), spec.get('lift', 1.0), spec.get('stride', 1.0) * (c.get('strides', 1.0) if spec.get('gait') else 1.0)])
            way = way.copy()
            if spec.get('gait'):
                way[:, 2], steps[l] = self.plant(way[:, 2], way[:, 1], out[1])
            goals[l] = [self.foot[l] + way * scale, Dq[:, end], [Dq[:, src.at(x)] for x in sl['bones']], None if c.get('own') else unit(Pq[:, end] - Pq[:, src.at(sl['bones'][-1])])]
        for l, (high, far) in spec.get('raises', {}).items():
            for side in 'LR':
                goals[l + side][0] = goals[l + side][0] + np.array([0, high, far]) * scale * hipS[1]
        if spec.get('flies'):
            # The game lifts whoever jumps. Here it only does what it does with its legs.
            air = np.maximum(0, np.min([goals[l][0][:, 1] - self.foot[l][1] for l in goals], 0))
            moved = moved - np.stack([0 * air, air, 0 * air], 1)
            for l in goals:
                goals[l][0] = goals[l][0] - np.stack([0 * air, air, 0 * air], 1)
        if 'rears' in spec:
            by = -np.radians(np.interp(np.linspace(0, 1, n), *zip(*spec['rears'])))
            k = np.hanning(9) / np.hanning(9).sum()
            by = np.convolve(np.pad(by, 4, 'edge'), k, 'valid')
            up = around(SIDE, by)
            for i in spineT:
                world[i] = qmul(up, world[i])
            # It keeps looking at whoever is in front of it.
            level = around(SIDE, by * 0.45)
            for i in nT + [headT]:
                world[i] = qmul(level, world[i])
            high = np.clip(-by / np.radians(45), 0, 1)
            # Its weight has to be above its hind feet.
            trunk = self.p0[spineT[-1]][2] - self.p0[spineT[0]][2]
            moved = moved + np.stack([0 * high, -0.05 * trunk * high, -spec.get('leans', 0.35) * trunk * high], 1)
            hips = self.p0[spineT[0]] + moved
            for l in ('FL', 'FR'):
                hang = goals[l][0] - hips
                first = self.p0[g.at[self.legs[l]['bones'][0]]] - self.p0[spineT[0]]
                # Its forelegs come off the ground and hang half bent.
                bent = first + (hang - first) * np.stack([1 - 0 * high, 1 - 0.3 * high, 1 + 0 * high], 1) + np.stack([0 * high, 0 * high, 0.22 * high * abs(hipT[1] - self.floor)], 1)
                goals[l][0] = hips + qrot(up, bent)
                goals[l][1] = qmul(around(SIDE, by * 0.35 + 0.7 * high), goals[l][1])
        if steps:
            # All feet that stand go back equally fast, since there is only one ground below them. His own slide a little.
            fast = np.mean([s[0] / s[1] for s in steps.values()])
            for l, (far, long, on, middle) in steps.items():
                z = goals[l][0][:, 2] - self.foot[l][2]
                z = (z - middle * scale) * fast * long / far + middle * scale * spec.get('centred', 0.5 if c.get('own') else 1.0)
                goals[l][0][:, 2] = z + self.foot[l][2]
        if not c.get('own') and not spec.get('falls') and not spec.get('rears'):
            # Its legs may be straighter than his. Then it goes a little lower instead of missing the ground.
            low = 0.0
            for _ in range(8):
                q, p = self.solve(world, moved - np.array([0, low, 0]), goals, n)
                miss = np.max([np.percentile(np.linalg.norm(p[g.at[leg['bones'][-1]]] - goals[l][0], axis=1), 85) for l, leg in self.legs.items()])
                if miss < 0.012 * (hipT[1] - self.floor):
                    break
                low += 0.008 * (hipT[1] - self.floor)
            moved = moved - np.array([0, low, 0])
            if low:
                print(f"   {spec['as']}: {100 * low / (hipT[1] - self.floor):.1f}% lower, still misses by {100 * miss / (hipT[1] - self.floor):.1f}%")
        q, p = self.solve(world, moved, goals, n)
        # Hoofs neither sink into the ground nor hang above it where his stand.
        if spec.get('grazes'):
            if spec['grazes'] is not True:
                w = np.interp(np.linspace(0, 1, n), *zip(*spec['grazes']))
            world, w = self.graze(world, nT, headT, w)
            held = self.mouth()
            most = np.nonzero(w > 0.95)[0][::3]
            # If its neck is too short for the grass, it leans down in front and bends its forelegs.
            lo, hi = 0.0, np.radians(spec.get('leans', c.get('leans', 16.0)))
            still = world
            for _ in range(8):
                by = (lo + hi) / 2
                q, p = self.solve(self.lean(still, spineT, nT + [headT], by * w), moved, goals, n)
                m = {i: (x[most], y[most], z) for i, (x, y, z) in self.matrices(q, p).items()}
                lo, hi = (by, hi) if self.lowest(m, held).min() > self.floor else (lo, by)
            world = self.lean(still, spineT, nT + [headT], lo * w)
            q, p = self.solve(world, moved, goals, n)
        falls = spec.get('falls', False)
        for _ in range(3):
            if falls:
                break
            m = self.matrices(q, p)
            for l in self.legs:
                low = self.lowest(m, self.held[l]) - self.floor
                goals[l][0][:, 1] += np.maximum(0, -low)
            q, p = self.solve(world, moved, goals, n)
        if falls:
            m = self.matrices(q, p)
            low = self.lowest(m, None) - self.floor
            # As its body comes down, nothing of it goes below the ground, and then it lies on that.
            lies = np.clip(np.linspace(0, 1, n) / 0.55, 0, 1)
            lift = np.where(low < 0, -low, -low * lies)
            k = np.array([1, 2, 3, 2, 1.0]) / 9
            lift = np.maximum(np.convolve(np.pad(lift, 2, 'edge'), k, 'valid'), 0 * lift - 1e3)
            for i in p:
                p[i] = p[i] + np.stack([0 * lift, lift, 0 * lift], 1)
        if spec.get('loop'):
            # The last picture is the first one.
            f = np.clip((np.arange(n) - (n - 5)) / 4, 0, 1)
            for i in self.joints:
                q[i] = slerp(q[i], np.repeat(q[i][:1], n, 0), f)
                p[i] = p[i] * (1 - f[:, None]) + p[i][:1] * f[:, None]
        self.report(spec, q, p, out)
        return out, q, p

    def stance(self, src, scale):
        """Its feet stand as far ahead of the hip or elbow as his do. Where they were when it was modelled says nothing about how it moves."""
        new = {}
        for l, leg in self.legs.items():
            sl = src.c['legs'][leg.get('like', l)]
            top, foot = src.p0[src.at(sl['bones'][0])], src.p0[src.at(sl['foot'])]
            pair = next(x for x in self.c['pairs'] if l in x)
            mine = np.mean([self.p0[self.g.at[self.legs[k]['bones'][leg.get('elbow', 0)]]][2] for k in pair])
            new[l] = np.array([*self.stood[l][:2], mine + (foot[2] - top[2]) * scale])
        return new

    def mouth(self):
        return [(w * (j == self.g.at[self.c['head']])).sum(1) > 0.6 for _, j, w in self.skin]

    def graze(self, world, neck, head, w):
        """Lets the neck hang down ahead with the face almost upright. What little his does meanwhile stays in it."""
        new = dict(world)
        w = w / max(w.max(), 1e-6)
        n = len(w)
        chain = neck + [head]
        one = np.array([[0, 0, 0, 1.0]])
        for k, i in enumerate(chain):
            if i == head:
                d, down = unit(np.array([0, *self.c['snout']])), self.c.get('face', 72.0)
            else:
                d = self.p0[chain[k + 1]] - self.p0[i]
                down = np.interp(k / max(1, len(neck) - 1), [0, 1], self.c.get('hangs', (42.0, 66.0)))
            to = np.array([0, -np.sin(np.radians(down)), np.cos(np.radians(down))])
            flat = qrot(world[i], d)
            # Which way it nibbles from side to side
            most = w > 0.9
            wobble = unit(flat) - unit(np.mean(unit(flat[most]), 0)) if most.any() else 0
            want = unit(to + 0.5 * np.clip(wobble, -0.3, 0.3))
            new[i] = qmul(slerp(one, between(flat, want), w), world[i])
        return new, w

    def lean(self, world, spine, front, by):
        new = dict(world)
        for i in spine:
            new[i] = qmul(around(SIDE, by), world[i])
        return new

    def plant(self, z, y, dt):
        """Moves a foot evenly while it stands. Returns how far and how long that is, too."""
        n = len(z) - 1
        z, y = z[:n].copy(), y[:n]
        low = y < y.min() + 0.13 * np.ptp(y)
        if low.sum() < 4:
            low = y <= np.sort(y)[3]
        # The longest time on the ground, around the end of the clip as well
        best = (0, 0)
        for a in range(n):
            if low[a] and not low[a - 1]:
                k = a
                while low[k % n] and k - a < n:
                    k += 1
                best = max(best, (k - a, a))
        count, a = best
        on = np.arange(a, a + count) % n
        # The ends of it are where it moves the other way.
        while count > 4 and z[on[1]] > z[on[0]]:
            on, count = on[1:], count - 1
        while count > 4 and z[on[-1]] > z[on[-2]]:
            on, count = on[:-1], count - 1
        if count < 3:
            on, count = (on[0] + np.arange(3)) % n, 3
        first, last = z[on[0]], z[on[-1]]
        if first - last < 0.05 * np.ptp(z):
            first, last = z.max(), z.min()
        z[on] = np.linspace(first, last, count)
        return np.r_[z, z[0]], (first - last, (count - 1) * dt, on, (first + last) / 2)

    def warp(self, src, spec, leg, x, shift, share):
        """Goes through a step so that the foot is on the ground for another share of the time."""
        name = spec['of']
        a, b = spec.get('from', 0.0), spec.get('to', src.g.length(src.g.clips()[name]))
        ts = np.linspace(0, 1, 121)[:-1]
        _, P = src.clip(name, a + ts * (b - a))
        end = src.at(src.c['legs'][self.legs[leg].get('like', leg)]['foot'])
        z = P[:, end, 2]
        v = np.roll(z, -1) - np.roll(z, 1)
        front, back = np.argmax(z), np.argmin(z)
        # It comes down where it is furthest ahead, and leaves where it is furthest back.
        down, up = ts[front], ts[back]
        stands = (up - down) % 1
        u = (x - shift) % 1
        old = np.where(u < share, u / share * stands, stands + (u - share) / (1 - share) * (1 - stands))
        return (down + old) % 1

    def solve(self, world, moved, goals, n):
        """Lays every bone, from the hips outwards."""
        g = self.g
        q, p = {}, {}
        bends = {}
        for l, leg in self.legs.items():
            for k, b in enumerate(leg['bones']):
                bends[g.at[b]] = (l, k)
        one = np.repeat(np.array([[0, 0, 0, 1.0]]), n, 0)
        D = {}
        for i in self.g.order:
            pa = g.parent[i]
            if i not in self.joints:
                continue
            if pa not in p:
                p[i] = self.p0[i] + (moved if i == g.at[self.c['spine'][0]] else 0 * moved)
                D[i] = world.get(i, one)
                continue
            p[i] = p[pa] + qrot(D[pa], self.p0[i] - self.p0[pa])
            if i == g.at[self.c['spine'][0]]:
                p[i] = p[i] + moved
            if i in bends:
                l, k = bends[i]
                if k == 0:
                    self.bend(l, p[i], D[pa], goals[l], D)
                # Those further down were laid together with it.
                continue_ = True
            else:
                D[i] = world.get(i, D[pa])
        if self.c.get('kin'):
            # His feet hang on nothing. They are where his lower legs end, and the toes hang on them.
            for l, leg in self.legs.items():
                shin, foot = (g.at[b] for b in leg['bones'][-2:])
                p[foot] = p[shin] + qrot(D[shin], self.p0[foot] - self.p0[shin])
                D[foot] = goals[l][1]
                for i in self.joints:
                    if g.parent[i] == foot and i != foot:
                        p[i], D[i] = p[foot] + qrot(D[foot], self.p0[i] - self.p0[foot]), D[foot]
        for i in self.joints:
            q[i] = qmul(D[i], np.repeat(self.q0[i][None], n, 0))
        # Bones between the root and the hips carry nobody, but the skin of some hangs on them.
        first = g.at[self.c['spine'][0]]
        up = g.parent[first]
        while up in p:
            q[up] = qmul(D[first], np.repeat(self.q0[up][None], n, 0))
            p[up] = p[first] + qrot(D[first], self.p0[up] - self.p0[first])
            up = g.parent[up]
        for i in self.joints:
            pa = g.parent[i]
        return q, p

    def bend(self, l, top, hold, goal, D):
        leg, g = self.legs[l], self.g
        ids = [g.at[b] for b in leg['bones']]
        to, foot, his, points = goal
        r = self.p0
        n = len(top)
        if len(ids) == 4 and len(his) == 2:
            # Forelegs of his go straight from the shoulder to the knee. Ours have an elbow in between.
            his = [his[0], his[0], his[1]]
        if len(ids) == 4:
            # What is below the hock turns as his does, and the two bones above it reach for it.
            cannon = his[2]
            if points is not None:
                cannon = qmul(between(qrot(cannon, r[ids[3]] - r[ids[2]]), points), cannon)
            hock = to - qrot(cannon, r[ids[3]] - r[ids[2]])
        else:
            hock = to
        a, b, c_ = r[ids[0]], r[ids[1]], r[ids[2]]
        la, lb = np.linalg.norm(b - a), np.linalg.norm(c_ - b)
        reach = hock - top
        d = np.linalg.norm(reach, axis=-1)
        full = (la + lb) * 0.995
        # Legs come to be straight gently rather than with a snap.
        soft = full * leg.get('soft', 0.04)
        d2 = np.where(d > full - soft, full - soft * np.exp(-(d - (full - soft)) / soft), d)
        d2 = np.maximum(d2, abs(la - lb) * 1.05 + 1e-4)
        if len(ids) == 4 and len(his) == 2:
            # Forelegs of his go straight from the shoulder to the knee. Ours have an elbow in between.
            his = [his[0], his[0], his[1]]
        if len(ids) == 4:
            # Whatever is missing comes from the hock.
            way = unit(reach)
            hock2 = top + way * d2[:, None]
            v = unit(to - hock2)
            cannon = qmul(between(qrot(cannon, r[ids[3]] - r[ids[2]]), v), cannon)
            hock = hock2
            reach = hock - top
        way = unit(reach)
        pole = qrot(slerp(hold, his[0], 0.5), np.array(leg['pole'], float))
        pole = unit(pole - np.sum(pole * way, -1, keepdims=True) * way)
        x = (la**2 - lb**2 + d2**2) / (2 * d2)
        h = np.sqrt(np.maximum(la**2 - x**2, 0))
        knee = top + way * x[:, None] + pole * h[:, None]
        end = top + way * d2[:, None]
        # Each bone first turns as his does, which decides how it is twisted, and then the rest of the way.
        q1 = qmul(between(qrot(hold, b - a), knee - top), hold)
        q2 = qmul(between(qrot(q1, c_ - b), end - knee), q1)
        D[ids[0]], D[ids[1]] = q1, q2
        if len(ids) == 4:
            f = r[ids[3]] - r[ids[2]]
            D[ids[2]] = qmul(between(qrot(q2, f), qrot(cannon, f)), q2)
        # Feet keep to the ground as his do, but look the way that the leg does.
        D[ids[-1]] = foot
        for i in ids[1:]:
            pass

    def matrices(self, q, p):
        n = len(next(iter(q.values())))
        js = self.g.j['skins'][0]['joints']
        inv0 = {i: qinv(self.q0[i]) for i in js}
        return {i: (qmul(q[i], np.repeat(inv0[i][None], n, 0)), p[i], self.p0[i]) for i in js}

    def lowest(self, m, held):
        """How low the skin gets, at each moment."""
        low = None
        for k, (pts, j, w) in enumerate(self.skin):
            on = held[k] if held is not None else np.ones(len(pts), bool)
            if held is None and len(pts) > 1500:
                on = np.zeros(len(pts), bool)
                on[::len(pts) // 1500] = True
            if not on.any():
                continue
            pts, j, w = pts[on], j[on], w[on]
            y = 0
            n = len(next(iter(m.values()))[0])
            y = np.zeros((n, len(pts)))
            for col in range(j.shape[1]):
                for i in np.unique(j[:, col]):
                    s = (j[:, col] == i) & (w[:, col] > 0)
                    if not s.any():
                        continue
                    d, at, stood = m[i]
                    y[:, s] += w[s, col] * (qrot(d[:, None], (pts[s] - stood)[None])[..., 1] + at[:, None, 1])
            y = np.partition(y, min(3, y.shape[1] - 1), axis=1)[:, :4].mean(1) if held is not None else np.percentile(y, self.c.get('sinks', 6), axis=1)
            low = y if low is None else np.minimum(low, y)
        return low

    def report(self, spec, q, p, out):
        """How fast the ground goes by below its feet while they stand on it, once it is as long as in the game."""
        if not spec.get('gait'):
            return
        k = self.size
        said, slips = [], []
        dt = out[1]
        for l, leg in self.legs.items():
            e = p[self.g.at[leg['bones'][-1]]]
            low = e[:, 1] < e[:, 1].min() + 0.12 * np.ptp(e[:, 1]) + 1e-4
            v = -np.gradient(e[:, 2], dt)
            on = low & (v > 0.5 * np.median(v[low]))
            if on.any():
                said.append(np.median(v[on]) * k)
                slips.append(np.std(v[on]) * k)
        print(f"   {spec['as']}: {out[-1]:.2f} s, the ground goes by at {np.mean(said):.2f} m/s ({' '.join(f'{x:.2f}' for x in said)}), uneven by {np.mean(slips):.2f}")


def write(g, name, out, q, p):
    """From how bones are seen from outside to how they are seen from the one that they hang on"""
    js = set(g.j['skins'][0]['joints'])
    rest = g.rest()
    q0 = mat_q(rest)
    turns, places = {}, {}
    for i in g.order:
        if i not in js:
            continue
        pa = g.parent[i]
        n = len(out)
        pq = q[pa] if pa in q else np.repeat(q0[pa][None] if pa >= 0 else np.array([[0, 0, 0, 1.0]]), n, 0)
        pp = p[pa] if pa in p else np.repeat(rest[pa, :3, 3][None] if pa >= 0 else np.zeros((1, 3)), n, 0)
        size = np.linalg.norm(rest[pa, :3, :3], axis=0) if pa >= 0 else np.ones(3)
        t = qmul(qinv(pq), q[i])
        t = t * np.where(np.cumprod(np.where(np.sum(t * np.roll(t, 1, 0), -1) < 0, -1, 1) * np.r_[1, np.ones(n - 1)])[:, None] < 0, -1, 1)
        turns[i] = t
        at = qrot(qinv(pq), p[i] - pp) / size
        if np.abs(at - g.t[i]).max() > 1e-4 or i in getattr(g, 'hung', ()):
            places[i] = at
    g.animate(name, out, turns, places)


RENAMED = {'neck1': ('Neck1', 'Neck'), 'head': ('Head',), 'spine2': ('Torso2',)}


def copied(g, src, spec, maker):
    """A clip of his for one that has his bones: every bone does exactly what his does."""
    name = spec['of']
    length = src.g.length(src.g.clips()[name])
    a, b, speed = spec.get('from', 0.0), spec.get('to', length), spec.get('speed', 1.0)
    n = max(3, int(round((b - a) / speed * FPS)) + 1)
    Q, P = src.clip(name, np.linspace(a, b, n))
    rest = g.rest()
    q0 = mat_q(rest)
    q, p = {}, {}
    for i in g.j['skins'][0]['joints']:
        his = next(x for x in RENAMED.get(g.j['nodes'][i]['name'], ()) + (g.j['nodes'][i]['name'],) if x in src.g.at)
        k = src.at(his)
        q[i] = qmul(qmul(Q[:, k], qinv(src.q0[k])[None]), np.repeat(q0[i][None], n, 0))
        p[i] = P[:, k]
    if spec.get('falls'):
        # Some of ours are rounder than his, and lie higher.
        low = maker.lowest(maker.matrices(q, p), None) - maker.floor
        lies = np.clip(np.linspace(0, 1, n) / 0.55, 0, 1)
        lift = np.where(low < 0, -low, -low * lies)
        lift = np.convolve(np.pad(lift, 2, 'edge'), np.array([1, 2, 3, 2, 1.0]) / 9, 'valid')
        for i in p:
            p[i] = p[i] + np.stack([0 * lift, lift, 0 * lift], 1)
    out = np.linspace(0, (b - a) / speed, n)
    if spec.get('gait') and c_legs(maker):
        maker.report(spec, q, p, out)
    return out, q, p


def c_legs(maker):
    return all(b in maker.g.at for leg in maker.legs.values() for b in leg['bones'])


def main():
    raw, his = sys.argv[1], sys.argv[2]
    only = sys.argv[3:] or list(BEASTS)
    for name in only:
        c = BEASTS[name]
        file = os.path.join(raw, name + '-rig.glb')
        if c.get('bones'):
            bone(os.path.join(raw, name + '.glb'), name, file)
        g = Glb(file)
        g.j['animations'] = []
        z = np.concatenate([p[:, 2] for p, _, _ in g.points()])
        size = c['long'] / np.ptp(z)
        if c.get('bits'):
            gather(g)
        if 'cut' in c:
            mind(g, c)
        if c.get('kin'):
            plain(g)
        else:
            straighten(g, c)
        maker = Maker(g, c)
        maker.size = size
        z = np.concatenate([p[:, 2] for p, _, _ in g.points()])
        print(f'{name}: {np.ptp(z) * size:.3f} m long now')
        known = {}
        for spec in c['clips']:
            f = spec.get('by', c['by'])
            if f not in known:
                from beasts import SOURCES
                file, kind = SOURCES[f]
                known[f] = Source(os.path.join(his, file + '.glb'), kind)
            if c.get('kin') and 'own' not in spec:
                write(g, spec['as'], *copied(g, known[f], spec, maker))
            else:
                write(g, spec['as'], *maker.make(known[f], spec))
        g.save(os.path.join(raw, name + '-set.glb'))


if __name__ == '__main__':
    main()
