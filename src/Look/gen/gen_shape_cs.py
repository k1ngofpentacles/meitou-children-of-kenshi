"""The shape of a child's head, trunk, limbs and (Shek) horns by the growth tables (V244, V245, V246; answers 391 and 393), as the game is given it.

    gen_shape_cs.py take <numbers.json>    writes growth-shape.json: the numbers by year from the growth lane's file (runs/_sitting-carry/model/v245-for-building.json, sha1 54e86919)
                                           with what the rule needs of the grown meshes: marks, limbs' middle lines, the body's surface about them. Needs the growth lane's
                                           bench (runs/_sitting-carry, not in git) and is run once; the numbers themselves are the growth lane's and are not changed here
    gen_shape_cs.py take-shek <numbers.json> <shek-for-building.json>    the same for the Shek meshes (sha1 182ebe43): the human body's numbers as they stand, the head's own with every
                                           side-to-side factor at 1 (answer 393; the file has B's), and the horns and spikes. After take
    gen_shape_cs.py take-horns             the horns' and spikes' growth anew, by course C (V246's addition of 2026-12-27, answer 414: a quarter of the grown length at 3) and without the four on
                                           top of a boy's head (answer 410). First makes the filed course anew and stops where it differs. After take-shek
    gen_shape_cs.py take-faces <shek-D.json>    the Shek heads' breadths and the depth of their eyes (V246's last addition, answer 423: "Build B"; sha1 395d4ed4): the human child's
                                           breadths, which try C had left at 1 (answer 393), and its eyes' depth by the Shek head's size. Needs no bench. After take-horns
    gen_shape_cs.py take-girls <girls-head-human.json> <girls-head-shek.json> <v245-for-building.json> <shek-for-building.json>    the girls' heads anew, human and Shek, solved without
                                           their face keys up_chin and narrow_jaw (V244's tenth addition, answer 428: "Build B"; sha1 05982bfb and 369f1051); since the eleventh addition (answer 438) girls-head-nose-human.json and girls-head-nose-shek.json, sha1 eda47b12 and 68d38e2e (aec777e8 before its breadths were put right), over those two). First makes the filed heads
                                           anew from the two older files and stops where they differ. Needs no bench. After take-faces
    gen_shape_cs.py cs                     writes ../GrowthShapeData.g.cs from growth-shape.json

The rule itself is GrowthShape.cs and HeadRule.cs; tools/cok-offline/growth-shape.sh holds it against the bench.
"""
import collections, json, sys
from pathlib import Path
HERE = Path(__file__).resolve().parent; DATA = HERE / 'growth-shape.json'
LEVEL0, STEP, LEVELS, ANGLES, BINS, YEARS = -0.16, 0.02, 55, 24, 35, 19
MARKS = ('n', 'sn', 'gn', 'tL', 'tR', 'psL', 'piL', 'euL', 'v', 'fv', 'vb', 'f60', 'f80', 'f99')          # HeadRule.Mark's order
PLACES = ('eu', 'ft', 'zy', 't', 'go')
# Choice: the marks' stretch, by the rule of gen_trunk_cs.py: ratios apart from every other mark's by 0.016 or more. The box (radius x stretch about Bip01 Spine1) holds the whole
# figure with boots, a hat and a hanging sleeve, so that every part is given to the move.
FAMILIES = {'M': dict(name='human boy', mesh='HumanChild_M_Mesh.mesh', stretch=[0.41, 1.0, 0.31], radius=14.0), 'F': dict(name='human girl', mesh='HumanChild_F_Mesh.mesh', stretch=[0.43, 1.0, 0.33], radius=14.0),
            'SM': dict(name='Shek boy', mesh='ShekChild_M_Mesh.mesh', stretch=[0.45, 1.0, 0.35], radius=14.0), 'SF': dict(name='Shek girl', mesh='ShekChild_F_Mesh.mesh', stretch=[0.47, 1.0, 0.37], radius=14.0)}
LEVEL_NAMES = ('n', 'g', 'f20', 'f40', 'f60', 'f80')          # a head's levels, rising
WIDER = 1.03      # Choice: the surface a garment is told from the skin by lies 3 percent outside the mesh's own, so that no point of the skin counts as cloth


