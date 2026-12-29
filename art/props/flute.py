"""A flute cut from reed: a mouthpiece, two bindings of cord, and holes that somebody burned into it. Its far end is at -Z, and the hand holds it at the origin.

    blender --background --factory-startup --python art/props/flute.py

writes flute.glb beside this file. "-- --bake art --only flute" with the game then makes game/assets/models/flute.res from that.
"""
import bpy, math, os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
TAU, SIDES = math.tau, 14
# What the materials look like in Blender only. The game has its own, by these names.
LOOKS = {"Reed": (.72, .6, .28), "Cord": (.5, .16, .1), "Dark": (.06, .04, .03)}
parts = {}


def out(v):
    """From the game's directions to Blender's."""
    return (v[0], -v[2], v[1])


def add(name, points, faces, color=1.0, smooth=True):
    all_points, all_faces = parts.setdefault(name, ([], []))
    first = len(all_points)
    all_points += points
    all_faces += [([first + c for c in corners], uvs, color, smooth) for corners, uvs in faces]


def turned(name, profile, sides=SIDES, color=1.0, wave=None):
    """A line of (radius, z) turned around Z, from the mouth to the far end."""
    points, faces, along = [], [], 0.0
    for i, (r, z) in enumerate(profile):
        for k in range(sides):
            a = k * TAU / sides
            rr = r * (wave(a, z) if wave else 1)
            points.append((math.cos(a) * rr, math.sin(a) * rr, z))
        if i:
            was, along = along, along + math.dist(profile[i - 1], profile[i])
            for k in range(sides):
                n, a, b = (k + 1) % sides, (i - 1) * sides, i * sides
                faces.append(([a + k, a + n, b + n, b + k], [(k / sides, was * 8), ((k + 1) / sides, was * 8), ((k + 1) / sides, along * 8), (k / sides, along * 8)]))
    add(name, points, faces, color)


def disc(name, x, y, z, rx, rz, color=1.0, sides=10):
    """Flat, and looking up."""
    ring = [(math.cos(k * TAU / sides), math.sin(k * TAU / sides)) for k in range(sides)]
    add(name, [(x + c * rx, y, z - s * rz) for c, s in ring], [(list(range(sides)), [(c * .5 + .5, s * .5 + .5) for c, s in ring])], color)


# The reed: a flat beak for the lips, knots where it grew, and an end that is open.
def beak(a, z):
    return 1 - max(0, (z - .085) / .05) * (.62 if math.sin(a) > 0 else .15) * abs(math.sin(a))


turned("Reed", [(.0125, .135), (.0145, .13), (.0155, .1), (.016, .07), (.0162, .03), (.0163, .012), (.0178, .004), (.0166, -.006), (.0164, -.05), (.0166, -.11), (.0184, -.119), (.0168, -.13),
                (.0166, -.2), (.017, -.25), (.0188, -.259), (.0172, -.27), (.0178, -.31), (.0192, -.325), (.0186, -.332), (.0138, -.33), (.013, -.29)], wave=beak)
turned("Dark", [(.0131, -.292), (.0004, -.291)])
turned("Dark", [(.0004, .1335), (.0085, .1352)], color=.7, wave=lambda a, z: .55 if abs(math.sin(a)) > .5 else 1)
# The slit that makes the tone, and six holes, burned a little darker around them
disc("Dark", 0, .0152, .072, .0055, .0075)
for z in (-.03, -.06, -.09, -.155, -.185, -.215):
    disc("Dark", 0, .0174, z, .0052, .0056)
# Cord wound around it, five times each
for start, wide in ((.052, .0172), (-.232, .0178), (-.286, .0188)):
    line = []
    for k in range(5):
        z = start - k * .0034
        line += [(wide - .0012, z), (wide + .0012, z - .0009), (wide + .0012, z - .0024), (wide - .0012, z - .0033)]
    turned("Cord", line, 10)
# What is left of the longest cord hangs down, with a wooden bead.
if True:
    path = [Vector((.004, -.0185, -.299)), Vector((.009, -.036, -.302)), Vector((.011, -.06, -.3)), Vector((.0095, -.082, -.299))]
    points, faces = [], []
    for j, p in enumerate(path):
        points += [tuple(p + Vector((math.cos(k * TAU / 5) * .0017, 0, math.sin(k * TAU / 5) * .0017))) for k in range(5)]
        if j:
            faces += [([(j - 1) * 5 + k, (j - 1) * 5 + (k + 1) % 5, j * 5 + (k + 1) % 5, j * 5 + k], [(0, 0), (1, 0), (1, 1), (0, 1)]) for k in range(5)]
    add("Cord", points, faces)
    ball, sides = [], 8
    rows = [(math.sin(j * math.pi / 5) * .0075, math.cos(j * math.pi / 5) * .0075) for j in range(6)]
    points = [(.0095 + math.cos(k * TAU / sides) * max(r, 1e-4), -.0875 + h, -.299 + math.sin(k * TAU / sides) * max(r, 1e-4)) for r, h in rows for k in range(sides)]
    faces = [([j * sides + k, j * sides + (k + 1) % sides, (j + 1) * sides + (k + 1) % sides, (j + 1) * sides + k], [(0, 0), (1, 0), (1, 1), (0, 1)]) for j in range(5) for k in range(sides)]
    add("Reed", points, faces, .62)

bpy.ops.wm.read_factory_settings(use_empty=True)
mesh, points, faces, slots = bpy.data.meshes.new("flute"), [], [], []
for name in LOOKS:
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = (*LOOKS[name], 1)
    slots.append(mat)
    mesh.materials.append(mat)
flat = []
for slot, name in enumerate(LOOKS):
    first = len(points)
    points += parts[name][0]
    flat += [([first + c for c in corners], uvs, color, smooth, slot) for corners, uvs, color, smooth in parts[name][1]]
mesh.from_pydata([out(p) for p in points], [], [f[0] for f in flat])
layer, colors = mesh.uv_layers.new(name="uv"), mesh.color_attributes.new("color", 'FLOAT_COLOR', 'CORNER')
for poly, (_, uvs, color, smooth, slot) in zip(mesh.polygons, flat):
    poly.material_index, poly.use_smooth = slot, smooth
    for loop, uv in zip(poly.loop_indices, uvs):
        layer.data[loop].uv = uv
        colors.data[loop].color = (color, color, color, 1)
mesh.validate()
# All faces look outward, except where it is hollow.
import bmesh
b = bmesh.new()
b.from_mesh(mesh)
bmesh.ops.recalc_face_normals(b, faces=[f for f in b.faces if f.material_index != 2])
for f in b.faces:
    if f.material_index == 2:
        up = f.calc_center_median()
        # Holes look up, the inside to its end and the mouth to the player.
        want = Vector((0, 0, 1)) if up.z > .012 else Vector((0, 1 if up.y > .2 else -1, 0))
        if f.normal.dot(want) < 0:
            f.normal_flip()
b.to_mesh(mesh)
thing = bpy.data.objects.new("flute", mesh)
bpy.context.scene.collection.objects.link(thing)
bpy.ops.export_scene.gltf(filepath=os.path.join(HERE, "flute.glb"), export_format='GLB', export_vertex_color='ACTIVE', export_all_vertex_colors=False, export_yup=True, export_animations=False)
mesh.calc_loop_triangles()
print(f"[prop] flute: {len(mesh.loop_triangles)} triangles")
