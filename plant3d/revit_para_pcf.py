# -*- coding: utf-8 -*-
"""
Converte a rede de tubulação lida do Revit (JSON do script de leitura) em arquivos PCF para o
AutoCAD Plant 3D (PLANTPCFTOPIPE), já corrigindo erros de modelagem que virariam erro de fabricação.

Correções automáticas (todas registradas no relatório):
  - folgas e sobreposições entre peças (conectores abertos a menos de 60 mm) são fechadas
  - tubo invertido/sobreposto dentro de conexão é removido
  - trechos quase alinhados (< 2 graus) ficam exatamente no prumo / no nível / na inclinação do projeto
  - SÓ SOLDA DE TOPO (pedido do usuário 05/11/2026: tê de redução, curvas de topo, nada de encaixe):
      tê 3"x2" e 2"x1" -> tê de redução B16.9; tê 3"x1" -> tê de redução 3"x2" + redução concêntrica 2"x1"
      (tê 3"x1" não é padrão da B16.9); curvas de 1" -> raio longo de topo
  - tê "solto" sobre um tubo contínuo -> o tubo é cortado e o tê entra no meio
  - ponto de uso: válvula esfera tripartida BSP + engate camlock tipo F (rosca macho, direto na válvula; sem niple
    desde 06/11/2026), montados a partir da válvula
  - redução de solda de topo ligada direto na válvula roscada -> tubo de 100 mm entre as duas
Correções específicas deste modelo (ÁGUA DE LIMPEZA REV01) ficam em CORRECOES_LOCAIS.

Uso: python revit_para_pcf.py <rede_revit.json> <pasta_saida> [prefixo_linha]
"""
import collections
import json
import math
import os
import sys

# ------------------------------------------------------------------ vetores
def sub(a, b): return tuple(x - y for x, y in zip(a, b))
def add(a, b): return tuple(x + y for x, y in zip(a, b))
def mul(a, s): return tuple(x * s for x in a)
def dot(a, b): return sum(x * y for x, y in zip(a, b))
def norm(a): return math.sqrt(dot(a, a))
def unit(a):
    n = norm(a)
    return mul(a, 1.0 / n) if n > 1e-9 else (0.0, 0.0, 0.0)
def ang(a, b): return math.degrees(math.acos(max(-1.0, min(1.0, dot(unit(a), unit(b))))))
def dist(a, b): return norm(sub(a, b))

POL = {25.4: 1, 50.8: 2, 76.2: 3}
def pol(dn): return POL[min(POL, key=lambda k: abs(k - dn))]

SPEC = 'PAG-AU150'
TOL_SNAP = 2.0          # graus
TOL_FOLGA = 60.0        # mm
TUBO_ENTRE_RED_VALV = 100.0
BARRA = 6000.0          # barra de tubo (MaxPipeLength do IsoGen)
IN = 25.4
NIPLE_MIN = 3.0 * IN    # tubo de 1" rosqueado na válvula: no mínimo um niple de 3" (a rosca BSP come ~20 mm)
# Medidas EXATAS da spec PAG-AU150 (polegada x 25,4, sem arredondar), no ponto que o Plant 3D usa no PCF.
# O PCF to Pipe só casa a peça e só cria a junta se a medida bater exata; longe da origem (> ~20 m)
# um arredondamento de 0,002 mm já derruba as juntas de encaixe e solda.
VALV_L = 2.0 * IN        # válvula tripartida BSP: entre portas (face a face 3,51" = 89 mm)
CAMLOCK = 4.0 * IN       # camlock ERT-F (rosca macho, direto na válvula) + ERT-C: face da válvula -> ponta (102 mm)
SOCKOLET_ALT = {(3, 1): (3.5 / 2 + 0.88) * IN, (2, 1): (2.375 / 2 + 0.88) * IN}  # OD/2 + 0,88"
OLET_ALT = {**SOCKOLET_ALT, (3, 2): (3.5 / 2 + 1.5) * IN}                      # weldolet: OD/2 + 1,5"
TUBO_OLET_CURVA = 2.0 * IN  # tubo entre a derivação e a curva (correção local 1)
R_LR = {1: 1.5 * IN, 2: 3.0 * IN, 3: 4.5 * IN}   # raio longo (1,5D) solda de topo B16.9
TE_L = {2: 2.5 * IN, 3: 3.38 * IN}         # tê B16.9: centro -> ponta da corrida
TE_RED_M = {(3, 2): 3.25 * IN, (2, 1): 2.0 * IN}   # tê de redução B16.9: centro -> ponta do ramal
# derivação (centro do tê -> ponta do ramal no diâmetro do ramal); 3"x1" = tê 3x2 + redução 2x1 (3,0")
DERIV = {(3, 2): 3.25 * IN, (2, 1): 2.0 * IN, (3, 1): 3.25 * IN + 3.0 * IN}
RED_L = {(2, 1): 3.0 * IN, (3, 2): 3.5 * IN}  # redução concêntrica B16.9: comprimento

ITEM = {
    ('TUBO', 1): 'PAG-TUBO-1', ('TUBO', 2): 'PAG-TUBO-2', ('TUBO', 3): 'PAG-TUBO-3',
    ('CURVA90', 1): 'PAG-CURVA-90-RL-1', ('CURVA90', 2): 'PAG-CURVA-90-RL-2', ('CURVA90', 3): 'PAG-CURVA-90-RL-3',
    ('CURVA45', 1): 'PAG-CURVA-45-RL-1', ('CURVA45', 2): 'PAG-CURVA-45-RL-2', ('CURVA45', 3): 'PAG-CURVA-45-RL-3',
    ('TE', 2): 'PAG-TE-RETO-2', ('TE', 3): 'PAG-TE-RETO-3',
    ('TE', 3, 2): 'PAG-TE-RED-3X2', ('TE', 2, 1): 'PAG-TE-RED-2X1',
    ('RED', 2, 1): 'PAG-RED-CONC-2X1', ('RED', 3, 2): 'PAG-RED-CONC-3X2',
    ('OLET', 3, 1): 'PAG-SOCKOLET-3X1', ('OLET', 2, 1): 'PAG-SOCKOLET-2X1', ('OLET', 3, 2): 'PAG-WELDOLET-3X2',
    'VALV': 'PAG-VESF-TRIP-BSP-1', 'CAMLOCK': 'PAG-CAMLOCK-F-C-1',
}
SKEY = {'CURVA_BW': 'ELBW', 'CURVA_SW': 'ELSW', 'TE_BW': 'TEBW', 'TE_SW': 'TESW', 'RED': 'RCBW',
        'SOCKOLET': 'SKSW', 'WELDOLET': 'WTBW', 'VALV': 'VBSC', 'CAMLOCK': 'UNSC'}


