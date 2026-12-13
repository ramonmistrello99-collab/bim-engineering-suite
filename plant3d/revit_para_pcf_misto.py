# -*- coding: utf-8 -*-
"""
Revit (rede lida em JSON) -> PCF por linha, spec PAG-AU150 MISTA: solda de topo + rosca BSP onde precisa.
Feito para a água de selagem PRJ0001 (01/12/2026): coletor 1.1/2" e distribuição 3/4" em solda de topo, conjuntos de
saída do manifold roscados (válvula esfera, união, filtro Y, tê com manômetro, retenção, luva 3/4"x3/8"), borboletas
wafer DN40 entre flanges WN. Irmão do revit_para_pcf_roscado.py (mesma ideia) e do revit_para_pcf.py (PRJ0001, intocado).

O que faz:
  - código de cada peça pela família do Revit (tabela PECA) e medidas centro-porta lidas da PRÓPRIA spec (.pspc):
    o PCF e a spec não divergem;
  - mantém o centro de cada conexão do Revit e recalcula as portas (flange: face no ponto do Revit, ponta de solda
    a L da face); direções das portas presas aos eixos / diagonais de 45 graus quando estão a menos de 1 grau;
  - retificação: percorre cada trecho ligado a partir de uma ponta livre e só TRANSLADA cada peça para a porta cair
    na reta da perna anterior (tubo sempre reto, porta com porta);
  - liga conectores abertos coincidentes (< 1 mm, mesmo DN, de frente) que o Revit não ligou;
  - manômetros ficam fora do PCF (instrumento; listados no relatório); peças soltas sem tubo também;
  - linhas: uma por trecho ligado + uma nova em cada derivação de 1.1/2" (ramal com menos de 10 m volta para a mãe);
  - tubo pouco maior que múltiplo de 6 m: emenda a 1000 mm da ponta (como o revit_para_pcf.py).

Uso:  python -I revit_para_pcf_misto.py <rede_revit.json> <pasta_saida> [prefixo_linha] [spec.pspc]
"""
import collections
import json
import math
import os
import re
import sqlite3
import sys

BARRA = 6000.0
IN = 25.4
POL = {9.52: 0.375, 12.7: 0.5, 19.05: 0.75, 25.4: 1.0, 38.1: 1.5, 50.8: 2.0, 76.2: 3.0}
SPEC_PADRAO = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'specs', 'PAG-AU150.pspc')


def sub(a, b): return tuple(x - y for x, y in zip(a, b))
def add(a, b): return tuple(x + y for x, y in zip(a, b))
def mul(a, s): return tuple(x * s for x in a)
def dot(a, b): return sum(x * y for x, y in zip(a, b))
def norm(a): return math.sqrt(dot(a, a))
def unit(a):
    n = norm(a)
    return mul(a, 1 / n) if n > 1e-12 else a
def dist(a, b): return norm(sub(a, b))
def ang(a, b): return math.degrees(math.acos(max(-1.0, min(1.0, dot(unit(a), unit(b))))))


def pol(mm):
    return POL[min(POL, key=lambda k: abs(k - mm))]


def nd(d):
    return f'{d:g}'.replace('.', 'P')


# direções de projeto: eixos e diagonais de 45 graus nos planos principais
_R = math.sqrt(0.5)
CANON = [(1, 0, 0), (0, 1, 0), (0, 0, 1)] + [(a * _R, b * _R, 0) for a in (1, -1) for b in (1, -1)] + \
        [(a * _R, 0, b * _R) for a in (1, -1) for b in (1, -1)] + [(0, a * _R, b * _R) for a in (1, -1) for b in (1, -1)]
CANON += [mul(c, -1) for c in CANON[:3]]


def snap(u):
    c = min(CANON, key=lambda c: ang(u, c))
    return c if ang(u, c) < 1.0 else unit(u)


