"""Which bones of ours do what which of his do, and which clips each animal has."""


def his(tail=7, snout=(-0.6, 0.8)):
    return {
        'spine': ['Back', 'Torso', 'Torso2', 'Torso3'], 'neck': ['Neck1', 'Neck2', 'Neck3'], 'head': 'Head', 'snout': snout, 'tail': [f'Tail{k}' for k in range(1, tail + 1)], 'rear': ['RL', 'RR'],
        'legs': {
            **{'F' + s: {'bones': [f'FrontUpperLeg.{s}', f'FrontLowerLeg.{s}'], 'foot': f'IKFrontLeg.{s}'} for s in 'LR'},
            **{'R' + s: {'bones': [f'BackLeg.{s}', f'BackUpperLeg.{s}', f'BackLowerLeg.{s}'], 'foot': f'IKBackLeg.{s}'} for s in 'LR'},
        },
    }


SOURCES = {
    'horse': ('Horse-qvTrSG9pZF', his()),
    'donkey': ('Donkey-qmX6nhnvp7', his()),
    'bull': ('Bull-a8PIIYwF7r', his()),
    'wolf': ('Wolf-P1gU3Qkr9r', his(tail=8)),
}


def named(bone, side):
    """a@ is a.L and a.R. a|b is a on the left and b on the right, where both sides have other names."""
    return (bone.split('|')['LR'.index(side)] if '|' in bone else bone).replace('@', side)


def bug(prefix):
    return {
        'spine': ['Body'], 'neck': ['Thorax'], 'head': 'Head', 'snout': (0, 1), 'tail': [], 'rear': ['BL', 'BR'],
        'legs': {k + s: {'bones': [f'{n}Leg.{s}', f'{n}Leg2.{s}'], 'foot': f'{n}Foot2.{s}' if n == 'Front' and s == 'R' else f'{n}Foot.{s}'}
                 for k, n in (('F', 'Front'), ('M', 'MidFront'), ('N', 'MidBack'), ('B', 'Back')) for s in 'LR'},
    }


SOURCES.update({
    'frog': ('Frog-9Z2V8fpazF', {
        'spine': ['Hips', 'Torso', 'Shoulders'], 'neck': ['Neck'], 'head': 'Head', 'snout': (0, 1), 'tail': [], 'rear': ['RL', 'RR'],
        'legs': {**{'F' + s: {'bones': [f'FrontUpLeg.{s}', f'FrontLowLeg.{s}'], 'foot': f'FrontFoot.{s}'} for s in 'LR'},
                 **{'R' + s: {'bones': [f'BackLeg.{s}', f'BackUpLeg.{s}'], 'foot': f'BackLowLeg.{s}'} for s in 'LR'}}}),
    'spider': ('Spider-yRYJiAJyiM', bug('Spider')),
    'raptor': ('Velociraptor-cnlGH2UcDd', {
        'spine': ['Hips', 'Torso', 'Shoulders'], 'neck': ['Neck'], 'head': 'Head', 'snout': (-0.3, 0.95), 'tail': [f'Tail{k}' for k in range(1, 6)], 'rear': ['RL', 'RR'],
        'legs': {'R' + s: {'bones': [f'BackUpLeg.{s}', f'BackLowLeg.{s}'], 'foot': f'BackFoot.{s}'} for s in 'LR'}}),
})


def six(ours, his):
    """Legs that stick out, with the knee above the rest."""
    return {k + s: {'bones': [f'{n}{s}', f'{n}shin{s}', f'{n}foot{s}'], 'pole': (0.5 if s == 'L' else -0.5, 1, 0), 'like': h + s} for (k, n), h in zip(ours, his) for s in 'LR'}


def legs(front, rear, knee, stifle=(0, 0, 1), elbow=0):
    """front and rear: the names with @ for the side. knee: which way the foreleg bends. elbow: which of the front ones is where his foreleg begins."""
    return {
        **{'F' + s: {'bones': [named(b, s) for b in front], 'pole': knee, 'elbow': elbow} for s in 'LR'},
        **{'R' + s: {'bones': [named(b, s) for b in rear], 'pole': stifle} for s in 'LR'},
    }


PAIRS = [('FL', 'FR'), ('RL', 'RR')]

# Two feet across from each other come down together. The ones behind are a little early, as they are with real ones.
TROT = {'FL': (0.0, 0.42), 'RR': (0.98, 0.42), 'FR': (0.5, 0.42), 'RL': (0.48, 0.42)}