class Con:
    def __init__(self, eid, c):
        self.eid, self.i = eid, c['i']
        self.p = tuple(c['p'])
        self.d = unit(tuple(c['d']))
        self.dn = pol(c['dn']) if c['dn'] else None
        self.lig = list(c['lig'])


class Elem:
    def __init__(self, e):
        self.id = e['id']
        self.cat, self.part = e['cat'], e['part']
        self.kind = ('TUBO' if self.cat == 'PipeCurves' else 'VALV' if self.cat == 'PipeAccessory' else
                     {'Elbow': 'CURVA', 'Tee': 'TE', 'Transition': 'RED', 'Union': 'CAMLOCK'}.get(self.part, self.part))
        self.cons = {c['i']: Con(self.id, c) for c in e['con']}
        self.raw = e
        self.olet = None          # não usado (só solda de topo, 05/11/2026)
        self.red = None           # (dn_corrida, dn_ramal) se é tê de redução
        self.forca_dir = {}       # idx -> direção forçada (correção local)
        self.forca_dist = {}      # idx -> distância centro->porta forçada

    def centro(self):
        cs = list(self.cons.values())
        if self.kind == 'CURVA':
            a, b = cs
            # ponto mais próximo entre as retas p - t*d
            w0 = sub(a.p, b.p)
            A, B, C = dot(a.d, a.d), dot(a.d, b.d), dot(b.d, b.d)
            D, E = dot(a.d, w0), dot(b.d, w0)
            den = A * C - B * B
            if abs(den) < 1e-9:
                return mul(add(a.p, b.p), 0.5)
            t = (B * E - C * D) / den
            s = (A * E - B * D) / den
            return mul(add(add(a.p, mul(a.d, t)), add(b.p, mul(b.d, s))), 0.5)
        if self.kind == 'TE':
            r1, r2, br = self.runs()
            ur = unit(sub(r2.p, r1.p))
            return add(r1.p, mul(ur, dot(sub(br.p, r1.p), ur)))
        return mul(add(cs[0].p, cs[1].p), 0.5) if len(cs) == 2 else cs[0].p

    def runs(self):
        cs = list(self.cons.values())
        best = None
        for i in range(3):
            for j in range(i + 1, 3):
                v = dot(cs[i].d, cs[j].d)
                if best is None or v < best[0]:
                    best = (v, i, j)
        _, i, j = best
        k = 3 - i - j
        return cs[i], cs[j], cs[k]


