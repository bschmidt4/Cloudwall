"""
Turns the animals that Quaternius made (CC0) into ours. Their bones stay as they are, so that his clips fit them exactly. Their bodies become smooth, and
all of them are painted by hand, as it were: broad strokes along the body, dark above and light below.

  blender -b --factory-startup -P art/moves/bodies.py -- <folder with the raw models> [wolf horse ...]

Reads <raw>/quaternius/<his>.glb and writes <raw>/<name>-rig.glb. Blender's axes: up is Z, ahead is -Y, its left is +X.
"""
import bpy, bmesh, sys, os, math
import numpy as np
from mathutils import Vector

RAW, *ONLY = sys.argv[sys.argv.index('--') + 1:]
SIDE = 512
# How many pixels the picture of some is wide
SIDES = {'horse': 1024}


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def noise(p, seed=0):
    """Soft noise from 0 to 1 at points in space."""
    p = np.asarray(p, float) + seed * 17.31
    i = np.floor(p).astype(np.int64)
    f = p - i
    f = f * f * (3 - 2 * f)
    out = 0
    for c in range(8):
        o = np.array([c & 1, c >> 1 & 1, c >> 2 & 1])
        k = i + o
        h = (k[:, 0] * 374761393 + k[:, 1] * 668265263 + k[:, 2] * 1274126177) & 0xffffffff
        h = ((h ^ (h >> 13)) * 1103515245) & 0xffffffff
        h = ((h ^ (h >> 16)) & 0xffff) / 65535
        out = out + h * np.prod(np.where(o, f, 1 - f), 1)
    return out


def cells(p, seed=0):
    """How far it is to the nearest and the second nearest of some points strewn about."""
    i = np.floor(p).astype(np.int64)
    best = np.full((len(p), 2), 9.0)
    for x in (-1, 0, 1):
        for y in (-1, 0, 1):
            for z in (-1, 0, 1):
                k = i + [x, y, z]
                at = k + np.stack([noise(k * 1.37 + 0.5, seed + s) for s in (1, 2, 3)], 1)
                d = np.linalg.norm(p - at, axis=1)
                far = np.maximum(d, best[:, 0])
                best[:, 0] = np.minimum(d, best[:, 0])
                best[:, 1] = np.minimum(best[:, 1], far)
    return best


# ---------------------------------------------------------------- Shape

class Clay:
    """The corners of a body, and how much each bone holds them."""
    def __init__(self, ob, arm):
        self.ob, self.arm = ob, arm
        self.m = np.array(ob.matrix_world)
        self.v = np.array([v.co for v in ob.data.vertices]) @ self.m[:3, :3].T + self.m[:3, 3]
        self.names = [g.name for g in ob.vertex_groups]
        self.w = np.zeros((len(self.v), len(self.names)))
        for k, v in enumerate(ob.data.vertices):
            for g in v.groups:
                self.w[k, g.group] = g.weight
        self.w /= np.maximum(self.w.sum(1, keepdims=True), 1e-9)
        self.stuff = np.zeros((len(self.v), len(ob.data.materials)))
        for f in ob.data.polygons:
            for k in f.vertices:
                self.stuff[k, f.material_index] = 1

    def on(self, *names):
        """How much each corner hangs on bones whose names begin with one of these. With a = in front it has to be the whole name."""
        whole, begins = [n[1:] for n in names if n[0] == '='], tuple(n for n in names if n[0] != '=')
        return self.w[:, [k for k, n in enumerate(self.names) if n in whole or n.startswith(begins)]].sum(1)

    def of(self, *names):
        return self.stuff[:, [k for k, m in enumerate(self.ob.data.materials) if m.name.split('.0')[0] in names]].max(1)

    def at(self, bone):
        return np.array(self.arm.matrix_world @ self.arm.data.bones[bone].head_local)

    def scale(self, w, about, by):
        self.v += w[:, None] * (np.array(by) - 1) * (self.v - about)

    def move(self, w, by):
        self.v += w[:, None] * np.array(by)

    def swell(self, w, by):
        """Outwards, all around"""
        self.put()
        n = np.array([v.normal for v in self.ob.data.vertices]) @ np.linalg.inv(self.m[:3, :3])
        self.v += (w * by)[:, None] * n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)

    def relax(self, w, times=3):
        """Evens out what sticks out."""
        e = np.array([x.vertices for x in self.ob.data.edges])
        n = np.bincount(e.ravel(), minlength=len(self.v))
        for _ in range(times):
            s = np.zeros_like(self.v)
            np.add.at(s, e[:, 0], self.v[e[:, 1]])
            np.add.at(s, e[:, 1], self.v[e[:, 0]])
            self.v += w[:, None] * 0.6 * (s / np.maximum(n, 1)[:, None] - self.v)

    def put(self):
        inv = np.linalg.inv(self.m)
        self.ob.data.vertices.foreach_set('co', (self.v @ inv[:3, :3].T + inv[:3, 3]).ravel())
        self.ob.data.update()


def legs(c):
    return c.on('Front', 'BackLeg', 'BackUp', 'BackLow', 'IK', 'FF', 'BackFoot', 'BackHip')


def horse(c):
    hair = c.of('Hair')
    tail, mane = hair * c.on('Tail'), hair * (1 - c.on('Tail'))
    c.scale(tail, c.at('Tail3'), (2.0, 1.35, 1.0))
    c.move(mane * smooth(3.0, 4.4, c.v[:, 2]), (0.0, 0.03, 0.09))
    # Its steps go away, as locks will lie on it.
    c.relax(mane * smooth(0.06, 0.14, np.abs(c.v[:, 0])), 8)
    c.swell(c.on('Torso', 'Back') * (1 - hair) * (1 - legs(c)), 0.05)
    # Fine legs, and a finer nose
    c.scale(smooth(-2.75, -3.5, c.v[:, 1]) * c.on('head', 'Head'), c.at('Head') + [0, -0.6, -0.5], (0.86, 1, 0.92))


def mule(c):
    c.scale(c.of('Hair') * c.on('Tail'), c.at('Tail3'), (1.5, 1.2, 1.0))
    c.swell(c.on('Torso', 'Back') * (1 - legs(c)), 0.05)
    c.scale(c.on('Ear'), c.at('Ear1.L') * [0, 1, 1], (1.0, 1, 1.12))


def wolf(c):
    c.swell(c.on('Neck', 'Torso3', 'Torso2') * (1 - legs(c)) * 0.8, 0.045)
    c.swell(c.on('Tail') * 0.8, 0.03)


def toad(c):
    trunk = c.on('Back', 'Hips', 'Torso', 'Shoulders', 'Neck', 'Head', 'Body') * (1 - legs(c))
    c.scale(trunk, np.array([0, 0, 0.75]), (1.5, 0.98, 1.38))
    c.move(trunk * smooth(0.8, 0.3, c.v[:, 2]), (0, 0, -0.1))
    c.scale(c.on('Head'), c.at('Head'), (1.08, 0.86, 0.95))
    c.swell(legs(c), 0.07)


