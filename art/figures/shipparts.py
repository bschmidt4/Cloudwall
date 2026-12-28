"""
Sculpts the other ship parts that are only found: barrels and carriages of cannons, engines, and the stands and hubs of wheels.

  blender --background --factory-startup --python art/figures/shipparts.py [-- --only LongGun,Drum] [--look folder]

It works as figures.py does, whose clay it uses. A barrel points to -Z from what it turns around, a carriage stands below that, an engine stands on
the ground, and a hub looks to +Z.
"""
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from figures import *

ring = lambda r, n=12, start=0.: [(math.sin(a) * r, math.cos(a) * r) for a in np.linspace(start, math.pi - start, n)]


def around(clay, axis, at, r, n, size, k=.003, first=0., flat=1.):
    """Rivets or beads in a ring, of which the right half is needed."""
    for i in range(n):
        a = (i + first) / n * TAU
        p = [0., 0., 0.]
        u, v = {0: (2, 1), 1: (0, 2), 2: (0, 1)}[axis]
        p[u], p[v] = math.sin(a) * r, math.cos(a) * r
        p = np.array(p) + at
        if p[0] > -size:
            clay.egg(tuple(p), (size, size, size) if flat == 1 else tuple(size * (flat if i == axis else 1) for i in range(3)), k=k)


def hoop(clay, axis, at, r, thick, k=.006, press=None):
    u, v = {0: (2, 1), 1: (0, 2), 2: (0, 1)}[axis]
    keys = []
    for a in np.linspace(0, TAU, 33) if axis == 0 else np.linspace(0, math.pi, 17):
        p = np.array(at, float)
        p[u] += math.sin(a) * r
        p[v] += math.cos(a) * r
        keys.append(tuple(p))
    clay.tube(keys, [thick], k, steps=2, press=press)


def bolt(clay, at, r, axis=0):
    """A nut on a washer."""
    clay.lathe([(-.012, r * 1.5), (.006, r * 1.5), (.0065, r), (.022, r), (.026, r * .8)], axis, at, k=.003, press=lambda s, a, x, y, z: np.where(s > .0063, np.cos(a * 6) * r * .1, 0))


# --- Cannons --------------------------------------------------------------------------------------

BACK, MOUTH = .45, 1.5


def moulding(z, w, h):
    """A band that is raised in the middle of two thin ones."""
    return lambda s: h * (np.exp(-((s - z) / w) ** 4) + .6 * np.exp(-((s - z - w * 1.9) / (w * .35)) ** 2) + .6 * np.exp(-((s - z + w * 1.9) / (w * .35)) ** 2))


def barrel(outline, bands, relief):
    """outline: from behind (above 0) to the mouth, as in the game."""
    body, trim, dark = Clay(), Clay(), Clay()
    raised = [moulding(*b) for b in bands]
    body.lathe(sorted(outline), press=lambda s, a, x, y, z: sum(m(s) for m in raised) + relief(s, a, x, y, z))
    bore = dict(outline)[-MOUTH] * .56
    body.lathe([(-MOUTH - .1, bore), (-MOUTH + .02, bore * .97), (-MOUTH + .5, bore * .95)], k=.012, carve=True)
    dark.lathe([(-MOUTH + .2, bore * 1.02), (-MOUTH + .26, bore * 1.02)], k=.002)
    # Trunnions, with a ring where they come out
    body.lathe([(0, .062), (.4, .058), (.405, .05)], 0, k=.03)
    trim.lathe([(.36, .074), (.41, .074), (.42, .05), (.43, .02)], 0, k=.004)
    # Behind: a rosette, and a knob on a neck
    r = max(q for s, q in outline if s > 0)
    trim.lathe([(BACK + .04, .05), (BACK + .09, .035), (BACK + .11, .036), (BACK + .14, .068), (BACK + .18, .074), (BACK + .22, .05), (BACK + .245, .02), (BACK + .25, .004)], k=.012,
               press=lambda s, a, x, y, z: np.cos(a * 10) * .004 * (s > BACK + .11))
    for i in range(9):
        a = i / 8 * math.pi
        o = Vector((math.sin(a), math.cos(a), 0))
        leaf(trim, Vector((0, 0, BACK + .05)) + o * .03, Vector((0, 0, BACK + .0)) + o * r * .82, .032, Vector((o.x * .3, o.y * .3, 1)), k=.005, thick=.012, ribs=4)
    # Where it is lit
    body.block((0, r * 1.03, BACK - .12), (.03, .02, .05), k=.01)
    body.lathe([(r - .02, .008), (r + .1, .009)], 1, (0, 0, BACK - .13), k=.004, carve=True)
    # Two fish to lift it by
    q = np.interp(.0, *zip(*[(s, w) for s, w in sorted(outline)]))
    trim.tube([(.06, q - .01, .13), (.066, q + .055, .1), (.066, q + .085, .02), (.066, q + .06, -.07), (.06, q - .005, -.1)], [.026, .024, .021, .018, .014], .012, press=lambda t, a, x, y, z: scales(t * 13, a * 3 / math.pi) * .006)
    trim.egg((.062, q + .012, .125), (.032, .032, .04), k=.02)
    trim.egg((.09, q + .022, .13), (.007,) * 3, k=.002)
    leaf(trim, (.062, q + .005, -.09), (.085, q + .02, -.19), .04, (.2, 1, 0), k=.008, thick=.013, ribs=4)
    leaf(trim, (.066, q + .08, .03), (.066, q + .125, -.05), .022, (1, 0, 0), k=.006, thick=.01, ribs=4)
    return body, trim, dark


def vines(z0, z1, high, waves=2.6, wide=.62):
    """A vine that winds along both sides, with leaves in its bends."""
    def f(s, a, x, y, z):
        t = (s - z0) / (z1 - z0)
        inside = np.clip(np.minimum(t, 1 - t) * 14, 0, 1)
        b = np.abs(a) - math.pi / 2
        way = np.sin(t * waves * TAU) * wide
        stem = np.exp(-((b - way) / .1) ** 2)
        phase = np.mod(t * waves * 2, 1) - .5
        flip = np.where(np.mod(np.floor(t * waves * 2), 2) > .5, 1, -1)
        u, v = phase * .9, (b - flip * wide * -.15) * .55
        r, w = np.hypot(u, v), np.arctan2(v, u)
        rose = np.clip(1 - (r / (.2 + .055 * np.cos(w * 5))) ** 4, 0, 1) ** .5 * (.75 + .4 * np.cos(r * 62)) 
        curl = np.exp(-((r - .27 - .02 * w) / .03) ** 2) * (np.abs(w) < 2.4) * .8
        return high * inside * np.maximum(np.maximum(stem, rose), curl)
    return f