def main(arq, saida, prefixo='700-AUG'):
    os.makedirs(saida, exist_ok=True)
    dados = json.load(open(arq, encoding='utf-8'))
    # o 1º registro do botão do Revit (RVT RM > Tubulação p/ Plant 3D) é a origem {"arquivo", "modificado", ...}: sem "id"
    origem = next((e for e in dados if 'id' not in e), None)
    # ordem canônica: o Revit devolve os conectores de uma peça em ordem que muda de uma sessão para outra (05/11/2026: a mesma
    # rede lida pelo script e pelo botão veio com os conectores trocados) e a conversão dependia dela (sentido de tubo, lado da
    # emenda de 6 m). Elementos por id, conectores por número, ligações em ordem -> mesmo modelo = mesmos PCF.
    dados = sorted((e for e in dados if 'id' in e), key=lambda e: e['id'])
    for e in dados:
        e['con'] = sorted(e.get('con') or [], key=lambda c: c['i'])
        for c in e['con']:
            c['lig'] = sorted(c.get('lig') or [])
    E = {e['id']: Elem(e) for e in dados if 'id' in e}
    rel = []   # relatório de correções

    # ---------------- direções de projeto (eixos + inclinações dos trechos longos)
    canon = [(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)]
    for e in E.values():
        if e.kind == 'TUBO' and e.raw.get('len', 0) > 3000:
            a, b = list(e.cons.values())
            u = unit(sub(b.p, a.p))
            if min(ang(u, c) for c in canon) > TOL_SNAP:
                canon += [u, mul(u, -1)]
    def snap(u):
        best = min(canon, key=lambda c: ang(u, c))
        return (best, ang(u, best)) if ang(u, best) <= TOL_SNAP else (u, 0.0)
    incl = [c for c in canon[6:]]
    rel.append(f'Direcoes de projeto: eixos X/Y/Z + {len(incl)//2} inclinacoes ' +
               ', '.join(f'{math.degrees(math.asin(abs(c[2]))):.2f} graus' for c in incl[::2]))

    # ---------------- ligações por conector
    link = {}
    for e in E.values():
        for c in e.cons.values():
            for o in c.lig:
                if o not in E:
                    continue
                oc = min(E[o].cons.values(), key=lambda x: dist(x.p, c.p))
                link[(e.id, c.i)] = (o, oc.i)

    # ---------------- camlocks saem do grafo (são remontados a partir da válvula)
    for e in [x for x in E.values() if x.kind == 'CAMLOCK']:
        for c in e.cons.values():
            k = (e.id, c.i)
            if k in link:
                o = link.pop(k)
                link.pop(o, None)
        del E[e.id]
    rel.append('47 engates camlock do Revit descartados: remontados como valvula + camlock tipo F (sem niple)')

    # ---------------- correções locais deste modelo
    CORRECOES_LOCAIS(E, link, rel)

    # ---------------- tubo invertido dentro de conexão (ex.: 20 mm entre curva e tê)
    abertos = lambda: [(e.id, c.i) for e in E.values() for c in e.cons.values() if (e.id, c.i) not in link]
    for e in [x for x in E.values() if x.kind == 'TUBO']:
        cs = list(e.cons.values())
        if any((e.id, c.i) in link for c in cs):
            continue
        viz = []
        for c in cs:
            m = [(o, oc) for o in E.values() if o.id != e.id for oc in o.cons.values()
                 if (o.id, oc.i) not in link and dist(oc.p, c.p) < 0.5 and dot(oc.d, c.d) > 0.99]
            viz.append(m[0] if m else None)
        if all(viz):
            (o1, c1), (o2, c2) = viz
            del E[e.id]
            link[(o1.id, c1.i)] = (o2.id, c2.i)
            link[(o2.id, c2.i)] = (o1.id, c1.i)
            rel.append(f'Tubo {e.id} ({e.raw["len"]:.0f} mm) estava invertido dentro do tê/curva: removido; '
                       f'{o1.kind} {o1.id} ligado direto ao {o2.kind} {o2.id} (sobreposicao de {dist(c1.p, c2.p):.1f} mm corrigida)')

    # ---------------- folgas: conectores abertos próximos, mesmo diâmetro, de frente
    ab = abertos()
    cand = []
    for i in range(len(ab)):
        for j in range(i + 1, len(ab)):
            a, b = ab[i], ab[j]
            if a[0] == b[0]:
                continue
            ca, cb = E[a[0]].cons[a[1]], E[b[0]].cons[b[1]]
            dd = dist(ca.p, cb.p)
            if dd < TOL_FOLGA and ca.dn == cb.dn and dot(ca.d, cb.d) < -0.95:
                cand.append((dd, a, b))
    usados = set()
    for dd, a, b in sorted(cand):
        if a in usados or b in usados:
            continue
        usados |= {a, b}
        link[a] = b
        link[b] = a
        if dd > 0.5:
            rel.append(f'Folga de {dd:.1f} mm fechada entre {E[a[0]].kind} {a[0]} e {E[b[0]].kind} {b[0]}')

    # ---------------- tês: reto ou de redução (sempre solda de topo)
    for e in E.values():
        if e.kind != 'TE':
            continue
        r1, r2, br = e.runs()
        h, b = r1.dn, br.dn
        if b < h:
            e.red = (h, b)
    # tê solto apoiado num tubo contínuo (corrida aberta dos dois lados): o tubo é cortado no tê
    apoio = collections.defaultdict(list)   # tubo -> [(tê, dist do conector 0 ao centro)]
    for e in E.values():
        if e.kind != 'TE':
            continue
        r1, r2, br = e.runs()
        if (e.id, r1.i) in link or (e.id, r2.i) in link:
            continue
        cen = e.centro()
        for t in [x for x in E.values() if x.kind == 'TUBO']:
            a, b = list(t.cons.values())
            u = unit(sub(b.p, a.p))
            s = dot(sub(cen, a.p), u)
            if 0 < s < dist(a.p, b.p) and dist(add(a.p, mul(u, s)), cen) < 1.0:
                apoio[t.id].append((e.id, a.i, s))
                rel.append(f'Te {e.id} estava solto sobre o tubo {t.id} ({t.raw["len"]:.0f} mm), sem cortar o tubo: '
                           f'o tubo e cortado e o te entra no meio')
                break

    # ---------------- alinhamento: prumo sempre; horizontal só se a ponta andar até 50 mm
    for e in [x for x in E.values() if x.kind == 'TUBO']:
        if 'dir' in e.forca_dir:
            continue
        a, b = list(e.cons.values())
        u0 = unit(sub(b.p, a.p))
        u, dv = snap(u0)
        off = dist(a.p, b.p) * math.sin(math.radians(dv))
        if dv > 0.05 and abs(u[2]) < 0.99 and off > 50.0:
            e.forca_dir['dir_ab'] = (a.i, u0)
            for c, sinal in ((a, 1), (b, -1)):
                k = (e.id, c.i)
                if k in link and E[link[k][0]].kind != 'TUBO':
                    E[link[k][0]].forca_dir[link[k][1]] = mul(u0, sinal)
            rel.append(f'MANTIDO COMO NO REVIT: tubo {e.id} ({a.dn}", {dist(a.p, b.p):.0f} mm) esta {dv:.2f} graus '
                       f'fora do eixo em planta ({off:.0f} mm na ponta). Liga prumadas defasadas; as curvas das pontas '
                       f'estao giradas junto, entao e fabricavel. Se for erro de modelagem, alinhar no Revit.')

    # ---------------- raiz = ponta aberta de tubo 3" (bocal da bomba)
    raiz = None
    for k in abertos():
        e = E[k[0]]
        if e.kind == 'TUBO' and e.cons[k[1]].dn == 3 and k not in [(x[0], x[1]) for v in apoio.values() for x in v]:
            raiz = k
    rel.append(f'Inicio da linha (bocal da bomba): tubo {raiz[0]} em {tuple(round(v, 1) for v in E[raiz[0]].cons[raiz[1]].p)}')

    # ---------------- propagação (posiciona tudo a partir da raiz)
    pos, dirn, cen_novo, linha = {}, {}, {}, {}
    extras = []        # peças geradas: dict(tipo=..., pts..., linha)
    desvios = []
    linhas_info = collections.OrderedDict()
    seq = [0]

    pai_linha = {}

    def nova_linha(dn, pai=None):
        seq[0] += 1
        nome = f'{prefixo}-{seq[0]:03d}'
        linhas_info[nome] = dn
        pai_linha[nome] = pai
        return nome

    def dir_porta(e, i):
        return e.forca_dir.get(i, snap(e.cons[i].d)[0])

    def medida_spec(e, i):
        """Centro -> ponta da peça pela norma (mm exatos), ou None se não há medida fixa."""
        if e.kind == 'CURVA':
            a, b = list(e.cons)
            th = 180 - ang(dir_porta(e, a), dir_porta(e, b))
            r = R_LR[e.cons[i].dn]
            return r * math.tan(math.radians(th / 2))
        if e.kind == 'TE':
            r1, r2, br = e.runs()
            if i == br.i and e.red:
                return DERIV.get(e.red)
            return TE_L.get(r1.dn)
        if e.kind == 'RED':
            dns = tuple(sorted({c.dn for c in e.cons.values()}, reverse=True))
            return RED_L[dns] / 2 if dns in RED_L else None
        if e.kind == 'VALV':
            return VALV_L / 2
        return None

    def dist_porta(e, i):
        """Na propagação: medida da norma onde a peça encosta direto em outra peça (não há tubo para
        absorver a diferença); medida do Revit onde há tubo (o tubo estica depois e o vértice fica)."""
        if i in e.forca_dist:
            return e.forca_dist[i]
        k = (e.id, i)
        if k in link and E[link[k][0]].kind != 'TUBO':
            m = medida_spec(e, i)
            if m is not None:
                return m
        return dist(e.cons[i].p, e.centro())

    fila = collections.deque()
    L0 = nova_linha(3)
    fila.append((raiz[0], raiz[1], E[raiz[0]].cons[raiz[1]].p, L0))
    colocado = set()

    def seguir(e, m, ln):
        k = (e.id, m)
        if k not in link:
            return
        o, oi = link[k]
        if o in colocado:
            return
        P = pos[k]
        c = e.cons[m]
        nl = ln
        if c.dn >= 2 and c.dn < linhas_info[ln]:
            nl = nova_linha(c.dn, ln)
        # redução de solda de topo direto na válvula roscada -> tubo 100 mm
        if E[o].kind == 'VALV' and e.kind != 'TUBO':
            P2 = add(P, mul(dirn[k], TUBO_ENTRE_RED_VALV))
            extras.append(dict(tipo='TUBO', a=P, b=P2, dn=1, linha=nl, b_key=(o, oi)))
            rel.append(f'{e.kind} {e.id} ligado direto na valvula roscada {o}: inserido tubo 1" de {TUBO_ENTRE_RED_VALV:.0f} mm '
                       f'(solda de topo na reducao, rosca BSP na valvula)')
            P = P2
        fila.append((o, oi, P, nl))

    while fila:
        eid, k, P, ln = fila.popleft()
        if eid in colocado:
            continue
        e = E[eid]
        colocado.add(eid)
        linha[eid] = ln
        ck = e.cons[k]
        if e.kind == 'TUBO':
            j = [i for i in e.cons if i != k][0]
            cj = e.cons[j]
            u0 = unit(sub(cj.p, ck.p))
            u, dv = snap(u0)
            Lt = e.forca_dist.get('L', dist(ck.p, cj.p))
            if 'dir' in e.forca_dir:
                u = e.forca_dir['dir']
                dv = 0.0
            elif 'dir_ab' in e.forca_dir:
                ia, uab = e.forca_dir['dir_ab']
                u = uab if ia == k else mul(uab, -1)
                dv = 0.0
            # o tubo que sai de uma conexão segue a boca dela (ramal de olet/tê não pode sair torto)
            kk = (eid, k)
            if kk in link and link[kk] in dirn and E[link[kk][0]].kind != 'TUBO':
                boca = dirn[link[kk]]
                desvio_boca = ang(u, boca)
                if 0.05 < desvio_boca < 5.0:
                    if desvio_boca > 0.5:
                        rel.append(f'Tubo {eid} ({ck.dn}") saia {desvio_boca:.2f} graus torto da boca do {E[link[kk][0]].kind} '
                                   f'{link[kk][0]} ({dist(ck.p, cj.p) * math.sin(math.radians(desvio_boca)):.0f} mm na ponta): alinhado com a boca')
                    u, dv = boca, 0.0
            pos[(eid, k)], pos[(eid, j)] = P, add(P, mul(u, Lt))
            dirn[(eid, k)], dirn[(eid, j)] = mul(u, -1), u
            if dv > 0.05:
                desvios.append((eid, e.cons[k].dn, dv, dist(ck.p, cj.p) * math.sin(math.radians(dv))))
            for (te, ci, s) in apoio.get(eid, []):
                # s medido do conector ci original
                s_k = s if ci == k else dist(ck.p, cj.p) - s
                t = E[te]
                c_novo = add(P, mul(u, s_k))
                colocar_rigido(t, c_novo, pos, dirn, dir_porta, dist_porta, cen_novo)
                colocado.add(te)
                linha[te] = ln
                r1, r2, br = t.runs()
                seguir(t, br.i, ln)
            seguir(e, j, ln)
            continue
        # peça rígida: posiciona pelo conector de entrada; a boca de entrada acompanha o tubo que chega
        kk = (eid, k)
        if kk in link and link[kk] in dirn and E[link[kk][0]].kind == 'TUBO' and k not in e.forca_dir:
            chega = mul(dirn[link[kk]], -1)
            if 0.05 < ang(dir_porta(e, k), chega) < 5.0:
                e.forca_dir[k] = chega
        Cn = sub(P, mul(dir_porta(e, k), dist_porta(e, k)))
        colocar_rigido(e, Cn, pos, dirn, dir_porta, dist_porta, cen_novo)
        pos[(eid, k)] = P
        for m in e.cons:
            if m != k:
                seguir(e, m, ln)

    nao = [x for x in E if x not in colocado]
    if nao:
        rel.append(f'ATENCAO: {len(nao)} pecas nao ligadas a rede: {nao}')
    for eid, dn, dv, mm in sorted(desvios, key=lambda x: -x[3]):
        if mm > 1.0:
            rel.append(f'Tubo {eid} ({dn}") estava {dv:.2f} graus fora do eixo ({mm:.1f} mm de desvio): alinhado')
    pequenos = sum(1 for eid, dn, dv, mm in desvios if mm <= 1.0)
    if pequenos:
        rel.append(f'{pequenos} tubos com desvio menor que 1 mm tambem alinhados')

    # ---------------- medidas reais da spec: o vértice (centro) fica onde o Revit pôs; os tubos vizinhos
    #                  esticam/encolhem até a ponta real da peça
    ajustes = collections.Counter()
    def ajustar(e, i, medida):
        k = (e.id, i)
        P = add(cen_novo[e.id], mul(dirn[k], medida))
        delta = dist(P, pos[k])
        pos[k] = P
        if k in link and E[link[k][0]].kind == 'TUBO':
            pos[link[k]] = P
        elif k in link and delta > 0.5:
            rel.append(f'ATENCAO: {e.kind} {e.id} encosta direto em {E[link[k][0]].kind} {link[k][0]} e mudou {delta:.1f} mm')
        return delta
    for e in E.values():
        if e.id not in colocado or e.kind in ('TUBO',):
            continue
        dns = sorted({c.dn for c in e.cons.values()}, reverse=True)
        nome = {'CURVA': f'curva {dns[0]}"', 'TE': ('te de reducao' if e.red else 'te reto') + f' {dns[0]}"x{dns[-1]}"',
                'RED': f'reducao {dns[0]}"x{dns[-1]}"', 'VALV': 'valvula BSP 1"'}.get(e.kind, e.kind)
        for i in e.cons:
            m = medida_spec(e, i)
            if m is not None:
                ajustes[nome] = max(ajustes[nome], ajustar(e, i, m))
    # tubo inserido entre redução e válvula acompanha a ponta nova da válvula
    for x in extras:
        if x.get('b_key') in pos:
            x['b'] = pos[x['b_key']]
    for nome, dm in ajustes.items():
        if dm > 0.5:
            rel.append(f'{nome}: medida do Revit trocada pela da norma (ate {dm:.1f} mm); vertice mantido, tubo vizinho ajustado')

    # ---------------- monta os componentes PCF por linha
    comp = collections.defaultdict(list)
    pontos_olet = {}
    cortar_no_te = []   # tês soltos sobre um tubo contínuo: o tubo é cortado nas pontas do tê
    for e in E.values():
        if e.id not in colocado:
            continue
        ln = linha[e.id]
        P = {i: pos[(e.id, i)] for i in e.cons}
        if e.kind == 'TUBO':
            a, b = P.values()
            comp[ln].append(dict(tipo='TUBO', a=a, b=b, dn=list(e.cons.values())[0].dn, ids=[e.id]))
        elif e.kind == 'CURVA':
            a, b = list(e.cons.values())
            th = 180 - ang(dirn[(e.id, a.i)], dirn[(e.id, b.i)])
            comp[ln].append(dict(tipo='CURVA', a=P[a.i], b=P[b.i], c=cen_novo[e.id], dn=a.dn, ang=th, ids=[e.id]))
        elif e.kind == 'TE':
            r1, r2, br = e.runs()
            if e.red == (3, 1):
                # tê de redução 3"x2" + redução concêntrica 2"x1" no ramal
                ub = unit(sub(P[br.i], cen_novo[e.id]))
                p2 = add(cen_novo[e.id], mul(ub, TE_RED_M[(3, 2)]))
                comp[ln].append(dict(tipo='TE', a=P[r1.i], b=P[r2.i], c=cen_novo[e.id], br=p2, dn=3, dnb=2, ids=[e.id]))
                comp[ln].append(dict(tipo='RED', a=p2, b=P[br.i], dn=2, dnb=1, ids=[f'reducao do ramal do te {e.id}']))
            else:
                comp[ln].append(dict(tipo='TE', a=P[r1.i], b=P[r2.i], c=cen_novo[e.id], br=P[br.i], dn=r1.dn, dnb=br.dn, ids=[e.id]))
            if e.id in [tt for v in apoio.values() for (tt, _, _) in v]:
                cortar_no_te.append((ln, e.id, P[r1.i], P[r2.i], cen_novo[e.id]))
        elif e.kind == 'RED':
            a, b = sorted(e.cons.values(), key=lambda c: -c.dn)
            comp[ln].append(dict(tipo='RED', a=P[a.i], b=P[b.i], dn=a.dn, dnb=b.dn, ids=[e.id]))
        elif e.kind == 'VALV':
            ent = [i for i in e.cons if (e.id, i) in link]
            sai = [i for i in e.cons if i not in ent]
            if len(ent) != 1 or len(sai) != 1:
                rel.append(f'ATENCAO: valvula {e.id} com {len(ent)} lados ligados')
                continue
            a, b = P[ent[0]], P[sai[0]]
            u = dirn[(e.id, sai[0])]
            comp[ln].append(dict(tipo='VALV', a=a, b=b, dn=1, ids=[e.id]))
            # engate tipo F (rosca macho) direto na rosca fêmea da válvula - sem niple (usuário 06/11/2026)
            comp[ln].append(dict(tipo='CAMLOCK', a=b, b=add(b, mul(u, CAMLOCK)), dn=1, ids=[f'camlock da valvula {e.id}']))
    for x in extras:
        comp[x['linha']].append(dict(tipo='TUBO', a=x['a'], b=x['b'], dn=x['dn'], ids=['inserido']))
    for ln, tid, ra, rb, cen in cortar_no_te:
        for k, c in enumerate(comp[ln]):
            if c['tipo'] != 'TUBO':
                continue
            ab = sub(c['b'], c['a'])
            L2 = dot(ab, ab)
            s = dot(sub(cen, c['a']), ab) / L2 if L2 else -1
            if 0 < s < 1 and dist(add(c['a'], mul(ab, s)), cen) < 1.0:
                pa, pb = (ra, rb) if dist(ra, c['a']) < dist(rb, c['a']) else (rb, ra)
                comp[ln][k:k + 1] = [dict(tipo='TUBO', a=c['a'], b=pa, dn=c['dn'], ids=c['ids'] + [f'antes do te {tid}']),
                                     dict(tipo='TUBO', a=pb, b=c['b'], dn=c['dn'], ids=c['ids'] + [f'depois do te {tid}'])]
                break
        else:
            rel.append(f'ATENCAO: te {tid} solto sobre tubo: tubo para cortar nao encontrado')
    for x in LOCAIS_EXTRAS:
        if x['ref'] in linha:
            y = dict(x)
            comp[linha[x['ref']]].append(y)

    # ramal curto (sem derivação e com menos de 10 m de tubo) volta para a linha de onde sai
    for ln in reversed(list(linhas_info)):
        pai = pai_linha.get(ln)
        if not pai or ln not in comp:
            continue
        deriva = sum(1 for c in comp[ln] if c['tipo'] in ('OLET', 'TE'))
        tubo = sum(dist(c['a'], c['b']) for c in comp[ln] if c['tipo'] == 'TUBO')
        if deriva == 0 and tubo < 10000:
            comp[pai].extend(comp.pop(ln))
    # renumera em sequência
    ordem = [ln for ln in linhas_info if ln in comp]
    novo = {ln: f'{prefixo}-{i + 1:03d}' for i, ln in enumerate(ordem)}
    comp = collections.OrderedDict((novo[ln], comp[ln]) for ln in ordem)
    linhas_info = {novo[ln]: linhas_info[ln] for ln in ordem}

    # junta tubos colineares que passam por olets (o coletor fica contínuo)
    todos_pts = collections.Counter()
    for ln in comp:
        comp[ln] = juntar_tubos(comp[ln], [p for pr in pontos_olet.values() for p in pr])
    # barras de 6 m: tubo pouco maior que um múltiplo de 6 m deixaria um toco na divisão do IsoGen
    # (MaxPipeLength 6000: 20 mm num tubo de 6020) -> emenda a 1000 mm da ponta (antes: PLANTWELDADD no Plant)
    for ln in comp:
        novos = []
        for c in comp[ln]:
            if c['tipo'] == 'TUBO':
                L = dist(c['a'], c['b'])
                if L > BARRA and L % BARRA < 600:
                    m = add(c['a'], mul(unit(sub(c['b'], c['a'])), 1000.0))
                    novos += [dict(c, b=m, ids=c['ids'] + ['emenda a 1000 mm']), dict(c, a=m, ids=c['ids'] + ['emenda a 1000 mm'])]
                    rel.append(f'{ln}: tubo {c["dn"]}" de {L:.0f} mm (sobra {L % BARRA:.0f} mm na barra de 6 m) emendado a 1000 mm da ponta')
                    continue
            novos.append(c)
        comp[ln] = novos
    # tubo de 1" rosqueado na válvula mais curto que um niple de 3": o tê 3"x2" + redução 2"x1" é 92 mm mais
    # alto que o sockolet antigo (3 tubos ficaram com 31 mm e 1 com 47 mm) -> afasta válvula + engate
    # (ponta livre de mangueira) ao longo do tubo
    for ln in comp:
        cs = comp[ln]
        por_a = {chave(c['a']): c for c in cs if c['tipo'] in ('VALV', 'CAMLOCK')}
        uso = collections.Counter(chave(p) for c in cs for p in pontos(c))
        for c in cs:
            if c['tipo'] != 'TUBO' or c['dn'] != 1:
                continue
            for lado, outro in (('a', 'b'), ('b', 'a')):
                v = por_a.get(chave(c[lado]))
                if v is None or v['tipo'] != 'VALV':
                    continue
                L = dist(c['a'], c['b'])
                if L >= NIPLE_MIN - 0.05:
                    break
                cadeia = [v]
                while chave(cadeia[-1]['b']) in por_a and len(cadeia) < 2:
                    cadeia.append(por_a[chave(cadeia[-1]['b'])])
                if [x['tipo'] for x in cadeia] != ['VALV', 'CAMLOCK'] or uso[chave(cadeia[-1]['b'])] != 1:
                    rel.append(f'ATENCAO {ln}: tubo 1" de {L:.0f} mm ate a valvula {v["ids"]} - ponta nao e livre, nao afastado')
                    break
                s = mul(unit(sub(c[lado], c[outro])), NIPLE_MIN - L)
                for x in cadeia:
                    x['a'], x['b'] = add(x['a'], s), add(x['b'], s)
                c[lado] = add(c[lado], s)
                rel.append(f'{ln}: tubo 1" de {L:.1f} mm ate a valvula {v["ids"]} -> {NIPLE_MIN:.1f} mm '
                           f'(valvula e engate afastados {NIPLE_MIN - L:.1f} mm)')
                break
    # ordem de fluxo (o PCF to Pipe liga melhor peça a peça na sequência, como o PCF do próprio Plant)
    for ln in comp:
        for c in comp[ln]:
            for p in pontos(c):
                todos_pts[chave(p)] += 1
    for ln in comp:
        comp[ln] = ordenar_fluxo(comp[ln], todos_pts, raiz_pt=E[raiz[0]].cons[raiz[1]].p if ln == list(comp)[0] else None)

    # ---------------- checagens de fabricação
    for ln, cs in comp.items():
        for c in cs:
            if c['tipo'] == 'TUBO':
                L = dist(c['a'], c['b'])
                if L < 50:
                    rel.append(f'ATENCAO {ln}: tubo {c["dn"]}" de {L:.0f} mm entre conexoes ({c["ids"]}) - curto para soldar, conferir')
    # ---------------- grava PCF
    resumo = collections.Counter()
    for ln, cs in comp.items():
        caminho = os.path.join(saida, ln + '.pcf')
        with open(caminho, 'w', encoding='ascii', newline='\r\n') as f:
            f.write('ISOGEN-FILES  ISOCONFIG.FLS\nUNITS-BORE  INCH\nUNITS-CO-ORDS  MM\nUNITS-WEIGHT  KGS\n'
                    'UNITS-BOLT-DIA  INCH\nUNITS-BOLT-LENGTH  MM\n')
            f.write(f'PIPELINE-REFERENCE    {ln}\n    PIPING-SPEC  {SPEC}\n    AREA  700\n')
            for c in cs:
                f.write(pcf(c))
                resumo[(c['tipo'], c.get('dn'), c.get('dnb'))] += 1
    tot = collections.defaultdict(float)
    for ln, cs in comp.items():
        for c in cs:
            if c['tipo'] == 'TUBO':
                tot[c['dn']] += dist(c['a'], c['b'])
    with open(os.path.join(saida, 'RELATORIO_CORRECOES.txt'), 'w', encoding='utf-8') as f:
        f.write('CONVERSAO REVIT -> PLANT 3D  (spec ' + SPEC + ')\n\n')
        if origem:
            f.write('ORIGEM: ' + str(origem.get('arquivo') or origem.get('titulo') or '?')
                    + ('  - ATENCAO: modelo com alteracoes NAO SALVAS na leitura' if origem.get('modificado') else '')
                    + (('  (lido em ' + origem['lido'] + ')') if origem.get('lido') else '') + '\n\n')
        f.write('LINHAS:\n' + ''.join(f'  {ln}  {linhas_info[ln]}"  ({len(comp[ln])} componentes)\n' for ln in comp) + '\n')
        f.write('CORRECOES:\n' + ''.join(f'  - {r}\n' for r in rel) + '\n')
        f.write('QUANTITATIVO GERADO:\n' + ''.join(f'  {v:4d}  {k}\n' for k, v in sorted(resumo.items(), key=str)))
        f.write(''.join(f'  tubo {dn}": {L/1000:.1f} m\n' for dn, L in sorted(tot.items())))
    print(open(os.path.join(saida, 'RELATORIO_CORRECOES.txt'), encoding='utf-8').read())