def take(numbers, shek_numbers=None):
    sys.argv = ['x', 'none']; sys.path.insert(0, str(Path(numbers).resolve().parent))
    if shek_numbers: import shek                                # before anything else: it points the bench's tools at the Shek meshes
    from asbuilt import base, mesh, np, setup
    import bodymend as BM, lib2 as L2
    N = json.loads(Path(numbers).read_text(encoding='utf-8')); R = lambda a, n=5: np.round(np.asarray(a, float), n).tolist(); out = json.loads(DATA.read_text(encoding='utf-8')) if shek_numbers else dict(about='Written by gen_shape_cs.py take and take-shek from the growth lane\'s files and the grown meshes of its bench. By year 0 to 18; at 18 every factor is 1')
    K = json.loads(Path(shek_numbers).read_text(encoding='utf-8')) if shek_numbers else None
    def ring(points, c, n=ANGLES):
        """The farthest of the section's segments on each ray, by angle from straight ahead to the left."""
        A, B = points; r = np.zeros(n)
        for j in range(n):
            t = 2 * np.pi * j / n; d = np.array((np.sin(t), np.cos(t))); a = A - c; e = B - A; den = d[0] * e[:, 1] - d[1] * e[:, 0]; ok = np.abs(den) > 1e-12; den = np.where(ok, den, 1)
            q = (a[:, 0] * e[:, 1] - a[:, 1] * e[:, 0]) / den; s = (a[:, 0] * d[1] - a[:, 1] * d[0]) / den; hit = q[ok & (q > 0) & (s >= -1e-9) & (s <= 1 + 1e-9)]; r[j] = hit.max() if len(hit) else np.nan
        k = np.isfinite(r)
        return np.interp(np.arange(n), np.arange(-n, 2 * n)[np.tile(k, 3)], np.tile(r, 3)[np.tile(k, 3)]) if k.any() else np.zeros(n)
    for key, fam in FAMILIES.items():
        if key.startswith('S') != bool(K): continue
        s = key[-1]; setup(s); r = base(s); L = r['L']; m = mesh('human', s); V = m.V; k = L2.marks(m); D = N[s]; f = dict(fam, x0=R(k['c'][0], 6), crotch=R(k['crotch'], 6), hip=R(k['lo'], 6), neck=R(k['hi'], 6))
        # ---- the head
        lev = sorted((float(v), q) for q, v in r['lev'].items()); names = [q for _, q in lev]; H = [(K or N)[s]['head_rule'][str(a)] for a in range(18)]
        if K: H = [dict(h, x={c: 1.0 for c in PLACES}) for h in H]        # try C: breadths as built
        # a level the bench had no factor for at an age lies between its neighbours, or holds the nearest: the same line
        fz = [[float(np.interp(y, [u for u, q in lev if q in h['fz']], [h['fz'][q] for _, q in lev if q in h['fz']])) for y, _ in lev] for h in H]
        assert all(h['parts']['ear'] and not h['parts']['ear_face'] for h in H)
        f['head'] = dict(x0=R(r['x0'], 6), ear_y=R(r['yt'], 6), ear_z=R(r['zt'], 6), top=R(r['yv'], 6), size=R(r['size'], 6), ear=R(r['ear'], 6), levels=R([u for u, _ in lev], 6), places=[R(r['lat'][c], 6) for c in PLACES],
                         points=[[int(L[q])] + R(V[L[q]], 6) for q in MARKS], sizes=[[h[q] for q in ('back', 'up', 'vn', 'nose', 'low')] for h in H] + [[1.0] * 5], forward=[R(x) for x in fz] + [[1.0] * len(lev)],
                         across=[[h['x'][c] for c in PLACES] for h in H] + [[1.0] * 5], corner=[[v for q in ('f80', 'f99', 'fv') for v in h['parts']['fair'][q]] for h in H] + [[0.0] * 6], eyes=[h['parts'].get('eyes', [0.0] * 3) for h in H] + [[0.0] * 3])
        # ---- the limbs: profile (heights rising), middle line and surface in 35 bins, as lib2._about has them
        W, A_, F_ = ([D['limbs'][q][a] for a in range(18)] if s == 'M' else None for q in 'WAF'); sh, el, wr, hp, kn, an = (float(k[q]) for q in ('sh', 'el', 'wr', 'hp', 'kn', 'an'))
        if s == 'M':
            arm = [(sh + .2, 1), (sh - 1.4, 1), (el, 1), (el - 1.0, 'F'), (wr + .45, 'W'), (wr, 'W95'), (wr - .6, 1)]; leg = [(hp, 1), (an + 1.6, 'A2'), (an + .75, 'A'), (an, 'A'), (an - .35, 1)]; leg.insert(1, (kn - 1.4, 1))
            val = lambda w, a: 1.0 if w == 1 else F_[a] if w == 'F' else W[a] if w == 'W' else .95 * W[a] if w == 'W95' else (1 + A_[a]) / 2 if w == 'A2' else A_[a]
            ha, hl = [y for y, _ in arm], [y for y, _ in leg]; va = [[val(w, a) for _, w in arm] for a in range(18)]; vl = [[val(w, a) for _, w in leg] for a in range(18)]
        else:
            ha = [sh + .2] + [sh + t * (wr - sh) for t in N['arm_shares']] + [wr - .6]; hl = [hp + t * (an - hp) for t in N['leg_shares']] + [an - .35]; va = [[1.0] + D['arm'][a] + [1.0] for a in range(18)]; vl = [D['leg'][a] + [1.0] for a in range(18)]
        dom = m.dominant()
        def limb(part, lo, hi, hs, vs):
            o = np.argsort(hs); hs = [hs[i] for i in o]; vs = [[v[i] for i in o] for v in vs]; assert all(b > a for a, b in zip(hs, hs[1:]))
            g = dict(lo=R(lo, 6), hi=R(hi, 6), heights=R(hs, 6), factors=[R(v) for v in vs] + [[1.0] * len(hs)])
            for side, sg in (('left', 1), ('right', -1)):
                sel = part & ((V[:, 0] - k['c'][0]) * sg > 0); q = sel & (V[:, 1] > lo) & (V[:, 1] < hi); edges = np.linspace(lo, hi, BINS + 1); mid = (edges[1:] + edges[:-1]) / 2; bi = np.clip(np.digitize(V[q, 1], edges) - 1, 0, BINS - 1); c = np.zeros((BINS, 2)); ok = np.zeros(BINS, bool)
                for b in range(BINS):
                    if (bi == b).sum() >= 4: c[b] = V[q][bi == b][:, [0, 2]].mean(0); ok[b] = True
                cx, cz = np.interp(mid, mid[ok], c[ok, 0]), np.interp(mid, mid[ok], c[ok, 1]); F = m.F[sel[m.F].any(1)]
                rad = np.array([ring(L2.segs(V, F, y + 1e-6), np.array((cx[b], cz[b]))) for b, y in enumerate(mid)]); empty = np.flatnonzero(rad.max(1) == 0); full = np.flatnonzero(rad.max(1) > 0)
                for b in empty: rad[b] = rad[full[np.argmin(np.abs(full - b))]]
                g[side] = dict(x=R(cx), z=R(cz), out=R(WIDER * np.maximum(rad, np.maximum(np.concatenate([rad[:1], rad[:-1]]), np.concatenate([rad[1:], rad[-1:]]))).ravel(), 4))
            return g
        f['arm'] = limb(k['arm'], wr - .6, sh + .2, ha, va); f['leg'] = limb(k['leg'], an - .35, hp, hl, vl)
        # ---- a girl's trunk
        if s == 'F':
            assert np.allclose(N['levels'], LEVEL0 + STEP * np.arange(LEVELS)); mid = np.array(BM._mid(m) if K else D['middle_by_level']); Fn = BM._Fn(m); y = [L2.height_of(u, k['lo'], k['hi'], k['crotch']) + 1e-6 for u in N['levels']]
            rad = np.array([ring(L2.segs(V, Fn, h), np.array((k['c'][0], z))) for h, z in zip(y, mid)]); f['trunk'] = dict(middle=R(mid), ring=R(WIDER * rad.ravel(), 4), breadth=[R(v) for v in D['sx']] + [[1.0] * LEVELS], depth=[R(v) for v in D['sd']] + [[1.0] * LEVELS])
        if K:
            # Each horn and spike by the places of its root's points in the mesh at rest: their numbers do not survive the engine's weld
            P = shek.horn_pieces(m); e = K[s]; assert len(P) == len(e['pieces']) and all(np.allclose(V[r_].mean(0), q['root'], atol=1e-4) for (_, r_), q in zip(P, e['pieces']))
            f['horns'] = dict(roots=[[list(p) + [n] for p, n in sorted(collections.Counter(tuple(R(V[i], 5)) for i in r_).items())] for _, r_ in P], length=[R(e['length_factor_on_built'][str(a)]) for a in range(18)] + [[1.0] * len(P)], across=R(e['horn_thickness']) + [1.0])
        out[key] = f
    write(out)


