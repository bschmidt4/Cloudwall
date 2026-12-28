"""
Sculpts the figureheads that ships can have: a serpent, a stag, a bird of prey, a ram, a shark and a kraken.

  blender --background --factory-startup --python art/figures/figures.py [-- --only Serpent,Ram] [--look folder]

Each one is made of volumes that melt into each other, as clay does. Scales, feathers and wool are pressed into them. What comes out has far too
many corners for a game, so it is made simpler, and the fine shape goes into a picture: its red, green and blue say which way the surface looks
there, along the axes of the model itself, and its alpha how deep in a fold it lies. A .glb and a picture for each are what
tools/bake-figures.sh brings into the game. --look also saves pictures of them.

Everything is measured as in the game: X to the right, Y up, and ahead is -Z. A model hangs on the tip of a bow at Z 0. Meters. Left and right
are the same, so everything is only given for the right side.
"""
import math, os, sys, time
import bpy, numpy as np, openvdb
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
TAU = math.tau
F = np.float32
args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
opt = lambda name: args[args.index(name) + 1] if name in args else None
FINE = 0.0085


# --- Lines and patterns ---------------------------------------------------------------------------

def spline(keys, steps=7):
    keys = [np.array(k, float) for k in keys]
    if len(keys) < 3:
        return np.array(keys)
    p = [2 * keys[0] - keys[1]] + keys + [2 * keys[-1] - keys[-2]]
    out = []
    for i in range(1, len(p) - 2):
        for s in range(steps):
            t = s / steps
            out.append(.5 * (2 * p[i] + (p[i + 1] - p[i - 1]) * t + (2 * p[i - 1] - 5 * p[i] + 4 * p[i + 1] - p[i + 2]) * t * t + (3 * p[i] - p[i - 1] - 3 * p[i + 1] + p[i + 2]) * t ** 3))
    return np.array(out + [keys[-1]])


def hashed(*cells):
    h = np.zeros_like(cells[0], np.uint32)
    for c, k in zip(cells, (374761393, 668265263, 2147483647 - 58)):
        h = h + c.astype(np.int64).astype(np.uint32) * np.uint32(k)
    h = (h ^ (h >> 13)) * np.uint32(1274126177)
    return ((h ^ (h >> 16)) & np.uint32(0xFFFFFF)).astype(F) / F(0xFFFFFF)


def noise(x, y, z, size):
    x, y, z = x / size, y / size, z / size
    ix, iy, iz = np.floor(x), np.floor(y), np.floor(z)
    f = [(a - b) for a, b in ((x, ix), (y, iy), (z, iz))]
    f = [a * a * (3 - 2 * a) for a in f]
    total = 0
    for i in (0, 1):
        for j in (0, 1):
            for k in (0, 1):
                total = total + hashed(ix + i, iy + j, iz + k) * (f[0] if i else 1 - f[0]) * (f[1] if j else 1 - f[1]) * (f[2] if k else 1 - f[2])
    return total


def bumps(x, y, z, size):
    """How far the nearest of many scattered points is, from 0 to about 1."""
    x, y, z = x / size, y / size, z / size
    ix, iy, iz = np.floor(x), np.floor(y), np.floor(z)
    best = np.full(x.shape, 9, F)
    for i in (-1, 0, 1):
        for j in (-1, 0, 1):
            for k in (-1, 0, 1):
                cx, cy, cz = ix + i, iy + j, iz + k
                d = (cx + .2 + .6 * hashed(cx, cy, cz) - x) ** 2 + (cy + .2 + .6 * hashed(cx + 31, cy, cz) - y) ** 2 + (cz + .2 + .6 * hashed(cx, cy + 57, cz) - z) ** 2
                best = np.minimum(best, d)
    return np.sqrt(best)


def scales(u, v, long=.72, wide=.62):
    """Rows of rounded tips that lie over each other. u: rows, toward the tips. v: how many there are around."""
    high = np.zeros_like(u)
    for shift in (0, .5):
        fu, fv = np.mod(u + shift, 1) , np.mod(v + shift, 1) - .5
        for behind in (0, 1):
            r = ((fu + behind - .35) / long) ** 2 + (fv / wide) ** 2
            tip = np.clip((fu + behind) / 1.07, 0, 1)
            high = np.maximum(high, np.where(r < 1, np.clip(1 - r, 0, 1) ** .3 * (.1 + .9 * tip ** 1.3) + np.exp(-(fv / .07) ** 2) * .1 * tip, 0))
    return high


def feathers(u, v):
    high = np.zeros_like(u)
    for shift in (0, .5):
        fu, fv = np.mod(u + shift, 1), np.mod(v + shift, 1) - .5
        for behind in (0, 1):
            s = fu + behind
            r = ((s - .5) / .85) ** 2 + (fv / .52) ** 2
            shaft = np.exp(-(fv / .05) ** 2) * .25
            barbs = np.sin((s * 9 - np.abs(fv) * 9) * TAU) * .05
            high = np.maximum(high, np.where(r < 1, np.clip(1 - r, 0, 1) ** .3 * (.1 + .9 * np.clip(s / 1.35, 0, 1) ** 1.3) + (shaft + barbs) * np.clip(s, 0, 1), 0))
    return high


# --- Clay -----------------------------------------------------------------------------------------