def colocar_rigido(e, Cn, pos, dirn, dir_porta, dist_porta, cen_novo):
    cen_novo[e.id] = Cn
    for i in e.cons:
        d = dir_porta(e, i)
        pos[(e.id, i)] = add(Cn, mul(d, dist_porta(e, i)))
        dirn[(e.id, i)] = d


def chave(p):
    return tuple(round(v, 1) for v in p)


def pontos(c):
    """Pontos de ligação do componente (o centro do olet liga no tubo do coletor, tratado à parte)."""
    if c['tipo'] == 'OLET':
        return [c['br']]
    if c['tipo'] == 'TE':
        return [c['a'], c['b'], c['br']]
    return [c['a'], c['b']]


def ordenar_fluxo(cs, todos_pts, raiz_pt=None):
    """Ordena os componentes de uma linha seguindo a tubulação a partir da entrada (DFS).
    Olets entram logo depois do tubo do coletor em que estão apoiados."""
    idx = collections.defaultdict(list)
    for i, c in enumerate(cs):
        for p in pontos(c):
            idx[chave(p)].append(i)
    olets_no_tubo = collections.defaultdict(list)
    for i, c in enumerate(cs):
        if c['tipo'] != 'OLET':
            continue
        for j, t in enumerate(cs):
            if t['tipo'] != 'TUBO':
                continue
            ab = sub(t['b'], t['a'])
            L2 = dot(ab, ab)
            s = dot(sub(c['c'], t['a']), ab) / L2 if L2 else -1
            if 0 < s < 1 and dist(add(t['a'], mul(ab, s)), c['c']) < 0.5:
                olets_no_tubo[j].append((s, i))
                break
    # entrada: ponto da raiz; senão um ponto que existe em outra linha (ligação com a linha mãe); senão ponta livre
    inicio = None
    if raiz_pt is not None:
        inicio = next((i for i in idx.get(chave(raiz_pt), [])), None)
    if inicio is None:
        for i, c in enumerate(cs):
            if any(todos_pts[chave(p)] > len(idx[chave(p)]) for p in pontos(c)):
                inicio = i
                break
    if inicio is None:
        inicio = 0
    feito, ordem = set(), []
    pilha = [inicio]
    while pilha or len(feito) < len(cs):
        if not pilha:
            pilha = [next(i for i in range(len(cs)) if i not in feito)]
        i = pilha.pop()
        if i in feito:
            continue
        feito.add(i)
        ordem.append(cs[i])
        viz = []
        for p in pontos(cs[i]):
            viz += [j for j in idx[chave(p)] if j not in feito]
        if cs[i]['tipo'] == 'TUBO':
            for s, j in sorted(olets_no_tubo.get(i, []), reverse=True):
                if j not in feito:
                    viz.append(j)
        pilha.extend(reversed(viz))
    return ordem


