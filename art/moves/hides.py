"""
Takes the pictures of animals apart, so that the game can give each of them a color of its own (game/client/scenery/BeastCoat.cs, game/shaders/hide.gdshader).
Writes <animal>-hide.png next to its model:
  red    how light its hide is, from its darkest parts at 0 over most of it at a half to its lightest at 1
  green  what has a color of its own: spots, a mane, the feathers of a tail, spines
  blue   what never changes: eyes, teeth, claws, a comb, and whatever it carries
Run with Blender's Python: python art/moves/hides.py <folder with the models> [animals]
"""
import os
import sys
import numpy as np
import OpenImageIO as oi

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from gltf import Glb

RAW, ONLY = sys.argv[1], sys.argv[2:]
SIDE = 512


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def tone(l, dark, mid, light):
    """0 at dark, a half at mid, and 1 at light"""
    return np.interp(l, [dark, mid, light], [0, 0.5, 1])


def load(glb):
    """Its picture, and for each pixel of that where on the body it is: across, up from 0 to 1, and ahead from 0 to 1"""
    j = glb.j
    prim = j['meshes'][0]['primitives'][0]
    at, uv = glb.data(prim['attributes']['POSITION']).astype(float), glb.data(prim['attributes']['TEXCOORD_0']).astype(float)
    tri = glb.data(prim['indices'])[:, 0].reshape(-1, 3)
    long = np.ptp(at[:, 2])
    p = np.stack([at[:, 0] / long, (at[:, 1] - at[:, 1].min()) / np.ptp(at[:, 1]), (at[:, 2] - at[:, 2].min()) / long], 1)
    view = j['bufferViews'][j['images'][0]['bufferView']]
    start = view.get('byteOffset', 0)
    name = os.path.join(RAW, 'hide-tmp' + str(os.getpid()) + ('.png' if 'png' in j['images'][0]['mimeType'] else '.jpg'))
    with open(name, 'wb') as f:
        f.write(glb.b[start:start + view['byteLength']])
    picture = oi.ImageBufAlgo.resize(oi.ImageBufAlgo.channels(oi.ImageBuf(name), (0, 1, 2)), roi=oi.ROI(0, SIDE, 0, SIDE, 0, 1, 0, 3)).get_pixels(oi.FLOAT)
    os.remove(name)
    P, on = np.zeros((SIDE, SIDE, 3)), np.zeros((SIDE, SIDE), bool)
    corners = uv * SIDE - 0.5
    for t in tri:
        a, b, c = corners[t]
        lo = np.maximum(np.floor(np.minimum(np.minimum(a, b), c)).astype(int) - 1, 0)
        hi = np.minimum(np.ceil(np.maximum(np.maximum(a, b), c)).astype(int) + 1, SIDE - 1)
        d = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
        if abs(d) < 1e-9 or (hi < lo).any():
            continue
        X, Y = np.meshgrid(np.arange(lo[0], hi[0] + 1), np.arange(lo[1], hi[1] + 1))
        w0 = ((b[1] - c[1]) * (X - c[0]) + (c[0] - b[0]) * (Y - c[1])) / d
        w1 = ((c[1] - a[1]) * (X - c[0]) + (a[0] - c[0]) * (Y - c[1])) / d
        w = np.stack([w0, w1, 1 - w0 - w1], -1)
        put = (w > -0.05).all(-1)
        P[Y[put], X[put]] = np.clip(w[put], 0, 1) @ p[t]
        on[Y[put], X[put]] = True
    return picture, P, on


def blur(x, on, times):
    """Evens it out within what is on"""
    x, k = x * on, on.astype(float)
    for _ in range(times):
        x = sum(np.roll(x, s, a) for s, a in ((1, 0), (-1, 0), (1, 1), (-1, 1))) + x
        k = sum(np.roll(k, s, a) for s, a in ((1, 0), (-1, 0), (1, 1), (-1, 1))) + k
        x, k = x / 5, k / 5
    return x / np.maximum(k, 1e-6), k > 1e-5


def fill(x, known, on):
    """What lies between what is known, from close by first"""
    out, left = np.where(known, x, 0.5), on & ~known
    for times in (2, 4, 8, 16, 32, 64):
        near, there = blur(x, known, times)
        take = left & there
        out[take] = near[take]
        left &= ~there
    return out