def leaves(z0, z1, many, high):
    """A row of leaves that stand around it."""
    def f(s, a, x, y, z):
        t = np.clip((s - z0) / (z1 - z0), 0, 1)
        fine = 0
        for shift, tall in ((0, 1), (.5, .78)):
            v = np.mod(a / TAU * many + shift, 1) - .5
            half = .47 * np.clip(1 - (t / tall) ** 2.2, 0, 1) ** .6 * (1 - .13 * np.abs(np.sin(t * 16)))
            on = np.clip((half - np.abs(v)) * 9, 0, 1) ** .5
            fine = np.maximum(fine, on * (.55 + .45 * t / tall + .3 * np.exp(-(v / .045) ** 2)) * (t < tall) * (1 if shift == 0 else .72))
        return fine * high * (s * np.sign(z1 - z0) >= z0 * np.sign(z1 - z0))
    return f


def belts(outline):
    """What can be around a barrel: a wreath, a row of spikes, gems, or rope."""
    s, r = (np.array(q) for q in zip(*sorted(outline)))
    at = lambda z: float(np.interp(z, s, r))
    wreath, spikes, gems, rope = Clay(), Clay(), Clay(), Clay()
    for z in (-.42,):
        for i in range(12):
            a = (i + .5) / 12 * math.pi
            o, v = Vector((math.sin(a), math.cos(a), 0)), Vector((math.cos(a), -math.sin(a), 0))
            for side in (-1, 1):
                p = o * (at(z) + .016) + Vector((0, 0, z))
                leaf(wreath, p, p + v * -.075 + Vector((0, 0, side * .05)) + o * .012, .02, o, k=.003, thick=.012, ribs=2)
        hoop(wreath, 2, (0, 0, z), at(z) + .012, .013)
    for i in range(7):
        z = .2 - i * .19
        horn(spikes, [(0, at(z) - .01, z), (0, at(z) + .05, z + .01), (0, at(z) + .1 - .006 * i, z + .05)], .027, 4, .003)
    for z in (-.36, -.86):
        hoop(gems, 2, (0, 0, z), at(z) + .008, .012)
        for i in range(8):
            a = i / 8 * TAU
            if math.sin(a) > -.01:
                gems.egg((math.sin(a) * (at(z) + .02), math.cos(a) * (at(z) + .02), z), (.026,) * 3, k=.003)
    for i in range(5):
        z = -.36 - i * .03
        hoop(rope, 2, (0, 0, z), at(z) + .014, .017, k=.002, press=lambda t, a, x, y, z: np.sin(t * 90 + a) * .003)
    return {"Crest1": (wreath, 900), "Crest2": (spikes, 500), "Crest3": (gems, 700), "Crest4": (rope, 1100)}


CANNON = ((0, -.5, -1.85), (.62, .62, .78), .0068)


def LongGun():
    outline = [(BACK + .05, .07), (BACK, .15), (BACK - .04, .195), (BACK - .1, .196), (.2, .183), (.05, .176), (-.5, .16), (-1.0, .14), (-1.3, .128), (-1.38, .135), (-1.44, .166), (-1.47, .172), (-1.5, .16)]
    wind, foot, crown = vines(-.45, -1.0, .013), leaves(.33, .1, 11, .017), leaves(-1.36, -1.16, 9, .013)
    body, trim, dark = barrel(outline, [(BACK - .07, .022, .016), (.05, .016, .011), (-.36, .018, .012), (-1.08, .014, .01), (-1.4, .012, .01)], lambda *a: wind(*a) + foot(*a) + crown(*a))
    return {"Body": (body, 9000), "Trim": (trim, 2600), "Dark": (dark, 60)} | belts(outline)


def Stout():
    outline = [(BACK + .07, .08), (BACK + .02, .19), (BACK - .04, .27), (BACK - .12, .282), (.1, .27), (-.3, .25), (-.9, .215), (-1.2, .218), (-1.36, .25), (-1.42, .3), (-1.47, .31), (-1.5, .285)]
    foot, crown = leaves(.3, -.12, 9, .024), leaves(-1.3, -.98, 9, .02)

    def flutes(s, a, x, y, z):
        on = np.clip(np.minimum(s + .88, -.4 - s) * 24, 0, 1)
        return on * (np.abs(np.cos((a + s * 2.2 * np.sign(a)) * 6)) ** .6 - .5) * .017
    body, trim, dark = barrel(outline, [(BACK - .08, .028, .02), (-.3, .024, .018), (-.93, .02, .016), (-1.44, .012, .012)], lambda *a: flutes(*a) + foot(*a) + crown(*a))
    # A face on its breech, whose mouth is where the fire goes in
    return {"Body": (body, 9000), "Trim": (trim, 2600), "Dark": (dark, 60)} | belts(outline)