def crawler(c):
    c.relax(c.on('Abdomen'), 3)
    c.scale(c.on('Abdomen'), c.at('Abdomen'), (1.3, 1.2, 1.2))
    c.swell(c.on('Front', 'Mid', 'BackLeg'), 0.035)
    c.swell(c.on('Thorax', 'Head'), 0.05)


# ---------------------------------------------------------------- What else belongs to it

def blob(name, color, bone, at, size, turn=(0, 0, 0), bend=None, kind='ball', cuts=2):
    """A rounded thing that hangs on one bone. Bones: {name: share}"""
    if kind == 'ball':
        bpy.ops.mesh.primitive_uv_sphere_add(segments=12, ring_count=8, radius=1)
    else:
        bpy.ops.mesh.primitive_cube_add(size=2)
    o = bpy.context.object
    o.name = name
    if kind == 'box':
        m = o.modifiers.new('b', 'BEVEL')
        m.width, m.segments = 0.28, 2
        bpy.ops.object.modifier_apply(modifier='b')
    co = np.array([v.co for v in o.data.vertices])
    if bend:
        co = bend(co)
    from mathutils import Euler
    r = np.array(Euler([math.radians(x) for x in turn]).to_matrix())
    co = (co * np.array(size)) @ r.T + np.array(at)
    o.data.vertices.foreach_set('co', co.ravel())
    mat = bpy.data.materials.new(color)
    o.data.materials.append(mat)
    for b, w in (bone if isinstance(bone, dict) else {bone: 1.0}).items():
        o.vertex_groups.new(name=b).add(range(len(co)), w, 'REPLACE')
    return o


def extras(name, c):
    """What a mule carries"""
    h = lambda b: c.at(b)
    if name == 'mule':
        t = {'Torso2': 0.5, 'Torso': 0.5}
        out = [blob('blanket', 'Cloth', t, (0, 0.06, 2.42), (0.63, 0.6, 0.56), kind='box', bend=lambda co: np.stack([co[:, 0] * (1 - 0.18 * (co[:, 2] > 0)), co[:, 1], np.where(co[:, 2] > 0, co[:, 2] - 0.25 * co[:, 0] ** 2, co[:, 2])], 1))]
        for s in (1, -1):
            out.append(blob('bag', 'Bag', t, (s * 0.75, 0.08, 2.18), (0.2, 0.46, 0.36), (0, s * -6, 0), kind='box'))
            out.append(blob('flap', 'Flap', t, (s * 0.765, 0.08, 2.4), (0.205, 0.48, 0.17), (0, s * -6, 0), kind='box'))
            out.append(blob('buckle', 'Brass', t, (s * 0.975, 0.08, 2.26), (0.02, 0.06, 0.06), kind='box'))
        out.append(blob('roll', 'Roll', t, (0, 0.06, 3.06), (0.6, 0.17, 0.17), kind='ball', bend=lambda co: np.stack([np.sign(co[:, 0]) * np.abs(co[:, 0]) ** 0.45, co[:, 1], co[:, 2]], 1)))
        return out
    return []


# ---------------------------------------------------------------- Hair

class Skin:
    """The surface of a body, to lay hair on, and how much each bone holds it"""
    def __init__(self, ob, only=None, without=None):
        """only, without: the beginning of the names of the bones that count, or that don't"""
        from mathutils.bvhtree import BVHTree
        self.ob, m = ob, np.array(ob.matrix_world)
        self.v = np.array([v.co for v in ob.data.vertices]) @ m[:3, :3].T + m[:3, 3]
        self.faces = [list(f.vertices) for f in ob.data.polygons]
        if only or without:
            mine = {g.index for g in ob.vertex_groups if g.name.startswith(only or without)}
            held = [(sum(g.weight for g in v.groups if g.group in mine) > (0.5 if only else 0.35)) == bool(only) for v in ob.data.vertices]
            self.faces = [f for f in self.faces if all(held[k] for k in f)]
        self.tree = BVHTree.FromPolygons([Vector(v) for v in self.v], self.faces)
        self.names = [g.name for g in ob.vertex_groups]

    def hit(self, start, way):
        at = self.tree.ray_cast(Vector(start), Vector(way).normalized())
        return None if at[0] is None else np.array(at[0])

    def holds(self, at):
        """The bones that hold what is nearest. Ears turn without taking the hair along."""
        _, _, f, _ = self.tree.find_nearest(Vector(at))
        out = {}
        for k in self.faces[f]:
            near = 1 / (1e-3 + np.linalg.norm(self.v[k] - at))
            for g in self.ob.data.vertices[k].groups:
                if not self.names[g.group].startswith('Ear'):
                    out[self.names[g.group]] = out.get(self.names[g.group], 0) + g.weight * near
        return out or {'Head': 1.0}


