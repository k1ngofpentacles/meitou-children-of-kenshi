"""Writes src/Growth/AgingData.g.cs from src/Look/gen/aging-sources.csv (design/aging.md 3): what is left of a grown person's stats and body by age.
  gen_aging_cs.py            run in any folder; no arguments
Each row runs from 35 to 100 in steps of five years and is 1 at 35. A choice without a source is marked "Choice".
"""
import csv, math, os
HERE = os.path.dirname(os.path.abspath(__file__))
S = {}
for r in csv.DictReader(open(os.path.join(HERE, 'aging-sources.csv'), encoding='utf-8')):
    S.setdefault(r['row'], []).append((float(r['age']) if r['age'] else None, r['value']))
YEARS = range(35, 101, 5)
# As the children's tables (gen_body_cs.py, BODY-1): 0.65 of a limb's volume is muscle.
MUSCLE_SHARE = 0.65

def line(points, a):
    """Straight lines between the points; past the last one the line of the last two goes on."""
    if a <= points[0][0]: return points[0][1]
    for (x0, y0), (x1, y1) in zip(points, points[1:]):
        if a <= x1: return y0 + (y1 - y0) * (a - x0) / (x1 - x0)
    (x0, y0), (x1, y1) = points[-2:]
    return y1 + (y1 - y0) * (a - x1) / (x1 - x0)

def pts(row): return [(a, float(v)) for a, v in S[row]]
def share(row): p = pts(row); return [line(p, a) / p[0][1] for a in YEARS]
def speed(row): p = pts(row); return [p[0][1] / line(p, a) for a in YEARS]
def mean(*rows): return [sum(x) / len(x) for x in zip(*rows)]
def falling(row):
    out = []
    for x in row: out.append(min([x, 1.0] + out[-1:]))
    return out

# ---- strength: the median grip of men and women; the best total ever lifted, and past the last record the fall of the 95th percentile of the grip ----
strength = mean(share('grip-median-man'), share('grip-median-woman'))
p95 = [(a, (line(pts('grip-p95-man'), a) / pts('grip-p95-man')[0][1] + line(pts('grip-p95-woman'), a) / pts('grip-p95-woman')[0][1]) / 2) for a in YEARS]
lift = pts('lift-record'); last = lift[-1][0]; at = dict(p95)
strength_top = [line(lift, a) / lift[0][1] if a <= last else lift[-1][1] / lift[0][1] * at[a] / at[last] for a in YEARS]
# ---- fitness: the loss of oxygen uptake; the speed of the records over 1,500 to 10,000 m (10,000 m ends at 90) ----
loss = float(S['fitness-loss-decade'][0][1])
athletics = [(1 - loss) ** ((a - 35) / 10) for a in YEARS]
r15, r50, r100 = speed('run-1500'), speed('run-5000'), speed('run-10000')
athletics_top = [(x + y + z) / 3 if a <= 90 else (x + y) / 2 * ((r15[11] + r50[11] + r100[11]) / 3) / ((r15[11] + r50[11]) / 2) for a, x, y, z in zip(YEARS, r15, r50, r100)]
def swum(a):
    out = []
    for ev in (50, 100, 200, 400, 800, 1500):
        k, v = S[f'swim-{ev}'][0]; b, d = map(float, v.split())
        out.append(math.exp(-(b * (a - 35) + (d * (a - k) ** 2 if a > k else 0))))
    return sum(out) / len(out)
swimming, swimming_top = athletics, [swum(a) for a in YEARS]
# ---- dexterity: the time for the pegs. Choice: its record is that of the 100 m, because no record of a hand's skill by age was found and the stat is the speed of a blow ----
pegs = mean(speed('peg-man'), speed('peg-woman'))
dexterity, dexterity_top = [x / pegs[0] for x in pegs], speed('run-100')
# ---- toughness. Choice: nothing measures it; half strength, half fitness ----
toughness, toughness_top = mean(strength, athletics), mean(strength_top, athletics_top)
# ---- the eye and the mind (answer 507): from the end of middle age on. What most keep of the harder sight, at best what is kept of the easier one; the time for a task of attention ----
start = float(S['middle-age-ends'][0][1])
def late(row):
    p = pts(row); base = next(v for a, v in p if a >= start) if row.startswith('mind') else p[0][1]
    return [base / line([(start, base)] + [(a, max(v, base)) for a, v in p if a > start], a) for a in YEARS]
eye, eye_top, mind, mind_top = late('eye-low'), late('eye-high'), late('mind-median'), late('mind-best')
# ---- the body: what is left of the volume of limbs and trunk without training, and of the muscle of the most muscular ----
def volume(sex, trunk):
    limb, lean = pts(f'limb-lean-median-{sex}'), pts(f'lean-median-{sex}')
    p = [(a, l - x if trunk else x) for (a, x), (_, l) in zip(limb, lean)]
    return falling([1 + MUSCLE_SHARE * (line(p, a) / p[0][1] - 1) for a in YEARS])
