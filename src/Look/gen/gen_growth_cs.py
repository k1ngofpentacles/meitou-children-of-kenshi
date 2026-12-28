"""Writes ../GrowthCurveData.g.cs from a fitted model: the embedded parameter table of the growth curve.

Run: py -I gen_growth_cs.py model-design.json [output file]     The input must be named: the patch's version of this script fell back to
an old model.json and wrote old rows under a header that named the wrong file. Standard library only.

Copied from mods/MeitouBloodlinesPatch/research/fit/gen_growth_cs.py (design/look.md 1.1, unit 1). Changed: the input argument is
required and named in the header, bone rows are keyed cok: in place of MeitouBL_, the namespace and the output path.
Choice: copied with its input, not moved from the patch with research/fit and research/bench as unit 1 says: the work that built this
may change neither research/ nor another mod.

Output check, done here in Python on the numbers as written (the same formulas as GrowthCurve.cs): at age 3 every key's value is K and at
age 18 it is 100 (body) or 0 (face); the weights are >= 0 and sum to 1 within 1e-12; each reference curve is 0 at 3 and 1 at 18 and rises.
GrowthCurve.SelfCheck() repeats the check in C#.
A key may carry "baby": [v0, v1, v2], its values at ages 0, 1 and 2 in the unit of K; it becomes the row's Baby argument.
A face key may carry "limit": [lowest, highest], either null for none: what the drawn weight is held at (GrowthCurve.Held); the row's Low and High.
"signed": true on the first key of a pair: its row is added to that slider alone, below 0 too (Signed).
The section "shek" has the rows that only a child on the Shek heads takes (V237), under "M" and "F", on the curves of that sex; written as ShekMale
and ShekFemale. A key there may carry "toward": the row is then the share of the way from the child's own value to that number (Toward), and with
"beyond": "keep" an own value past it stays (KeepBeyond). A section or a word in a key that this script does not know stops it.
The section "shek_rows" has, under "M" and "F", the rows of M and F in which a child on the Shek heads differs from the human children (V245: a table by
people); null: it has no such row. Written as ShekMaleRows, ShekFemaleRows and the names they lack.
"""
import json, math, sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
OUT = HERE.parent / 'GrowthCurveData.g.cs'
SEXES = (('M', 'Male'), ('F', 'Female'))
KNOWN = {'kind', 'K', 'wS', 'wN', 'wP', 'baby', 'limit', 'table', 'toward', 'beyond', 'signed'}


def lit(x):
    return repr(float(x))


def curves(c):
    st, nk, pb = c['stature'], c['neural']['k'], c['pubertal']
    h = lambda a: st['h1'] - 2 * (st['h1'] - st['hq']) / (math.exp(st['s0'] * (a - st['q'])) + math.exp(st['s1'] * (a - st['q'])))
    L = lambda a: 1 / (1 + math.exp(-(a - pb['q']) / pb['w']))
    s = lambda a: (h(a) - h(3)) / (h(18) - h(3))
    n = lambda a: (1 - math.exp(-nk * (a - 3))) / (1 - math.exp(-nk * 15))
    p = lambda a: (L(a) - L(3)) / (L(18) - L(3))
    return s, n, p


def row(key, kd):
    key = 'cok:' + key[len('MeitouBL_'):] if key.startswith('MeitouBL_') else key
    return (f'new("{key}", {"true" if kd["kind"] == "face" else "false"}, {lit(kd["K"])}, {lit(kd["wS"])}, '
            f'{lit(kd["wN"])}, {lit(kd["wP"])}' + (', [' + ', '.join(lit(x) for x in kd['table']) + ']' if 'table' in kd else '')
            + ((', ' if 'table' in kd else ', Baby: ') + '[' + ', '.join(lit(x) for x in kd['baby']) + ']' if 'baby' in kd else '')
            + ''.join(f', {side}: {lit(x)}' for side, x in zip(('Low', 'High'), kd.get('limit', ())) if x is not None)
            + (f', Toward: {lit(kd["toward"])}' if 'toward' in kd else '') + (', KeepBeyond: true' if 'beyond' in kd else '') + (', Signed: true' if kd.get('signed') else '') + '),')