def Dragon():
    outline = [(BACK + .05, .07), (BACK, .16), (BACK - .04, .205), (BACK - .1, .208), (.2, .196), (-.5, .172), (-1.0, .158), (-1.3, .15), (-1.5, .14)]

    def hide(s, a, x, y, z):
        on = np.clip((-.12 - s) * 9, 0, 1) * np.clip((s + 1.2) * 9, 0, 1)
        return on * scales(s * 15, a * 6 / math.pi) * .024
    foot = leaves(.33, .06, 9, .018)
    body, trim, dark = barrel(outline, [(BACK - .07, .022, .016), (-.06, .02, .015)], lambda *a: hide(*a) + foot(*a))
    teeth, eyes = Clay(), Clay()
    # The head holds the mouth of the barrel between its jaws.
    body.egg((0, .1, -1.12), (.205, .15, .24), (-8, 0, 0), .06, press=lambda px, py, pz, x, y, z: scales(pz * 17, np.arctan2(px, py) * 3) * .011 * np.clip((z + 1.2) * 8, 0, 1))
    body.tube([(0, .17, -1.2), (0, .19, -1.4), (0, .185, -1.58), (0, .17, -1.7)], [.13, .105, .088, .062], .045, wide=1.25)
    body.egg((.062, .235, -1.68), (.036, .034, .042), k=.025)
    body.egg((.076, .247, -1.712), (.013, .012, .026), (0, 25, 0), .01, carve=True)
    body.tube([(.045, .27, -1.5), (.12, .275, -1.38), (.175, .27, -1.24), (.19, .24, -1.1)], [.014, .034, .038, .024], .024)
    body.tube([(0, -.13, -1.08), (0, -.2, -1.28), (0, -.235, -1.45), (0, -.235, -1.6)], [.12, .075, .06, .04], .045, wide=1.6)
    body.tube([(.165, .02, -1.12), (.175, -.06, -1.18), (.15, -.14, -1.24)], [.05, .05, .045], .05)
    body.tube([(.155, .105, -1.3), (.14, .1, -1.45), (.115, .095, -1.6), (.05, .1, -1.74), (0, .105, -1.76)], [.02, .021, .021, .021, .02], .018)
    body.tube([(.14, -.155, -1.32), (.115, -.18, -1.45), (.07, -.19, -1.58), (0, -.19, -1.64)], [.017, .018, .018, .017], .014)
    body.lathe([(-1.62, .1), (-1.0, .098)], k=.02, carve=True)
    for i in range(6):
        t = i / 5
        tooth(teeth, (.145 - .06 * t ** 1.7, .1, -1.36 - .36 * t), (.15 - .062 * t ** 1.7, .1 - (.095 if i == 4 else .055), -1.375 - .36 * t), .018 if i == 4 else .014)
        if i < 5:
            tooth(teeth, (.125 - .062 * t ** 1.5, -.17, -1.36 - .24 * t), (.128 - .062 * t ** 1.5, -.105, -1.37 - .24 * t), .013)
    eye(eyes, body, (.158, .2, -1.3), (.85, .15, -.5), .036, angry=.5)
    horn(trim, [(.1, .24, -1.08), (.17, .34, -.94), (.2, .4, -.74), (.18, .47, -.58)], .046, 13, .006)
    for i, y in enumerate((.1, .01, -.08)):
        horn(trim, [(.17, y, -1.02), (.235, y + .01, -.93), (.27, y + .04 - .02 * i, -.82)], .024, 5, .003)
        leaf(body, (.15, y - .03, -1.0), (.27, y - .03, -.84), .05, (.6, .1, -.4), thick=.012)
    return {"Body": (body, 11500), "Trim": (trim, 3000), "Dark": (dark, 60), "Tooth": (teeth, 700), "Eye": (eyes, 200)} | belts(outline)


def wheel_of(wood, iron, at, r, thick):
    wood.lathe([(-thick, r * .97), (thick, r * .97)], 0, at, k=.006, press=lambda s, a, x, y, z: -.008 * (np.abs(np.hypot(y - at[1], z - at[2]) - r * .55) < .008))
    # Joints between the boards that it is made of
    for a in (0, 1.05, 2.1):
        wood.block((at[0] + thick, at[1], at[2]), (.006, r, .0045), (math.degrees(a), 0, 0), k=.003, carve=True, round_=.001)
    iron.lathe([(-thick * .85, r * 1.05), (thick * .85, r * 1.05)], 0, at, k=.004)
    iron.lathe([(-thick * 1.3, r * .955), (thick * 1.3, r * .955)], 0, at, k=.004, carve=True)
    iron.lathe([(thick, .062), (thick + .02, .062), (thick + .03, .045), (thick + .05, .042), (thick + .06, .02)], 0, at, k=.004)
    around(iron, 0, np.array(at) + (thick, 0, 0), r * .76, 6, .014)


