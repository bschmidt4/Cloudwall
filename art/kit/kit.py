"""
Models everything on the islands that has one size: doors, windows, wells, stalls, furniture, spires. The game puts them together with the
walls, floors and roofs that it works out by itself, whose size is never the same twice.

  blender --background --python art/kit/kit.py                                   models all of it anew: kit.blend and kit.glb
  blender --background art/kit/kit.blend --python art/kit/kit.py -- --keep       only exports what was changed by hand in kit.blend

After that, tools/bake-kit.sh brings kit.glb into the game.

One object is one model, and its name is that of a Kit in Kit.cs. Each material says what it is made of and which color it gets there, such
as "Planks.Wood": see Kit.cs as well. Vertex colors multiply that color. They hold what differs within a model, and how little light reaches
each corner, which is worked out here when exporting.

Below, everything is measured as in the game: X to the right, Y up, and the front looks toward +Z. Meters.
"""
import math, os, random, sys
import bpy, bmesh
from mathutils import Matrix, Vector, noise
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
TAU = math.tau
rnd = random.Random(7)


def out(v):
    """From the game's directions to Blender's."""
    return Vector((v[0], -v[2], v[1]))


class Model:
    """Collects simple shapes until they become one object."""

    def __init__(self, name, ground=True, dark=0.72, reach=0.7):
        self.name, self.ground, self.dark, self.reach = name, ground, dark, reach
        self.points, self.faces = [], []  # a face: corners, uvs, material, tint, smooth
        self.move = [Matrix()]

    # Where the following shapes go
    def at(self, x=0, y=0, z=0, yaw=0.0, pitch=0.0, roll=0.0, size=1.0):
        m = Matrix.Translation((x, y, z)) @ Matrix.Rotation(yaw, 4, 'Y') @ Matrix.Rotation(pitch, 4, 'X') @ Matrix.Rotation(roll, 4, 'Z') @ Matrix.Scale(size, 4)
        self.move.append(self.move[-1] @ m)
        return self

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.move.pop()

    def add(self, points, faces, mat, tint=1.0, smooth=True):
        """faces: (corners, uvs)"""
        tint = (tint,) * 3 if isinstance(tint, (int, float)) else tuple(tint)
        first, m = len(self.points), self.move[-1]
        self.points += [m @ Vector(p) for p in points]
        for corners, uvs in faces:
            self.faces.append(([first + c for c in corners], uvs, mat, tint, smooth))

    def box(self, x, y, z, w, h, d, mat, tint=1.0, bevel=0.02, taper=1.0, grain=None, bow=0.0):
        """A box with worn edges that stands at y. taper: how wide its top is. grain: along which axis the wood grows, the longest if not given."""
        bm = bmesh.new()
        bmesh.ops.create_cube(bm, size=1.0)
        for v in bm.verts:
            t = taper if v.co.y > 0 else 1.0
            v.co = Vector((v.co.x * w * t, (v.co.y + 0.5) * h, v.co.z * d * t))
        if bevel > 0:
            bmesh.ops.bevel(bm, geom=bm.edges[:], offset=min(bevel, w * 0.3, h * 0.3, d * 0.3), segments=1, affect='EDGES', profile=0.5)
        bm.normal_update()
        size = (w, h, d)
        g = grain if grain is not None else max(range(3), key=lambda i: size[i])
        off = (rnd.random() * 3, rnd.random() * 3)
        points, faces = [v.co + Vector((x, y, z)) for v in bm.verts], []
        for f in bm.faces:
            n = max(range(3), key=lambda i: abs(f.normal[i]))
            rest = [i for i in range(3) if i != n]
            v_axis = g if g in rest else (1 if 1 in rest else 2)
            u_axis = [i for i in rest if i != v_axis][0]
            faces.append(([v.index for v in f.verts], [(v.co[u_axis] + off[0], v.co[v_axis] + off[1]) for v in f.verts]))
        bm.free()
        self.add(points, faces, mat, tint)

    def lathe(self, profile, mat, sides=12, tint=1.0, x=0.0, y=0.0, z=0.0, smooth=True, flat=False, wave=None, squash=1.0, rough=0.0, lid=True):
        """Turns a line of (radius, height), from below to above, around Y. flat: the radius goes to the middle of its sides, not to its corners."""
        far = 1 / math.cos(math.pi / sides) if flat else 1.0
        widest = max(r for r, _ in profile)
        points, faces, rows, along = [], [], [], 0.0
        for i, (r, h) in enumerate(profile):
            if i:
                along += math.dist(profile[i - 1], profile[i])
            if r < 1e-4:
                rows.append(([len(points)], along))
                points.append((x, y + h, z))
                continue
            row = []
            for k in range(sides):
                a = (k - 0.5) * TAU / sides
                rr = r * far * (wave(a, h) if wave else 1.0)
                p = Vector((math.sin(a) * rr, h, math.cos(a) * rr * squash))
                if rough:
                    p += noise.noise_vector(p * 2.3 + Vector((widest * 7, 0, 3))) * rough
                row.append(len(points))
                points.append((x + p.x, y + p.y, z + p.z))
            rows.append((row, along))
        wide = widest * TAU / sides
        for (low, a), (high, b) in zip(rows, rows[1:]):
            for k in range(sides):
                n = (k + 1) % sides
                if len(low) == 1 and len(high) == 1:
                    continue
                if len(low) == 1:
                    faces.append(([low[0], high[n], high[k]], [((k + .5) * wide, a), ((k + 1) * wide, b), (k * wide, b)]))
                elif len(high) == 1:
                    faces.append(([low[k], low[n], high[0]], [(k * wide, a), ((k + 1) * wide, a), ((k + .5) * wide, b)]))
                else:
                    faces.append(([low[k], low[n], high[n], high[k]], [(k * wide, a), ((k + 1) * wide, a), ((k + 1) * wide, b), (k * wide, b)]))
        if lid and len(rows[-1][0]) > 1:
            faces.append((list(rows[-1][0]), [(points[c][0], points[c][2]) for c in rows[-1][0]]))
        self.add(points, faces, mat, tint, smooth)

    def tube(self, path, radius, mat, sides=6, tint=1.0, ends=True):
        """Something long and round along a line of points. radius: one, or one per point."""
        path = [Vector(p) for p in path]
        radii = radius if isinstance(radius, (list, tuple)) else [radius] * len(path)
        points, faces, along, before = [], [], 0.0, None
        for i, p in enumerate(path):
            way = (path[min(i + 1, len(path) - 1)] - path[max(i - 1, 0)]).normalized()
            if before is None:
                right = way.cross(Vector((0, 0, 1)) if abs(way.z) < 0.9 else Vector((1, 0, 0))).normalized()
            else:
                right = (before - way * before.dot(way)).normalized()
            before, up = right, way.cross(right)
            points += [p + (right * math.cos(k * TAU / sides) + up * math.sin(k * TAU / sides)) * radii[i] for k in range(sides)]
            if i:
                last, along = along, along + (p - path[i - 1]).length
                w = max(radii) * TAU / sides
                for k in range(sides):
                    n, a, b = (k + 1) % sides, (i - 1) * sides, i * sides
                    faces.append(([a + k, a + n, b + n, b + k], [(k * w, last), ((k + 1) * w, last), ((k + 1) * w, along), (k * w, along)]))
        if ends:
            r, top = max(radii), (len(path) - 1) * sides
            ring = [(math.cos(k * TAU / sides) * r, math.sin(k * TAU / sides) * r) for k in range(sides)]
            faces.append(([k for k in reversed(range(sides))], list(reversed(ring))))
            faces.append(([top + k for k in range(sides)], ring))
        self.add(points, faces, mat, tint)

    def cloth(self, place, across, down, mat, tint=1.0, size=(1, 1), thick=0.012):
        """Cloth seen from both sides. place(u, v) says where each point of it is, with u to the right and v downward, as seen from its front."""
        def grid(back):
            points = []
            for k in range(down + 1):
                for i in range(across + 1):
                    points.append(Vector(place(i / across, k / down)))
            faces = []
            for k in range(down):
                for i in range(across):
                    a, b = k * (across + 1) + i, (k + 1) * (across + 1) + i
                    c = [b, b + 1, a + 1, a]
                    uv = [(p % (across + 1) / across * size[0], -(p // (across + 1)) / down * size[1]) for p in c]
                    if back:
                        c, uv = c[::-1], uv[::-1]
                    faces.append((c, uv))
            if back:
                n = (points[1] - points[0]).cross(points[across + 1] - points[0]).normalized()
                points = [p + n * thick for p in points]
            self.add(points, faces, mat, tint)
        grid(False)
        grid(True)

    def ball(self, x, y, z, r, mat, tint=1.0, sides=7, rows=4, flat=1.0):
        self.lathe([(math.sin(math.pi * i / rows) * r, -math.cos(math.pi * i / rows) * r * flat) for i in range(rows + 1)], mat, sides, tint, x, y, z)

    def slab(self, outline, depth, mat, tint=1.0, z=0.0, smooth=False):
        """A flat shape with an outline in X and Y, counterclockwise as seen from the front, and as deep as it says."""
        n = len(outline)
        points = [(p[0], p[1], z + depth / 2) for p in outline] + [(p[0], p[1], z - depth / 2) for p in outline]
        faces = [(list(range(n)), [tuple(p) for p in outline]), ([n + i for i in reversed(range(n))], [tuple(outline[i]) for i in reversed(range(n))])]
        for i in range(n):
            k, w = (i + 1) % n, math.dist(outline[i], outline[(i + 1) % n])
            faces.append(([i, n + i, n + k, k], [(0, 0), (0, depth), (w, depth), (w, 0)]))
        self.add(points, faces, mat, tint, smooth)

    def build(self):
        mesh = bpy.data.meshes.new(self.name)
        mesh.from_pydata([out(p) for p in self.points], [], [f[0] for f in self.faces])
        names = list(dict.fromkeys(f[2] for f in self.faces))
        for n in names:
            mesh.materials.append(bpy.data.materials.get(n) or paint(n))
        uv, color = mesh.uv_layers.new(name="UVMap"), mesh.color_attributes.new(name="Tint", type='FLOAT_COLOR', domain='CORNER')
        for poly, (corners, uvs, mat, tint, smooth) in zip(mesh.polygons, self.faces):
            assert len(poly.loop_indices) == len(uvs), self.name
            poly.material_index, poly.use_smooth = names.index(mat), smooth
            for loop, at in zip(poly.loop_indices, uvs):
                uv.data[loop].uv = at
                color.data[loop].color = (*tint, 1)
        mesh.set_sharp_from_angle(angle=math.radians(52))
        thing = bpy.data.objects.new(self.name, mesh)
        thing["ground"], thing["dark"], thing["reach"] = self.ground, self.dark, self.reach
        bpy.context.scene.collection.objects.link(thing)
        # Flat sides stay flat, and only the worn edges between them are round.
        soft = thing.modifiers.new("Edges", 'WEIGHTED_NORMAL')
        soft.keep_sharp = True
        return thing


# What the materials look like in Blender only. The game has its own pictures.
LOOKS = {"Planks": (.45, .28, .15), "Timber": (.3, .19, .11), "Stone": (.55, .55, .55), "Carved": (.65, .63, .6), "Plaster": (.85, .82, .75), "Iron": (.2, .21, .24), "Canvas": (.9, .88, .82),
         "Straw": (.85, .65, .25), "Glow": (1, .6, .2), "Glass": (.5, .75, 1), "Water": (.2, .5, .8), "Tiles": (.7, .32, .2), "Soil": (.35, .22, .13), "Hedge": (.2, .5, .15), "Gem": (.7, .5, 1)}


def paint(name):
    mat = bpy.data.materials.new(name)
    stuff, color = name.split('.')
    look = {"Accent": (.75, .1, .12), "Roof": (.25, .35, .65), "Wall": (.8, .76, .68)}.get(color) or LOOKS[stuff]
    mat.diffuse_color = (*look, 1)
    shader = next(n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    shader.inputs['Base Color'].default_value = (*look, 1)
    shader.inputs['Roughness'].default_value = 1
    return mat


# --- What there is ------------------------------------------------------------------------------

RED, ORANGE, YELLOW, GREEN, BLUE, VIOLET, BREAD = (.95, .12, .1), (1, .45, .06), (1, .8, .12), (.3, .75, .15), (.12, .4, .95), (.6, .2, .85), (.85, .5, .2)
GOLD = (1, .66, .07)
MODELS = []


def model(**how):
    def wrap(f):
        MODELS.append((f, how))
        return f
    return wrap


def lantern(m, x, y, z, size=1.0):
    """Hangs from y."""
    with m.at(x, y, z, size=size):
        m.lathe([(.02, 0), (.05, -.02), (.17, -.13), (.17, -.16), (.0, -.16)][::-1], "Iron.White", 6, lid=False)
        m.lathe([(.07, -.44), (.11, -.42), (.13, -.18), (.0, -.16)], "Glow.White", 6, lid=False)
        m.lathe([(0, -.5), (.13, -.47), (.13, -.43), (0, -.43)], "Iron.White", 6, lid=False)
        for k in range(6):
            a = k * TAU / 6 + TAU / 12
            m.tube([(math.sin(a) * .12, -.45, math.cos(a) * .12), (math.sin(a) * .145, -.15, math.cos(a) * .145)], .012, "Iron.White", 3, ends=False)


def jar(m, x, y, z, r, h, tint, sides=8):
    m.lathe([(r * .6, 0), (r, h * .35), (r * .95, h * .6), (r * .5, h * .82), (r * .65, h), (r * .45, h), (r * .4, h * .85), (0, h * .85)], "Plaster.White", sides, tint, x, y, z)


def flame(m, x, y, z, size):
    m.lathe([(0, 0), (.09 * size, .06 * size), (.07 * size, .16 * size), (0, .34 * size)], "Glow.White", 5, 1.0, x, y, z)


@model()
def Barrel(m):
    m.lathe([(.25, 0), (.3, .2), (.32, .425), (.3, .65), (.255, .85), (.225, .85), (.225, .8), (0, .8)], "Planks.Wood", 12)
    for y, r in ((.1, .284), (.27, .318), (.55, .322), (.72, .296)):
        m.lathe([(r - .02, y - .03), (r + .008, y - .028), (r + .008, y + .028), (r - .02, y + .03)], "Iron.White", 12, lid=False)


@model()
def Crate(m):
    m.box(0, .03, 0, .62, .64, .62, "Planks.Dark", bevel=0)
    for sx in (-1, 1):
        for sz in (-1, 1):
            m.box(sx * .305, 0, sz * .305, .09, .7, .09, "Planks.Wood", bevel=.014)
    for y in (.02, .6):
        for s in (-1, 1):
            m.box(0, y, s * .315, .53, .08, .05, "Planks.Wood", bevel=0)
            m.box(s * .315, y, 0, .05, .08, .53, "Planks.Wood", bevel=0)
    for s in (-1, 1):
        with m.at(0, .35, s * .312, roll=.76):
            m.box(0, -.035, 0, .7, .07, .035, "Planks.Wood", bevel=0)
    for i in range(4):
        m.box((i - 1.5) * .135, .67, 0, .125, .025, .52, "Planks.Wood", .92 + .08 * (i % 2), bevel=0)


@model()
def Well(m):
    m.lathe([(1.12, -.35), (1.08, .72), (.84, .72), (.84, .2)], "Stone.Rock", 12, lid=False)
    for k in range(12):
        a = (k + rnd.uniform(-.06, .06)) * TAU / 12
        with m.at(yaw=a):
            m.box(0, .7, .97, .5, .15 + rnd.uniform(-.015, .02), .36, "Carved.Rock", rnd.uniform(.86, 1), bevel=.035)
    m.lathe([(.85, .5), (0, .5)], "Water.White", 12, lid=False)
    for s in (-1, 1):
        m.box(s * 1.05, -.1, 0, .17, 2.7, .17, "Timber.Wood", bevel=.03)
        with m.at(s * 1.05, 2.15, 0):
            for q in (-1, 1):
                m.tube([(0, 0, q * .05), (0, .28, q * .42)], .045, "Timber.Wood", 4)
        with m.at(0, 2.62, s * .52, pitch=s * .6):
            m.box(0, -.05, 0, 2.75, .1, 1.3, "Tiles.Roof", bevel=.025, grain=2)
    m.tube([(-1.42, 2.98, 0), (1.42, 2.98, 0)], .075, "Timber.Wood", 6)
    m.tube([(-1.2, 1.95, 0), (1.3, 1.95, 0)], .085, "Timber.Wood", 8)
    m.tube([(1.25, 1.95, 0), (1.36, 1.95, 0), (1.36, 1.68, .12), (1.52, 1.68, .12)], .025, "Iron.White", 4)
    with m.at(0, 1.95, 0, roll=TAU / 4):
        m.lathe([(.085, -.2), (.118, -.17), (.118, .17), (.085, .2)], "Canvas.White", 8, (.78, .62, .4), lid=False)
    m.tube([(0, 1.88, .1), (0, 1.32, .1)], .018, "Canvas.White", 4, (.78, .62, .4))
    with m.at(0, .92, .1):
        m.lathe([(.12, 0), (.17, .3), (.145, .3), (.12, .06), (0, .06)], "Planks.Wood", 9)
        for y, r in ((.06, .137), (.23, .164)):
            m.lathe([(r - .01, y - .02), (r + .008, y - .02), (r + .008, y + .02), (r - .01, y + .02)], "Iron.White", 9, lid=False)
        m.tube([(-.16, .28, 0), (-.1, .4, 0), (.1, .4, 0), (.16, .28, 0)], .012, "Iron.White", 4)


@model(reach=1.2)
def Fountain(m):
    m.lathe([(2.55, -.35), (2.55, .08), (2.42, .14), (2.4, .5), (2.05, .5), (2.0, -.05), (0, -.05)], "Plaster.Rock", 8, flat=True, smooth=False)
    for k in range(8):
        with m.at(yaw=k * TAU / 8):
            m.box(0, .5, 2.24, 1.92, .16, .5, "Plaster.Rock", .95, bevel=.05)
        with m.at(yaw=(k + .5) * TAU / 8):
            m.box(0, -.2, 2.44, .42, .95, .42, "Plaster.Rock", 1, bevel=.05)
            m.ball(0, .9, 2.44, .19, "Plaster.Rock", sides=8, rows=5)
    m.lathe([(2.03, .42), (0, .42)], "Water.White", 8, flat=True, lid=False)
    m.lathe([(.62, -.05), (.62, .45), (.5, .55), (.26, .75), (.22, 1.1), (.32, 1.35), (.3, 1.5), (.55, 1.62), (1.02, 1.85), (1.08, 1.98), (.98, 2.0), (.9, 1.88), (0, 1.8)], "Plaster.Rock", 16)
    m.lathe([(.95, 1.93), (0, 1.93)], "Water.White", 16, lid=False)
    m.lathe([(.2, 1.8), (.13, 2.15), (.17, 2.3), (.34, 2.4), (.4, 2.52), (.33, 2.54), (.1, 2.46), (.08, 2.7), (.15, 2.82), (.1, 2.95), (0, 3.05)], "Plaster.Rock", 12)
    for k in range(8):
        a = (k + .5) * TAU / 8
        with m.at(yaw=a):
            def fall(u, v):
                return ((u - .5) * (.16 + .1 * v), 1.97 - 1.56 * v * v, 1.04 + .42 * v)
            m.cloth(fall, 1, 5, "Water.White", size=(.3, 1.6))


@model(reach=.9)
def Statue(m):
    m.box(0, -.4, 0, 2.4, .62, 2.4, "Carved.Rock", .92, bevel=.06)
    m.box(0, .22, 0, 1.95, .16, 1.95, "Carved.Rock", 1, bevel=.05)
    m.box(0, .38, 0, 1.5, .98, 1.5, "Carved.Rock", .95, bevel=.04)
    m.box(0, 1.36, 0, 1.68, .1, 1.68, "Carved.Rock", 1, bevel=.03)
    m.box(0, 1.46, 0, 1.85, .17, 1.85, "Carved.Rock", 1, bevel=.05)
    for k in range(4):
        with m.at(yaw=k * TAU / 4):
            m.box(0, .58, .75, .95, .58, .06, "Carved.Rock", .85, bevel=.025)
    skin = "Plaster.Pale"
    folds = lambda a, h: 1 + .09 * math.cos(a * 9 + 1.5 * math.sin(h * 2)) * max(0, 1 - h / 1.7)
    # The robe, wider at its hem, and the cloak behind it
    m.lathe([(.66, 0), (.6, .12), (.47, .7), (.37, 1.2), (.33, 1.42), (.38, 1.7), (.43, 1.95), (.38, 2.1), (.17, 2.2), (.13, 2.32)], skin, 20, y=1.63, wave=folds, squash=.8)
    m.lathe([(.36, 1.36), (.385, 1.4), (.375, 1.47), (.35, 1.5)], "Plaster.Accent", 20, y=1.63, squash=.82, lid=False)
    def cloak(u, v):
        a = math.pi + (u - .5) * -(2.4 + .5 * v)
        r = .46 + .36 * v + .04 * math.cos(u * 22) * v
        return (math.sin(a) * r, 1.63 + 2.12 - 2.05 * v, math.cos(a) * r * .85)
    m.cloth(cloak, 12, 5, skin, .95, thick=.04)
    # The head, in a hood
    m.ball(0, 1.63 + 2.5, .03, .2, skin, sides=12, rows=7, flat=1.2)
    m.box(0, 1.63 + 2.44, .22, .05, .1, .06, skin, bevel=.015)
    def hood(u, v):
        a = math.pi + (u - .5) * -4.5
        r = .27 + .05 * v
        h = 2.84 - .72 * v
        k = math.sin(min(1, v * 1.8 + .12) * math.pi / 2)
        return (math.sin(a) * r * k, 1.63 + h, math.cos(a) * r * k - .03)
    m.cloth(hood, 14, 5, skin, .97, thick=.03)
    # One arm holds a light up high, the other a book
    m.tube([(.36, 3.55, 0), (.62, 3.5, .1), (.74, 3.95, .16), (.78, 4.2, .18)], [.17, .15, .11, .07], skin, 8)
    m.ball(.79, 4.27, .19, .085, skin, sides=7)
    lantern(m, .8, 4.83, .2, 1.05)
    m.tube([(.8, 4.26, .2), (.8, 4.86, .2)], .02, "Iron.White", 4)
    m.tube([(-.36, 3.55, 0), (-.56, 3.2, .06), (-.42, 3.02, .34), (-.2, 3.05, .42)], [.17, .15, .12, .08], skin, 8)
    with m.at(-.2, 2.98, .46, pitch=-.5):
        m.box(0, 0, 0, .34, .42, .1, "Plaster.Accent", bevel=.02)
        m.box(.01, .02, 0, .34, .38, .07, "Plaster.White", bevel=0)


@model(reach=.9)
def Stall(m):
    w = 3.0
    for x, z, tall in ((-1, -1, 2.78), (1, -1, 2.78), (-1, 1, 2.18), (1, 1, 2.18)):
        m.box(x * 1.4, -.2, z * .9, .12, tall + .2, .12, "Timber.Wood", bevel=.022)
        m.box(x * 1.4, -.1, z * .9, .2, .22, .2, "Stone.Rock", bevel=.03)
    for s in (-1, 1):
        m.tube([(s * 1.4, 2.1, -.9), (s * 1.4, 2.1, .9)], .04, "Timber.Wood", 5)
        m.tube([(s * 1.4, 1.65, .9), (s * 1.02, 2.12, .9)], .035, "Timber.Wood", 5)
    m.tube([(-1.5, 2.2, .9), (1.5, 2.2, .9)], .045, "Timber.Wood", 6)
    m.tube([(-1.5, 2.72, -.9), (1.5, 2.72, -.9)], .045, "Timber.Wood", 6)
    # The counter
    for i in range(3):
        m.box(0, .88, .32 + i * .235, 2.86, .07, .225, "Planks.Wood", .93 + .07 * (i % 2), bevel=.014)
    for i in range(9):
        m.box((i - 4) * .305, .06, .86, .29, .82, .035, "Planks.Wood", .82 + .18 * rnd.random(), bevel=0)
    for s in (-1, 1):
        m.box(s * 1.33, 0, .55, .1, .88, .6, "Planks.Wood", bevel=.015)
    m.box(0, .38, .55, 2.6, .05, .55, "Planks.Dark", bevel=0)
    # Cloth in stripes that hangs through a little between its poles, with a scalloped edge
    stripes, wide = 8, w + .4
    for i in range(stripes):
        mat = "Canvas.Accent" if i % 2 == 0 else "Canvas.White"
        def sheet(u, v, i=i):
            x = (i + u) / stripes - .5
            z = -1.15 + 2.5 * v
            return (x * wide, 2.87 - .27 * (z + 1.15) - .1 * math.sin(v * math.pi) * (1 - .5 * abs(x * 2)), z)
        m.cloth(sheet, 1, 5, mat, size=(.42, 2.6), thick=-.02)
        x0, x1 = (i / stripes - .5) * wide, ((i + 1) / stripes - .5) * wide
        for z, top in ((1.35, 2.2), (-1.15, 2.88)):
            line = [(x0, top)] + [(x0 + (x1 - x0) * k / 4, top - .15 - .1 * math.sin(k / 4 * math.pi)) for k in range(5)] + [(x1, top)]
            m.slab(line, .02, mat, z=z)


def tray(m):
    m.box(0, 0, 0, .55, .03, .5, "Planks.Dark", bevel=0)
    for s in (-1, 1):
        m.box(0, 0, s * .245, .57, .13, .025, "Planks.Wood", bevel=0)
        m.box(s * .272, 0, 0, .025, .13, .47, "Planks.Wood", bevel=0)


def heap(m, mat, r, colors, flat=1.0):
    for i in range(9):
        m.ball((i % 3 - 1) * .165 + rnd.uniform(-.015, .015), .03 + r * flat, (i // 3 - 1) * .15, r, mat, colors[i % len(colors)], 6, 4, flat)
    for i in range(4):
        m.ball((i % 2 - .5) * .17, .03 + r * 2.5 * flat, (i // 2 - .5) * .15, r, mat, colors[(i + 1) % len(colors)], 6, 4, flat)


@model(ground=False)
def Fruit(m):
    tray(m)
    heap(m, "Plaster.White", .082, [RED, (1, .3, .08), (.85, .1, .12), ORANGE])


@model(ground=False)
def Greens(m):
    tray(m)
    heap(m, "Plaster.White", .088, [GREEN, (.45, .82, .2), (.22, .62, .2), (.9, .85, .25)], .85)


@model(ground=False)
def Jars(m):
    tray(m)
    for i, tint in enumerate((BLUE, (.9, .42, .2), (.15, .7, .65), YELLOW)):
        jar(m, (i % 2 - .5) * .26, .03, (i // 2 - .5) * .23, .11, .26 + .05 * (i % 3), tint)


@model(ground=False)
def Bolts(m):
    tray(m)
    for i, tint in enumerate((VIOLET, YELLOW, BLUE, RED, (.15, .75, .5))):
        x, y = ((i - 1) * .17, .11) if i < 3 else ((i - 3.5) * .17, .25)
        m.tube([(x, y, -.25), (x, y, .25)], .08, "Canvas.White", 8, tint)
        m.tube([(x, y, -.27), (x, y, .27)], .03, "Planks.Wood", 5)


@model(reach=1.0)
def Haystack(m):
    m.lathe([(1.12, 0), (1.27, .4), (1.25, .95), (1.02, 1.45), (.6, 1.95), (.2, 2.32), (0, 2.42)], "Straw.White", 14, rough=.1)
    m.tube([(0, 2.2, 0), (.03, 2.75, 0)], .04, "Timber.White", 5)
    for k in range(9):
        a = k * 2.4
        with m.at(math.sin(a) * 1.28, 0, math.cos(a) * 1.28, yaw=a):
            m.lathe([(.2, 0), (.14, .09), (0, .14)], "Straw.White", 6, .9, rough=.05)


@model()
def Lamp(m):
    m.box(0, -.3, 0, .34, .5, .34, "Stone.Rock", bevel=.04)
    m.box(0, .2, 0, .15, 2.72, .15, "Timber.Wood", bevel=.028)
    m.lathe([(.12, 0), (.13, .05), (0, .16)], "Iron.White", 6, y=2.9)
    m.tube([(0, 2.72, .05), (0, 2.8, .3), (0, 2.76, .5)], .026, "Iron.White", 5)
    m.tube([(0, 2.35, .07), (0, 2.5, .24), (0, 2.76, .36)], .02, "Iron.White", 4)
    m.tube([(0, 2.77, .5), (0, 2.66, .5)], .012, "Iron.White", 4)
    lantern(m, 0, 2.68, .5)


@model(ground=False)
def Tulip(m):
    """One meter tall, and made smaller in the game."""
    for k in range(3):
        a, f = k * 2.2 + .4, .2 + .06 * k
        tall = .8 + .1 * (k % 2)
        x, z = math.sin(a) * f, math.cos(a) * f
        m.tube([(x * .3, 0, z * .3), (x, tall, z)], .025, "Canvas.White", 3, (.25, .62, .15), ends=False)
        m.lathe([(.05, 0), (.17, .1), (.17, .2), (.11, .32), (0, .16)], "Canvas.Accent", 6, 1 - .12 * k, x, tall - .06, z)
        def leaf(u, v, a=a + 1):
            w = math.sin(min(1, v + .12) * math.pi) * .13
            r = .05 + .36 * v
            return (math.sin(a) * r + math.cos(a) * (u - .5) * w * 2, .75 * math.sin(v * 2.1), math.cos(a) * r - math.sin(a) * (u - .5) * w * 2)
        m.cloth(leaf, 1, 3, "Canvas.White", (.28, .7, .2))


@model(ground=False)
def Daisy(m):
    for k in range(3):
        a = k * 2.1
        x, z, tall = math.sin(a) * .22, math.cos(a) * .22, .85 - .14 * k
        m.tube([(x * .3, 0, z * .3), (x, tall, z)], .025, "Canvas.White", 3, (.25, .62, .15), ends=False)
        with m.at(x, tall, z, yaw=a, pitch=.45):
            for i in range(6):
                b = i * TAU / 6
                c, s = math.cos, math.sin
                petal = [(s(b) * .05, 0, c(b) * .05), (s(b + .45) * .19, .045, c(b + .45) * .19), (s(b) * .27, .02, c(b) * .27), (s(b - .45) * .19, .045, c(b - .45) * .19)]
                for way in ([0, 1, 2, 3], [3, 2, 1, 0]):
                    m.add(petal, [(way, [((q % 2) * .1, q * .07) for q in way])], "Canvas.Accent", 1 - .1 * (i % 2))
            m.lathe([(.09, 0), (.07, .05), (0, .075)], "Canvas.White", 6, YELLOW)
    for k in range(4):
        a = k * TAU / 4 + .5
        def leaf(u, v, a=a):
            w = math.sin(min(1, v + .12) * math.pi) * .11
            r = .04 + .34 * v
            return (math.sin(a) * r + math.cos(a) * (u - .5) * w * 2, .4 * math.sin(v * 2.3), math.cos(a) * r - math.sin(a) * (u - .5) * w * 2)
        m.cloth(leaf, 1, 2, "Canvas.White", (.3, .72, .2))


@model()
def Pole(m):
    m.box(0, -.4, 0, .56, .5, .56, "Plaster.Rock", bevel=.05)
    m.box(0, .1, 0, .4, .25, .4, "Plaster.Rock", bevel=.05)
    m.lathe([(.075, .3), (.055, 4.95)], "Timber.Wood", 8)
    m.lathe([(.05, 4.9), (.1, 4.96), (.1, 5.05), (.03, 5.12), (.07, 5.2), (0, 5.42)], "Canvas.White", 8, GOLD)


@model(ground=False, dark=.4)
def Banner(m):
    """2.6 meters long, hanging from its origin."""
    m.tube([(-.56, .03, 0), (.56, .03, 0)], .035, "Timber.Wood", 6)
    for s in (-1, 1):
        m.ball(s * .59, .03, 0, .06, "Canvas.White", GOLD, 6, 4)
    def place(u, v, off=0.0, x0=-.45, x1=.45, top=0.0, long=2.6):
        x, y = x0 + (x1 - x0) * u, top - long * v
        cut = .34 * (1 - abs(x) / .45) if v == 1 and long == 2.6 else 0
        d = -y / 2.6
        return (x, y + cut, off + .05 * math.sin(d * 7 + x * 2.5) * d + .025 * math.sin(x * 9 + d * 3) * d)
    m.cloth(place, 6, 9, "Canvas.Accent", size=(.9, 2.6))
    for x in (-.405, .365):
        m.cloth(lambda u, v, x=x: place(u, v, .012, x, x + .04, -.04, 2.2), 1, 9, "Canvas.White", GOLD, size=(.05, 2.2))
    def sun(u, v):
        return place(u, v, .014, -.24, .24, -.75, .48)
    # A sign in its middle: a square on its corner
    points = [(0, -.72), (.26, -1.0), (0, -1.28), (-.26, -1.0)]
    def on(x, y):
        p = place((x + .45) / .9, -y / 2.6)
        return (p[0], p[1], p[2] + .02)
    m.add([on(*p) for p in points] + [on(0, -1.0)], [([4, k, (k + 3) % 4], [(0, 0), (.2, 0), (0, .2)]) for k in range(4)], "Canvas.White")


@model(ground=False, dark=.4)
def Flag(m):
    m.lathe([(.045, -.3), (.03, 1.8)], "Timber.Wood", 6)
    m.ball(0, 1.86, 0, .07, "Canvas.White", GOLD, 6, 4)
    def place(u, v):
        half = .36 * (1 - .86 * u)
        return (.04 + 1.35 * u, 1.35 - .12 * u + half - 2 * half * v, .1 * math.sin(u * 6.5) * (.3 + .7 * u))
    m.cloth(place, 8, 2, "Canvas.Accent", size=(1.3, .7))


@model()
def Lampost(m):
    """One end of a garland."""
    m.box(0, -.4, 0, .15, 4.1, .15, "Timber.Wood", bevel=.028)
    for i in range(7):
        m.box(0, .3 + i * .5, 0, .16, .16, .16, "Canvas.Accent", bevel=.02)
    m.box(0, 3.66, 0, .3, .06, .3, "Timber.Wood", bevel=.015)
    lantern(m, 0, 4.24, 0, 1.1)


@model(ground=False, dark=.4)
def Pennant(m):
    """0.7 meters along its rope."""
    m.tube([(-.35, 0, 0), (.35, 0, 0)], .016, "Canvas.White", 4, (.8, .66, .45), ends=False)
    def place(u, v):
        half = .17 * (1 - .93 * v)
        return ((u - .5) * 2 * half, -.01 - .44 * v, .03 * math.sin(v * 4) * v)
    m.cloth(place, 2, 3, "Canvas.Accent", size=(.34, .4))


def coin(m, x, y, z, r=.085, tint=1.0):
    with m.at(x, y, z, yaw=rnd.random() * 6, pitch=rnd.uniform(-.5, .5), roll=rnd.uniform(-.5, .5)):
        m.lathe([(r, 0), (r, .022), (0, .022)], "Canvas.White", 7, [c * tint for c in GOLD])


@model(dark=.6, reach=.4)
def Gold(m):
    """One meter wide."""
    m.lathe([(.5, 0), (.42, .08), (.29, .22), (.15, .34), (0, .4)], "Canvas.White", 14, [c * .9 for c in GOLD], rough=.05)
    for i in range(46):
        a, f = rnd.random() * 6.3, rnd.uniform(.04, .56) if i < 34 else rnd.uniform(.5, .68)
        coin(m, math.sin(a) * f, max(0, .41 * (1 - f / .5) ** .9 if f < .5 else 0) + .008, math.cos(a) * f, .052, rnd.uniform(.85, 1))
    with m.at(.17, .24, .1, roll=-.5, pitch=.3):
        m.lathe([(.06, 0), (.055, .015), (.015, .03), (.015, .09), (.05, .12), (.065, .2), (.055, .2), (0, .13)], "Canvas.White", 9, (1, .75, .2))
        for k in range(4):
            m.ball(math.sin(k * TAU / 4) * .062, .16, math.cos(k * TAU / 4) * .062, .014, "Plaster.White", RED, 5, 3)
    for i, tint in enumerate((RED, BLUE, (.1, .8, .4), VIOLET)):
        a = i * 1.7 + .5
        with m.at(math.sin(a) * .25, .24, math.cos(a) * .25, roll=.4):
            m.lathe([(0, -.03), (.04, .012), (.025, .03), (0, .03)], "Plaster.White", 6, tint, smooth=False)


@model(dark=.6, reach=.3)
def Coins(m):
    for x, z, n in ((0, 0, 6), (.15, .06, 3), (-.06, .16, 4)):
        for i in range(n):
            m.lathe([(.075, 0), (.075, .021), (0, .021)], "Canvas.White", 8, [c * (1 - .1 * (i % 2)) for c in GOLD], x + rnd.uniform(-.008, .008), i * .023, z + rnd.uniform(-.008, .008))


@model()
def Barricade(m):
    m.tube([(-1.55, .62, 0), (1.55, .66, 0)], .1, "Timber.Wood", 8)
    for i in range(6):
        for s in (-1, 1):
            x = (i - 2.5) * .5 + s * .07
            tilt = rnd.uniform(-.06, .06)
            low, high = Vector((x, -.08, -s * .62)), Vector((x + tilt, 1.28 + rnd.uniform(-.1, .1), s * .62))
            m.tube([low, high, high + (high - low) * .16], [.062, .058, .004], "Timber.Wood", 6, ends=False)
        with m.at((i - 2.5) * .5, .635, 0, roll=TAU / 4):
            m.lathe([(.1, -.1), (.13, -.07), (.13, .07), (.1, .1)], "Canvas.White", 7, (.72, .58, .38), lid=False)


@model()
def Woodpile(m):
    for row in range(4):
        for i in range(5 - row):
            z, y, r = (i - (4 - row) / 2) * .19, .1 + row * .172, .096
            a, b = -1 + rnd.uniform(-.06, .06), 1 + rnd.uniform(-.06, .06)
            m.tube([(a, y, z), (b, y, z)], r, "Timber.Wood", 7, rnd.uniform(.75, 1), ends=False)
            for x, s in ((a, -1), (b, 1)):
                with m.at(x, y, z, roll=-s * TAU / 4):
                    m.lathe([(r, 0), (0, .002)], "Planks.White", 7, (1, .85, .6), lid=False)
    for s in (-1, 1):
        for q in (-1, 1):
            m.box(s * .75, -.1, q * .5, .07, .85, .07, "Timber.Wood", bevel=.012)


def wheel(m, r):
    """Around X."""
    with m.at(roll=TAU / 4):
        m.lathe([(r - .09, -.05), (r - .015, -.05), (r - .015, .05), (r - .09, .05), (r - .09, -.05)], "Timber.Dark", 14, lid=False)
        m.lathe([(r - .015, -.055), (r + .012, -.055), (r + .012, .055), (r - .015, .055)], "Iron.White", 14, lid=False)
        m.lathe([(0, -.11), (.07, -.1), (.1, 0), (.07, .1), (0, .11)], "Timber.Dark", 8)
    for k in range(8):
        a = k * TAU / 8
        m.tube([(0, math.cos(a) * .07, math.sin(a) * .07), (0, math.cos(a) * (r - .06), math.sin(a) * (r - .06))], .028, "Timber.Dark", 4, ends=False)


@model()
def Cart(m):
    for i in range(6):
        m.box((i - 2.5) * .228, .66, 0, .22, .07, 2.3, "Planks.Wood", .85 + .15 * rnd.random(), bevel=0)
    for z in (-.8, .8):
        m.box(0, .57, z, 1.3, .09, .12, "Timber.Wood", bevel=.015)
    m.tube([(-.95, .56, -.2), (.95, .56, -.2)], .05, "Timber.Dark", 6)
    for s in (-1, 1):
        for y in (.8, .97, 1.14):
            m.box(s * .7, y, 0, .04, .12, 2.34, "Planks.Wood", .9 + .1 * rnd.random(), bevel=0)
        for z in (-1.1, 0, 1.1):
            m.box(s * .7, .68, z, .08, .64, .08, "Timber.Wood", bevel=.015)
        with m.at(s * .86, .57, -.2):
            wheel(m, .57)
        m.tube([(s * .5, .62, .9), (s * .46, .6, 1.8), (s * .4, .68, 2.7)], [.05, .045, .035], "Timber.Wood", 6)
    m.tube([(-.4, .67, 2.6), (.4, .67, 2.6)], .035, "Timber.Wood", 5)
    m.box(0, .72, -1.13, 1.36, .5, .04, "Planks.Wood", bevel=0)
    m.lathe([(.62, .72), (.66, .95), (.55, 1.25), (.3, 1.5), (0, 1.58)], "Straw.White", 10, squash=1.45, rough=.09, z=-.2)


@model()
def Post(m):
    m.box(0, -.3, 0, .13, 1.32, .13, "Timber.Wood", bevel=.025)
    m.box(0, 1.02, 0, .125, .09, .125, "Timber.Wood", bevel=0, taper=.15)


@model(dark=.5)
def Rail(m):
    """2.2 meters long."""
    for y, a, b in ((.42, .015, -.02), (.82, -.02, .02)):
        m.tube([(-1.12, y + a, .02), (-.3, y + .01, -.012), (.4, y - .015, .01), (1.12, y + b, -.01)], [.05, .058, .052, .056], "Timber.Wood", 6)


@model()
def Scarecrow(m):
    m.tube([(0, -.1, 0), (0, 1.75, 0)], .045, "Timber.Wood", 6)
    m.tube([(-.78, 1.42, 0), (.78, 1.38, 0)], .038, "Timber.Wood", 6)
    m.lathe([(.36, 0), (.27, .35), (.24, .62), (.12, .72)], "Canvas.Accent", 10, y=.78, squash=.65, wave=lambda a, h: 1 + .12 * math.sin(a * 5) * (1 - h))
    m.tube([(-.72, 1.38, 0), (0, 1.41, 0), (.72, 1.36, 0)], [.13, .1, .13], "Canvas.Accent", 7)
    for s in (-1, 1):
        for k in range(5):
            m.tube([(s * .7, 1.38, 0), (s * .92, 1.38 + (k - 2) * .05, (k % 3 - 1) * .06)], [.03, .004], "Straw.White", 3, ends=False)
    m.ball(0, 1.72, 0, .18, "Canvas.White", (.95, .8, .55), 9, 6, 1.1)
    for s in (-1, 1):
        m.box(s * .065, 1.73, .165, .035, .035, .02, "Iron.White", bevel=0)
    m.box(0, 1.65, .165, .12, .02, .02, "Iron.White", bevel=0)
    m.lathe([(.16, .02), (.36, -.03), (.35, 0), (.18, .06), (.13, .22), (.03, .33), (0, .33)], "Straw.White", 10, y=1.84, rough=.03)


# --- Walls and what is in them ---

@model(ground=False, dark=.5)
def Leaf(m):
    """A door that stands open: its plane is that of Y and Z, and its middle at its origin."""
    for i in range(5):
        m.box(0, 0, (i - 2) * .247, .05, 2.13, .24, "Planks.Accent", .88 + .12 * (i % 2), bevel=.01)
    for s in (-1, 1):
        for y in (.3, 1.65):
            m.box(s * .035, y, 0, .025, .16, 1.16, "Planks.Accent", .78, bevel=0)
        for y in (.36, 1.71):
            m.box(s * .052, y, .22, .014, .05, .76, "Iron.White", bevel=0)
        m.lathe([(.05, 0), (.06, .01), (.05, .02)], "Iron.White", 8, x=s * .06, y=1.0, z=-.47)
        m.tube([(s * .06, 1.06, -.47), (s * .09, 1.0, -.53), (s * .09, .92, -.47), (s * .09, 1.0, -.41), (s * .06, 1.06, -.47)], .012, "Iron.White", 4)


@model(dark=.5)
def DoorWood(m):
    """Around an opening of 1.3 by 2.25 meters in a wall of 0.3."""
    for s in (-1, 1):
        m.box(s * .71, -.05, 0, .15, 2.36, .42, "Timber.Wood", bevel=.025)
        m.box(s * .71, -.05, 0, .21, .2, .46, "Stone.Rock", bevel=.03)
        with m.at(s * .58, 2.12, .13, roll=s * .78):
            m.box(0, -.04, 0, .3, .08, .1, "Timber.Wood", bevel=.012)
    m.box(0, 2.25, 0, 1.72, .19, .46, "Timber.Wood", bevel=.03)
    m.box(0, 2.44, .06, 1.86, .06, .5, "Timber.Wood", .9, bevel=.015)
    m.box(0, -.02, .16, 1.36, .1, .4, "Stone.Rock", bevel=.03)


@model(dark=.5)
def DoorStone(m):
    for s in (-1, 1):
        for i in range(5):
            wide = .3 if i % 2 == 0 else .2
            m.box(s * (.65 + wide / 2), i * .45, 0, wide, .44, .42, "Plaster.Rock", .88 + .12 * rnd.random(), bevel=.028)
    for i in range(5):
        a = (i - 2) * .3
        key = i == 2
        low, high = 2.25, 2.7 if key else 2.6
        x0, x1 = (i - 2.5) * .3, (i - 1.5) * .3
        t = 1.22
        m.slab([(x0, low), (x1, low), (x1 * t, high), (x0 * t, high)], .48 if key else .42, "Plaster.Rock", 1 if key else .86 + .1 * (i % 2))
    m.box(0, -.02, .16, 1.36, .1, .4, "Plaster.Rock", bevel=.03)


def glass(m):
    m.box(0, 0, -.01, .95, 1.05, .014, "Glass.White", (.55, .8, 1), bevel=0)
    m.box(0, 0, -.01, .05, 1.05, .05, "Timber.Wood", bevel=0)
    for y in (.33, .69):
        m.box(0, y, -.01, .95, .035, .04, "Timber.Wood", bevel=0)


@model(ground=False, dark=.6)
def WindowWood(m):
    """Around an opening of 0.95 by 1.05 meters in a wall of 0.3."""
    glass(m)
    for s in (-1, 1):
        m.box(s * .52, -.02, 0, .12, 1.09, .4, "Timber.Wood", bevel=.018)
    m.box(0, 1.05, 0, 1.28, .14, .44, "Timber.Wood", bevel=.022)
    m.box(0, -.1, .06, 1.34, .1, .52, "Timber.Wood", bevel=.022)
    for s in (-1, 1):
        m.box(s * .45, -.24, .2, .09, .15, .12, "Timber.Wood", bevel=.012)


@model(ground=False, dark=.6)
def WindowStone(m):
    glass(m)
    for s in (-1, 1):
        for i in range(3):
            wide = .2 if i % 2 == 0 else .14
            m.box(s * (.475 + wide / 2), i * .35, 0, wide, .345, .4, "Plaster.Rock", .9 + .1 * (i % 2), bevel=.02)
    for i in range(3):
        x0, x1, key = (i - 1.5) * .34, (i - .5) * .34, i == 1
        m.slab([(x0, 1.05), (x1, 1.05), (x1 * 1.2, 1.33 if key else 1.26), (x0 * 1.2, 1.33 if key else 1.26)], .46 if key else .4, "Plaster.Rock", 1 if key else .88)
    m.box(0, -.12, .06, 1.38, .12, .52, "Plaster.Rock", bevel=.028)


@model(ground=False, dark=.6)
def Slit(m):
    """Around an opening of 0.4 by 0.8 meters."""
    for s in (-1, 1):
        m.box(s * .27, -.02, 0, .14, .84, .4, "Plaster.Rock", .93, bevel=.02)
    m.box(0, .8, 0, .74, .15, .44, "Plaster.Rock", bevel=.025)
    m.box(0, -.12, .03, .74, .12, .48, "Plaster.Rock", bevel=.025)


@model(ground=False, dark=.6)
def Shutter(m):
    m.box(0, 0, 0, .42, 1.05, .03, "Planks.Accent", .8, bevel=0)
    for s in (-1, 1):
        m.box(s * .18, 0, .012, .06, 1.05, .045, "Planks.Accent", bevel=.008)
    for y in (0, .5, .98):
        m.box(0, y, .012, .3, .07, .045, "Planks.Accent", bevel=0)
    for i in range(10):
        if i != 4 and i != 5:
            with m.at(0, .1 + i * .092, .014, pitch=.6):
                m.box(0, 0, 0, .3, .055, .012, "Planks.Accent", .95, bevel=0)


@model(ground=False, dark=.4)
def Merlon(m):
    """0.85 meters wide, 0.75 tall and 0.3 deep, for the top of a wall."""
    m.box(0, 0, 0, .85, .6, .3, "Stone.Wall", bevel=.03)
    m.box(0, .6, 0, .93, .07, .38, "Stone.Wall", .95, bevel=.02)
    m.box(0, .67, 0, .85, .1, .3, "Stone.Wall", 1, bevel=0, taper=.55)


@model(ground=False, dark=.45, reach=1.2)
def Spire(m):
    """A pointed roof with eight sides, 8 meters wide and 8 tall."""
    line = [(4.0, 0), (3.35, .85), (2.6, 2.3), (1.75, 4.2), (.9, 6.1), (.1, 7.85)]
    m.lathe([(0, .05), (3.5, .05), (3.98, -.1), (4.02, 0)], "Timber.Wood", 8, .8, flat=True, smooth=False, lid=False)
    m.lathe(line, "Tiles.Roof", 8, flat=True, smooth=False)
    far = 1 / math.cos(math.pi / 8)
    for k in range(8):
        a = (k + .5) * TAU / 8
        m.tube([(math.sin(a) * (r * far + .02), h + .02, math.cos(a) * (r * far + .02)) for r, h in line], [.12, .11, .1, .09, .08, .05], "Tiles.Roof", 4, .82, ends=False)
    m.lathe([(.16, 7.6), (.24, 7.72), (.12, 7.85), (.1, 8.0), (.22, 8.15), (.22, 8.25), (.06, 8.42), (0, 8.8)], "Canvas.White", 8, GOLD, lid=False)


@model(ground=False, dark=.6)
def Cornice(m):
    """Holds up what is wider than the round tower below it, which is 4 meters across. 0.6 tall."""
    m.lathe([(1.96, 0), (2.05, .06), (2.05, .14), (2.2, .34), (2.32, .42), (2.32, .58), (1.9, .6)], "Plaster.Rock", 8, flat=True, smooth=False, lid=False)
    for k in range(8):
        with m.at(yaw=k * TAU / 8):
            for i in (-1, 0, 1):
                m.box(i * .55, .08, 2.12, .2, .32, .24, "Plaster.Rock", .9, bevel=0)


@model(dark=.55)
def Column(m):
    """4 meters tall."""
    m.box(0, 0, 0, .98, .18, .98, "Plaster.Rock", bevel=.03)
    m.lathe([(.46, .18), (.47, .24), (.44, .3), (.39, .33), (.42, .38), (.41, .43), (.36, .46)], "Plaster.Rock", 16, lid=False)
    flutes = lambda a, h: 1 - .055 * (1 if round(a / (TAU / 24)) % 2 else 0)
    m.lathe([(.36, .46), (.365, 1.5), (.345, 2.6), (.31, 3.55)], "Plaster.Rock", 24, wave=flutes, lid=False)
    m.lathe([(.31, 3.52), (.35, 3.55), (.35, 3.6), (.31, 3.63), (.33, 3.68), (.45, 3.82)], "Plaster.Rock", 16)
    m.box(0, 3.8, 0, .98, .2, .98, "Plaster.Rock", bevel=.03)


@model(dark=.5)
def Arch(m):
    """Around a gate of 3.4 by 3.9 meters. Goes on the outside of a wall."""
    r, high = 1.7, 2.2
    for i in range(9):
        a, b = math.pi - i * math.pi / 9, math.pi - (i + 1) * math.pi / 9
        key = i == 4
        outer = r + (.62 if key else .45)
        line = [(math.cos(a) * r, high + math.sin(a) * r), (math.cos(a) * outer, high + math.sin(a) * outer), (math.cos(b) * outer, high + math.sin(b) * outer), (math.cos(b) * r, high + math.sin(b) * r)]
        m.slab(line[::-1], .42 if key else .32, "Plaster.Rock", 1 if key else .86 + .12 * (i % 2))
    for s in (-1, 1):
        for i in range(5):
            wide = .5 if i % 2 == 0 else .38
            m.box(s * (r + wide / 2), i * .44, 0, wide, .43, .32, "Plaster.Rock", .88 + .12 * (i % 2), bevel=.03)
        # Closes the corner between the round arch and its square opening
        steps = 5
        curve = [(math.cos(math.pi / 2 * k / steps) * r, high + math.sin(math.pi / 2 * k / steps) * r) for k in range(steps + 1)]
        for (x0, y0), (x1, y1) in zip(curve, curve[1:]):
            line = [(x1, y1), (x0, y0), (x0, 3.92), (x1, 3.92)]
            line = [(s * x, y) for x, y in line]
            m.slab(line if s > 0 else line[::-1], .2, "Stone.Wall")


@model(ground=False, dark=.5)
def Portcullis(m):
    """What is let down at night. Hangs from its origin."""
    for i in range(8):
        x = (i - 3.5) * .44
        m.box(x, -.85, 0, .09, .9, .09, "Iron.White", bevel=.012)
        m.lathe([(0, -.3), (.075, 0), (0, .02)], "Iron.White", 4, x=x, y=-.85)
    for y in (-.62, -.2):
        m.box(0, y, 0, 3.3, .08, .06, "Iron.White", bevel=0)


@model(dark=.5)
def GateLeaf(m):
    """3.7 meters tall and 1.6 deep. Its plane is that of Y and Z."""
    for i in range(6):
        m.box(0, 0, (i - 2.5) * .267, .1, 3.7, .26, "Planks.Wood", .84 + .16 * (i % 2), bevel=.014)
    for y in (.5, 1.75, 3.0):
        m.box(0, y, 0, .2, .2, 1.6, "Planks.Dark", bevel=.012)
        for s in (-1, 1):
            m.box(s * .105, y + .06, 0, .014, .08, 1.56, "Iron.White", bevel=0)
            for i in range(5):
                m.lathe([(.035, 0), (0, .03)], "Iron.White", 5, x=s * .11, y=y + .085, z=(i - 2) * .34)


@model(ground=False, dark=.5)
def ChimneyTop(m):
    m.box(0, 0, 0, .82, .1, 1.07, "Plaster.Rock", bevel=.025)
    m.box(0, .1, 0, .7, .08, .95, "Plaster.Rock", .9, bevel=.02)
    for s in (-1, 1):
        m.lathe([(.15, .15), (.125, .4), (.16, .46), (.16, .52), (.11, .52), (.1, .3), (0, .3)], "Plaster.White", 9, (.85, .38, .22), z=s * .23)


@model(dark=.5)
def PorchPost(m):
    """Holds up something at 2.4 meters."""
    m.box(0, -.25, 0, .3, .42, .3, "Stone.Rock", bevel=.035)
    m.box(0, .15, 0, .14, 2.25, .14, "Timber.Wood", bevel=.028)
    m.box(0, .3, 0, .18, .08, .18, "Timber.Wood", .9, bevel=.015)
    for s in (-1, 1):
        m.tube([(s * .05, 1.85, 0), (s * .22, 2.02, 0), (s * .42, 2.36, 0)], .04, "Timber.Wood", 5)


@model(ground=False, dark=.5)
def Sign(m):
    """Hangs from an arm along Z that begins at its origin."""
    m.tube([(0, 0, -.2), (0, .02, .95)], .026, "Iron.White", 5)
    m.tube([(0, -.3, -.2), (0, -.2, .15), (0, 0, .4)], .02, "Iron.White", 4)
    m.ball(0, .02, .98, .045, "Canvas.White", GOLD, 6, 4)
    for z in (.18, .72):
        m.tube([(0, 0, z), (0, -.14, z)], .01, "Iron.White", 4)
    m.box(0, -.78, .45, .06, .64, .8, "Planks.Accent", bevel=.02)
    for s in (-1, 1):
        with m.at(s * .035, -.62, .42, yaw=s * TAU / 4):
            m.slab([(-.13, 0), (.13, 0), (.13, .3), (-.13, .3)], .02, "Canvas.White", GOLD)
            m.slab([(-.15, .28), (.15, .28), (.16, .37), (.06, .41), (-.06, .39), (-.15, .4)], .025, "Canvas.White")
            m.tube([(.13, .25, 0), (.22, .22, 0), (.22, .09, 0), (.13, .06, 0)], .015, "Canvas.White", 4, GOLD)


# --- Inside ---

@model()
def Bed(m):
    m.box(0, .16, 0, .98, .16, 1.96, "Planks.Wood", bevel=.02)
    for z, tall in ((-.98, 1.0), (.98, .58)):
        for s in (-1, 1):
            m.box(s * .47, 0, z, .09, tall, .09, "Timber.Wood", bevel=.018)
            m.ball(s * .47, tall + .04, z, .055, "Timber.Wood", 1, 6, 4)
        m.box(0, .25, z, .88, tall - .35, .05, "Planks.Wood", .92, bevel=.012, grain=0)
    m.box(0, .32, 0, .9, .16, 1.86, "Canvas.White", .97, bevel=.05)
    m.box(0, .45, -.68, .68, .13, .38, "Canvas.White", bevel=.05)
    def blanket(u, v):
        x = (u - .5) * 1.16
        side = max(0, abs(x) - .47)
        return ((.47 + min(side, .015)) * (1 if x > 0 else -1) if side else x, .505 - side * 2.2 + .012 * math.sin(v * 11 + u * 5), -.42 + 1.34 * v)
    m.cloth(blanket, 8, 6, "Canvas.Accent", size=(1.1, 1.3), thick=-.01)
    m.box(0, .49, -.4, .97, .045, .24, "Canvas.White", bevel=.018)


@model()
def Table(m):
    for i in range(3):
        m.box(0, .72, (i - 1) * .272, 1.5, .065, .265, "Planks.Wood", .88 + .12 * (i % 2), bevel=.014)
    for s in (-1, 1):
        for q in (-1, 1):
            m.tube([(s * .52, .72, q * .1), (s * .58, 0, q * .3)], .042, "Timber.Wood", 5)
        m.box(s * .54, .64, 0, .08, .08, .72, "Timber.Wood", bevel=.012)
        with m.at(0, 0, s * .68):
            m.box(0, .37, 0, 1.3, .055, .28, "Planks.Wood", .95, bevel=.014)
            for q in (-1, 1):
                m.box(q * .52, 0, 0, .06, .37, .24, "Planks.Wood", bevel=.012)
    m.tube([(-.55, .3, 0), (.55, .3, 0)], .032, "Timber.Wood", 5)
    jar(m, .38, .785, .05, .075, .2, BLUE)
    m.lathe([(.09, 0), (.13, .02), (.12, .025), (0, .012)], "Plaster.White", 9, x=-.4, y=.785, z=-.17)
    m.ball(-.4, .835, -.17, .075, "Plaster.White", BREAD, 7, 4, .65)
    m.lathe([(.04, 0), (.045, .09), (.036, .09), (0, .02)], "Planks.White", 7, x=-.12, y=.785, z=.2)
    m.lathe([(.055, 0), (.05, .015), (.018, .02), (.018, .13), (0, .13)], "Canvas.White", 6, x=.05, y=.785, z=-.05)
    flame(m, .05, .905, -.05, .3)


@model()
def Shelf(m):
    for s in (-1, 1):
        m.box(s * .61, 0, 0, .06, 1.92, .4, "Planks.Wood", bevel=.014)
    for y in (.1, .66, 1.21, 1.76):
        m.box(0, y, 0, 1.17, .045, .38, "Planks.Wood", bevel=0)
    m.box(0, .1, -.18, 1.18, 1.7, .025, "Planks.Dark", bevel=0)
    m.box(0, 1.9, 0, 1.36, .06, .44, "Planks.Wood", bevel=.018)
    for i, (tint, r, h) in enumerate(((BLUE, .085, .22), ((.9, .42, .2), .1, .29), ((.15, .7, .65), .08, .2), (YELLOW, .075, .25))):
        jar(m, -.42 + i * .27, .705, .02, r, h, tint, 7)
    x = -.52
    for i in range(9):
        w, h = rnd.uniform(.045, .075), rnd.uniform(.27, .36)
        m.box(x + w / 2, 1.255, -.02, w - .006, h, .24, "Canvas.White", (RED, BLUE, (.2, .55, .3), VIOLET, ORANGE)[i * 3 % 5], bevel=0)
        x += w
    m.lathe([(.07, 0), (.13, .1), (.12, .1), (0, .03)], "Plaster.White", 8, (.95, .6, .75), .25, 1.255, 0)
    m.box(-.28, .145, .02, .42, .26, .28, "Planks.Wood", bevel=.018)
    m.ball(.25, .27, .02, .14, "Canvas.White", (.85, .7, .48), 8, 5, .9)
    m.lathe([(.05, 0), (.08, .06), (.05, .05)], "Canvas.White", 7, (.85, .7, .48), .25, .37, .02)


@model()
def Anvil(m):
    m.lathe([(.27, 0), (.24, .06), (.22, .5), (0, .5)], "Timber.Wood", 9)
    m.lathe([(.245, .4), (.24, .45)], "Iron.White", 9, lid=False)
    m.box(0, .5, 0, .42, .07, .28, "Iron.White", bevel=.015)
    m.box(0, .57, 0, .24, .1, .16, "Iron.White", bevel=0)
    m.box(.02, .66, 0, .52, .14, .23, "Iron.White", bevel=.018)
    m.tube([(-.23, .74, 0), (-.4, .755, 0), (-.54, .77, 0)], [.075, .055, .008], "Iron.White", 8, ends=False)
    with m.at(.08, .83, .02, yaw=.7):
        m.tube([(-.05, .0, 0), (.38, .0, 0)], .018, "Timber.Wood", 5)
        m.box(-.06, -.035, 0, .08, .075, .2, "Iron.White", bevel=.012)


@model()
def Bale(m):
    m.box(0, 0, 0, 1.45, .86, 1.05, "Straw.White", bevel=.09)
    for x in (-.4, .4):
        m.box(x, -.01, 0, .045, .885, 1.075, "Canvas.White", (.7, .5, .3), bevel=.09)
    for k in range(7):
        a = k * TAU / 7
        with m.at(math.sin(a) * .8, 0, math.cos(a) * .62, yaw=a):
            m.lathe([(.16, 0), (0, .09)], "Straw.White", 5, .9)


@model()
def Altar(m):
    """2 meters along Z, looking toward +X."""
    m.box(0, 0, 0, .95, .14, 2.05, "Plaster.Rock", bevel=.03)
    m.box(0, .14, 0, .72, .72, 1.75, "Plaster.Rock", .95, bevel=.02)
    m.box(0, .86, 0, .92, .13, 2.0, "Plaster.Rock", bevel=.03)
    def cloth(u, v):
        s = (v - .5) * 1.9
        side = max(0, abs(s) - .475)
        return (max(-.475, min(.475, s)), 1.0 - side, (.5 - u) * .8)
    m.cloth(cloth, 2, 8, "Canvas.Accent", size=(.8, 1.9))
    for s in (-1, 1):
        m.lathe([(.09, 0), (.08, .02), (.02, .05), (.025, .2), (.055, .23), (.03, .24), (.03, .46), (0, .46)], "Canvas.White", 8, GOLD, 0, .99, s * .75)
        flame(m, 0, 1.45, s * .75, .45)
    m.lathe([(.08, 0), (.02, .03), (.02, .14), (.09, .2), (.1, .3), (.085, .3), (0, .2)], "Canvas.White", 10, GOLD, 0, 1.01, 0)


@model()
def Pew(m):
    """1.4 meters along Z. Whoever sits on it looks toward -X."""
    m.box(0, .4, 0, .38, .05, 1.42, "Planks.Wood", bevel=.014)
    with m.at(.19, .42, 0, roll=-.12):
        m.box(0, 0, 0, .04, .5, 1.42, "Planks.Wood", .93, bevel=.012, grain=2)
        m.box(0, .48, 0, .08, .05, 1.46, "Planks.Wood", bevel=.014)
    for s in (-1, 1):
        m.box(0, 0, s * .66, .36, .42, .06, "Planks.Wood", bevel=.014, grain=1)


@model(dark=.2)
def Rug(m):
    """2.6 by 1.6 meters."""
    for i, (w, d, mat, tint) in enumerate(((2.5, 1.6, "Canvas.Accent", 1), (2.28, 1.38, "Canvas.White", 1), (2.16, 1.26, "Canvas.Accent", .72), (1.9, 1.0, "Canvas.Accent", 1))):
        m.box(0, 0, 0, w, .012 + .005 * i, d, mat, tint, bevel=0)
    for k in range(3):
        x, r = (k - 1) * .6, .36 if k == 1 else .24
        for f, mat, tint, up in ((1, "Canvas.White", 1, .032), (.62, "Canvas.Accent", .6, .036)):
            q = r * f
            m.add([(x - q, up, 0), (x, up, q), (x + q, up, 0), (x, up, -q)], [([0, 1, 2, 3], [(0, 0), (.2, 0), (.2, .2), (0, .2)])], mat, tint)
    for s in (-1, 1):
        for i in range(12):
            m.box(s * 1.28, 0, (i - 5.5) * .13, .08, .01, .06, "Canvas.White", .95, bevel=0)


@model()
def Hearth(m):
    """Stands with its back to a wall at its origin, 1.8 meters wide."""
    for s in (-1, 1):
        for i in range(3):
            w = .34 if i % 2 == 0 else .28
            m.box(s * (.87 - w / 2), i * .36, .24, w, .355, .48, "Stone.Rock", .85 + .15 * (i % 2), bevel=.03)
    m.box(0, 1.08, .26, 1.86, .24, .52, "Carved.Rock", bevel=.03)
    m.box(0, 1.32, .29, 2.02, .1, .6, "Timber.Wood", bevel=.025)
    m.box(0, 0, .02, 1.1, 1.1, .04, "Stone.Rock", .25, bevel=0)
    m.box(0, 0, .32, 1.12, .07, .66, "Carved.Rock", .7, bevel=.02)
    with m.at(0, 1.42, .1):
        m.box(0, 0, -.02, 1.3, 1.36, .22, "Stone.Rock", .95, bevel=.03, taper=.86)
    for i, a in enumerate((.35, -.4, .1)):
        m.tube([(-.32, .13 + .07 * (i == 2), .28 + a * .25), (.32, .13 + .07 * (i == 2), .28 - a * .25)], .06, "Timber.White", 6, .55)
    for x, z, size in ((-.16, .26, .9), (.02, .3, 1.35), (.18, .25, .8), (.06, .36, .7)):
        flame(m, x, .15, z, size)
    m.tube([(0, 1.08, .28), (0, .86, .28)], .012, "Iron.White", 4)
    m.lathe([(0, .5), (.12, .53), (.17, .64), (.14, .76), (.165, .79), (.13, .79), (0, .7)], "Iron.White", 9, z=.28)
    m.tube([(-.14, .77, .28), (0, .88, .28), (.14, .77, .28)], .01, "Iron.White", 4)
    jar(m, -.7, 1.42, .33, .08, .24, BLUE)
    jar(m, .66, 1.42, .35, .09, .18, (.9, .42, .2))


@model(ground=False, dark=.5)
def Vane(m):
    """One of the four sails of a mill. 6 meters long, from the axle upward."""
    m.box(0, 0, 0, .2, 6, .16, "Timber.Wood", bevel=.03, taper=.6)
    for i in range(9):
        m.box(.62, 1.25 + i * .57, .02, 1.3, .06, .05, "Timber.Wood", bevel=0)
    for x in (.45, .85, 1.25):
        m.box(x, 1.2, .02, .05, 4.68, .045, "Timber.Wood", bevel=0)
    def place(u, v):
        return (.12 + 1.12 * u, 5.75 - 4.45 * v, -.03 - .13 * math.sin(u * math.pi) * (.6 + .4 * math.sin(v * math.pi * 4) ** 2))
    m.cloth(place, 4, 8, "Canvas.Accent", size=(1.1, 4.4))


# --- Camps ---

@model(ground=False, dark=.4, reach=1.2)
def TentTop(m):
    """The striped roof of a round tent with eight sides, 8 meters wide and 4 tall."""
    far, n = 1 / math.cos(math.pi / 8), 16
    line = [(4.1, 0), (3.1, .75), (2.0, 1.75), (1.0, 2.9), (.16, 3.9)]
    def edge(k):
        # Straight between the corners, which are every second one
        a = (k - 1) * TAU / n
        return math.sin(a), math.cos(a), (far if k % 2 == 0 else 1.0)
    for k in range(n):
        mat = "Canvas.Accent" if k // 2 % 2 == 0 else "Canvas.White"
        (s0, c0, f0), (s1, c1, f1) = edge(k), edge(k + 1)
        points = [p for r, h in line for p in ((s0 * r * f0, h, c0 * r * f0), (s1 * r * f1, h, c1 * r * f1))]
        faces = [([2 * i, 2 * i + 1, 2 * i + 3, 2 * i + 2], [(0, i), (.8, i), (.7, i + 1), (.1, i + 1)]) for i in range(len(line) - 1)]
        m.add(points, faces, mat)
        m.add(points, [(c[::-1], uv[::-1]) for c, uv in faces], mat, .7)
        # A scalloped edge that hangs down
        r = 4.1
        a, b = Vector((s0 * r * f0, 0, c0 * r * f0)), Vector((s1 * r * f1, 0, c1 * r * f1))
        hem = [a, b] + [b.lerp(a, i / 4) + Vector((0, -.18 - .16 * math.sin(i / 4 * math.pi), 0)) for i in range(5)]
        uv = [(p.x, p.y) for p in hem]
        m.add(hem, [(list(range(7))[::-1], uv[::-1]), (list(range(7)), uv)], mat, .92, smooth=False)
    m.lathe([(.2, 3.8), (.1, 4.0), (.07, 4.4)], "Timber.Wood", 8)
    m.ball(0, 4.5, 0, .15, "Canvas.White", GOLD, 8, 5)


@model(reach=.9)
def Campfire(m):
    for k in range(9):
        a = k * TAU / 9
        with m.at(math.sin(a) * .8, -.06, math.cos(a) * .8, yaw=a * 2):
            m.lathe([(.2, 0), (.24, .1), (.17, .24), (0, .3)], "Stone.Rock", 6, rnd.uniform(.8, 1), rough=.06)
    m.lathe([(.68, .03), (0, .06)], "Stone.White", 9, .3, lid=False)
    for k in range(6):
        a = k * TAU / 6 + .2
        m.tube([(math.sin(a) * .6, .06, math.cos(a) * .6), (math.sin(a) * .05, .75, math.cos(a) * .05)], .075, "Timber.White", 6, .6)
    for x, z, s in ((0, 0, 3.4), (.2, .1, 2.2), (-.2, .05, 2.4), (.05, -.2, 2.0), (-.05, .24, 1.8)):
        flame(m, x, .1, z, s)


@model()
def Log(m):
    """To sit on, 1.8 meters along X."""
    m.tube([(-.9, .22, 0), (.9, .24, 0)], .23, "Timber.Wood", 9, ends=False)
    for s in (-1, 1):
        with m.at(s * .9, .22 if s < 0 else .24, 0, roll=-s * TAU / 4):
            m.lathe([(.23, 0), (0, .004)], "Planks.White", 9, (1, .85, .6), lid=False)


@model(reach=.9)
def Wagon(m):
    """A home on wheels, 2.2 meters wide and 4 long. Its door is at +Z."""
    m.box(0, .8, 0, 1.8, .16, 3.7, "Timber.Dark", bevel=.02)
    for i in range(12):
        z = (i - 5.5) * .3
        for s in (-1, 1):
            with m.at(s * .92, .94, z, roll=-s * .1):
                m.box(0, 0, 0, .07, 1.5, .29, "Planks.Accent", .85 + .15 * (i % 2), bevel=.008, grain=1)
    for z in (-1.78, 1.78):
        m.slab([(-.9, .94), (.9, .94), (1.05, 2.42), (.7, 2.85), (0, 3.0), (-.7, 2.85), (-1.05, 2.42)], .07, "Planks.Accent", .92, z=z)
    m.box(0, .96, 1.83, .74, 1.6, .05, "Planks.Wood", bevel=.02)
    m.ball(.27, 1.7, 1.88, .04, "Canvas.White", GOLD, 6, 4)
    for s in (-1, 1):
        with m.at(s * 1.03, 1.35, 0, yaw=s * TAU / 4, pitch=-.1):
            m.box(0, 0, 0, .8, .62, .05, "Glass.White", (.6, .85, 1), bevel=0)
            m.box(0, -.08, .03, 1.0, .1, .16, "Planks.White", bevel=.015)
            m.box(0, .6, .02, 1.0, .1, .12, "Planks.White", bevel=.015)
            for q in (-1, 1):
                m.box(q * .62, -.04, .03, .32, .7, .05, "Planks.Roof", bevel=.012)
            m.box(0, 0, .03, .04, .62, .03, "Planks.White", bevel=0)
    # A round roof that reaches over both ends
    curve = [(math.sin(a) * 1.3, 2.38 + math.cos(a) * .85) for a in [(-1.45 + 2.9 * i / 8) for i in range(9)]]
    for (x0, y0), (x1, y1) in zip(curve, curve[1:]):
        m.slab([(x0, y0), (x0 * .95, y0 - .07), (x1 * .95, y1 - .07), (x1, y1)], 4.3, "Tiles.Roof", smooth=True)
    for z in (-2.16, 2.16):
        m.tube([(x, y, z) for x, y in curve], .05, "Canvas.White", 5, GOLD)
    m.tube([(.55, 2.9, -.9), (.55, 3.65, -.9)], .08, "Iron.White", 7)
    m.lathe([(.16, 0), (0, .14)], "Iron.White", 7, x=.55, y=3.68, z=-.9)
    for i in range(3):
        m.box(0, .18 + i * .24, 2.5 - i * .24, .8, .05, .24, "Planks.Wood", bevel=.01)
    for s in (-1, 1):
        m.tube([(s * .38, 0, 2.62), (s * .38, .86, 1.85)], .035, "Timber.Wood", 5)
        for z in (-1.2, 1.2):
            with m.at(s * 1.0, .58, z):
                wheel(m, .58)
    for z in (-1.2, 1.2):
        m.tube([(-1, .58, z), (1, .58, z)], .05, "Timber.Dark", 6)
    lantern(m, .62, 2.5, 2.05, .8)


# --- Graves ---

@model(reach=.6)
def Tombstone(m):
    m.box(0, -.3, 0, .95, .42, .42, "Carved.Rock", .85, bevel=.03)
    with m.at(0, .1, 0, roll=.03):
        m.slab([(-.36, 0), (.36, 0), (.36, .72)] + [(math.cos(a) * .36, .72 + math.sin(a) * .34) for a in [math.pi * i / 6 for i in range(1, 6)]] + [(-.36, .72)], .17, "Carved.Rock")
        m.slab([(-.2, .5), (.2, .5), (.2, .56), (-.2, .56)], .2, "Carved.Rock", .6)
        m.slab([(-.24, .36), (.24, .36), (.24, .42), (-.24, .42)], .2, "Carved.Rock", .6)
        m.slab([(0, .7), (.1, .8), (0, .9), (-.1, .8)], .21, "Carved.Rock", .65)


@model(reach=.6)
def Grave(m):
    """A stone and the mound before it, 2 meters toward +Z."""
    with m.at(0, 0, -.85):
        m.box(0, -.3, 0, .8, .4, .36, "Stone.Rock", .85, bevel=.03)
        with m.at(0, .08, 0, pitch=-.07):
            m.box(0, 0, 0, .66, .9, .15, "Carved.Rock", bevel=.03, taper=.9)
            m.box(0, .9, 0, .74, .1, .22, "Carved.Rock", bevel=.03)
            m.box(0, .5, .075, .4, .05, .02, "Carved.Rock", .6, bevel=0)
            m.box(0, .38, .08, .3, .05, .02, "Carved.Rock", .6, bevel=0)
    m.lathe([(.48, 0), (.42, .1), (.25, .19), (0, .22)], "Soil.White", 10, squash=2.1, z=.3, rough=.05)
    for k in range(5):
        a = k * 1.3
        m.ball(math.sin(a) * .2, .24, .1 + math.cos(a) * .3, .06, "Canvas.Accent", 1, 5, 3)


@model(reach=.7)
def Obelisk(m):
    m.box(0, -.4, 0, 1.5, .6, 1.5, "Carved.Rock", .9, bevel=.05)
    m.box(0, .2, 0, 1.1, .3, 1.1, "Carved.Rock", .96, bevel=.04)
    m.box(0, .5, 0, .74, 3.1, .74, "Plaster.Rock", bevel=.03, taper=.66)
    m.box(0, 3.6, 0, .5, .5, .5, "Canvas.White", GOLD, bevel=0, taper=.04)
    for k in range(4):
        with m.at(yaw=k * TAU / 4):
            for i in range(4):
                m.box(0, 1 + i * .5, .35 - i * .021, .22 - .03 * i, .2, .04, "Plaster.Rock", .7, bevel=0)


# --- Gardens ---

@model(reach=.7)
def Topiary(m):
    """A bush cut into balls, in a pot."""
    m.lathe([(.3, 0), (.42, .45), (.47, .47), (.47, .58), (.38, .58), (.36, .5), (0, .5)], "Plaster.Rock", 10)
    m.tube([(0, .5, 0), (0, 2.3, 0)], .05, "Timber.Wood", 6)
    for y, r in ((1.1, .52), (1.86, .38), (2.42, .25)):
        m.lathe([(math.sin(math.pi * i / 6) * r, -math.cos(math.pi * i / 6) * r) for i in range(7)], "Hedge.White", 11, y=y, rough=.05)


@model(reach=.7)
def Topiary2(m):
    """A bush cut into a spiral."""
    m.box(0, 0, 0, .82, .5, .82, "Plaster.Rock", bevel=.05, taper=1.1)
    m.lathe([(0, .5), (.42, .55), (.5, .7), (.06, 2.75), (0, 2.8)], "Hedge.White", 12, .85, rough=.03)
    path, radii = [], []
    for i in range(33):
        t = i / 32
        r = .5 * (1 - t) + .04
        path.append((math.sin(t * 20) * r, .72 + 2.0 * t, math.cos(t * 20) * r))
        radii.append(.15 * (1 - t) + .045)
    m.tube(path, radii, "Hedge.White", 6)


@model(reach=1.2)
def Gazebo(m):
    """Eight columns with a dome, 6 meters wide. Open toward +Z."""
    m.lathe([(3.0, -.4), (3.0, .14), (2.9, .2), (0, .2)], "Plaster.Rock", 8, flat=True, smooth=False)
    m.lathe([(3.25, -.4), (3.25, .04), (2.9, .05)], "Plaster.Rock", 8, .92, flat=True, smooth=False, lid=False)
    for k in range(8):
        a = (k + .5) * TAU / 8
        x, z = math.sin(a) * 2.85, math.cos(a) * 2.85
        m.lathe([(.2, .2), (.2, .32), (.13, .4), (.115, 2.5), (.2, 2.65), (.2, 2.75)], "Plaster.Rock", 9, x=x, z=z)
        b = k * TAU / 8
        with m.at(math.sin(b) * 2.64, 0, math.cos(b) * 2.64, yaw=b):
            m.box(0, 2.72, 0, 2.42, .3, .32, "Plaster.Rock", bevel=.03)
            if k != 0:
                m.box(0, .85, 0, 1.95, .1, .14, "Plaster.Rock", bevel=.02)
                for i in range(6):
                    m.lathe([(.06, .2), (.035, .4), (.06, .6), (.04, .85)], "Plaster.Rock", 5, x=(i - 2.5) * .33, lid=False)
    line = [(2.95, 3.02), (2.85, 3.5), (2.35, 4.2), (1.5, 4.75), (.5, 5.02), (0, 5.05)]
    m.lathe([(0, 3.0), (2.95, 3.0)], "Plaster.Pale", 8, .8, flat=True, lid=False)
    m.lathe(line, "Tiles.Roof", 16)
    m.lathe([(.2, 5.0), (.12, 5.15), (.25, 5.35), (.12, 5.55), (0, 6.0)], "Canvas.White", 8, GOLD, lid=False)


# --- Those who study ---

@model(reach=1.0)
def Telescope(m):
    m.lathe([(1.15, -.3), (1.15, .2), (.95, .3), (0, .3)], "Plaster.Rock", 12)
    for k in range(3):
        a = k * TAU / 3
        m.tube([(math.sin(a) * .85, .3, math.cos(a) * .85), (0, 1.7, 0)], .07, "Timber.Wood", 6)
    m.ball(0, 1.78, 0, .2, "Canvas.White", GOLD, 10, 6)
    with m.at(0, 1.95, 0, pitch=-math.radians(42)):
        for z0, z1, r, mat, tint in ((-1.25, -.3, .15, "Canvas.White", GOLD), (-.3, .8, .2, "Planks.Accent", 1), (.8, 2.0, .26, "Planks.Accent", .9)):
            m.tube([(0, 0, z0), (0, 0, z1)], r, mat, 12, tint)
        for z, r in ((-1.25, .1), (-.3, .23), (.8, .29), (2.0, .3)):
            m.tube([(0, 0, z - .06), (0, 0, z + .06)], r, "Canvas.White", 12, GOLD)
        m.tube([(0, 0, 2.05), (0, 0, 2.08)], .25, "Glass.White", 12, (.55, .85, 1))


@model(reach=1.0)
def Orrery(m):
    """The sun and the worlds around it, on rings of gold. 4 meters wide."""
    m.lathe([(1.5, -.3), (1.5, .18), (1.35, .26), (.7, .3), (.5, .6), (.28, 1.0), (.2, 1.6), (.3, 1.8), (0, 1.85)], "Plaster.Rock", 14)
    m.ball(0, 2.6, 0, .46, "Glow.White", 1, 12, 8)
    m.tube([(0, 1.8, 0), (0, 2.2, 0)], .05, "Canvas.White", 6, GOLD)
    for i, (r, tilt, turn, size, tint) in enumerate(((.85, .25, .4, .12, ORANGE), (1.25, -.35, 2.1, .19, BLUE), (1.65, .5, 4.0, .16, GREEN), (2.0, -.15, 5.2, .26, VIOLET))):
        with m.at(0, 2.6, 0, pitch=tilt, roll=tilt * .6 * (-1) ** i):
            m.tube([(math.sin(k * TAU / 28) * r, 0, math.cos(k * TAU / 28) * r) for k in range(29)], .03, "Canvas.White", 5, GOLD, ends=False)
            m.ball(math.sin(turn) * r, 0, math.cos(turn) * r, size, "Plaster.White", tint, 9, 6)
            if i == 3:
                m.lathe([(.3, 0), (.44, .015), (.3, .03)], "Canvas.White", 14, YELLOW, math.sin(turn) * r, 0, math.cos(turn) * r, lid=False)


@model()
def Globe(m):
    m.lathe([(.3, 0), (.28, .05), (.07, .12), (.05, .55), (.09, .62), (0, .64)], "Planks.Wood", 9)
    with m.at(0, .98, 0, roll=.4):
        m.ball(0, 0, 0, .3, "Plaster.White", (.3, .6, .95), 12, 8)
        for a, y, s in ((.4, .1, .15), (1.9, -.05, .18), (3.4, .12, .16), (4.9, -.12, .14)):
            r = math.sqrt(max(0, .295 ** 2 - y * y)) - .08
            m.ball(math.sin(a) * r, y, math.cos(a) * r, s * .8, "Plaster.White", GREEN, 6, 4)
        m.tube([(math.sin(a) * .35, math.cos(a) * .35, 0) for a in [i * math.pi / 10 for i in range(11)]], .016, "Canvas.White", 5, GOLD)


# --- Roofs and what is on walls ---

def crown(m, line):
    m.lathe([(0, .05), (3.5, .05), (3.98, -.1), (4.02, 0)], "Timber.Wood", 8, .8, flat=True, smooth=False, lid=False)
    m.lathe([(3.9, 0)] + line, "Tiles.Roof", 16)
    for k in range(8):
        a = (k + .5) * TAU / 8
        m.tube([(math.sin(a) * (r + .03), h, math.cos(a) * (r + .03)) for r, h in line if r > .3], .08, "Canvas.White", 4, GOLD, ends=False)


@model(ground=False, dark=.45, reach=1.2)
def Dome(m):
    """Half a ball with a lantern on top, as wide and tall as Spire."""
    crown(m, [(3.9, .25), (3.85, 1.2), (3.5, 2.7), (2.8, 4.0), (1.8, 4.95), (.75, 5.4)])
    m.lathe([(.85, 5.3), (.85, 5.55), (.6, 5.6)], "Plaster.Pale", 8, lid=False)
    m.lathe([(.5, 5.55), (.5, 6.5)], "Glow.White", 8, lid=False)
    for k in range(8):
        a = k * TAU / 8
        m.tube([(math.sin(a) * .55, 5.55, math.cos(a) * .55), (math.sin(a) * .55, 6.5, math.cos(a) * .55)], .07, "Plaster.Pale", 5, ends=False)
    m.lathe([(0, 6.45), (.85, 6.5), (.8, 6.65), (.5, 7.1), (0, 7.3)], "Tiles.Roof", 10)
    m.lathe([(.12, 7.2), (.2, 7.45), (.08, 7.65), (0, 8.3)], "Canvas.White", 7, GOLD, lid=False)


@model(ground=False, dark=.45, reach=1.2)
def Onion(m):
    crown(m, [(3.45, .5), (3.55, 1.0), (4.0, 1.9), (4.05, 2.7), (3.6, 3.7), (2.6, 4.6), (1.4, 5.4), (.6, 6.2), (.2, 7.0)])
    m.lathe([(.18, 6.9), (.34, 7.15), (.34, 7.35), (.12, 7.6), (.1, 7.8), (0, 8.7)], "Canvas.White", 8, GOLD, lid=False)


@model(ground=False, dark=.5)
def Dormer(m):
    """A small window that stands in a roof. Its front is at +Z, and the roof goes up behind it."""
    for s in (-1, 1):
        m.box(s * .55, 0, -.75, .12, 1.05, 1.6, "Plaster.Wall", bevel=.01)
    m.slab([(-.61, 0), (.61, 0), (.61, 1.05), (0, 1.62), (-.61, 1.05)], .1, "Plaster.Wall", z=0)
    m.box(0, .22, .06, .62, .72, .03, "Glass.White", (.55, .8, 1), bevel=0)
    for s in (-1, 1):
        m.box(s * .35, .16, .07, .09, .84, .1, "Timber.Wood", bevel=.012)
    m.box(0, .98, .07, .84, .09, .12, "Timber.Wood", bevel=.012)
    m.box(0, .1, .1, .9, .09, .18, "Timber.Wood", bevel=.012)
    m.box(0, .22, .075, .04, .74, .04, "Timber.Wood", bevel=0)
    m.box(0, .56, .075, .62, .035, .04, "Timber.Wood", bevel=0)
    for s in (-1, 1):
        with m.at(s * .4, 1.36, -.75, roll=-s * .75):
            m.box(0, -.04, 0, 1.12, .08, 1.95, "Tiles.Roof", bevel=.015, grain=2)
    m.tube([(0, 1.72, .26), (0, 1.72, -1.7)], .055, "Timber.Wood", 5)


@model(ground=False, dark=.5)
def FlowerBox(m):
    """Below a window. Its back is at -Z."""
    m.box(0, 0, .13, 1.0, .2, .24, "Planks.Wood", bevel=.02)
    for i in range(11):
        x, z = (i - 5) * .09, .13 + rnd.uniform(-.07, .1)
        m.ball(x, .22 + rnd.uniform(0, .05), z, .075, "Canvas.White", (.24, .62, .18), 5, 3)
        m.ball(x + .02, .3 + rnd.uniform(0, .07), z + .03, .055, "Canvas.Accent" if i % 3 else "Canvas.White", 1 if i % 3 else YELLOW, 5, 3)
    for i in range(4):
        x = (i - 1.5) * .26
        m.tube([(x, .2, .24), (x + .03, .02, .3), (x - .02, -.18, .28)], [.05, .045, .01], "Canvas.White", 4, (.28, .66, .2))


@model(ground=False, dark=.5)
def Balcony(m):
    """2.4 meters wide, 0.9 deep. Its back is at -Z and its floor at its origin."""
    m.box(0, -.16, .45, 2.4, .16, .9, "Planks.Wood", bevel=.02)
    for s in (-1, 1):
        m.tube([(s * .9, -.16, .75), (s * .9, -.5, .3), (s * .9, -.8, .03)], .06, "Timber.Wood", 5)
        m.box(s * 1.13, 0, .83, .1, 1.0, .1, "Timber.Wood", bevel=.02)
        m.box(s * 1.13, .86, .42, .08, .08, .82, "Timber.Wood", bevel=.015)
        for i in range(3):
            m.box(s * 1.13, 0, .16 + i * .22, .05, .88, .05, "Timber.Wood", bevel=0)
    m.box(0, .86, .83, 2.3, .09, .11, "Timber.Wood", bevel=.02)
    for i in range(9):
        m.box((i - 4) * .25, 0, .83, .11, .88, .04, "Planks.Accent", bevel=0)
    for i in range(7):
        m.ball((i - 3) * .3, .98, .87, .09, "Canvas.White" if i % 2 else "Canvas.Accent", (.26, .64, .2) if i % 2 else 1, 5, 3)


@model(ground=False, dark=.4)
def Ivy(m):
    """Grows up a wall that is at -Z, 2 meters wide and 2.6 tall."""
    for i in range(70):
        t = rnd.random() ** 1.4
        y, w = t * 2.6, 1.0 * (1 - t) ** .55
        x, a, s = rnd.uniform(-w, w), rnd.random() * 6.3, rnd.uniform(.1, .18)
        g = rnd.uniform(.75, 1.1)
        with m.at(x, y, rnd.uniform(.03, .1), roll=a, pitch=rnd.uniform(-.4, .1)):
            m.add([(0, -s, 0), (s * .8, 0, .02), (0, s, 0), (-s * .8, 0, .02)], [([0, 1, 2, 3], [(0, 0), (.2, 0), (.2, .2), (0, .2)])], "Canvas.White", (.2 * g, .58 * g, .17 * g))
    for x in (-.4, .1, .5):
        m.tube([(x, 0, .03), (x * .8 + .1, 1.0, .03), (x * .4, 1.9, .03)], [.03, .025, .008], "Timber.White", 4, ends=False)


# --- More inside ---

@model()
def Oven(m):
    """1.8 meters wide, with its back at -Z."""
    m.box(0, 0, .55, 1.8, .8, 1.1, "Stone.Rock", .95, bevel=.04)
    m.lathe([(.88, .8), (.84, 1.25), (.6, 1.65), (.25, 1.85), (0, 1.88)], "Plaster.White", 12, (.95, .8, .65), z=.55, squash=.62)
    m.box(0, .82, 1.02, .8, .5, .12, "Stone.Rock", .9, bevel=.03)
    m.box(0, .84, 1.07, .54, .36, .04, "Stone.White", .15, bevel=0)
    m.box(0, .86, 1.09, .44, .16, .02, "Glow.White", bevel=0)
    m.box(0, 1.7, .3, .4, 1.0, .36, "Stone.Rock", bevel=.03)
    for i in range(3):
        m.ball((i - 1) * .32 + .02, .86, 1.0 + .06 * (i % 2), .1, "Plaster.White", BREAD, 7, 4, .6)
    m.box(0, .8, .98, 1.7, .05, .34, "Carved.Rock", bevel=.02)


@model()
def Wardrobe(m):
    """1.2 meters wide."""
    m.box(0, .1, 0, 1.14, 1.85, .5, "Planks.Wood", bevel=.02)
    for s in (-1, 1):
        for z in (-.2, .2):
            m.box(s * .5, 0, z, .1, .12, .1, "Timber.Wood", bevel=.02)
        m.box(s * .28, .2, .26, .5, 1.65, .04, "Planks.Accent", bevel=.015)
        m.box(s * .28, .35, .285, .34, .55, .03, "Planks.Accent", .82, bevel=.012)
        m.box(s * .28, 1.05, .285, .34, .65, .03, "Planks.Accent", .82, bevel=.012)
        m.ball(s * .06, 1.0, .3, .03, "Canvas.White", GOLD, 6, 4)
    m.box(0, 1.95, 0, 1.28, .1, .6, "Planks.Wood", bevel=.03)
    m.box(-.2, 2.05, 0, .5, .2, .34, "Planks.Dark", bevel=.02)


# --- What goes on ---

@model(reach=.8)
def Scaffold(m):
    """Stands 0.9 meters before a wall that is at -Z. 3 meters wide and 5 tall."""
    for x in (-1.5, 0, 1.5):
        for z in (.15, 1.05):
            m.tube([(x, -.2, z), (x, 5.0, z)], .05, "Timber.White", 6, (.95, .8, .6))
    for y in (2.1, 4.1):
        for z in (.15, 1.05):
            m.tube([(-1.7, y - .06, z), (1.7, y - .06, z)], .045, "Timber.White", 5, (.95, .8, .6))
        for i in range(3):
            m.box(rnd.uniform(-.05, .05), y, .32 + i * .28, 3.2, .05, .26, "Planks.White", (.95, .82, .62), bevel=0)
    m.tube([(-1.5, .1, 1.08), (1.5, 2.0, 1.08)], .035, "Timber.White", 5, (.9, .75, .55))
    m.tube([(1.5, 2.2, 1.08), (-1.5, 4.0, 1.08)], .035, "Timber.White", 5, (.9, .75, .55))
    for x in (.5, .95):
        m.tube([(x, 0, 1.6), (x, 2.5, 1.12)], .035, "Timber.White", 5)
    for i in range(7):
        m.tube([(.5, .25 + i * .31, 1.555 - i * .059), (.95, .25 + i * .31, 1.555 - i * .059)], .025, "Timber.White", 4)
    m.lathe([(.12, 0), (.16, .26), (.13, .26), (0, .2)], "Planks.Wood", 8, x=-.9, y=2.15, z=.6)


@model()
def Blocks(m):
    """Stones for a building, 1.8 by 1.2 meters."""
    for y, many in ((0, 6), (.38, 4), (.76, 1)):
        for i in range(many):
            x, z = ((i % 3 - 1) * .6, (i // 3 - .5) * .58) if many == 6 else ((i % 2 - .5) * .62, (i // 2 - .5) * .56) if many == 4 else (.1, 0)
            with m.at(x, y, z, yaw=rnd.uniform(-.07, .07)):
                m.box(0, 0, 0, .56, .37, .52, "Carved.Rock", rnd.uniform(.86, 1.05), bevel=.03)


# --- What one sees from afar ---

@model(reach=1.0)
def Spring(m):
    """Rocks around water that glows, 6 meters wide."""
    for k in range(18):
        a = (k + rnd.uniform(-.2, .2)) * TAU / 18
        r = 2.65 + rnd.uniform(-.1, .12)
        s = rnd.uniform(.4, .56)
        with m.at(math.sin(a) * r, -.2, math.cos(a) * r, yaw=a):
            m.lathe([(s, 0), (s * 1.05, .22), (s * .75, .44), (0, .52)], "Stone.Rock", 7, rnd.uniform(.85, 1.05), rough=.08)
    m.lathe([(2.6, .16), (0, .16)], "Water.White", 18, (.7, 1.25, 1.2), lid=False)
    for x, z, h, s in ((0, -.3, 2.3, .8), (-.7, .1, 1.3, .6), (.7, .2, 1.0, .6)):
        m.lathe([(s, -.2), (s * .95, h * .3), (s * .65, h * .7), (s * .3, h * .95), (0, h)], "Stone.Rock", 8, rough=.14, x=x, z=z)
    def fall(u, v):
        return ((u - .5) * (.4 + .5 * v), 2.05 - 1.9 * v, .2 + .75 * math.sqrt(v))
    m.cloth(fall, 2, 6, "Water.White", (.85, 1.3, 1.25), size=(.8, 2))
    for k in range(7):
        a = k * TAU / 7 + .3
        with m.at(math.sin(a) * 1.75, .17, math.cos(a) * 1.75, yaw=a):
            m.lathe([(.26, 0), (0, .01)], "Canvas.White", 8, (.25, .65, .25), lid=False)
            for i in range(6):
                b = i * TAU / 6
                m.tube([(0, .02, 0), (math.sin(b) * .14, .16, math.cos(b) * .14)], [.05, .008], "Gem.White", 4, (1, .6, .85))


@model(reach=1.0)
def Menhir(m):
    """A stone that someone raised long ago, 4 meters tall."""
    m.lathe([(.72, -.4), (.75, .5), (.68, 1.7), (.6, 2.8), (.42, 3.7), (.12, 4.05), (0, 4.05)], "Stone.Rock", 7, squash=.6, rough=.16, smooth=False)
    for i, (x, y) in enumerate(((0, 2.75), (0, 2.2), (0, 1.65))):
        with m.at(x, y, .44 - .03 * i, pitch=-.08):
            r = .15
            if i == 1:
                m.slab([(0, -r), (r, 0), (0, r), (-r, 0)], .1, "Gem.Accent")
            else:
                # Two arrows that point at it
                q = 1 if i else -1
                m.slab([(-r, -.07 * q), (0, .07 * q), (r, -.07 * q), (r, .02 * q), (0, .16 * q), (-r, .02 * q)][::q], .1, "Gem.Accent")


@model(ground=False, dark=.5, reach=1.0)
def Beacon(m):
    """The light on top of a tower, 4 meters wide and 5 tall."""
    m.lathe([(1.5, 0), (1.5, .35), (1.3, .4), (0, .4)], "Plaster.Rock", 8, flat=True, smooth=False)
    m.lathe([(.35, .4), (.9, .9), (1.0, 1.1), (.85, 1.1), (0, .95)], "Iron.White", 12)
    for x, z, s in ((0, 0, 6.5), (.35, .1, 4), (-.35, .05, 4.4), (.05, -.35, 3.8), (0, .35, 4)):
        flame(m, x, .9, z, s)
    for k in range(8):
        a = (k + .5) * TAU / 8
        m.tube([(math.sin(a) * 1.45, .3, math.cos(a) * 1.45), (math.sin(a) * 1.45, 3.4, math.cos(a) * 1.45)], .08, "Canvas.White", 6, GOLD)
    m.lathe([(0, 3.3), (1.75, 3.35), (1.8, 3.5), (1.5, 4.0), (.8, 4.5), (0, 4.7)], "Tiles.Roof", 16)
    m.lathe([(.12, 4.6), (.22, 4.85), (.08, 5.05), (0, 5.6)], "Canvas.White", 8, GOLD, lid=False)


# --- How a place looks ---

@model()
def Pumpkin(m):
    for x, z, r, tint in ((0, 0, .38, ORANGE), (.62, .25, .26, (1, .6, .1)), (-.45, .4, .2, (.95, .75, .3))):
        m.lathe([(0, 0), (r * .7, r * .08), (r, r * .65), (r * .8, r * 1.25), (r * .25, r * 1.42), (0, r * 1.32)], "Plaster.White", 18, tint, x, 0, z, wave=lambda a, h: 1 - .09 * (1 if round(a * 18 / TAU) % 3 == 0 else 0))
        m.tube([(x, r * 1.3, z), (x + .02, r * 1.6, z), (x + .1, r * 1.8, z)], [.05, .035, .03], "Canvas.White", 5, (.4, .6, .2))


@model()
def Snowman(m):
    for y, r in ((.5, .6), (1.3, .43), (1.9, .3)):
        m.ball(0, y, 0, r, "Plaster.White", (1.25, 1.28, 1.35), 14, 8)
    for s in (-1, 1):
        m.ball(s * .1, 1.98, .27, .04, "Iron.White", 1, 6, 4)
        m.tube([(s * .36, 1.4, 0), (s * .75, 1.65, .05), (s * .95, 1.9, .1)], [.03, .025, .01], "Timber.White", 4)
        m.tube([(s * .75, 1.65, .05), (s * .98, 1.68, .1)], [.02, .008], "Timber.White", 4)
    m.tube([(0, 1.88, .27), (0, 1.86, .56)], [.05, .006], "Canvas.White", 6, ORANGE)
    for y in (1.15, 1.35, 1.52):
        m.ball(0, y, .41 - abs(y - 1.3) * .2, .035, "Iron.White", 1, 6, 4)
    m.lathe([(.27, 1.6), (.35, 1.66), (.33, 1.74), (.24, 1.76)], "Canvas.Accent", 12, lid=False)
    m.tube([(.2, 1.68, .25), (.26, 1.3, .42), (.24, 1.12, .45)], [.07, .07, .06], "Canvas.Accent", 5)
    m.lathe([(.36, 2.12), (.36, 2.16), (.23, 2.17), (.22, 2.5), (0, 2.5)], "Planks.Dark", 12)


@model()
def Crystal(m):
    """A bunch of them, 2 meters tall."""
    for k, (lean, r, h) in enumerate(((0, .3, 2.0), (.45, .22, 1.35), (.5, .2, 1.15), (.4, .24, 1.5), (.62, .15, .85), (.7, .14, .7))):
        with m.at(0, -.1, 0, yaw=k * 1.9):
            with m.at(0, 0, .16 if k else 0, pitch=lean):
                m.lathe([(r * .7, 0), (r, h * .7), (0, h)], "Gem.Accent", 6, 1 - .07 * k, smooth=False)
    for k in range(5):
        a = k * TAU / 5
        with m.at(math.sin(a) * .5, -.06, math.cos(a) * .5):
            m.lathe([(.24, 0), (.18, .16), (0, .22)], "Stone.Rock", 6, rough=.06)


# --- Harbors, mines and mills ---

PINK, MINT, CREAM, BONE, WHITE = (1, .45, .7), (.45, .95, .75), (1, .93, .78), (.95, .9, .76), (1.15, 1.15, 1.15)


def hoop(m, r, y, wide, mat="Iron.White", sides=16, tint=1.0, high=.05):
    m.lathe([(r - wide, y - high), (r + wide, y - high), (r + wide, y + high), (r - wide, y + high)], mat, sides, tint, lid=False)


@model(reach=1.0)
def Skiff(m):
    """A boat with a sail that is rolled up, 6 meters long. Its bow is at +Z."""
    def side(s, t):
        z = (t - .5) * 6
        w = 1.05 * (1 - abs(2 * t - .85) ** 2.6 * .55) if t > .42 else 1.05 * (.72 + .28 * t / .42)
        return s * max(.04, w if t < .98 else .05), z
    for s in (-1, 1):
        for row in range(3):
            def plank(u, v, row=row, s=s):
                x, z = side(s, u if s < 0 else 1 - u)
                k = .5 + .5 * (row + 1 - v) / 3
                return (x * k, .1 + (row + 1 - v) * .3 + (abs(z) / 3) ** 2 * .3, z)
            m.cloth(plank, 10, 1, "Planks.Wood" if row < 2 else "Planks.Accent", 1 - .08 * (row % 2), size=(6, .3), thick=.05)
    m.box(0, 0, 0, .95, .16, 4.4, "Planks.Dark", bevel=.02)
    m.box(0, .3, -2.98, 1.4, .95, .1, "Planks.Dark", bevel=.02)
    for z in (-1.6, 0, 1.4):
        m.box(0, .62, z, 1.7, .07, .32, "Planks.Wood", bevel=.02)
    m.tube([(0, .1, .5), (0, 4.6, .5)], [.09, .05], "Timber.Wood", 7)
    m.tube([(-1.5, 3.6, .55), (1.5, 3.9, .55)], .05, "Timber.Wood", 6)
    m.tube([(-1.4, 3.5, .6), (-.7, 3.42, .62), (0, 3.62, .62), (.7, 3.6, .62), (1.4, 3.78, .6)], [.05, .16, .17, .16, .05], "Canvas.White", 7)
    m.tube([(0, 4.5, .5), (0, 1.1, 2.9)], .015, "Canvas.White", 3, (.7, .55, .35))
    m.tube([(0, 4.5, .5), (0, 1.1, -2.9)], .015, "Canvas.White", 3, (.7, .55, .35))


@model(reach=1.0)
def Crane(m):
    """Lifts cargo. 7 meters tall, and its arm reaches toward +Z."""
    m.box(0, -.3, 0, 2.2, .7, 2.2, "Stone.Rock", bevel=.08)
    m.box(0, .3, 0, .5, 5.2, .5, "Timber.Wood", bevel=.05)
    for a in range(4):
        with m.at(yaw=a * TAU / 4):
            m.tube([(0, .4, .95), (0, 2.2, .2)], .1, "Timber.Wood", 5)
    m.tube([(0, 4.6, -1.6), (0, 6.9, 3.8)], [.2, .12], "Timber.Wood", 6)
    m.tube([(0, 3.0, .2), (0, 5.6, 1.2)], .1, "Timber.Wood", 5)
    m.box(0, 4.0, -1.7, 1.0, .8, .8, "Stone.Rock", bevel=.08)
    m.tube([(0, 6.75, 3.7), (0, 2.6, 3.7)], .025, "Canvas.White", 4, (.75, .6, .4))
    m.box(0, 1.8, 3.7, .8, .75, .8, "Planks.Accent", bevel=.03)
    m.tube([(-.4, 2.55, 3.7), (0, 2.85, 3.7), (.4, 2.55, 3.7)], .02, "Canvas.White", 4, (.75, .6, .4))
    with m.at(.45, 1.6, 0, roll=TAU / 4):
        m.lathe([(.5, 0), (.5, .1), (0, .1)], "Planks.Dark", 10)


@model(reach=1.0)
def Headframe(m):
    """What stands above a shaft: four legs with a wheel on top, 6.5 meters tall. The shaft is closed with boards."""
    for x in (-1, 1):
        for z in (-1, 1):
            m.tube([(x * 1.6, -.3, z * 1.6), (x * .55, 5.4, z * .5)], .13, "Timber.Wood", 6)
    for y, w in ((1.7, 1.3), (3.5, .95), (5.3, .6)):
        for s in (-1, 1):
            m.box(0, y, s * w, w * 2 + .4, .16, .14, "Timber.Wood", bevel=.02)
            m.box(s * w, y, 0, .14, .16, w * 2 + .4, "Timber.Wood", bevel=.02)
    with m.at(0, 5.85, 0, roll=TAU / 4):
        m.lathe([(.72, -.09), (.85, -.09), (.78, 0), (.85, .09), (.72, .09)], "Iron.White", 14, lid=False)
        for k in range(5):
            a = k * TAU / 5
            m.tube([(0, 0, 0), (math.sin(a) * .75, 0, math.cos(a) * .75)], .04, "Iron.White", 4)
    m.tube([(-.4, 5.85, 0), (.4, 5.85, 0)], .07, "Iron.White", 6)
    m.tube([(0, 5.8, .78), (0, .5, .5)], .03, "Iron.White", 4)
    m.box(0, -.3, 0, 2.6, .55, 2.6, "Stone.Rock", .85, bevel=.05)
    for i in range(5):
        m.box((i - 2) * .42, .25, 0, .38, .08, 2.1, "Planks.Dark", .85 + .07 * (i % 2), bevel=.01)
    lantern(m, 1.0, 1.65, 1.35)


def lumps(m, r, high, many, mat, tint):
    for i in range(many):
        a, far = rnd.random() * TAU, rnd.random() ** .6
        s = rnd.uniform(.16, .32)
        with m.at(math.sin(a) * far * r, high * (1 - far) * rnd.uniform(.6, 1), math.cos(a) * far * r, yaw=rnd.random() * 6, pitch=rnd.random()):
            m.lathe([(0, -s), (s, -s * .3), (s * .8, s * .5), (0, s * .8)], mat, 5, tint, rough=.03, smooth=False)


@model()
def Minecart(m):
    """Full of ore. Runs along Z, 1.7 meters long."""
    m.box(0, .38, 0, .8, .72, 1.4, "Iron.White", .9, bevel=.03, taper=1.25)
    for y in (.42, 1.0):
        m.box(0, y, 0, .86 + (y - .4) * .33, .09, 1.5 + (y - .4) * .5, "Planks.Wood", bevel=.02)
    for z in (-.45, .45):
        for s in (-1, 1):
            with m.at(s * .42, .2, z, roll=TAU / 4):
                m.lathe([(.2, -.05), (.2, .05), (0, .05)], "Iron.White", 10)
        m.tube([(-.42, .2, z), (.42, .2, z)], .04, "Iron.White", 5)
    with m.at(0, 1.08, 0):
        lumps(m, .42, .25, 9, "Stone.Rock", .8)
        for x, z in ((.1, .2), (-.2, -.3), (.2, -.2)):
            m.lathe([(.12, 0), (.14, .16), (0, .34)], "Gem.Accent", 5, x=x, z=z, smooth=False)


@model()
def Track(m):
    """Three meters of rails, along Z."""
    for i in range(5):
        m.box(0, -.04, (i - 2) * .6, 1.25, .1, .2, "Timber.Dark", .8 + .1 * (i % 2), bevel=.02)
    for s in (-1, 1):
        m.box(s * .42, .05, 0, .07, .09, 3.0, "Iron.White", bevel=.01)


@model()
def Ore(m):
    """A heap of stone with what they look for in it, 3 meters wide."""
    m.lathe([(1.45, -.1), (1.1, .35), (.55, .85), (0, 1.05)], "Stone.Rock", 10, .7, rough=.16, smooth=False)
    lumps(m, 1.5, .95, 26, "Stone.Rock", .85)
    for i in range(7):
        a = i * 2.4
        with m.at(math.sin(a) * .8, .35 + .1 * (i % 3), math.cos(a) * .8, yaw=a, pitch=.7):
            m.lathe([(.12, 0), (.15, .22), (0, .45)], "Gem.Accent", 5, smooth=False)


@model()
def Logs(m):
    """Trunks in a pile along X, 4 meters long."""
    for row, many in enumerate((5, 4, 3)):
        for i in range(many):
            with m.at(rnd.uniform(-.15, .15), .3 + row * .5, (i - (many - 1) / 2) * .6, roll=TAU / 4):
                m.lathe([(.3, -2), (.28, 0), (.29, 2)], "Timber.White", 9, (.9, .72, .55), lid=False)
                for s in (-1, 1):
                    m.lathe([(.27, 0), (0, .01)] if s > 0 else [(0, -.01), (.27, 0)], "Planks.White", 9, (1.15, .92, .62), y=s * 2.0, lid=False)
    for x in (-1.2, 1.2):
        for s in (-1, 1):
            m.box(x, -.3, s * 1.62, .14, 1.4, .14, "Timber.Dark", bevel=.02)


@model()
def Sawbench(m):
    """A table with a round blade that cuts a trunk along X. 4 meters long."""
    for x in (-1.6, 0, 1.6):
        for z in (-.5, .5):
            m.box(x, -.1, z, .16, .95, .16, "Timber.Wood", bevel=.02)
    m.box(0, .82, 0, 4.0, .12, 1.3, "Planks.Wood", bevel=.02)
    with m.at(-.9, 1.2, .35, roll=TAU / 4):
        m.lathe([(.27, -1.4), (.27, 1.4)], "Timber.White", 9, (.9, .72, .55), lid=False)
        m.lathe([(.25, 0), (0, .01)], "Planks.White", 9, (1.15, .92, .62), y=1.4, lid=False)
        m.lathe([(0, -.01), (.25, 0)], "Planks.White", 9, (1.15, .92, .62), y=-1.4, lid=False)
    with m.at(.75, 1.1, .35, pitch=TAU / 4):
        teeth = [((.62 if k % 2 else .72) * math.cos(k * TAU / 40), (.62 if k % 2 else .72) * math.sin(k * TAU / 40)) for k in range(40)]
        with m.at(pitch=-TAU / 4):
            m.slab(teeth, .03, "Iron.White", 1.5)
    for i in range(4):
        m.box(1.35, .94 + i * .07, -.25, 1.2, .06, .3, "Planks.White", (1.1, .9, .65), bevel=0)
    m.lathe([(.7, 0), (.4, .25), (0, .4)], "Straw.White", 9, x=.8, z=1.2)


@model()
def Stump(m):
    m.lathe([(.55, -.2), (.42, .1), (.36, .5)], "Timber.White", 10, (.85, .68, .5), rough=.04, lid=False)
    m.lathe([(.35, 0), (0, .02)], "Planks.White", 10, (1.15, .92, .62), y=.5, lid=False)
    with m.at(.1, .5, 0, roll=-.5):
        m.tube([(0, .05, 0), (0, .85, 0)], .025, "Planks.Dark", 5)
        m.slab([(-.02, .0), (.2, -.03), (.2, .2), (-.02, .16)], .05, "Iron.White", 1.4)


# --- What grows in rows, and who gathers it ---

@model()
def Vines(m):
    """Three meters of grapes on wires, along X."""
    for x in (-1.45, 0, 1.45):
        m.box(x, -.3, 0, .1, 2.1, .1, "Timber.Wood", bevel=.02)
        m.tube([(x + .12, 0, 0), (x + .05, .6, .05), (x + .15, 1.2, 0)], [.06, .05, .03], "Timber.Dark", 5)
    for y in (.8, 1.3, 1.7):
        m.tube([(-1.5, y, 0), (1.5, y, 0)], .012, "Iron.White", 3)
    for i in range(54):
        x, y, s = rnd.uniform(-1.45, 1.45), rnd.uniform(.75, 1.85), rnd.uniform(.14, .22)
        g = rnd.uniform(.75, 1.15)
        with m.at(x, y, rnd.choice((-1, 1)) * rnd.uniform(.05, .22), roll=rnd.random() * 6, pitch=rnd.uniform(-.5, .5)):
            leaf = [(0, -s, 0), (s, 0, .02), (0, s, 0), (-s, 0, .02)]
            m.add(leaf, [([0, 1, 2, 3], [(0, 0), (.2, 0), (.2, .2), (0, .2)]), ([3, 2, 1, 0], [(0, .2), (.2, .2), (.2, 0), (0, 0)])], "Canvas.White", (.28 * g, .62 * g, .16 * g))
    for i in range(9):
        x, z = (i - 4) * .33, (.16 if i % 2 else -.16)
        for k in range(6):
            m.ball(x + (k % 3 - 1) * .05, .95 - (k // 3) * .1 - .02 * (k % 2), z, .055, "Plaster.Accent", 1, 5, 3)


@model(reach=1.0)
def Vat(m):
    """A barrel that lies on its side, 3 meters tall. Its lid is at +Z."""
    with m.at(0, 1.6, 0, pitch=TAU / 4):
        m.lathe([(1.15, -1.7), (1.35, -.9), (1.42, 0), (1.35, .9), (1.15, 1.7), (1.08, 1.7), (1.08, 1.55), (0, 1.55)], "Planks.Wood", 18)
        for y, r in ((-1.5, 1.22), (-.8, 1.38), (.8, 1.38), (1.5, 1.22)):
            hoop(m, r, y, .03, high=.07, sides=18)
    for z in (-1, 1):
        m.box(0, -.2, z, 2.5, .75, .3, "Timber.Dark", bevel=.04)
    m.box(0, 1.5, 1.6, 1.9, .2, .08, "Timber.Dark", bevel=.02)
    m.tube([(0, .75, 1.55), (0, .75, 1.95), (0, .62, 1.98)], .06, "Canvas.White", 6, GOLD)


@model()
def Hive(m):
    """Of straw, on a stand, as people had them once."""
    m.box(0, .45, 0, .95, .08, .95, "Planks.Wood", bevel=.02)
    for x in (-.35, .35):
        for z in (-.35, .35):
            m.box(x, -.1, z, .09, .56, .09, "Timber.Wood", bevel=.01)
    line = []
    for i in range(7):
        r = .42 * math.cos(i / 7 * 1.45)
        line += [(r * .93, i * .12), (r, i * .12 + .03), (r, i * .12 + .09)]
    with m.at(0, .53, 0):
        m.lathe(line + [(0, .86)], "Straw.White", 14, (1.15, 1, .8))
        m.box(0, .04, .39, .2, .1, .08, "Timber.Dark", .35, bevel=.01)
    for i in range(5):
        a = i * 2.1
        m.ball(math.sin(a) * .6, .9 + .15 * (i % 3), math.cos(a) * .6, .035, "Canvas.White", YELLOW if i % 2 else .15, 5, 3)


# --- Fire and iron ---

@model(reach=1.0)
def Furnace(m):
    """Where ore becomes iron. 4 meters wide and 5 tall, with its mouth at +Z."""
    m.lathe([(2.0, -.3), (1.95, .6), (1.6, 2.6), (1.2, 4.0), (1.25, 4.3), (1.0, 4.35), (.9, 3.9), (0, 3.8)], "Stone.Rock", 10, .9, rough=.05)
    for y, r in ((.75, 1.95), (2.2, 1.7), (3.7, 1.32)):
        hoop(m, r, y, .04, high=.09, sides=10)
    m.box(0, 0, 1.6, 1.5, 1.5, .9, "Carved.Rock", .9, bevel=.05)
    m.box(0, .15, 1.98, .9, 1.05, .16, "Iron.White", .4, bevel=.02)
    m.box(0, .2, 2.05, .75, .75, .06, "Glow.White", bevel=0)
    m.lathe([(.92, 4.05), (0, 4.1)], "Glow.White", 10, lid=False)
    for x, s in ((-.25, 3), (.2, 3.6), (0, 4.4)):
        flame(m, x, 3.95, 0, s)
    m.box(0, -.02, 2.9, .45, .12, 1.6, "Glow.White", bevel=0)
    for s in (-1, 1):
        m.box(s * .33, -.1, 2.9, .2, .32, 1.7, "Stone.Rock", .8, bevel=.03)


@model(reach=1.0)
def Smokestack(m):
    """Bricks, 11 meters tall."""
    m.box(0, -.3, 0, 2.2, 2.2, 2.2, "Stone.Rock", .9, bevel=.06)
    m.lathe([(1.0, 1.9), (.72, 9.6), (.9, 9.8), (.95, 10.6), (.7, 10.6), (.65, 10.0), (0, 10.0)], "Tiles.White", 10, (1.1, .75, .65))
    for y in (3.5, 5.5, 7.5):
        hoop(m, 1.0 - (y - 1.9) * .036, y, .05, high=.09, sides=10)
    m.lathe([(.66, 10.05), (0, 10.1)], "Glow.White", 10, lid=False)


# --- Bells, fairs and cages ---

@model(reach=.9)
def Bell(m):
    """A large one in a frame with a roof, 4.5 meters tall."""
    for s in (-1, 1):
        for z in (-.5, .5):
            m.tube([(s * 1.4, -.3, z * 1.6), (s * 1.15, 3.4, z * .5)], .11, "Timber.Wood", 6)
        with m.at(0, 3.85, s * .55, pitch=s * .7):
            m.box(0, -.05, 0, 3.4, .1, 1.45, "Tiles.Roof", bevel=.02, grain=2)
    m.box(0, 3.3, 0, 2.9, .24, .24, "Timber.Wood", bevel=.04)
    m.lathe([(.78, 1.65), (.8, 1.75), (.62, 2.0), (.5, 2.6), (.42, 2.95), (.12, 3.12), (0, 3.15)], "Canvas.White", 16, GOLD, lid=False)
    m.lathe([(0, 3.05), (.4, 2.9), (.6, 2.0), (.76, 1.68)][::-1], "Canvas.White", 16, (.4, .26, .05), lid=False)
    m.tube([(0, 3.1, 0), (0, 1.7, 0)], .04, "Iron.White", 5)
    m.ball(0, 1.6, 0, .13, "Iron.White", 1, 8, 5)
    m.tube([(0, 1.5, 0), (0, .7, 0)], .02, "Canvas.White", 4, (.75, .6, .4))


@model(reach=1.4)
def Carousel(m):
    """With horses, 7 meters wide."""
    m.lathe([(3.5, -.3), (3.5, .25), (3.35, .32), (0, .32)], "Planks.Accent", 16)
    m.lathe([(.7, .3), (.65, 3.4)], "Plaster.White", 12, CREAM, lid=False)
    for k in range(8):
        a = (k + .5) * TAU / 8
        m.box(math.sin(a) * .7, 1.0, math.cos(a) * .7, .3, 1.5, .06, "Canvas.White", GOLD, bevel=.02)
    for k in range(16):
        a, b = k * TAU / 16, (k + 1) * TAU / 16
        c = "Canvas.Accent" if k % 2 else "Canvas.White"
        ring = lambda q, r, y: (math.sin(q) * r, y, math.cos(q) * r)
        m.add([ring(a, 3.7, 3.4), ring(b, 3.7, 3.4), (0, 5.2, 0)], [([0, 1, 2], [(0, 0), (1.4, 0), (.7, 4)])], c)
        m.add([ring(a, 3.7, 3.4), ring(b, 3.7, 3.4), ring((a + b) / 2, 3.72, 2.95)], [([2, 1, 0], [(.7, 0), (1.4, .5), (0, .5)])], c)
        m.add([ring(b, 3.6, 3.38), ring(a, 3.6, 3.38), (0, 3.38, 0)], [([0, 1, 2], [(0, 0), (1.4, 0), (.7, 4)])], "Canvas.White", .8)
        m.ball(math.sin(a) * 3.7, 3.42, math.cos(a) * 3.7, .1, "Glow.White", 1, 6, 4)
    m.lathe([(.15, 5.1), (.28, 5.35), (.1, 5.6), (0, 6.2)], "Canvas.White", 8, GOLD, lid=False)
    colors = (WHITE, PINK, MINT, YELLOW, WHITE, (.5, .7, 1), ORANGE, VIOLET)
    for k in range(8):
        a, up = k * TAU / 8, .25 * (k % 2)
        with m.at(math.sin(a) * 2.6, .75 + up, math.cos(a) * 2.6, yaw=a + TAU / 4):
            m.tube([(0, -.45 - up, 0), (0, 2.65 - up, 0)], .035, "Canvas.White", 6, GOLD)
            m.tube([(0, .42, -.5), (0, .4, 0), (0, .46, .42)], [.17, .2, .16], "Plaster.White", 7, colors[k])
            m.tube([(0, .5, .38), (0, .85, .6), (0, .8, .85)], [.13, .11, .07], "Plaster.White", 6, colors[k])
            m.tube([(0, .62, .38), (0, .98, .52)], [.05, .04], "Canvas.Accent", 4)
            m.box(0, .56, -.02, .4, .08, .4, "Canvas.Accent", bevel=.02)
            for x in (-.1, .1):
                m.tube([(x, .35, .35), (x, .05, .55), (x, -.15, .4)], [.06, .045, .04], "Plaster.White", 5, colors[k])
                m.tube([(x, .35, -.42), (x, .05, -.6), (x, -.15, -.45)], [.07, .045, .04], "Plaster.White", 5, colors[k])
            m.tube([(0, .5, -.5), (0, .3, -.75)], [.06, .02], "Canvas.Accent", 4)


@model(reach=1.4)
def Wheel(m):
    """A wheel that people ride in, 11 meters tall. Its axle runs along Z."""
    for z in (-.95, .95):
        for s in (-1, 1):
            m.tube([(s * 2.6, -.3, z * 1.3), (0, 5.8, z)], .13, "Timber.Accent", 6)
        m.box(0, 2.0, z * 1.2, 3.5, .14, .14, "Timber.Wood", bevel=.02)
        with m.at(0, 5.8, z * .7):
            rim = [(math.sin(k * TAU / 24) * 4.3, math.cos(k * TAU / 24) * 4.3, 0) for k in range(25)]
            m.tube(rim, .08, "Canvas.Accent", 5, ends=False)
            m.tube([(x * .5, y * .5, 0) for x, y, _ in rim], .05, "Canvas.White", 4, ends=False)
            for k in range(8):
                a = k * TAU / 8
                m.tube([(0, 0, 0), (math.sin(a) * 4.3, math.cos(a) * 4.3, 0)], .05, "Timber.Wood", 4)
            for k in range(24):
                a = k * TAU / 24
                m.ball(math.sin(a) * 4.42, math.cos(a) * 4.42, 0, .08, "Glow.White", 1, 5, 3)
    m.tube([(0, 5.8, -1.2), (0, 5.8, 1.2)], .22, "Iron.White", 8)
    for k, c in enumerate((RED, YELLOW, BLUE, MINT, PINK, ORANGE, VIOLET, GREEN)):
        a = k * TAU / 8
        x, y = math.sin(a) * 4.3, 5.8 + math.cos(a) * 4.3
        m.tube([(x, y, -.65), (x, y, .65)], .04, "Iron.White", 5)
        m.box(x, y - 1.15, 0, 1.0, .5, .9, "Planks.White", c, bevel=.05)
        for s in (-1, 1):
            m.tube([(x + s * .45, y - .7, 0), (x, y, 0)], .025, "Iron.White", 4)


@model(reach=.9)
def Cage(m):
    """3 meters wide and deep, closed all around."""
    m.box(0, -.2, 0, 3.0, .4, 3.0, "Planks.Dark", bevel=.04)
    m.box(0, 2.4, 0, 3.1, .16, 3.1, "Planks.Accent", bevel=.04)
    for s in (-1, 1):
        for q in (-1, 1):
            m.box(s * 1.42, .2, q * 1.42, .16, 2.2, .16, "Iron.White", bevel=.02)
        for i in range(8):
            x = (i - 3.5) * .33
            m.tube([(x, .2, s * 1.42), (x, 2.4, s * 1.42)], .03, "Iron.White", 5, 1.3, ends=False)
            m.tube([(s * 1.42, .2, x), (s * 1.42, 2.4, x)], .03, "Iron.White", 5, 1.3, ends=False)
    for i in range(6):
        a = i * 1.1
        m.lathe([(.35, 0), (0, .12)], "Straw.White", 6, x=math.sin(a) * .8, y=.2, z=math.cos(a) * .8, lid=False)


# --- Places to defend ---

@model(reach=1.0)
def Watchtower(m):
    """Of wood, 7 meters tall. Nobody gets up there."""
    for x in (-1, 1):
        for z in (-1, 1):
            m.tube([(x * 1.5, -.3, z * 1.5), (x * 1.05, 6.3, z * 1.05)], .13, "Timber.Wood", 6)
    for s in (-1, 1):
        m.tube([(-1.4, .6, s * 1.45), (1.15, 3.8, s * 1.2)], .07, "Timber.Wood", 5)
        m.tube([(s * 1.45, .6, 1.4), (s * 1.2, 3.8, -1.15)], .07, "Timber.Wood", 5)
        m.box(0, 4.15, s * 1.25, 2.9, .75, .08, "Planks.Wood", bevel=.02)
        m.box(s * 1.25, 4.15, 0, .08, .75, 2.5, "Planks.Wood", bevel=.02)
        with m.at(0, 6.75, s * .8, pitch=s * .55):
            m.box(0, -.05, 0, 3.5, .1, 2.0, "Tiles.Roof", bevel=.02, grain=2)
    m.box(0, 3.95, 0, 2.9, .18, 2.9, "Planks.Dark", bevel=.03)
    m.tube([(0, 7.2, 0), (0, 8.6, 0)], .04, "Timber.Wood", 5)
    m.slab([(.05, 8.0), (1.0, 8.25), (.05, 8.5)], .03, "Canvas.Accent")
    lantern(m, 0, 6.3, 0)


@model()
def Palisade(m):
    """Two meters of pointed trunks, along X."""
    for i in range(6):
        h = 3.1 + rnd.uniform(-.2, .2)
        m.lathe([(.18, -.4), (.17, h - .4), (0, h)], "Timber.Wood", 7, rnd.uniform(.82, 1.1), x=(i - 2.5) * .335)
    for y in (.9, 2.1):
        m.box(0, y, -.2, 2.02, .14, .1, "Timber.Dark", bevel=.02)


@model(reach=.9)
def Catapult(m):
    """4 meters long, and throws toward +Z."""
    for s in (-1, 1):
        m.box(s * .8, .45, 0, .2, .25, 3.6, "Timber.Wood", bevel=.03)
        for z in (-1.2, 1.2):
            with m.at(s * 1.05, .5, z, roll=TAU / 4):
                m.lathe([(.5, -.08), (.5, .08), (0, .08)], "Planks.Dark", 12)
                m.lathe([(0, -.1), (.5, -.08)], "Planks.Dark", 12, lid=False)
                hoop(m, .5, 0, .03, sides=12, high=.09)
        m.tube([(s * .75, .6, .3), (s * .7, 2.2, .5)], .1, "Timber.Wood", 6)
        m.tube([(s * .75, .6, 1.5), (s * .7, 2.1, .55)], .07, "Timber.Wood", 5)
    for z in (-1.6, 1.6):
        m.box(0, .45, z, 1.8, .2, .2, "Timber.Wood", bevel=.03)
    m.tube([(-.85, 2.2, .5), (.85, 2.2, .5)], .12, "Timber.Dark", 7)
    m.tube([(-.75, .75, .1), (.75, .75, .1)], .16, "Canvas.White", 8, (.75, .6, .4))
    m.tube([(0, .75, .1), (0, 1.6, -1.9)], [.11, .07], "Timber.Wood", 6)
    m.lathe([(.1, 0), (.38, .12), (.42, .3), (.36, .3), (0, .12)], "Iron.White", 10, x=0, y=1.55, z=-2.0)
    m.ball(0, 1.95, -2.0, .27, "Stone.Rock", 1, 8, 5)


@model()
def Swords(m):
    """What is left after a fight: blades and a shield in the ground."""
    for x, z, a, b in ((0, 0, .2, .15), (.7, .3, -.3, .2), (-.6, .4, .35, -.2)):
        with m.at(x, 0, z, roll=a, pitch=b):
            m.box(0, -.1, 0, .09, .95, .025, "Iron.White", 1.6, bevel=.01)
            m.box(0, .85, 0, .34, .06, .07, "Canvas.White", GOLD, bevel=.01)
            m.tube([(0, .9, 0), (0, 1.12, 0)], .03, "Planks.Dark", 6)
            m.ball(0, 1.15, 0, .045, "Canvas.White", GOLD, 6, 4)
    with m.at(.1, .22, .65, pitch=-1.1, yaw=.4):
        m.lathe([(.42, 0), (.4, .05), (.12, .1), (.1, .15), (0, .17)], "Planks.Accent", 14)
    m.tube([(-1.0, -.1, -.3), (-.7, 1.9, -.5)], .03, "Planks.Wood", 5)
    m.slab([(-.72, 1.25), (-.1, 1.1), (-.25, 1.4), (-.05, 1.65), (-.7, 1.85)], .02, "Canvas.Accent", z=-.48)


# --- Guns ---

BRONZE = (1, .62, .28)


@model()
def GunMount(m):
    """Carries a barrel that turns around (0, 1.35, 0), and itself turns on the ground. Looks toward +Z."""
    m.lathe([(.98, 0), (.98, .1), (.9, .16), (0, .16)], "Iron.White", 20, .9)
    for s in (-1, 1):
        # Cheeks that step down toward the back
        with m.at(s * .42, 0, 0, yaw=TAU / 4):
            m.slab([(-.62, .34), (1.25, .3), (1.25, .52), (.9, .58), (.9, .78), (.5, .84), (.5, 1.08), (.24, 1.3), (-.3, 1.3), (-.62, 1.0)], .17, "Timber.Wood")
        for z in (-.88, .4):
            with m.at(s * .66, .36, z, roll=TAU / 4):
                m.lathe([(0, -.09), (.27, -.09), (.3, -.05), (.3, .05), (.27, .09), (0, .09)], "Planks.Dark", 14)
                m.lathe([(.07, -.13), (.07, .13), (0, .13)], "Iron.White", 8)
        m.box(s * .42, 1.27, -.02, .22, .09, .5, "Iron.White", bevel=.02)
        for y, z in ((.5, .4), (.7, .1), (.5, -.5), (.95, 0)):
            m.ball(s * .52, y, z, .035, "Iron.White", 1.5, 6, 4)
        hoop = [(s * .53, .5, -1.1), (s * .66, .42, -1.2), (s * .66, .3, -1.12), (s * .53, .3, -1.02)]
        m.tube(hoop, .025, "Iron.White", 5)
    for z in (-.88, .4):
        m.box(0, .28, z, 1.3, .16, .16, "Timber.Dark", bevel=.02)
    m.box(0, .5, -.62, .7, .14, .7, "Planks.Wood", bevel=.02)
    # What the back of the barrel lies on
    m.box(0, .64, -.55, .3, .34, .24, "Timber.Dark", bevel=.03, taper=.7)


@model(ground=False)
def GunBarrel(m):
    """Bronze, along +Z. Turns around the origin, and ends at 1.8."""
    with m.at(pitch=TAU / 4):
        m.lathe([(0, -1.05), (.1, -1.04), (.13, -.97), (.08, -.9), (.16, -.86), (.29, -.8), (.32, -.72), (.32, -.62), (.28, -.6), (.28, -.2), (.31, -.18), (.31, -.08), (.26, -.05), (.25, .5), (.28, .53), (.28, .6),
                 (.23, .63), (.2, 1.45), (.23, 1.5), (.28, 1.62), (.3, 1.74), (.27, 1.8), (.17, 1.8), (.15, 1.35), (0, 1.35)], "Iron.White", 18, BRONZE)
        for y in (-.67, .565, 1.66):
            m.lathe([(.29, y - .035), (.335, y - .03), (.335, y + .03), (.29, y + .035)], "Iron.White", 18, GOLD, lid=False)
        m.lathe([(.152, 1.79), (0, 1.79)], "Iron.White", 12, .1)
    m.tube([(-.55, 0, 0), (.55, 0, 0)], .1, "Iron.White", 10, BRONZE)
    # Handles, and where it is lit
    for s in (-1, 1):
        m.tube([(s * .1, .24, .1), (s * .12, .37, .16), (s * .12, .37, .34), (s * .1, .24, .4)], .032, "Iron.White", 6, BRONZE)
    m.box(0, .29, -.66, .1, .06, .12, "Iron.White", GOLD, bevel=.01)
    m.tube([(0, .33, -.66), (.02, .43, -.68)], .012, "Canvas.White", 4, (.9, .8, .6))


@model()
def BolterMount(m):
    """What a ballista turns on: three legs and a post. Its arm turns around (0, 1.35, 0)."""
    m.lathe([(.95, 0), (.95, .08), (.88, .13), (0, .13)], "Timber.Dark", 20)
    m.lathe([(.2, .1), (.17, .3), (.15, .95), (.2, 1.0), (.2, 1.1), (0, 1.1)], "Timber.Wood", 10)
    for k in range(4):
        a = k * TAU / 4 + TAU / 8
        m.tube([(math.sin(a) * .82, .1, math.cos(a) * .82), (math.sin(a) * .12, .82, math.cos(a) * .12)], [.085, .065], "Timber.Wood", 6)
        m.ball(math.sin(a) * .8, .15, math.cos(a) * .8, .11, "Iron.White", 1, 8, 4)
    for y in (.32, .9):
        m.lathe([(.17, y - .04), (.215, y - .03), (.215, y + .03), (.17, y + .04)], "Iron.White", 10, lid=False)
    for s in (-1, 1):
        m.box(s * .24, 1.0, 0, .08, .5, .34, "Iron.White", bevel=.02)


@model(ground=False)
def BolterArm(m):
    """A bow as wide as a door is high, with a bolt on it. Along +Z, and turns around the origin."""
    m.box(0, -.13, .15, .3, .2, 2.6, "Timber.Wood", bevel=.03)
    m.box(0, .07, .2, .1, .035, 2.4, "Iron.White", bevel=.005)
    # The frame with its twisted ropes
    for y in (-.32, .3):
        m.box(0, y, 1.05, 1.25, .1, .36, "Timber.Dark", bevel=.02)
    for s in (-1, 1):
        m.box(s * .56, -.24, 1.05, .1, .56, .34, "Timber.Dark", bevel=.02)
        m.box(s * .2, -.24, 1.05, .07, .56, .34, "Timber.Dark", bevel=.02)
        m.lathe([(.11, -.24), (.085, 0), (.11, .3)], "Canvas.White", 10, (.85, .7, .45), s * .38, .02, 1.05, wave=None)
        for y in (-.34, .4):
            m.lathe([(.15, y), (.15, y + .05), (0, y + .05)], "Iron.White", 10, GOLD, s * .38, 0, 1.05)
        # Bent back, because it is drawn
        arm = [(s * .4, .04, 1.08), (s * .85, .04, 1.0), (s * 1.18, .04, .72), (s * 1.36, .04, .38)]
        m.tube(arm, [.085, .075, .06, .04], "Timber.Wood", 7)
        m.lathe([(.05, -.05), (.06, 0), (.05, .05)], "Iron.White", 7, GOLD, s * 1.36, .04, .38)
        m.tube([(s * 1.36, .06, .38), (0, .12, -.62)], .018, "Canvas.White", 4, (.95, .9, .75))
        # A crank with two handles at the back
        m.tube([(s * .15, -.02, -.95), (s * .42, -.02, -.95)], .05, "Iron.White", 7)
        for k in range(4):
            a = k * TAU / 4
            m.tube([(s * .4, -.02, -.95), (s * .4, -.02 + math.sin(a) * .28, -.95 + math.cos(a) * .28)], .025, "Timber.Dark", 5)
    # The bolt
    m.tube([(0, .14, -.62), (0, .14, 1.62)], .04, "Planks.Wood", 7)
    with m.at(0, .14, 1.6, pitch=TAU / 4):
        m.lathe([(.05, 0), (.105, .06), (.03, .3), (0, .36)], "Iron.White", 6, 1.7)
    for k in range(3):
        with m.at(0, .14, -.4, roll=k * TAU / 3):
            m.box(0, .03, 0, .012, .13, .34, "Canvas.Accent", bevel=0)


@model(reach=.4)
def Shot(m):
    """A pile of cannonballs in a frame."""
    r = .125
    for s in (-1, 1):
        m.box(s * .4, 0, 0, .06, .09, .86, "Timber.Dark", bevel=.01)
        m.box(0, 0, s * .4, .86, .09, .06, "Timber.Dark", bevel=.01)
    for layer in range(3):
        n = 3 - layer
        for i in range(n):
            for k in range(n):
                m.ball((i - (n - 1) / 2) * r * 2, r + layer * r * 1.42, (k - (n - 1) / 2) * r * 2, r, "Iron.White", (.62, .64, .7), 10, 7)


@model(reach=.4)
def Quiver(m):
    """A stand full of bolts for a ballista."""
    m.lathe([(.27, 0), (.3, .05), (.25, .3), (.28, .62), (.31, .66), (.26, .66), (.22, .3), (0, .1)], "Planks.Wood", 12)
    for y in (.16, .55):
        m.lathe([(.27, y - .03), (.3, y - .02), (.3, y + .02), (.27, y + .03)], "Iron.White", 12, lid=False)
    for k in range(7):
        a, far = k * TAU / 6, 0 if k == 6 else .15
        x, z = math.sin(a) * far, math.cos(a) * far
        top = 1.5 + .14 * ((k * 5) % 3)
        m.tube([(x * .6, .1, z * .6), (x * 1.5, top, z * 1.5)], .03, "Planks.Wood", 5)
        with m.at(x * 1.5, top - .02, z * 1.5):
            m.lathe([(.035, 0), (.075, .05), (.02, .22), (0, .26)], "Iron.White", 5, 1.7)


@model(reach=.5)
def Gabion(m):
    """A basket as high as a man, full of earth. Guns stand behind these."""
    n = 18
    for k in range(n):
        a = k * TAU / n
        m.tube([(math.sin(a) * .52, 0, math.cos(a) * .52), (math.sin(a) * .5, 1.5 + .1 * rnd.random(), math.cos(a) * .5)], .03, "Timber.Wood", 4)
    for i in range(15):
        y = .05 + i * .1
        m.lathe([(.5, y - .045), (.545 + .02 * (i % 2), y), (.5, y + .045)], "Straw.White", 18, (.75, .55, .35) if i % 2 else (.62, .43, .27), lid=False)
    m.lathe([(.5, 1.4), (.35, 1.5), (0, 1.56)], "Soil.White", 14, rough=.03)


# --- Strange homes ---

@model(ground=False, dark=.45, reach=1.2)
def Cap(m):
    """Of a mushroom that someone lives in, as wide as Spire and half as tall."""
    m.lathe([(2.4, .5), (4.4, .1), (5.0, .3), (5.1, .8), (4.7, 2.0), (3.6, 3.3), (2.0, 4.2), (0, 4.5)], "Plaster.Accent", 20)
    for k in range(26):
        a = k * TAU / 26
        m.tube([(math.sin(a) * 2.5, .42, math.cos(a) * 2.5), (math.sin(a) * 4.5, .12, math.cos(a) * 4.5)], .05, "Plaster.White", 3, CREAM, ends=False)
    for k in range(13):
        t = .25 + .6 * ((k * 5) % 13) / 13
        a, r, y = k * 2.4, 5.0 * math.sin(t * 1.5), .5 + 4.0 * math.cos(t * 1.5) ** .8
        m.ball(math.sin(a) * r, y, math.cos(a) * r, rnd.uniform(.4, .75), "Plaster.White", CREAM, 9, 5, .55)


@model()
def Toadstool(m):
    """A few of them, up to 1.6 meters tall."""
    for x, z, s in ((0, 0, 1), (.75, .3, .6), (-.5, .6, .45)):
        with m.at(x, 0, z, size=s):
            m.lathe([(.22, -.1), (.16, .4), (.15, 1.0)], "Plaster.White", 9, CREAM, lid=False)
            m.lathe([(.14, .95), (.68, .85), (.75, .95), (.6, 1.3), (.3, 1.55), (0, 1.62)], "Plaster.Accent", 14)
            for k in range(6):
                a = k * TAU / 6 + .3
                m.ball(math.sin(a) * .53, 1.28, math.cos(a) * .53, .1, "Plaster.White", CREAM, 6, 4, .7)
            m.ball(0, 1.58, 0, .13, "Plaster.White", CREAM, 6, 4, .6)


@model(ground=False, dark=.45, reach=1.2)
def IceDome(m):
    """Of blocks of snow, as wide as Spire and half as tall."""
    line = [(4.05 * math.cos(i / 7 * 1.5), 4.6 * math.sin(i / 7 * 1.5)) for i in range(8)]
    m.lathe(line + [(0, 4.65)], "Plaster.White", 16, (1.12, 1.18, 1.25))
    for i, (r, y) in enumerate(line[:-1]):
        n, h = line[i + 1]
        m.tube([(math.sin(k * TAU / 16) * (r + .01), y, math.cos(k * TAU / 16) * (r + .01)) for k in range(17)], .05, "Plaster.White", 4, (.62, .78, 1), ends=False)
        for k in range(8):
            a = (k + .5 * (i % 2)) * TAU / 8 + .2
            m.tube([(math.sin(a) * (r + .02), y, math.cos(a) * (r + .02)), (math.sin(a) * (n + .02), h, math.cos(a) * (n + .02))], .045, "Plaster.White", 4, (.62, .78, 1), ends=False)


# --- Bones ---

@model(reach=1.2)
def Ribs(m):
    """A pair of ribs with the bone they grow from, 6 meters tall and 7 wide. One can walk through along Z."""
    for s in (-1, 1):
        m.tube([(s * .2, 5.6, 0), (s * 1.6, 5.9, .1), (s * 2.9, 4.9, .2), (s * 3.45, 3.0, .15), (s * 3.2, 1.2, 0), (s * 2.7, -.4, -.1)], [.34, .36, .33, .28, .22, .16], "Plaster.White", 8, BONE)
    m.lathe([(.4, -.55), (.55, -.35), (.38, 0), (.55, .35), (.4, .55)], "Plaster.White", 8, BONE, y=5.7, lid=True)
    m.tube([(0, 5.7, -1.3), (0, 5.75, 0), (0, 5.7, 1.3)], [.3, .42, .3], "Plaster.White", 8, BONE)
    m.tube([(0, 5.9, 0), (0, 6.9, -.3)], [.25, .08], "Plaster.White", 6, BONE)


@model(reach=1.2)
def Skull(m):
    """Of something that was as large as a house. 5 meters long, and looks toward +Z."""
    m.lathe([(0, 0), (1.3, .15), (1.75, 1.1), (1.6, 2.2), (.9, 2.95), (0, 3.1)], "Plaster.White", 12, BONE, z=-1.2)
    m.tube([(0, 1.5, -.6), (0, 1.35, 1.0), (0, 1.0, 2.6), (0, .8, 3.0)], [1.35, 1.1, .85, .5], "Plaster.White", 10, BONE)
    m.tube([(0, .3, -1.0), (0, .22, 1.0), (0, .25, 2.7)], [.9, .75, .5], "Plaster.White", 9, (.85, .8, .66))
    for s in (-1, 1):
        # Hollow eyes, dark as they are deep, below a heavy brow
        m.ball(s * 1.08, 1.9, .2, .52, "Iron.White", .03, 14, 8)
        m.tube([(s * 1.42, 1.75, -.45), (s * 1.42, 2.35, -.1), (s * 1.24, 2.45, .45), (s * .95, 2.1, .85)], [.16, .26, .24, .1], "Plaster.White", 8, BONE)
        m.ball(s * .33, 1.42, 2.85, .16, "Iron.White", .03, 9, 5)
        m.tube([(s * 1.1, 2.6, -1.4), (s * 1.9, 3.5, -2.2), (s * 1.8, 4.6, -3.2)], [.36, .25, .04], "Plaster.White", 8, (.75, .65, .5))
        for i in range(6):
            z = .7 + i * .38
            with m.at(s * (.95 - i * .1), .95 - i * .03, z, pitch=math.pi):
                m.lathe([(.12, 0), (.1, .2), (0, .5)], "Plaster.White", 6, WHITE)


@model()
def Bone(m):
    """One on the ground, along X, 3 meters long."""
    m.tube([(-1.2, .22, 0), (0, .28, .08), (1.2, .22, 0)], [.17, .13, .17], "Plaster.White", 8, BONE)
    for s in (-1, 1):
        for z in (-.17, .17):
            m.ball(s * 1.35, .22, z, .24, "Plaster.White", BONE, 8, 5)


# --- For giants and children ---

@model()
def Mug(m):
    """As it is, it holds as much as a pond: 2 meters tall."""
    m.lathe([(.8, 0), (.85, .1), (.85, 2.0), (.72, 2.0), (.72, 1.7)], "Plaster.Accent", 18, lid=False)
    m.lathe([(.73, 1.72), (0, 1.74)], "Water.White", 18, (1.1, .75, .3), lid=False)
    m.tube([(.82, 1.6, 0), (1.35, 1.55, 0), (1.45, 1.0, 0), (1.3, .5, 0), (.82, .45, 0)], .13, "Plaster.Accent", 8)
    for y in (.3, 1.8):
        hoop(m, .86, y, .02, "Plaster.White", 18, WHITE, .06)


@model()
def Book(m):
    """Lies on its back, 2 by 3 meters."""
    m.box(0, 0, 0, 2.0, .08, 2.9, "Planks.Accent", bevel=.02)
    m.box(.04, .08, 0, 1.84, .42, 2.7, "Canvas.White", (1.05, 1, .85), bevel=.01)
    m.box(0, .5, 0, 2.0, .08, 2.9, "Planks.Accent", bevel=.02)
    m.box(-.98, 0, 0, .1, .58, 2.9, "Planks.Accent", .8, bevel=.03)
    m.box(0, .575, 0, 1.2, .02, .16, "Canvas.White", GOLD, bevel=0)
    m.box(0, .575, .5, .8, .02, .1, "Canvas.White", GOLD, bevel=0)
    for z in (-1.35, 1.35):
        m.box(.88, .57, z, .25, .03, .22, "Canvas.White", GOLD, bevel=0)


@model()
def Candle(m):
    """As thick as a tree, 3 meters tall."""
    m.lathe([(.95, 0), (1.05, .15), (.95, .18), (.5, .12), (.5, .3), (0, .3)], "Canvas.White", 16, GOLD)
    m.lathe([(.4, .2), (.38, 2.2), (.32, 2.3), (0, 2.22)], "Plaster.White", 14, CREAM)
    for k in range(6):
        a, d = k * 1.1, rnd.uniform(.4, 1.1)
        m.tube([(math.sin(a) * .36, 2.28, math.cos(a) * .36), (math.sin(a) * .41, 2.28 - d, math.cos(a) * .41)], [.06, .08], "Plaster.White", 5, CREAM)
    m.tube([(0, 2.2, 0), (0, 2.45, 0)], .025, "Iron.White", 4)
    flame(m, 0, 2.4, 0, 2.6)


def piece(m, line, sides=20):
    """What all chessmen stand on, and what they are above it."""
    m.lathe([(.62, 0), (.64, .12), (.55, .2), (.56, .28), (.42, .38)] + line, "Plaster.Rock", sides)


@model()
def Pawn(m):
    piece(m, [(.24, .7), (.2, 1.0), (.34, 1.08), (.34, 1.14), (.18, 1.18), (.29, 1.3), (.32, 1.46), (.24, 1.66), (0, 1.75)])


@model()
def Rook(m):
    piece(m, [(.33, .7), (.3, 1.4), (.45, 1.5), (.46, 1.75), (.34, 1.75), (.34, 1.68), (0, 1.68)])
    for k in range(6):
        with m.at(yaw=k * TAU / 6):
            m.box(0, 1.72, .4, .24, .2, .13, "Plaster.Rock", bevel=.02)


@model()
def Knight(m):
    piece(m, [(.36, .6), (.3, .75), (0, .75)])
    m.slab([(-.32, .7), (.3, .7), (.24, 1.05), (.1, 1.25), (.32, 1.2), (.55, 1.28), (.6, 1.45), (.45, 1.62), (.2, 1.85), (.1, 2.1), (-.02, 1.92), (-.25, 1.75), (-.4, 1.4), (-.42, 1.0)], .34, "Plaster.Rock")
    for s in (-1, 1):
        m.ball(.2, 1.62, s * .17, .05, "Iron.White", 1, 6, 4)


@model()
def Bishop(m):
    piece(m, [(.24, .8), (.19, 1.35), (.36, 1.42), (.36, 1.5), (.18, 1.54), (.3, 1.75), (.27, 2.0), (.08, 2.25), (.11, 2.32), (0, 2.42)])


@model()
def Queen(m):
    piece(m, [(.27, .9), (.21, 1.6), (.4, 1.68), (.4, 1.76), (.2, 1.82), (.27, 2.1), (.42, 2.4), (.3, 2.36), (0, 2.4)])
    for k in range(8):
        a = k * TAU / 8
        m.ball(math.sin(a) * .38, 2.44, math.cos(a) * .38, .07, "Canvas.White", GOLD, 6, 4)
    m.ball(0, 2.5, 0, .13, "Canvas.White", GOLD, 8, 5)


@model()
def King(m):
    piece(m, [(.29, .95), (.23, 1.75), (.43, 1.84), (.43, 1.92), (.22, 1.98), (.3, 2.3), (.4, 2.6), (.3, 2.66), (0, 2.74)])
    m.box(0, 2.7, 0, .1, .42, .08, "Canvas.White", GOLD, bevel=.01)
    m.box(0, 2.86, 0, .32, .1, .08, "Canvas.White", GOLD, bevel=.01)


@model()
def Block(m):
    """A child's, with a sign on each side. One meter in each direction."""
    m.box(0, 0, 0, .96, .96, .96, "Planks.White", (1.1, .95, .7), bevel=.05)
    signs = [[(-.2, -.2), (.2, -.2), (0, .22)], [(math.cos(i * TAU / 12) * .23, math.sin(i * TAU / 12) * .23) for i in range(12)], [(-.2, -.2), (.2, -.2), (.2, .2), (-.2, .2)],
             [(math.cos(i * TAU / 10 + TAU / 4) * (.1 if i % 2 else .26), math.sin(i * TAU / 10 + TAU / 4) * (.1 if i % 2 else .26)) for i in range(10)]]
    for k in range(4):
        with m.at(0, .48, 0, yaw=k * TAU / 4):
            for i, (x, y, w, h) in enumerate(((0, .4, .9, .1), (0, -.4, .9, .1), (.4, 0, .1, .7), (-.4, 0, .1, .7))):
                m.box(x, y - h / 2, .475, w, h, .04, "Planks.Accent", bevel=.01)
            m.slab(signs[k], .04, "Planks.Accent", z=.49)


@model()
def Ball(m):
    """One meter wide, in stripes."""
    rows = 8
    for k in range(6):
        tint = (RED, WHITE, BLUE, WHITE, YELLOW, WHITE)[k]
        points, faces = [], []
        for i in range(rows + 1):
            t = math.pi * i / rows
            for q in range(3):
                a = (k + q / 2) * TAU / 6
                points.append((math.sin(a) * math.sin(t) * .5, .5 - math.cos(t) * .5, math.cos(a) * math.sin(t) * .5))
        for i in range(rows):
            for q in range(2):
                n = i * 3 + q
                faces.append(([n, n + 1, n + 4, n + 3], [(q * .25, i * .2), (q * .25 + .25, i * .2), (q * .25 + .25, i * .2 + .2), (q * .25, i * .2 + .2)]))
        m.add(points, faces, "Plaster.White", tint)


@model()
def Duck(m):
    """On wheels, with a string to pull it. 1.6 meters long, and looks toward +Z."""
    m.box(0, .22, 0, .7, .1, 1.3, "Planks.Accent", bevel=.02)
    for s in (-1, 1):
        for z in (-.42, .42):
            with m.at(s * .4, .2, z, roll=TAU / 4):
                m.lathe([(0, -.05), (.2, -.05), (.2, .05), (0, .05)], "Planks.White", 12, RED, lid=False)
    m.tube([(0, .75, -.75), (0, .66, -.35), (0, .65, .15), (0, .72, .5)], [.08, .36, .42, .2], "Plaster.White", 10, YELLOW)
    m.ball(0, 1.22, .42, .32, "Plaster.White", YELLOW, 10, 7)
    m.tube([(0, 1.18, .66), (0, 1.14, .95)], [.14, .05], "Plaster.White", 7, ORANGE)
    for s in (-1, 1):
        m.ball(s * .2, 1.3, .64, .05, "Iron.White", 1, 6, 4)
        m.ball(s * .38, .74, -.05, .22, "Plaster.White", (1, .68, .08), 7, 5, .8)


# --- A ship that fell ---

@model(reach=1.2)
def Hull(m):
    """The front half of a ship that broke apart, 9 meters long. Its bow points toward +Z and up."""
    with m.at(0, .4, 0, pitch=-.12, roll=.12):
        for s in (-1, 1):
            for row in range(5):
                def plank(u, v, row=row, s=s):
                    t = u if s < 0 else 1 - u
                    w = 2.3 * (1 - max(0, t - .35) ** 2 * 2.2)
                    k = .35 + .65 * ((row + 1 - v) / 5) ** .6
                    return (s * max(.06, w * k), (row + 1 - v) * .62 + t * t * .9 - .3, t * 9 - 4)
                m.cloth(plank, 9, 1, "Planks.Accent" if row == 4 else "Planks.Wood", 1 - .1 * (row % 2), size=(9, .6), thick=.08)
        for i in range(5):
            z = -3.6 + i * 1.5
            w = 2.2 * (1 - max(0, (z + 4) / 9 - .35) ** 2 * 2.2)
            for s in (-1, 1):
                m.tube([(0, -.25, z), (s * w * .6, .1, z), (s * w * .93, 1.4, z), (s * w * .98, 3.2 + rnd.uniform(-.4, .3), z)], .1, "Timber.Dark", 5)
        m.tube([(0, -.4, -4.2), (0, -.35, 2.5), (0, .9, 4.6), (0, 3.9, 5.4)], [.16, .18, .18, .12], "Timber.Dark", 6)
        m.tube([(0, 3.4, 5.0), (0, 4.6, 7.6)], [.14, .07], "Timber.Wood", 6)


@model()
def Mast(m):
    """Broken off, along X, with what is left of its sail. 7 meters long."""
    m.tube([(-3.5, .25, 0), (3.2, .6, .2)], [.24, .15], "Timber.Wood", 8)
    m.tube([(1.2, .5, -2.0), (1.5, .7, 2.2)], .1, "Timber.Wood", 6)
    def sail(u, v):
        return (1.3 - v * 3.2, .12 + .55 * (1 - v) + .16 * math.sin(u * 9 + v * 5) + .05, (u - .5) * 3.8)
    m.cloth(sail, 9, 7, "Canvas.White", .95, size=(3.8, 3.2))
    m.lathe([(.55, 0), (.6, .8), (.52, .8), (.5, .1), (0, .1)], "Planks.Dark", 12, x=2.9, y=.35, z=.2)


# --- Books, gates and lamps ---

@model()
def Bookcase(m):
    """As tall as two people, 2.4 meters wide, with books on both sides."""
    for s in (-1, 1):
        m.box(s * 1.14, 0, 0, .12, 3.6, .7, "Planks.Dark", bevel=.02)
    m.box(0, 0, 0, 2.2, 3.5, .06, "Planks.Dark", .8, bevel=0)
    m.box(0, 3.55, 0, 2.55, .16, .86, "Planks.Wood", bevel=.03)
    for i in range(5):
        y = .1 + i * .7
        m.box(0, y, 0, 2.2, .07, .66, "Planks.Wood", bevel=.01)
        for s in (-1, 1):
            x = -1.02
            while x < .95:
                w = rnd.uniform(.08, .16)
                h = rnd.uniform(.42, .57)
                if rnd.random() < .9:
                    c = rnd.choice((RED, BLUE, GREEN, VIOLET, BREAD, (.2, .3, .45), (.5, .1, .15)))
                    m.box(x + w / 2, y + .07, s * .18, w * .94, h, .24, "Canvas.White" if rnd.random() < .7 else "Canvas.Accent", tuple(.8 * k for k in c), bevel=0)
                x += w


@model(reach=1.0)
def Torii(m):
    """A gate that leads nowhere but onward, 4.6 meters wide and 5 tall. One walks through along Z."""
    for s in (-1, 1):
        m.lathe([(.34, -.3), (.34, .3), (.26, .35)], "Stone.Rock", 10, .6, x=s * 1.75)
        m.tube([(s * 1.75, .2, 0), (s * 1.62, 4.3, 0)], [.22, .19], "Plaster.Accent", 10)
    m.box(0, 3.35, 0, 4.2, .3, .2, "Planks.Accent", bevel=.03)
    m.box(0, 3.65, 0, .4, .62, .1, "Planks.Dark", bevel=.02)
    m.slab([(-2.6, 4.62), (-1.6, 4.3), (1.6, 4.3), (2.6, 4.62), (2.65, 4.95), (1.6, 4.62), (-1.6, 4.62), (-2.65, 4.95)], .34, "Plaster.Accent")
    m.slab([(-2.7, 4.95), (-1.6, 4.62), (1.6, 4.62), (2.7, 4.95), (2.75, 5.12), (1.6, 4.8), (-1.6, 4.8), (-2.75, 5.12)], .5, "Tiles.Roof", .8)


@model()
def StoneLamp(m):
    m.lathe([(.5, -.2), (.5, .15), (.24, .25), (.2, 1.05), (.45, 1.2), (.45, 1.3), (0, 1.3)], "Stone.Rock", 6, flat=True, smooth=False)
    m.lathe([(.26, 1.3), (.26, 1.72)], "Glow.White", 6, flat=True, lid=False)
    for k in range(6):
        a = (k + .5) * TAU / 6
        m.box(math.sin(a) * .32, 1.3, math.cos(a) * .32, .09, .44, .09, "Stone.Rock", bevel=0)
    m.lathe([(.72, 1.7), (.68, 1.82), (.2, 2.15), (.1, 2.2), (.15, 2.34), (0, 2.5)], "Stone.Rock", 6, .9, flat=True, smooth=False)


# --- Nests and sweets ---

@model(reach=1.0)
def Nest(m):
    """Of something very large, 5 meters wide."""
    m.lathe([(2.2, -.1), (2.5, .3), (2.2, .85), (1.7, .95), (1.4, .5), (0, .25)], "Straw.White", 16, (.75, .62, .5), rough=.12)
    for i in range(60):
        a, r, y = rnd.random() * TAU, rnd.uniform(1.6, 2.4), rnd.uniform(.1, 1.05)
        l, t = rnd.uniform(.8, 1.6), rnd.uniform(-.5, .5)
        x, z, dx, dz = math.sin(a) * r, math.cos(a) * r, math.cos(a + t) * l / 2, -math.sin(a + t) * l / 2
        m.tube([(x - dx, y - rnd.uniform(0, .2), z - dz), (x, y + .06, z), (x + dx, y + rnd.uniform(-.1, .3), z + dz)], [.05, .06, .03], "Timber.White", 4, rnd.uniform(.55, 1))
    for i in range(6):
        a = i * 1.7
        with m.at(math.sin(a) * 1.9, 1.0, math.cos(a) * 1.9, yaw=a, pitch=-.7):
            m.slab([(0, 0), (.09, .3), (0, .75), (-.09, .3)], .02, "Canvas.Accent")


@model()
def Egg(m):
    """1.4 meters tall, with spots."""
    m.lathe([(0, 0), (.35, .06), (.5, .4), (.46, .85), (.27, 1.25), (0, 1.4)], "Plaster.White", 14, CREAM)
    for k in range(14):
        y = .2 + .95 * ((k * 5) % 14) / 14
        r = .5 * math.sqrt(max(0, 1 - ((y - .5) / (.9 if y > .5 else .52)) ** 2))
        a = k * 2.4
        m.ball(math.sin(a) * r * .86, y, math.cos(a) * r * .86, rnd.uniform(.07, .1), "Plaster.Accent", 1, 7, 5)


@model(reach=.9)
def CandyCane(m):
    """3.6 meters tall."""
    line = [(0, y * .3 - .3, 0) for y in range(10)] + [(.6 - .6 * math.cos(a), 2.5 + .6 * math.sin(a), 0) for a in [i * math.pi / 8 for i in range(1, 9)]] + [(1.2, 2.2, 0)]
    for i in range(len(line) - 1):
        m.tube([line[i], line[i + 1]], .17, "Plaster.Accent" if i % 2 else "Plaster.White", 10, 1 if i % 2 else WHITE, ends=i in (0, len(line) - 2))


@model()
def Lollipop(m):
    """2.6 meters tall."""
    m.tube([(0, -.2, 0), (0, 1.5, 0)], .05, "Plaster.White", 7, WHITE)
    for k in range(12):
        a, b = k * TAU / 12, (k + 1) * TAU / 12
        c = "Plaster.Accent" if k % 2 else "Plaster.White"
        def bend(q, r):
            return (math.sin(q + r * 1.6) * r, 1.95 + math.cos(q + r * 1.6) * r)
        steps = (.0, .2, .4, .62)
        for r0, r1 in zip(steps, steps[1:]):
            quad = [bend(a, r1), bend(a, r0), bend(b, r0), bend(b, r1)]
            if r0 == 0:
                quad = [quad[0], quad[1], quad[3]]
            for s in (1, -1):
                pts = [(x, y, s * (.13 - .08 * (math.hypot(x, y - 1.95) / .62) ** 2)) for x, y in quad]
                order = list(range(len(pts)))
                m.add(pts, [(order if s > 0 else order[::-1], [(quad[i][0], quad[i][1]) for i in (order if s > 0 else order[::-1])])], c, 1 if k % 2 else WHITE)
    with m.at(0, 1.95, 0, pitch=TAU / 4):
        hoop(m, .62, 0, .03, "Plaster.White", 24, WHITE, .06)


@model()
def Gumdrop(m):
    m.lathe([(.5, 0), (.55, .12), (.48, .5), (.3, .85), (0, .95)], "Gem.Accent", 14)
    for k in range(24):
        t = ((k * 7) % 24) / 24
        a, r = k * 2.4, .56 * (1 - t) ** .5
        m.box(math.sin(a) * r, .08 + t * .8, math.cos(a) * r, .045, .045, .045, "Plaster.White", WHITE, bevel=0)


# --- Strange crafts ---

@model()
def Cauldron(m):
    """Bubbles over a fire, 2 meters tall."""
    m.lathe([(.4, .5), (.85, .75), (1.0, 1.2), (.85, 1.65), (.95, 1.75), (.98, 1.82), (.85, 1.8), (.78, 1.65)], "Iron.White", 16, lid=False)
    m.lathe([(0, .45), (.42, .5)], "Iron.White", 16, lid=False)
    m.lathe([(.82, 1.66), (0, 1.7)], "Gem.Accent", 16, lid=False)
    for k in range(7):
        a, r = k * 2.4, .1 * k
        m.ball(math.sin(a) * r, 1.7 + .03 * k, math.cos(a) * r, .1 + .03 * (k % 3), "Gem.Accent", 1.2, 7, 5)
    for k in range(3):
        a = k * TAU / 3
        m.tube([(math.sin(a) * .75, .8, math.cos(a) * .75), (math.sin(a) * .95, -.1, math.cos(a) * .95)], .09, "Iron.White", 6)
        flame(m, math.sin(a + 1) * .3, .02, math.cos(a + 1) * .3, 1.8)
        with m.at(0, .1, 0, yaw=a + .5):
            m.tube([(0, 0, -.7), (0, .05, .7)], .09, "Timber.Dark", 6)


@model()
def Flask(m):
    """Of glass, larger than a person, with something in it. 2.6 meters tall."""
    m.lathe([(.55, 0), (.6, .12), (.2, .2), (0, .2)], "Canvas.White", 12, GOLD)
    m.lathe([(.25, .2), (.75, .5), (.92, 1.0), (.85, 1.3), (0, 1.32)], "Gem.Accent", 16)
    m.lathe([(.86, 1.3), (.7, 1.6), (.3, 1.85), (.24, 2.3), (.34, 2.36), (.34, 2.42), (.2, 2.42)], "Glass.White", 16, (.85, .95, 1), lid=False)
    m.lathe([(.2, 2.35), (.24, 2.65), (0, 2.68)], "Planks.Wood", 10)
    for k in range(6):
        a = k * 2.4
        m.ball(math.sin(a) * .5, .9 + .13 * k, math.cos(a) * .5, .07 + .02 * (k % 3), "Glass.White", 1.3, 6, 4)


@model()
def Gear(m):
    """Stands on its edge in the plane of X and Y, 3 meters wide."""
    n = 12
    line = []
    for k in range(n):
        for d, r in ((-.32, 1.2), (-.2, 1.5), (.2, 1.5), (.32, 1.2)):
            a = (k + d) * TAU / n
            line.append((math.sin(-a) * r, 1.5 + math.cos(a) * r))
    for k in range(0, len(line)):
        a, b = line[k], line[(k + 1) % len(line)]
        def inner(p):
            d = math.hypot(p[0], p[1] - 1.5)
            return (p[0] / d * .9, 1.5 + (p[1] - 1.5) / d * .9)
        m.slab([a, b, inner(b), inner(a)], .3, "Canvas.White", (.95, .62, .2))
    for k in range(6):
        a = k * TAU / 6
        m.tube([(0, 1.5, 0), (math.sin(a) * .95, 1.5 + math.cos(a) * .95, 0)], .11, "Canvas.White", 6, (.8, .5, .16))
    with m.at(0, 1.5, 0, pitch=TAU / 4):
        m.lathe([(0, -.26), (.3, -.26), (.34, 0), (.3, .26), (0, .26)], "Iron.White", 12, lid=False)


@model(ground=False)
def Clock(m):
    """The face of one, 2.4 meters wide. Its back is at -Z."""
    with m.at(pitch=TAU / 4):
        m.lathe([(1.2, 0), (1.25, .08), (1.2, .16), (1.05, .16), (1.05, .1), (0, .1)], "Canvas.White", 24, GOLD, lid=False)
        m.lathe([(1.06, .11), (0, .115)], "Plaster.White", 24, WHITE, lid=False)
    for k in range(12):
        a = k * TAU / 12
        with m.at(math.sin(a) * .88, math.cos(a) * .88, .12, roll=-a):
            m.box(0, -.09, 0, .06 if k % 3 else .11, .18, .03, "Iron.White", bevel=0)
    for a, l, w in ((.9, .5, .09), (-1.1, .8, .06)):
        with m.at(0, 0, .15, roll=-a):
            m.box(0, -.1, 0, w, l, .03, "Iron.White", bevel=0)
    m.ball(0, 0, .16, .08, "Canvas.White", GOLD, 8, 5)


@model()
def Figure(m):
    """Someone who turned to stone while they walked, 1.8 meters tall."""
    m.lathe([(.3, .75), (.24, 1.0), (.27, 1.35), (.22, 1.48), (.08, 1.52), (.08, 1.6), (0, 1.6)], "Plaster.Rock", 10, squash=.7)
    m.ball(0, 1.7, .02, .15, "Plaster.Rock", 1, 9, 7, 1.15)
    m.lathe([(.36, .45), (.29, .85), (.24, 1.0)], "Plaster.Rock", 10, .95, squash=.75, lid=False)
    for s in (-1, 1):
        m.tube([(s * .11, .6, 0), (s * .12, .3, s * .1), (s * .12, 0, s * .16)], [.12, .09, .08], "Plaster.Rock", 7)
        m.box(s * .12, -.05, s * .16 + .06, .13, .1, .3, "Plaster.Rock", bevel=.03)
    m.tube([(-.25, 1.4, 0), (-.36, 1.12, .08), (-.24, 1.18, .34)], [.08, .065, .05], "Plaster.Rock", 6)
    m.tube([(.25, 1.4, 0), (.42, 1.35, .22), (.5, 1.62, .42)], [.08, .065, .05], "Plaster.Rock", 6)
    m.box(0, -.12, .04, .8, .1, .9, "Stone.Rock", .9, bevel=.03)


# --- What traders on the road carry along ---

def scallops(m, x0, x1, z, top, mats, long=.12, back=False, tint=1.0):
    """The lower edge of a cloth, cut into round tongues of two colors."""
    n = max(2, round((x1 - x0) / .16))
    for i in range(n):
        a, b = x0 + (x1 - x0) * i / n, x0 + (x1 - x0) * (i + 1) / n
        line = [(a, top)] + [(a + (b - a) * k / 5, top - long * .45 - long * .55 * math.sin(k / 5 * math.pi)) for k in range(6)] + [(b, top)]
        m.slab(line, .012, mats[i % len(mats)], tint, z=z)


# The stand of traders. All of it folds into a case: every part here turns on a hinge, which is its origin. These are the parts at +X; the other half
# is their mirror image. StandModel.cs puts them together and moves them.

@model(ground=False, reach=.3)
def StandTop(m):
    """Half of the table, 0.95 by 0.68 meters, with a deep rim that all the rest folds into. The hinge to the other half is at its lower inner edge."""
    for i in range(4):
        m.box(.475, .075, (i - 1.5) * .165, .945, .035, .16, "Planks.Wood", .9 + .1 * (i % 2), bevel=.006)
    for t in (-1, 1):
        m.box(.475, 0, t * .331, .95, .11, .018, "Planks.Wood", bevel=.005)
    m.box(.941, 0, 0, .018, .11, .66, "Planks.Wood", bevel=.005)
    for z in (-.22, 0, .22):
        m.tube([(.012, .008, z - .045), (.012, .008, z + .045)], .011, "Iron.White", 6)
        m.box(.05, .009, z, .07, .006, .05, "Iron.White", bevel=0)
    # Corners of brass, and the brackets of the pole
    for t in (-1, 1):
        m.box(.925, -.002, t * .334, .055, .114, .02, "Iron.White", (1.8, 1.4, .7), bevel=.004)
    m.box(.93, .025, -.35, .05, .06, .03, "Iron.White", bevel=.004)
    # The cloth on it
    m.cloth(lambda u, v: (u * .95, .1135 + .002 * math.sin(u * 11 + v * 9), (v - .5) * .62), 8, 4, "Canvas.Accent", size=(.95, .65), thick=-.003)
    for z in (-.255, .255):
        m.cloth(lambda u, v, z=z: (u * .95, .1175, z + (v - .5) * .045), 4, 1, "Canvas.Wall", size=(.95, .05), thick=-.002)
    scallops(m, 0, .94, .347, .108, ("Canvas.Accent", "Canvas.Wall"), .085)


@model(ground=False, reach=.3)
def StandDrape(m):
    """The end of the cloth, that hangs down at the side."""
    m.cloth(lambda u, v: (.004 + .02 * v + .008 * math.sin(u * 13) * v, -.3 * v, (u - .5) * .62), 8, 4, "Canvas.Accent", size=(.65, .3), thick=.004)
    m.cloth(lambda u, v: (.03 + .008 * math.sin(u * 13), -.24 - .035 * v, (u - .5) * .62), 8, 1, "Canvas.Wall", size=(.65, .04), thick=.003)


@model(ground=False, reach=.3)
def StandLegs(m):
    """Two crossed legs in one piece. They hang down from a bar."""
    m.tube([(0, 0, -.3), (0, 0, .3)], .017, "Planks.Wood", 7)
    for t in (-1, 1):
        m.tube([(-t * .008, 0, t * .27), (-t * .008, -.86, -t * .29)], .019, "Planks.Wood", 7)
        m.tube([(-t * .008, -.8, -t * .272), (-t * .008, -.865, -t * .292)], .022, "Iron.White", 7)
    m.tube([(-.022, -.415, 0), (.022, -.415, 0)], .016, "Iron.White", 7)
    m.tube([(0, -.66, -.17), (0, -.66, .17)], .012, "Planks.Wood", 6)


@model(ground=False, reach=.3)
def StandBoard(m):
    """Half of the board for notes. It hangs down from its upper edge."""
    for i in range(3):
        m.box(.42, -.1625 - i * .16, 0, .78, .155, .016, "Planks.Wood", .78 + .1 * ((i * 2) % 3), bevel=.004)
    for y in (-.027, -.507):
        m.box(.42, y, 0, .82, .03, .028, "Planks.Wood", bevel=.005)
    for x in (.022, .815):
        m.box(x, -.485, 0, .028, .47, .028, "Planks.Wood", bevel=.005)
    for x in (.15, .68):
        m.tube([(x - .035, .005, 0), (x + .035, .005, 0)], .012, "Iron.White", 6)


@model(ground=False, reach=.3)
def StandPole(m):
    """The lower part of a pole, that turns around its foot. The upper one slides out of it."""
    m.tube([(0, -.02, 0), (0, .86, 0)], .021, "Planks.Wood", 8)
    for y in (.01, .84):
        m.tube([(0, y - .02, 0), (0, y + .02, 0)], .025, "Iron.White", 8)


@model(ground=False, reach=.3)
def StandPoleTop(m):
    m.tube([(0, 0, 0), (0, .85, 0)], .015, "Planks.Wood", 8, 1.12)
    m.tube([(0, .83, 0), (0, .87, 0)], .021, "Iron.White", 8)
    m.ball(0, .9, 0, .027, "Canvas.White", GOLD, 8, 6)


@model(ground=False, reach=.3)
def StandBar(m):
    """Half of the bar at the back that carries the roof. It reaches inward from the top of the pole."""
    m.tube([(.03, 0, 0), (-.925, 0, 0)], .013, "Planks.Wood", 7)
    m.tube([(0, 0, 0), (0, 0, .075)], .012, "Iron.White", 7)
    m.tube([(-.9, 0, 0), (-.928, 0, 0)], .017, "Iron.White", 7)


@model(ground=False, reach=.3)
def StandArm(m):
    """Holds the roof up at the side. It reaches forward."""
    m.tube([(0, 0, 0), (0, 0, .86)], .011, "Planks.Wood", 7)
    for z in (0, .85):
        m.ball(0, 0, z, .017, "Iron.White", 1, 7, 5)


@model(ground=False, reach=.3)
def StandCloth(m):
    """Half of the roof, 1 meter from the back to the front, along +Z."""
    n = 3.5
    for i in range(4):
        a, b = min(n, i - .5 + 0) if i else 0, min(n, i + .5)
        a, b = -.925 + a / n * .985, -.925 + b / n * .985
        m.cloth(lambda u, v, a=a, b=b: (a + (b - a) * u, -.03 * math.sin(v * math.pi) * (1 - .4 * abs((a + (b - a) * u + .925) / .985)), v), 2, 7, "Canvas.Accent" if i % 2 else "Canvas.Wall", size=(.28, 1), thick=-.007)


@model(ground=False, reach=.3)
def StandRoll(m):
    """The same cloth, rolled up."""
    n = 3.5
    for i in range(4):
        a, b = (0 if i == 0 else i - .5), min(n, i + .5)
        m.tube([(-.925 + a / n * .985, 0, 0), (-.925 + b / n * .985, 0, 0)], .042 + .0006 * (i % 2), "Canvas.Accent" if i % 2 else "Canvas.Wall", 14)
    for k in range(3):
        m.tube([(.061 + .002 * k, .028 - .012 * k, 0), (.064 + .002 * k, .028 - .012 * k, 0)], .008, "Canvas.Wall", 6, .7)


@model(ground=False, reach=.3)
def StandClothPlain(m):
    """The same in one color, with a border at the front and the side."""
    def sag(x, v):
        return -.03 * math.sin(v * math.pi) * (1 - .4 * abs((x + .925) / .985))
    for a, b, c, d, mat in ((-.925, -.08, 0, .84, "Canvas.Accent"), (-.08, .06, 0, 1, "Canvas.Wall"), (-.925, -.08, .84, 1, "Canvas.Wall")):
        m.cloth(lambda u, v, a=a, b=b, c=c, d=d: (a + (b - a) * u, sag(a + (b - a) * u, c + (d - c) * v), c + (d - c) * v), 4, 6, mat, size=(b - a, d - c), thick=-.007)


@model(ground=False, reach=.3)
def StandClothBands(m):
    """The same with broad bands from side to side."""
    for i in range(5):
        m.cloth(lambda u, v, i=i: (-.925 + .985 * u, -.03 * math.sin((i + v) / 5 * math.pi) * (1 - .4 * u), (i + v) / 5), 6, 2, "Canvas.Wall" if i % 2 else "Canvas.Accent", size=(.985, .2), thick=-.007)


@model(ground=False, reach=.3)
def StandRollPlain(m):
    m.tube([(-.925, 0, 0), (-.08, 0, 0)], .042, "Canvas.Accent", 14)
    m.tube([(-.08, 0, 0), (.06, 0, 0)], .0426, "Canvas.Wall", 14)


@model(ground=False, reach=.3)
def StandEdge(m):
    """Half of the bar at the front of the roof."""
    m.tube([(.06, 0, 0), (-.925, 0, 0)], .012, "Planks.Wood", 7)
    m.ball(.07, 0, 0, .018, "Canvas.White", GOLD, 7, 5)


@model(ground=False, reach=.3)
def StandValance(m):
    """What hangs down from the edge of the roof."""
    scallops(m, -.925, .06, 0, 0, ("Canvas.Wall", "Canvas.Accent"), .15)


@model(ground=False, reach=.3)
def StandPlate(m):
    """Where others put what they want to sell."""
    m.cloth(lambda u, v: ((u - .5) * .4, .004, (v - .5) * .44), 2, 2, "Canvas.White", size=(.4, .44), thick=-.003)
    m.lathe([(0, .008), (.13, .01), (.185, .024), (.19, .032), (.175, .03), (.12, .018), (0, .016)], "Iron.White", 18, (1.9, 1.45, .7))


@model(ground=False, reach=.3)
def StandLantern(m):
    """Hangs from its ring."""
    m.tube([(0, .01, 0), (0, -.11, 0)], .006, "Iron.White", 4)
    lantern(m, 0, -.31, 0, .6)


@model(ground=False, reach=.3)
def StandStrap(m):
    """A belt around the whole case, which stands on its end. Lies in the plane of X and Z."""
    ring = [(-.122, 0, -.4), (-.09, 0, -.5), (.09, 0, -.5), (.122, 0, -.4), (.122, 0, .34), (.1, 0, .362), (-.1, 0, .362), (-.122, 0, .34), (-.122, 0, -.4)]
    for a, b in zip(ring, ring[1:]):
        l, yaw = math.hypot(b[0] - a[0], b[2] - a[2]), math.atan2(b[0] - a[0], b[2] - a[2])
        with m.at((a[0] + b[0]) / 2, 0, (a[2] + b[2]) / 2, yaw=yaw):
            m.box(0, -.02, 0, .008, .04, l + .006, "Planks.Dark", .7, bevel=0)
    for s in (-1, 1):
        m.box(s * .13, -.032, .1, .012, .064, .055, "Iron.White", (1.8, 1.4, .7), bevel=.004)


@model(dark=.35)
def TradeRug(m):
    """1.9 by 1.2 meters, woven in stripes, with a border and fringes."""
    for i, (w, d, mat, tint) in enumerate(((1.8, 1.2, "Canvas.Accent", 1), (1.68, 1.08, "Canvas.Wall", 1), (1.6, 1.0, "Canvas.Accent", .7), (1.5, .9, "Canvas.Accent", 1))):
        m.box(0, 0, 0, w, .012 + .004 * i, d, mat, tint, bevel=0)
    for k in range(5):
        x = (k - 2) * .29
        for f, mat, tint, up in ((1, "Canvas.Wall", 1, .0265), (.64, "Canvas.Accent", .55, .0285), (.3, "Canvas.White", 1, .0305)):
            q, r = .12 * f, .3 * f
            m.add([(x - q, up, 0), (x, up, r), (x + q, up, 0), (x, up, -r)], [([0, 1, 2, 3], [(0, 0), (.2, 0), (.2, .2), (0, .2)])], mat, tint)
    for t in (-1, 1):
        for k in range(12):
            x = (k - 5.5) * .125
            m.add([(x - .05, .027, t * .43), (x, .027, t * .36), (x + .05, .027, t * .43)], [(([0, 2, 1] if t > 0 else [0, 1, 2])[::-1], [(0, 0), (.1, 0), (.05, .1)])], "Canvas.Wall")
    for s in (-1, 1):
        for i in range(19):
            with m.at(s * .9, .002, (i - 9) * .063, yaw=rnd.uniform(-.25, .25)):
                m.box(s * .04, 0, 0, .09, .01, .028, "Canvas.White", rnd.uniform(.85, 1), bevel=0)


@model(reach=.5)
def TradePack(m):
    """What someone carries on their back: a frame with a large bag, a rolled blanket on top, and whatever hangs from it. 0.6 meters tall. The back is at -Z."""
    for s in (-1, 1):
        m.tube([(s * .17, 0, -.13), (s * .165, .62, -.13)], .016, "Timber.Wood", 6)
    for y in (.06, .56):
        m.tube([(-.2, y, -.13), (.2, y, -.13)], .014, "Timber.Wood", 5)
    m.box(0, .03, .015, .37, .42, .25, "Canvas.Wall", (.85, .78, .68), bevel=.06, taper=.9)
    def flap(u, v):
        x, t = (u - .5) * .37, v * .34
        y, z = (.462 - .02 * abs(x) * 4, -.11 + t * 1.15) if t < .235 else (.462 - (t - .235) * 1.75, .16 + .012 * math.sin(u * 9))
        return (x, y, z)
    m.cloth(flap, 5, 8, "Canvas.Accent", size=(.36, .36), thick=-.012)
    for x in (-.1, .1):
        m.box(x, .2, .148, .028, .25, .012, "Planks.Dark", .7, bevel=0)
        m.box(x, .27, .155, .042, .034, .01, "Iron.White", (1.8, 1.4, .7), bevel=0)
    m.box(0, .06, .15, .22, .13, .07, "Canvas.Wall", (.75, .68, .6), bevel=.025)
    # The rolled blanket
    m.tube([(-.25, .56, .0), (.25, .56, .0)], .085, "Canvas.Accent", 10, .92)
    for s in (-1, 1):
        with m.at(s * .25, .56, 0, roll=-s * TAU / 4):
            m.lathe([(.085, 0), (.055, .006), (.055, 0), (.03, .006), (0, .006)], "Canvas.Wall", 10, lid=False)
        m.tube([(s * .13, .56 + .09 * math.cos(a), .09 * math.sin(a)) for a in [k * TAU / 10 for k in range(11)]], .011, "Planks.Dark", 4, .7, ends=False)
    # A pan, a bottle and straps
    with m.at(.215, .3, .02, roll=-.12, yaw=TAU / 4):
        m.lathe([(0, 0), (.075, .004), (.085, .028)], "Iron.White", 10, .55, z=.0)
    jar(m, -.215, .08, .03, .045, .15, (.45, .75, .5))
    for s in (-1, 1):
        m.tube([(s * .1, .5, -.14), (s * .12, .42, -.2), (s * .13, .2, -.19), (s * .12, .08, -.14)], .015, "Planks.Dark", 5, .65)


@model(reach=.8)
def TradeTent(m):
    """A small tent for one, open to the front (+Z): 2.2 meters wide, 1.5 tall. Inside lies a bed along X."""
    top = [(-.86, .0), (-.7, .42), (-.35, .98), (.12, 1.38), (.62, 1.42), (1.12, 1.3)]
    n, wide = 7, 2.2
    for i in range(n):
        mat = "Canvas.Accent" if i % 2 == 0 else "Canvas.Wall"
        def sheet(u, v, i=i):
            x = (i + u) / n - .5
            k = min(len(top) - 1.001, v * (len(top) - 1))
            a, b, f = top[int(k)], top[int(k) + 1], k % 1
            z, y = a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f
            return (x * wide, y - .05 * math.sin((x + .5) * math.pi) * math.sin(v * math.pi), z)
        m.cloth(sheet, 2, 10, mat, size=(.3, 2.6), thick=-.012)
    # The sides, down to the ground
    for s in (-1, 1):
        line = [(-.86, -.1), (-.86, 0)] + top[1:4] + [(.3, .75), (.38, -.1)]
        points = [(s * wide / 2, y, z) for z, y in line]
        corners = list(range(len(points)))
        uv = [(z, y) for z, y in line]
        m.add(points, [(corners, uv), (corners[::-1], uv[::-1])], "Canvas.Accent", .9, smooth=False)
        m.tube([(s * 1.08, -.15, 1.1), (s * 1.08, 1.4, 1.1)], .024, "Timber.Wood", 6)
        m.tube([(s * 1.08, 1.36, 1.1), (s * 1.35, .0, 1.75)], .007, "Canvas.White", 4, (.8, .7, .5), ends=False)
        m.box(s * 1.35, -.08, 1.75, .03, .16, .03, "Timber.Wood", bevel=.005)
    m.tube([(-1.14, 1.32, 1.1), (1.14, 1.32, 1.1)], .02, "Timber.Wood", 6)
    scallops(m, -wide / 2, wide / 2, 1.125, 1.3, ("Canvas.Wall", "Canvas.Accent"), .15)
    # The bed
    m.box(0, 0, .72, 1.95, .06, .66, "Canvas.Wall", .85, bevel=.025)
    for i in range(6):
        m.box((i - 2.5) * .3, .055, .72, .03, .012, .62, "Canvas.White", .85, bevel=0)
    m.box(-.8, .055, .72, .3, .09, .46, "Canvas.White", bevel=.04)
    # What they keep dry behind it
    m.box(.55, 0, -.25, .42, .3, .34, "Planks.Wood", bevel=.015)
    m.box(-.35, 0, -.25, .4, .34, .32, "Canvas.White", (.8, .7, .55), bevel=.09, taper=.7)
    m.tube([(.3, 1.3, .3), (.3, 1.18, .3)], .006, "Iron.White", 4)
    lantern(m, .3, .98, .3, .6)


@model(ground=False, dark=.2)
def TradeNote(m):
    """A note, 0.24 by 0.31 meters, with writing on its front (+Z). Its middle is at the origin."""
    def sheet(u, v):
        x, y = (u - .5) * .24, (.5 - v) * .31
        curl = max(0, u + v - 1.55) ** 2 * .35 + max(0, .35 - u - v) ** 2 * .2
        return (x + .004 * math.sin(v * 17), y, .004 + curl + .004 * math.sin(u * 5 + v * 4))
    m.cloth(sheet, 6, 8, "Plaster.White", (1.05, .95, .74), size=(.24, .31), thick=-.002)
    for i in range(6):
        long = (.12, .17, .15, .17, .16, .08)[i]
        y = .1 - i * .031 - (.02 if i > 0 else 0)
        for k in range(3):
            a, b = -.085 + long * k / 3, -.085 + long * (k + .8) / 3
            thick = .0075 if i == 0 else .0045
            m.add([(a, y - thick, .0125), (b, y - thick, .0125), (b, y + thick, .0125), (a, y + thick, .0125)], [([0, 1, 2, 3], [(0, 0), (.05, 0), (.05, .01), (0, .01)])], "Plaster.White", (.22, .15, .12), smooth=False)
    m.lathe([(0, .012), (.021, .012), (.024, .006), (.02, 0)], "Canvas.White", 9, (.75, .1, .08), x=.07, y=-.112, z=0)


# --- Around houses: what people have in their gardens and at their walls ---

LEAF, SPROUT, EARTH, ROPE = (.28, .62, .18), (.5, .85, .3), (.5, .36, .24), (.85, .72, .5)


def leaves(m, x, y, z, r, n, tint, lean=.5, wide=.5, mat="Canvas.White", yaw=0.0):
    """Leaves in a circle that lean outward."""
    for i in range(n):
        a = yaw + i * TAU / n
        def leaf(u, v, a=a):
            w = math.sin(min(1, v * .85 + .15) * math.pi) * r * wide
            far = r * (.1 + .9 * v)
            return (x + math.sin(a) * far + math.cos(a) * (u - .5) * w * 2, y + r * lean * math.sin(v * 2.2), z + math.cos(a) * far - math.sin(a) * (u - .5) * w * 2)
        m.cloth(leaf, 2, 3, mat, [c * (.88 + .12 * (i % 3)) for c in tint])


def pail(m, x, y, z, r=.15, h=.26, water=None):
    m.lathe([(r * .8, 0), (r, h), (r * .88, h), (r * .72, .03), (0, .03)], "Planks.Wood", 9, x=x, y=y, z=z)
    for k in (.2, .75):
        s = r * (.8 + .2 * k) + .006
        m.lathe([(s, h * k), (s + .006, h * k + .03)], "Iron.White", 9, x=x, y=y, z=z, lid=False)
    m.tube([(x - r, y + h - .02, z), (x - r * .7, y + h * 1.5, z + .02), (x, y + h * 1.75, z + .03), (x + r * .7, y + h * 1.5, z + .02), (x + r, y + h - .02, z)], .009, "Iron.White", 4)
    if water:
        m.lathe([(r * .86, 0), (0, .002)], water, 9, x=x, y=y + h * .82, z=z, lid=False)


def sack(m, x, y, z, size=1.0, yaw=0.0, open_=None):
    with m.at(x, y, z, yaw=yaw, size=size):
        bulge = lambda a, h: 1 + .05 * math.sin(a * 3 + h * 9)
        if open_:
            m.lathe([(.18, 0), (.24, .1), (.23, .3), (.2, .42), (.235, .47), (.19, .46)], "Canvas.White", 10, (.86, .74, .55), wave=bulge, squash=.85, lid=False)
            m.lathe([(.2, .4), (.1, .455), (0, .47)], "Canvas.White", 9, open_, squash=.85, lid=False, rough=.02)
        else:
            m.lathe([(.18, 0), (.25, .1), (.24, .32), (.13, .47), (.05, .5), (.09, .6), (.03, .59)], "Canvas.White", 10, (.86, .74, .55), wave=bulge, squash=.85)
            m.lathe([(.06, .485), (.065, .5), (.06, .515)], "Canvas.White", 8, (.5, .35, .2), squash=.85, lid=False)


@model()
def Picket(m):
    """Two meters of a low garden fence, along X."""
    for y in (.24, .62):
        m.box(0, y, -.025, 2.02, .06, .035, "Planks.Wood", .9, bevel=.008)
    for i in range(10):
        x, h = (i - 4.5) * .2, .84 + .05 * math.sin(i * 2.1)
        lean = rnd.uniform(-.025, .025)
        with m.at(x, 0, .015, roll=lean):
            m.slab([(-.055, -.12), (.055, -.12), (.055, h - .09), (0, h), (-.055, h - .09)], .026, "Planks.Pale" if False else "Planks.Wood", .92 + .16 * rnd.random())


@model()
def Drywall(m):
    """Two meters of a wall of stones without mortar, along X."""
    for row in range(4):
        x, y = -1.0, -.12 + row * .22
        while x < .98:
            w = min(rnd.uniform(.24, .46), 1.0 - x)
            if w < .12:
                break
            m.box(x + w / 2, y, rnd.uniform(-.025, .025), w * .99, .228, .46 - row * .045, "Stone.Rock", rnd.uniform(.82, 1.08), bevel=.05)
            x += w
    for i in range(5):
        with m.at((i - 2) * .4, .76, 0, roll=rnd.uniform(-.06, .06)):
            m.box(0, 0, 0, .39, .1, .44, "Stone.Rock", rnd.uniform(.95, 1.12), bevel=.04)


@model()
def Hedgerow(m):
    """Two meters of a clipped hedge, along X."""
    m.box(0, -.1, 0, 2.04, 1.02, .62, "Hedge.White", bevel=.13, taper=.94)
    for i in range(9):
        x, s = (i - 4) * .235, 1 if i % 2 else -1
        m.ball(x, .55 + .3 * math.sin(i * 1.9), s * .27, rnd.uniform(.12, .17), "Hedge.White", rnd.uniform(.95, 1.18), 6, 4)


@model()
def GardenGate(m):
    """Two posts with an arch of leaves and a gate that stands open. One walks through along Z."""
    for s in (-1, 1):
        m.box(s * .82, -.2, 0, .14, 2.3, .14, "Timber.Wood", bevel=.025)
        m.lathe([(.1, 0), (.12, .05), (.07, .12), (0, .15)], "Timber.Wood", 8, x=s * .82, y=2.1)
    arch = [(math.cos(k * math.pi / 8) * .82, 1.95 + math.sin(k * math.pi / 8) * .55, 0) for k in range(9)]
    for z in (-.09, .09):
        m.tube([(x, y, z) for x, y, _ in arch], .028, "Timber.Wood", 5)
    for i in range(17):
        a = i / 16 * math.pi
        r = rnd.uniform(.8, .9)
        x, y = math.cos(a) * r, 1.95 + math.sin(a) * (r - .27)
        m.ball(x, y, rnd.uniform(-.1, .1), rnd.uniform(.1, .16), "Hedge.White", rnd.uniform(.95, 1.2), 6, 4)
        if i % 2:
            m.ball(x * 1.06, y + .07, rnd.uniform(-.16, .16), .055, "Canvas.Accent", 1, 6, 3)
    with m.at(.74, 0, -.02, yaw=-1.9):
        for y in (.22, .7):
            m.box(-.68, y, 0, 1.3, .07, .035, "Planks.Wood", .9, bevel=.008)
        for i in range(6):
            m.box(-.12 - i * .225, .1, .03, .12, .88 - .05 * abs(i - 2.5), .025, "Planks.Wood", .95 + .1 * rnd.random(), bevel=.01)


@model()
def Bench(m):
    """With a back at -Z."""
    for s in (-1, 1):
        for z, h in ((.17, .43), (-.17, .92)):
            m.box(s * .68, -.05, z, .08, h + .05, .08, "Timber.Wood", bevel=.015)
        m.box(s * .68, .36, 0, .07, .07, .42, "Timber.Wood", bevel=.012)
        m.box(s * .68, .62, -.02, .07, .05, .4, "Timber.Wood", bevel=.012)
        m.box(s * .68, .4, .17, .06, .24, .06, "Timber.Wood", bevel=.01)
    for i in range(3):
        m.box(0, .43, (i - 1) * .14, 1.6, .045, .13, "Planks.Wood", .9 + .1 * (i % 2), bevel=.01)
    for y in (.6, .77):
        m.box(0, y, -.2, 1.6, .12, .035, "Planks.Wood", .95, bevel=.01)


@model()
def Washline(m):
    """Four and a half meters, along X, with things that dry."""
    for s in (-1, 1):
        m.tube([(s * 2.2, -.3, 0), (s * 2.16, 2.1, 0)], .05, "Timber.Wood", 6)
        m.tube([(s * 2.17, 1.96, -.26), (s * 2.17, 1.96, .26)], .03, "Timber.Wood", 5)
    hang = lambda x: 1.96 - .2 * (1 - (x / 2.17) ** 2)
    m.tube([(x / 4 * 2.17, hang(x / 4 * 2.17), 0) for x in range(-4, 5)], .012, "Canvas.White", 4, ROPE)
    for x, w, h, mat, tint in ((-1.55, .8, .95, "Canvas.White", .98), (-.62, .5, .62, "Canvas.Accent", 1), (.12, .62, .8, "Canvas.White", (.78, .86, 1)), (.85, .42, .5, "Canvas.White", (1, .85, .5)), (1.5, .6, .9, "Canvas.Accent", .85)):
        def sheet(u, v, x=x, w=w, h=h):
            px = x + (u - .5) * w
            return (px, hang(px) - v * h, math.sin(u * 7 + x) * .035 * v + .07 * v * v)
        m.cloth(sheet, 6, 4, mat, tint, size=(w, h), thick=-.012)
        for s in (-1, 1):
            m.box(x + s * w * .4, hang(x + s * w * .4) - .05, 0, .02, .09, .035, "Planks.White", bevel=0)


@model()
def Trough(m):
    """Of one trunk, with water, along X."""
    for s in (-1, 1):
        m.box(s * .6, -.1, 0, .16, .3, .62, "Timber.Wood", bevel=.03)
        m.box(s * .84, .18, 0, .08, .36, .56, "Timber.Wood", bevel=.03)
        with m.at(0, .18, s * .25, pitch=s * .18):
            m.box(0, 0, 0, 1.7, .37, .07, "Timber.Wood", bevel=.02)
    m.box(0, .16, 0, 1.66, .07, .46, "Timber.Wood", bevel=.01)
    m.box(0, .4, 0, 1.6, .02, .5, "Water.White", bevel=0)


@model(reach=.4)
def Pails(m):
    pail(m, -.2, 0, 0, water="Water.White")
    pail(m, .2, 0, .12, .13, .23)
    with m.at(.0, 0, -.2, yaw=.6, pitch=1.5):
        m.tube([(0, 0, 0), (0, 1.1, 0)], .018, "Timber.Wood", 5)


@model()
def Barrow(m):
    """A wheelbarrow with its wheel at +Z."""
    with m.at(0, .24, .72):
        with m.at(size=.42):
            wheel(m, .57)
    for s in (-1, 1):
        m.tube([(s * .1, .25, .74), (s * .26, .4, .1), (s * .32, .55, -.95)], .03, "Timber.Wood", 6)
        m.box(s * .27, 0, -.35, .05, .42, .05, "Timber.Wood", bevel=.01)
        with m.at(s * .3, .4, .08, roll=-s * .3):
            m.box(0, 0, 0, .035, .32, .85, "Planks.Wood", bevel=.008)
    m.box(0, .39, .08, .56, .04, .8, "Planks.Wood", .9, bevel=.008)
    m.box(0, .4, .48, .62, .34, .035, "Planks.Wood", bevel=.008)
    m.lathe([(.3, .42), (.29, .58), (.18, .74), (0, .8)], "Soil.White", 9, squash=1.25, rough=.05, z=.06, lid=False)


@model(reach=.4)
def Sacks(m):
    sack(m, -.3, 0, .02, 1.05, .3)
    sack(m, .22, 0, -.06, .95, 1.4, open_=(1, .8, .42))
    sack(m, -.02, 0, .4, .8, 2.2)
    with m.at(-.1, .42, -.12, roll=1.35):
        sack(m, 0, 0, 0, .8)


@model()
def Ladder(m):
    """Leans toward -Z against something 0.7 meters behind it."""
    for s in (-1, 1):
        m.tube([(s * .24, -.05, .1), (s * .2, 3.1, -.62)], .035, "Timber.Wood", 6)
    for i in range(9):
        k = (i + .8) / 9.6
        m.tube([(-.24 + .04 * k, k * 3.15 - .05, .1 - .72 * k), (.24 - .04 * k, k * 3.15 - .05, .1 - .72 * k)], .022, "Timber.Wood", 5)


@model(ground=True)
def Trellis(m):
    """Roses on laths, flat against a wall behind it at -Z."""
    for i in range(5):
        m.box((i - 2) * .27, -.05, -.05, .03, 2.1, .022, "Planks.Wood", bevel=0)
    for i in range(6):
        m.box(0, .25 + i * .34, -.03, 1.25, .03, .02, "Planks.Wood", bevel=0)
    for i in range(26):
        x, y = rnd.uniform(-.6, .6), rnd.uniform(.05, 2.1) ** 1
        m.ball(x, y, rnd.uniform(-.02, .05), rnd.uniform(.09, .16), "Hedge.White", rnd.uniform(.95, 1.25), 6, 3, .9)
    for i in range(13):
        m.ball(rnd.uniform(-.58, .58), rnd.uniform(.5, 2.1), .13, rnd.uniform(.045, .075), "Canvas.Accent", rnd.uniform(.85, 1.15), 6, 3)


@model(reach=.4)
def Pots(m):
    """Flowers in pots of clay, 1.2 meters along X."""
    for x, z, r, tall in ((-.42, 0, .15, .3), (-.05, .06, .19, .42), (.34, -.03, .13, .26)):
        m.lathe([(r * .7, 0), (r, r * 1.5), (r * 1.12, r * 1.5), (r * 1.12, r * 1.85), (r * .9, r * 1.85), (r * .85, r * 1.6), (0, r * 1.6)], "Plaster.White", 10, (.85, .42, .25), x=x, z=z)
        leaves(m, x, r * 1.6, z, r * 1.35, 7, LEAF, .8, .3)
        for k in range(5):
            a = k * TAU / 5
            m.tube([(x, r * 1.6, z), (x + math.sin(a) * r * .7, r * 1.6 + tall * .8, z + math.cos(a) * r * .7)], .009, "Canvas.White", 3, LEAF, ends=False)
            m.ball(x + math.sin(a) * r * .7, r * 1.6 + tall * .8, z + math.cos(a) * r * .7, .055, "Canvas.Accent", .85 + .1 * (k % 3), 6, 3, .8)


@model()
def Rainbarrel(m):
    """With a pipe down from the roof behind it at -Z."""
    m.lathe([(.29, 0), (.36, .25), (.37, .55), (.31, .9), (.27, .9), (.27, .8), (0, .8)], "Planks.Wood", 12)
    for y, r in ((.12, .335), (.45, .378), (.78, .345)):
        m.lathe([(r, y), (r + .01, y + .02), (r, y + .05)], "Iron.White", 12, lid=False)
    m.lathe([(.27, .82), (0, .822)], "Water.White", 12, lid=False)
    m.tube([(0, 2.75, -.36), (0, 1.35, -.36), (0, 1.12, -.2), (0, 1.0, -.05)], .045, "Iron.White", 7)


@model(reach=.5)
def Cabbages(m):
    """A bed of vegetables, two by one meters, along X."""
    for s in (-1, 1):
        m.box(0, -.12, s * .5, 2.06, .28, .05, "Planks.Wood", bevel=.01)
        m.box(s * 1.0, -.12, 0, .05, .28, 1, "Planks.Wood", bevel=.01)
    m.box(0, -.1, 0, 1.96, .2, .96, "Soil.White", bevel=0)
    for i in range(5):
        for k in range(2):
            x, z = (i - 2) * .39, (k - .5) * .46
            if i == 4:
                leaves(m, x, .1, z, .16, 6, (.3, .68, .25), 1.6, .22)
                m.lathe([(.05, .06), (.06, .1), (.03, .14)], "Canvas.White", 7, ORANGE, x=x, z=z)
            else:
                leaves(m, x, .1, z, .2, 7, (.42, .75, .4), .55, .55, yaw=i + k)
                m.ball(x, .19, z, .1, "Canvas.White", (.62, .9, .5), 8, 5, .9)


@model(reach=.5)
def Pumpkins(m):
    for x, z, r in ((-.35, .05, .24), (.25, -.15, .19), (.12, .35, .15)):
        m.lathe([(0, 0), (r * .6, .01), (r, r * .55), (r * .85, r * 1.15), (r * .2, r * 1.3), (0, r * 1.22)], "Canvas.White", 14, ORANGE, x=x, z=z, wave=lambda a, h: 1 + .07 * abs(math.sin(a * 3.5)))
        m.tube([(x, r * 1.2, z), (x + .02, r * 1.5, z), (x + .08, r * 1.6, z)], .022, "Timber.White", 5, (.45, .5, .2))
    leaves(m, -.05, .02, .05, .3, 7, LEAF, .35, .5)


@model(reach=.5)
def Coop(m):
    """For hens: a small house on legs with a ladder at +Z."""
    for x in (-.6, .6):
        for z in (-.4, .4):
            m.box(x, -.1, z, .08, .62, .08, "Timber.Wood", bevel=.01)
    m.box(0, .5, 0, 1.4, .06, 1, "Planks.Wood", bevel=.01)
    for i in range(7):
        x = (i - 3) * .195
        for z in (-.46, .46):
            if z > 0 and i == 3:
                m.box(x, 1.02, z, .19, .24, .03, "Planks.Accent", bevel=0)
                continue
            m.box(x, .56, z, .19, .7, .03, "Planks.Accent", .9 + .1 * (i % 2), bevel=.004)
    for s in (-1, 1):
        m.add([(s * .68, .56, -.46), (s * .68, .56, .46), (s * .68, 1.26, .46), (s * .68, 1.72, 0), (s * .68, 1.26, -.46)], [((0, 1, 2, 3, 4) if s < 0 else (4, 3, 2, 1, 0), [(z, y) for z, y in (((-.46, .5), (.46, .5), (.46, 1.2), (0, 1.7), (-.46, 1.2)) if s < 0 else ((-.46, 1.2), (0, 1.7), (.46, 1.2), (.46, .5), (-.46, .5)))])], "Planks.Accent", .85, smooth=False)
        with m.at(0, 1.46, s * .3, pitch=s * .78):
            m.box(0, 0, 0, 1.6, .05, .85, "Planks.Wood", .8, bevel=.01)
    m.box(0, .72, .3, .17, .3, .02, "Timber.Dark", .3, bevel=0)
    with m.at(0, .02, 1.02, pitch=-.9):
        m.box(0, 0, 0, .2, .75, .03, "Planks.Wood", bevel=.006)
    for x, z, a, t in ((.75, .85, .5, (.95, .92, .85)), (-.55, 1.05, 2.4, (.72, .35, .15)), (.35, 1.35, 4, (.95, .92, .85))):
        with m.at(x, 0, z, yaw=a):
            m.ball(0, .2, 0, .13, "Canvas.White", t, 8, 5, .85)
            m.tube([(0, .24, .08), (0, .36, .13)], [.06, .045], "Canvas.White", 6, t)
            m.ball(0, .38, .14, .05, "Canvas.White", t, 6, 4)
            m.box(0, .41, .14, .015, .05, .07, "Canvas.White", RED, bevel=0)
            m.box(0, .36, .2, .02, .02, .04, "Canvas.White", YELLOW, bevel=0)
            m.tube([(0, .24, -.08), (0, .36, -.2)], [.07, .03], "Canvas.White", 5, [c * .85 for c in t])
            for s in (-1, 1):
                m.tube([(s * .04, .1, 0), (s * .04, 0, .01)], .008, "Canvas.White", 3, YELLOW)


@model()
def Kennel(m):
    with m.at(size=1.05):
        for s in (-1, 1):
            m.box(s * .36, 0, 0, .04, .55, .9, "Planks.Wood", bevel=.006)
            with m.at(s * .22, .7, 0, roll=-s * .75):
                m.box(0, 0, 0, .62, .045, 1.05, "Planks.Accent", bevel=.008)
        m.slab([(-.36, 0), (.36, 0), (.36, .55), (0, .87), (-.36, .55)], .04, "Planks.Wood", z=-.43)
        m.slab([(-.36, 0), (-.19, 0), (-.19, .4), (-.1, .52), (.1, .52), (.19, .4), (.19, 0), (.36, 0), (.36, .55), (0, .87), (-.36, .55)], .04, "Planks.Wood", z=.43)
        m.box(0, 0, 0, .7, .03, .88, "Straw.White", bevel=0)
        m.lathe([(.1, 0), (.12, .06), (.09, .06), (.07, .02), (0, .02)], "Iron.White", 9, x=.42, z=.72)


# --- What people do outside ---

@model()
def Grindstone(m):
    for s in (-1, 1):
        for q in (-1, 1):
            m.tube([(s * .2, .62, q * .12), (s * .26, -.05, q * .38)], .035, "Timber.Wood", 5)
        m.box(s * .2, .58, 0, .06, .08, .62, "Timber.Wood", bevel=.012)
    with m.at(0, .66, 0, roll=TAU / 4):
        m.lathe([(0, -.06), (.31, -.06), (.33, -.03), (.33, .03), (.31, .06), (0, .06)], "Stone.Pale", 16)
    m.tube([(-.3, .66, 0), (.32, .66, 0), (.32, .82, 0), (.44, .82, 0)], .018, "Iron.White", 5)
    m.box(0, .1, .02, .24, .14, .5, "Planks.Wood", .8, bevel=.02)


@model()
def Easel(m):
    """With a painting on it that looks toward +Z. A stool stands before it."""
    for s in (-1, 1):
        m.tube([(s * .36, 0, .12), (s * .06, 1.75, -.12)], .022, "Timber.Wood", 5)
    m.tube([(0, 1.6, -.14), (0, 0, -.6)], .022, "Timber.Wood", 5)
    m.box(0, .72, .08, .7, .04, .09, "Timber.Wood", bevel=.008)
    with m.at(0, 1.13, .03, pitch=-.13):
        m.box(0, -.34, 0, .84, .68, .03, "Canvas.White", bevel=.004)
        for x0, x1, y0, y1, t in ((-.38, .38, .02, .3, (.45, .75, 1)), (-.38, .38, -.3, .02, (.35, .7, .25)), (-.3, .02, -.06, .1, (.55, .45, .5)), (.12, .24, -.12, .06, (.85, .3, .15)), (.2, .3, .17, .27, (1, .85, .2))):
            m.add([(x0, y0, .021), (x1, y0, .021), (x1, y1, .021), (x0, y1, .021)], [([0, 1, 2, 3], [(0, 0), (.2, 0), (.2, .2), (0, .2)])], "Plaster.White", t, smooth=False)
    m.lathe([(.17, .42), (.17, .47), (0, .47)], "Planks.Wood", 10, z=.95)
    for k in range(3):
        a = k * TAU / 3
        m.tube([(math.sin(a) * .1, .43, .95 + math.cos(a) * .1), (math.sin(a) * .17, 0, .95 + math.cos(a) * .17)], .02, "Timber.Wood", 5)
    for i, t in enumerate((RED, BLUE, YELLOW)):
        jar(m, .4 + i * .12, 0, .75 + .1 * (i % 2), .045, .1, t)


@model()
def Fishrack(m):
    for s in (-1, 1):
        for q in (-1, 1):
            m.tube([(s * 1.0, -.1, q * .4), (s * .96, 1.75, -q * .06)], .032, "Timber.Wood", 5)
    for y, z in ((1.6, 0), (1.05, -.17), (1.05, .17)):
        m.tube([(-1.1, y, z), (1.1, y, z)], .024, "Timber.Wood", 5)
        for i in range(6):
            x, k = (i - 2.5) * .31, .9 + .25 * rnd.random()
            with m.at(x, y - .03, z, yaw=rnd.uniform(-.5, .5), size=k):
                m.lathe([(0, -.36), (.045, -.28), (.055, -.16), (.03, -.05), (.012, 0)], "Canvas.White", 7, (.62, .72, .8), squash=.45)
                m.slab([(-.012, -.05), (.012, -.05), (.06, .02), (-.06, .02)], .008, "Canvas.White", (.5, .6, .7))


@model()
def Picnic(m):
    """A cloth on the grass with a basket, bread, fruit and two mugs."""
    def cloth(u, v):
        x, z = (u - .5) * 2, (v - .5) * 1.6
        return (x, .035 + .018 * math.sin(x * 5) * math.cos(z * 4), z)
    m.cloth(cloth, 8, 6, "Canvas.Accent", size=(2, 1.6), thick=-.01)
    for i in range(4):
        m.box((i - 1.5) * .5, .05, 0, .16, .006, 1.56, "Canvas.White", 1, bevel=0)
    with m.at(-.45, .06, -.25, yaw=.4):
        m.lathe([(.2, 0), (.27, .22), (.25, .22), (.18, .03), (0, .03)], "Straw.White", 12, (.9, .7, .45), squash=.72)
        m.tube([(-.24, .2, 0), (-.18, .42, 0), (0, .5, 0), (.18, .42, 0), (.24, .2, 0)], .016, "Straw.White", 5, (.8, .6, .35))
        for x, z, t in ((-.08, .02, RED), (.07, .05, GREEN), (.02, -.06, YELLOW)):
            m.ball(x, .22, z, .07, "Plaster.White", t, 7, 5)
    m.ball(.1, .1, .2, .13, "Plaster.White", BREAD, 9, 5, .6)
    for x, z in ((.55, -.1), (.35, .45)):
        m.lathe([(.05, 0), (.055, .12), (.044, .12), (.04, .03), (0, .03)], "Planks.White", 8, x=x, y=.05, z=z)
    jar(m, .2, .05, -.35, .07, .22, VIOLET)


@model()
def Cards(m):
    """A barrel for a table with cards, coins and mugs, and three stools around it. One of them fell over."""
    m.lathe([(.3, 0), (.37, .3), (.37, .5), (.3, .78), (0, .78)], "Planks.Wood", 12)
    for y in (.14, .62):
        m.lathe([(.35, y), (.355, y + .05)], "Iron.White", 12, lid=False)
    m.lathe([(.5, .78), (.5, .83), (0, .83)], "Planks.Wood", 14, .95)
    for i in range(9):
        a, r = i * 2.4, .1 + .035 * i
        with m.at(math.sin(a) * r, .834 + i * .002, math.cos(a) * r, yaw=a * 1.7):
            m.box(0, 0, 0, .07, .003, .1, "Canvas.White" if i % 3 else "Canvas.Accent", bevel=0)
    for i in range(5):
        coin(m, .2 + .05 * (i % 2), .835 + i * .012, -.2, .03)
    for x, z in ((-.33, .12), (.3, .24)):
        m.lathe([(.045, 0), (.05, .12), (.04, .12), (.035, .03), (0, .03)], "Planks.White", 8, x=x, y=.83, z=z)
    def stool():
        m.lathe([(.18, .42), (.18, .47), (0, .47)], "Planks.Wood", 10)
        for k in range(3):
            a = k * TAU / 3
            m.tube([(math.sin(a) * .1, .43, math.cos(a) * .1), (math.sin(a) * .18, 0, math.cos(a) * .18)], .021, "Timber.Wood", 5)
    with m.at(-.85, 0, .1):
        stool()
    with m.at(.3, 0, .85):
        stool()
    with m.at(.75, .17, -.55, yaw=.5, roll=1.45):
        stool()


@model()
def Keel(m):
    """A boat that is being built: a keel and ribs on blocks, with planks on one side only. Its bow is at +Z."""
    for z in (-1.7, 0, 1.6):
        m.box(0, -.1, z, 1.1, .3, .22, "Timber.Wood", bevel=.02)
    m.box(0, .2, 0, .14, .16, 4.8, "Timber.Dark", bevel=.02)
    m.tube([(0, .25, 2.3), (0, .7, 2.75), (0, 1.35, 2.95)], .08, "Timber.Dark", 6)
    ribs = []
    for i in range(8):
        z = -2.1 + i * .6
        w = 1.0 * (1 - max(0, (z - .2) / 2.9) ** 2.2)
        ribs.append((z, w))
        for s in (-1, 1):
            m.tube([(0, .32, z), (s * w * .62, .42, z), (s * w * .93, .75, z), (s * w, 1.25 + .05 * abs(z), z)], .042, "Timber.Wood", 5)
    for row in range(3):
        def plank(u, v, row=row):
            k = (1 - u) * (len(ribs) - 1.001)
            a, b, f = ribs[int(k)], ribs[int(k) + 1], k % 1
            z, w = a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f
            t = (row + 1 - v) / 3
            return (w * (.62 + .33 * min(1, t * 1.4)) + .05, .42 + .6 * t, z)
        m.cloth(plank, 9, 1, "Planks.Wood", .85 + .1 * (row % 2), size=(4.2, .25), thick=.03)
    for i in range(4):
        with m.at(-1.7, .05 + i * .06, .3, yaw=.04 * i):
            m.box(0, 0, 0, .28, .05, 3.2, "Planks.Wood", .9 + .05 * i, bevel=.008)
    with m.at(-1.15, .0, -1.6, yaw=.7):
        m.box(0, 0, 0, .5, .3, .28, "Planks.Dark", bevel=.012)
        m.tube([(-.2, .33, 0), (.2, .33, 0)], .02, "Timber.Wood", 5)
        m.box(.15, .32, .05, .05, .05, .22, "Iron.White", bevel=.005)


@model()
def Signpost(m):
    m.box(0, -.3, 0, .14, 2.8, .14, "Timber.Wood", bevel=.03)
    m.lathe([(.11, 0), (.13, .04), (0, .17)], "Timber.Wood", 8, y=2.48)
    for y, a, s, t in ((2.05, .3, 1, 1), (1.72, 2.1, 1, .88), (1.4, -1.1, 1, .95)):
        with m.at(0, y, 0, yaw=a):
            m.slab([(-.16, 0), (.72, 0), (.9, .12), (.72, .24), (-.16, .24)], .045, "Planks.Wood", t, z=.09)
            for i in range(3):
                m.box(.1 + i * .19, .1, .118, .13, .03, .004, "Timber.Dark", .5, bevel=0)
    for i in range(6):
        a = i * TAU / 6
        m.box(math.sin(a) * .22, -.08, math.cos(a) * .22, .2, .2, .18, "Stone.Rock", rnd.uniform(.85, 1.1), bevel=.05)


@model()
def Target(m):
    """For archers. Its front is at +Z. Some arrows stick in it."""
    for s in (-1, 1):
        m.tube([(s * .5, -.1, .1), (s * .28, 1.75, -.12)], .04, "Timber.Wood", 6)
    m.tube([(0, 1.6, -.1), (0, -.05, -.8)], .04, "Timber.Wood", 6)
    with m.at(0, 1.02, .08, pitch=TAU / 4 - .12):
        m.lathe([(.55, -.1), (.6, -.05), (.6, .05), (.56, .09), (0, .09)], "Straw.White", 18)
        for r, t in ((.5, 1), (.37, BLUE), (.25, RED), (.12, YELLOW)):
            m.lathe([(r, .092 + (.5 - r) * .02), (0, .093 + (.5 - r) * .02)], "Canvas.White", 18, t, lid=False)
    for x, y in ((.08, 1.1), (-.2, .92), (.3, 1.3)):
        m.tube([(x, y, .1), (x * 1.05, y + .08, .68)], .011, "Planks.White", 4)
        for k in range(3):
            a = k * TAU / 3
            m.tube([(x * 1.05, y + .07, .56), (x * 1.05 + math.sin(a) * .035, y + .08 + math.cos(a) * .035, .68)], .006, "Canvas.Accent", 3)


@model(reach=.5)
def Birdbath(m):
    m.lathe([(.3, -.1), (.3, .08), (.17, .14), (.11, .3), (.11, .62), (.2, .74), (.42, .82), (.46, .92), (.4, .92), (.3, .86), (0, .84)], "Carved.Rock", 12)
    m.lathe([(.38, .885), (0, .887)], "Water.White", 12, lid=False)
    for a, t in ((.6, (.35, .55, .95)), (2.9, (.9, .5, .25))):
        with m.at(math.sin(a) * .42, .92, math.cos(a) * .42, yaw=a + 2):
            m.ball(0, .06, 0, .05, "Canvas.White", t, 7, 4, .85)
            m.ball(0, .115, .035, .033, "Canvas.White", t, 6, 4)
            m.tube([(0, .06, -.03), (0, .08, -.13)], [.025, .012], "Canvas.White", 4, t)


@model()
def Dig(m):
    """Someone digs here: a hole with earth beside it, a shovel, and the corner of a box."""
    m.lathe([(.95, .02), (.8, .1), (.62, .05), (.5, .012), (0, .01)], "Soil.White", 14, (.6, .55, .5), rough=.05, squash=.8)
    m.lathe([(.62, -.05), (.5, .3), (.25, .5), (0, .56)], "Soil.White", 10, rough=.08, x=1.25, z=-.3)
    with m.at(1.15, .35, -.1, roll=.28, yaw=.6):
        m.tube([(0, .1, 0), (0, 1.15, 0)], .02, "Timber.Wood", 5)
        m.box(0, 1.13, 0, .2, .035, .035, "Timber.Wood", bevel=.008)
        m.slab([(-.1, .18), (-.07, -.08), (0, -.14), (.07, -.08), (.1, .18)], .02, "Iron.White", 1.2)
    with m.at(-.05, -.12, 0, yaw=.5, roll=.3):
        m.box(0, 0, 0, .62, .32, .4, "Planks.Dark", bevel=.015)
        for s in (-1, 1):
            m.box(s * .2, -.005, 0, .05, .335, .415, "Iron.White", bevel=.006)


@model()
def Teaparty(m):
    """A small table that is laid, with two straw people who sit at it."""
    m.lathe([(.55, .58), (.55, .63), (0, .63)], "Planks.Wood", 14)
    m.lathe([(.06, 0), (.045, .58)], "Timber.Wood", 7)
    def cloth(u, v):
        a, r = u * TAU, .1 + .56 * v
        return (math.sin(a) * r, .642 - (max(0, r - .54) * 1.2), math.cos(a) * r)
    m.cloth(cloth, 16, 5, "Canvas.Accent", size=(2, .6), thick=-.006)
    m.lathe([(.07, 0), (.12, .06), (.11, .14), (.04, .17), (.02, .2), (0, .21)], "Plaster.White", 9, (.7, .85, 1), y=.65)
    m.tube([(.1, .72, 0), (.17, .75, 0), (.2, .82, 0)], .016, "Plaster.White", 5, (.7, .85, 1))
    for s in (-1, 1):
        m.lathe([(.03, 0), (.05, .06), (.04, .06), (0, .015)], "Plaster.White", 8, x=s * .32, y=.65, z=.1)
        with m.at(s * .92, 0, 0, yaw=-s * TAU / 4):
            m.box(0, .36, 0, .42, .05, .42, "Planks.Wood", bevel=.01)
            for q in (-1, 1):
                for z in (-1, 1):
                    m.box(q * .17, 0, z * .17, .045, .37 if z > 0 else .85, .045, "Timber.Wood", bevel=.008)
            m.box(0, .66, -.17, .4, .16, .03, "Planks.Wood", bevel=.008)
            m.lathe([(.16, .4), (.18, .6), (.12, .82), (.05, .88)], "Canvas.Accent" if s > 0 else "Canvas.White", 9, 1 if s > 0 else (.55, .7, .9), squash=.75)
            m.ball(0, 1.02, 0, .15, "Canvas.White", (.95, .8, .55), 9, 6, 1.05)
            m.lathe([(.27, 0), (.13, .03), (.11, .15), (0, .18)], "Straw.White", 10, y=1.1, rough=.015)
            for q in (-1, 1):
                m.box(q * .05, 1.03, .135, .028, .028, .02, "Iron.White", bevel=0)
                m.tube([(q * .15, .76, 0), (q * .2, .66, .2), (q * .12, .66, .38)], .045, "Canvas.Accent" if s > 0 else "Canvas.White", 5, 1 if s > 0 else (.55, .7, .9))
                m.tube([(q * .08, .42, .05), (q * .09, .42, .3), (q * .09, .05, .33)], .05, "Canvas.White", 5, (.5, .38, .28))


@model()
def Kiln(m):
    """Of clay, with pots on a board beside it. Its fire is at +Z."""
    m.lathe([(.85, -.2), (.85, .2), (.8, .75), (.55, 1.25), (.24, 1.5), (.2, 1.95), (.13, 1.95), (.13, 1.7)], "Plaster.White", 14, (.78, .52, .38), rough=.03, lid=False)
    m.lathe([(.3, -.1), (.3, .06), (.24, .1)], "Glow.White", 9, z=.72, y=.22, squash=.35)
    for i in range(7):
        a = math.pi * i / 6
        with m.at(math.cos(a) * .36, .22 + math.sin(a) * .42, .8, roll=a):
            m.box(0, -.08, 0, .15, .17, .2, "Stone.White", (.8, .5, .4), bevel=.03)
    m.box(1.45, .5, 0, .5, .05, 1.7, "Planks.Wood", bevel=.01)
    for z in (-.7, .7):
        m.box(1.45, -.05, z, .4, .56, .06, "Planks.Wood", bevel=.01)
    for i in range(5):
        jar(m, 1.45 + .08 * (i % 2 * 2 - 1), .55, (i - 2) * .32, .1 + .02 * (i % 3), .22 + .06 * (i % 2), ((.85, .42, .25), (.9, .65, .4), BLUE)[i % 3])
    for i in range(3):
        jar(m, 1.3 + .22 * (i % 2), 0, (i - 1) * .4, .13, .3, (.8, .45, .3))


@model()
def Swing(m):
    """Two frames with a board on ropes. One swings along Z."""
    for s in (-1, 1):
        for q in (-1, 1):
            m.tube([(s * 1.05, -.2, q * .75), (s * .95, 2.45, 0)], .06, "Timber.Wood", 6)
    m.tube([(-1.2, 2.45, 0), (1.2, 2.45, 0)], .065, "Timber.Wood", 7)
    for s in (-1, 1):
        m.tube([(s * .27, 2.42, 0), (s * .27, .52, .22)], .013, "Canvas.White", 4, ROPE)
    with m.at(0, .5, .22, pitch=.1):
        m.box(0, 0, 0, .7, .045, .24, "Planks.Accent", bevel=.012)


@model()
def Hopscotch(m):
    """Squares drawn on the ground, with a stone, a ball and a hoop."""
    for i, (x, z) in enumerate(((0, 0), (0, 1), (-.5, 2), (.5, 2), (0, 3), (-.5, 4), (.5, 4))):
        for s in (-1, 1):
            m.box(x * .55 + s * .26, .012, (z - 2) * .55, .035, .012, .55, "Plaster.White", 1.1, bevel=0)
            m.box(x * .55, .012, (z - 2) * .55 + s * .26, .55, .012, .035, "Plaster.White", 1.1, bevel=0)
    m.ball(.9, .15, -.6, .15, "Canvas.Accent", 1, 10, 6)
    with m.at(-.85, .02, .5):
        m.lathe([(.36, 0), (.39, .015), (.36, .03), (.34, .015), (.36, 0)], "Planks.White", 18, lid=False)


@model(ground=True)
def Shrub(m):
    """Low and round, with a few flowers."""
    for i in range(9):
        a, r = i * 2.4, .32 * math.sqrt(i / 9)
        m.ball(math.sin(a) * r, .26 + .16 * (1 - r * 2.4), math.cos(a) * r, rnd.uniform(.2, .28), "Hedge.White", rnd.uniform(.9, 1.2), 7, 5, .95)
    for i in range(8):
        a = i * TAU / 8 + .3
        m.ball(math.sin(a) * .4, .42 + .12 * math.sin(i * 2.6), math.cos(a) * .4, .05, "Canvas.Accent", 1, 6, 3)


# --- What makes a room somebody's ---

@model()
def Stove(m):
    """A place to cook, along a wall behind it at -Z, 1.7 meters wide."""
    m.box(0, 0, 0, 1.7, .8, .62, "Stone.Rock", bevel=.03)
    m.box(0, .8, 0, 1.78, .08, .7, "Carved.Rock", bevel=.02)
    m.box(-.35, .18, .29, .5, .36, .06, "Timber.Dark", .25, bevel=0)
    m.box(-.35, .2, .3, .4, .1, .05, "Glow.White", bevel=0)
    m.box(-.35, .88, -.05, .74, .05, .55, "Iron.White", bevel=.01)
    m.lathe([(.13, 0), (.2, .06), (.21, .22), (.19, .24), (.17, .22), (0, .2)], "Iron.White", 11, x=-.35, y=.93, z=-.03)
    m.lathe([(.17, .2), (0, .21)], "Canvas.White", 9, (.85, .45, .2), x=-.35, y=.93, z=-.03, lid=False)
    m.box(.45, .88, 0, .5, .035, .34, "Planks.Wood", bevel=.01)
    m.ball(.38, .95, 0, .08, "Plaster.White", BREAD, 8, 4, .7)
    m.box(.56, .915, .02, .04, .012, .26, "Iron.White", 1.4, bevel=0)
    for i in range(4):
        m.tube([(-.6 + i * .4, 1.85, -.26), (-.6 + i * .4, 1.62, -.24)], .01, "Iron.White", 4)
        if i % 2:
            m.lathe([(.1, 0), (.12, .08), (.1, .08), (0, .02)], "Iron.White", 9, x=-.6 + i * .4, y=1.5, z=-.22)
        else:
            m.lathe([(0, 0), (.05, .1), (.03, .2), (.01, .22)], "Canvas.White", 7, (.95, .85, .7), x=-.6 + i * .4, y=1.42, z=-.24)
    m.box(0, 1.85, -.27, 1.6, .05, .05, "Timber.Wood", bevel=.01)


@model()
def Desk(m):
    """With a chair at +Z, a candle, and papers."""
    m.box(0, .72, 0, 1.3, .05, .65, "Planks.Wood", bevel=.012)
    for s in (-1, 1):
        m.box(s * .55, 0, 0, .06, .72, .56, "Planks.Wood", .9, bevel=.01)
    m.box(.3, .52, .02, .46, .18, .52, "Planks.Wood", .85, bevel=.01)
    m.ball(.3, .61, .3, .022, "Iron.White", 1, 6, 4)
    for i in range(4):
        with m.at(-.15 + .1 * i, .772 + i * .003, .05 - .05 * i, yaw=.3 * i - .4):
            m.box(0, 0, 0, .2, .003, .28, "Plaster.White", (1.05, .97, .8), bevel=0)
    m.box(-.42, .77, -.15, .2, .1, .27, "Canvas.Accent", bevel=.01)
    m.lathe([(.06, 0), (.06, .02), (.02, .03), (.02, .15), (0, .15)], "Canvas.White", 7, x=.48, y=.77, z=-.17)
    flame(m, .48, .92, -.17, .3)
    jar(m, .3, .77, -.2, .035, .07, BLUE)
    m.tube([(.3, .8, -.2), (.36, 1.0, -.24)], [.006, .022], "Canvas.White", 4)
    with m.at(-.05, 0, .62, yaw=math.pi + .25):
        chair(m)


def chair(m):
    m.box(0, .42, 0, .42, .045, .42, "Planks.Wood", bevel=.012)
    for s in (-1, 1):
        m.box(s * .17, 0, .17, .045, .43, .045, "Timber.Wood", bevel=.008)
        m.box(s * .17, 0, -.18, .045, .95, .045, "Timber.Wood", bevel=.008)
    for y in (.6, .78):
        m.box(0, y, -.18, .36, .09, .025, "Planks.Wood", bevel=.006)


@model()
def Dining(m):
    """A round table that is laid for three, with chairs."""
    m.lathe([(.62, .7), (.64, .73), (.62, .76), (0, .76)], "Planks.Wood", 16)
    m.lathe([(.3, 0), (.28, .05), (.07, .1), (.06, .7)], "Timber.Wood", 9)
    m.lathe([(.1, 0), (.17, .1), (.15, .1), (0, .03)], "Plaster.White", 10, (.7, .85, 1), y=.76)
    for x, z, t in ((-.05, .02, RED), (.05, -.03, YELLOW), (.02, .06, GREEN)):
        m.ball(x, .87, z, .055, "Plaster.White", t, 7, 4)
    for k in range(3):
        a = k * TAU / 3 + .5
        x, z = math.sin(a), math.cos(a)
        m.lathe([(.08, 0), (.12, .015), (0, .008)], "Plaster.White", 10, x=x * .42, y=.762, z=z * .42)
        m.lathe([(.035, 0), (.04, .09), (.03, .09), (0, .02)], "Planks.White", 7, x=x * .4 + z * .19, y=.76, z=z * .4 - x * .19)
        with m.at(x * .88, 0, z * .88, yaw=a + math.pi + (.35 if k == 1 else 0)):
            chair(m)


@model()
def Drawers(m):
    """With a mirror above it. Its back is at -Z."""
    m.box(0, .06, 0, 1.0, .8, .46, "Planks.Wood", bevel=.02)
    m.box(0, .86, 0, 1.08, .045, .52, "Planks.Wood", 1.08, bevel=.012)
    for s in (-1, 1):
        for z in (-.17, .17):
            m.box(s * .42, 0, z, .07, .08, .07, "Timber.Wood", bevel=.01)
    for i in range(3):
        m.box(0, .12 + i * .25, .235, .9, .21, .02, "Planks.Wood", .9, bevel=.01)
        for s in (-1, 1):
            m.ball(s * .25, .22 + i * .25, .255, .02, "Iron.White", 1, 6, 4)
    m.lathe([(.27, 0), (.31, .02), (.29, .04), (0, .035)], "Timber.Wood", 16, y=1.35, z=0) if False else None
    with m.at(0, 1.38, -.2, pitch=TAU / 4):
        m.lathe([(.3, 0), (.33, .02), (.28, .05), (0, .05)], "Timber.Wood", 18)
        m.lathe([(.27, .052), (0, .053)], "Glass.White", 18, lid=False)
    m.lathe([(.1, 0), (.15, .07), (.13, .07), (0, .02)], "Plaster.White", 10, (.75, .88, 1), x=-.28, y=.905)
    jar(m, .3, .905, .02, .05, .13, VIOLET)
    jar(m, .4, .905, -.08, .035, .09, YELLOW)


@model()
def Loom(m):
    for s in (-1, 1):
        for z in (-.35, .4):
            m.box(s * .65, 0, z, .08, 1.65 if z < 0 else 1.0, .08, "Timber.Wood", bevel=.012)
        m.box(s * .65, .45, 0, .06, .08, .8, "Timber.Wood", bevel=.01)
    m.tube([(-.72, 1.55, -.35), (.72, 1.55, -.35)], .05, "Timber.Wood", 8)
    m.tube([(-.72, .85, .4), (.72, .85, .4)], .07, "Canvas.Accent", 9)
    def web(u, v):
        return ((u - .5) * 1.05, 1.53 - .68 * v, -.31 + .7 * v)
    m.cloth(web, 1, 4, "Canvas.White", (.95, .9, .78), size=(1, 1))
    def done(u, v):
        return ((u - .5) * 1.05, 1.13 - .28 * v + .012, .1 + .29 * v)
    m.cloth(done, 1, 3, "Canvas.Accent", size=(1, .5))
    m.box(0, 1.1, .08, 1.3, .06, .05, "Planks.Wood", bevel=.01)
    m.box(0, .5, .95, .9, .045, .3, "Planks.Wood", bevel=.012)
    for s in (-1, 1):
        m.box(s * .36, 0, .95, .06, .5, .26, "Planks.Wood", bevel=.01)
    m.lathe([(.16, 0), (.2, .2), (.18, .2), (0, .05)], "Straw.White", 10, (.85, .65, .42), x=.95, z=.6)
    for x, z, t in ((.9, .62, RED), (1.0, .54, BLUE), (.98, .67, YELLOW)):
        m.ball(x, .2, z, .075, "Canvas.White", t, 8, 5)


@model()
def Cradle(m):
    for s in (-1, 1):
        with m.at(0, 0, s * .38):
            m.tube([(-.36, .1, 0), (-.18, .02, 0), (0, 0, 0), (.18, .02, 0), (.36, .1, 0)], .028, "Timber.Wood", 6)
            m.slab([(-.22, .08), (.22, .08), (.3, .5), (0, .66 if s < 0 else .56), (-.3, .5)], .035, "Planks.Wood")
        with m.at(s * .26, .1, 0, roll=-s * .2):
            m.box(0, 0, 0, .03, .36, .78, "Planks.Wood", bevel=.006)
    m.box(0, .12, 0, .46, .16, .74, "Canvas.White", bevel=.05)
    m.box(0, .24, .1, .47, .08, .5, "Canvas.Accent", bevel=.035)
    m.box(0, .27, -.24, .3, .08, .17, "Canvas.White", bevel=.03)


@model()
def Tub(m):
    m.lathe([(.5, 0), (.56, .5), (.51, .5), (.47, .06), (0, .06)], "Planks.Wood", 16, squash=1.3)
    for y, r in ((.08, .515), (.38, .553)):
        m.lathe([(r, y), (r + .008, y + .05)], "Iron.White", 16, squash=1.3, lid=False)
    m.lathe([(.5, .4), (0, .402)], "Water.White", 16, squash=1.3, lid=False)
    for i in range(9):
        a = i * 2.4
        m.ball(math.sin(a) * .1 * math.sqrt(i), .41, .25 + math.cos(a) * .1 * math.sqrt(i), .06, "Plaster.White", 1.1, 6, 4)
    m.box(.72, 0, .1, .34, .38, .34, "Planks.Wood", bevel=.02)
    m.box(.72, .38, .1, .26, .1, .24, "Canvas.Accent", bevel=.03)


@model()
def Armory(m):
    """Weapons on a rack, with its back at -Z."""
    m.box(0, .3, 0, 1.6, .07, .3, "Planks.Wood", bevel=.012)
    m.box(0, 1.15, -.08, 1.6, .08, .07, "Planks.Wood", bevel=.012)
    for s in (-1, 1):
        m.box(s * .75, 0, 0, .08, 1.3, .34, "Timber.Wood", bevel=.015)
    for i in range(3):
        x = -.55 + i * .22
        m.tube([(x, .36, .08), (x, 2.0, -.1)], .018, "Timber.Wood", 5)
        m.slab([(x - .045, 1.98), (x + .045, 1.98), (x, 2.24)], .02, "Iron.White", 1.3, z=-.1)
    for i in range(2):
        x = .2 + i * .22
        m.box(x, .4, .04, .055, .72, .015, "Iron.White", 1.35, bevel=.004)
        m.box(x, 1.12, .04, .2, .035, .035, "Iron.White", bevel=.006)
        m.tube([(x, 1.14, .04), (x, 1.32, .04)], .018, "Timber.Dark", 6)
    with m.at(.62, .72, .14, pitch=TAU / 4 - .1):
        m.lathe([(.27, 0), (.25, .03), (.1, .07), (0, .075)], "Planks.Accent", 14)
        m.lathe([(.28, -.01), (.285, .02), (.26, .035)], "Iron.White", 14, lid=False)
        m.lathe([(.07, .07), (.05, .1), (0, .11)], "Iron.White", 9)


@model(ground=False)
def Painting(m):
    """Hangs on a wall behind it at -Z. Its middle is at the origin."""
    m.box(0, -.35, 0, .95, .7, .04, "Timber.Wood", bevel=.015)
    for x0, x1, y0, y1, t in ((-.4, .4, .02, .28, (.95, .7, .5)), (-.4, .4, -.28, .02, (.25, .45, .6)), (-.32, .05, .0, .16, (.4, .35, .5)), (.02, .36, .0, .1, (.35, .5, .35)), (.12, .26, .1, .22, (1, .9, .5))):
        m.add([(x0, y0, .022 + .002 * (x1 - x0 < .5)), (x1, y0, .022 + .002 * (x1 - x0 < .5)), (x1, y1, .022 + .002 * (x1 - x0 < .5)), (x0, y1, .022 + .002 * (x1 - x0 < .5))], [([0, 1, 2, 3], [(0, 0), (.2, 0), (.2, .2), (0, .2)])], "Plaster.White", t, smooth=False)


@model(ground=False)
def Chandelier(m):
    """Hangs from a ceiling at its origin."""
    m.tube([(0, 0, 0), (0, -.45, 0)], .012, "Iron.White", 5)
    with m.at(0, -.52, 0):
        m.lathe([(.42, 0), (.46, .03), (.42, .06), (.38, .03), (.42, 0)], "Timber.Wood", 16, lid=False)
        for k in range(6):
            a = k * TAU / 6
            x, z = math.sin(a) * .42, math.cos(a) * .42
            m.lathe([(.025, 0), (.022, .1), (0, .1)], "Canvas.White", 6, x=x, y=.06, z=z)
            flame(m, x, .16, z, .28)
            if k % 2 == 0:
                m.tube([(x, .03, z), (0, .28, 0)], .008, "Iron.White", 4)


# --- More than one of a kind, so that no two rooms look alike ---

@model(dark=.2)
def RugRound(m):
    """As large as a Rug, but an oval with rings."""
    for i, (r, mat, tint) in enumerate(((1.0, "Canvas.Accent", .75), (.9, "Canvas.White", 1), (.82, "Canvas.Accent", 1), (.5, "Canvas.White", .95), (.42, "Canvas.Accent", .6), (.2, "Canvas.White", 1))):
        points = [(math.sin(k * TAU / 32) * r * 1.25, .012 + .005 * i, -math.cos(k * TAU / 32) * r * .8) for k in range(32)]
        m.add([(0, .012 + .005 * i, 0)] + points, [([0, 1 + (k + 1) % 32, 1 + k], [(0, 0), (.2, 0), (.2, .2)]) for k in range(32)], mat, tint)
    for k in range(16):
        a = k * TAU / 16
        q, x, z, y = .055, math.sin(a) * .66 * 1.25, math.cos(a) * .66 * .8, .03
        m.add([(x - q, y, z), (x, y, z + q), (x + q, y, z), (x, y, z - q)], [([0, 1, 2, 3], [(0, 0), (.1, 0), (.1, .1), (0, .1)])], "Canvas.White", 1)


@model(dark=.2)
def RugStripes(m):
    """Woven out of what was left over: stripes of every width."""
    x = -1.28
    for i, w in enumerate((.2, .1, .3, .08, .16, .34, .2, .34, .16, .08, .3, .1, .2)):
        mat, tint = (("Canvas.Accent", 1), ("Canvas.White", 1), ("Canvas.Accent", .6), ("Canvas.White", (.9, .75, .5)))[i * 3 % 4 if i < 7 else (12 - i) * 3 % 4]
        m.box(x + w / 2, 0, 0, w, .016, 1.56, mat, tint, bevel=0)
        x += w
    for s in (-1, 1):
        for i in range(12):
            m.box(s * 1.31, 0, (i - 5.5) * .13, .08, .01, .05, "Canvas.White", .9, bevel=0)


@model(dark=.2)
def RugFlowers(m):
    """Pale, with a wreath of flowers around its middle."""
    for i, (w, d, mat, tint) in enumerate(((2.55, 1.6, "Canvas.Accent", .8), (2.4, 1.45, "Canvas.White", 1), (2.22, 1.27, "Canvas.Accent", .9), (2.16, 1.21, "Canvas.White", .97))):
        m.box(0, 0, 0, w, .012 + .004 * i, d, mat, tint, bevel=0)
    def bloom(x, z, r, tint):
        n = 10
        points = [(x, .032, z)] + [(x + math.sin(k * TAU / n) * r * (1 if k % 2 else .55), .032, z - math.cos(k * TAU / n) * r * (1 if k % 2 else .55)) for k in range(n)]
        m.add(points, [([0, 1 + (k + 1) % n, 1 + k], [(0, 0), (.1, 0), (.1, .1)]) for k in range(n)], "Canvas.Accent", tint)
        m.lathe([(r * .3, .034), (0, .036)], "Canvas.White", 6, (1, .8, .3), x=x, z=z, lid=False)
    for k in range(10):
        a = k * TAU / 10
        bloom(math.sin(a) * .72, math.cos(a) * .38, .12 if k % 2 else .09, 1 if k % 2 else .7)
        b = a + TAU / 20
        q, x, z = .05, math.sin(b) * .72, math.cos(b) * .38
        m.add([(x - q, .03, z), (x, .03, z + q * .6), (x + q, .03, z), (x, .03, z - q * .6)], [([0, 1, 2, 3], [(0, 0), (.1, 0), (.1, .1), (0, .1)])], "Canvas.White", (.35, .6, .25))
    for sx in (-1, 1):
        for sz in (-1, 1):
            bloom(sx * .95, sz * .48, .1, 1)


def shelf(m, rows=(.1, .66, 1.21, 1.76)):
    """The frame that all of them have."""
    for s in (-1, 1):
        m.box(s * .61, 0, 0, .06, 1.92, .4, "Planks.Wood", bevel=.014)
    for y in rows:
        m.box(0, y, 0, 1.17, .045, .38, "Planks.Wood", bevel=0)
    m.box(0, .1, -.18, 1.18, 1.7, .025, "Planks.Dark", bevel=0)


@model()
def ShelfBooks(m):
    """Books from below to above, some of which lean, and a scroll or two."""
    shelf(m)
    m.box(0, 1.9, 0, 1.36, .06, .44, "Planks.Wood", bevel=.018)
    m.slab([(-.68, 1.96), (.68, 1.96), (.3, 2.1), (0, 2.16), (-.3, 2.1)], .06, "Planks.Wood", .95, z=.17)
    tints = ((.6, .16, .12), (.16, .3, .5), (.2, .4, .24), (.42, .22, .5), (.75, .55, .25), (.35, .22, .14))
    for row, y in enumerate((.145, .705, 1.255)):
        x = -.56
        gap = rnd.uniform(-.3, .3)
        while x < .5:
            if abs(x - gap) < .06:
                # A few that lie on each other
                for i in range(3):
                    m.box(x + .15, y + i * .062, .02, .27 - .02 * i, .055, .2, "Canvas.White", tints[rnd.randrange(6)], bevel=0)
                x += .31
                gap = 9
                continue
            w, h = rnd.uniform(.04, .08), rnd.uniform(.26, .42)
            m.box(x + w / 2, y, -.02, w - .006, h, .25, "Canvas.White", tints[rnd.randrange(6)], bevel=0)
            m.box(x + w / 2, y + h * .75, -.018, w - .002, .02, .25, "Canvas.White", GOLD, bevel=0)
            x += w
    for x in (-.3, -.18, .32):
        m.tube([(x, 2.0 if abs(x) > .25 else 2.03, -.12), (x + .02, 2.0 if abs(x) > .25 else 2.03, .1)], .035, "Canvas.White", 7, (.95, .88, .7))


@model()
def ShelfPlates(m):
    """Plates that stand in rows, and mugs on hooks below them."""
    m.box(0, 0, 0, 1.24, .82, .42, "Planks.Wood", bevel=.02)
    for s in (-1, 1):
        m.box(s * .3, .1, .215, .52, .62, .02, "Planks.Wood", .88, bevel=.01)
        m.ball(s * .08, .45, .24, .022, "Iron.White", 1, 6, 4)
        m.box(s * .58, .82, -.08, .06, 1.1, .24, "Planks.Wood", bevel=.014)
    m.box(0, .82, 0, 1.32, .05, .47, "Planks.Wood", 1.08, bevel=.012)
    m.box(0, .82, -.19, 1.16, 1.06, .025, "Planks.Dark", bevel=0)
    m.box(0, 1.88, -.07, 1.34, .06, .32, "Planks.Wood", bevel=.018)
    for row, y in enumerate((1.2, 1.55)):
        m.box(0, y, -.08, 1.12, .035, .22, "Planks.Wood", bevel=0)
        for i in range(4 if row else 3):
            x = (i - (1.5 if row else 1)) * (.27 if row else .34)
            r = .12 if row else .145
            with m.at(x, y + .035 + r, -.13, pitch=TAU / 4 - .18):
                m.lathe([(r * .6, 0), (r, .02), (r * .96, .03), (0, .015)], "Plaster.White", 14, (1, .98, .92))
                m.lathe([(r * .82, .029), (r * .68, .024)], "Canvas.Accent", 14, 1, lid=False)
    for i in range(4):
        x = (i - 1.5) * .26
        m.lathe([(.045, 0), (.05, .1), (.042, .1), (.04, .02), (0, .02)], "Canvas.Accent", 8, 1 if i % 2 else .7, x=x, y=1.08, z=0)
    m.lathe([(.1, 0), (.19, .11), (.175, .11), (0, .03)], "Plaster.White", 12, (.7, .85, 1), x=-.32, y=.87, z=.02)
    for i, tint in enumerate((RED, YELLOW, GREEN)):
        m.ball(-.37 + i * .05, .97, .03 - .04 * (i % 2), .05, "Canvas.White", tint, 8, 5)
    jar(m, .22, .87, .02, .07, .2, (.85, .6, .35))
    m.lathe([(.03, 0), (.055, .03), (.055, .16), (.02, .2), (.02, .27), (0, .27)], "Glass.White", 8, (.4, .8, .4), x=.42, y=.87, z=0)


@model()
def ShelfGoods(m):
    """Baskets, sacks, ropes and tools, for wherever people work."""
    shelf(m)
    for x, tint in ((-.32, (.95, .72, .4)), (.28, (.8, .58, .3))):
        m.lathe([(.17, 0), (.24, .1), (.25, .22), (.27, .24), (.23, .24), (.21, .1), (0, .08)], "Straw.White", 10, tint, x=x, y=.145, z=.02, squash=.72)
    for i in range(5):
        m.ball(-.42 + .05 * i, .37 + .02 * (i % 2), .03 * (i % 3) - .02, .055, "Canvas.White", (ORANGE, RED, (.8, .5, .2))[i % 3], 7, 4)
    m.ball(-.35, .83, .01, .16, "Canvas.White", (.85, .72, .5), 9, 6, .85)
    m.lathe([(.05, 0), (.09, .06), (.05, .05)], "Canvas.White", 7, (.85, .72, .5), x=-.35, y=.94, z=.01)
    for i in range(3):
        m.lathe([(.13, 0), (.15, .025), (.13, .05), (.08, .05), (.06, .025), (.08, 0)], "Straw.White", 12, .85 + .08 * (i % 2), x=.02, y=.705 + i * .05, z=.02, lid=False)
    m.box(.38, .705, 0, .3, .24, .28, "Planks.Wood", 1.1, bevel=.015)
    for i, tint in enumerate((BLUE, (.9, .42, .2), (.2, .55, .3))):
        m.lathe([(.075, 0), (.08, .02), (.08, .2), (.06, .21), (0, .21)], "Plaster.White", 9, tint, x=-.46 + i * .19, y=1.255, z=0)
        m.lathe([(.085, .2), (.085, .235), (0, .24)], "Timber.Wood", 9, x=-.46 + i * .19, y=1.255, z=0)
    m.box(.28, 1.255, .02, .46, .1, .16, "Iron.White", bevel=.012)
    m.tube([(.1, 1.37, .02), (.46, 1.37, .02)], .02, "Timber.Wood", 6)
    m.box(-.25, 1.805, 0, .44, .2, .3, "Planks.Wood", .95, bevel=.015)
    m.ball(.25, 1.9, 0, .12, "Straw.White", 1, 8, 5, .8)


@model()
def Potted(m):
    """A plant in a pot, as tall as a chair."""
    m.lathe([(.14, 0), (.19, .26), (.22, .28), (.22, .34), (.18, .34), (.17, .28), (0, .28)], "Canvas.Accent", 12)
    m.lathe([(.18, .29), (0, .3)], "Soil.White", 10, lid=False)
    for i in range(11):
        a, r, h = i * 2.4, .16 + .16 * ((i * 7) % 11) / 11, .6 + .4 * ((i * 5) % 11) / 11
        sx, sz = math.sin(a), math.cos(a)
        path = [(sx * .03, .28, sz * .03), (sx * r * .45, .28 + h * .6, sz * r * .45), (sx * r, .28 + h * .8, sz * r), (sx * r * 1.6, .28 + h * .66, sz * r * 1.6)]
        for k in range(3):
            (ax, ay, az), (bx, by, bz) = path[k], path[k + 1]
            w0, w1 = ((.02, .075), (.075, .06), (.06, .004))[k]
            px, pz = sz, -sx
            four = [(ax - px * w0, ay, az - pz * w0), (ax + px * w0, ay, az + pz * w0), (bx + px * w1, by, bz + pz * w1), (bx - px * w1, by, bz - pz * w1)]
            tint = (.75 + .08 * (i % 4), 1.05, .7)
            m.add(four, [([0, 1, 2, 3], [(0, 0), (.1, 0), (.1, .3), (0, .3)])], "Hedge.White", tint)
            m.add([(x, y - .006, z) for x, y, z in four], [([3, 2, 1, 0], [(0, .3), (.1, .3), (.1, 0), (0, 0)])], "Hedge.White", tint)


@model()
def Armchair(m):
    """Its back is at -Z."""
    for sx in (-1, 1):
        for sz in (-1, 1):
            m.box(sx * .36, 0, sz * .33, .07, .14, .07, "Timber.Wood", bevel=.012)
        m.box(sx * .39, .14, .02, .15, .5, .8, "Canvas.Accent", .85, bevel=.05)
        m.lathe([(.085, -.4), (.09, -.36), (.09, .38), (0, .4)], "Canvas.Accent", 10, .92, 0, 0, 0) if False else None
        m.box(sx * .39, .6, .02, .19, .09, .84, "Canvas.Accent", 1, bevel=.04)
    m.box(0, .14, 0, .66, .18, .76, "Canvas.Accent", .75, bevel=.03)
    m.box(0, .31, .05, .62, .15, .7, "Canvas.Accent", 1.05, bevel=.05)
    with m.at(0, .3, -.3, pitch=-.13):
        m.box(0, 0, 0, .8, .82, .17, "Canvas.Accent", .95, bevel=.06)
        for x in (-.2, 0, .2):
            m.ball(x, .5, .09, .022, "Canvas.White", GOLD, 6, 4)
    with m.at(.16, .47, -.08, pitch=-.5, roll=.25):
        m.box(0, 0, 0, .34, .32, .11, "Canvas.White", bevel=.05)


# --- How much light reaches each corner -----------------------------------------------------------

def shade(thing, mesh):
    """Multiplies the colors of a mesh with how much of the sky each corner sees."""
    tree = BVHTree.FromPolygons([v.co for v in mesh.vertices], [tuple(p.vertices) for p in mesh.polygons])
    ground, dark, reach = thing.get("ground", True), thing.get("dark", .7), thing.get("reach", .7)
    rays = []
    for i in range(48):
        z = math.sqrt((i + .5) / 48)
        a, r = i * 2.39996, math.sqrt(1 - z * z)
        rays.append(Vector((math.cos(a) * r, math.sin(a) * r, z)))
    known, colors = {}, mesh.color_attributes.active_color.data
    bright = [m.name.startswith(("Glow", "Glass", "Water", "Gem")) for m in mesh.materials]
    for poly in mesh.polygons:
        if bright[poly.material_index]:
            continue
        for loop, corner in zip(poly.loop_indices, poly.vertices):
            n = mesh.corner_normals[loop].vector
            key = (corner, round(n.x, 1), round(n.y, 1), round(n.z, 1))
            if key not in known:
                # From a little inside of the face, so that whatever only touches it does not make all of it black
                start = mesh.vertices[corner].co.lerp(poly.center, .04) + n * .012
                turn = n.to_track_quat('Z', 'Y')
                hidden = 0.0
                for ray in rays:
                    way = turn @ ray
                    hit = tree.ray_cast(start, way, reach)
                    if hit[0] is not None:
                        hidden += 1 - hit[3] / reach * .6
                    elif ground and way.z < 0 and start.z > 0 and start.z / -way.z < reach:
                        hidden += (1 - start.z / -way.z / reach) * .7
                known[key] = 1 - dark * min(1, hidden / len(rays) * 1.15)
            c, k = colors[loop].color, known[key]
            # Shadows are a little blue.
            colors[loop].color = (c[0] * k, c[1] * k, c[2] * (k * .93 + .07), 1)


def main():
    keep = '--keep' in sys.argv
    if not keep:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        for i, (f, how) in enumerate(MODELS):
            rnd.seed(f.__name__)
            m = Model(f.__name__, **how)
            f(m)
            m.build().location = ((i % 8) * 5, (i // 8) * 6, 0)
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "kit.blend"), compress=True)
    things = [t for t in bpy.context.scene.objects if t.type == 'MESH']
    done, total = [], 0
    for thing in things:
        mesh = bpy.data.meshes.new_from_object(thing.evaluated_get(bpy.context.evaluated_depsgraph_get()), preserve_all_data_layers=True, depsgraph=bpy.context.evaluated_depsgraph_get())
        shade(thing, mesh)
        mesh.calc_loop_triangles()
        size = [max(c[i] for c in thing.bound_box) - min(c[i] for c in thing.bound_box) for i in (0, 2, 1)]
        total += len(mesh.loop_triangles)
        print(f"[kit] {thing.name:12} {len(mesh.loop_triangles):5} triangles  {size[0]:.2f} x {size[1]:.2f} x {size[2]:.2f}")
        done.append((thing.name, mesh))
    print(f"[kit] {len(done)} models, {total} triangles")
    # Only what is exported stays, at the origin and without modifiers. The file on the disk has long been written.
    for thing in list(bpy.context.scene.objects):
        bpy.data.objects.remove(thing)
    for name, mesh in done:
        bpy.context.scene.collection.objects.link(bpy.data.objects.new(name, mesh))
    bpy.ops.export_scene.gltf(filepath=os.path.join(HERE, "kit.glb"), export_format='GLB', export_vertex_color='ACTIVE', export_all_vertex_colors=False, export_yup=True, export_animations=False)


main()
