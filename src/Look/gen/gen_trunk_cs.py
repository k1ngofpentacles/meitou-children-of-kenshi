"""The model of a girl's trunk and the one move that takes the grown mesh to it (unit look-15; V163 to V167, V171 of
research/decisions-sitting-bodies-2026-12-25.md), and what the game is given of it (unit look-16). Nothing here draws a figure.

    gen_trunk_cs.py model     writes trunk-model.json: the lines a girl's trunk should have, by year from 3 to 17 and by level from hip joint (0)
                              to neck joint (1), in percent of her stature. ONCE: from then on that file is the model (V164), so this refuses when it is
                              there. (The front and back lines are read off a figure drawn from look.json, which look-16 changes.)
    gen_trunk_cs.py move      solves the profile of each mesh family against that file at 3 to 9 and writes trunk-move.json: the tables of the
                              move, the profile split into the items "trunk" and "trunk flank" (V192), their marks and radii, and the second model of V164
    gen_trunk_cs.py cs [second]    writes ../TrunkMoveData.g.cs from trunk-move.json. second: with the second model of V164, for its pictures only
    gen_trunk_cs.py sample    writes tools/cok-offline/trunk-points.txt: places of body points by the bench, which the offline check holds the game's code against
    gen_trunk_cs.py against <human|shek> <age> <waist> <file>    holds the places the game's code gave every point of the girl's mesh (the offline
                              program's `trunk-move`) against the bench's; ends with 1 when one is over 0.0002 mesh units off (V167)
    gen_trunk_cs.py check <human|shek>    reads both files back and prints the evidence for one family; ends with 1 when a limit of the decisions is not met

The bench, the figure and the geometry of the move are the trial's (research/trial-bodies-2026-12-25/tools), unchanged. In the game's words: at a level
a line is scaled by exp(c x (trunk + push x flank)), c the strength of the look layer PubDown in 64ths, push = clamp(1 + 0.5 x (Waist - 100) / 15, 0.4, 1.8).
"""
import importlib.util, json, sys
from pathlib import Path
import numpy as np
sys.dont_write_bytecode = True
HERE = Path(__file__).resolve().parent; MOD = HERE.parents[2]; ROOT = MOD.parents[1]
sys.path.insert(0, str(MOD / 'research/trial-bodies-2026-12-25/tools'))
from figures import Fig, lines, tape, bench, _paths, FAMILY as MESHES          # first: it puts the growth sitting's tools on the path
import fit, tape as TP, bodymodel as BM
_spec = importlib.util.spec_from_file_location('place', ROOT / 'tools/place.py'); _place = importlib.util.module_from_spec(_spec); _spec.loader.exec_module(_place)
for (_f, _s), _n in MESHES.items():                                            # the shipped meshes are not in git: a worktree reads the main folder's
    _paths.PATHS['%s%s' % (_f, _s)] = str(Path(_place.HOME) / 'mods' / MOD.name / 'mod/character/mesh' / _n)