def Carriage():
    """Z 0 and Y 1.68 is what the barrel turns around."""
    frame, wood, iron = Clay(), Clay(), Clay()
    top = 1.68
    edge = [(-.5, .27), (-.5, .4), (-.4, .44), (-.33, .56), (-.3, .72), (-.24, .9), (-.17, 1.1), (-.15, 1.3), (-.165, 1.46), (-.2, 1.58), (-.2, 1.68), (-.12, 1.71), (.12, 1.71), (.2, 1.68), (.2, 1.58),
            (.165, 1.46), (.15, 1.3), (.19, 1.1), (.28, .9), (.35, .74), (.45, .66), (.49, .52), (.6, .47), (.6, .27)]
    line = spline([(0, z, y) for z, y in edge], 4)[:, 1:]
    hole = [(math.cos(a) * (.13 - .05 * math.sin(a)) + .03, .72 + math.sin(a) * .2) for a in np.linspace(0, TAU, 24, endpoint=False)]
    rim = lambda d, y, z: np.where(d < .03, .009, 0) + np.exp(-((d - .052) / .008) ** 2) * .007
    frame.board(line, .36, .052, holes=(hole,), press=rim)
    # Scrolls and leaves carved onto the cheeks
    for z, y, r, s in ((-.36, .4, .075, 1), (.46, .5, .085, -1), (0, 1.2, .07, 1)):
        keys = [(.415 + .01 * t, y + math.sin(t * 9.5 * s + 1) * r * (1 - t * .8), z + math.cos(t * 9.5 * s + 1) * r * (1 - t * .8)) for t in np.linspace(0, 1, 13)]
        frame.tube(keys, [.017, .015, .011], .006)
    for i in range(5):
        a = -.9 + .45 * i
        leaf(frame, (.405, 1.02, .01), (.42, 1.02 - math.cos(a) * -.0 + .17 * math.cos(a) * -1 * .55 - .02, .01 + .15 * math.sin(a)), .032, (1, 0, 0), k=.006, thick=.018, ribs=3)
    # Where the barrel lies, with a strap over it
    frame.lathe([(.25, .066), (.45, .066)], 0, (0, top, 0), k=.004, carve=True)
    iron.tube([(.36, 1.7, -.19), (.36, 1.71, -.09), (.36, 1.755, -.045), (.36, 1.775, 0), (.36, 1.755, .045), (.36, 1.71, .09), (.36, 1.7, .19)], [.018], .004, wide=3.0)
    for z in (-.15, .15):
        bolt(iron, (.36, 1.735, z), .02, 1)
    for z, y in ((-.28, .62), (.33, .62), (-.1, 1.44), (.1, 1.44), (0, 1.33)):
        bolt(iron, (.415, y, z), .019)
    iron.tube([(.42, .33, -.46), (.425, .33, 0), (.42, .33, .56)], [.012], .004, press=lambda t, a, x, y, z: (np.abs(y - .33) < .03) * 0.)
    # The bed, made of thick planks with iron at its ends, on two axles
    for i in range(3):
        wood.block((.062 + .124 * i, .26, .05), (.0585, .055, .6), k=.002, round_=.012, press=lambda px, py, pz, x, y, z: (noise(x * 7, y * 3, z, .16) - .5) * .008)
    wood.block((0, .56, -.12), (.32, .055, .05), k=.004, round_=.015)
    wood.block((0, .5, .3), (.32, .05, .06), k=.004, round_=.015)
    for z in (-.36, .44):
        wood.block((0, .17, z), (.4, .06, .075), k=.004, round_=.018)
        iron.block((.3, .17, z), (.018, .068, .083), k=.003, round_=.008)
        wheel_of(wood, iron, (.47, .17, z), .165, .045)
    for z in (-.52, .62):
        iron.block((0, .26, z), (.375, .062, .016), k=.004, round_=.006)
        for x in (.06, .19, .32):
            bolt(iron, (x, .26, z + math.copysign(.02, z)), .015, 2) if z > 0 else iron.egg((x, .26, z - .02), (.018, .018, .012), k=.003)
    # A ring to pull it by, and the wedge that lifts the barrel
    hoop(iron, 2, (0, .2, .68), .06, .013)
    # Rope, coiled on the bed
    coil = Clay()
    for i in range(3):
        hoop(coil, 1, (0, .335 + .03 * i, .08), .17 - .012 * i, .019, k=.002, press=lambda t, a, x, y, z: np.sin(t * 80 + a) * .0035)
        hoop(coil, 1, (0, .335 + .03 * i, .08), .125 - .012 * i, .019, k=.002, press=lambda t, a, x, y, z: np.sin(t * 60 + a) * .0035)
    return {"Frame": (frame.rough(.0025), 5500), "Base": (wood.rough(.002), 3500), "Trim": (iron, 4500), "Rope": (coil, 1500)}


# --- Engines --------------------------------------------------------------------------------------

ENGINE = ((0, -.02, -.82), (.86, 2.5, .86), .0085)
SOOT = dict(k=.01)


def engine_base(wood, iron):
    for i in range(5):
        wood.block((.07 + .14 * i, .07, 0), (.066, .068, .7), k=.002, round_=.014, press=lambda px, py, pz, x, y, z: (noise(x * 7, y * 3, z, .16) - .5) * .01)
    iron.block((0, .16, 0), (.6, .026, .6), k=.004, round_=.01, press=lambda px, py, pz, x, y, z: (np.maximum(np.abs(np.sin((x + z) * 42)), np.abs(np.sin((x - z) * 42))) > .985) * .004)
    for z in (-.64, .64):
        iron.block((.66, .075, z), (.052, .082, .072), k=.004, round_=.008)
        bolt(iron, (.7, .08, z), .02)
        bolt(iron, (.66, .155, z), .02, 1)
        iron.block((0, .075, z * 1.09), (.2, .03, .012), k=.004, round_=.004)
    for x in (.12, .34, .54):
        for z in (-.54, .54):
            iron.egg((x, .186, z), (.018, .012, .018), k=.003)


def chimney(body, trim, low, z, r=.15):
    """Plates with rivets, two collars, and a crown where the smoke comes out, 2.42 up."""
    keys = [(0, low, z), (0, low + (2.42 - low) * .35, (z - .3) / 2 - .06), (0, low + (2.42 - low) * .7, -.42), (0, 2.42, -.4)]
    line = spline(keys)
    body.tube(keys, [r, r * .92, r * .82, r * .78], .03, press=lambda t, a, x, y, z: np.where(np.mod(t * 5, 1) < .5, .005, 0) + np.where(np.abs(np.abs(a) - math.pi) < .16, .004, 0))
    for t, big in ((.03, 1.35), (.4, 1.16), (.72, 1.16)):
        i = int(t * (len(line) - 1))
        p, w = Vector(line[i]), (Vector(line[min(i + 1, len(line) - 1)]) - Vector(line[max(i - 1, 0)])).normalized()
        q = r * np.interp(t, (0, .33, .66, 1), (1, .92, .82, .78))
        u = w.cross(Vector((1, 0, 0))).normalized()
        o = lambda a, far: tuple(p + (Vector((1, 0, 0)) * math.sin(a) + u * math.cos(a)) * far)
        trim.tube([tuple(p - w * .022), tuple(p + w * .022)], [q * big], .004)
        for a in np.linspace(.2, math.pi - .2, 6):
            trim.tube([tuple(Vector(o(a, q * big * .9)) - w * .035), tuple(Vector(o(a, q * big * .9)) + w * .035)], [.014], .003)
    q = r * .78
    trim.lathe([(2.24, q * 1.02), (2.27, q * 1.12), (2.33, q * 1.1), (2.39, q * 1.4), (2.42, q * 1.46), (2.45, q * 1.38)], 1, (0, 0, -.4), k=.006)
    trim.lathe([(2.2, q * .9), (2.5, q * 1.12)], 1, (0, 0, -.4), k=.01, carve=True)
    body.lathe([(2.3, q * .8), (2.5, q * .85)], 1, (0, 0, -.4), k=.01, carve=True)
    for i in range(7):
        a = (i + .0) / 6 * math.pi
        o = Vector((math.sin(a), 0, math.cos(a)))
        leaf(trim, Vector((0, 2.4, -.4)) + o * q * 1.36, Vector((0, 2.52, -.4)) + o * q * 1.55, .04, o, k=.005, thick=.012, ribs=3)