def lock(skin, path, out, wide, thick, seed, lift=None, tilt=0.0, begins=0.55):
    """A lock of hair along a path, flat on its skin and pointed at its end. out: which way is away from the skin at each point.
    lift: moves a corner that would be below the skin, given how far above it belongs
    tilt: how far one edge lies above the other, so that each covers a part of the next. begins: how wide it is at its root"""
    n = len(path)
    ways = np.gradient(path, axis=0)
    corners, faces, along, across = [], [], [], []
    for k in range(n - 1):
        t = k / (n - 1)
        full = min(1.0, begins + 2.2 * t) * (1 - t ** 2.4) ** 0.8
        o = out[k] / np.linalg.norm(out[k])
        side = np.cross(ways[k], o)
        side /= max(np.linalg.norm(side), 1e-9)
        for a, b in ((-1, -0.35), (-0.3, 0.75), (0.42, 0.9), (1, -0.35)):
            c = path[k] + side * a * wide * full * 0.5 + o * (b * thick + abs(tilt) * (1 + a * np.sign(tilt)) / 2) * full
            corners.append(lift(c, o, max(0.006, 0.5 * (b + 0.4) * thick + abs(tilt) * (1 + a * np.sign(tilt)) / 2 * full)) if lift and k else c)
            along.append(t)
            across.append((a + 1) / 2)
    corners.append(lift(path[-1], out[-1], 0.008) if lift else path[-1])
    along.append(1.0)
    across.append(0.5)
    for k in range(n - 2):
        for i in range(4):
            j = (i + 1) % 4
            faces.append((k * 4 + i, k * 4 + j, k * 4 + 4 + j, k * 4 + 4 + i))
    for i in range(4):
        faces.append(((n - 2) * 4 + i, (n - 2) * 4 + (i + 1) % 4, len(corners) - 1))
    faces.append((3, 2, 1, 0))
    me = bpy.data.meshes.new('lock')
    me.from_pydata([Vector(c) for c in corners], [], faces)
    ob = bpy.data.objects.new('lock', me)
    bpy.context.scene.collection.objects.link(ob)
    me.materials.append(bpy.data.materials.new('Lock'))
    for name, x in (('along', along), ('across', across), ('which', [seed] * len(corners))):
        me.attributes.new(name, 'FLOAT', 'POINT').data.foreach_set('value', np.array(x, np.float32))
    for i in range(len(corners)):
        k = min(i // 4, n - 1)
        w = skin.holds(path[k])
        total = sum(w.values())
        for b, x in w.items():
            (ob.vertex_groups.get(b) or ob.vertex_groups.new(name=b)).add([i], x / total, 'REPLACE')
    return ob


def even(x, times=2):
    x = np.array(x, float)
    for _ in range(times):
        x[1:-1] = x[1:-1] * 0.5 + (x[:-2] + x[2:]) * 0.25
    return x


def plait(skin, path, out, wide, seed, lift=None):
    """Hair in a plait along a path: short strands that cross from one side to the other"""
    far = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(path, axis=0), axis=1))])
    at = lambda x, of: np.array([np.interp(x, far, of[:, k]) for k in range(3)])
    step, locks = wide * 0.62, []
    count = int(far[-1] / step)
    for k in range(count):
        s, thin = 1 if k % 2 else -1, 1 - 0.35 * k / count
        o = at(k * step, out)
        way = at((k + 1) * step, path) - at(k * step, path)
        side = np.cross(way, o)
        side /= max(np.linalg.norm(side), 1e-9)
        pts = np.array([at((k + t * 2.1) * step, path) + side * s * wide * thin * (0.46 - 0.62 * t) + o / np.linalg.norm(o) * wide * 0.16 * math.sin(t * 3.1) for t in (0, 0.3, 0.65, 1)])
        locks.append(lock(skin, pts, np.array([o] * 4), wide * 0.72 * thin, wide * 0.3, seed + k * 0.37, lift, begins=0.8))
    # What is left of it below its knot
    end = np.array([at(far[-1] - step + t * wide * 1.9, path) + (path[-1] - path[-2]) / np.linalg.norm(path[-1] - path[-2]) * max(0, t * wide * 1.9 - step) for t in (0, 0.35, 0.7, 1)])
    locks.append(lock(skin, end, np.array([out[-1]] * 4), wide * 0.75, wide * 0.4, seed, lift))
    return locks