class Clay:
    """How far each point of a grid is from the surface, below 0 inside. Only the right half, the left one is the same."""

    box = ((0, -.05, -1.75), (1.05, 2.3, 1.0), FINE)

    def __init__(self, low=None, high=None, fine=None):
        low, high, fine = low or Clay.box[0], high or Clay.box[1], fine or Clay.box[2]
        self.low, self.fine = np.array(low, float), fine
        self.axes = [np.arange(a, b, fine, F) for a, b in zip((0, low[1], low[2]), high)]
        self.low[0] = 0
        self.d = np.full([len(a) for a in self.axes], .15, F)

    def region(self, low, high):
        cut = tuple(slice(max(0, int((l - o) / self.fine)), max(0, min(len(a), int((h - o) / self.fine) + 2))) for l, h, o, a in zip(low, high, self.low, self.axes))
        x, y, z = (a[c] for a, c in zip(self.axes, cut))
        return cut, x[:, None, None], y[None, :, None], z[None, None, :]

    def join(self, cut, d, k, carve=False):
        was = self.d[cut]
        if carve:
            h = np.clip(k - np.abs(was + d), 0, None) / k
            self.d[cut] = np.maximum(was, -d) + h * h * k / 4
        else:
            h = np.clip(k - np.abs(was - d), 0, None) / k
            self.d[cut] = np.minimum(was, d) - h * h * k / 4

    def egg(self, at, size, turn=(0, 0, 0), k=.05, carve=False, press=None):
        """turn: in degrees around X, Y and Z."""
        at, size = np.array(at, float), np.array(size, float)
        reach = size.max() + k + .03
        cut, x, y, z = self.region(at - reach, at + reach)
        r = np.array(Matrix.Rotation(math.radians(turn[1]), 3, 'Y') @ Matrix.Rotation(math.radians(turn[0]), 3, 'X') @ Matrix.Rotation(math.radians(turn[2]), 3, 'Z')).T
        p = [r[i][0] * (x - at[0]) + r[i][1] * (y - at[1]) + r[i][2] * (z - at[2]) for i in range(3)]
        a = np.sqrt(sum((q / s) ** 2 for q, s in zip(p, size)))
        b = np.sqrt(sum((q / s / s) ** 2 for q, s in zip(p, size)))
        d = (a * (a - 1) / np.maximum(b, 1e-5)).astype(F)
        if press:
            d = d - press(*p, x, y, z)
        self.join(cut, d, k, carve)
        return self

    def tube(self, keys, thick, k=.05, carve=False, wide=1.0, press=None, steps=7):
        """Round along a line. thick: at each key. wide: how many times as wide as high, along X. press: gives how much higher it is, from how far along, the
        angle around it with 0 at the top or the back, and the place."""
        line = spline(keys, steps)
        thick = np.interp(np.linspace(0, 1, len(line)), np.linspace(0, 1, len(thick)), thick)
        reach = max(thick) * max(1, wide) + k + .04
        cut, x, y, z = self.region(line.min(0) - reach, line.max(0) + reach)
        shape = np.broadcast_shapes(x.shape, y.shape, z.shape)
        best, along, off = np.full(shape, 9, F), np.zeros(shape, F), [np.zeros(shape, F) for _ in range(3)]
        for i in range(len(line) - 1):
            a, b = line[i], line[i + 1]
            w = b - a
            t = np.clip(((x - a[0]) * w[0] + (y - a[1]) * w[1] + (z - a[2]) * w[2]) / max(w @ w, 1e-9), 0, 1).astype(F)
            o = [(p - a[j] - w[j] * t) for j, p in enumerate((x, y, z))]
            d = np.sqrt((o[0] / wide) ** 2 + o[1] ** 2 + o[2] ** 2) - (thick[i] + (thick[i + 1] - thick[i]) * t)
            near = d < best
            best = np.where(near, d, best)
            along = np.where(near, (i + t) / (len(line) - 1), along)
            off = [np.where(near, n, w_) for n, w_ in zip(o, off)]
        if press:
            # Which way is up around it: away from the front, square to the line
            way = np.gradient(line, axis=0)
            way /= np.linalg.norm(way, axis=1)[:, None] + 1e-9
            up = np.cross(way, np.array([1., 0, 0]))
            q = np.linspace(0, 1, len(line))
            ups = [np.interp(along, q, up[:, j]).astype(F) for j in range(3)]
            high = sum(o * u for o, u in zip(off, ups))
            best = best - press(along, np.arctan2(off[0], high), x, y, z)
        self.join(cut, best.astype(F), k, carve)
        return self

    def lathe(self, outline, axis=2, at=(0, 0, 0), k=.02, carve=False, press=None):
        """Turned around a line along one of the axes. outline: how far along and how thick, for each corner. press: gives how much higher it is, from how far
        along, the angle around it (0 at the top, or behind if it stands upright), and the place."""
        s, r = (np.array([o[i] for o in outline], float) for i in (0, 1))
        s = s + np.arange(len(s)) * 1e-6
        reach = [r.max() + .06 + k] * 3
        low, high = np.array(at, float) - reach, np.array(at, float) + reach
        low[axis], high[axis] = at[axis] + s.min() - k - .03, at[axis] + s.max() + k + .03
        cut, x, y, z = self.region(low, high)
        p = [q - a for q, a in zip((x, y, z), at)]
        along = p[axis]
        u, v = {0: (p[2], p[1]), 1: (p[0], p[2]), 2: (p[0], p[1])}[axis]
        far, angle = np.sqrt(u * u + v * v), np.arctan2(u, v)
        d = far - np.interp(along, s, r).astype(F)
        if press:
            d = d - press(along, angle, x, y, z)
        slope = np.interp(along, (s[1:] + s[:-1]) / 2, np.abs(np.diff(r) / np.diff(s))).clip(0, 3) if len(s) > 2 else 0
        d = d / np.sqrt(1 + slope ** 2)
        d = np.maximum(d, np.maximum(s.min() - along, along - s.max()))
        self.join(cut, np.broadcast_to(d, np.broadcast_shapes(x.shape, y.shape, z.shape)).astype(F), k, carve)
        return self

    def block(self, at, half, turn=(0, 0, 0), k=.008, carve=False, round_=.01, press=None):
        at, half = np.array(at, float), np.array(half, float)
        reach = np.linalg.norm(half) + k + .03
        cut, x, y, z = self.region(at - reach, at + reach)
        r = np.array(Matrix.Rotation(math.radians(turn[1]), 3, 'Y') @ Matrix.Rotation(math.radians(turn[0]), 3, 'X') @ Matrix.Rotation(math.radians(turn[2]), 3, 'Z')).T
        p = [r[i][0] * (x - at[0]) + r[i][1] * (y - at[1]) + r[i][2] * (z - at[2]) for i in range(3)]
        q = [np.abs(a) - h + round_ for a, h in zip(p, half)]
        d = np.sqrt(sum(np.maximum(a, 0) ** 2 for a in q)) + np.minimum(np.maximum(np.maximum(q[0], q[1]), q[2]), 0) - round_
        if press:
            d = d - press(*p, x, y, z)
        self.join(cut, d.astype(F), k, carve)
        return self

    def board(self, outline, x0, thick, k=.006, holes=(), press=None):
        """Cut out of a board that stands upright along the ship. outline: corners as (z, y). press: gives how much higher it is, from how far it is to the edge."""
        o = np.array(outline, float)
        cut, x, y, z = self.region((x0 - thick - .04, o[:, 1].min() - .04, o[:, 0].min() - .04), (x0 + thick + .04, o[:, 1].max() + .04, o[:, 0].max() + .04))

        def flat(o):
            best, inside = 9., np.zeros(np.broadcast_shapes(y.shape, z.shape), bool)
            for a, b in zip(o, np.roll(o, -1, 0)):
                e = b - a
                t = np.clip(((z - a[0]) * e[0] + (y - a[1]) * e[1]) / max(e @ e, 1e-9), 0, 1)
                best = np.minimum(best, np.hypot(z - a[0] - e[0] * t, y - a[1] - e[1] * t))
                if e[1] != 0:
                    inside ^= ((a[1] > y) != (b[1] > y)) & (z < e[0] * (y - a[1]) / e[1] + a[0])
            return np.where(inside, -best, best)
        d = flat(o)
        for h in holes:
            d = np.maximum(d, -flat(np.array(h, float)))
        side = np.abs(x - x0) - thick - (press(-d, y, z) if press else 0)
        d = np.maximum(d, side) + np.clip(.012 + np.minimum(d, side) - np.abs(d - side) , 0, .012) * .3
        self.join(cut, np.broadcast_to(d, np.broadcast_shapes(x.shape, y.shape, z.shape)).astype(F), k)
        return self

    def rough(self, high=.004, size=.05):
        """The marks of a chisel."""
        x, y, z = (np.reshape(a, s) for a, s in zip(self.axes, ((-1, 1, 1), (1, -1, 1), (1, 1, -1))))
        near = np.abs(self.d) < .03
        i = np.nonzero(near)
        px, py, pz = (a[k] for a, k in zip(self.axes, i))
        self.d[near] += (noise(px, py, pz, size) - .5) * high * 2
        return self

    def merge(self, other, k=.02):
        self.join(tuple(slice(None) for _ in range(3)), other.d, k)
        return self

    def whole(self):
        return np.concatenate([self.d[:0:-1], self.d], 0)


# --- From clay to a model -------------------------------------------------------------------------

def out(p):
    """From the game's directions to Blender's."""
    p = np.asarray(p)
    return np.stack([p[:, 0], -p[:, 2], p[:, 1]], 1)


def sampled(field, low, fine, p):
    q = np.clip((p - low) / fine, 0, np.array(field.shape) - 1.001)
    i = q.astype(int)
    f = (q - i).astype(F)
    total = 0
    for a in (0, 1):
        for b in (0, 1):
            for c in (0, 1):
                total = total + field[i[:, 0] + a, i[:, 1] + b, i[:, 2] + c] * (f[:, 0] if a else 1 - f[:, 0]) * (f[:, 1] if b else 1 - f[:, 1]) * (f[:, 2] if c else 1 - f[:, 2])
    return total


def meshed(name, clay, all_low, all_field):
    """The surface of some clay, with how deep each corner lies in a fold as its color."""
    field = np.pad(clay.whole(), 1, constant_values=.15)
    low = np.array([-(clay.d.shape[0] - 1) * clay.fine, clay.low[1], clay.low[2]]) - clay.fine
    grid = openvdb.FloatGrid(.15)
    grid.copyFromArray(field)
    points, triangles, quads = grid.convertToPolygons(0.0, 0.0)
    if len(points) == 0:
        raise Exception(f"{name} is empty")
    points = points * clay.fine + low
    mesh = bpy.data.meshes.new(name)
    faces = [tuple(int(i) for i in f) for f in quads] + [tuple(int(i) for i in f) for f in triangles]
    mesh.from_pydata([tuple(p) for p in out(points)], [], faces)
    # Which way is out follows from the clay itself.
    step = clay.fine
    n = np.stack([sampled(field, low, clay.fine, points + np.eye(3)[i] * step) - sampled(field, low, clay.fine, points - np.eye(3)[i] * step) for i in range(3)], 1)
    n /= np.linalg.norm(n, axis=1)[:, None] + 1e-9
    first = mesh.polygons[0]
    if first.normal @ Vector(out(n[[first.vertices[0]]])[0]) < 0:
        mesh.flip_normals()
    open_ = np.ones(len(points))
    for far, much in ((1.4 * clay.fine, .9), (3.5 * clay.fine, .8), (9 * clay.fine, .55), (17 * clay.fine, .35)):
        open_ -= much * np.clip(far - sampled(all_field, all_low, clay.fine, points + n * far), 0, far) / far * .62
    edge = np.clip((sampled(field, low, clay.fine, points - n * 1.6 * clay.fine) + 1.6 * clay.fine) / (1.6 * clay.fine), 0, 1)
    # Edges are worn bright, and creases are dark.
    bent = sum(sampled(field, low, clay.fine, points + np.eye(3)[i] * s * 1.9 * clay.fine) for i in range(3) for s in (-1, 1)) / 6
    shade = np.clip(open_, .12, 1) * .82 + edge * .2 + np.clip(bent * .64 / clay.fine, -.45, .3)
    colors = mesh.color_attributes.new("Fold", 'FLOAT_COLOR', 'POINT')
    colors.data.foreach_set("color", np.repeat(np.clip(shade, .08, 1)[:, None], 4, 1).astype(F).ravel())
    mesh.polygons.foreach_set("use_smooth", np.ones(len(mesh.polygons), bool))
    thing = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(thing)
    return thing