def firebox(trim, dark, fire, y, z):
    """A round door with bars, that one can look through from behind."""
    trim.lathe([(-.06, .255), (.015, .255), (.02, .235), (.045, .23), (.05, .21)], 2, (0, y, z), k=.006)
    trim.lathe([(-.1, .178), (.1, .178)], 2, (0, y, z), k=.006, carve=True)
    around(trim, 2, (0, y, z + .02), .243, 14, .013, first=.5)
    fire.lathe([(-.1, .2), (-.065, .2)], 2, (0, y, z), k=.004, press=lambda s, a, x, y, z: (bumps(x, y, z, .07) - .5) * .03)
    for x in (.0, .075, .145):
        h = math.sqrt(.19 ** 2 - x * x)
        dark.tube([(x, y - h, z + .012), (x, y, z + .024), (x, y + h, z + .012)], [.013], .004)
    dark.tube([(0, y, z + .02), (.185, y, z + .012)], [.012], .004)
    # Its hinge and its handle
    trim.tube([(.23, y + .07, z + .03), (.3, y + .07, z + .0)], [.022, .016], .006)
    trim.tube([(.23, y - .07, z + .03), (.3, y - .07, z + .0)], [.022, .016], .006)
    trim.tube([(.03, y - .235, z + .04), (.03, y - .25, z + .09), (0, y - .25, z + .095)], [.012], .005)


def dial(trim, face, needle, at, way, r):
    """A gauge."""
    at, w = Vector(at), Vector(way).normalized()
    trim.tube([tuple(at - w * .05), tuple(at)], [r], .004)
    trim.tube([tuple(at - w * .008), tuple(at + w * .05)], [r * .82], .004, carve=True)
    face.tube([tuple(at - w * .02), tuple(at - w * .008)], [r * .83], .002)
    u = w.cross(Vector((0, 1, 0))).normalized()
    v = u.cross(w)
    needle.tube([tuple(at - w * .002 - u * r * .2 + v * r * .15), tuple(at - w * .002 + u * r * .5 - v * r * .4)], [.008, .003], .002)
    for i in range(9):
        a = -2.2 + i * .55
        p = at - w * .006 + (u * math.sin(a) + v * math.cos(a)) * r * .64
        needle.egg(tuple(p), (.006,) * 3, k=.002)


def gear(clay, at, r, teeth, thick, spokes=5):
    clay.lathe([(-thick, r), (thick, r)], 0, at, k=.004, press=lambda s, a, x, y, z: np.clip(np.sin(a * teeth) * 3, -1, 1) * r * .1 - .0)
    for i in range(spokes):
        a = (i + .5) / spokes * TAU
        clay.lathe([(-.2, r * .23), (.2, r * .23)], 0, (at[0], at[1] + math.cos(a) * r * .55, at[2] + math.sin(a) * r * .55), k=.012, carve=True)
    clay.lathe([(-thick * 1.5, r * .24), (thick * 1.5, r * .24), (thick * 1.6, r * .16), (thick * 2.2, r * .14)], 0, at, k=.006)


def Drum():
    body, trim, dark, wood, fire, face = (Clay() for _ in range(6))
    engine_base(wood, dark)
    y, q, half = .66, .44, .52

    def plates(s, a, x, yy, z):
        joints = -np.exp(-((np.mod(s / .26 + .5, 1) - .5) * .26 / .006) ** 2) * .008
        return joints + np.where(np.abs(np.mod(a / TAU * 6 + .25, 1) - .5) < .012, -.008, 0)
    body.lathe([(-half, q), (half, q), (half + .03, q * .93), (half + .07, q * .7), (half + .1, q * .35), (half + .105, .01)], 0, (0, y, 0), k=.01, press=plates)
    for x in (.0, .26, .5):
        for s in (-.028, .028):
            if x + s > 0:
                around(body, 0, (x + s, y, 0), q + .002, 30, .0125)
    for x in (.13, .39):
        trim.lathe([(x - .035, q + .02), (x + .035, q + .02)], 0, (0, y, 0), k=.004, press=lambda s, a, *_: np.where(np.abs(s - x) > .026, .006, 0))
        trim.lathe([(x - .05, q - .012), (x + .05, q - .012)], 0, (0, y, 0), k=.002, carve=True)
        trim.block((x, y + q + .02, .0), (.03, .035, .03), k=.005, round_=.006)
        # Feet
        dark.block((x, .26, 0), (.045, .1, .3), k=.01, round_=.015)
    around(trim, 0, (half + .06, y, 0), q * .72, 12, .02)
    trim.lathe([(half + .08, .12), (half + .13, .12), (half + .14, .1)], 0, (0, y, 0), k=.006)
    firebox(trim, dark, fire, y, q + .02)
    body.lathe([(q - .1, .27), (q + .01, .27)], 2, (0, y, 0), k=.03)
    body.lathe([(q - .06, .185), (q + .1, .185)], 2, (0, y, 0), k=.004, carve=True)
    chimney(body, trim, y + q - .04, -.12)
    # Pipes from the ends up into the chimney, with a wheel to close them
    trim.tube([(.4, y + q * .75, .16), (.42, y + q + .16, .14), (.36, y + q + .32, .0), (.2, y + q + .42, -.16), (.05, y + q + .44, -.27)], [.038], .012, steps=8)
    for p, w in (((.415, y + q + .12, .145), (.02, 1, -.05)), ((.2, y + q + .42, -.16), (-1, .4, -.8))):
        w = Vector(w).normalized()
        trim.tube([tuple(Vector(p) - w * .02), tuple(Vector(p) + w * .02)], [.056], .004)
    hub = Vector((.44, y + q + .24, .11))
    trim.tube([tuple(hub), tuple(hub + Vector((.1, .02, .06)))], [.014], .005)
    w = Vector((.1, .02, .06)).normalized()
    u = w.cross(Vector((0, 1, 0))).normalized()
    v = u.cross(w)
    rim = [tuple(hub + w * .1 + (u * math.cos(a) + v * math.sin(a)) * .075) for a in np.linspace(0, TAU, 13)]
    dark.tube(rim, [.012], .004, press=lambda t, a, *_: np.sin(t * TAU * 8) * .003)
    for i in range(4):
        a = i / 4 * TAU
        dark.tube([tuple(hub + w * .1), tuple(hub + w * .1 + (u * math.cos(a) + v * math.sin(a)) * .075)], [.008], .004)
    dial(trim, face, dark, (.27, y + .33, .39), (.35, .35, 1), .085)
    gear(trim, (half + .2, .56, .12), .24, 16, .03)
    gear(dark, (half + .2, .33, -.21), .155, 11, .034, 4)
    return {"Body": (body, 7500), "Trim": (trim, 6500), "Dark": (dark, 4200), "Base": (wood, 700), "Eye": (fire, 200), "Tooth": (face, 120)}