def hair_of_horse(ob, arm):
    """All ways in which a horse can wear its hair, as {name: locks}. The game shows some of them. On most they stay within the outline that was there already."""
    skin, dice = Skin(ob, without=('Ear2', 'Ear3', 'Ear4')), np.random.default_rng(4)
    many = iter(range(1000))
    first, last = -2.44, -1.38

    def sideways(c, o, above):
        s = np.sign(o[0])
        at = skin.hit((s * 3, c[1], c[2]), (-s, 0, 0))
        return c if at is None else np.array([s * max(abs(c[0]), abs(at[0]) + above), c[1], c[2]])

    def top(y, x=0.02):
        at = skin.hit((x, y, 9), (0, 0, -1))
        return None if at is None else at[2]

    def falls(side, y, long, off, sways, over=0.0, n=7):
        """Where hair lies that falls from the crest of its neck"""
        z, pts = top(y, side * 0.02), []
        for t in np.linspace(0, 1, n):
            q = np.array([0, y + sways * math.sin(t * 2.4) + 0.16 * t, z - 0.015 - long * t ** 1.15])
            at = skin.hit((side * 3, q[1], q[2]), (-side, 0, 0))
            pts.append((side * (abs(at[0]) if at is not None else 0.03), q[1], q[2]))
        pts = np.array(pts)
        # It hangs from the highest point and never dips into a hollow.
        x = np.maximum.accumulate(np.abs(pts[:, 0]))
        pts[:, 0] = side * (even(np.maximum(x * 0.75 + np.abs(pts[:, 0]) * 0.25, np.abs(pts[:, 0]))) + off)
        pts[0] = (side * (0.015 - over), y, z + 0.008)
        ways = np.tile([side * 1.0, 0, 0.25], (n, 1))
        ways[0] = (side * 0.5, 0, 1)
        return pts, ways

    def rows(side, what, over=0.0):
        out = []
        for row, (count, long, wide, off) in enumerate(what):
            for i in range(count):
                y = first + (last - first) * (i + 0.5 * row) / (count - 0.5)
                far = long * (1 - 0.42 * abs(2 * i / (count - 1) - 1) ** 2) * dice.uniform(0.86, 1.12)
                pts, ways = falls(side, y, far, off, dice.uniform(0.02, 0.12), over)
                out.append(lock(skin, pts, ways, wide * dice.uniform(0.9, 1.15), 0.05, next(many), lambda c, o, a, off=off: sideways(c, o, a + off * 0.5), tilt=side * 0.045))
        return out
    # What falls over its forehead
    middle = np.array([0, -2.5, 4.05])

    def forwards(c, o, above):
        way = (c - middle) * [0, 1, 1]
        far = np.linalg.norm(way)
        way /= far
        at = skin.hit(middle * [0, 1, 1] + [c[0], 0, 0] + way * 3, -way)
        more = 0 if at is None else np.linalg.norm((at - middle)[1:]) + above - far
        # Where an ear is, there is a hole.
        return c + way * more if 0 < more < 0.12 else c

    def forelock(which, short=1.0):
        out = []
        for x, long, bends in which:
            pts, ways = [], []
            for t in np.linspace(0, 1, 8):
                turn = 0.12 + 1.27 * t * long * short
                way = np.array([0, -math.sin(turn), math.cos(turn)])
                start = middle + [x * (1 - 0.35 * t) + bends * math.sin(3 * t), 0, 0] + way * 3
                at = skin.hit(start, -way)
                before = np.linalg.norm((pts[-1] - middle)[1:]) if pts else 0.55
                far = np.linalg.norm((at - middle)[1:]) if at is not None else before
                far = far if abs(far - before) < 0.2 else before
                pts.append(middle + [start[0], 0, 0] + way * (far + 0.02))
                ways.append(way)
            out.append(lock(skin, even(pts, 1), np.array(ways), 0.17, 0.045, next(many), forwards))
        return out
    front = ((-0.09, 0.92, -0.05), (0.1, 0.86, 0.06), (-0.05, 1.08, 0.03), (0.06, 1.0, -0.03), (0.0, 1.16, 0.02))
    out = {
        'mane-loose': [x for side in (1, -1) for x in rows(side, ((11, 0.74, 0.27, 0.02), (9, 0.52, 0.22, 0.045)))] + forelock(front),
        # Long, and all on its right side
        'mane-side': rows(-1, ((12, 1.02, 0.3, 0.02), (11, 0.78, 0.26, 0.05), (9, 0.5, 0.24, 0.08)), over=0.07) + forelock([(x + 0.02, long * 1.12, bends) for x, long, bends in front]),
    }
    # Cut short, so that it stands up
    cut = []
    for i in range(17):
        y = first - 0.08 + (last - first + 0.1) * i / 16
        z, far = top(y), 0.2 * (1 - 0.5 * abs(i / 8 - 1) ** 3) * dice.uniform(0.92, 1.08)
        if z is not None:
            pts = np.array([(0.012 * (-1) ** i, y - 0.05 * t, z - 0.05 + (far + 0.05) * t) for t in (0, 0.4, 0.75, 1)])
            cut.append(lock(skin, pts, np.array([(1.0, 0, 0)] * 4), 0.19, 0.055, next(many), begins=0.9))
            pts = pts * [-1, 1, 1]
            cut.append(lock(skin, pts, np.array([(-1.0, 0, 0)] * 4), 0.19, 0.055, next(many), begins=0.9))
    out['mane-short'] = cut + forelock(front[:4], 0.55)
    # In plaits, all on its right side
    out['mane-plaits'] = []
    for i in range(8):
        pts, ways = falls(-1, first + (last - first) * i / 7, 0.62 - 0.14 * abs(i / 3.5 - 1), 0.05, 0.03, 0.05, n=9)
        out['mane-plaits'] += plait(skin, pts, ways, 0.13, next(many) * 1.0, lambda c, o, a: sideways(c, o, a))
    out['mane-plaits'] += rows(-1, ((13, 0.2, 0.2, 0.015),), over=0.09) + forelock(front[2:], 0.7)
    # The tail
    skin = Skin(ob, 'Tail')
    bones = [np.array(arm.matrix_world @ arm.data.bones[f'Tail{k}'].head_local) for k in range(2, 8)]
    bones.append(bones[-1] + (bones[-1] - bones[-2]) * 0.62)
    line = np.array(bones)
    def on(t):
        k = np.clip(t, 0, 1) * (len(line) - 1)
        i = min(int(k), len(line) - 2)
        return line[i] + (line[i + 1] - line[i]) * (k - i)
    out['tail-loose'] = []
    for i in range(20):
        turn, begins = i * 2.4, (0.0, 0.14, 0.3, 0.45)[i % 4] + dice.uniform(0, 0.1)
        ends = dice.uniform(0.86, 1.0)
        pts, ways = [], []
        for t in np.linspace(0, 1, 9):
            u = begins + (ends - begins) * t
            c = on(u)
            way = (on(min(1, u + 0.05)) - on(max(0, u - 0.05)))
            way /= np.linalg.norm(way)
            a = np.array([1.0, 0, 0])
            b = np.cross(way, a)
            o = a * math.cos(turn + 0.35 * t) + b * math.sin(turn + 0.35 * t)
            at = skin.hit(c + o * 1.0, -o)
            wide = min(0.5, np.linalg.norm(at - c)) if at is not None else 0.06
            pts.append(c + o * (wide + 0.02))
            ways.append(o)
        pts = even(pts, 2)
        out['tail-loose'].append(lock(skin, pts, np.array(ways), dice.uniform(0.2, 0.28), 0.045, next(many), tilt=0.03, begins=0.55 if begins < 0.12 else 0.05))
    # One thick plait instead of all that. It is as good from every side.
    start = np.array([0, 1.52, 3.24])
    line = np.concatenate([[start], line])
    line[1:, 1] -= 0.05
    path = even([on(t) for t in np.linspace(0, 0.97, 22)], 3)
    path[0] = start
    ways = np.gradient(path, axis=0)
    out['tail-plait'] = []
    for turn in (0, 90, 180, 270):
        o = np.array([np.cross(w, (1.0, 0, 0)) / np.linalg.norm(w) * math.cos(math.radians(turn)) + np.array([1.0, 0, 0]) * math.sin(math.radians(turn)) for w in ways])
        out['tail-plait'] += plait(skin, path + o * 0.065, o, 0.21, next(many) * 1.0)
    # Long hair above its hooves
    out['feathers'] = []
    skin = Skin(ob, ('Front', 'Back', 'IK', 'FF'))
    for side in (1, -1):
        for places in (((-1.33, 0.66), (-1.31, 0.39), (-1.42, 0.08)), ((1.86, 0.66), (1.82, 0.39), (1.71, 0.08))):
            ys, zs = zip(*places)
            for i in range(9):
                turn = 2 * math.pi * i / 9 + dice.uniform(-0.15, 0.15)
                back = 0.5 + 0.5 * math.sin(turn)
                pts, ways = [], []
                for t in np.linspace(0, 1, 5):
                    z = 0.42 + 0.22 * back - (0.33 + 0.24 * back) * t
                    c = np.array([side * 0.42, np.interp(-z, [-x for x in zs], ys), z])
                    o = np.array([math.cos(turn), math.sin(turn), 0])
                    at = skin.hit(c + o * 0.6, -o)
                    pts.append(c + o * ((min(0.24, np.linalg.norm(at - c)) if at is not None else 0.1) + 0.012 + 0.05 * t))
                    ways.append(o + [0, 0, 0.2])
                out['feathers'].append(lock(skin, even(pts, 1), np.array(ways), 0.17, 0.03, next(many), tilt=0.02))
    for name, locks in out.items():
        mat = bpy.data.materials.new('Lock-' + name)
        for o in locks:
            o.data.materials[0] = mat
    # What was its tail belongs to the loose one.
    old = bpy.data.materials.new('Hair-tail-loose')
    ob.data.materials.append(old)
    tails = {g.index for g in ob.vertex_groups if g.name.startswith('Tail')}
    held = [sum(g.weight for g in v.groups if g.group in tails) > 0.5 for v in ob.data.vertices]
    for f in ob.data.polygons:
        if ob.data.materials[f.material_index].name.startswith('Hair') and all(held[k] for k in f.vertices):
            f.material_index = len(ob.data.materials) - 1
    return out


HAIR = {'horse': hair_of_horse}


# ---------------------------------------------------------------- Paint

def pieces(me):
    """To which way of wearing its hair each side belongs. Its body belongs to all of them, and has none."""
    names = [m.name.split('-', 1)[1].split('.0')[0] if m.name.startswith(('Lock-', 'Hair-')) else '' for m in me.materials]
    return [names[f.material_index] for f in me.polygons]


