"""Read-only checks of PCF files (new vs old). Usage:
python -I checa_pcf.py <new_dir> <old_dir> <spec.pspc>
"""
import sys, os, glob, math, sqlite3, json
from collections import defaultdict, Counter

NEW, OLD, SPEC = sys.argv[1], sys.argv[2], sys.argv[3]
TOL = 0.5


def parse(path):
    comps = []
    cur = None
    line_ref = None
    with open(path, encoding='latin-1') as f:
        for ln, raw in enumerate(f, 1):
            s = raw.rstrip('\n').rstrip()
            if not s.strip():
                continue
            if not raw[0].isspace():
                kw = s.split()[0]
                if kw == 'PIPELINE-REFERENCE':
                    line_ref = s.split()[1]
                    cur = None
                    continue
                if kw in ('ISOGEN-FILES', 'UNITS-BORE', 'UNITS-CO-ORDS', 'UNITS-WEIGHT',
                          'UNITS-BOLT-DIA', 'UNITS-BOLT-LENGTH'):
                    cur = None
                    continue
                cur = dict(type=kw, ends=[], centre=None, branch=None, skey=None,
                           item=None, angle=None, line=line_ref, file=os.path.basename(path),
                           ln=ln, extra=[])
                comps.append(cur)
                continue
            if cur is None:
                continue
            t = s.split()
            k = t[0]
            if k == 'END-POINT':
                cur['ends'].append((float(t[1]), float(t[2]), float(t[3]), float(t[4]),
                                    t[5] if len(t) > 5 else None))
            elif k == 'BRANCH1-POINT':
                cur['branch'] = (float(t[1]), float(t[2]), float(t[3]), float(t[4]),
                                 t[5] if len(t) > 5 else None)
            elif k == 'CENTRE-POINT':
                cur['centre'] = (float(t[1]), float(t[2]), float(t[3]))
            elif k == 'SKEY':
                cur['skey'] = t[1]
            elif k == 'ITEM-CODE':
                cur['item'] = t[1]
            elif k == 'ANGLE':
                cur['angle'] = float(t[1]) / 100.0
            elif k == 'PIPING-SPEC':
                cur['spec'] = t[1]
            else:
                cur['extra'].append(s.strip())
    return comps


def load_dir(d):
    out = {}
    for p in sorted(glob.glob(os.path.join(d, '700-AUG-*.pcf'))):
        out[os.path.basename(p)[:-4]] = parse(p)
    return out


def dist(a, b):
    return math.sqrt(sum((a[i] - b[i]) ** 2 for i in range(3)))


def sub(a, b):
    return tuple(a[i] - b[i] for i in range(3))


def angle_deg(u, v):
    nu = math.sqrt(sum(x * x for x in u)); nv = math.sqrt(sum(x * x for x in v))
    if nu == 0 or nv == 0:
        return float('nan')
    c = sum(u[i] * v[i] for i in range(3)) / nu / nv
    return math.degrees(math.acos(max(-1, min(1, c))))


def fmt(p):
    return '(%.1f, %.1f, %.1f)' % (p[0], p[1], p[2])


def cid(c):
    return '%s:%d %s %s' % (c['line'], c['ln'], c['type'], c['item'])


# ---------------------------------------------------------------- spec
con = sqlite3.connect('file:' + SPEC + '?mode=ro', uri=True)
cu = con.cursor()
spec = {}
for code, pid, pn, nd, et, geo in cu.execute(
        "select ItemCode, PnPID, PortName, NominalDiameter, EndType, ContentGeometryParamDefinition from EngineeringItems where ItemCode is not null"):
    spec[code] = dict(pid=pid, ports={pn: (nd, et)}, geo=geo)
for code, name, nd, et in cu.execute(
        "select e.ItemCode, pp.Name, p.NominalDiameter, p.EndType from EngineeringItems e join PartPort pp on pp.Part=e.PnPID join Port p on p.PnPID=pp.Port where e.ItemCode is not null"):
    spec[code]['ports'][name] = (nd, et)