def Bellows():
    body, trim, dark, wood, fire, face, skin = (Clay() for _ in range(7))
    engine_base(wood, dark)
    # An oven of cast plates, as wide as a bell below
    body.lathe([(.17, .5), (.22, .53), (.3, .53), (.42, .5), (.62, .42), (.8, .33), (.95, .24), (1.08, .19), (1.15, .18)], 1, (0, 0, .02), k=.01,
               press=lambda s, a, x, y, z: np.where(np.mod(a / TAU * 10, 1) < .05, .012, 0) * (s < 1.05) + leaves(.92, .66, 10, .016)(s, a, x, y, z))
    for h, r in ((.3, .545), (.72, .385), (1.05, .215)):
        trim.lathe([(h - .024, r + .012), (h + .024, r + .012)], 1, (0, 0, .02), k=.004, press=lambda s, a, x, y, z: np.where(np.abs(s - h) > .016, .006, 0))
        around(trim, 1, (0, h, .02), r + .014, 20, .013)
    firebox(trim, dark, fire, .55, .53)
    body.lathe([(.3, .27), (.52, .26)], 2, (0, .55, 0), k=.03)
    body.lathe([(.45, .185), (.65, .185)], 2, (0, .55, 0), k=.004, carve=True)
    chimney(body, trim, 1.1, .0)
    # Leather between boards, that breathes on both sides
    at = (.58, 0, -.14)
    folds = lambda s: np.abs(np.sin((s - .3) / .74 * math.pi * 6)) ** .8
    skin.lathe([(.26, .19), (1.08, .19)], 1, at, k=.006, press=lambda s, a, x, y, z: folds(s) * .055 - .02 + (noise(x, y * 2, z, .03) - .5) * .008 + np.sin(a * 20) * .003 * (1 - folds(s)))
    for h in (.24, .66, 1.1):
        wood.lathe([(h - .026, .262), (h + .026, .262)], 1, at, k=.005, press=lambda s, a, x, y, z: (noise(x * 6, y, z, .1) - .5) * .008)
        trim.lathe([(h - .012, .27), (h + .012, .27)], 1, at, k=.003)
        trim.lathe([(h - .03, .255), (h + .03, .255)], 1, at, k=.002, carve=True)
        around(trim, 1, (at[0], h + .028, at[2]), .215, 10, .012)
    for i in range(10):
        a = i / 10 * TAU
        trim.egg((at[0] + math.sin(a) * .215, 1.128, at[2] + math.cos(a) * .215), (.014, .01, .014), k=.003)
    trim.tube([(.58, 1.12, -.14), (.58, 1.3, -.14)], [.022], .006)
    trim.tube([(.58, 1.3, -.14), (.42, 1.5, -.2), (.12, 1.5, -.3), (0, 1.5, -.33)], [.03, .034, .034, .03], .01)
    trim.egg((.58, 1.31, -.14), (.05, .05, .04), k=.01)
    dark.tube([(.56, .22, .06), (.54, .3, .2), (.44, .33, .32), (.3, .38, .36)], [.052, .052, .046, .04], .01, press=lambda t, a, *_: np.sin(t * 60) * .005)
    dial(trim, face, dark, (.2, .86, .32), (.3, .5, 1), .075)
    return {"Body": (body, 6500), "Trim": (trim, 6500), "Dark": (dark, 2600), "Base": (wood, 2000), "Eye": (fire, 200), "Tooth": (face, 120), "Cloth": (skin, 3000)}