def shade(ob, rays=36, reach=1.3):
    """How open to the sky each corner is (0 to 1), and how much it sticks out (-1 to 1), for the light and the shadows that are painted on"""
    from mathutils.bvhtree import BVHTree
    m = np.array(ob.matrix_world)
    me = ob.data
    v = np.array([x.co for x in me.vertices]) @ m[:3, :3].T + m[:3, 3]
    n = np.array([x.normal for x in me.vertices]) @ np.linalg.inv(m[:3, :3])
    n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)
    # Each only shades what is there together with it.
    of, sides, points = pieces(me), [list(f.vertices) for f in me.polygons], [Vector(x) for x in v]
    trees = {k: BVHTree.FromPolygons(points, [s for s, o in zip(sides, of) if o in (k, '', *(['tail-loose'] if not k else []))]) for k in set(of)}
    mine = [''] * len(v)
    for s, o in zip(sides, of):
        for i in s:
            mine[i] = o or mine[i]
    k = np.arange(rays) + 0.5
    up, turn = 1 - 2 * k / rays, k * 2.39996
    ball = np.stack([np.sqrt(1 - up * up) * np.cos(turn), np.sqrt(1 - up * up) * np.sin(turn), up], 1)
    open_ = np.zeros(len(v))
    for i in range(len(v)):
        d = ball + n[i] * 1.02
        d /= np.maximum(np.linalg.norm(d, axis=1, keepdims=True), 1e-9)
        s = Vector(v[i] + n[i] * 0.012)
        for w in d:
            far = trees[mine[i]].ray_cast(s, Vector(w), reach)[3]
            open_[i] += 1 if far is None else 0.6 * (far / reach) ** 0.7
    open_ /= rays
    e = np.array([x.vertices for x in me.edges])
    count = np.maximum(np.bincount(e.ravel(), minlength=len(v)), 1)
    def around(x):
        s = np.zeros_like(x)
        np.add.at(s, e[:, 0], x[e[:, 1]])
        np.add.at(s, e[:, 1], x[e[:, 0]])
        return s / (count if x.ndim == 1 else count[:, None])
    out = ((v - around(v)) * n).sum(1) / np.maximum(around(np.linalg.norm(v - around(v), axis=1)) + 0.02, 1e-6)
    for _ in range(3):
        out, open_ = out * 0.5 + around(out) * 0.5, open_ * 0.7 + around(open_) * 0.3
    return open_, np.clip(out, -1, 1)


def near_line(y, z, *points):
    """How far it is to a line through some points, seen from the side"""
    q, best = np.stack([y, z], 1), np.full(len(y), 9.0)
    for a, b in zip(points[:-1], points[1:]):
        a, b = np.array(a, float), np.array(b, float)
        t = np.clip((q - a) @ (b - a) / ((b - a) @ (b - a)), 0, 1)
        best = np.minimum(best, np.linalg.norm(q - a - t[:, None] * (b - a), axis=1))
    return best


def paint_horse(p, n, of, stuff):
    """Its coat comes from the game. What is painted here is the light on it, with the shadows, as on all other animals, and what no coat hides."""
    x, y, z = p.T
    ax = np.abs(x)
    ao, out = stuff['ao'], stuff['sticks']
    # Short hair, combed from its head to its tail, and down its legs
    leg = smooth(2.25, 1.75, z)
    comb = strokes(p, n, (1.4, 0.22, 1.4), 0.55, 3) * (1 - leg) + strokes(p, n, (1.6, 1.6, 0.25), 0.5, 4) * leg
    broad = strokes(p, n, (0.5, 0.35, 0.5), 1.6, 7)
    sides = smooth(0.12, 0.3, ax)
    light = 0.80 + 0.07 * n[:, 2]
    # Muscles: light where they swell, and dark in between
    for cy, cz, ry, rz, by in ((-1.28, 2.72, 0.42, 0.5, 0.13), (1.02, 2.78, 0.5, 0.58, 0.14), (-0.1, 2.95, 0.75, 0.4, 0.09), (-1.9, 3.35, 0.34, 0.3, 0.07), (-2.66, 3.86, 0.27, 0.24, 0.13), (-1.36, 1.95, 0.17, 0.4, 0.08), (1.05, 2.15, 0.22, 0.34, 0.08)):
        light += by * sides * np.exp(-(((y - cy) / ry) ** 2 + ((z - cz) / rz) ** 2) * 1.1)
    for wide, by, line in (
            (0.10, 0.24, ((-0.98, 3.42), (-0.76, 2.95), (-0.88, 2.5), (-1.1, 2.16))),
            (0.10, 0.17, ((-1.2, 3.4), (-1.52, 3.0), (-1.68, 2.62))),
            (0.07, 0.15, ((-0.84, 2.72), (-1.1, 2.55), (-1.34, 2.52))),
            (0.08, 0.14, ((-2.32, 3.6), (-1.98, 3.1), (-1.74, 2.72))),
            (0.12, 0.24, ((0.36, 3.12), (0.46, 2.72), (0.74, 2.3))),
            (0.08, 0.15, ((1.12, 3.3), (1.38, 2.75), (1.5, 2.2), (1.68, 1.7))),
            (0.06, 0.13, ((0.8, 2.3), (1.02, 1.95), (1.4, 1.6))),
            (0.055, 0.20, ((-2.42, 4.02), (-2.36, 3.8), (-2.48, 3.62), (-2.7, 3.56))),
            (0.045, 0.12, ((-2.86, 4.0), (-3.02, 3.84), (-3.16, 3.74)))):
        light -= by * 0.8 * sides * np.exp(-(near_line(y + 0.05 * broad, z, *line) / (wide * (1.9 if wide > 0.055 else 1.4))) ** 1.5)
    light *= 0.42 + 0.58 * smooth(0.25, 0.9, ao)
    light += 0.16 * np.clip(out, -0.8, 0.6)
    light *= 1 - 0.24 * smooth(2.55, 1.95, z) * smooth(0.2, -0.7, n[:, 2]) * (1 - leg)
    light = np.clip(light * (1 + 0.055 * comb + 0.045 * broad), 0.12, 1.0)
    ends = strokes(p, n, (2.4, 2.4, 0.3), 0.5, 11) * leg + strokes(p, n, (1.5, 0.4, 1.5), 0.5, 12) * (1 - leg)
    # What is the same on every horse, whatever its coat: first its color, and how much of the coat it hides
    top, hides = np.zeros((len(p), 3)), np.zeros(len(p))
    def put(w, k):
        nonlocal top, hides
        w = np.clip(w, 0, 1)
        whole = w + hides * (1 - w)
        top = (np.asarray(k) * w[:, None] + top * (hides * (1 - w))[:, None]) / np.maximum(whole, 1e-6)[:, None]
        hides = whole
    # A nose to breathe with, and a mouth
    hole = np.sqrt(((y + 3.355 + 0.25 * (z - 3.6)) / 0.042) ** 2 + ((z - 3.6) / 0.062) ** 2)
    light *= 1 + 0.25 * smooth(1.75, 1.2, hole) * sides_of(ax, 0.05)
    put(smooth(1.15, 0.8, hole) * sides_of(ax, 0.05), rgb(24, 17, 17))
    put(np.exp(-(near_line(y, z, (-3.44, 3.44), (-3.3, 3.47), (-3.12, 3.52)) / 0.016) ** 2) * 0.85, rgb(30, 22, 22))
    # Inside of the ears
    light *= 1 - 0.55 * smooth(4.42, 4.52, z) * smooth(0.15, 0.6, -n[:, 1]) * (ax > 0.1)
    # Eyes: a dark rim, a brown ball with a light in it, and a lid above
    ey, ez = (y + 2.925), (z - 4.14) - 0.08 * (y + 2.925)
    eye = np.sqrt((ey / 0.078) ** 2 + ((ez + 0.004) / np.where(ez > 0, 0.066, 0.05)) ** 2)
    at_side = sides_of(ax, 0.1)
    light *= 1 - 0.32 * smooth(2.2, 1.0, eye) * at_side
    light *= 1 + 0.5 * np.exp(-(near_line(ey, ez, (-0.12, 0.035), (-0.05, 0.1), (0.05, 0.1), (0.12, 0.035)) / 0.02) ** 2) * at_side
    put(smooth(1.2, 1.05, eye) * at_side, rgb(20, 14, 14))
    put(smooth(0.95, 0.75, eye) * at_side, rgb(66, 38, 24) * (0.75 - 5.5 * np.minimum(ez, 0.03))[:, None])
    put(smooth(0.62, 0.45, np.sqrt((ey / 0.066) ** 2 + (ez / 0.062) ** 2)) * at_side, rgb(12, 9, 10))
    put(smooth(0.018, 0.011, np.hypot(ey + 0.022, ez - 0.02)) * at_side, rgb(250, 246, 238))
    # Hooves, with rings
    put(of('Hooves')[:, 0], rgb(104, 86, 68) * (0.62 + 0.55 * smooth(0.0, 0.2, z) + 0.1 * np.sin(z * 95))[:, None])
    # Hair in strands: dark at its roots, lighter where it bends towards the light
    old, hair = of('Hair')[:, 0] * np.where(y < 0.4, smooth(0.2, 0.1, ax), 1), of('Lock')[:, 0]
    tone = (0.42 + 0.12 * strokes(p, n, (3, 1, 0.3), 0.48, 5)) * (0.6 + 0.5 * ao)
    t, u, k = stuff['along'], stuff['across'], stuff['which']
    q = np.stack([u * 7.5 + k * 3.7, t * 1.3 + k, k * 1.9], 1)
    strand = noise(q, 21) * 0.65 + noise(q * [2.3, 1, 1], 22) * 0.35
    glow = np.exp(-((t - 0.36 - 0.12 * (strand - 0.5)) / 0.2) ** 2)
    fine = 0.5 + 0.55 * strand + 0.95 * glow * smooth(0.42, 0.75, strand) + 0.25 * t
    fine *= (0.45 + 0.6 * smooth(0.25, 0.8, ao)) * (0.55 + 0.45 * np.sin(np.clip(u, 0, 1) * math.pi) ** 0.6) * (0.85 + 0.15 * ((k * 0.618) % 1))
    tone = tone + (fine * 0.5 - tone) * hair
    all_ = np.clip(old + hair, 0, 1)
    light = light + (tone - light) * all_
    # The game puts these together with a coat. See coat.gdshader.
    stuff['maps'] = {'paint': np.concatenate([top, hides[:, None]], 1), 'parts': np.stack([light, all_, ends * 0.5 + 0.5], 1)}
    coat_ = light[:, None] * (rgb(150, 98, 62) * (1 - all_)[:, None] + rgb(70, 52, 46) * 1.6 * all_[:, None])
    return coat_ + (top - coat_) * hides[:, None]


