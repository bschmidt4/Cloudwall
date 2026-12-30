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
    # The mane falls to one side.
    c.scale(mane, np.array([0, 0, 0]), (2.0, 1, 1))
    c.move(mane * smooth(3.0, 4.4, c.v[:, 2]), (0.0, 0.03, 0.09))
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


# ---------------------------------------------------------------- Paint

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
        # Its color comes from the game, so it is almost white wherever that should show.
        c = coat(p, n, rgb(205, 203, 200), rgb(176, 173, 170), rgb(232, 230, 226), size)
        c = put(c, low(1.55, 0.95), rgb(62, 56, 54))
        c = put(c, smooth(-3.1, -3.55, y)[:, None] * of('Muzzle', 'Main', 'Main_Dark', 'Main_Light') * 0.85, rgb(84, 74, 70))
        # The skin that shows between the hairs of its tail is as dark as they are.
        from mathutils.kdtree import KDTree
        ends = p[(of('Hair')[:, 0] > 0.5) & (y > 0)][::7]
        tree = KDTree(len(ends))
        for i, e in enumerate(ends):
            tree.insert(e, i)
        tree.balance()
        off = np.array([tree.find(e)[2] if e[1] > ends[:, 1].min() - 0.3 else 9 for e in p])
        dark = np.maximum(of('Hair'), smooth(0.24, 0.12, off)[:, None])
        c = put(c, dark, rgb(46, 41, 42) * (1 + 0.35 * strokes(p, n, (3, 1, 0.3), size, 5))[:, None])
        c = put(c, of('Hooves'), rgb(58, 50, 45))
        return put(c, of('Eye_Black', 'Eye_White') * 1.0, rgb(20, 16, 16))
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


def texture(ob, name, high):
    """Finds out which spot of the body each pixel shows, and paints that."""
    me = ob.data
    me.calc_loop_triangles()
    m = np.array(ob.matrix_world)
    v = np.array([x.co for x in me.vertices]) @ m[:3, :3].T + m[:3, 3]
    n = np.array([x.normal for x in me.vertices]) @ np.linalg.inv(m[:3, :3])
    n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)
    names = [x.name for x in me.materials]
    hard = np.array([any(k in x for k in ('Eye', 'Hoo', 'Tusk', 'Cloth', 'Bag', 'Flap', 'Brass', 'Roll', 'Nose', 'Snout', 'Puff', 'Hair', 'Ear')) or x in ('Red', 'Black', 'Brown', 'Material.001') for x in names])
    share = np.zeros((len(v), len(names)))
    for f in me.polygons:
        for k in f.vertices:
            share[k, f.material_index] += 1
    share /= np.maximum(share.sum(1, keepdims=True), 1)
    uv = np.array([x.uv for x in me.uv_layers.active.data]) * SIDE - 0.5
    P, N, G = np.zeros((SIDE, SIDE, 3)), np.zeros((SIDE, SIDE, 3)), np.zeros((SIDE, SIDE, len(names)))
    on = np.zeros((SIDE, SIDE), bool)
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
    filled = np.abs(P).sum(-1) > 0
    p, nn = P[filled], N[filled]
    nn /= np.maximum(np.linalg.norm(nn, axis=1, keepdims=True), 1e-9)
    stuff = {}
    for k, x in enumerate(names):
        key = x if x.startswith('Material') else x.split('.0')[0]
        stuff[key] = stuff.get(key, 0) + G[filled][:, k]
    col = np.clip(paint(name, p, nn, stuff, high / 10, high), 0, 1)
    out = np.zeros((SIDE, SIDE, 4))
    out[..., :3], out[..., 3] = col.mean(0), 1
    out[filled, :3] = col
    for _ in range(4):
        grow = ~filled
        s, k = np.zeros((SIDE, SIDE, 3)), np.zeros((SIDE, SIDE))
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
            r = np.roll(filled, (dy, dx), (0, 1))
            s += np.roll(out[..., :3], (dy, dx), (0, 1)) * r[..., None]
            k += r
        new = grow & (k > 0)
        out[new, :3] = s[new] / k[new][:, None]
        filled = filled | new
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
    me.materials.clear()
    me.materials.append(mat)
    me.polygons.foreach_set('material_index', np.zeros(len(me.polygons), int))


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
    for o in more:
        o.select_set(True)
    if more:
        bpy.ops.object.join()
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.mesh.normals_make_consistent(inside=False)
    bpy.ops.uv.smart_project(angle_limit=math.radians(70), island_margin=0.006)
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