new = load_dir(NEW)
old = load_dir(OLD)

R = []
def out(*a):
    s = ' '.join(str(x) for x in a)
    R.append(s)
    print(s)

ET_OK = {'BW': {'BV'}, 'SC': {'THDF', 'THDM'}, None: {'PL'}}

# ---------------------------------------------------------------- 1
out('=== 1. ITEM-CODE vs spec ===')
used = Counter()
prob1 = []
for ln, comps in new.items():
    for c in comps:
        used[c['item']] += 1
        sp = spec.get(c['item'])
        if sp is None:
            prob1.append('ITEM-CODE NOT IN SPEC: %s  first END %s' % (cid(c), fmt(c['ends'][0]) if c['ends'] else ''))
            continue
        ports = sp['ports']
        # PCF ports list
        pcf = [(e[3], e[4]) for e in c['ends']]
        if c['branch']:
            pcf.append((c['branch'][3], c['branch'][4]))
        sp_list = [ports[k] for k in sorted(ports)]
        if len(pcf) != len(sp_list):
            prob1.append('PORT COUNT %s pcf=%d spec=%d' % (cid(c), len(pcf), len(sp_list)))
            continue
        if c['type'] == 'TEE':
            # run ends S1,S2 ; branch S3
            pairs = [(pcf[0], sp_list[0]), (pcf[1], sp_list[1]), (pcf[2], sp_list[2])]
        elif c['type'].startswith('REDUCER'):
            # match by size: large/small
            a = sorted(pcf, key=lambda x: -x[0]); b = sorted(sp_list, key=lambda x: -x[0])
            pairs = list(zip(a, b))
        else:
            pairs = list(zip(sorted(pcf), sorted(sp_list)))
        for (pb, pe), (sb, se) in pairs:
            if abs(pb - sb) > 1e-6:
                prob1.append('BORE MISMATCH %s pcf=%s spec=%s' % (cid(c), pb, sb))
            if se not in ET_OK.get(pe, set()):
                prob1.append('ENDTYPE MISMATCH %s pcf=%s spec=%s' % (cid(c), pe, se))
        # elbow 1" item code check
        if c['type'] == 'ELBOW' and c['ends'][0][3] == 1.0 and c['item'] not in ('PAG-CURVA-90-RL-1', 'PAG-CURVA-45-RL-1'):
            prob1.append('1in ELBOW NOT RL: %s' % cid(c))
for k, v in sorted(used.items(), key=lambda kv: str(kv[0])):
    out('  %-24s x%-4d %s' % (k, v, 'IN SPEC' if k in spec else '*** NOT IN SPEC ***'))
for p in prob1:
    out('  PROBLEM', p)
if not prob1:
    out('  OK')

# ---------------------------------------------------------------- 2
out('=== 2. socket weld / olet / threaded ===')
prob2 = []
for ln, comps in new.items():
    for c in comps:
        pts = list(c['ends']) + ([c['branch']] if c['branch'] else [])
        for p in pts:
            if p[4] == 'SW':
                prob2.append('SW end: %s at %s' % (cid(c), fmt(p)))
            if p[4] == 'SC' and c['type'] not in ('VALVE', 'COUPLING', 'UNION'):
                prob2.append('SC end on %s at %s' % (cid(c), fmt(p)))
            if p[4] not in ('BW', 'SC', None):
                prob2.append('other endtype %s on %s' % (p[4], cid(c)))
        if c['skey'] and c['skey'].endswith('SW'):
            prob2.append('SKEY %s: %s' % (c['skey'], cid(c)))
        if c['type'] == 'OLET':
            prob2.append('OLET: %s' % cid(c))
        if c['item'] and ('SW' in c['item'] or 'SOCK' in c['item'] or 'OLET' in c['item']):
            prob2.append('SW/olet item: %s' % cid(c))
        if c['type'] in ('VALVE', 'COUPLING', 'UNION') and any(p[4] != 'SC' for p in pts):
            prob2.append('valve/coupling/union with non-SC end: %s' % cid(c))