def write(out):
    def text(v, pad=''):
        if isinstance(v, dict): return '{\n' + ',\n'.join('%s %s: %s' % (pad, json.dumps(a), text(x, pad + ' ')) for a, x in v.items()) + '\n' + pad + '}'
        if isinstance(v, list) and v and isinstance(v[0], list): return '[\n' + ',\n'.join(pad + ' ' + text(x, pad + ' ') for x in v) + '\n' + pad + ']'
        return json.dumps(v)
    DATA.write_text(text(out) + '\n', encoding='utf-8', newline='\n'); print('wrote', DATA.name, DATA.stat().st_size, 'bytes')


def take_horns():
    sys.path.insert(0, str(next(p for p in HERE.parents if (p / 'runs/_sitting-carry/model/shek.py').exists()) / 'runs/_sitting-carry/model')); sys.argv = ['x', 'none']
    import shek
    from asbuilt import np
    shek.TRY['head'] = 'C'; d = json.loads(DATA.read_text(encoding='utf-8')); old = shek.aim; first = 'never' not in d['SM']['horns']
    def course(s, a): return 1.0 if a >= 18 else (.25 + .75 * (.6 * shek.bench.stature(s, a) + .4 * shek.bench.pubertal(s, a)) if a >= 3 else .05 + .2 * a / 3)
    for s in 'MF':
        h = d['S' + s]['horns']; m = shek._o_mesh('shek', s); P = shek.horn_pieces(m); V = m.V; assert len(P) == len(h['roots'])
        def numbers(aim):
            shek.aim = aim; shek._HB.clear(); length = []
            for a in range(18): shek.horn_pre(s, a); length.append(np.round(shek._HB[(s, a)][0], 5).tolist())
            return length + [[1.0] * len(P)], [round(shek.across(s, a), 5) for a in range(18)] + [1.0]
        if first:
            length, across = numbers(old); off = max(np.abs(np.array(length) - h['length']).max(), np.abs(np.array(across) - h['across']).max()); print(s, 'the filed course made anew: at most %.6f apart' % off); assert off < 2e-4
        h['length'], h['across'] = numbers(course); h['never'] = [k for k, (p, r) in enumerate(P) if s == 'M' and V[p][:, 1].mean() > 19]; assert len(h['never']) == (4 if s == 'M' else 0)
        print(s, 'share of the grown length, percent:', ' '.join('%d:%.0f' % (a, 100 * course(s, a)) for a in (0, 2, 3, 4, 6, 8, 10, 12, 14, 18)), '| never:', h['never'], '| at the limit 3:', int((np.array(h['length']) >= 3).sum()))
    write(d)