MODEL, MOVE = HERE / 'trunk-model.json', HERE / 'trunk-move.json'
FAMILIES, YEARS, SOLVED = ('human', 'shek'), range(3, 18), range(3, 10)
GRID, UG, sm = np.arange(101) / 100, BM.UG, BM.sm
KEYS, KIND = ('side', 'front', 'back'), ('x', 'f', 'b')
LEVELS = {'side': slice(4, 75), 'front': slice(4, 77), 'back': slice(4, 71)}      # between hip and armpit, where the trial measured its misses
clock = lambda a: bench.steps(bench.curve('PubDown', 'F', a))
flat = lambda a: bench.steps(1 - bench.bust(a))
push = lambda waist: min(max(1 + 0.5 * (waist - 100) / 15, 0.4), 1.8)
# Choice: the marks' stretch. The engine tests a part of a body against the box radius x stretch, so each vector has nearly the proportions of its
# family's trunk (a small box touches fewer parts); a ratio of any two (ChestMorph.Mark too) differs by
# 0.016 or more, by 0.18 from every bulge of look.json; the test allows 0.001 (ChestBake.MarkerAxes).
STRETCH = {'human': {'trunk': (0.531, 1.0, 0.447), 'trunk flank': (0.547, 1.0, 0.463)}, 'shek': {'trunk': (0.613, 1.0, 0.461), 'trunk flank': (0.631, 1.0, 0.479)}}
# Choice: the second model's extra depth: nothing at 0.46 (her narrowest waist) and below, whole from the lower ribs (0.60) to the armpit (0.76), gone at 0.84
# where the front line's own window ends. One share for front and back and for both families.
EXTRA = sm(np.clip((UG - 0.46) / 0.14, 0, 1)) * (1 - sm(np.clip((UG - 0.76) / 0.08, 0, 1)))
band = lambda a, b, c, d: sm(np.clip((UG - a) / (b - a), 0, 1)) * (1 - sm(np.clip((UG - c) / (d - c), 0, 1)))
FLANK, KEEP = band(0.10, 0.24, 0.62, 0.74), band(0.04, 0.10, 0.74, 0.80)          # V192, 3: the levels that answer her Waist, and those the solve may touch
ANSWER, WAIST = 0.026, 46          # V192, 5: her half breadth's answer to 15 on Waist at 8, and the level it is checked at (0.46, her narrowest waist)
rnd = lambda t, n=4: np.round(np.asarray(t, float), n).tolist()
load = lambda p: json.loads(p.read_text(encoding='utf-8'))

def save(path, data):
    """One line for each innermost list, so that a diff can be read."""
    def text(v, pad=''):
        if isinstance(v, dict): return '{\n' + ',\n'.join('%s %s: %s' % (pad, json.dumps(k), text(x, pad + ' ')) for k, x in v.items()) + '\n' + pad + '}'
        if isinstance(v, list) and v and isinstance(v[0], list): return '[\n' + ',\n'.join(pad + ' ' + text(x, pad + ' ') for x in v) + '\n' + pad + ']'
        return json.dumps(v)
    path.write_text(text(data) + '\n', encoding='utf-8', newline='\n'); print('wrote', path.name, path.stat().st_size, 'bytes')

# ---------------------------------------------------------------------------------------------------------------- the model
def write_model():
    if MODEL.exists(): sys.exit('%s is there, and it is the model (V164): it is not made anew' % MODEL.name)
    T = fit.Targets('F'); T.G = tape(Fig('human', 'F', 18, 'grown')); out = {k: {} for k in KEYS}
    for a in YEARS:
        _, front, back = lines(BM.reference(a)); out['side'][str(a)] = rnd(T.outline(a, np.minimum(GRID, T.ax)), 3); out['front'][str(a)] = rnd(front, 3); out['back'][str(a)] = rnd(back, 3)
    # Choice: the side line is worked out with the human family's grown woman for both: with the Shek's own it differs by 0.00 to 0.03 percent of stature (3 to 17, hip to armpit).
    save(MODEL, dict(about="The lines of a girl's trunk by year: percent of her stature at levels 0, 0.01 .. 1 from hip joint to neck joint. side: half breadth (above the armpit, 0.74, held at "
                     "the armpit's); front, back: depth from the pelvis joint, bust laid flat. V164: this file is the model.", families={f: out for f in FAMILIES}))

def model(): return {f: {k: {int(a): np.array(v) for a, v in t[k].items()} for k in KEYS} for f, t in load(MODEL)['families'].items()}

# ---------------------------------------------------------------------------------------------------------------- the move
def figure(fam, age, prof, tie=None, g=None, adult=None):
    """The girl as the game would draw her (bust by its clock, breast bones tied by the bust still to come); g=0, tie=1: bust laid flat."""
    return Fig(fam.family, 'F', age, lambda V: fam.move(V, age, prof, g), tie=flat(age) if tie is None else tie, adult=adult)