def sides_of(ax, far):
    """1 on both sides of the head, and 0 along its middle"""
    return smooth(far, far + 0.03, ax)


def rgb(*x):
    return np.array(x, float) / 255


def strokes(p, n, along=(1, 0.28, 1), size=1.0, seed=0):
    """How light each spot is, from -1 to 1: broad strokes that follow the body from its head to its tail"""
    q = p * np.array(along) / size
    a = noise(q * 9, seed) * 0.6 + noise(q * 19, seed + 1) * 0.4
    a = np.floor(a * 7) / 7 * 0.55 + a * 0.45
    return (a - 0.5) * 2


def coat(p, n, base, dark, light, size, belly=(0.15, -0.55), seed=0):
    """Dark on the back, light below, in strokes"""
    s = strokes(p, n, size=size, seed=seed)
    up = n[:, 2] + 0.28 * s
    c = base + (dark - base) * smooth(0.25, 0.9, up)[:, None]
    c = c + (light - c) * smooth(belly[0], belly[1], up)[:, None]
    return c * (1 + 0.13 * s)[:, None]


def paint(name, p, n, stuff, size, high):
    """p: where on the body, n: which way it looks, stuff: {name of its material: how much}, size: a tenth of its height in his units"""
    of = lambda *k: np.clip(sum(stuff.get(x, 0) for x in k), 0, 1)[:, None] if any(x in stuff for x in k) else np.zeros((len(p), 1))
    s = strokes(p, n, size=size, seed=3)[:, None]
    x, y, z = p.T
    put = lambda c, w, k: c + (np.asarray(k) * (1 + 0.12 * s) - c) * np.clip(w, 0, 1)
    low = lambda a, b: smooth(a, b, z + 0.12 * size * 3 * s[:, 0])[:, None]
    if name == 'horse':
        return paint_horse(p, n, of, stuff)
    if name == 'mule':
        c = coat(p, n, rgb(122, 88, 62), rgb(88, 62, 46), rgb(196, 172, 142), size, (0.0, -0.5))
        c = put(c, low(1.25, 0.7), rgb(64, 48, 40))
        c = put(c, smooth(-2.62, -2.85, y)[:, None], rgb(214, 200, 178))
        c = put(c, of('Hair'), rgb(48, 38, 34))
        c = put(c, of('Hooves'), rgb(56, 48, 44))
        c = put(c, of('Eye_Dark', 'Eye_White'), rgb(20, 16, 16))
        for k, v in dict(Cloth=(54, 82, 132), Bag=(46, 72, 118), Flap=(128, 84, 50), Brass=(206, 164, 88), Roll=(176, 148, 104)).items():
            c = put(c, of(k), rgb(*v) * (1.0 + 0.16 * n[:, 2:3]))
        edge = of('Cloth') * (np.abs(np.abs(y[:, None] - 0.06) - 0.54) < 0.045)
        return put(c, edge, rgb(212, 184, 120))
    if name == 'wolf':
        c = coat(p, n, rgb(112, 108, 104), rgb(62, 61, 64), rgb(186, 178, 166), size, (0.1, -0.35))
        c = put(c, of('Main_Light') * 0.8, rgb(198, 190, 178))
        c = put(c, low(1.0, 0.5) * 0.6, rgb(150, 130, 108))
        c = put(c, smooth(2.2, 2.6, y)[:, None], rgb(44, 43, 46))
        c = put(c, of('Nose'), rgb(26, 24, 26))
        return put(c, of('Eyes_Black'), rgb(196, 148, 52) * 0.9)
    if name == 'toad':
        c = coat(p, n, rgb(104, 106, 56), rgb(74, 78, 42), rgb(214, 196, 142), size, (-0.1, -0.6))
        warts = cells(p / 0.2, 2)[:, 0]
        c = put(c, (smooth(0.3, 0.2, warts) * smooth(-0.1, 0.3, n[:, 2]))[:, None] * 0.7, rgb(150, 132, 74))
        c = put(c, (smooth(0.55, 0.42, cells(p / 0.55, 9)[:, 0]) * smooth(0.0, 0.4, n[:, 2]))[:, None] * 0.45, rgb(56, 56, 34))
        c = put(c, of('Yellow') * 0.7, rgb(222, 202, 146))
        c = put(c, of('Red'), rgb(222, 132, 40))
        return put(c, of('Black'), rgb(20, 18, 16))
    if name == 'crawler':
        c = coat(p, n, rgb(62, 84, 104), rgb(92, 128, 146), rgb(44, 40, 48), size, (-0.1, -0.7))
        limb = smooth(0.95, 1.2, np.abs(x))[:, None]
        c = put(c, limb * 0.75, rgb(52, 58, 72))
        c = put(c, limb * smooth(0.12, 0.0, np.abs(np.linalg.norm(p * [1, 1, 0], axis=1) % 0.85 - 0.4))[:, None] * 0.8, rgb(158, 172, 172))
        mark = smooth(0.13, 0.07, np.abs(np.abs(x) - 0.2 - 0.12 * np.sin(y * 6))) * smooth(0.45, 0.7, n[:, 2]) * smooth(0.75, 1.0, y)
        c = put(c, mark[:, None], rgb(214, 212, 188))
        return put(c, of('Material.001'), rgb(226, 74, 44))
    raise KeyError(name)