skeys = Counter((c['type'], c['skey']) for comps in new.values() for c in comps)
out('  SKEYs:', dict(skeys))
for p in prob2:
    out('  PROBLEM', p)
if not prob2:
    out('  OK')

# ---------------------------------------------------------------- 3
out('=== 3. connectivity ===')


def cluster(points):
    """points: list of (xyz, comp, label). cluster by TOL using grid hashing."""
    grid = defaultdict(list)
    clusters = []
    for xyz, c, lab in points:
        key = tuple(int(math.floor(v / TOL)) for v in xyz)
        found = None
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                for dz in (-1, 0, 1):
                    for ci in grid.get((key[0] + dx, key[1] + dy, key[2] + dz), []):
                        if dist(clusters[ci][0], xyz) <= TOL:
                            found = ci
                            break
                    if found is not None: break
                if found is not None: break
            if found is not None: break
        if found is None:
            clusters.append([xyz, []])
            found = len(clusters) - 1
            grid[key].append(found)
        clusters[found][1].append((xyz, c, lab))
    return clusters


def conn_points(dataset):
    pts = []
    for ln, comps in dataset.items():
        for c in comps:
            for i, e in enumerate(c['ends']):
                pts.append((e[:3], c, 'E%d' % (i + 1)))
            if c['branch']:
                pts.append((c['branch'][:3], c, 'B'))
    return pts


def connectivity(dataset, tag):
    pts = conn_points(dataset)
    cl = cluster(pts)
    singles, triples = [], []
    for xyz, mem in cl:
        n = len(mem)
        if n == 1:
            singles.append((xyz, mem))
        elif n >= 3:
            triples.append((xyz, mem))
        # also check bore consistency in a pair
    # near-misses between distinct clusters (gaps < 20 mm)
    near = []
    sing_xyz = [s[0] for s in singles]
    for i in range(len(singles)):
        for j in range(i + 1, len(singles)):
            d = dist(singles[i][0], singles[j][0])
            if d < 20:
                near.append((d, singles[i], singles[j]))
    return cl, singles, triples, near


cl, singles, triples, near = connectivity(new, 'new')
out('  points (clusters):', len(cl), ' used once:', len(singles), ' used 3+:', len(triples))
# classify singles
free_union, pump, other = [], [], []
for xyz, mem in singles:
    xyz_, c, lab = mem[0]
    if c['type'] == 'UNION' and c['item'].startswith('PAG-CAMLOCK'):
        free_union.append((xyz, c, lab))
    elif dist(xyz, (1954.5, 10112.2, 1276.2)) < 2:
        pump.append((xyz, c, lab))
    else:
        other.append((xyz, c, lab))
out('  free camlock ends: %d ; pump nozzle start: %d %s' % (len(free_union), len(pump), [fmt(p[0]) + ' ' + cid(p[1]) for p in pump]))
# camlock: which end is free? expect E2
bad_camlock = [p for p in free_union if p[2] != 'E2']
if bad_camlock:
    for p in bad_camlock:
        out('  NOTE camlock free end is', p[2], cid(p[1]), fmt(p[0]))
for xyz, c, lab in other:
    out('  UNEXPECTED SINGLE: %s %s %s bore=%s' % (fmt(xyz), lab, cid(c),
        (c['ends'][int(lab[1]) - 1][3] if lab.startswith('E') else c['branch'][3])))
for xyz, mem in triples:
    out('  3+ USE at %s: %s' % (fmt(xyz), ' | '.join('%s %s' % (lab, cid(c)) for _, c, lab in mem)))
for d, a, b in near:
    out('  NEAR-MISS %.2f mm: %s %s  <->  %s %s' % (d, fmt(a[0]), cid(a[1][0][1]), fmt(b[0]), cid(b[1][0][1])))
# cross-file pairs (branch line starts)
cross = []
for xyz, mem in cl:
    lines = set(c['line'] for _, c, _ in mem)
    if len(lines) > 1:
        cross.append((xyz, mem))