def Heart():
    body, trim, dark, wood, flesh, veins, face = (Clay() for _ in range(7))
    engine_base(wood, dark)
    grain = lambda px, py, pz, x, y, z: (noise(x, y, z, .05) - .5) * .008 + (noise(x, y * .4, z, .02) - .5) * .003
    flesh.egg((0, .72, .02), (.31, .39, .28), k=.05, press=grain)
    flesh.egg((0, .45, .06), (.17, .2, .16), k=.12, press=grain)
    flesh.egg((.17, .98, .02), (.18, .17, .17), k=.08, press=grain)
    flesh.egg((.23, .93, .13), (.1, .08, .1), k=.05, press=lambda px, py, pz, x, y, z: np.sin(np.arctan2(px, pz) * 7) * .01)
    # A furrow between its chambers, with vessels that branch off from there
    flesh.tube([(0, 1.02, .3), (0, .75, .33), (0, .42, .24)], [.02, .022, .012], .035, carve=True)
    veins.tube([(.012, 1.05, .25), (.012, .8, .315), (.01, .52, .265), (0, .32, .14)], [.022, .02, .014, .006], .01, press=lambda t, a, *_: np.sin(t * 30) * .002)
    for i in range(6):
        y = .98 - .1 * i
        a = [(.012, y, .29 - .012 * abs(i - 2)), (.12, y - .07, .29 - .01 * i), (.22 - .02 * i, y - .1, .2 - .01 * i), (.3 - .035 * i, y - .2, .06)]
        p = []
        for q in a:
            v = Vector(q) - Vector((0, .72, .02))
            s = math.sqrt((v.x / .315) ** 2 + (v.y / .395) ** 2 + (v.z / .285) ** 2)
            p.append(tuple(Vector((0, .72, .02)) + v / s if q[1] > .42 else Vector(q)))
        veins.tube(p, [.013, .011, .008, .004], .008)
        veins.tube([p[1], tuple(Vector(p[1]).lerp(Vector(p[2]), .6) + Vector((.0, .055, .005))), tuple(Vector(p[2]) + Vector((.02, .07, 0)))], [.008, .006, .003], .006)
    # Great vessels that run into the chimney
    for keys, r in (([(.12, 1.08, 0), (.22, 1.32, .02), (.2, 1.52, -.12), (.08, 1.6, -.28), (0, 1.62, -.34)], .075), ([(.24, 1.05, -.05), (.4, 1.2, -.1), (.42, 1.36, -.24), (.26, 1.42, -.36), (.1, 1.4, -.36)], .05)):
        flesh.tube(keys, [r * 1.1, r, r * .9, r * .82, r * .8], .05, steps=8, press=lambda t, a, x, y, z: np.sin(t * 44) * .005 + (noise(x, y, z, .04) - .5) * .008)
    # Its cage: ribs with leaves at their feet, and two bands
    for a in (.42, 1.2, 1.95, 2.72):
        o = Vector((math.sin(a), 0, math.cos(a)))
        up = Vector((0, 1, 0))
        body.tube([tuple(o * .56 + up * .18), tuple(o * .6 + up * .4), tuple(o * .57 + up * .78), tuple(o * .42 + up * 1.14), tuple(o * .2 + up * 1.33 + Vector((0, 0, -.12)))], [.045, .035, .032, .03, .028], .008,
                  press=lambda t, a, *_: np.abs(np.sin(t * 26)) * .005 + np.where(np.abs(a) < .4, .006, 0))
        leaf(body, o * .55 + up * .18, o * .66 + up * .46, .07, o, k=.012, thick=.022, ribs=4)
        bolt(trim, tuple(o * .5 + up * .19), .022, 1)
        trim.egg(tuple(o * .605 + up * .52), (.055, .055, .055), k=.004)
    for y, r in ((.52, .575), (1.0, .475)):
        trim.lathe([(y - .03, r + .014), (y + .03, r + .014)], 1, k=.004, press=lambda s, a, x, yy, z: np.where(np.abs(s - y) > .02, .006, 0) + np.abs(np.sin(a * 18)) * .004)
        trim.lathe([(y - .05, r - .008), (y + .05, r - .008)], 1, k=.002, carve=True)
    chimney(body, trim, 1.32, -.12)
    return {"Body": (body, 4800), "Trim": (trim, 6000), "Dark": (dark, 1200), "Base": (wood, 700), "Heart": (flesh, 5000), "Vein": (veins, 1800)}


# --- Wheels ---------------------------------------------------------------------------------------

HELM = ((0, -.02, -.42), (.46, 1.25, .42), .0055)


def Stand():
    """A column whose top, .95 up, the wheel turns on. The wheel is at Z .16."""
    frame, wood, trim, face, dark = (Clay() for _ in range(5))
    wood.lathe([(0, .33), (.045, .33), (.05, .3), (.09, .29), (.1, .22), (.13, .2)], 1, k=.01, press=lambda s, a, x, y, z: (noise(x * 5, y, z, .1) - .5) * .006)
    around(trim, 1, (0, .05, 0), .312, 16, .013)
    # Feet like paws
    for a in (.785, 2.356):
        o = Vector((math.sin(a), 0, math.cos(a)))
        s = o.cross(Vector((0, 1, 0)))
        trim.tube([tuple(o * .17 + Vector((0, .2, 0))), tuple(o * .27 + Vector((0, .13, 0))), tuple(o * .335 + Vector((0, .05, 0)))], [.035, .045, .05], .02)
        for i in (-1, 0, 1):
            trim.tube([tuple(o * .33 + s * i * .035 + Vector((0, .05, 0))), tuple(o * .39 + s * i * .045 + Vector((0, .045, 0))), tuple(o * .41 + s * i * .048 + Vector((0, .02, 0)))], [.024, .024, .014], .01)
    # Leaves, a twisted shaft, and a head with an egg and dart
    twist = lambda s, a, x, y, z: np.where((s > .34) & (s < .7), np.clip(np.minimum(s - .34, .7 - s) * 30, 0, 1) * (np.abs(np.cos(a * 2.5 + s * 17)) ** .7 - .5) * .026, 0) + leaves(.17, .34, 8, .022)(s, a, x, y, z)
    frame.lathe([(.12, .135), (.16, .14), (.2, .115), (.3, .1), (.33, .088), (.36, .088), (.7, .078), (.72, .09), (.74, .09), (.76, .075), (.82, .085), (.88, .125), (.91, .13)], 1, k=.012, press=twist)
    for h, r in ((.335, .108), (.71, .1)):
        trim.lathe([(h - .016, r), (h, r + .008), (h + .016, r)], 1, k=.004, press=lambda s, a, *_: np.sin(a * 14 + s * 160) * .004)
    around(frame, 1, (0, .87, 0), .118, 12, .021, k=.006)
    trim.lathe([(.9, .14), (.925, .145), (.94, .13)], 1, k=.004)
    frame.block((0, .97, 0), (.085, .06, .075), k=.02, round_=.025)
    trim.lathe([(-.09, .02), (-.085, .06), (.04, .062), (.1, .05), (.17, .036)], 2, (0, .95, 0), k=.006, press=lambda s, a, *_: np.where(np.abs(s - .07) < .008, .008, 0))
    # A compass on top of it
    trim.lathe([(1.02, .06), (1.05, .1), (1.08, .115), (1.1, .115)], 1, (0, 0, -.02), k=.006)
    trim.lathe([(1.075, .098), (1.12, .1)], 1, (0, 0, -.02), k=.003, carve=True)
    face.lathe([(1.07, .1), (1.082, .1)], 1, (0, 0, -.02), k=.002)
    for i in range(8):
        a = i / 8 * TAU
        l = .085 if i % 2 == 0 else .05
        dark.tube([(0, 1.083, -.02), (math.sin(a) * l, 1.083, -.02 + math.cos(a) * l)], [.008, .002], .002)
    return {"Frame": (frame.rough(.0015), 5500), "Base": (wood, 700), "Trim": (trim, 3800), "Tooth": (face, 80), "Dark": (dark, 200)}


BOSS = ((0, -.24, -.12), (.24, .24, .16), .0032)


