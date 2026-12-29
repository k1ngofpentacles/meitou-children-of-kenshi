"""The children the mod's code draws (files of the offline program's `growth-shape`) held against the growth lane's bench (V244, V245), without the game.
    against_bench.py <bench folder: runs/_sitting-carry/model> <folder of the files> points <M|F|SM|SF> <ages>    rows, face keys and every point of the body in the bind shape
    against_bench.py <bench folder> <folder of the files> audit <M|F|SM|SF> <ages>                                bodyaud.py's 48 measures read off the built figure and off the bench's
Prints one line an age and writes <folder>/<points|audit>-<sex>-<first age>.json."""
import json, sys
from pathlib import Path
av = sys.argv[:]; sys.argv = ['x', 'none']; sys.path.insert(0, av[1]); sys.dont_write_bytecode = True
if av[4][0] == 'S':                                       # the Shek: their bench module first, with try C (answer 393), and the human body's mend laid on their meshes (V246)
    import shek; shek.TRY['head'] = 'C'; shek.use()
    # the horns' course C and the boy without the four on top (V246's addition of 2026-12-27, answers 414 and 410): the bench's own file still has the course before
    shek.aim = lambda s, a: 1.0 if a >= 18 else (.25 + .75 * (.6 * shek.bench.stature(s, a) + .4 * shek.bench.pubertal(s, a)) if a >= 3 else .05 + .2 * a / 3)
    def horn_pre(s, a, before=shek.horn_pre):
        if a >= 18: return None
        before(s, a); m = shek._o_mesh('shek', s); L = shek._HB[(s, a)][0].copy(); R = [shek.across(s, a)] * len(L)
        for k, (p, r) in enumerate(shek.horn_pieces(m)):
            if s == 'M' and m.V[p][:, 1].mean() > 19: L[k] = R[k] = .002
        return shek.horn_rule(L, R)
    shek.horn_pre = horn_pre
    # the breadths and the eyes' depth of try D (answer 423)
    d_ = json.loads((Path(__file__).resolve().parent / 'growth-shape.json').read_text(encoding='utf-8')); SIZE_ = d_['SF']['head']['size'] / d_['F']['head']['size']
    D_ = json.loads((Path(av[1]) / 'shek-D.json').read_text(encoding='utf-8'))
    G_ = json.loads((Path(av[1]) / 'girls-head-nose-shek.json').read_text(encoding='utf-8'))['F']['head_rule']      # the girl's since answer 438
    H_ = json.loads((Path(av[1]) / 'girls-head-nose-human.json').read_text(encoding='utf-8'))['F']['head_rule']     # whose breadths and eyes she takes (answer 423), as gen_shape_cs.py take-girls
    for a_, h_ in G_.items(): h_['x'] = dict(H_[a_]['x']); h_['parts']['eyes'] = [v * SIZE_ for v in H_[a_]['parts']['eyes']]
    def fac_of(s, a, before=shek.fac_of):
        fac = dict(before(s, a))
        if a < 18: h = G_[str(int(a))] if s == 'F' else dict(x=D_[s]['x'][str(int(a))], parts=dict(eyes=D_[s]['eyes'][str(int(a))])); fac['x'] = dict(h['x']); fac['parts'] = dict(fac.get('parts') or {}, eyes=tuple(h['parts']['eyes']))
        return fac
    shek.fac_of = fac_of
import asbuilt
def keys(s, a, bk=None, before=asbuilt.keys):         # the girl's rows that answers 427 and 428 took out, and her nose of answer 438; the bench solves her head rule on these
    w = before(s, a, bk)
    if s == 'F':
        w.update({q: 0.0 for q in ('overbite', 'up_chin', 'narrow_jaw') if q in w})
        w['long_nose'] = max(w['long_nose'], -0.33); w['arch_nose'] = 0.30 * min(max((9.0 - a) / 5.0, 0.0), 1.0)
    return w
asbuilt.keys = keys; asbuilt.SHARE = (0.0, 0.5)       # and the skin under the jaw takes the head rule's whole move (answers 438, 439)
from bodymend import *
if av[4][0] == 'S':
    def figure(s, a, name='mend'):
        if a >= 18: return built(s, 18)
        e = solved()['%s|%d' % (s, a)]; pre = BOYPRE(e['limbs']) if s == 'M' else L2.chain(trunk3(np.array(e['sx']), np.array(e['sd'])), L2.limbs_free(np.array(e['arm']), np.array(e['leg'])))
        return shek.child(s, a, r=e['rows'], pre=pre)
FO, what, S, ages = Path(av[2]), av[3], av[4], [float(x) for x in av[5].split(',')]; out = {}; s = S[-1]
_shape = bench.shape
def shape(m, r, a=None):
    """BoneFactors.cs since the toes were seen in the game: the toe joint's place is not pulled back by the foot's height factor."""
    size, off = _shape(m, r, a or {}); h = r.get('MeitouBL_FootHeight', 100.0) / 100; toe = lambda f: _shape(m, dict(r, MeitouBL_FootHeight=f), a or {})[1]['Bip01 L Toe0'][2]
    if abs(toe(50.0) - toe(100.0)) > 1e-9: return size, off      # the bench has the mend itself
    for side in 'LR': n = 'Bip01 %s Toe0' % side; o = off.get(n, (1, 1, 1)); off[n] = (o[0], o[1] / h, o[2] / h)
    return size, off