out('  cross-line connections: %d' % len(cross))
for xyz, mem in cross:
    out('    %s: %s' % (fmt(xyz), ' | '.join('%s %s' % (lab, cid(c)) for _, c, lab in mem)))
# bore mismatch at pairs
for xyz, mem in cl:
    bores = set()
    for _, c, lab in mem:
        b = c['ends'][int(lab[1]) - 1][3] if lab.startswith('E') else c['branch'][3]
        bores.add(b)
    if len(bores) > 1:
        out('  BORE MISMATCH at %s: %s' % (fmt(xyz), ' | '.join('%s %s' % (lab, cid(c)) for _, c, lab in mem)))
# exact coincidence quality: max spread inside clusters
spread = max((max(dist(mem[0][0], m[0]) for m in mem) for xyz, mem in cl if len(mem) > 1), default=0)
out('  max distance between paired points: %.4f mm' % spread)

# per line (without cross-file) singles that are cross-file pairs -> just info
# old connectivity for baseline
clo, so, to, no = connectivity(old, 'old')
oth_old = [s for s in so if not (s[1][0][1]['type'] == 'UNION') and dist(s[0], (1954.5, 10112.2, 1276.2)) >= 2]
out('  [baseline OLD] clusters %d, singles %d (non-camlock/non-pump %d), 3+ %d' % (len(clo), len(so), len(oth_old), len(to)))
for xyz, mem in oth_old:
    out('    old single %s %s' % (fmt(xyz), cid(mem[0][1])))
for xyz, mem in to:
    out('    old 3+ %s: %s' % (fmt(xyz), ' | '.join('%s %s' % (lab, cid(c)) for _, c, lab in mem)))

# ---------------------------------------------------------------- 4
out('=== 4. geometry ===')
TEE_RUN = {3.0: 85.852, 2.0: 63.5}
TEE_BR = {('PAG-TE-RED-3X2'): 82.55, ('PAG-TE-RED-2X1'): 50.8}
ELB = {(1.0, 90): 38.1, (2.0, 90): 76.2, (3.0, 90): 114.3, (1.0, 45): 22.2, (2.0, 45): 34.9, (3.0, 45): 50.8}
TWO = {'PAG-RED-CONC-2X1': 76.2, 'PAG-RED-CONC-3X2': 88.9, 'PAG-VESF-TRIP-BSP-1': 50.8,
       'PAG-NIPLE-DUPLO-BSP-1': 50.8, 'PAG-CAMLOCK-A-C-1': 74.6125, 'PAG-CAMLOCK-F-C-1': 101.6}