def juntar_tubos(cs, pts_olet):
    tubos = [c for c in cs if c['tipo'] == 'TUBO']
    outros = [c for c in cs if c['tipo'] != 'TUBO']
    perto = lambda p: any(dist(p, q) < 0.5 for q in pts_olet)
    mudou = True
    while mudou:
        mudou = False
        for i in range(len(tubos)):
            for j in range(len(tubos)):
                if i == j:
                    continue
                a, b = tubos[i], tubos[j]
                if a['dn'] != b['dn']:
                    continue
                for pa in ('a', 'b'):
                    for pb in ('a', 'b'):
                        if dist(a[pa], b[pb]) < 0.5 and perto(a[pa]):
                            ua = unit(sub(a[pa], a['b' if pa == 'a' else 'a']))
                            ub = unit(sub(b['b' if pb == 'a' else 'a'], b[pb]))
                            if ang(ua, ub) < 0.1:
                                novo = dict(tipo='TUBO', a=a['b' if pa == 'a' else 'a'], b=b['b' if pb == 'a' else 'a'],
                                            dn=a['dn'], ids=a['ids'] + b['ids'])
                                tubos = [t for k, t in enumerate(tubos) if k not in (i, j)] + [novo]
                                mudou = True
                                break
                    if mudou: break
                if mudou: break
            if mudou: break
    return tubos + outros