def simple(thing, triangles):
    """The same with only so many triangles."""
    low = thing.copy()
    low.data = thing.data.copy()
    bpy.context.scene.collection.objects.link(low)
    less = low.modifiers.new("Less", 'DECIMATE')
    less.ratio = min(1, triangles / max(1, sum(len(p.vertices) - 2 for p in thing.data.polygons)))
    less.use_collapse_triangulate = True
    bpy.context.view_layer.objects.active = low
    bpy.ops.object.select_all(action='DESELECT')
    low.select_set(True)
    bpy.ops.object.modifier_apply(modifier="Less")
    return low


def finished(name, parts, size=1024):
    """Simplifies the parts of a model, lays them all out on one picture, and paints on that what their fine shape is."""
    things = []
    shape = np.full((2 * max(c.d.shape[0] for c, _ in parts.values()) - 1,) + next(iter(parts.values()))[0].d.shape[1:], .15, F)
    for part, (clay, _) in parts.items():
        if not part.startswith("Crest"):
            np.minimum(shape, clay.whole(), out=shape)
    low = np.array([-(shape.shape[0] - 1) / 2 * clay.fine, clay.low[1], clay.low[2]])
    for part, (clay, many) in parts.items():
        high = meshed(part, clay, low, shape)
        things.append((part, high, simple(high, many)))
    fine = next(iter(parts.values()))[0].fine
    bpy.ops.object.select_all(action='DESELECT')
    for _, _, low_ in things:
        low_.select_set(True)
    bpy.context.view_layer.objects.active = things[0][2]
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.smart_project(angle_limit=math.radians(62), island_margin=.004, area_weight=.3)
    bpy.ops.object.mode_set(mode='OBJECT')
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 4
    scene.cycles.use_denoising = False
    pictures = {kind: bpy.data.images.new(f"{name}-{kind}", size, size, alpha=False, float_buffer=True) for kind in ("way", "fold")}
    fold = bpy.data.materials.new("Fold")
    fold.use_nodes = True
    nodes, links = fold.node_tree.nodes, fold.node_tree.links
    nodes.clear()
    shows, color, end = nodes.new('ShaderNodeEmission'), nodes.new('ShaderNodeVertexColor'), nodes.new('ShaderNodeOutputMaterial')
    color.layer_name = "Fold"
    links.new(color.outputs[0], shows.inputs[0])
    links.new(shows.outputs[0], end.inputs[0])
    for k, picture in pictures.items():
        picture.colorspace_settings.name = 'Non-Color'
    first = True
    for part, high, low_ in things:
        high.data.materials.append(fold)
        paper = bpy.data.materials.new(part)
        paper.use_nodes = True
        holder = paper.node_tree.nodes.new('ShaderNodeTexImage')
        paper.node_tree.nodes.active = holder
        low_.data.materials.clear()
        low_.data.materials.append(paper)
        for other, h, l in things:
            h.hide_render = other != part
            l.hide_render = other != part
        for kind in ("way", "fold"):
            holder.image = pictures[kind]
            bpy.ops.object.select_all(action='DESELECT')
            high.select_set(True)
            low_.select_set(True)
            bpy.context.view_layer.objects.active = low_
            bpy.ops.object.bake(type='NORMAL' if kind == "way" else 'EMIT', normal_space='OBJECT', use_selected_to_active=True, cage_extrusion=3.5 * fine, max_ray_distance=8 * fine, margin=6, use_clear=first)
        first = False
    way, deep = (np.array(p.pixels[:], F).reshape(-1, 4) for p in pictures.values())
    # From Blender's directions to the game's
    way = way[:, :3] * 2 - 1
    way = np.stack([way[:, 0], way[:, 2], -way[:, 1]], 1)
    both = bpy.data.images.new(name, size, size, alpha=True)
    both.colorspace_settings.name = 'Non-Color'
    both.alpha_mode = 'CHANNEL_PACKED'
    both.pixels[:] = np.concatenate([way * .5 + .5, np.maximum(deep[:, :1], .05)], 1).ravel()
    both.filepath_raw = os.path.join(HERE, f"figure-{name.lower()}.png")
    both.file_format = 'PNG'
    both.save()
    done = []
    for part, high, low_ in things:
        bpy.data.objects.remove(high)
        for c in list(low_.data.color_attributes):
            low_.data.color_attributes.remove(c)
        low_.name = f"{name}-{part}"
        low_.hide_render = False
        done.append(low_)
    print(f"[figures] {name}: {sum(len(t.data.polygons) for t in done)} triangles, " + ", ".join(f"{t.name.split('-')[1]} {len(t.data.polygons)}" for t in done), flush=True)
    return done


# --- What all of them have ------------------------------------------------------------------------

def horn(clay, keys, thick, rings=0, deep=.007, k=.012, wide=1.0, thin=.006):
    """Gets thinner to its end, with rings around it as it grew."""
    n = len(keys)
    press = (lambda t, a, x, y, z: (np.abs(np.sin(t * rings * math.pi)) ** .6 - .6) * deep * (1 - t * .7)) if rings else None
    clay.tube(keys, [thick * (1 - (i / (n - 1)) ** 1.25) + thin for i in range(n)], k, press=press, wide=wide)


pupils = []


def eye(eyes, skin, at, out_, r, slit=True, lids=.32, angry=.25):
    """A ball between two lids that follow it. out_: which way it looks."""
    at, w = Vector(at), Vector(out_).normalized()
    aside = Vector((0, 1, 0)).cross(w).normalized()
    up = w.cross(aside)
    skin.egg(at, (r * 1.05,) * 3, k=.02, carve=True)
    eyes.egg(at, (r, r, r), k=.004)
    on = lambda a, b: tuple(at + (aside * a + up * b + w * math.sqrt(max(.05, 1 - a * a * .8 - b * b))) * r * 1.06)
    for s, high in ((1, .72 - angry * .4), (-1, -.66)):
        skin.tube([on(-1.05, -.1 + s * .02), on(-.5, high * .8 + (angry * .3 if s > 0 else 0)), on(.1, high + (angry * .0)), on(.65, high * .7 - (angry * .5 if s > 0 else 0)), on(1.1, -.12)], [r * .16, r * lids * .8, r * lids * .8, r * lids * .8, r * .16], k=.01)
    pupils.append((tuple(at + w * r * .8), (r * (.17 if slit else .42), r * (.7 if slit else .42), r * .29), (math.degrees(math.asin(-max(-1, min(1, w.y)))), math.degrees(math.atan2(w.x, w.z)), 0)))


def tooth(clay, root, tip, thick, k=.004, flat=1.0):
    clay.tube([root, [(a + b) / 2 for a, b in zip(root, tip)], tip], [thick, thick * .72, .003], k, wide=flat, steps=3)


def leaf(clay, root, tip, wide, normal, k=.012, thick=.02, ribs=7, bend=.0, fang=False):
    """A leaf, a feather or a fin: flat, with a rib along its middle and others from there to its edges."""
    a, b, n = Vector(root), Vector(tip), Vector(normal).normalized()
    along = b - a
    long = along.length
    v = along.normalized()
    u = v.cross(n).normalized()
    n = u.cross(v)
    reach = long / 2 + wide + .05
    mid = (a + b) / 2
    cut, x, y, z = clay.region(np.array(mid) - reach, np.array(mid) + reach)
    p = lambda w: (x - a.x) * w.x + (y - a.y) * w.y + (z - a.z) * w.z
    s, q, h = p(v) / long, p(u), p(n)
    t = np.clip(s, 0, 1)
    h = h - bend * t * t
    half = wide * np.clip(np.sin(np.clip(t, 0, 1) ** .62 * math.pi), 0, 1) ** .75 * (1 - .15 * t) + .006
    if fang:
        half = wide * (1 - t) ** .85 + .002
    ridge = np.exp(-(q / (wide * .1)) ** 2) * thick * .7
    veins = np.sin((s * ribs + np.abs(q) / wide * 1.3) * TAU) * thick * .16
    side = np.abs(q) - half
    body = thick * np.sqrt(np.clip(1 - (q / np.maximum(half, 1e-3)) ** 2, .0, 1)) * (1 - .55 * t) + .007 + (ridge + veins) * (np.abs(q) < half)
    d = np.maximum(np.abs(h) - body, side * .75)
    d = np.maximum(d, np.maximum(-s, s - 1) * long)
    clay.join(cut, d.astype(F), k)