prob4 = []
geo_stats = defaultdict(list)
for ln, comps in new.items():
    for c in comps:
        if c['type'] == 'TEE':
            C = c['centre']
            e1, e2 = c['ends']
            run = e1[3]
            exp_run = TEE_RUN.get(run)
            if c['item'] in TEE_BR:
                exp_br = TEE_BR[c['item']]
            else:
                exp_br = exp_run
            d1, d2, db = dist(C, e1), dist(C, e2), dist(C, c['branch'])
            geo_stats[c['item']].append((round(d1, 3), round(d2, 3), round(db, 3)))
            for nm, d, ex in (('run1', d1, exp_run), ('run2', d2, exp_run), ('branch', db, exp_br)):
                if abs(d - ex) > 0.1:
                    prob4.append('TEE %s %s=%.3f exp %.3f centre %s' % (cid(c), nm, d, ex, fmt(C)))
            a = angle_deg(sub(e1, C), sub(e2, C))
            if abs(a - 180) > 0.05:
                prob4.append('TEE run not straight %.3f deg %s' % (a, cid(c)))
            a = angle_deg(sub(c['branch'], C), sub(e1, C))
            if abs(a - 90) > 0.05:
                prob4.append('TEE branch not 90: %.3f deg %s centre %s' % (a, cid(c), fmt(C)))
            # branch bore
            sp = spec.get(c['item'])
        elif c['type'] == 'ELBOW':
            C = c['centre']
            e1, e2 = c['ends']
            d1, d2 = dist(C, e1), dist(C, e2)
            a = 180 - angle_deg(sub(e1, C), sub(e2, C))
            ang = c['angle']
            key = (e1[3], 90 if abs(a - 90) < 0.5 else (45 if abs(a - 45) < 0.5 else None))
            geo_stats['ELBOW %s %s' % (c['item'], 'ANGLE=%s' % ang)].append((round(d1, 3), round(d2, 3), round(a, 3)))
            if ang is not None and abs(ang - a) > 0.05:
                prob4.append('ELBOW angle attr %.2f vs geometry %.3f %s' % (ang, a, cid(c)))
            if abs(d1 - d2) > 0.1:
                prob4.append('ELBOW unequal legs %.3f/%.3f %s' % (d1, d2, cid(c)))
            if key in ELB:
                ex = ELB[key]
                if abs(d1 - ex) > 0.1 or abs(d2 - ex) > 0.1:
                    prob4.append('ELBOW %s c-e %.3f/%.3f exp %.3f (angle %.2f) at centre %s' % (cid(c), d1, d2, ex, a, fmt(C)))
            else:
                # trimmed elbow: compare with R*tan(a/2)
                Rr = {1.0: 38.1, 2.0: 76.2, 3.0: 114.3}[e1[3]]
                ex = Rr * math.tan(math.radians(a / 2))
                if abs(d1 - ex) > 0.1:
                    prob4.append('ELBOW trimmed %s angle %.3f c-e %.3f exp(R*tan) %.3f centre %s' % (cid(c), a, d1, ex, fmt(C)))
                else:
                    out('  info: trimmed elbow %s angle %.3f c-e %.3f (R*tan(a/2) %.3f) item %s' % (cid(c), a, d1, ex, c['item']))
            if e1[3] == 1.0 and key[1] == 90 and c['item'] != 'PAG-CURVA-90-RL-1':
                prob4.append('1in 90 elbow wrong item %s' % cid(c))
            if e1[3] == 1.0 and key[1] == 45 and c['item'] != 'PAG-CURVA-45-RL-1':
                prob4.append('1in 45 elbow wrong item %s' % cid(c))
            if key[1] == 45 and '90' in c['item'] or key[1] == 90 and '45' in c['item']:
                prob4.append('elbow angle/item mismatch %.2f %s' % (a, cid(c)))
        elif c['item'] in TWO:
            d = dist(c['ends'][0], c['ends'][1])
            geo_stats[c['item']].append(round(d, 3))
            if abs(d - TWO[c['item']]) > 0.1:
                prob4.append('%s length %.3f exp %.3f %s' % (c['type'], d, TWO[c['item']], cid(c)))
        if c['type'] not in ('TEE', 'ELBOW', 'PIPE') and c['item'] not in TWO:
            prob4.append('no geometry rule for %s' % cid(c))
for k, v in geo_stats.items():
    cnt = Counter(v)
    out('  %-40s n=%d distinct=%s' % (k, len(v), dict(cnt) if len(cnt) <= 6 else (str(list(cnt.items())[:6]) + '...')))
for p in prob4:
    out('  PROBLEM', p)
if not prob4:
    out('  OK (all within 0.1 mm)')

# ---------------------------------------------------------------- 5
out('=== 5. short pipes (<100 mm) ===')
pts = conn_points(new)
cl_new = cluster(pts)
where = {}
for xyz, mem in cl_new:
    for _, c, lab in mem:
        where[(id(c), lab)] = [(cc, ll) for _, cc, ll in mem if cc is not c]
short = []
for ln, comps in new.items():
    for c in comps:
        if c['type'] != 'PIPE':
            continue
        L = dist(c['ends'][0], c['ends'][1])
        if L < 100:
            nb = []
            for i in (1, 2):
                o = where.get((id(c), 'E%d' % i), [])
                nb.append(', '.join('%s %s(%s)' % (cc['type'], cc['item'], ll) for cc, ll in o) or 'FREE')
            short.append((ln, L, c, nb))