def take_faces(path):
    n = json.loads(Path(path).read_text(encoding='utf-8')); d = json.loads(DATA.read_text(encoding='utf-8')); R = lambda v: [round(float(x), 5) for x in v]
    for s in 'MF':
        h, human = d['S' + s]['head'], d[s]['head']; x = [[n[s]['x'][str(a)][c] for c in PLACES] if isinstance(n[s]['x'][str(a)], dict) else n[s]['x'][str(a)] for a in range(18)]
        h['across'] = [R(v) for v in x] + [[1.0] * 5]; h['eyes'] = [R(n[s]['eyes'][str(a)]) for a in range(18)] + [[0.0] * 3]
        size = h['size'] / human['size']; far = max(abs(a - b) for v, w in zip(h['across'], human['across']) for a, b in zip(v, w)); deep = max(abs(a - b * size) for v, w in zip(h['eyes'], human['eyes']) for a, b in zip(v, w))
        print('S' + s, 'breadths against the human child at most %.5f apart; eyes against the human by the heads\' size (%.4f) at most %.5f' % (far, size, deep)); assert far < 1e-3 and deep < 1e-3
    write(d)


def take_girls(human, shek, old_human, old_shek):
    """A head's levels have their names only on the bench; here they stand by their order, which the filed heads made anew bear out."""
    d = json.loads(DATA.read_text(encoding='utf-8')); read = lambda p: json.loads(Path(p).read_text(encoding='utf-8'))['F']['head_rule']; R = lambda v: [round(float(x), 5) for x in v]
    def head(rule, levels):
        H = [rule[str(a)] for a in range(18)]; at = dict(zip(LEVEL_NAMES, levels)); fz = [[float(_line(y, sorted((at[q], v) for q, v in h['fz'].items()))) for y in levels] for h in H]
        assert len(levels) == len(LEVEL_NAMES) and all(set(h['fz']) <= set(at) and h['parts']['ear'] and not h['parts']['ear_face'] and h['down'] == 1 for h in H)
        return dict(sizes=[R(h[q] for q in ('back', 'up', 'vn', 'nose', 'low')) for h in H] + [[1.0] * 5], forward=[R(x) for x in fz] + [[1.0] * len(levels)], across=[R(h['x'][c] for c in PLACES) for h in H] + [[1.0] * 5],
                    corner=[R(v for q in ('f80', 'f99', 'fv') for v in h['parts']['fair'][q]) for h in H] + [[0.0] * 6], eyes=[R(h['parts'].get('eyes', [0.0] * 3)) for h in H] + [[0.0] * 3])
    far = lambda a, b: max(abs(x - y) for v, w in zip(a, b) for x, y in zip(v, w))
    for key, new, old in (('F', human, old_human), ('SF', shek, old_shek)):
        h = d[key]['head']; n = head(read(new), h['levels']); o = head(read(old), h['levels'])
        if key == 'SF':       # a Shek girl's breadths and eyes are the human girl's (answer 423), whatever her own file has there: the one of answer 438 still has those of before answer 428
            girl = d['F']['head']; own = max(far(n['across'], girl['across']), far(n['eyes'], [[v * h['size'] / girl['size'] for v in w] for w in girl['eyes']])); print('SF her file\'s own breadths and eyes: at most %.5f from the human girl\'s, which she takes' % own)
            n['across'] = [list(w) for w in girl['across']]; n['eyes'] = [R(v * h['size'] / girl['size'] for v in w) for w in girl['eyes']]
        same = ('sizes', 'forward', 'across', 'corner', 'eyes') if key == 'F' else ('sizes', 'forward', 'corner')      # a Shek's breadths and eyes are take-faces' since answer 423
        off = max(far(o[q], h[q]) for q in same); off = min(off, max(far(n[q], h[q]) for q in n)); print(key, 'the filed head made anew: at most %.6f apart' % off); assert off < 2e-5
        print(key, 'against the filed: ' + ', '.join('%s %.4f' % (q, far(n[q], h[q])) for q in n), '| below the nose at 0 and 2: %.3f, %.3f; the jaw\'s place at 2: %.3f, the cheekbones\' %.3f' % (n['sizes'][0][4], n['sizes'][2][4], n['across'][2][4], n['across'][2][2]))
        h.update(n)
    size = d['SF']['head']['size'] / d['F']['head']['size']; x = far(d['SF']['head']['across'], d['F']['head']['across']); e = far(d['SF']['head']['eyes'], [[v * size for v in w] for w in d['F']['head']['eyes']])
    print('SF breadths against the human girl at most %.5f apart; eyes by the heads\' size (%.4f) at most %.5f' % (x, size, e)); assert x < 1e-4 and e < 1e-4
    write(d)