def check(name, sex, shek=False):
    problems = []
    s, n, p = curves(sex['curves'])
    for label, f in (('s', s), ('n', n), ('p', p)):
        if abs(f(3)) > 1e-12 or abs(f(18) - 1) > 1e-12:
            problems.append(f'{name} curve {label}: {f(3)} at 3, {f(18)} at 18')
        ys = [f(3 + i) for i in range(16)]
        if any(b <= a for a, b in zip(ys, ys[1:])):
            problems.append(f'{name} curve {label} does not rise')
    for key, kd in sex['keys'].items():
        if 'toward' in kd or 'beyond' in kd:
            if not shek or kd['kind'] != 'face' or type(kd.get('toward')) not in (int, float) or not math.isfinite(kd['toward']) or kd.get('beyond', 'keep') != 'keep' or 'limit' in kd:
                problems.append(f'{name} {key}: toward must be a finite number of a face key of the section shek without a limit, beyond only "keep" and only with it')
            if not all(0 <= x <= 1 for x in (kd['K'], *kd.get('baby', ()))):
                problems.append(f'{name} {key}: a row with toward is a share, 0 to 1')
        if shek and set(kd) - KNOWN:
            problems.append(f'{name} {key}: unknown {sorted(set(kd) - KNOWN)}')
        if 'baby' in kd:
            b = kd['baby']
            if not (isinstance(b, list) and len(b) == 3 and all(type(x) in (int, float) and math.isfinite(x) for x in b)):
                problems.append(f'{name} {key}: baby must be three finite numbers (ages 0, 1, 2)')
        if 'limit' in kd:
            m = kd['limit']
            if not (kd['kind'] == 'face' and isinstance(m, list) and len(m) == 2 and m != [None, None]
                    and all(x is None or type(x) in (int, float) and math.isfinite(x) for x in m) and (m[0] or 0) <= 0 <= (m[1] or 0)):
                problems.append(f'{name} {key}: limit must be [lowest, highest] of a face key, 0 between them, null for none')
        if 'table' in kd:
            if len(kd['table']) != 16 or kd['table'][0] != kd['K'] or kd['table'][-1] != (100.0 if kd['kind'] == 'body' else 0.0):
                problems.append(f'{name} {key}: table must be 16 yearly values from K to the adult end')
            continue
        w = (kd['wS'], kd['wN'], kd['wP'])
        if min(w) < 0 or abs(sum(w) - 1) > 1e-12:
            problems.append(f'{name} {key}: weights {w}')
        E = 100.0 if kd['kind'] == 'body' else 0.0
        v3 = E + (kd['K'] - E) * (1 - (w[0] * s(3) + w[1] * n(3) + w[2] * p(3)))
        v18 = E + (kd['K'] - E) * (1 - (w[0] * s(18) + w[1] * n(18) + w[2] * p(18)))
        if abs(v3 - kd['K']) > 1e-9 or abs(v18 - E) > 1e-9:
            problems.append(f'{name} {key}: {v3} at 3 (K {kd["K"]}), {v18} at 18')
    return problems


