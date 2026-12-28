"""The newborn's wrap as a part on the child's skeleton (V247 A, B): mod/bundle/cok_wrap_{m,f}.mesh and cok_wrap.png, from the growth lane's cloth.
    make_wrap.py <bench folder: runs/_sitting-carry/model>
The cloth stands in the size the newborn is drawn at. The engine sizes every bone's share of a point about the bone's binding place, so each point is
laid where the engine's own sums (the bench's `pose`) bring it back to the cloth's place on the newborn at rest, at the sizes its bones have at age 0.
The cloth's axes meet the child's at the head's joint; the joints and the weights are those of the newborn as built (V245)."""
import json, struct, sys, zlib
from pathlib import Path
import numpy as np
bench_folder = sys.argv[1]; sys.argv = ['x', 'none']; sys.path.insert(0, bench_folder); sys.dont_write_bytecode = True
from bodymend import *
SKELETON = {'m': 'male_skeleton.skeleton', 'f': 'female_skeleton.skeleton'}


def chunk(cid, body):
    return struct.pack('<HI', cid, 6 + len(body)) + body


def line(text):
    return text.encode('ascii') + b'\n'


def png(rgba):
    def part(tag, data):
        return struct.pack('>I', len(data)) + tag + data + struct.pack('>I', zlib.crc32(tag + data))
    h, w, channels = rgba.shape
    a = rgba.astype(np.int16)
    up = np.concatenate([a[:1] * 0, a[:-1]])
    rows = np.concatenate([np.full((h, 1), 2, np.uint8), ((a - up) & 255).astype(np.uint8).reshape(h, -1)], 1)      # the filter "up"
    return (b'\x89PNG\r\n\x1a\n' + part(b'IHDR', struct.pack('>2I5B', w, h, 8, {3: 2, 4: 6}[channels], 0, 0, 0))
            + part(b'IDAT', zlib.compress(rows.tobytes(), 9)) + part(b'IEND', b''))


w = json.load(open(Path(bench_folder) / 'wrap-for-building.json')); P = np.array(w['vertices'], float); T = np.array(w['triangles'], int); C = np.array(w['colours'], float)
J = dict(zip(w['bones'], np.array(w['joints'], float))); COLUMNS = 89; ROWS = len(P) // COLUMNS; assert COLUMNS * ROWS == len(P)
# "Closed under the chin" (V247 A 3): the bench's cloth ends as an open ring, 8.0 by 7.4 cm about a neck of 6 by 4, and in the game one looks into it (the trial of
# 2026-12-27, finding 3; answer 417). Choice: its edge is tucked in, three rows more that go to the neck and shut a little below the edge. Each point of them
# hangs on the bones of the edge's point above it.
edge = P[-COLUMNS:]; middle = np.array([J['Bip01 Neck'][0], 0, J['Bip01 Neck'][2]]); more = []
for inward, down in ((.12, -.03), (.45, .06), (1.0, .16)): r = edge + inward * (middle - edge) * (1, 0, 1); r[:, 1] = edge[:, 1] - down; more.append(r)
P = np.concatenate([P, *more]); C = np.concatenate([C, *[C[-COLUMNS:]] * 3]); w['weights'] = w['weights'] + w['weights'][-COLUMNS:] * 3; at = np.arange(COLUMNS - 1)
def ring_of(r): lo, hi = r * COLUMNS + at, (r + 1) * COLUMNS + at; return np.concatenate([np.stack([lo, lo + 1, hi + 1], 1), np.stack([lo, hi + 1, hi], 1)])
old = T[np.isin(T, np.arange((ROWS - 2) * COLUMNS, ROWS * COLUMNS)).all(1)]; n0 = np.cross(P[old[:, 1]] - P[old[:, 0]], P[old[:, 2]] - P[old[:, 0]]); new = np.concatenate([ring_of(r) for r in range(ROWS - 1, ROWS + 2)])
last = ring_of(ROWS - 2); n1 = np.cross(P[last[:, 1]] - P[last[:, 0]], P[last[:, 2]] - P[last[:, 0]]); outward = lambda t, n: np.sum(n * (P[t].mean(1) - middle) * (1, 0, 1)) > 0
if outward(last, n1) != outward(old, n0): new = new[:, ::-1]
T = np.concatenate([T, new]); ROWS += 3
def bones_of(i):
    n = w['bones'][i]; return [(n, 1.0)] if n.startswith('Bip01') else [('Bip01 %s %s' % (s, n[:-1] if n == 'Thighs' else 'Calf'), 0.5) for s in 'LR']