def apart(name, c, p, on, kept):
    r, g, b = np.moveaxis(c, -1, 0)
    x, y, z = np.moveaxis(p, -1, 0)
    l = r * 0.3 + g * 0.59 + b * 0.11
    most, least = c.max(-1), c.min(-1)
    sat = (most - least) / np.maximum(most, 0.02)
    second, keep = np.zeros_like(l), kept
    if name == 'wolf':
        t = tone(l, 0.17, 0.44, 0.74)
    elif name == 'rabbit':
        t = tone(l, 0.24, 0.56, 0.88)
        keep = smooth(0.34, 0.26, l) * (z > 0.62) * (y > 0.5) * (y < 0.78)
    elif name == 'boar':
        second = smooth(0.24, 0.4, sat) * (y > 0.6) * smooth(0.12, 0.2, l)
        t = tone(l, 0.06, 0.2, 0.42)
        keep = np.maximum(smooth(0.42, 0.55, l) * (z > 0.6), smooth(0.35, 0.45, l) * (y < 0.14))
        keep = np.maximum(keep, smooth(0.24, 0.34, sat) * (r > b * 1.3) * (z > 0.9) * (y < 0.6))
    elif name == 'bear':
        t = tone(l, 0.08, 0.2, 0.62)
        teeth = (sat < 0.22) * smooth(0.45, 0.6, l) * (z > 0.8)
        mouth = smooth(0.45, 0.55, sat) * (g < b * 1.35) * (r > 0.3) * (z > 0.8)
        keep = np.maximum(np.maximum(teeth, mouth), np.maximum(smooth(0.13, 0.09, l) * (z > 0.86), smooth(0.24, 0.16, l) * (z > 0.965) * (y < 0.75)))
        # Its claws
        keep = np.maximum(keep, (sat < 0.25) * smooth(0.4, 0.5, l) * (y < 0.12))
    elif name == 'cat':
        warm = smooth(0.25, 0.5, sat)
        second = smooth(0.44, 0.26, l)
        clean = on & (l > 0.5)
        t = fill(0.5 + 0.5 * (1 - warm), clean, on)
        t = blur(t, on, 3)[0]
        # All of them have dark lines around their eyes and their nose.
        keep = second * smooth(0.93, 0.95, z) * (y > 0.6)
    elif name == 'mule':
        t = tone(l, 0.16, 0.38, 0.72)
    elif name == 'lizard':
        second = smooth(0.35, 0.65, (r - b) / np.maximum(r, 0.05)) * smooth(0.18, 0.4, r)
        t = tone(l, 0.0, 0.06, 0.2) * (1 - second) + second * tone(l, 0.15, 0.36, 0.6)
        keep = np.zeros_like(l)
    elif name == 'scorpion':
        t = tone(blur(l, on, 1)[0], 0.1, 0.36, 0.62)
        keep = np.zeros_like(l)
    elif name == 'crawler':
        second = smooth(0.55, 0.72, l) * (1 - kept)
        t = tone(l, 0.15, 0.3, 0.55)
    elif name == 'toad':
        t = tone(l, 0.24, 0.4, 0.76)
    elif name == 'fowl':
        comb = smooth(0.45, 0.6, sat) * (r > 0.6) * (b > g * 0.95)
        yellow = smooth(0.4, 0.55, sat) * (g > r * 0.66) * (r > 0.7) * np.maximum(y < 0.36, z > 0.78)
        keep = np.maximum(comb, yellow)
        second = smooth(-0.02, 0.05, b - r) * (1 - keep)
        t = tone(l, 0.12, 0.4, 0.72)
        t = np.where(second > 0.5, tone(l, 0.05, 0.2, 0.5), t)
    else:
        raise KeyError(name)
    return np.stack([t, second, keep], -1)


for name in ONLY or 'wolf rabbit boar bear cat mule lizard scorpion crawler toad fowl'.split():
    picture, p, on = load(Glb(f'{RAW}/{name}-set.glb'))
    kept = np.zeros((SIDE, SIDE))
    if os.path.exists(f'{RAW}/{name}-keep.png'):
        kept = oi.ImageBuf(f'{RAW}/{name}-keep.png').get_pixels(oi.FLOAT)[..., 0]
    maps = np.clip(apart(name, picture, p, on, kept), 0, 1)
    # Goes on over the edges, so that smaller sizes of it show no seams
    for k in range(3):
        maps[..., k] = np.where(on, maps[..., k], fill(maps[..., k], on, np.ones_like(on)))
    out = oi.ImageBuf(oi.ImageSpec(SIDE, SIDE, 3, oi.UINT8))
    out.set_pixels(oi.ROI(), maps.astype(np.float32))
    out.write(f'{RAW}/{name}-hide.png')
    share = [round(float(maps[..., k][on].mean()), 2) for k in range(3)]
    print(f'HIDE {name}: light {share[0]}, second {share[1]}, kept {share[2]}')