def grazer(slow=1.0):
    return [
        {'as': 'idle', 'of': 'Idle', 'loop': True}, {'as': 'idle2', 'of': 'Idle_2', 'loop': True}, {'as': 'low', 'of': 'Idle_Headlow', 'loop': True},
        {'as': 'eat', 'of': 'Eating', 'loop': True, 'grazes': True},
        {'as': 'walk', 'of': 'Walk', 'loop': True, 'gait': True},
        {'as': 'trot', 'of': 'Walk', 'loop': True, 'gait': True, 'speed': 1.17 / 0.68, 'phases': TROT, 'bob': (0.035, 0.2), 'sinks': 0.01, 'lift': 1.35, 'stride': 1.25},
        {'as': 'run', 'of': 'Gallop', 'loop': True, 'gait': True, 'stride': 1.2},
        {'as': 'leap', 'of': 'Gallop_Jump', 'flies': True}, {'as': 'jump', 'of': 'Jump_toIdle', 'flies': True},
        {'as': 'hit-left', 'of': 'Idle_HitReact_Left'}, {'as': 'hit-right', 'of': 'Idle_HitReact_Right'},
        {'as': 'kick', 'of': 'Attack_Kick'}, {'as': 'butt', 'of': 'Attack_Headbutt'}, {'as': 'dies', 'of': 'Death', 'falls': True},
        {'as': 'rears', 'of': 'Idle', 'to': 1.8, 'rears': [(0, 0), (0.12, -5), (0.42, 46), (0.55, 48), (0.85, 0), (1, 0)]},
    ]


# Hares push off with both hind legs at once and land on one foreleg after the other.
BOUND = {'RL': (0.44, 0.24), 'RR': (0.48, 0.24), 'FL': (0.94, 0.22), 'FR': (0.06, 0.22)}


def hunter(gait='Gallop'):
    return [
        {'as': 'idle', 'of': 'Idle', 'loop': True}, {'as': 'idle2', 'of': 'Idle_2', 'loop': True}, {'as': 'low', 'of': 'Idle_2_HeadLow', 'loop': True},
        {'as': 'eat', 'of': 'Eating', 'loop': True, 'grazes': True},
        {'as': 'lurk', 'of': 'Idle_2_HeadLow', 'loop': True, 'sinks': 0.42},
        {'as': 'walk', 'of': 'Walk', 'loop': True, 'gait': True},
        {'as': 'trot', 'of': 'Walk', 'loop': True, 'gait': True, 'speed': 1.04 / 0.52, 'phases': TROT, 'bob': (0.03, 0.2), 'sinks': 0.01, 'lift': 1.2, 'stride': 1.2},
        {'as': 'run', 'of': 'Gallop', 'loop': True, 'gait': True, 'stride': 1.2},
        {'as': 'leap', 'of': 'Gallop_Jump'}, {'as': 'jump', 'of': 'Jump_ToIdle'},
        {'as': 'hit-left', 'of': 'Idle_HitReact_Left'}, {'as': 'hit-right', 'of': 'Idle_HitReact_Right'},
        {'as': 'bite', 'of': 'Attack', 'jaw': [(0, 0), (0.3, 28), (0.45, 30), (0.55, 0), (1, 0)]}, {'as': 'dies', 'of': 'Death', 'falls': True},
    ]


# On its hind legs, and down again with both paws
REARS = [
    {'as': 'rears', 'of': 'Idle', 'to': 1.2, 'rears': [(0, 0), (0.15, -6), (0.55, 58), (0.7, 62), (1, 60)]},
    {'as': 'slams', 'of': 'Idle', 'to': 1.1, 'rears': [(0, 60), (0.06, 58), (0.24, -9), (0.4, -7), (0.8, 0), (1, 0)]},
]


def kin(by, clips, long, tail=7, **more):
    """One with his bones, from art/moves/bodies.py. A few of them have other names, which the game looks for."""
    s = his(tail)
    ours = {'Torso2': 'spine2', 'Neck1': 'neck1', 'Head': 'head'}
    front, back = ('FrontUpperLeg.@', 'FrontLowerLeg.@', 'IKFrontLeg.@'), ('BackLeg.@', 'BackUpperLeg.@', 'BackLowerLeg.@', 'IKBackLeg.@')
    # Whatever he never made is made here, on the same bones. All the rest is his, as it is.
    clips = [{**c, 'own': True} if c['as'] in ('trot', 'lurk', 'stalk', 'rears', 'slams') else {k: v for k, v in c.items() if k in ('as', 'of', 'loop', 'falls', 'gait')} for c in clips]
    return {
        'kin': True, 'by': by, 'long': long, 'spine': [ours.get(x, x) for x in s['spine']], 'neck': [ours.get(x, x) for x in s['neck']], 'head': 'head', 'tail': s['tail'], 'rear': ['RL', 'RR'], 'pairs': PAIRS,
        'legs': legs(front, back, (0, 0, -1)), 'clips': clips, **more,
    }