def base(neck, thick):
    """What holds every one of them: leaves around its foot, and a scroll on each side."""
    wood, trim = Clay(), Clay()
    line = spline(neck)
    foot, further = Vector(line[2]), Vector(line[7])
    way = (further - foot).normalized()
    side = Vector((1, 0, 0))
    up = side.cross(way).normalized()
    wood.tube([tuple(foot - way * .34), tuple(foot - way * .1), tuple(foot + way * .1)], [thick * 1.02, thick * 1.12, thick * .95], .02)
    for i in range(7):
        a = i / 6 * math.pi
        o = side * math.sin(a) + up * math.cos(a)
        root = foot - way * .08 + o * thick * .93
        leaf(wood, root, root + way * (.34 if i % 2 == 0 else .25) + o * (.0 if i % 2 == 0 else .05), .115, o, thick=.032, ribs=4, bend=.05)
    for s in range(1):
        c = foot - way * .16 + side * (thick * 1.0)
        keys = []
        for j in range(15):
            t = j / 14
            a, r = t * TAU * 1.6 + .6, .155 * (1 - t) ** .85 + .018
            keys.append(tuple(c + way * (math.cos(a) * r) + up * (math.sin(a) * r) + side * (.03 + .05 * t)))
        wood.tube(keys, [.045, .032, .026], .012, press=lambda t, a, x, y, z: np.cos(a * 3) * .005)
        trim.egg(tuple(c + side * .095), (.034, .034, .034), k=.004)
    # A twisted band where the wood ends
    ring = spline(neck)[9]
    after = Vector(spline(neck)[11]) - Vector(spline(neck)[8])
    v2 = after.normalized()
    u2 = side.cross(v2).normalized()
    trim.tube([tuple(Vector(ring) + (side * math.sin(a) + u2 * math.cos(a)) * thick * 1.0) for a in np.linspace(0, math.pi, 13)], [.032], .008, press=lambda t, a, x, y, z: np.sin(t * 60 + a) * .006)
    return wood.rough(.003), trim


def crests(neck, thick, first, last):
    """Three kinds of what can stand along a neck: fins, spikes and studs."""
    line = spline(neck, 12)
    way = np.gradient(line, axis=0)
    way /= np.linalg.norm(way, axis=1)[:, None]
    fins, spikes, studs, bands = Clay(), Clay(), Clay(), Clay()
    thick = np.interp(np.linspace(0, 1, len(line)), np.linspace(0, 1, len(thick)), thick)
    many = 7
    for i in range(many):
        t = first + (last - first) * i / (many - 1)
        at = int(t * (len(line) - 1))
        v, p, r = Vector(way[at]), Vector(line[at]), thick[at]
        back = Vector((1, 0, 0)).cross(v).normalized()
        back = back if back.z + back.y * .4 > 0 else -back
        tall = .13 + .1 * math.sin((i + .6) / many * math.pi)
        root = p + back * r * .82
        leaf(fins, root - v * .03, root + back * tall * 1.5 - v * tall * .9, .1, (1, 0, 0), thick=.024, ribs=5)
        horn(spikes, [tuple(root), tuple(root + back * tall * .7 - v * .02), tuple(root + back * tall * 1.25 - v * tall * .55)], .036, 5, .004)
        for s, q in ((0, 0), (1, .55)):
            o = p + (back * math.cos(q) + Vector((1, 0, 0)) * math.sin(q)) * r * .99
            studs.egg(tuple(o), (.036 - .008 * s,) * 3, k=.004)
            studs.tube([tuple(o + (Vector((1, 0, 0)) * math.cos(a) + v * math.sin(a)) * .042) for a in np.linspace(0, TAU, 9)], [.009], .004)
    # Rings around it, wound out of two wires
    for i in range(3):
        at = int((first + (last - first) * (.2 + .3 * i)) * (len(line) - 1))
        v, p, r = Vector(way[at]), Vector(line[at]), thick[at] + .012
        back = Vector((1, 0, 0)).cross(v).normalized()
        for s in (-1, 1):
            keys = [tuple(p + (Vector((1, 0, 0)) * math.sin(a) + back * math.cos(a)) * (r + .006 * math.cos(a * 9 + s)) + v * (.02 * s + .008 * math.sin(a * 9))) for a in np.linspace(0, math.pi, 15)]
            bands.tube(keys, [.02], .006, press=lambda t, a, x, y, z: np.sin(t * 70 + a * 2) * .004)
    return {"Crest1": (fins, 900), "Crest2": (spikes, 700), "Crest3": (studs, 700), "Crest4": (bands, 900)}


# --- The creatures --------------------------------------------------------------------------------

def Serpent():
    skin, horns, teeth, eyes, tongue = (Clay() for _ in range(5))
    neck, thick = [(0, .28, .3), (0, .4, -.05), (0, .58, -.36), (0, .88, -.5), (0, 1.12, -.5), (0, 1.2, -.62)], [.235, .24, .215, .175, .15, .14]

    def hide(t, a, x, y, z):
        belly = np.clip((np.abs(a) - 2.0) / .25, 0, 1)
        plates = (np.mod(t * 26, 1) ** 1.6) * .018
        return (1 - belly) * scales(-t * 22, a * 9 / math.pi) * .034 + belly * plates * 1.3
    skin.tube(neck, thick, press=hide)
    # The skull, the snout and what moves the jaw
    small = lambda px, py, pz, x, y, z: scales(pz * 21, np.arctan2(px, py) * 3.4) * .013
    skin.egg((0, 1.225, -.67), (.15, .115, .2), (-8, 0, 0), .06, press=small)
    skin.tube([(0, 1.22, -.72), (0, 1.2, -.92), (0, 1.165, -1.08), (0, 1.15, -1.19)], [.125, .098, .086, .062], .05, wide=1.12)
    skin.egg((.115, 1.12, -.64), (.065, .115, .12), (20, 0, 0), .05)
    skin.tube([(0, 1.255, -.8), (0, 1.262, -.95), (0, 1.235, -1.1)], [.035, .026, .02], .03, press=lambda t, a, x, y, z: np.abs(np.sin(t * 20)) * .007)
    skin.egg((.055, 1.2, -1.17), (.038, .036, .045), k=.025)
    skin.egg((.066, 1.218, -1.205), (.014, .013, .028), (0, 25, 0), .012, carve=True)
    # Lips and wrinkles above them
    skin.tube([(.13, 1.115, -.74), (.112, 1.105, -.9), (.095, 1.09, -1.05), (.05, 1.085, -1.2), (0, 1.09, -1.235)], [.022, .024, .024, .023, .022], .022)
    for i in range(4):
        skin.tube([(.095 - .006 * i, 1.135, -.98 - .045 * i), (.092 - .008 * i, 1.185, -1.0 - .045 * i), (.05, 1.235, -.99 - .045 * i)], [.007, .011, .005], .012)
    # Brows that end in spikes
    skin.tube([(.04, 1.275, -.99), (.1, 1.305, -.88), (.148, 1.315, -.77), (.165, 1.3, -.65)], [.016, .034, .04, .028], .025)
    horn(horns, [(.15, 1.315, -.72), (.2, 1.36, -.62), (.215, 1.42, -.52)], .026, 5, .004)
    eye(eyes, skin, (.116, 1.248, -.845), (.85, .12, -.5), .044)
    # The jaw hangs open.
    skin.tube([(0, 1.09, -.62), (0, 1.0, -.8), (0, .945, -.98), (0, .935, -1.1)], [.1, .066, .05, .034], .045, wide=1.45)
    skin.egg((0, 1.045, -1.0), (.075, .045, .2), (-15, 0, 0), .02, carve=True)
    skin.egg((0, 1.08, -.88), (.074, .034, .15), (-10, 0, 0), .02, carve=True)
    skin.tube([(.112, 1.05, -.76), (.09, 1.005, -.9), (.06, .985, -1.04), (0, .975, -1.13)], [.017, .019, .018, .017], .016)
    skin.tube([(0, .93, -1.08), (0, .87, -1.07), (0, .82, -1.02)], [.025, .018, .004], .02)
    for i in range(7):
        t = i / 6
        x, z = .102 - .052 * t ** 1.6, -.82 - .37 * t
        tooth(teeth, (x, 1.1 - .012 * t, z), (x + .006, 1.1 - (.09 if i == 5 else .045 + .012 * (i % 2)), z - .012), .017 if i == 5 else .012)
        if i < 6:
            x2, z2 = .094 - .055 * t ** 1.5, -.85 - .26 * t
            tooth(teeth, (x2, .99 - .012 * t, z2), (x2 + .004, 1.045 + (.022 if i == 5 else 0), z2 - .008), .011)
    tongue.tube([(0, 1.03, -.72), (0, 1.015, -.95), (0, 1.03, -1.14), (0, 1.0, -1.25)], [.034, .032, .024, .017], .01, wide=1.35, press=lambda t, a, x, y, z: -np.exp(-(a / .25) ** 2) * .008)
    tongue.tube([(.004, 1.0, -1.25), (.03, .985, -1.33), (.045, 1.01, -1.41)], [.015, .01, .003], .012)
    horn(horns, [(.095, 1.29, -.6), (.15, 1.4, -.46), (.2, 1.5, -.24), (.2, 1.64, -.06), (.16, 1.78, .02)], .052, 17, .008)
    for i, (y, z) in enumerate(((1.2, -.53), (1.11, -.55), (1.03, -.6))):
        horn(horns, [(.13, y, z), (.2, y + .01, z + .08), (.235, y + .05 - .02 * i, z + .19 - .03 * i)], .027, 7, .004)
        leaf(skin, (.12, y - .03, z + .02), (.225, y - .02, z + .16), .05, (.6, .1, -.4), thick=.012)
    return neck, thick, {"Skin": (skin.rough(.0025), 8500), "Horn": (horns, 1500), "Tooth": (teeth, 900), "Eye": (eyes, 260), "Tongue": (tongue, 260)}, (.24, .82)