# família do Revit -> (código curto, tipo de cálculo). Primeira regra que casa vale.
PECA = [
    (r'Man.metro', None, 'FORA'),
    (r'CURVA', 'CURVA', 'CURVA'),
    (r'^PIF_.*130 tee reducing', 'TE-RED-BSP', 'TE'),
    (r'^PIF_.*240 socket reducing', 'LUVA-RED-BSP', 'LINHA'),
    (r'^PIF_.*332 union', 'UNIAO-BSP', 'LINHA'),
    (r'T[ÊêE]\s*-\s*(SOQUETE|Soquete)', 'TE-RETO', 'TE'),
    (r'REDU..O', 'RED-CONC', 'LINHA'),
    (r'^Flange', 'FLANGE-WN', 'FLANGE'),
    (r'BORBOLETA', 'VALV-BORBOLETA', 'LINHA'),
    (r'ESFERA', 'VESF-TRIP-BSP', 'LINHA'),
    (r'Filtro Y', 'FILTRO-Y-BSP', 'LINHA'),
    (r'reten', 'VALV-RETENCAO-BSP', 'LINHA'),
]
PONTA = {'BV': 'BW', 'THDF': 'SC', 'THDM': 'SC', 'FL': 'FL', 'WF': 'FL', 'LUG': 'FL', 'SW': 'SW', 'PL': None}


class SpecInfo:
    def __init__(self, pspc):
        uri = 'file:/' + os.path.abspath(pspc).replace(os.sep, '/').replace(' ', '%20') + '?mode=ro'
        c = sqlite3.connect(uri, uri=True)
        self.nome = c.execute("select Name from RepositoryDescriptor").fetchone()[0]
        self.itens = {}
        for pid, ic, geo, iso, et in c.execute("select PnPID, ItemCode, ContentGeometryParamDefinition, "
                                               "ContentIsoSymbolDefinition, EndType from EngineeringItems where ItemCode is not null"):
            p = dict((k, float(v)) for k, v in re.findall(r'([A-Z0-9]+)=(-?[0-9.]+)', geo or ''))
            iso_d = dict(re.findall(r'([A-Z]+)=([A-Z0-9\-]+)', iso or ''))
            portas = {'S1': et}
            for nome, et2 in c.execute("select pp.Name, p.EndType from PartPort pp join Port p on p.PnPID=pp.Port where pp.Part=?", (pid,)):
                portas[nome] = et2
            self.itens[ic] = (p, iso_d, portas)

    def code(self, curto, d1, d2=None):
        c = f'PAG-{curto}-{nd(d1)}' + (f'X{nd(d2)}' if d2 and d2 != d1 else '')
        if c not in self.itens:
            raise KeyError(f'peça {c} não existe na spec {self.nome}')
        return c

    def g(self, code):
        return self.itens[code][0]


class Con:
    def __init__(self, c):
        self.i = c['i']
        self.p = tuple(c['p'])
        self.d = unit(tuple(c['d']))
        self.dn = pol(c['dn']) if c['dn'] else None
        self.lig = list(c['lig'])


class Elem:
    def __init__(self, e):
        self.id = e['id']
        self.cat = e['cat']
        self.fam = e.get('fam') or ''
        self.cons = [Con(c) for c in e['con']]
        self.raw = e
        if self.cat == 'PipeCurves':
            self.curto, self.calc = 'TUBO', 'TUBO'
        else:
            self.curto, self.calc = next(((c, k) for pad, c, k in PECA if re.search(pad, self.fam)), (None, None))

    def con_para(self, outro):
        return [c for c in self.cons if outro in c.lig]