def solve(fam, want, rounds=12):
    """The one profile (logarithms; side, front, back by UG) that brings the figure to the model's lines at 3 to 9, each age weighted by its clock."""
    one = (np.ones(len(UG)),) * 3; c = {a: clock(a) for a in SOLVED}; P = np.zeros((3, len(UG))); mid = {}; win = [BM.window(k) for k in KIND]
    for a in SOLVED: _, zf, zb = lines(figure(fam, a, one, 1.0, 0.0)); mid[a] = 0.5 * (zf - zb)
    for _ in range(rounds):
        add = np.zeros_like(P)
        for a in SOLVED:
            w, zf, zb = lines(figure(fam, a, tuple(np.exp(c[a] * P)), 1.0, 0.0)); t = want
            for k, r in enumerate((t['side'][a] / w, (t['front'][a] - mid[a]) / (zf - mid[a]), (t['back'][a] + mid[a]) / (zb + mid[a]))):
                add[k] += c[a] * np.interp(np.clip(UG, 0, 1), GRID, np.log(r))
        P += add / sum(v * v for v in c.values())
        for k in range(3): o = P[k].copy(); o[1:-1] = (P[k][:-2] + 2 * P[k][1:-1] + P[k][2:]) / 4; P[k] = win[k] * o
    return P

def deeper(P, share):
    """The second model: front and back half depth larger by one share of the grown body's half depth, so that both sides move out alike."""
    Q = P.copy(); Q[1:] = np.log(np.exp(P[1:]) + share * EXTRA); return Q

def chest_off(fam, Q, a): return 100 * (tape(figure(fam, a, tuple(np.exp(clock(a) * Q))))['chest_c'] / float(target(fam).girths(a)['chest_c']) - 1)

def target(fam):
    if not hasattr(fam, 'girl'): fam.girl = fit.Targets('F'); fam.girl.G = tape(Fig(fam.family, 'F', 18, 'grown'))
    return fam.girl

def radius(fam, stretch):
    """The smallest radius whose box (radius x stretch round Bip01 Spine1) holds what the move can move from 0.10 under the hip joint to the neck joint, 0.5 mesh units to spare."""
    V = fam.m.V; u = (V[:, 1] - fam.L['yt']) / (fam.L['yn'] - fam.L['yt']); k = (u >= -0.10) & (u <= 1) & (BM.trunk_share(fam.m) > 0)
    return float(((np.abs(V[k] - fam.m.bind['Bip01 Spine1']).max(0) + 0.5) / np.array(stretch)).max())

def flank(fam, P):
    """V192: the line that a Waist away from 100 adds (push - 1) times to the whole side profile. Solved at 8, so that her waist bone and this line together make her half
    breadth narrower at 85 and wider at 115 by one even share at every level of FLANK: the step the bone alone makes goes with it."""
    c = clock(8); side, front, back = (np.array(rnd(p)) for p in P); gain = c * (push(115) - 1); goal = ANSWER * np.interp(GRID, UG, FLANK); F = -np.log(1 - ANSWER * FLANK) / gain
    def breadth(waist): return tape(figure(fam, 8, tuple(np.exp(c * p) for p in (side + (push(waist) - 1) * F, front, back)), adult={'Waist': waist}))['w']
    for _ in range(8):
        w = {x: breadth(x) for x in (85, 100, 115)}; miss = ((np.log(w[85] / w[100]) - np.log(1 - goal)) - (np.log(w[115] / w[100]) - np.log(1 + goal))) / 2
        F = F + KEEP * np.interp(np.clip(UG, 0, 1), GRID, miss) / gain
        for _ in range(2): o = F.copy(); o[1:-1] = (F[:-2] + 2 * F[1:-1] + F[2:]) / 4; F = o
    return np.array(rnd(F))

def items(P, F):
    """At a Waist of 100 the two add up to the whole profile, so the split changes nothing there."""
    return {'trunk': {'side': rnd(np.array(rnd(P[0])) - F), 'front': rnd(P[1]), 'back': rnd(P[2])}, 'trunk flank': {'side': rnd(F)}}