def Stag():
    skin, horns, eyes = (Clay() for _ in range(3))
    neck, thick = [(0, .28, .3), (0, .4, -.02), (0, .62, -.26), (0, .9, -.42), (0, 1.12, -.47), (0, 1.2, -.56)], [.23, .245, .225, .165, .125, .115]

    def fur(t, a, x, y, z):
        # Locks that hang down the front, and short hair behind
        front = np.clip((np.abs(a) - 1.3) / .7, 0, 1) * np.clip((.8 - t) / .2, 0, 1)
        lock = scales(-t * 7.5 + noise(x, y, z, .09) * .5, a * 5.5 / math.pi, .95, .6) * .042 + np.sin(a * 46 + noise(x, y, z, .06) * 9) * .0035
        return front * lock + (1 - front) * np.sin(a * 34 + noise(x, y, z, .07) * 8) * .0028
    skin.tube(neck, thick, press=fur)
    skin.egg((0, 1.225, -.63), (.108, .108, .15), (-12, 0, 0), .06)
    skin.tube([(0, 1.215, -.7), (0, 1.15, -.88), (0, 1.075, -1.05), (0, 1.045, -1.12)], [.1, .074, .058, .052], .05, wide=.98)
    skin.tube([(0, 1.13, -.62), (0, 1.075, -.84), (0, 1.02, -1.04)], [.088, .054, .036], .045)
    skin.egg((.075, 1.13, -.66), (.04, .1, .1), (30, 0, 0), .045)
    # The nose, and a mouth that is closed
    skin.egg((0, 1.075, -1.14), (.05, .036, .034), (-35, 0, 0), .016)
    skin.egg((.034, 1.082, -1.162), (.013, .018, .02), (-20, 35, 25), .009, carve=True)
    skin.tube([(0, 1.062, -1.19), (0, 1.03, -1.18)], [.005, .005], .006, carve=True)
    skin.tube([(0, 1.028, -1.17), (.045, 1.022, -1.12), (.066, 1.045, -1.02), (.07, 1.06, -.95)], [.006, .0065, .0065, .004], .01, carve=True)
    skin.tube([(.05, 1.18, -.84), (.052, 1.13, -.98), (.045, 1.1, -1.08)], [.012, .011, .008], .02)
    # Bone above the eyes, and the hollow in front of them
    skin.tube([(.07, 1.26, -.8), (.098, 1.285, -.72), (.1, 1.275, -.62)], [.018, .028, .02], .025)
    skin.egg((.088, 1.18, -.815), (.012, .012, .03), (-30, -15, 0), .015, carve=True)
    eye(eyes, skin, (.086, 1.232, -.735), (.93, .1, -.32), .041, slit=False, angry=0)
    # Ears like leaves, hollow in front
    skin.tube([(.09, 1.27, -.55), (.15, 1.29, -.51)], [.032, .035], .03)
    leaf(skin, (.12, 1.28, -.53), (.37, 1.35, -.42), .068, (.25, .3, -1), thick=.03, ribs=3, k=.02)
    skin.egg((.25, 1.325, -.505), (.085, .034, .022), (0, 22, 14), .02, carve=True)
    bark = lambda t, a, x, y, z: np.sin(a * 9 + noise(x, y, z, .05) * 4) * .0035 * (1 - t) + (bumps(x, y, z, .02) < .35) * .002
    def tine(keys, r, tip=.004):
        horns.tube(keys, [r * (1 - (i / (len(keys) - 1)) ** 1.4) + tip for i in range(len(keys))], .018, press=bark)
    horns.tube([(.052, 1.3, -.6), (.07, 1.33, -.585)], [.043, .038], .012, press=lambda t, a, x, y, z: bumps(x, y, z, .02) * .008)
    horns.tube([(.06, 1.31, -.59), (.12, 1.42, -.52), (.25, 1.56, -.42), (.39, 1.74, -.38), (.42, 1.95, -.45), (.36, 2.12, -.56)], [.036, .034, .032, .029, .023, .005], .014, press=bark)
    tine([(.085, 1.37, -.56), (.13, 1.4, -.7), (.15, 1.5, -.82), (.13, 1.62, -.86)], .026)
    tine([(.15, 1.46, -.5), (.24, 1.49, -.6), (.29, 1.58, -.7)], .022)
    tine([(.31, 1.63, -.4), (.42, 1.66, -.5), (.49, 1.77, -.6), (.48, 1.88, -.64)], .025)
    tine([(.415, 1.86, -.42), (.52, 1.93, -.4), (.58, 2.06, -.42)], .023)
    tine([(.41, 2.0, -.48), (.33, 2.08, -.42), (.28, 2.2, -.42)], .018)
    return neck, thick, {"Skin": (skin.rough(.0022), 8000), "Horn": (horns, 3600), "Eye": (eyes, 240)}, (.5, .86)


def Raptor():
    skin, beak, eyes, tongue = (Clay() for _ in range(4))
    neck, thick = [(0, .28, .3), (0, .4, -.02), (0, .62, -.32), (0, .88, -.5), (0, 1.08, -.57), (0, 1.16, -.66)], [.24, .265, .25, .2, .165, .15]
    skin.tube(neck, thick, press=lambda t, a, x, y, z: feathers(-t * 15, a * 6 / math.pi) * .045)
    skin.egg((0, 1.175, -.69), (.142, .132, .185), (-10, 0, 0), .06, press=lambda px, py, pz, x, y, z: feathers(pz * 14, np.arctan2(px, py) * 3.2) * .022)
    skin.egg((.09, 1.13, -.74), (.06, .075, .1), k=.04)
    # The brow that makes it look so stern
    skin.tube([(.045, 1.262, -.885), (.1, 1.268, -.82), (.142, 1.258, -.73), (.15, 1.24, -.64)], [.018, .032, .032, .018], .018)
    eye(eyes, skin, (.112, 1.208, -.795), (.82, .02, -.57), .05, slit=False, angry=.7)
    # Feathers that stand up at the back of its head
    for i, (x, y, l) in enumerate(((0, 1.3, .3), (.05, 1.28, .27), (.09, 1.24, .24), (.115, 1.18, .22), (.12, 1.11, .2))):
        leaf(skin, (x, y - .01, -.6), (x * 1.75, y + .1 - .03 * i, -.6 + l), .045, (x * 5 + .01, 1, .3), thick=.016, ribs=9, bend=.03)
    beak.tube([(0, 1.165, -.82), (0, 1.185, -.93), (0, 1.155, -1.03), (0, 1.075, -1.09), (0, .985, -1.08)], [.085, .07, .052, .03, .004], .01, wide=.74, press=lambda t, a, x, y, z: np.exp(-(a / .5) ** 2) * .006)
    beak.tube([(.0, 1.175, -.84), (0, 1.2, -.9), (0, 1.19, -.95)], [.08, .062, .036], .02, wide=.92)
    beak.egg((.048, 1.195, -.92), (.013, .011, .024), (15, 12, 0), .008, carve=True)
    beak.tube([(.055, 1.085, -.8), (.05, 1.1, -.95), (.03, 1.085, -1.06)], [.012, .012, .008], .012)
    beak.tube([(0, 1.08, -.8), (0, 1.035, -.93), (0, 1.02, -1.02)], [.062, .043, .008], .01, wide=.9)
    beak.egg((0, 1.073, -.95), (.04, .02, .13), (-12, 0, 0), .01, carve=True)
    tongue.tube([(0, 1.07, -.82), (0, 1.065, -.93), (0, 1.075, -1.0)], [.024, .02, .004], .006, wide=1.3)
    # Wings that sweep back along the hull, in three layers
    shoulder = Vector((.2, .55, -.12))
    skin.tube([tuple(shoulder + Vector((-.06, -.06, 0))), (.36, .74, .0), (.55, .92, .14), (.68, 1.0, .32)], [.11, .085, .06, .03], .05, press=lambda t, a, x, y, z: feathers(-t * 8, a * 4 / math.pi) * .016)
    arm = spline([tuple(shoulder), (.36, .74, .0), (.55, .92, .14), (.7, 1.02, .34)])
    facing = Vector((.62, -.35, -.6))
    for layer, (many, long, wide, lift) in enumerate(((9, .56, .062, 0), (9, .36, .056, .022), (10, .19, .045, .042))):
        for i in range(many):
            t = i / (many - 1)
            p = Vector(arm[int(t * (len(arm) - 1))]) + facing.normalized() * lift
            way = Vector((.1 + .5 * t, -.42 + 1.02 * t, 1.0 - .2 * t)).normalized()
            l = long * (.8 + .55 * t if layer == 0 else 1)
            leaf(skin, p, p + way * l, wide, facing, k=.006, thick=.013, ribs=12, bend=-.05 * l)
    return neck, thick, {"Skin": (skin.rough(.002), 11000), "Horn": (beak, 1100), "Eye": (eyes, 260), "Tongue": (tongue, 120)}, (.45, .8)