def main(arq, saida, prefixo='700-ASE', pspc=SPEC_PADRAO):
    area = prefixo.split('-')[0]
    os.makedirs(saida, exist_ok=True)
    spec = SpecInfo(pspc)
    dados = json.load(open(arq, encoding='utf-8'))
    cab = next((d for d in dados if 'id' not in d), {})
    elems = sorted((e for e in dados if 'id' in e), key=lambda e: e['id'])
    for e in elems:
        e['con'] = sorted(e['con'], key=lambda c: c['i'])
        for c in e['con']:
            c['lig'] = sorted(c['lig'])
    E = {e['id']: Elem(e) for e in elems}
    rel = [f'CONVERSAO REVIT -> PLANT 3D  (spec {spec.nome}, misto solda de topo + rosca BSP)', '',
           f'ORIGEM: {cab.get("arquivo", arq)}' + ('  - ATENCAO: modelo com alteracoes NAO SALVAS na leitura' if cab.get('modificado') else '')
           + (f'  (lido em {cab["lido"]})' if cab.get('lido') else ''), '']
    sem = [e for e in E.values() if e.curto is None and e.calc is None]
    if sem:
        raise SystemExit('famílias sem regra em PECA: ' + ', '.join(sorted({e.fam for e in sem})))

    # ---------------- fora do PCF: manômetros (instrumento)
    fora = [e.id for e in E.values() if e.calc == 'FORA']
    for i in fora:
        for o in E.values():
            for c in o.cons:
                if i in c.lig:
                    c.lig.remove(i)
        del E[i]
    if fora:
        rel.append(f'{len(fora)} manometros fora do PCF (instrumento; a derivacao de 1/2" do te fica aberta no Plant): {fora}')

    # ---------------- conectores abertos coincidentes que o Revit não ligou
    abertos = [(e, c) for e in E.values() for c in e.cons if not [o for o in c.lig if o in E]]
    n = 0
    for i, (e1, c1) in enumerate(abertos):
        for e2, c2 in abertos[i + 1:]:
            if e1.id != e2.id and dist(c1.p, c2.p) < 1.0 and c1.dn == c2.dn and dot(c1.d, c2.d) < -0.99 \
                    and not [o for o in c1.lig if o in E] and not [o for o in c2.lig if o in E]:
                c1.lig.append(e2.id)
                c2.lig.append(e1.id)
                n += 1
                rel.append(f'Ligados {e1.id} x {e2.id}: conectores coincidentes que o Revit nao tinha ligado')

    # ---------------- trechos ligados; peça solta sem tubo sai
    adj = collections.defaultdict(list)
    for e in E.values():
        for k in e.cons:
            for o in k.lig:
                if o in E:
                    adj[e.id].append((o, k))
    comp, vis = [], set()
    for i in E:
        if i in vis:
            continue
        pilha, cc = [i], []
        while pilha:
            x = pilha.pop()
            if x in vis:
                continue
            vis.add(x)
            cc.append(x)
            pilha += [o for o, _ in adj[x]]
        comp.append(sorted(cc))
    for cc in [c for c in comp if not any(E[x].calc == 'TUBO' for x in c)]:
        rel.append(f'Fora do PCF (peca solta, sem tubo ligado): {[(x, E[x].fam) for x in cc]}')
        for x in cc:
            del E[x]
        comp.remove(cc)
    comp.sort(key=lambda c: -len(c))

    # ---------------- código e portas de cada peça (medidas da spec)
    item, porta, pdir, centro = {}, {}, {}, {}
    for e in E.values():
        if e.calc == 'TUBO':
            continue
        dns = sorted({c.dn for c in e.cons}, reverse=True)
        d1, d2 = dns[0], dns[-1]
        dirs = {k.i: snap(k.d) for k in e.cons}
        if e.calc == 'CURVA':
            a, b = e.cons
            th = 180 - ang(dirs[a.i], dirs[b.i])
            code = spec.code('CURVA-90-RL' if th > 67.5 else 'CURVA-45-RL', d1)
            R = spec.g(code)['R'] * IN
            # centro = interseção dos eixos das duas portas
            w = sub(a.p, b.p)
            A_, B_, C_ = dot(a.d, a.d), dot(a.d, b.d), dot(b.d, b.d)
            D_, E_ = dot(a.d, w), dot(b.d, w)
            den = A_ * C_ - B_ * B_
            t = (B_ * E_ - C_ * D_) / den
            s = (A_ * E_ - B_ * D_) / den
            cen = mul(add(add(a.p, mul(a.d, t)), add(b.p, mul(b.d, s))), 0.5)
            m = R * math.tan(math.radians(th / 2))
            dd = {a.i: m, b.i: m}
            e.ang = th
        elif e.calc == 'TE':
            cs = e.cons
            par = min(((x, y) for x in cs for y in cs if x.i < y.i), key=lambda xy: dot(xy[0].d, xy[1].d))
            br = next(c for c in cs if c not in par)
            ur = unit(sub(par[1].p, par[0].p))
            if abs(dot(br.d, ur)) > 0.5:
                # lateral 45 graus (descida da bomba no coletor): centro = cruzamento do eixo da derivação com o da corrida
                code = spec.code('TE-LAT45', d1)
                w = sub(par[0].p, br.p)
                B_, D_, E_ = dot(ur, br.d), dot(ur, w), dot(br.d, w)
                t = (B_ * E_ - D_) / (1 - B_ * B_)
                cen = add(par[0].p, mul(ur, t))
            else:
                code = spec.code(e.curto, d1, d2)
                cen = add(par[0].p, mul(ur, dot(sub(br.p, par[0].p), ur)))
            g = spec.g(code)
            dd = {par[0].i: g['L1'] * IN, par[1].i: g['L2'] * IN, br.i: g['L3'] * IN}
            e.ramal = br.i
        elif e.calc == 'FLANGE':
            code = spec.code(e.curto, d1)
            L = spec.g(code)['L'] * IN
            cen = e.cons[0].p          # face do flange (os dois conectores do Revit ficam na face)
            # porta de solda = a do lado do tubo; sem tubo ligado, a do lado oposto ao do equipamento/válvula
            lado_tubo = [k for k in e.cons if any(E[o].calc == 'TUBO' for o in k.lig if o in E)]
            sold = lado_tubo[0] if lado_tubo else next((k for k in e.cons if not [o for o in k.lig if o in E]), e.cons[0])
            face = next(k for k in e.cons if k is not sold)
            # direção da solda = da face para o tubo (os dois conectores do Revit ficam no mesmo ponto e, em alguns
            # flanges do PRJ0001, com a direção trocada: a ponta de solda ia para dentro da borboleta)
            if lado_tubo:
                t = E[next(o for o in sold.lig if o in E and E[o].calc == 'TUBO')]
                longe = max(t.cons, key=lambda c: dist(c.p, cen)).p
                dirs[sold.i] = snap(unit(sub(longe, cen)))
                dirs[face.i] = mul(dirs[sold.i], -1)
            dd = {sold.i: L, face.i: 0.0}
            e.solda, e.face = sold.i, face.i
        else:   # LINHA: duas portas em linha, centro no meio
            code = spec.code(e.curto, d1, d2 if d2 != d1 else None)
            g = spec.g(code)
            a, b = e.cons
            cen = mul(add(a.p, b.p), 0.5)
            u = snap(unit(sub(b.p, a.p)))
            dirs = {a.i: mul(u, -1), b.i: u}
            if 'L' in g:
                meia = g['L'] * IN / 2
            else:                        # união: pilha de 3 cilindros, porta = fundo da rosca
                meia = ((g['L1'] + g['L2'] + g['L3']) / 2 - g['I1']) * IN
            dd = {a.i: meia, b.i: meia}
        item[e.id] = code
        centro[e.id] = cen
        for k in e.cons:
            pdir[(e.id, k.i)] = dirs[k.i]
            porta[(e.id, k.i)] = add(cen, mul(dirs[k.i], dd[k.i]))

    # ---------------- retificação a partir de uma ponta livre de cada trecho
    def mover(eid, v):
        centro[eid] = add(centro[eid], v)
        for k in E[eid].cons:
            porta[(eid, k.i)] = add(porta[(eid, k.i)], v)

    fixo, maior, raizes, movidas = set(), 0.0, [], []
    for cc in comp:
        pecas = [x for x in cc if E[x].calc != 'TUBO']
        livres = [x for x in pecas if any(not [o for o in k.lig if o in E] for k in E[x].cons)]
        livres_t = [x for x in cc if E[x].calc == 'TUBO' and any(not [o for o in k.lig if o in E] for k in E[x].cons)]
        # raiz: peça com ponta livre de maior DN (flange do bocal da bomba, por exemplo); senão a 1ª peça
        raiz = max(livres, key=lambda x: (max(c.dn for c in E[x].cons), -x)) if livres else pecas[0]
        raizes.append((cc, raiz, livres_t))
        fila = [raiz]
        fixo.add(raiz)
        while fila:
            x = fila.pop(0)
            for k in E[x].cons:
                p0, u = porta[(x, k.i)], pdir[(x, k.i)]
                for o in [o for o in k.lig if o in E]:
                    if E[o].calc == 'TUBO':
                        t = E[o]
                        kt = min(t.con_para(x), key=lambda c: dist(c.p, k.p))
                        outra = next(c for c in t.cons if c is not kt)
                        viz = [v for v in outra.lig if v in E and v != o]
                        if not viz:
                            continue
                        alvo = viz[0]
                        ko = min(E[alvo].con_para(o), key=lambda c: dist(c.p, outra.p))
                        pa = porta[(alvo, ko.i)]
                        nova = add(p0, mul(u, dot(sub(pa, p0), u)))
                    else:
                        alvo = o
                        ko = min(E[alvo].con_para(x), key=lambda c: dist(c.p, k.p))
                        pa = porta[(alvo, ko.i)]
                        nova = p0
                    if alvo in fixo:
                        continue
                    v = sub(nova, pa)
                    maior = max(maior, norm(v))
                    movidas.append((norm(v), alvo, x))
                    mover(alvo, v)
                    fixo.add(alvo)
                    fila.append(alvo)
    rel.append(f'Retificacao: {len(fixo)} pecas alinhadas em {len(comp)} trechos ligados; maior deslocamento {maior:.2f} mm')
    for mv, alvo, x in sorted(movidas, reverse=True):
        if mv > 3.0:
            rel.append(f'ATENCAO: {E[alvo].fam or "peca"} {alvo} deslocada {mv:.1f} mm para alinhar com {x} (conferir a modelagem no Revit)')

    # ---------------- tubos de porta a porta (ponta livre: projetada na reta da peça vizinha)
    tubos = {}
    for e in E.values():
        if e.calc != 'TUBO':
            continue
        pts, ref = [], None
        for k in e.cons:
            viz = [o for o in k.lig if o in E]
            if viz:
                ko = min(E[viz[0]].con_para(e.id), key=lambda x: dist(x.p, k.p))
                pts.append(porta[(viz[0], ko.i)])
                ref = ref or (porta[(viz[0], ko.i)], pdir[(viz[0], ko.i)])
            else:
                pts.append(None)
        for j, k in enumerate(e.cons):
            if pts[j] is None:
                if ref:
                    p0, u = ref
                    pts[j] = add(p0, mul(u, dot(sub(k.p, p0), u)))
                else:
                    pts[j] = k.p
        a, b = pts
        tubos[e.id] = dict(a=a, b=b, nd=e.cons[0].dn, L=dist(a, b), L_rev=dist(e.cons[0].p, e.cons[1].p))

    # ---------------- linhas (DFS a partir da raiz de cada trecho)
    linha_de, linhas, pai = {}, collections.OrderedDict(), {}

    def nova(p=None):
        nm = f'{prefixo}-{len(linhas) + 1:03d}'
        linhas[nm] = []
        pai[nm] = p
        return nm

    raiz_linha = {}
    for cc, raiz, _ in raizes:
        L0 = nova()
        raiz_linha[L0] = raiz
        pilha = [(raiz, L0)]
        while pilha:
            eid, ln = pilha.pop()
            if eid in linha_de:
                continue
            linha_de[eid] = ln
            linhas[ln].append(eid)
            e = E[eid]
            for o, k in sorted(adj[eid], key=lambda x: x[0], reverse=True):
                if o in linha_de or o not in E:
                    continue
                nl = ln
                if e.calc == 'TE' and k.i == getattr(e, 'ramal', None) and k.dn >= 1.5:
                    nl = nova(ln)
                pilha.append((o, nl))
    comp_tubo = lambda ln: sum(tubos[i]['L'] for i in linhas[ln] if i in tubos)
    for ln in reversed(list(linhas)):
        if pai[ln] and comp_tubo(ln) < 10000 and ln not in pai.values():
            rel.append(f'{ln} ({comp_tubo(ln) / 1000:.1f} m de tubo, sem derivacao de 1.1/2") volta para {pai[ln]}')
            for i in linhas[ln]:
                linha_de[i] = pai[ln]
            linhas[pai[ln]] += linhas.pop(ln)
    nomes = {ln: f'{prefixo}-{n + 1:03d}' for n, ln in enumerate(linhas)}
    linhas = collections.OrderedDict((nomes[ln], v) for ln, v in linhas.items())

    # ---------------- PCF
    I = '    '

    def fmt(p, bore=None, pt=None):
        s = f'{p[0]:18.6f}{p[1]:18.6f}{p[2]:18.6f}'
        if bore is not None:
            s += f'{bore:10.4f}'
        if pt:
            s += f'  {pt}'
        return s

    def pontas_tubo(t):
        L = dist(t['a'], t['b'])
        if L > BARRA and L % BARRA < 600:
            m = add(t['a'], mul(unit(sub(t['b'], t['a'])), 1000.0))
            return [(t['a'], m), (m, t['b'])]
        return [(t['a'], t['b'])]

    resumo, emendas = collections.Counter(), []

    def pcf(eid):
        e = E[eid]
        sp = f'{I}PIPING-SPEC  {spec.nome}\n'
        if e.calc == 'TUBO':
            t = tubos[eid]
            code = spec.code('TUBO', t['nd'])
            pp = pontas_tubo(t)
            if len(pp) > 1:
                emendas.append(f'tubo {eid} {t["nd"]:g}" de {t["L"]:.0f} mm: emenda a 1000 mm da ponta (barra de 6 m)')
            resumo[code] += len(pp)
            return ''.join(f'PIPE\n{I}END-POINT    {fmt(a, t["nd"])}\n{I}END-POINT    {fmt(b, t["nd"])}\n{I}ITEM-CODE  {code}\n{sp}'
                           for a, b in pp)
        code = item[eid]
        g, iso, et = spec.itens[code]
        resumo[code] += 1
        tipo, skey = iso.get('TYPE', 'MISC-COMPONENT'), iso.get('SKEY', '')
        # filtro Y: o PCF To Pipe não reconhece FILTER (centerline); na spec ele é classe Valve -> escreve VALVE (SKEY FISC)
        cab_ = f'{"VALVE" if tipo == "FILTER" else tipo}\n'
        dn = {k.i: k.dn for k in e.cons}
        pt = lambda nome: PONTA.get(et.get(nome) or et['S1'])
        if e.calc == 'CURVA':
            a, b = e.cons
            return (f'ELBOW\n{I}END-POINT    {fmt(porta[(eid, a.i)], a.dn, pt("S1"))}\n{I}END-POINT    {fmt(porta[(eid, b.i)], b.dn, pt("S2"))}\n'
                    f'{I}CENTRE-POINT {fmt(centro[eid])}\n{I}SKEY  {skey}\n{I}ITEM-CODE  {code}\n{I}ANGLE   {e.ang * 100:.0f}\n{sp}')
        if e.calc == 'TE':
            run = [k for k in e.cons if k.i != e.ramal]
            br = next(k for k in e.cons if k.i == e.ramal)
            return (f'TEE\n{I}END-POINT    {fmt(porta[(eid, run[0].i)], run[0].dn, pt("S1"))}\n'
                    f'{I}END-POINT    {fmt(porta[(eid, run[1].i)], run[1].dn, pt("S2"))}\n{I}CENTRE-POINT {fmt(centro[eid])}\n'
                    f'{I}BRANCH1-POINT {fmt(porta[(eid, br.i)], br.dn, pt("S3"))}\n{I}SKEY  {skey}\n{I}ITEM-CODE  {code}\n{sp}')
        if e.calc == 'FLANGE':
            return (f'FLANGE\n{I}END-POINT    {fmt(porta[(eid, e.face)], dn[e.face], "FL")}\n'
                    f'{I}END-POINT    {fmt(porta[(eid, e.solda)], dn[e.solda], "BW")}\n{I}SKEY  {skey}\n{I}ITEM-CODE  {code}\n{sp}')
        a, b = sorted(e.cons, key=lambda k: -k.dn)       # redução: ponta maior primeiro
        return (f'{cab_}{I}END-POINT    {fmt(porta[(eid, a.i)], a.dn, pt("S1"))}\n{I}END-POINT    {fmt(porta[(eid, b.i)], b.dn, pt("S2"))}\n'
                f'{I}SKEY  {skey}\n{I}ITEM-CODE  {code}\n{sp}')

    for ln, ids in linhas.items():
        with open(os.path.join(saida, f'{ln}.pcf'), 'w', encoding='ascii', newline='\r\n') as f:
            f.write('ISOGEN-FILES  ISOCONFIG.FLS\nUNITS-BORE  INCH\nUNITS-CO-ORDS  MM\nUNITS-WEIGHT  KGS\n'
                    'UNITS-BOLT-DIA  INCH\nUNITS-BOLT-LENGTH  MM\n')
            f.write(f'PIPELINE-REFERENCE    {ln}\n{I}PIPING-SPEC  {spec.nome}\n{I}AREA  {area}\n')
            for eid in ids:
                f.write(pcf(eid))

    # ---------------- conferências e relatório
    erros = []
    pts = collections.defaultdict(list)
    for eid, t in tubos.items():
        pts[eid] += [t['a'], t['b']]
    for (eid, i), p in porta.items():
        pts[eid].append(p)
    for e in E.values():
        for k in e.cons:
            for o in k.lig:
                if o in E and e.id < o and not any(dist(p, q) < 0.05 for p in pts[e.id] for q in pts[o]):
                    erros.append(f'ERRO ligacao {e.id} x {o} nao coincide')
    tortos = []
    for eid, t in tubos.items():
        for k in E[eid].cons:
            for o in [o for o in k.lig if o in E]:
                ko = min(E[o].con_para(eid), key=lambda x: dist(x.p, k.p))
                u = unit(sub(t['b'], t['a']))
                if t['L'] > 0.1 and min(ang(u, pdir[(o, ko.i)]), ang(mul(u, -1), pdir[(o, ko.i)])) > 0.05:
                    tortos.append(f'ATENCAO tubo {eid}: sai {min(ang(u, pdir[(o, ko.i)]), ang(mul(u, -1), pdir[(o, ko.i)])):.2f} graus da porta de {o}')
    # comprimento real de corte: porta a porta + a rosca que entra em cada peça roscada (niple de 75 mm = 44 + 2 x 14,5)
    K = {0.375: 10.1, 0.5: 13.2, 0.75: 14.5, 1.0: 16.8, 1.5: 19.1}

    def rosca(eid):
        n = 0.0
        for k in E[eid].cons:
            for o in [o for o in k.lig if o in E and o in item]:
                ko = min(E[o].con_para(eid), key=lambda x: dist(x.p, k.p))
                _, _, et = spec.itens[item[o]]
                nome = 'S1' if ko.i == min(c.i for c in E[o].cons) else 'S2'
                if (et.get(nome) or et['S1']) == 'THDF':
                    n += K.get(tubos[eid]['nd'], 15.0)
        return n
    curtos = sorted((t['L'] + rosca(eid), eid) for eid, t in tubos.items() if t['L'] + rosca(eid) < 50)
    mudou = sorted(((t['L'] - t['L_rev'], eid) for eid, t in tubos.items()), key=lambda x: -abs(x[0]))[:10]
    livres = [(eid, k.p) for eid in tubos for k in E[eid].cons if not [o for o in k.lig if o in E]]
    rel += [''] + [f'Trecho {n + 1}: {len(cc)} pecas, inicio na peca {r} ({E[r].fam or "tubo"})' for n, (cc, r, _) in enumerate(raizes)]
    rel += ['', f'LINHAS ({len(linhas)}):'] + [
        f'  {ln}: {len(ids)} pecas, tubo {sum(tubos[i]["L"] for i in ids if i in tubos) / 1000:.1f} m' for ln, ids in linhas.items()]
    rel += ['', 'CORRECOES:'] + [f'  - {x}' for x in emendas] + [f'  - {x}' for x in tortos + erros]
    rel += [f'  - ATENCAO tubo {eid}: {L:.0f} mm entre pecas - curto para soldar/rosquear, conferir' for L, eid in curtos]
    rel += ['  - maiores mudancas de comprimento de tubo (spec x Revit): ' +
            ', '.join(f'{eid} {d:+.1f} mm' for d, eid in mudou)]
    rel += [f'  - pontas livres de tubo: {len(livres)}'] + [f'      tubo {eid} em {tuple(round(v, 1) for v in p)}' for eid, p in livres]
    rel += ['', 'QUANTITATIVO GERADO:'] + [f'  {n:4d}  {c}' for c, n in sorted(resumo.items())]
    tot = collections.defaultdict(float)
    for t in tubos.values():
        tot[t['nd']] += t['L']
    rel += [f'  tubo {d:g}": {L / 1000:.1f} m' for d, L in sorted(tot.items())]
    rel += ['', f'Ligacoes que nao coincidem: {len(erros)}']
    open(os.path.join(saida, 'RELATORIO_CORRECOES.txt'), 'w', encoding='utf-8').write('\n'.join(rel) + '\n')
    print('\n'.join(rel))
    if erros:
        sys.exit(1)


if __name__ == '__main__':
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    main(*sys.argv[1:])