def _line(y, points):
    """Between two points the straight line, outside the nearest: numpy's interp, which this step does without."""
    if y <= points[0][0]: return points[0][1]
    for (a, v), (b, w) in zip(points, points[1:]):
        if y <= b: return v + (w - v) * (y - a) / (b - a) if b > a else w
    return points[-1][1]


def cs():
    d = json.loads(DATA.read_text(encoding='utf-8')); fl = lambda v: ('%.6f' % v).rstrip('0').rstrip('.').replace('-0', '0' if abs(v) < 5e-7 else '-0') + 'f'
    arr = lambda t: '[' + ', '.join(fl(x) for x in t) + ']'; rows = lambda t, n: (_ for _ in ()).throw(AssertionError(len(t))) if len(t) != YEARS or any(len(x) != n for x in t) else '[' + ', '.join(arr(x) for x in t) + ']'
    out = ['// Generated by src/Look/gen/gen_shape_cs.py cs from src/Look/gen/growth-shape.json. Not edited by hand.', '#nullable enable', 'using System.Numerics;', '', 'namespace MeitouChildrenOfKenshi;', '',
           'internal static class GrowthShapeData', '{', '    /// <summary>The levels of a trunk (0 the hip joint, 1 the neck joint), and the angles of a surface\'s rays.</summary>', '    internal const float Level0 = %s, LevelStep = %s;' % (fl(LEVEL0), fl(STEP)), '    internal const int Angles = %d;' % ANGLES, '',
           '    /// <summary>By people and sex (<see cref="GrowthShape.Of"/>): a human boy, a human girl, a Shek boy, a Shek girl. By year 0 to 18.</summary>', '    internal static readonly GrowthShape.Family[] Families =', '    [']
    for s in FAMILIES:
        f = d[s]; h = f['head']; assert len(h['points']) == len(MARKS)
        out += ['        // ' + f['name'], '        new("%s", "%s", new(%s), %s, %s, %s, %s, %s,' % (f['name'], f['mesh'], ', '.join(fl(x) for x in f['stretch']), fl(f['radius']), fl(f['x0']), fl(f['crotch']), fl(f['hip']), fl(f['neck'])),
                '            new HeadRule.Table(%s, %s, %s, %s, %s, new(%s), %s, [%s],' % (*(fl(h[q]) for q in ('x0', 'ear_y', 'ear_z', 'top', 'size')), ', '.join(fl(x) for x in h['ear']), arr(h['levels']), ', '.join('new(%s, %s)' % (fl(a), fl(b)) for a, b in h['places'])),
                '                [%s],' % ', '.join('(%d, new(%s))' % (p[0], ', '.join(fl(x) for x in p[1:])) for p in h['points'])]
        out += ['                %s%s' % (rows(h[q], n), ',' if q != 'eyes' else '),') for q, n in (('sizes', 5), ('forward', len(h['levels'])), ('across', 5), ('corner', 6), ('eyes', 3))]
        for q in ('arm', 'leg'):
            g = f[q]; assert len(g['left']['out']) == len(g['right']['out']) == BINS * ANGLES
            out += ['            new GrowthShape.Limb(%s, %s, %s,' % (fl(g['lo']), fl(g['hi']), arr(g['heights'])), '                %s,' % rows(g['factors'], len(g['heights'])), '                %s,' % ', '.join(arr(g[a][b]) for a in ('left', 'right') for b in 'xz'),
                    '                %s,' % arr(g['left']['out']), '                %s),' % arr(g['right']['out'])]
        t = f.get('trunk')
        if t: assert len(t['ring']) == LEVELS * ANGLES; out += ['            new GrowthShape.Trunk(%s,' % arr(t['middle']), '                %s,' % arr(t['ring']), '                %s,' % rows(t['breadth'], LEVELS), '                %s),' % rows(t['depth'], LEVELS)]
        else: out += ['            null,']
        o = f.get('horns')
        if o: out += ['            new HornRule.Table([', *('                [%s],' % ', '.join('new(%s)' % ', '.join(fl(x) for x in p) for p in q) for q in o['roots']), '                ],', '                %s,' % rows(o['length'], len(o['roots'])), '                %s, [%s])),' % (arr(o['across']), ', '.join(map(str, o['never'])))]
        else: out += ['            null),']
    out += ['    ];', '}', '']
    p = HERE.parent / 'GrowthShapeData.g.cs'; p.write_text('\n'.join(out), encoding='utf-8', newline='\n'); print('wrote', p.name, p.stat().st_size, 'bytes')


if __name__ == '__main__':
    if len(sys.argv) == 3 and sys.argv[1] == 'take': take(sys.argv[2])
    elif len(sys.argv) == 4 and sys.argv[1] == 'take-shek': take(*sys.argv[2:])
    elif sys.argv[1:] == ['take-horns']: take_horns()
    elif len(sys.argv) == 3 and sys.argv[1] == 'take-faces': take_faces(sys.argv[2])
    elif len(sys.argv) == 6 and sys.argv[1] == 'take-girls': take_girls(*sys.argv[2:])
    elif sys.argv[1:] == ['cs']: cs()
    else: sys.exit(__doc__)