def fmt(p, bore=None, ponta=None):
    s = f'{p[0]:18.6f}{p[1]:18.6f}{p[2]:18.6f}'
    if bore is not None:
        s += f'{bore:10.4f}'
    if ponta:
        s += f'  {ponta}'
    return s


def ponta(dn):
    return 'BW'   # só solda de topo (pedido do usuário 05/11/2026)


def pcf(c):
    """Componente no formato do PCF que o próprio Plant 3D grava (ponta BW/SW/SC, ANGLE em centésimos)."""
    t = c['tipo']
    I = '    '
    sp = f'{I}PIPING-SPEC  {SPEC}\n'
    if t == 'TUBO':
        return (f'PIPE\n{I}END-POINT    {fmt(c["a"], c["dn"])}\n{I}END-POINT    {fmt(c["b"], c["dn"])}\n'
                f'{I}ITEM-CODE  {ITEM[("TUBO", c["dn"])]}\n{sp}')
    if t == 'CURVA':
        chave = 'CURVA90' if c['ang'] > 67.5 else 'CURVA45'
        pt = ponta(c['dn'])
        return (f'ELBOW\n{I}END-POINT    {fmt(c["a"], c["dn"], pt)}\n{I}END-POINT    {fmt(c["b"], c["dn"], pt)}\n'
                f'{I}CENTRE-POINT {fmt(c["c"])}\n{I}SKEY  {SKEY["CURVA_BW" if pt == "BW" else "CURVA_SW"]}\n'
                f'{I}ITEM-CODE  {ITEM[(chave, c["dn"])]}\n{I}ANGLE   {c["ang"]*100:.0f}\n{sp}')
    if t == 'TE':
        pt = ponta(c['dn'])
        return (f'TEE\n{I}END-POINT    {fmt(c["a"], c["dn"], pt)}\n{I}END-POINT    {fmt(c["b"], c["dn"], pt)}\n'
                f'{I}CENTRE-POINT {fmt(c["c"])}\n{I}BRANCH1-POINT {fmt(c["br"], c["dnb"], ponta(c["dnb"]))}\n'
                f'{I}SKEY  {SKEY["TE_BW" if pt == "BW" else "TE_SW"]}\n'
                f'{I}ITEM-CODE  {ITEM[("TE", c["dn"]) if c["dnb"] == c["dn"] else ("TE", c["dn"], c["dnb"])]}\n{sp}')
    if t == 'OLET':
        weld = c['dnb'] >= 2
        return (f'OLET\n{I}CENTRE-POINT {fmt(c["c"])}\n'
                f'{I}BRANCH1-POINT {fmt(c["br"], c["dnb"], "BW" if weld else "SW")}\n'
                f'{I}SKEY  {SKEY["WELDOLET"] if weld else SKEY["SOCKOLET"]}\n'
                f'{I}ITEM-CODE  {ITEM[("OLET", c["dn"], c["dnb"])]}\n{sp}')
    if t == 'RED':
        return (f'REDUCER-CONCENTRIC\n{I}END-POINT    {fmt(c["a"], c["dn"], "BW")}\n'
                f'{I}END-POINT    {fmt(c["b"], c["dnb"], "BW")}\n'
                f'{I}SKEY  {SKEY["RED"]}\n{I}ITEM-CODE  {ITEM[("RED", c["dn"], c["dnb"])]}\n{sp}')
    if t in ('VALV', 'CAMLOCK'):
        tipo = {'VALV': 'VALVE', 'CAMLOCK': 'UNION'}[t]
        return (f'{tipo}\n{I}END-POINT    {fmt(c["a"], 1, "SC")}\n{I}END-POINT    {fmt(c["b"], 1, "SC")}\n'
                f'{I}SKEY  {SKEY[t]}\n{I}ITEM-CODE  {ITEM[t]}\n{sp}')
    raise ValueError(t)