def filed(a):
    r, k, p = {}, {}, []
    for l in (FO / ('%s-%g.txt' % (S, a))).read_text().splitlines():
        t, v = l.split(' ', 1)
        if t == 'p': p.append([float(x) for x in v.split()])
        else: n, x = v.rsplit('=', 1); (r if t == 'row' else k)[n] = float(x)
    return r, k, np.array(p)
TODDLER = Path(av[1]).resolve().parents[1] / '_lane-looks/toddler-data'
def bench_fig(a):
    """The growth lane's figure with the face of the looks lane's bench on it (1.2.1, answers 561 to 565, birth 571; gen_face_cs.py). An age that bench did not draw keeps the face without it."""
    b = figure(s, int(a)); n, o = TODDLER / ('new-%s%d-%s.npz' % (S, a, 'c2' if a else 'n0')), TODDLER / ('ours-%s%d.npz' % (S, a))
    if not n.exists() or a >= 18: return b
    import copy
    b = copy.copy(b); d = np.load(n)['P'] - np.load(o)['P']; b.V = b.V + d / np.load(TODDLER / ('bind-%s.npz' % S), allow_pickle=True)['S%d' % a]; b.P = b.P + d / MM; b.__dict__.pop('_rd', None); return b
def built_fig(a):
    import copy
    r, _, V = filed(a); b = copy.copy(bench_fig(a)); b.__dict__.pop('_rd', None); assert V.shape == b.V.shape; b.r = r; b.V = V; b.size, b.off = shape(b.mesh, r, {}); b.P, b.J = pose(b.mesh, V, b.W, b.size, b.off, None)
    fl = b.P[b.mesh.main, 1].min(); b.P[:, 1] -= fl; b.J = {q: v - np.array((0, fl, 0)) for q, v in b.J.items()}; b.H = b.rest = b.P[b.mesh.main, 1].max(); return b
for a in ages:
    B = bench_fig(a)
    if what == 'points':
        r, k, V = filed(a); o = np.linalg.norm(V - B.V, axis=1); hd = SF.hw(B.mesh) > 0.5; d = B.dom; arm = has(d, 'UpperArm', 'Forearm', 'Hand', 'Finger') if 'has' in globals() else L2.has(d, 'UpperArm', 'Forearm', 'Hand', 'Finger'); leg = L2.has(d, 'Thigh', 'Calf', 'Foot', 'Toe'); tr = ~hd & ~arm & ~leg
        rr = [abs(r[q] - B.r[q]) for q in B.r if q in r]; kk = [abs(k.get(('bone_' if S[0] == 'S' else '') + q, 0) - v) for q, v in B.weights.items()]; sz = [np.abs(np.array(v) - np.array(built_fig(a).size[q])).max() for q, v in B.size.items()]
        out['%g' % a] = dict(rows=max(rr), keys=max(kk), sizes=float(max(sz)), points=int((o < 0.002).sum()), of=len(o), mm={n: float(o[m_].max() * MM) for n, m_ in (('head', hd), ('trunk', tr), ('arms', arm), ('legs', leg))})
        print('%-2s %4g  rows off by at most %.3f, keys %.4f, bone sizes %.4f; points within 0.002 units: %d of %d; furthest, mm in the grown bind shape: %s; worst at %s' % (S, a, max(rr), max(kk), max(sz), (o < 0.002).sum(), len(o), ' '.join('%s %.2f' % x for x in out['%g' % a]['mm'].items()), B.V[o.argmax()].round(2).tolist()))
    else:
        g, w = read(built_fig(a), s), read(B, s); n_ = 0; f = [0, 0]; e = {}
        for n in NAMES:
            t, how = target(s, int(a), n)
            if not t: continue
            n_ += 1; f[0] += bool(FAIL(g[n], t)); f[1] += bool(FAIL(w[n], t)); e[n] = [round(g[n], 2), round(w[n], 2), round(t, 2)]
        worst = max(e, key=lambda n: abs(e[n][0] / e[n][1] - 1)); out['%g' % a] = dict(cells=n_, built_fails=f[0], bench_fails=f[1], same=sum(abs(v[0] / v[1] - 1) <= 0.01 or abs(v[0] - v[1]) <= 0.5 for v in e.values()), values=e)
        print('%-2s %4g  cells %d: as on the bench (1 percent or half a mm) %d; off the tables: built %d, bench %d; furthest from the bench: %s %.1f for %.1f mm' % (S, a, n_, out['%g' % a]['same'], f[0], f[1], worst.lower(), e[worst][0], e[worst][1]))
    sys.stdout.flush()
json.dump(out, open(FO / ('%s-%s-%g.json' % (what, S, ages[0])), "w"), default=float)