def most(sex):
    r = [(a, t / m - 1) for (a, t), (_, m) in zip(pts(f'limb-lean-3sd-{sex}'), pts(f'limb-lean-median-{sex}'))]
    return falling([line(r, a) / r[0][1] for a in YEARS])

# ---- what an arm and a leg are of the whole body, on the bodies the mod draws (body-volumes.csv) ----
V = {(r['race'], r['sex']): r for r in csv.DictReader(open(os.path.join(HERE, 'body-volumes.csv'))) if int(r['age']) == 18 and float(r['muscle']) == 0}
limbs = '\n'.join(f'''        ("{race}", {'true' if sex == 'girl' else 'false'}) => ({float(V[race, sex]['arm']) / float(V[race, sex]['whole']):.4f}, {float(V[race, sex]['leg']) / float(V[race, sex]['whole']):.4f}),'''
                  for race in ('Scorchlander', 'Shek', 'Greenlander') for sex in ('girl', 'boy') if (race, sex) != ('Greenlander', 'boy'))
plain = V['Greenlander', 'boy']; plain = f"({float(plain['arm']) / float(plain['whole']):.4f}, {float(plain['leg']) / float(plain['whole']):.4f})"

fmt = lambda v: '[' + ', '.join(f'{x:.3f}' for x in falling(v)) + ']'
bearing = pts('fecundability') + [(float(S['menopause'][0][1]), 0.0)]
bearing = ', '.join(f'({a:g}, {v / bearing[0][1]:.3f})' for a, v in bearing)
doubling = float(S['mortality-doubling-years'][0][1])
legs = dict(pts('leg-mortality-ratio'))
text = f'''// <auto-generated>
// Written by src/Look/gen/gen_aging_cs.py from src/Look/gen/aging-sources.csv. Do not edit: change those and run it again.
// </auto-generated>
#nullable enable
namespace MeitouChildrenOfKenshi;

/// <summary>What is left of a grown person by age, 35 to 100 in steps of five years, as a share of 35 (design/aging.md 3). "Left" is what somebody keeps who does nothing for it,
/// "Top" what the best on record had.</summary>
internal static class AgingData
{{
    internal static readonly double[]
        StrengthLeft = {fmt(strength)},
        StrengthTop = {fmt(strength_top)},
        AthleticsLeft = {fmt(athletics)},
        AthleticsTop = {fmt(athletics_top)},
        SwimmingLeft = {fmt(swimming)},
        SwimmingTop = {fmt(swimming_top)},
        DexterityLeft = {fmt(dexterity)},
        DexterityTop = {fmt(dexterity_top)},
        ToughnessLeft = {fmt(toughness)},
        ToughnessTop = {fmt(toughness_top)},
        EyeLeft = {fmt(eye)},
        EyeTop = {fmt(eye_top)},
        MindLeft = {fmt(mind)},
        MindTop = {fmt(mind_top)};

    /// <summary>The volume of an arm or a leg, and of the chest and the belly, without training.</summary>
    internal static readonly double[]
        LimbMan = {fmt(volume('man', False))},
        LimbWoman = {fmt(volume('woman', False))},
        TrunkMan = {fmt(volume('man', True))},
        TrunkWoman = {fmt(volume('woman', True))};

    /// <summary>The muscle of the most muscular on record.</summary>
    internal static readonly double[]
        MostMan = {fmt(most('man'))},
        MostWoman = {fmt(most('woman'))};

    /// <summary>A woman's chance to conceive by age, as a share of the one at the first of these ages; none from the last on.</summary>
    internal static readonly (double Age, double Share)[] ChildBearing = [{bearing}];

    /// <summary>The age middle age ends at, the years in which a grown person's risk of dying doubles, and the part of a loss of age that training wins back in old age.</summary>
    internal const double MiddleAgeEnds = {float(S['middle-age-ends'][0][1]):g}, DoublingYears = {doubling:g}, KeptByTraining = {float(S['kept-by-training'][0][1]):g};

    /// <summary>How many times as often those died who had lost no leg, one and both.</summary>
    internal static readonly double[] LegMortality = [1, {legs[1]:g}, {legs[2]:g}];

    /// <summary>The part of the whole body's volume that one arm and one leg are, by people and sex.</summary>
    internal static (double Arm, double Leg) Limbs(string people, bool female) => (people, female) switch
    {{
{limbs}
        _ => {plain},
    }};
}}
'''
open(os.path.join(HERE, '..', '..', 'Growth', 'AgingData.g.cs'), 'w', encoding='utf-8', newline='\n').write(text)
print(text[text.index('    internal static readonly'):])