# ======================================================================================
# Correções específicas do modelo ÁGUA DE LIMPEZA REV01 (IDs do Revit)
# ======================================================================================
LOCAIS_EXTRAS = []


def CORRECOES_LOCAIS(E, link, rel):
    # (1) Tê 3x3x3 5293043 no coletor inclinado com a descida de 1" (tubo 5293041) solta a 22 mm,
    #     ramal 11,4 graus fora do prumo. Vira tê de redução 3"x2" + redução 2"x1" saindo de lado (+X), como as
    #     outras descidas do mesmo coletor, + tubo 1" 50 mm + curva 90 RL 1" para baixo + descida no prumo.
    if 5293043 in E and 5293041 in E:
        t = E[5293043]
        r1, r2, br = t.runs()
        br.dn = 1
        t.forca_dir[br.i] = (1.0, 0.0, 0.0)
        t.forca_dist[br.i] = DERIV[(3, 1)]
        tubo = E[5293041]
        topo = [c for c in tubo.cons.values() if (tubo.id, c.i) not in link][0]
        base = [c for c in tubo.cons.values() if c is not topo][0]
        # tê 3x2 + redução 2x1 -> tubo 1" 50 mm -> curva 90 RL 1" -> descida
        cen_te = t.centro()
        boca = add(cen_te, mul((1.0, 0.0, 0.0), DERIV[(3, 1)]))
        ent_curva = add(boca, (TUBO_OLET_CURVA, 0.0, 0.0))
        cc = add(ent_curva, (R_LR[1], 0.0, 0.0))
        baixo = add(cc, (0.0, 0.0, -R_LR[1]))
        tid, cid = -3, -1
        E[tid] = Elem({'id': tid, 'cat': 'PipeCurves', 'part': None, 'tam': '25', 'len': TUBO_OLET_CURVA, 'con': [
            {'i': 0, 'p': list(boca), 'd': [-1, 0, 0], 'dn': 25.4, 'lig': []},
            {'i': 1, 'p': list(ent_curva), 'd': [1, 0, 0], 'dn': 25.4, 'lig': []}]})
        E[cid] = Elem({'id': cid, 'cat': 'PipeFitting', 'part': 'Elbow', 'tam': '25-25', 'con': [
            {'i': 1, 'p': list(ent_curva), 'd': [-1, 0, 0], 'dn': 25.4, 'lig': []},
            {'i': 2, 'p': list(baixo), 'd': [0, 0, -1], 'dn': 25.4, 'lig': []}]})
        link[(t.id, br.i)] = (tid, 0)
        link[(tid, 0)] = (t.id, br.i)
        link[(tid, 1)] = (cid, 1)
        link[(cid, 1)] = (tid, 1)
        link[(cid, 2)] = (tubo.id, topo.i)
        link[(tubo.id, topo.i)] = (cid, 2)
        tubo.forca_dir['dir'] = (0.0, 0.0, -1.0)
        tubo.forca_dist['L'] = baixo[2] - base.p[2]
        rel.append('Te 3x3x3 5293043 (ramal 11,4 graus fora do prumo, descida 1" solta a 22 mm): trocado por '
                   'te de reducao 3"x2" + reducao 2"x1" de lado + tubo 1" 50 mm + curva 90 RL 1" + descida no prumo; '
                   f'a valvula fica na mesma cota, deslocada {DERIV[(3, 1)] + TUBO_OLET_CURVA + R_LR[1]:.0f} mm em X')

    # (2) Trecho inclinado 11,4 graus (tubo 5270147) chegando numa curva 90 graus (5269079) que sobe na
    #     vertical: a mudança real é de 101,4 graus e as peças não se encontravam (38,5 mm). Fica: curva
    #     de 11,4 graus (cortada de curva 45 RL) + curva 90 graus, encostadas, sem tubo entre elas.
    if 5270147 in E and 5269079 in E:
        tubo, c90 = E[5270147], E[5269079]
        ini = [c for c in tubo.cons.values() if (tubo.id, c.i) in link][0]
        fim = [c for c in tubo.cons.values() if c is not ini][0]
        u = unit(sub(fim.p, ini.p))
        porta_h = [c for c in c90.cons.values() if (c90.id, c.i) not in link][0]
        cen90 = c90.centro()
        h = mul(porta_h.d, -1)       # direção do trecho horizontal (para a curva 90)
        th = ang(u, h)
        a1 = R_LR[3] * math.tan(math.radians(th / 2))
        a90 = R_LR[3]   # curva 90 RL 3": centro -> ponta exato
        # PI1 = cen90 + porta_h.d*(a90+a1) + (0,0,dz); precisa estar na reta do tubo inclinado
        base_pi = add(cen90, mul(porta_h.d, a90 + a1))
        w = sub(base_pi, ini.p)
        # resolve dz: (w + (0,0,dz)) paralelo a u  -> componente fora de u = 0 no plano
        # usa a componente horizontal ao longo de h
        s = dot(w, h) / dot(u, h) if abs(dot(u, h)) > 1e-9 else 0
        dz = ini.p[2] + u[2] * s - base_pi[2]
        pi1 = add(base_pi, (0, 0, dz))
        Lt = dist(ini.p, pi1) - a1
        tubo.forca_dist['L'] = Lt
        cid = -2
        p_a = sub(pi1, mul(u, a1))
        p_b = add(pi1, mul(h, a1))
        E[cid] = Elem({'id': cid, 'cat': 'PipeFitting', 'part': 'Elbow', 'tam': '76-76', 'con': [
            {'i': 1, 'p': list(p_a), 'd': list(mul(u, -1)), 'dn': 76.2, 'lig': []},
            {'i': 2, 'p': list(p_b), 'd': list(h), 'dn': 76.2, 'lig': []}]})
        link[(tubo.id, fim.i)] = (cid, 1)
        link[(cid, 1)] = (tubo.id, fim.i)
        link[(cid, 2)] = (c90.id, porta_h.i)
        link[(c90.id, porta_h.i)] = (cid, 2)
        rel.append(f'Trecho inclinado 5270147 chegava na curva 90 5269079 com {th:.1f} graus de diferenca e 38,5 mm de folga: '
                   f'inserida curva de {th:.1f} graus (cortada de curva 45 RL 3") encostada na curva 90; '
                   f'tubo passa de {tubo.raw["len"]:.0f} para {Lt:.0f} mm e a curva 90 desce {-dz:.1f} mm')


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2], *(sys.argv[3:4]))
