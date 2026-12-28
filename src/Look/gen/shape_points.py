"""Writes tools/cok-offline/shape-points.txt: where the growth lane's bench puts points of a human child's body under the shape by age (V244, V245), for the offline check of GrowthShape.cs and
HeadRule.cs, which so needs neither the bench nor the meshes.   shape_points.py <bench folder: runs/_sitting-carry/model>"""
import sys
from pathlib import Path
av = sys.argv[:]; sys.argv = ['x', 'none']; sys.path.insert(0, av[1]); sys.dont_write_bytecode = True
import asbuilt
def keys(s, a, bk=None, before=asbuilt.keys):         # the girl's rows that answers 427 and 428 took out, and her nose of answer 438; the bench solves her head rule on these
    w = before(s, a, bk)
    if s == 'F':
        w.update({q: 0.0 for q in ('overbite', 'up_chin', 'narrow_jaw') if q in w})
        w['long_nose'] = max(w['long_nose'], -0.33); w['arch_nose'] = 0.30 * min(max((9.0 - a) / 5.0, 0.0), 1.0)
    return w
asbuilt.keys = keys; asbuilt.SHARE = (0.0, 0.5)       # and the skin under the jaw takes the head rule's whole move (answers 438, 439)
from bodymend import *
sys.path.insert(0, str(Path(__file__).resolve().parent)); from gen_shape_cs import MARKS
f3 = lambda p: ' '.join('%.6f' % x for x in p); out = ['# Written by src/Look/gen/shape_points.py from the growth lane\'s bench. "eye": the points of an eyeball before the rule, "marks": the head\'s marks; "head" and "body": a point before and after it, "body" with the limb it hangs on whole (0 trunk, 1 left arm, 2 right, 3 left leg, 4 right)']
for s in 'MF':
    setup(s); m = mesh('human', s); L = base(s)['L']; k = L2.marks(m); arm = np.zeros((m.n, 5)); tot = np.zeros(m.n)
    for b, vw in m.W.items():
        i = np.fromiter(vw.keys(), int); w = np.fromiter(vw.values(), float); tot[i] += w; n = m.name[b]
        for j, (side, parts) in enumerate(((' L ', L2.LIMB), (' R ', L2.LIMB), (' L ', ('Thigh', 'Calf', 'Foot', 'Toe')), (' R ', ('Thigh', 'Calf', 'Foot', 'Toe')))):
            if side in n and any(p in n for p in parts): arm[i, j + 1] += w
    share = arm / tot[:, None]; hd = SF.hw(m)
    for a in (0, 2, 6, 12):
        fac = moved(s, a, S_of(a))[5]; bk = np.array(fac.get('browk', (0.0, 0.0))); got = {}
        def spy(m_, V): got['in'] = V.copy(); got['head'] = rule(s, fac)(m_, V); return got['head']
        keyed(s, a, weights=keys(s, a, bk), pre=spy); V = got['in']; H = got['head']; x0 = base(s)['x0']
        balls = [e for e in pieces(m) if hd[e].mean() > 0.5 and np.ptp(V[e], axis=0)[2] < 0.6 * np.ptp(V[e], axis=0)[:2].min() and abs(V[e][:, 0].mean() - x0) > 0.5 * np.ptp(V[e], axis=0)[0]]; assert len(balls) == 2
        out += ['eye %s %d | %s' % (s, a, ' | '.join(f3(p) for p in V[e])) for e in balls]; out.append('marks %s %d | %s' % (s, a, ' | '.join(f3(V[L[q]]) for q in MARKS)))
        q = np.flatnonzero((hd > 0.999) & m.main); lid = q[np.min([np.linalg.norm((V[q] - V[e].mean(0))[:, :2], axis=1) / np.ptp(V[e], axis=0)[:2].max() for e in balls], axis=0) < 1.6]; q = np.union1d(q[::max(len(q) // 60, 1)], lid[::max(len(lid) // 60, 1)]); out += ['head %s %d | %s | %s' % (s, a, f3(V[i]), f3(H[i])) for i in q]
        e = solved()['%s|%d' % (s, a)]; g = BOYPRE(e['limbs']) if s == 'M' else L2.chain(trunk3(np.array(e['sx']), np.array(e['sd'])), L2.limbs_free(np.array(e['arm']), np.array(e['leg'])))
        W = m.V; B = g(m, W); whole = np.where(share[:, 1:].max(1) > 0.999, share[:, 1:].argmax(1) + 1, np.where(share[:, 1:].sum(1) < 1e-6, 0, -1)); far = np.linalg.norm(B - W, axis=1)
        for j in range(5):
            q = np.flatnonzero((whole == j) & (hd < 1e-6) & m.main); q = q[np.argsort(-far[q])]; q = q[::max(len(q) // 25, 1)]; out += ['body %s %d %d | %s | %s' % (s, a, j, f3(W[i]), f3(B[i])) for i in q]
p = Path(__file__).resolve().parents[5] / 'tools/cok-offline/shape-points.txt'; p.write_text('\n'.join(out) + '\n', encoding='utf-8', newline='\n'); print('wrote', p, len(out) - 1, 'lines')