def Rosette():
    """The middle of a wheel with spokes."""
    trim = Clay()
    trim.lathe([(-.06, .05), (-.055, .1), (.02, .11), (.03, .095), (.04, .09), (.05, .06), (.06, .052)], 2, k=.004, press=lambda s, a, *_: np.where(np.abs(s + .015) < .02, np.sin(a * 24) * .003, 0))
    for turn, r, w, h in ((0, .1, .034, .04), (.5, .075, .028, .056)):
        for i in range(9):
            a = (i + turn) / 8 * math.pi
            o = Vector((math.sin(a), math.cos(a), 0))
            leaf(trim, o * .018 + Vector((0, 0, h)), o * r + Vector((0, 0, h + .004)), w, Vector((o.x * .25, o.y * .25, 1)), k=.004, thick=.011, ribs=3, bend=-.012)
    trim.egg((0, 0, .066), (.026, .026, .022), k=.004, press=lambda px, py, pz, x, y, z: np.clip(.5 - bumps(x, y, z, .011), 0, 1) * .005)
    return {"Hub": (trim, 3000)}


def Skull():
    """The middle of a wheel with horns: the skull of something that had some itself."""
    bone, trim = Clay(), Clay()
    trim.lathe([(-.06, .05), (-.055, .105), (.0, .115), (.01, .1)], 2, k=.004, press=lambda s, a, *_: np.sin(a * 22 + s * 100) * .003)
    bone.egg((0, .035, .035), (.075, .07, .06), k=.02)
    bone.tube([(0, .02, .075), (0, -.045, .08), (0, -.095, .065)], [.045, .034, .024], .025)
    bone.egg((.052, .0, .05), (.03, .026, .035), k=.02)
    bone.tube([(.015, .045, .098), (.045, .05, .085), (.07, .035, .06)], [.01, .013, .009], .012)
    bone.egg((.036, .022, .088), (.021, .018, .034), (0, 20, 15), .008, carve=True)
    bone.egg((.011, -.055, .115), (.008, .02, .022), (0, 0, 14), .006, carve=True)
    bone.tube([(0, .1, .07), (.004, .06, .098), (-.002, .02, .108)], [.003, .003, .002], .004, carve=True)
    for i in range(4):
        tooth(bone, (.006 + .011 * i, -.1 + .012 * i, .082 - .008 * i), (.006 + .012 * i, -.122 + .012 * i, .084 - .008 * i), .0065)
    horn(trim, [(.055, .075, .04), (.11, .1, .05), (.135, .15, .055), (.115, .19, .06)], .021, 11, .003, thin=.003)
    return {"Hub": (trim, 1400), "Tooth": (bone, 2600)}


def Sunface():
    """The middle of a wheel like the sun: a face with rays around it."""
    face, eyes = Clay(), Clay()
    face.lathe([(-.06, .05), (-.05, .1), (.0, .115), (.01, .105)], 2, k=.004)
    face.egg((0, 0, .02), (.092, .098, .06), k=.012)
    for i in range(9):
        a = i / 8 * math.pi
        o, v = Vector((math.sin(a), math.cos(a), 0)), Vector((math.cos(a), -math.sin(a), 0))
        bend = (.012 if i % 2 else 0) * (0 if i in (0, 8) else 1)
        face.tube([tuple(o * .09), tuple(o * .13 + v * bend), tuple(o * (.165 if i % 2 == 0 else .15) - v * bend), tuple(o * (.205 if i % 2 == 0 else .18))], [.021, .018, .011, .003], .008)
    # Brow, nose, cheeks, lips and chin
    face.tube([(.008, .028, .08), (.03, .04, .075), (.062, .03, .052)], [.006, .009, .005], .012)
    face.tube([(0, .03, .078), (0, .005, .088), (0, -.012, .096)], [.008, .0095, .012], .01)
    face.egg((.012, -.014, .087), (.008, .007, .009), k=.006)
    face.egg((.045, -.018, .06), (.024, .02, .02), k=.02)
    face.egg((.033, .015, .074), (.02, .013, .014), k=.01, carve=True)
    eyes.egg((.033, .015, .064), (.013, .0105, .01), k=.002)
    face.tube([(.018, .017, .073), (.033, .0265, .077), (.05, .016, .068)], [.002, .0035, .002], .004)
    face.tube([(.018, .013, .073), (.033, .005, .075), (.05, .013, .067)], [.002, .003, .002], .004)
    face.tube([(0, -.036, .084), (.014, -.034, .082), (.032, -.03, .07)], [.0062, .0055, .003], .004)
    face.tube([(0, -.046, .082), (.013, -.043, .08), (.03, -.032, .07)], [.007, .006, .002], .004)
    face.tube([(0, -.041, .092), (.014, -.0385, .088), (.031, -.031, .075)], [.0022, .002, .001], .002, carve=True)
    face.egg((0, -.066, .066), (.018, .014, .016), k=.016)
    return {"Hub": (face, 3600), "Eye": (eyes, 80)}


COLORS.update(Body=(.45, .47, .52), Trim=(.85, .6, .15), Dark=(.08, .08, .09), Frame=(.42, .2, .09), Cloth=(.5, .15, .1), Heart=(.6, .06, .08), Vein=(.25, .12, .45), Rope=(.7, .55, .32), Hub=(.85, .6, .15), Eye=(1, .45, .05), Tooth=(.92, .87, .75))

if __name__ == "__main__":
    for box, makes in ((CANNON, (LongGun, Stout, Dragon)), (((0, -.01, -.75), (.62, 1.95, .85), .0068), (Carriage,)), (ENGINE, (Drum, Bellows, Heart)), (HELM, (Stand,)), (BOSS, (Rosette, Skull, Sunface))):
        for make in makes:
            name = make.__name__
            if opt('--only') and name not in opt('--only').split(','):
                continue
            began = time.time()
            bpy.ops.wm.read_factory_settings(use_empty=True)
            pupils.clear()
            Clay.box = box
            parts = make()
            if pupils:
                parts["Pupil"] = (Clay(), 100)
                for at, size, turn in pupils:
                    parts["Pupil"][0].egg(at, size, turn, k=.002)
            things = finished(name, parts, 1024 if box is not BOSS else 512)
            if opt('--look'):
                look(opt('--look'), name, things)
            saved(name, things)
            print(f"[figures] {name} took {time.time() - began:.0f} s", flush=True)