def write_move():
    want = model(); fams = {f: BM.Family(f) for f in FAMILIES}; P = {f: solve(fams[f], want[f]) for f in FAMILIES}; F = {f: flank(fams[f], P[f]) for f in FAMILIES}
    worst = lambda s: max(abs(min(chest_off(fams[f], deeper(P[f], s), a), 0)) for f in FAMILIES for a in range(9, 13)); lo, hi = 0.0, 0.3
    # Choice: the smallest share that leaves the chest's girth 1.9 percent under at the worst of 9 to 12 (the limit is 2), not one that meets it
    for _ in range(12): mid = (lo + hi) / 2; lo, hi = (mid, hi) if worst(mid) > 1.9 else (lo, mid)
    out = dict(about='The move that takes the grown girl of a mesh family to trunk-model.json. Written by gen_trunk_cs.py move; not edited by hand. Lengths in mesh units, bind shape. '
                     'profile: logarithms of the factors at full strength of the layer PubDown, by the levels. second: the second model of V164, its trunk item instead of the first.',
               levels=UG.tolist(), eps=BM.EPS, push=dict(key='Waist', gain=0.5, lo=0.4, hi=1.8), share=round(hi, 4), families={})
    for f, fam in fams.items():
        C, L = fam.C, fam.L; marks = {n: dict(bone='Bip01 Spine1', stretch=list(s), radius=float(np.ceil(radius(fam, s) * 1000) / 1000)) for n, s in STRETCH[f].items()}
        out['families'][f] = dict({k: round(float(C[k]), 6) for k in ('x0', 'zax', 'tm', 'y0', 'y1', 'dmax')}, nh=C['nh'], ny=C['ny'], yt=round(L['yt'], 6), yn=round(L['yn'], 6),
                                  marks=marks, profile=items(P[f], F[f]), second=items(deeper(P[f], hi), F[f])['trunk'], **{k: rnd(L[k]) for k in ('w', 'zf', 'zb', 'zc')},
                                  base=rnd(C['base']), h=rnd(C['h']), sheet=rnd(C['H']), dist=rnd(C['D']), region=rnd(C['om']))
    save(MOVE, out)

class Filed(BM.Family):
    """A family as trunk-move.json holds it: what the game will be given."""
    def __init__(self, family):
        t = load(MOVE)['families'][family]; self.family, self.m, self.prof, self.t = family, BM.mesh(family, 'F'), {}, t; A = lambda k: np.ascontiguousarray(np.array(t[k], float))
        self.C = dict({k: t[k] for k in ('x0', 'zax', 'tm', 'y0', 'y1', 'dmax', 'nh', 'ny')}, base=A('base'), h=A('h'), H=A('sheet'), D=A('dist'), om=A('region'))
        self.L = dict(yt=t['yt'], yn=t['yn'], x0=t['x0'], w=A('w'), zf=A('zf'), zb=A('zb'), zc=A('zc'))
    def at(self, age, waist=100, second=False):
        t = self.t['second'] if second else self.t['profile']['trunk']; f = push(waist) * np.array(self.t['profile']['trunk flank']['side'])
        return tuple(np.exp(clock(age) * (np.array(t[k]) + (f if k == 'side' else 0))) for k in KEYS)

# ---------------------------------------------------------------------------------------------------------------- what the game is given
def write_cs(second=False):
    d = load(MOVE); L = d['levels']; fl = lambda v: ('%.6f' % v).rstrip('0').rstrip('.').replace('-0', '0' if abs(v) < 5e-7 else '-0') + 'f'
    arr = lambda t: '[' + ', '.join(fl(x) for x in t) + ']'; flat_ = lambda g: arr([x for row in g for x in row]); vec = lambda t: 'new(%s)' % ', '.join(fl(x) for x in t)
    assert d['eps'] == 0.15 and d['push'] == dict(key='Waist', gain=0.5, lo=0.4, hi=1.8) and max(abs(b - a - 0.02) for a, b in zip(L, L[1:])) < 1e-9 and list(d['families']) == list(FAMILIES)
    out = ['// Generated by src/Look/gen/gen_trunk_cs.py%s from src/Look/gen/trunk-move.json. Not edited by hand.' % (' cs second (V164: FOR PICTURES ONLY)' if second else ' cs'), 'namespace MeitouChildrenOfKenshi;', '',
           'internal static class TrunkMoveData', '{', '    internal const float Level0 = %s, LevelStep = %s;' % (fl(L[0]), fl(0.02)), '',
           '    /// <summary>0: the human child mesh, 1: the Shek. Lengths in mesh units, bind shape; the profiles are logarithms of the factors at full strength.</summary>',
           '    internal static readonly TrunkMove.Family[] Families =', '    [']
    for name in FAMILIES:
        f = d['families'][name]; assert len(f['base']) == f['ny'] and len(f['base'][0]) == f['nh']; t = f['second'] if second else f['profile']['trunk']
        out += ['        // ' + name, '        new(%s, %s, %s, %d, %s, %s, %d, %s,' % (fl(f['x0']), fl(f['zax']), fl(f['tm']), f['nh'], fl(f['y0']), fl(f['y1']), f['ny'], fl(f['dmax']))]
        out += ['            %s,' % flat_(f[k]) for k in ('base', 'h', 'sheet', 'dist', 'region')]
        out += ['            %s, %s, %s,' % (fl(f['yt']), fl(f['yn']), ', '.join(arr(f[k]) for k in ('w', 'zf', 'zb', 'zc')))]
        for n, p in (('trunk', t), ('trunk flank', dict(f['profile']['trunk flank'], front=[], back=[]))):
            m = f['marks'][n]; assert m['bone'] == 'Bip01 Spine1'
            out += ['            new("%s", %s, %s, %s)%s' % (n, vec(m['stretch']), fl(m['radius']), ', '.join(arr(p[k]) for k in KEYS), ',' if n == 'trunk' else '),')]
    path = HERE.parent / 'TrunkMoveData.g.cs'; path.write_text('\n'.join(out + ['    ];', '}', '']), encoding='utf-8', newline='\n'); print('wrote', path.name, path.stat().st_size, 'bytes')