def Ram():
    skin, horns, eyes = (Clay() for _ in range(3))
    neck, thick = [(0, .28, .3), (0, .4, -.02), (0, .6, -.28), (0, .84, -.44), (0, 1.02, -.5), (0, 1.1, -.58)], [.24, .27, .265, .22, .17, .145]

    def wool(x, y, z, size=.062):
        d = bumps(x, y, z, size)
        return np.clip(1 - d * 1.15, 0, 1) ** .55 * .036 + np.sin(d * 21) * .0045
    skin.tube(neck, thick, press=lambda t, a, x, y, z: wool(x, y, z))
    skin.egg((0, 1.13, -.64), (.128, .12, .16), (-15, 0, 0), .06)
    # The broad, bent nose
    skin.tube([(0, 1.16, -.68), (0, 1.115, -.85), (0, 1.005, -1.0), (0, .925, -1.08)], [.112, .098, .08, .062], .05, wide=1.02)
    skin.tube([(0, 1.02, -.62), (0, .955, -.82), (0, .89, -1.0)], [.1, .066, .044], .045)
    skin.egg((.085, 1.04, -.68), (.05, .11, .11), (30, 0, 0), .05)
    skin.egg((.036, .96, -1.105), (.028, .024, .03), (-40, 0, 0), .02)
    skin.tube([(.018, .952, -1.146), (.044, .972, -1.13), (.055, .985, -1.1)], [.008, .011, .006], .009, carve=True)
    skin.tube([(0, .905, -1.14), (.045, .9, -1.09), (.072, .925, -.98), (.078, .945, -.9)], [.007, .0075, .0075, .004], .01, carve=True)
    for i in range(3):
        skin.tube([(.03, 1.075 - .05 * i, -.975 - .045 * i), (.075, 1.05 - .05 * i, -.94 - .045 * i), (.085, 1.0 - .045 * i, -.92 - .045 * i)], [.004, .008, .003], .012)
    skin.tube([(.07, 1.19, -.8), (.115, 1.2, -.72), (.125, 1.17, -.62)], [.02, .034, .024], .025)
    eye(eyes, skin, (.108, 1.143, -.742), (.9, .02, -.42), .042, angry=.55)
    # Wool on its forehead
    for x, y, z, r in ((0, 1.255, -.66, .075), (.06, 1.24, -.62, .065), (0, 1.24, -.76, .05), (.045, 1.215, -.76, .04), (0, 1.2, -.54, .1)):
        skin.egg((x, y, z), (r, r * .8, r), k=.02, press=lambda px, py, pz, x, y, z: wool(x, y, z, .045) * .8)
    leaf(skin, (.14, 1.12, -.56), (.33, 1.0, -.6), .05, (.2, .45, -.8), thick=.022, ribs=3, k=.02)
    curl = []
    for i in range(26):
        t = i / 25
        a, r = t * TAU * 1.42 + .35, .25 * (1 - t) ** .8 + .045
        curl.append((.1 + .3 * t ** .8, 1.09 + math.cos(a) * r, -.5 + math.sin(a) * r))
    horns.tube(curl, [.088, .085, .075, .06, .042, .022, .005], .01, steps=3, wide=.9, press=lambda t, a, x, y, z: (np.abs(np.sin(t * 34 * math.pi)) ** .55 - .6) * .013 * (1.1 - t) + np.exp(-(a / .5) ** 2) * .01 * (1 - t))
    return neck, thick, {"Skin": (skin.rough(.002), 9000), "Horn": (horns, 3000), "Eye": (eyes, 240)}, (.5, .8)


def Shark():
    skin, teeth, eyes, gums = (Clay() for _ in range(4))
    neck, thick = [(0, .3, .34), (0, .44, -.02), (0, .62, -.32), (0, .76, -.62), (0, .84, -.92), (0, .87, -1.2), (0, .875, -1.42)], [.225, .3, .325, .3, .235, .15, .03]
    skin.tube(neck, thick, wide=.92, press=lambda t, a, x, y, z: (noise(x * 3, y * 3, z, .1) - .5) * .008)
    # A sharp edge between its back and its belly
    skin.tube([(.27, .44, -.1), (.3, .64, -.4), (.27, .76, -.7), (.2, .82, -.98), (.1, .855, -1.24)], [.01, .03, .032, .028, .012], .07)
    # The mouth is cut out below the snout, and the jaw hangs under that.
    skin.egg((0, .6, -.93), (.215, .1, .3), (-14, 0, 0), .025, carve=True)
    skin.egg((0, .66, -1.12), (.15, .055, .16), (-20, 0, 0), .025, carve=True)
    skin.tube([(.19, .56, -.62), (.185, .5, -.78), (.13, .465, -.95), (.05, .455, -1.05), (0, .455, -1.065)], [.075, .06, .05, .046, .045], .03)
    skin.egg((0, .5, -.72), (.17, .06, .2), (-10, 0, 0), .05)
    skin.egg((.21, .62, -.62), (.05, .1, .1), (20, 0, 0), .05)
    gums.tube([(.185, .715, -.72), (.178, .7, -.86), (.145, .708, -1.0), (.085, .73, -1.12), (0, .745, -1.17)], [.02, .024, .024, .023, .022], .012)
    gums.tube([(.175, .565, -.72), (.158, .54, -.86), (.105, .515, -.98), (0, .505, -1.045)], [.02, .021, .021, .02], .012)
    gums.egg((0, .545, -.82), (.1, .03, .15), (-12, 0, 0), .02)
    for row, (line, high, many, size) in enumerate((([(.185, .7, -.74), (.178, .682, -.87), (.145, .69, -1.01), (.085, .712, -1.13), (0, .727, -1.18)], -1, 7, .08), ([(.17, .58, -.76), (.155, .558, -.88), (.1, .533, -1.0), (0, .523, -1.06)], 1, 6, .066))):
        s = spline(line)
        for i in range(many):
            t = (i + .35) / many
            p = Vector(s[int(t * (len(s) - 1))])
            tall = size * (.65 + .5 * t)
            o = Vector((p.x, 0, p.z + .8)).normalized()
            along = Vector((0, 1, 0)).cross(o)
            leaf(teeth, p - Vector((0, high * .012, 0)), p + Vector((0, high * tall * 1.15, 0)) + o * .004, .029 + .008 * t, o, k=.002, thick=.012, ribs=0, fang=True)
            if i % 2 == 0:
                leaf(teeth, p - o * .028 - Vector((0, high * .012, 0)), p - o * .04 + Vector((0, high * tall * .75, 0)), .022, o, k=.002, thick=.01, ribs=0, fang=True)
    # Gills, nostrils, scars
    for i in range(5):
        z = -.4 + .062 * i
        skin.tube([(.33, .73 - .035 * i - .03, z), (.345, .64 - .035 * i, z - .025), (.32, .53 - .035 * i, z + .012)], [.004, .013, .004], .014, carve=True)
        skin.tube([(.34, .73 - .035 * i, z + .022), (.35, .64 - .035 * i, z), (.325, .54 - .035 * i, z + .034)], [.004, .013, .004], .014)
    skin.tube([(.085, .82, -1.24), (.115, .815, -1.2), (.12, .835, -1.17)], [.007, .011, .005], .012, carve=True)
    for a, b in (((.1, 1.07, -.62), (.2, .96, -.86)), ((.13, 1.05, -.58), (.235, .92, -.78))):
        skin.tube([a, b], [.007, .004], .012, carve=True)
    for i in range(26):
        t = i / 26
        skin.egg((.05 + .11 * ((i * 7) % 5) / 5, .87 + .02 * ((i * 3) % 4), -1.02 - .27 * ((i * 11) % 26) / 26), (.0055,) * 3, k=.004, carve=True)
    skin.tube([(.12, .945, -.98), (.185, .93, -.9), (.21, .91, -.8)], [.012, .024, .014], .03)
    eye(eyes, skin, (.2, .885, -.9), (.92, .15, -.36), .044, slit=False, angry=.6)
    leaf(skin, (0, .9, -.42), (0, 1.42, .06), .2, (1, 0, 0), thick=.036, ribs=0, k=.05)
    leaf(skin, (.22, .52, -.36), (.78, .28, .1), .15, (.35, .9, .1), thick=.032, ribs=0, k=.05)
    return neck, thick, {"Skin": (skin.rough(.0018), 8000), "Tooth": (teeth, 2000), "Eye": (eyes, 240), "Tongue": (gums, 900)}, (.3, .42)