def mesh_of(s):
    b = figure(s, 0); m = b.mesh; handle = {n: h for h, n in m.rig.name.items()}; bp = m.rig.bind[0]; at = P - J['Bip01 Head'] + b.J['Bip01 Head']; mid = b.J['Bip01 Head'][0]; at[:, 0] += mid - b.J['Bip01 Head'][0]
    share = [[(handle[n], x * part) for i, x in ws if x > 0 for n, part in bones_of(i)] for ws in w['weights']]
    size = {h: np.array(b.size.get(m.rig.name[h], (1, 1, 1)), float) for ws in share for h, _ in ws}; joint = {h: np.array(b.J[m.rig.name[h]]) for h in size}
    bind = np.empty_like(at)
    for v, ws in enumerate(share):
        A = sum(x * size[h] for h, x in ws); t = sum(x * (joint[h] - np.array(bp[h]) * size[h]) for h, x in ws); bind[v] = (at[v] - t) / A
    back = np.array([sum(x * ((bind[v] - np.array(bp[h])) * size[h] + joint[h]) for h, x in ws) for v, ws in enumerate(share)]); assert np.abs(back - at).max() < 1e-9
    n = np.zeros_like(bind); a, b_, c = (bind[T[:, k]] for k in range(3)); cross = np.cross(b_ - a, c - a)
    for k in range(3): np.add.at(n, T[:, k], cross)
    g = n.reshape(ROWS, COLUMNS, 3); g[:, 0] = g[:, -1] = g[:, 0] + g[:, -1]; g[0], g[-1] = (0, -1, 0), (0, 1, 0); n = g.reshape(-1, 3); n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)
    side = bind - bind.mean(0); side[:, 1] = 0; out = np.sum(n * side, 1).mean(); tris = T
    if out < 0: tris = T[:, ::-1]; n = n * -1
    v, u = np.meshgrid((np.arange(ROWS) + .5) / ROWS, np.linspace(0, 1, COLUMNS), indexing='ij'); uv = np.stack([u, v], -1).reshape(-1, 2)
    declaration = b''.join(chunk(0x5110, struct.pack('<5H', 0, kind, meaning, offset, 0)) for kind, meaning, offset in ((2, 1, 0), (2, 4, 12), (1, 7, 24)))
    vertices = np.concatenate([bind, n, uv], 1).astype('<f4').tobytes()
    geometry = chunk(0x5000, struct.pack('<I', len(bind)) + chunk(0x5100, declaration) + chunk(0x5200, struct.pack('<2H', 0, 32) + chunk(0x5210, vertices)))
    bound = b''.join(chunk(0x4100, struct.pack('<IHf', v, h, x)) for v, ws in enumerate(share) for h, x in ws)
    part = chunk(0x4000, line('cok_wrap') + struct.pack('<?I?', False, tris.size, False) + tris.astype('<u2').tobytes() + geometry + chunk(0x4010, struct.pack('<H', 4)) + bound)
    bounds = chunk(0x9000, struct.pack('<7f', *bind.min(0), *bind.max(0), np.linalg.norm(bind, axis=1).max())); key = s.lower()
    print(s, 'bind box', bind.min(0).round(2), bind.max(0).round(2), 'bones a point, at most', max(map(len, share)), 'outward' if out > 0 else 'turned')
    return struct.pack('<H', 0x1000) + line('[MeshSerializer_v1.100]') + chunk(0x3000, struct.pack('<?', True) + part + chunk(0x6000, line(SKELETON[key])) + bounds)
OUT = Path(__file__).resolve().parents[3] / 'mod' / 'bundle'      # the bench has a HERE of its own
for s in 'MF': (OUT / ('cok_wrap_%s.mesh' % s.lower())).write_bytes(mesh_of(s))
img = np.clip(C.reshape(ROWS, COLUMNS, 3), 0, 255); H = 512; yy = np.clip((np.arange(H) + .5) / H * ROWS - .5, 0, ROWS - 1); xx = np.arange(H) / (H - 1) * (COLUMNS - 1)
i, j = yy.astype(int).clip(0, ROWS - 2), xx.astype(int).clip(0, COLUMNS - 2); fy, fx = (yy - i)[:, None, None], (xx - j)[None, :, None]
a = (img[i][:, j] * (1 - fx) + img[i][:, j + 1] * fx) * (1 - fy) + (img[i + 1][:, j] * (1 - fx) + img[i + 1][:, j + 1] * fx) * fy
(OUT / 'cok_wrap.png').write_bytes(png(np.concatenate([np.rint(a), np.full((H, H, 1), 40)], -1).astype(np.uint8)))