def simple(by, clips, long, **more):
    """One with his bones that does nothing but what he made for it"""
    return {'kin': True, 'by': by, 'long': long, 'spine': [], 'legs': {}, 'pairs': [], 'clips': [dict(zip(('as', 'of'), c.rstrip('*!').split('=')), **({'loop': True} if c[-1] == '*' else {}), **({'falls': True} if c[-1] == '!' else {})) for c in clips.split()], **more}


BEASTS = {
    'horse': kin('horse', grazer(), 2.32),
    'mule': kin('donkey', grazer(), 2.05),
    'wolf': kin('wolf', hunter(), 1.95, 8),
    'cat': {
        'by': 'wolf', 'long': 2.1, 'looks': -14, 'snout': (-0.35, 0.94), 'face': 45.0, 'hangs': (38.0, 45.0), 'jaw': 'jaw',
        'spine': ['hips', 'spine2', 'chest'], 'neck': ['neck1', 'neck2'], 'head': 'head',
        'tail': ['tail_01', 'tail_02', 'tail1', 'tail2', 'tail_05', 'tail3', 'tail4', 'tail_08', 'tail_09'], 'rear': ['RL', 'RR'], 'pairs': PAIRS,
        'legs': legs(['clavicle.@', 'frontLwr.@', 'frontHorselink.@'], ['rearUpr.@', 'rearLwr.@', 'rearHorselink.@', 'rearFoot.@'], (0, 0, -1)),
        'clips': hunter() + [{'as': 'stalk', 'of': 'Walk', 'loop': True, 'gait': True, 'sinks': 0.24, 'lift': 0.7}],
    },
    'bear': {
        'by': 'wolf', 'long': 2.35, 'snout': (-0.45, 0.89), 'face': 50.0, 'hangs': (35.0, 45.0),
        'spine': ['hips', 'spine2', 'spine_03', 'spine_04', 'chest'], 'neck': ['neck_01', 'neck1'], 'head': 'head', 'tail': [], 'rear': ['RL', 'RR'], 'pairs': PAIRS,
        'legs': legs(['frontUpr.@', 'frontLwr.@', 'frontHorselink.@'], ['rearUpr.@', 'rearLwr.@', 'rearFoot.@'], (0, 0, -1)),
        'clips': hunter() + REARS,
    },
    'boar': {
        'by': 'bull', 'long': 1.55, 'strides': 1.2, 'snout': (-0.45, 0.89), 'face': 55.0, 'hangs': (20.0, 40.0),
        'spine': ['hips', 'spine2', 'chest'], 'neck': ['neck_01', 'neck1', 'neck2'], 'head': 'head', 'tail': ['tail1', 'tail2', 'tail_03', 'tail3', 'tail_05', 'tail4', 'tail_07'],
        'rear': ['RL', 'RR'], 'pairs': PAIRS,
        'legs': legs(['frontUpr.@', 'frontLwr.@', 'frontHorselink.@'], ['rearLeg.@_01', 'rearLwr.@', 'rearHorselink.@', 'rearToe.@'], (0, 0, -1), elbow=1),
        'clips': grazer(),
    },
    'rabbit': {
        'own': True, 'by': 'wolf', 'long': 0.62, 'looks': 30, 'snout': (-0.4, 0.9), 'face': 60.0, 'hangs': (10.0, 20.0), 'leans': 22.0,
        'spine': ['hips', 'spine_02', 'spine2', 'spine_04', 'spine_05', 'chest'], 'neck': ['neck1'], 'head': 'head', 'tail': ['tail2', 'tail_02'], 'rear': ['RL', 'RR'], 'pairs': PAIRS,
        'legs': legs(['clavicle.L|frontLeg.R_01', 'frontUpr.L|clavicle.R', 'frontLwr.@'], ['rearUpr.@', 'rearLwr.@', 'rearHorselink.@'], (0, 0, -1), (0, 0, -1)),
        'clips': [c for c in hunter() if c['as'] not in ('run', 'walk', 'trot', 'lurk', 'bite')] + [
            {'as': 'walk', 'of': 'Gallop', 'loop': True, 'gait': True, 'speed': 0.85, 'phases': BOUND, 'trunk': 0.5, 'stride': 0.55, 'lift': 0.5, 'moves': [0, 0.5, 0.5]},
            {'as': 'run', 'of': 'Gallop', 'loop': True, 'gait': True, 'speed': 1.2, 'phases': BOUND, 'stride': 1.4},
        ],
    },
    'lizard': {
        'own': True, 'by': 'wolf', 'long': 2.6, 'snout': (-0.1, 0.99), 'face': 30.0, 'hangs': (25.0, 30.0), 'wide': 1.0, 'middle': 0.107, 'drags': True, 'bits': True,
        'spine': ['root', 'spine2', 'chest'], 'neck': ['neck1'], 'head': 'head', 'tail': ['tail_01', 'tail_02', 'tail1', 'tail2', 'tail4', 'tail_06'], 'rear': ['RL', 'RR'], 'pairs': PAIRS, 'wags': 0.5,
        'legs': {**{'F' + s: {'bones': [f'frontUpr.{s}', f'frontLwr.{s}', f'frontHorselink.{s}'], 'pole': (0.8 if s == 'L' else -0.8, 0.3, -0.6)} for s in 'LR'},
                 **{'R' + s: {'bones': [f'rearUpr.{s}', f'rearLwr.{s}', f'rearHorselink.{s}'], 'pole': (0.7 if s == 'L' else -0.7, 0.3, 0.8)} for s in 'LR'}},
        'clips': [{**c, 'sways': 14, 'tail': 0.25} if c['as'] in ('walk', 'trot', 'run') else {**c, 'tail': 0.0 if c['as'] in ('bite', 'eat', 'dies') else 0.3} for c in hunter() if c['as'] not in ('low', 'lurk')] + REARS,
    },
    'toad': simple('frog', 'idle=Frog_Idle* hop=Frog_Jump* bite=Frog_Attack dies=Frog_Death!', 1.5),
    'crawler': simple('spider', 'idle=Spider_Idle* walk=Spider_Walk* bite=Spider_Attack jump=Spider_Jump dies=Spider_Death!', 1.9),
    'scorpion': {
        'own': True, 'bones': True, 'by': 'spider', 'long': 1.9, 'snout': (0, 1), 'spine': ['body'], 'neck': ['neck'], 'head': 'head', 'tail': [], 'stinger': [f'tail{k}' for k in range(1, 7)], 'rear': ['BL', 'BR'],
        'pairs': [(k + 'L', k + 'R') for k in 'FMNB'], 'legs': six([('F', 'front'), ('M', 'second'), ('N', 'third'), ('B', 'rear')], 'FMNB'),
        'clips': [{'as': 'idle', 'of': 'Spider_Idle', 'loop': True, 'sting': [(0, 0), (0.5, 5), (1, 0)]}, {'as': 'walk', 'of': 'Spider_Walk', 'loop': True, 'gait': True, 'sting': [(0, 0), (0.5, 4), (1, 0)]},
                  {'as': 'bite', 'of': 'Spider_Attack', 'speed': 0.8, 'sting': [(0, 0), (0.28, -24), (0.36, -26), (0.46, 80), (0.6, 74), (1, 0)]},
                  {'as': 'guards', 'of': 'Spider_Idle', 'loop': True, 'raises': {'F': (0.75, 0.1)}, 'sting': [(0, 16), (0.5, 21), (1, 16)]},
                  {'as': 'dies', 'of': 'Spider_Death', 'falls': True, 'head': 0.2, 'uncurls': [(0, 0), (0.35, 0), (0.7, 0.9), (1, 0.93)]}],
    },
    'fowl': {
        'own': True, 'bones': True, 'by': 'raptor', 'long': 0.41, 'snout': (-0.1, 0.99), 'face': 62.0, 'hangs': (55.0, 70.0), 'leans': 60.0,
        'spine': ['hips', 'chest'], 'neck': ['neck1', 'neck2'], 'head': 'head', 'tail': ['tail1', 'tail2'], 'wags': 0.3, 'rear': ['RL', 'RR'], 'pairs': [('RL', 'RR')],
        'legs': {'R' + s: {'bones': [f'thigh{s}', f'shin{s}', f'foot{s}'], 'pole': (0, 0, -1)} for s in 'LR'},
        'clips': [{'as': 'idle', 'of': 'Velociraptor_Idle', 'loop': True}, {'as': 'walk', 'of': 'Velociraptor_Run', 'loop': True, 'gait': True, 'speed': 0.7, 'stride': 0.6, 'lift': 0.8, 'trunk': 0.6}, {'as': 'run', 'of': 'Velociraptor_Run', 'loop': True, 'gait': True},
                  {'as': 'eat', 'of': 'Velociraptor_Idle', 'loop': True, 'grazes': [(0, 0), (0.1, 0), (0.2, 0.8), (0.25, 1), (0.31, 0.75), (0.37, 1), (0.43, 0.75), (0.5, 1), (0.6, 0.8), (0.72, 0), (1, 0)]},
                  {'as': 'jump', 'of': 'Velociraptor_Jump'}, {'as': 'dies', 'of': 'Velociraptor_Death', 'falls': True}],
    },
}