def Kraken():
    skin, cups, eyes, beak = (Clay() for _ in range(4))
    neck, thick = [(0, .3, .34), (0, .42, .0), (0, .56, -.22), (0, .72, -.36), (0, .86, -.42)], [.22, .24, .24, .22, .2]
    warts = lambda x, y, z: np.clip(.42 - bumps(x, y, z, .075), 0, 1) * .05 + (noise(x, y, z, .04) - .5) * .008
    skin.tube(neck, thick, press=lambda t, a, x, y, z: warts(x, y, z))
    # The mantle, which leans back
    folds = lambda px, py, pz, x, y, z: warts(x, y, z) + np.sin(np.arctan2(px, -pz) * 11 + noise(x, y, z, .12) * 3) * .008 * np.clip(-py / .3 + .3, 0, 1)
    skin.egg((0, 1.42, -.26), (.235, .4, .25), (22, 0, 0), .06, press=folds)
    skin.egg((0, 1.06, -.45), (.225, .2, .2), k=.08, press=lambda px, py, pz, x, y, z: warts(x, y, z))
    leaf(skin, (.16, 1.5, -.16), (.46, 1.78, .06), .13, (.3, -.2, -1), thick=.024, ribs=9, k=.04)
    # Eyes that stand out, under heavy brows
    skin.egg((.165, 1.1, -.55), (.085, .085, .085), k=.04)
    eye(eyes, skin, (.188, 1.105, -.6), (.72, .05, -.7), .064, angry=.75, lids=.3)
    skin.tube([(.06, 1.16, -.65), (.15, 1.2, -.67), (.24, 1.18, -.58), (.27, 1.12, -.48)], [.024, .036, .034, .015], .03, press=lambda t, a, x, y, z: warts(x, y, z) * .6)
    for i in range(3):
        skin.tube([(.07 + .02 * i, 1.0 - .035 * i, -.65), (.16 + .02 * i, .985 - .035 * i, -.63), (.235, 1.0 - .035 * i, -.53)], [.004, .012, .004], .014)
    beak.tube([(0, .9, -.6), (0, .87, -.7), (0, .79, -.74)], [.06, .046, .004], .008, wide=.8)
    beak.tube([(0, .8, -.6), (0, .775, -.68), (0, .8, -.72)], [.05, .032, .004], .008, wide=.85)
    # Arms hold on to the bow or reach out, and all curl up at their ends.
    for i, (a, far, low, curl, turns) in enumerate(((.22, .62, .5, .13, 1.15), (.62, .8, .3, .12, 1.3), (1.12, .62, .52, .11, 1.2), (1.7, .7, .34, .1, 1.1))):
        way = Vector((math.sin(a), 0, -math.cos(a)))
        start = Vector((0, .84 - .03 * i, -.46)) + way * .1
        keys = [tuple(start), tuple(start + way * .16 + Vector((0, -.1, 0))), tuple(Vector((0, low + .1, -.44)) + way * far * .55), tuple(Vector((0, low, -.44)) + way * far * .85)]
        c = Vector((0, low + curl, -.44)) + way * far * .95
        for j in range(1, 13):
            t = j / 12
            q, r = -math.pi / 2 + t * TAU * turns, curl * (1 - .8 * t)
            keys.append(tuple(c + way * math.cos(q) * r + Vector((0, math.sin(q) * r, 0)) + way.cross(Vector((0, 1, 0))) * (.05 * t)))
        thin = [.1, .088, .078, .066, .055, .045, .034, .024, .012, .005]
        skin.tube(keys, thin, .035, steps=5, press=lambda t, a, x, y, z: warts(x, y, z) * .5 * (1 - t) + np.sin(t * 90) * .0025)
        line, side = spline(keys, 5), way.cross(Vector((0, 1, 0)))
        grad = np.gradient(line, axis=0)
        for j in range(17):
            t = .2 + .74 * (j / 16) ** .92
            k = int(t * (len(line) - 1))
            v = Vector(grad[k]).normalized()
            below = v.cross(side).normalized()
            # The outer side of the curl, where they can be seen
            below = below if below @ (Vector(line[k]) - c) > 0 else -below
            r = np.interp(t, np.linspace(0, 1, len(thin)), thin)
            for s in (-1, 1):
                p = Vector(line[k]) + below * r * .86 + side * s * r * .42
                size = r * .33 + .002
                cups.egg(tuple(p), (size,) * 3, k=.004)
                cups.egg(tuple(p + below * size * .95), (size * .55,) * 3, k=.004, carve=True)
    return neck, thick, {"Skin": (skin.rough(.002), 11500), "Tooth": (cups, 4200), "Horn": (beak, 260), "Eye": (eyes, 300)}, (.2, .3)


# --- Out of it -------------------------------------------------------------------------------------

COLORS = {"Skin": (.62, .36, .18), "Horn": (.75, .62, .4), "Tooth": (.9, .85, .7), "Eye": (.9, .5, .05), "Pupil": (.01, .01, .01), "Tongue": (.6, .08, .08), "Base": (.22, .12, .06), "Trim": (.85, .6, .15)}


def dressed(name, things, colors, rough):
    """Gives them colors, and what their picture says about their shape."""
    picture = bpy.data.images[name]
    for thing in things:
        for m in thing.data.materials:
            nodes, links = m.node_tree.nodes, m.node_tree.links
            nodes.clear()
            tex, end, ground, split, join, turn = (nodes.new('ShaderNode' + k) for k in ('TexImage', 'OutputMaterial', 'BsdfPrincipled', 'SeparateColor', 'CombineColor', 'NormalMap'))
            tex.image = picture
            links.new(tex.outputs[0], split.inputs[0])
            flip = nodes.new('ShaderNodeMath')
            flip.operation, flip.inputs[0].default_value = 'SUBTRACT', 1
            links.new(split.outputs[2], flip.inputs[1])
            links.new(split.outputs[0], join.inputs[0]), links.new(flip.outputs[0], join.inputs[1]), links.new(split.outputs[1], join.inputs[2])
            turn.space = 'OBJECT'
            links.new(join.outputs[0], turn.inputs[1])
            links.new(turn.outputs[0], ground.inputs['Normal'])
            part = thing.name.split('-')[1].split('.')[0]
            color = colors.get(part, (.5, .1, .1))
            mix = nodes.new('ShaderNodeMix')
            mix.data_type = 'RGBA'
            mix.inputs[6].default_value, mix.inputs[7].default_value = (*[c * .12 for c in color], 1), (*color, 1)
            links.new(tex.outputs[1], mix.inputs[0])
            links.new(mix.outputs[2], ground.inputs['Base Color'])
            ground.inputs['Roughness'].default_value = rough
            links.new(ground.outputs[0], end.inputs[0])
        thing.hide_render = "Crest" in thing.name and "Crest1" not in thing.name