def spread(values, filled):
    """A picture with these colors where it is filled, that go on a little beyond that"""
    side = len(filled)
    out = np.zeros((side, side, 4))
    out[..., 3] = 1
    n = values.shape[1]
    out[..., :n] = values.mean(0)
    out[filled, :n] = values
    for _ in range(4):
        s, k = np.zeros((side, side, n)), np.zeros((side, side))
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
            r = np.roll(filled, (dy, dx), (0, 1))
            s += np.roll(out[..., :n], (dy, dx), (0, 1)) * r[..., None]
            k += r
        new = ~filled & (k > 0)
        out[new, :n] = s[new] / k[new][:, None]
        filled = filled | new
    return out


def texture(ob, name, high):
    """Finds out which spot of the body each pixel shows, and paints that."""
    me, SIDE = ob.data, SIDES.get(name, 512)
    me.calc_loop_triangles()
    m = np.array(ob.matrix_world)
    v = np.array([x.co for x in me.vertices]) @ m[:3, :3].T + m[:3, 3]
    n = np.array([x.normal for x in me.vertices]) @ np.linalg.inv(m[:3, :3])
    n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)
    names = [x.name for x in me.materials]
    hard = np.array([any(k in x for k in ('Eye', 'Hoo', 'Tusk', 'Cloth', 'Bag', 'Flap', 'Brass', 'Roll', 'Nose', 'Snout', 'Puff', 'Hair', 'Lock', 'Ear')) or x in ('Red', 'Black', 'Brown', 'Material.001') for x in names])
    share = np.zeros((len(v), len(names)))
    for f in me.polygons:
        for k in f.vertices:
            share[k, f.material_index] += 1
    share /= np.maximum(share.sum(1, keepdims=True), 1)
    count = len(names)
    if name in HAIR:
        # What is known about each corner comes along, as if it were a material.
        more = dict(zip(('ao', 'sticks'), shade(ob)))
        for k in ('along', 'across', 'which'):
            more[k] = np.zeros(len(v), np.float32)
            me.attributes[k].data.foreach_get('value', more[k])
        share = np.concatenate([share, np.stack(list(more.values()), 1)], 1)
        names, hard = names + list(more), np.concatenate([hard, np.zeros(len(more), bool)])
    uv = np.array([x.uv for x in me.uv_layers.active.data]) * SIDE - 0.5
    P, N, G = np.zeros((SIDE, SIDE, 3)), np.zeros((SIDE, SIDE, 3)), np.zeros((SIDE, SIDE, len(names)))
    on, twice = np.zeros((SIDE, SIDE), bool), 0
    for t in me.loop_triangles:
        a, b, c = uv[list(t.loops)]
        lo, hi = np.floor(np.minimum(np.minimum(a, b), c)).astype(int) - 1, np.ceil(np.maximum(np.maximum(a, b), c)).astype(int) + 1
        lo, hi = np.maximum(lo, 0), np.minimum(hi, SIDE - 1)
        d = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
        if abs(d) < 1e-9 or (hi < lo).any():
            continue
        X, Y = np.meshgrid(np.arange(lo[0], hi[0] + 1), np.arange(lo[1], hi[1] + 1))
        w0 = ((b[1] - c[1]) * (X - c[0]) + (c[0] - b[0]) * (Y - c[1])) / d
        w1 = ((c[1] - a[1]) * (X - c[0]) + (a[0] - c[0]) * (Y - c[1])) / d
        w = np.stack([w0, w1, 1 - w0 - w1], -1)
        # A little over the edge, so that no seam shows
        inside = (w > -0.02).all(-1)
        # Two places that share a pixel would show each other's colors.
        deep = (w > 0.02).all(-1)
        if deep.any():
            here = np.clip(w, 0, 1) @ v[list(t.vertices)]
            twice += int((deep & on[Y, X] & (np.linalg.norm(P[Y, X] - here, axis=-1) > 0.12)).sum())
        near = (w > -0.6).all(-1) & ~on[Y, X]
        put = inside | near
        if not put.any():
            continue
        w = np.clip(w[put], 0, 1)
        w /= w.sum(1, keepdims=True)
        k = list(t.vertices)
        y, x = Y[put], X[put]
        P[y, x], N[y, x] = w @ v[k], w @ n[k]
        s = w @ share[k]
        me_ = np.zeros(len(names))
        me_[t.material_index] = 1
        s = np.where(hard, me_, s)
        G[y, x] = s
        on[Y[inside], X[inside]] = True
        # Marks what is only near as free for others, but keeps it.
    if twice:
        print(f'   {twice} pixels of {name} belong to two places')
    filled = np.abs(P).sum(-1) > 0
    p, nn = P[filled], N[filled]
    nn /= np.maximum(np.linalg.norm(nn, axis=1, keepdims=True), 1e-9)
    stuff = {}
    for k, x in enumerate(names):
        key = x if x.startswith('Material') or k >= count else x.split('.0')[0]
        key = 'Lock' if key.startswith('Lock-') else 'Hair' if key.startswith('Hair-') else key
        stuff[key] = stuff.get(key, 0) + G[filled][:, k]
    col = np.clip(paint(name, p, nn, stuff, high / 10, high), 0, 1)
    out = spread(col, filled)
    if 'maps' not in stuff:
        # What stays as it is, whatever color the rest of it has. See hides.py.
        own = sum((x for k, x in stuff.items() if any(k.startswith(w) for w in ('Eye', 'Hoo', 'Cloth', 'Bag', 'Flap', 'Brass', 'Roll', 'Nose')) or k in ('Red', 'Black', 'Material.001')), np.zeros(len(p)))
        stuff['maps'] = {'keep': np.repeat(own[:, None], 3, 1)}
    for k, x in stuff.get('maps', {}).items():
        keep = bpy.data.images.new(k, SIDE, SIDE, alpha=True)
        keep.alpha_mode = 'CHANNEL_PACKED'
        keep.pixels.foreach_set(spread(np.clip(x, 0, 1), filled).astype(np.float32).ravel())
        keep.filepath_raw, keep.file_format = f'{RAW}/{name}-{k}.png', 'PNG'
        keep.save()
    im = bpy.data.images.new(name, SIDE, SIDE)
    im.pixels.foreach_set(out.astype(np.float32).ravel())
    im.pack()
    mat = bpy.data.materials.new('painted')
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes['Principled BSDF']
    bsdf.inputs['Roughness'].default_value = 1
    t = mat.node_tree.nodes.new('ShaderNodeTexImage')
    t.image = im
    mat.node_tree.links.new(t.outputs[0], bsdf.inputs['Base Color'])
    # Every way of wearing its hair stays a piece of its own.
    parts = pieces(me) if name in HAIR else [''] * len(me.polygons)
    kinds = sorted(set(parts))
    me.materials.clear()
    for k in kinds:
        one = mat.copy() if k else mat
        one.name = k or 'painted'
        me.materials.append(one)
    me.polygons.foreach_set('material_index', np.array([kinds.index(k) for k in parts]))