def main():
    # gen_growth_cs.py <model file> [output file]; output defaults to ../GrowthCurveData.g.cs
    global OUT
    if len(sys.argv) < 2:
        sys.exit('usage: gen_growth_cs.py <model file> [output file]   (the current model is model-design.json)')
    src = HERE / sys.argv[1]
    if len(sys.argv) > 2:
        OUT = Path(sys.argv[2])
    model = json.loads(src.read_text(encoding='utf-8'))
    if model.get('version') not in (2, 3, 4):
        sys.exit(f'{src.name} is not version 2 or 3: run fit.py or fit3.py')
    problems = []
    for code, name in SEXES:
        problems += check(name, model[code])
    shek = model['shek']
    if set(shek) != {'about', 'M', 'F'} or any(set(shek[code]) != {'keys'} for code, _ in SEXES):
        problems.append('the section shek: about, M and F, each with keys and nothing else')
    else:
        for code, name in SEXES:
            problems += check('Shek' + name, {'curves': model[code]['curves'], 'keys': shek[code]['keys']}, shek=True)
            problems += [f'Shek{name} {key}: also a key of {name}' for key in shek[code]['keys'] if key in model[code]['keys']]
    rows = model['shek_rows']
    if set(rows) != {'about', 'M', 'F'} or any(set(rows[code]) != {'keys'} for code, _ in SEXES):
        problems.append('the section shek_rows: about, M and F, each with keys and nothing else')
    else:
        for code, name in SEXES:
            problems += check(name + ' (Shek rows)', {'curves': model[code]['curves'], 'keys': {k: v for k, v in rows[code]['keys'].items() if v}})
            problems += [f'Shek row {name} {key}: no key of {name}' for key in rows[code]['keys'] if key not in model[code]['keys']]
    if problems:
        sys.exit('check failed:\n' + '\n'.join(problems))
    o = ['// <auto-generated>',
         f'// Written by src/Look/gen/gen_growth_cs.py from src/Look/gen/{src.name}. Do not edit: change the fit and run it again.',
         '// </auto-generated>',
         '#nullable enable',
         'namespace MeitouChildrenOfKenshi;',
         '',
         '/// <summary>The fitted parameters of the growth curve, one table per sex. Numbers only; the maths is in <see cref="GrowthCurve"/>.</summary>',
         'internal static class GrowthCurveData',
         '{']
    for code, name in SEXES:
        sx = model[code]
        st, nk, pb = sx['curves']['stature'], sx['curves']['neural']['k'], sx['curves']['pubertal']
        o.append(f'    internal static readonly GrowthSex {name} = new(')
        o.append(f'        {lit(st["h1"])}, {lit(st["hq"])}, {lit(st["s0"])}, {lit(st["s1"])}, {lit(st["q"])},')
        o.append(f'        {lit(nk)}, {lit(pb["q"])}, {lit(pb["w"])},')
        o.append('        [')
        for key, kd in sx['keys'].items():
            o.append('            ' + row(key, kd))
        o.append('        ]);')
        o.append('')
    for code, name in SEXES:
        o.append(f'    /// <summary>The rows of a {"girl" if code == "F" else "boy"} on the Shek heads alone, on the curves of <see cref="{name}"/>.</summary>')
        o.append(f'    internal static readonly GrowthKey[] Shek{name} =')
        o.append('    [')
        for key, kd in shek[code]['keys'].items():
            o.append('        ' + row(key, kd))
        o.append('    ];')
        o.append('')
    for code, name in SEXES:
        who = 'girl' if code == 'F' else 'boy'
        o.append(f'    /// <summary>The rows of <see cref="{name}"/> in which a {who} on the Shek heads differs from a human one.</summary>')
        o.append(f'    internal static readonly GrowthKey[] Shek{name}Rows =')
        o.append('    [')
        for key, kd in rows[code]['keys'].items():
            if kd:
                o.append('        ' + row(key, kd))
        o.append('    ];')
        o.append('')
        o.append(f'    /// <summary>The rows of <see cref="{name}"/> that such a {who} has not.</summary>')
        o.append(f'    internal static readonly string[] Shek{name}Without = [' + ', '.join(json.dumps(k) for k, v in rows[code]['keys'].items() if v is None) + '];')
        o.append('')
    o[-1] = '}'
    OUT.write_text('\n'.join(o) + '\n', encoding='utf-8')
    print('wrote', OUT, 'checks passed')


if __name__ == '__main__':
    main()