def emblem(name, things, size=512):
    """The same creature as a painter puts it on a sail: with an outline, three tones and hatching between them, over a disc with a rope around it.
    Red is how light the paint is, green where the creature is, and alpha where there is any paint."""
    gray = lambda v: (v, v, v)
    dressed(name, things, {"Skin": gray(.62), "Horn": gray(.95), "Tooth": gray(1), "Eye": gray(1), "Pupil": gray(0), "Tongue": gray(.25), "Crest1": gray(.4)}, .9)
    for thing in things:
        thing.hide_render = thing.name.split("-")[1].split(".")[0] in ("Base", "Trim", "Crest2", "Crest3", "Crest4")
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 48
    scene.render.film_transparent = True
    scene.render.image_settings.color_mode = 'RGBA'
    scene.view_settings.view_transform = 'Standard'
    scene.render.resolution_x = scene.render.resolution_y = size * 2
    a = math.radians({"Kraken": 90, "Shark": 28, "Raptor": 24}.get(name, 16))
    way = Vector((math.cos(a), math.sin(a), .06)).normalized()
    camera = bpy.data.objects.new("Camera", bpy.data.cameras.new("Camera"))
    camera.rotation_euler = (-way).to_track_quat('Z', 'Y').to_euler() if False else way.to_track_quat('Z', 'Y').to_euler()
    camera.data.type = 'ORTHO'
    scene.collection.objects.link(camera)
    scene.camera = camera
    turn = camera.rotation_euler.to_matrix().transposed()
    foot, torn = Vector((0, -.36, .14)), 0 if name == "Kraken" else .5
    shown = np.array([turn @ v.co for t in things if not t.hide_render for v in t.data.vertices if (v.co - foot).length > torn])
    low, high = shown.min(0), shown.max(0)
    span = max(high[0] - low[0], high[1] - low[1]) / .93
    camera.data.ortho_scale = span
    camera.location = turn.transposed() @ Vector(((low[0] + high[0]) / 2, (low[1] + high[1]) / 2, 6))
    sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", 'SUN'))
    sun.data.energy, sun.data.angle = 3.2, .02
    sun.rotation_euler = (turn.transposed() @ Vector((.35, .8, .55))).to_track_quat('Z', 'Y').to_euler()
    scene.collection.objects.link(sun)
    scene.world = bpy.data.worlds.new("World")
    scene.world.color = (0, 0, 0)
    scene.render.filepath = os.path.join(HERE, "emblem.png")
    bpy.ops.render.render(write_still=True)
    shot = bpy.data.images.load(scene.render.filepath)
    n = size * 2
    p = np.array(shot.pixels[:], F).reshape(n, n, 4)
    bpy.data.images.remove(shot)
    os.remove(scene.render.filepath)

    def blurred(m, r):
        for axis in (0, 1):
            c = np.cumsum(np.pad(m, [(r + 1, r) if i == axis else (0, 0) for i in (0, 1)], mode='edge'), axis)
            k = 2 * r + 1
            m = (np.take(c, range(k, c.shape[axis]), axis) - np.take(c, range(0, c.shape[axis] - k), axis)) / k
        return m
    y, x = np.mgrid[0:n, 0:n].astype(F)
    # The neck ends in three tongues, as if it was torn off
    from bpy_extras.object_utils import world_to_camera_view
    f = world_to_camera_view(scene, camera, foot)
    fx, fy = f.x * n, f.y * n
    away, round_ = np.hypot(x - fx, y - fy) * span / n, np.arctan2(y - fy, x - fx)
    solid = blurred(((p[..., 3] > .5) & (away > torn + (.06 * np.sin(round_ * 11) if torn else -1))).astype(F), 3) > .5
    inner = blurred(solid.astype(F), 7) > .93
    tone = p[..., 0]
    tone = blurred(tone, 1)
    fine = tone - blurred(tone, 9)
    hatch = np.sin((x * .8 - y) * TAU / 17)
    light = np.where(tone > .5, 1., np.where(tone > .3, np.where(hatch > .25, .62, 1), np.where(tone > .14, np.where(hatch > -.35, .35, .8), .16)))
    light = np.where(fine < -.075, .1, light)
    light = np.where(solid & ~inner, .04, light)
    # The disc, and the rope around it
    cx = cy = n / 2
    r, a2 = np.hypot(x - cx, y - cy) / (n / 2), np.arctan2(y - cy, x - cx)
    rope = np.abs(r - .84) / .06
    twist = np.sin(a2 * 44 + (r - .84) * 34)
    under = np.where(rope < 1, np.where((rope > .8) | (twist > .72), .08, .75 + .25 * (1 - rope)), np.where(np.abs(r - .73) < .008, .2, 1.))
    disc = r < .9
    halo = blurred(solid.astype(F), 9) > .04
    under = np.where(halo & disc, .1, under)
    red = np.where(solid, light, under)
    rope_too = solid | ((rope < 1) & ~(halo & disc))
    small = lambda m: m.astype(F).reshape(size, 2, size, 2).mean((1, 3))
    picture = np.stack([small(red), small(rope_too), small(disc), small(disc | solid)], -1)
    done = bpy.data.images.new(name + "-emblem", size, size, alpha=True)
    done.colorspace_settings.name = 'Non-Color'
    done.alpha_mode = 'CHANNEL_PACKED'
    done.pixels[:] = picture.ravel()
    done.filepath_raw = os.path.join(HERE, f"emblem-{name.lower()}.png")
    done.file_format = 'PNG'
    done.save()
    for thing in (camera, sun):
        bpy.data.objects.remove(thing)
    for thing in things:
        thing.hide_render = False


def look(folder, name, things):
    """Pictures from two sides, in the light of a workshop."""
    dressed(name, things, COLORS, .35)
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 24
    scene.render.film_transparent = False
    scene.render.resolution_x = scene.render.resolution_y = 700
    camera = bpy.data.objects.new("Camera", bpy.data.cameras.new("Camera"))
    scene.collection.objects.link(camera)
    scene.camera = camera
    camera.data.lens = 60
    sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", 'SUN'))
    sun.data.energy, sun.data.angle = 3.5, .1
    sun.rotation_euler = (math.radians(48), math.radians(20), math.radians(30))
    scene.collection.objects.link(sun)
    scene.world = bpy.data.worlds.new("World")
    scene.world.use_nodes = True
    scene.world.node_tree.nodes['Background'].inputs[0].default_value = (.45, .55, .7, 1)
    seen = np.array([v.co for t in things if not t.hide_render for v in t.data.vertices])
    middle, far = Vector((seen.min(0) + seen.max(0)) / 2), float((seen.max(0) - seen.min(0)).max())
    for side, way in (("side", Vector((3.6, 1.2, .9))), ("front", Vector((1.6, -3.4 if name in ("Drum", "Bellows", "Heart", "Stand", "Rosette", "Skull", "Sunface") else 3.4, .8)))):
        way = way.normalized() * far * 2.1
        camera.location = middle + way
        camera.rotation_euler = (-way).to_track_quat('-Z', 'Y').to_euler()
        scene.render.filepath = os.path.join(folder, f"{name.lower()}-{side}.png")
        bpy.ops.render.render(write_still=True)
    for thing in (camera, sun):
        bpy.data.objects.remove(thing)
    for thing in things:
        thing.hide_render = False


def saved(name, things):
    for thing in things:
        thing.data.materials.clear()
        thing.hide_render = False
    bpy.ops.object.select_all(action='DESELECT')
    for thing in things:
        thing.select_set(True)
    bpy.ops.export_scene.gltf(filepath=os.path.join(HERE, name.lower() + ".glb"), use_selection=True, export_format='GLB', export_yup=True, export_animations=False, export_materials='NONE')
    for thing in things:
        bpy.data.objects.remove(thing)


def main():
    for make in (Serpent, Stag, Raptor, Ram, Shark, Kraken):
        if opt('--only') and make.__name__ not in opt('--only').split(','):
            continue
        began = time.time()
        bpy.ops.wm.read_factory_settings(use_empty=True)
        pupils.clear()
        neck, thick, parts, (first, last) = make()
        dark = Clay()
        for at, size, turn in pupils:
            dark.egg(at, size, turn, k=.002)
        parts["Pupil"] = (dark, 100)
        wood, trim = base(neck, thick[1])
        parts |= {"Base": (wood, 2400), "Trim": (trim, 700)} | crests(neck, thick, first, last)
        things = finished(make.__name__, parts)
        emblem(make.__name__, things)
        if opt('--look'):
            look(opt('--look'), make.__name__, things)
        saved(make.__name__, things)
        print(f"[figures] {make.__name__} took {time.time() - began:.0f} s", flush=True)


if __name__ == "__main__":
    main()