HELD = (5, 8, 12)      # Choice: the three ages of V167's last point: before the bust's clock, and in it
def write_sample():
    """Every point of the check's lines: family, age, waist, the place in the mesh, the place the bench gives it. Arms' points are left out: their share is the mesh's."""
    out = ['# Written by src/Look/gen/gen_trunk_cs.py sample: where the bench puts body points of a girl (trunk-move.json). family age waist | x y z | x y z']
    for f in FAMILIES:
        fam = Filed(f); V = fam.m.V; u = (V[:, 1] - fam.L['yt']) / (fam.L['yn'] - fam.L['yt']); k = np.flatnonzero((BM.trunk_share(fam.m) == 1) & (u > -0.1) & (u < 1))
        for a, waist in ((5, 100), (8, 115), (12, 85), (14, 100)):
            new = fam.move(V, a, fam.at(a, waist)); far = np.linalg.norm(new - V, axis=1); pick = sorted(set(k[::len(k) // 40]) | set(k[np.argsort(-far[k])[:200:10]]))
            out += ['%s %d %d | %s | %s' % (f, a, waist, ' '.join('%.6f' % x for x in V[i]), ' '.join('%.6f' % x for x in new[i])) for i in pick]
    path = ROOT / 'tools/cok-offline/trunk-points.txt'; path.write_text('\n'.join(out) + '\n', encoding='utf-8', newline='\n'); print('wrote', path.name, len(out) - 1, 'points')

def against(f, age, waist, file):
    fam = Filed(f); V = fam.m.V; got = np.loadtxt(file); assert got.shape == (len(V), 6), 'the file has %s points, the mesh %d' % (got.shape, len(V))
    assert np.abs(got[:, :3] - V).max() < 1e-5, 'the points are not in the order of the bench'
    new = fam.move(V, age, fam.at(age, waist)); off = np.linalg.norm(got[:, 3:] - new, axis=1); moved = np.linalg.norm(new - V, axis=1) > 1e-6
    print('%s girl of %d, Waist %d: %d points, %d moved by the bench, %d by the game; furthest apart %.6f mesh units (limit 0.0002), the furthest move %.3f'
          % (f, age, waist, len(V), moved.sum(), (np.linalg.norm(got[:, 3:] - got[:, :3], axis=1) > 1e-6).sum(), off.max(), np.linalg.norm(new - V, axis=1).max())); return bool(off.max() > 0.0002)

# ---------------------------------------------------------------------------------------------------------------- the evidence
def check(f):
    want = model(); bad = []; sys.path.insert(0, str(ROOT / 'tools')); import look as LK; _, belly = LK.read(MOD.name, 'girl-belly')
    def held(what, got, limit): bad.extend([] if got <= limit + 1e-9 else ['%s: %.2f, at most %.2f' % (what, got, limit)]); return '%5.2f%s' % (got, ' ' if got <= limit + 1e-9 else '!')
    print('Written by src/Look/gen/gen_trunk_cs.py check, from trunk-model.json and trunk-move.json. Percent of stature unless it says otherwise; ! = over the limit.')
    if f:
        fam = Filed(f); T = target(fam); live = {}; two = {}; miss = lambda l, k, a: float(np.abs(l[KEYS.index(k)] - want[f][k][a])[LEVELS[k]].max())
        print('\n== %s\nWorst miss between hip and armpit. Limits (V167): side 0.40 at 3, 0.30 from 4 on, bust in place; front 0.15 from 3 to 12; back 0.25.' % BM.NAMES[f])
        # Choice: front and back are held against the lines with the bust laid flat, as the lines were read; the front with the bust in place is printed beside it.
        print('age  side   front  back   front, bust in place | girth/target: navel, 0.46 (narrowest by the tables), chest at the armpit   (percent off) | second model: navel, chest off')
        for a in YEARS:
            live[a] = figure(fam, a, fam.at(a)); two[a] = figure(fam, a, fam.at(a, second=True)); l, lay = lines(live[a]), lines(figure(fam, a, fam.at(a), 1.0, 0.0)); g = T.girths(a); t, t2 = tape(live[a]), tape(two[a]); t['natural_c'] = 100 * TP.girth(live[a], fit.YNAT) / live[a].H
            off = lambda t, k: 100 * (t[k] / float(g[k]) - 1); n = '%s at %d, ' % (f, a)
            print('%3d %s %s %s  %5.2f                | ' % (a, held(n + 'side', miss(l, 'side', a), 0.40 if a == 3 else 0.30), held(n + 'front', miss(lay, 'front', a), 0.15 if a <= 12 else 9), held(n + 'back', miss(lay, 'back', a), 0.25), miss(l, 'front', a))
                  + '  '.join('%.1f/%.1f' % (t[k], g[k]) for k in ('waist_c', 'natural_c', 'chest_c')) + '   (%s)' % '  '.join('%+.1f' % off(t, k) for k in ('waist_c', 'natural_c', 'chest_c')) + '   | %+.1f  %+.1f' % (off(t2, 'waist_c'), off(t2, 'chest_c')))
            if 9 <= a <= 12: held(n + "second model's chest girth off", abs(off(t2, 'chest_c')), 2.0)
        V = fam.m.V; still = float(np.abs(fam.move(V, 18, fam.at(18)) - V).max()); print('at 18 the move moves a body point by at most %.1e mesh units' % still); held(f + ' at 18', still, 0.0002)
        new = BM.Family(f); apart = max(float(np.abs(np.asarray(x[k], float) - y[k]).max()) for x, y in ((fam.C, new.C), (fam.L, new.L)) for k in y if k != 'info')      # no limit above sees a wrong bust table
        print('the filed tables differ from ones made anew from the mesh by at most %.5f' % apart); held(f + ' tables, a ten-thousandth of a mesh unit apart', apart * 1e4, 1.0)
        num = {a: (BM.numbers(live[a])[1], BM.numbers(two[a])[1]) for a in (3, 4, 5, 6, 7, 8, 9, 10, 12, 14)}
        print('deepest hollow across the chest, limit 0.30 at 5 to 10: first ' + ' '.join('%d:%s' % (a, held('%s at %d, hollow' % (f, a), num[a][0]['dent'][0], 0.30)) for a in range(5, 11)) + '| second ' + ' '.join('%d: %.2f' % (a, num[a][1]['dent'][0]) for a in range(5, 11)))
        print('front furthest out at, first/second (limit: 0.02 apart at 8, 10, 12): ' + '  '.join('%d: %.2f/%.2f' % (a, num[a][0]['peak'], num[a][1]['peak']) for a in (8, 10, 12)))
        for a in (8, 10, 12): held('%s at %d, second model: front furthest out, apart' % (f, a), abs(num[a][0]['peak'] - num[a][1]['peak']), 0.02)
        d = {a: [np.array(x) - np.array(y) for x, y in zip(lines(two[a]), lines(live[a]))] for a in (9, 10, 11, 12)}
        print('second model: front, back further out at 0.68 by ' + '  '.join('%d: %.2f, %.2f' % (a, d[a][1][68], d[a][2][68]) for a in d) + '; at 0.45 and below by at most %.3f' % max(np.abs(d[a][k][:46]).max() for a in d for k in (1, 2)))
        print("belly ahead of the hips' front, by the look girl-belly:" if f == 'human' else 'belly ahead (the look has no Shek):', end='')
        for a in belly['ages']:
            t = tape(live[a]); v = round(float(t['zf'][30] - t['zf'][0]), 2); low, high, _ = LK.held(belly, 'belly-ahead', a) if f == 'human' else (None, None, None)
            out = low and v < low[0] - 1e-9 or high and v > high[0] + 1e-9; print(' %d: %.2f (%s to %s)%s' % (a, v, '%.2f' % low[0] if low else '..', '%.2f' % high[0] if high else '..', ' OUTSIDE' if out else ''), end='')
        # The step is tape's `widening`, the steepest widening going up: G1 of the growth sitting calls that "outward step" (its 16 to 17 degrees are that row of before-tape.txt), and V152 and V166 follow it.
        built = lambda a, w: tape(Fig(f, 'F', a, 'built', adult={'Waist': w})); drawn = lambda a, w: tape(figure(fam, a, fam.at(a, w), adult={'Waist': w}))
        print("\nsteepest outward step of her side line, degrees, by her Waist (limit 8 at 6, V166; in brackets the girl of today's build)")
        for a in (4, 6, 8, 10): print('%3d   ' % a + '   '.join('%d: %s (%.1f)' % (w, held('%s at 6, Waist %d, outward step' % (f, w), drawn(a, w)['widening'], 8.0) if a == 6 else '%5.2f ' % drawn(a, w)['widening'], built(a, w)['widening']) for w in (85, 100, 115)))
        ask = {'girl': lambda w: drawn(8, w), 'today': lambda w: built(8, w), 'boy': lambda w: tape(Fig(f, 'M', 8, adult={'Waist': w}))}; ans = {}      # today: the girl of today's build
        for who, draw in ask.items():
            w = {x: draw(x)['w'] for x in (85, 100, 115)}; r = lambda x: 100 * (w[x] / w[100] - 1); ans[who] = {x: (r(x)[29], r(x)[46], float(r(x)[24:63].mean())) for x in (85, 115)}
        print("the flank's breadth at 8 for a Waist of 85 and 115, percent (V192, 5: a girl's narrowest waist 2.6, within 0.3; her share of a boy's is no limit)")
        for x, way in ((85, -1), (115, 1)): held('%s at 8, Waist %d, narrowest waist, off its answer of 2.6 percent' % (f, x), abs(way * ans['girl'][x][1] - 100 * ANSWER), 0.3)
        for who in ask: print('  %-5s ' % who + '   '.join('%d: navel %+.1f, narrowest waist %+.1f, mean of 0.24 to 0.62 %+.1f' % (x, *ans[who][x]) for x in (85, 115)))
        print('  girl over boy: ' + '   '.join('%d: %s' % (x, ', '.join('%.2f' % (g / b) for g, b in zip(ans['girl'][x], ans['boy'][x]))) for x in (85, 115)))
        for n, m in fam.t['marks'].items(): need = radius(fam, m['stretch']); print('mark "%s": stretch %s, smallest radius %.3f, filed %.3f' % (n, m['stretch'], need, m['radius'])); held('%s, "%s": radius short by' % (f, n), need - m['radius'], 0)
    print('\n%s' % ('every limit is met' if not bad else 'NOT MET:\n  ' + '\n  '.join(bad))); return bool(bad)

if __name__ == '__main__':
    what = sys.argv[1:]
    if what[:1] == ['against'] and len(what) == 5 and what[1] in FAMILIES: sys.exit(against(what[1], int(what[2]), int(what[3]), what[4]))
    do = {('cs',): write_cs, ('cs', 'second'): lambda: write_cs(True), ('sample',): write_sample, ('model',): write_model, ('move',): write_move, **{('check', f): lambda f=f: check(f) for f in FAMILIES}}.get(tuple(what))
    sys.exit(do() if do else __doc__)