BODIES = {
    'horse': ('Horse-qvTrSG9pZF', horse), 'mule': ('Donkey-qmX6nhnvp7', mule), 'wolf': ('Wolf-P1gU3Qkr9r', wolf), 'toad': ('Frog-9Z2V8fpazF', toad), 'crawler': ('Spider-yRYJiAJyiM', crawler),
}


def make(name):
    his, shape = BODIES[name]
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=f'{RAW}/quaternius/{his}.glb')
    skins = [o for o in bpy.data.objects if o.type == 'MESH' and o.find_armature()]
    ob = max(skins, key=lambda o: len(o.data.vertices))
    arm = ob.find_armature()
    for o in list(bpy.data.objects):
        if o.type == 'MESH' and o is not ob:
            bpy.data.objects.remove(o)
    if arm.animation_data:
        arm.animation_data_clear()
    arm.data.pose_position = 'REST'
    for a in list(bpy.data.actions):
        bpy.data.actions.remove(a)
    bpy.context.view_layer.objects.active = ob
    ob.select_set(True)
    # Flat ones have every corner once for each side of it.
    b = bmesh.new()
    b.from_mesh(ob.data)
    size = max(ob.dimensions) / np.array(ob.matrix_world.to_scale())[0]
    bmesh.ops.remove_doubles(b, verts=b.verts, dist=size * 2e-4)
    bmesh.ops.join_triangles(b, faces=b.faces, angle_face_threshold=math.radians(25), angle_shape_threshold=math.radians(35))
    b.to_mesh(ob.data)
    b.free()
    c = Clay(ob, arm)
    shape(c)
    c.put()
    more = extras(name, c)
    m = ob.matrix_world.inverted()
    for o in more:
        o.data.transform(m)
        o.matrix_world = ob.matrix_world
        o.parent = ob.parent
        o.matrix_world = ob.matrix_world
    # Rounds it off. That takes something away from thin legs, which they get back beforehand.
    old = c.v.copy()
    ob.modifiers.clear()
    s = ob.modifiers.new('round', 'SUBSURF')
    s.levels = s.render_levels = 1
    for _ in range(2):
        e = ob.evaluated_get(bpy.context.evaluated_depsgraph_get())
        w = np.array([v.co for v in e.data.vertices][:len(old)]) @ c.m[:3, :3].T + c.m[:3, 3]
        c.v += 0.6 * (old - w)
        c.put()
        bpy.context.view_layer.update()
    bpy.ops.object.select_all(action='DESELECT')
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.modifier_apply(modifier='round')
    if name in HAIR:
        locks = [x for some in HAIR[name](ob, arm).values() for x in some]
        for o in locks:
            o.data.transform(m)
            o.parent, o.matrix_world = ob.parent, ob.matrix_world
        more += locks
        for k in ('along', 'across', 'which'):
            ob.data.attributes.new(k, 'FLOAT', 'POINT')
    for o in more:
        o.select_set(True)
    if more:
        bpy.ops.object.join()
    c = Clay(ob, arm)
    face = c.on('Head') * (1 - np.array([m.name.startswith('Lock') for m in ob.data.materials]) @ c.stuff.T)
    small = [m.name.startswith('Lock') for m in ob.data.materials]
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.mesh.normals_make_consistent(inside=False)
    bpy.ops.uv.smart_project(angle_limit=math.radians(48 if name in HAIR else 70), island_margin=0.006)
    if name in HAIR:
        # Its face gets more of the picture than the rest.
        bpy.ops.object.mode_set(mode='OBJECT')
        uv = ob.data.uv_layers.active.data
        for f in ob.data.polygons:
            if small[f.material_index]:
                for k in f.loop_indices:
                    uv[k].uv = uv[k].uv * 0.6 + Vector((4, 4))
            elif min(face[k] for k in f.vertices) > 0.5:
                for k in f.loop_indices:
                    uv[k].uv = uv[k].uv * 2.2 + Vector((2, 2))
        bpy.ops.object.mode_set(mode='EDIT')
        bpy.ops.mesh.select_all(action='SELECT')
        bpy.ops.uv.select_all(action='SELECT')
        bpy.ops.uv.pack_islands(margin=0.004)
    bpy.ops.object.mode_set(mode='OBJECT')
    ob.data.polygons.foreach_set('use_smooth', np.ones(len(ob.data.polygons), bool))
    if hasattr(ob.data, 'attributes'):
        for a in [a.name for a in ob.data.attributes if a.name == 'sharp_edge' or a.name == 'custom_normal']:
            ob.data.attributes.remove(ob.data.attributes[a])
    ob.data.update()
    bpy.context.view_layer.update()
    m = np.array(ob.matrix_world)
    high = (np.array([v.co for v in ob.data.vertices]) @ m[:3, :3].T)[:, 2]
    texture(ob, name, float(np.ptp(high)))
    a = ob.modifiers.new('bones', 'ARMATURE')
    a.object = arm
    for old_, new_ in (('Neck1', 'neck1'), ('Neck', 'neck1'), ('Head', 'head'), ('Torso2', 'spine2')):
        if old_ in arm.data.bones:
            arm.data.bones[old_].name = new_
    arm.data.pose_position = 'POSE'
    ob.data.calc_loop_triangles()
    print(f'BODY {name}: {len(ob.data.loop_triangles)} triangles')
    bpy.ops.export_scene.gltf(filepath=f'{RAW}/{name}-rig.glb', export_animations=False, export_def_bones=False, export_skins=True, export_image_format='AUTO')


for name in ONLY or list(BODIES):
    make(name)
