"""Puts bones into animals that have none. Every corner of the skin hangs on the bones that are closest to it, evened out over its neighbors."""
import numpy as np
from gltf import Glb

# name: (hangs on, where it begins, where it ends, how thick it is). X to its left, Y up, Z ahead. L becomes R on the other side.
RIGS = {
    'toad': {
        'hips': (None, (0, -0.02, -0.34), (0, 0, -0.05), 0.24), 'chest': ('hips', (0, 0, -0.02), (0, 0.01, 0.12), 0.22), 'neck': ('chest', (0, 0.03, 0.13), (0, 0.04, 0.16), 0.1),
        'head': ('neck', (0, 0.06, 0.17), (0, 0.14, 0.44), 0.13), 'jaw': ('head', (0, 0.0, 0.17), (0, 0.03, 0.42), 0.09),
        'armL': ('chest', (0.24, -0.05, 0.08), (0.29, -0.15, 0.13), 0.07), 'foreL': ('armL', (0.29, -0.15, 0.13), (0.3, -0.235, 0.24), 0.06), 'handL': ('foreL', (0.3, -0.235, 0.24), (0.33, -0.26, 0.31), 0.06),
        'thighL': ('hips', (0.2, -0.08, -0.36), (0.31, -0.12, -0.2), 0.09), 'shinL': ('thighL', (0.31, -0.12, -0.2), (0.3, -0.21, -0.43), 0.06), 'footL': ('shinL', (0.3, -0.21, -0.43), (0.36, -0.26, -0.27), 0.05),
    },
    'crawler': {
        'body': (None, (0, 0.05, -0.2), (0, 0.1, 0.15), 0.26), 'neck': ('body', (0, 0.05, 0.27), (0, 0.05, 0.28), 0.03), 'head': ('neck', (0, 0.03, 0.3), (0, -0.04, 0.42), 0.09),
        'frontL': ('body', (0.12, -0.02, 0.27), (0.2, -0.03, 0.36), 0.05), 'frontshinL': ('frontL', (0.2, -0.03, 0.36), (0.17, -0.24, 0.45), 0.05), 'frontfootL': ('frontshinL', (0.17, -0.24, 0.45), (0.165, -0.28, 0.46), 0.03),
        'middleL': ('body', (0.16, 0.0, 0.07), (0.27, 0.045, 0.13), 0.05), 'middleshinL': ('middleL', (0.27, 0.045, 0.13), (0.36, -0.24, 0.21), 0.05), 'middlefootL': ('middleshinL', (0.36, -0.24, 0.21), (0.37, -0.28, 0.215), 0.03),
        'rearL': ('body', (0.17, 0.0, -0.25), (0.28, 0.045, -0.3), 0.05), 'rearshinL': ('rearL', (0.28, 0.045, -0.3), (0.35, -0.24, -0.345), 0.05), 'rearfootL': ('rearshinL', (0.35, -0.24, -0.345), (0.355, -0.28, -0.35), 0.03),
    },
    'scorpion': {
        'body': (None, (0, -0.06, -0.14), (0, -0.08, 0.17), 0.1), 'neck': ('body', (0, -0.09, 0.2), (0, -0.09, 0.21), 0.02), 'head': ('neck', (0, -0.09, 0.22), (0, -0.1, 0.27), 0.05),
        'tail1': ('body', (0, -0.05, -0.17), (0, 0.0, -0.3), 0.07), 'tail2': ('tail1', (0, 0.0, -0.3), (0, 0.06, -0.41), 0.06), 'tail3': ('tail2', (0, 0.06, -0.41), (0, 0.16, -0.455), 0.05),
        'tail4': ('tail3', (0, 0.16, -0.455), (0, 0.245, -0.41), 0.05), 'tail5': ('tail4', (0, 0.245, -0.41), (0, 0.255, -0.31), 0.05), 'tail6': ('tail5', (0, 0.255, -0.31), (0, 0.18, -0.22), 0.05),
        'frontL': ('body', (0.07, -0.1, 0.2), (0.24, -0.04, 0.25), 0.04), 'frontshinL': ('frontL', (0.24, -0.04, 0.25), (0.295, -0.21, 0.43), 0.04), 'frontfootL': ('frontshinL', (0.295, -0.21, 0.43), (0.3, -0.26, 0.47), 0.03),
        'secondL': ('body', (0.09, -0.1, 0.16), (0.24, -0.05, 0.2), 0.035), 'secondshinL': ('secondL', (0.24, -0.05, 0.2), (0.32, -0.22, 0.24), 0.035), 'secondfootL': ('secondshinL', (0.32, -0.22, 0.24), (0.33, -0.27, 0.25), 0.03),
        'thirdL': ('body', (0.09, -0.1, 0.085), (0.23, -0.045, 0.1), 0.035), 'thirdshinL': ('thirdL', (0.23, -0.045, 0.1), (0.32, -0.22, 0.125), 0.035), 'thirdfootL': ('thirdshinL', (0.32, -0.22, 0.125), (0.33, -0.27, 0.13), 0.03),
        'rearL': ('body', (0.09, -0.1, 0.01), (0.24, -0.045, -0.05), 0.035), 'rearshinL': ('rearL', (0.24, -0.045, -0.05), (0.34, -0.22, -0.083), 0.035), 'rearfootL': ('rearshinL', (0.34, -0.22, -0.083), (0.35, -0.27, -0.09), 0.03),
    },
    'fowl': {
        'hips': (None, (0, -0.08, -0.08), (0, -0.05, 0.02), 0.13), 'chest': ('hips', (0, -0.03, 0.04), (0, 0.04, 0.1), 0.12), 'neck1': ('chest', (0, 0.1, 0.115), (0, 0.2, 0.15), 0.08), 'neck2': ('neck1', (0, 0.2, 0.15), (0, 0.3, 0.17), 0.06),
        'head': ('neck2', (0, 0.31, 0.175), (0, 0.38, 0.2), 0.05), 'tail1': ('hips', (0, 0.05, -0.12), (0, 0.13, -0.17), 0.05), 'tail2': ('tail1', (0, 0.13, -0.17), (0, 0.27, -0.22), 0.06),
        'thighL': ('hips', (0.055, -0.14, 0.0), (0.06, -0.27, -0.04), 0.05), 'shinL': ('thighL', (0.06, -0.27, -0.04), (0.092, -0.435, 0.0), 0.03), 'footL': ('shinL', (0.092, -0.435, 0.0), (0.095, -0.465, 0.09), 0.03),
    },
}