for ln, L, c, nb in sorted(short, key=lambda x: x[1]):
    out('  %s line %d: L=%.1f mm bore %s  E1 %s -> [%s]  E2 %s -> [%s]' % (ln, c['ln'], L, c['ends'][0][3], fmt(c['ends'][0]), nb[0], fmt(c['ends'][1]), nb[1]))
# all 1in pipes that end at valve: length distribution
out('  -- 1in pipes screwed into valve (all), length and other end:')
vp = []
for ln, comps in new.items():
    for c in comps:
        if c['type'] != 'PIPE' or c['ends'][0][3] != 1.0:
            continue
        nbs = [where.get((id(c), 'E%d' % i), []) for i in (1, 2)]
        types = [[cc['type'] for cc, _ in n] for n in nbs]
        if any('VALVE' in t for t in types):
            L = dist(c['ends'][0], c['ends'][1])
            oth = [n for n, t in zip(nbs, types) if 'VALVE' not in t]
            o = ', '.join('%s %s' % (cc['type'], cc['item']) for cc, _ in (oth[0] if oth else [])) or 'FREE'
            vp.append((L, ln, c['ln'], o))
vp.sort()
for L, ln, l, o in vp:
    if L < 300:
        out('    %s line %d L=%.1f other end: %s' % (ln, l, L, o))
out('    total 1in pipes into valve: %d; < 100 mm: %d; < 300 mm: %d' % (len(vp), sum(1 for x in vp if x[0] < 100), sum(1 for x in vp if x[0] < 300)))

# ---------------------------------------------------------------- 6
out('=== 6. old vs new ===')

def summary(ds):
    res = {}
    for ln, comps in ds.items():
        plen = defaultdict(float); pcnt = Counter(); tc = Counter(); ic = Counter()
        for c in comps:
            tc[c['type']] += 1
            ic[c['item']] += 1
            if c['type'] == 'PIPE':
                b = c['ends'][0][3]
                plen[b] += dist(c['ends'][0], c['ends'][1])
                pcnt[b] += 1
        res[ln] = (plen, pcnt, tc, ic)
    return res

sn, so_ = summary(new), summary(old)
tot = defaultdict(lambda: [0.0, 0.0])
for ln in sorted(set(sn) | set(so_)):
    pn, cn, tn, inn = sn.get(ln, ({}, {}, {}, {}))
    po, co, to_, io = so_.get(ln, ({}, {}, {}, {}))
    out('  %s' % ln)
    for b in sorted(set(pn) | set(po), reverse=True):
        out('    pipe %s": old %.1f mm (%d pcs)  new %.1f mm (%d pcs)  diff %+.1f mm' % (b, po.get(b, 0), co.get(b, 0), pn.get(b, 0), cn.get(b, 0), pn.get(b, 0) - po.get(b, 0)))
        tot[b][0] += po.get(b, 0); tot[b][1] += pn.get(b, 0)
    types = sorted(set(tn) | set(to_))
    out('    types old: ' + ', '.join('%s %d' % (t, to_.get(t, 0)) for t in types))
    out('    types new: ' + ', '.join('%s %d' % (t, tn.get(t, 0)) for t in types))
    items = sorted(set(inn) | set(io), key=str)
    diffs = ['%s %d->%d' % (i, io.get(i, 0), inn.get(i, 0)) for i in items if io.get(i, 0) != inn.get(i, 0)]
    out('    item diffs: ' + ('; '.join(diffs) if diffs else 'none'))
for b, (o, n) in sorted(tot.items(), reverse=True):
    out('  TOTAL pipe %s": old %.1f m new %.1f m diff %+.1f mm' % (b, o / 1000, n / 1000, n - o))

with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'resultado.txt'), 'w', encoding='utf-8') as f:
    f.write('\n'.join(R))