def bone(path, name, out):
    g = Glb(path)
    rig = {}
    for n, (up, a, b, thick) in RIGS[name].items():
        rig[n] = (up, np.array(a, float), np.array(b, float), thick)
        if n.endswith('L'):
            flip = np.array([-1.0, 1, 1])
            rig[n[:-1] + 'R'] = (up[:-1] + 'R' if up.endswith('L') else up, flip * a, flip * b, thick)
    names = list(rig)
    world = g.rest()
    nodes = g.j['nodes']
    holder = next(i for i, n in enumerate(nodes) if 'mesh' in n)
    first = len(nodes)
    for n in names:
        up, a, _, _ = rig[n]
        nodes.append({'name': n, 'translation': (a - (rig[up][1] if up else 0)).tolist(), 'children': [first + names.index(k) for k in names if rig[k][0] == n]})
        if not nodes[-1]['children']:
            del nodes[-1]['children']
    nodes.append({'name': 'Armature', 'children': [first + names.index(n) for n in names if rig[n][0] is None]})
    g.j['scenes'][g.j.get('scene', 0)]['nodes'].append(len(nodes) - 1)
    inv = []
    for n in names:
        m = np.eye(4)
        m[:3, 3] = -rig[n][1]
        inv.append(m.T.reshape(16))
    g.j['skins'] = [{'joints': [first + k for k in range(len(names))], 'inverseBindMatrices': g.add(np.array(inv), 'MAT4', 16), 'skeleton': len(nodes) - 1}]
    for p in g.j['meshes'][nodes[holder]['mesh']]['primitives']:
        a = p['attributes']
        at = g.data(a['POSITION']).astype(float)
        m = world[holder]
        at = at @ m[:3, :3].T + m[:3, 3]
        a['POSITION'] = g.add(at, 'VEC3', 3)
        acc = g.j['accessors'][a['POSITION']]
        acc['min'], acc['max'] = at.min(0).tolist(), at.max(0).tolist()
        for what in ('NORMAL', 'TANGENT'):
            if what in a:
                v = g.data(a[what]).astype(float)
                q = v[:, :3] @ m[:3, :3].T
                a[what] = g.add(np.c_[q / np.maximum(np.linalg.norm(q, axis=1, keepdims=True), 1e-9), v[:, 3:]], 'VEC3' if what == 'NORMAL' else 'VEC4', 3)
        w = weigh(at, g.data(p['indices']).reshape(-1, 3), [rig[n] for n in names], names)
        best = np.argsort(-w, 1)[:, :4]
        few = np.take_along_axis(w, best, 1)
        few /= few.sum(1, keepdims=True)
        a['JOINTS_0'] = small(g, best)
        a['WEIGHTS_0'] = g.add(few, 'VEC4', 4)
    for k in ('translation', 'rotation', 'scale', 'matrix'):
        nodes[holder].pop(k, None)
    nodes[holder]['skin'] = 0
    g.save(out)


def small(g, vals):
    i = g.add(np.zeros((len(vals), 1)), 'VEC4', 4)
    b = np.asarray(vals, 'u1').tobytes()
    g.j['accessors'][i].update(componentType=5121)
    assert len(b) == len(vals) * 4
    v = g.j['bufferViews'][g.j['accessors'][i]['bufferView']]
    g.b[v['byteOffset']:v['byteOffset'] + len(b)] = b
    return i


def weigh(at, faces, bones, names):
    d = []
    for (up, a, b, thick), n in zip(bones, names):
        ab = b - a
        t = np.clip((at - a) @ ab / max(ab @ ab, 1e-9), 0, 1)
        far = np.linalg.norm(at - a - t[:, None] * ab, axis=1)
        if n[-1] in 'LR':
            # Nothing on the other side of the body
            far = far + np.maximum(0, -at[:, 0] * (1 if n[-1] == 'L' else -1)) * 3
        d.append(far / thick)
    d = np.maximum(np.stack(d, 1), 0.05)
    w = d ** -6.0
    w /= w.sum(1, keepdims=True)
    # Corners at the same place, where the picture has a seam, are one.
    _, same = np.unique(np.round(at, 5), axis=0, return_inverse=True)
    same = same.reshape(-1)
    n = same.max() + 1
    s = np.zeros((n, w.shape[1]))
    np.add.at(s, same, w)
    s /= s.sum(1, keepdims=True)
    edges = np.unique(np.sort(np.concatenate([same[faces[:, [0, 1]]], same[faces[:, [1, 2]]], same[faces[:, [2, 0]]]]), 1), axis=0)
    for _ in range(3):
        around, count = np.zeros_like(s), np.zeros((n, 1))
        for i, k in (edges.T, edges.T[::-1]):
            np.add.at(around, i, s[k])
            np.add.at(count, i, 1)
        s = 0.5 * s + 0.5 * around / np.maximum(count, 1)
    s[s < 0.02] = 0
    s /= s.sum(1, keepdims=True)
    return s[same]
