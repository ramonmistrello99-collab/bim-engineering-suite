# -*- coding: utf-8 -*-
"""
Cortes e elevações de tubulação (folhas A1) gerados dos PCFs das linhas.

Os cortes saem sozinhos do modelo:
  - cada trecho horizontal reto >= 1,5 m pertence a um corredor: N-S (visto olhando para LESTE, norte à esquerda,
    como na planta) ou L-O (visto olhando para o NORTE); trechos paralelos próximos (até 1,5 m) se juntam;
  - todo tubo vertical (subida/descida) e todo tubo inclinado tem de aparecer em algum corte: escolha gulosa dos
    corredores que cobrem mais tubos verticais/inclinados (os horizontais já estão na planta com a EL);
  - cada corte mostra só o que está dentro da faixa de profundidade do corredor (indicada na planta-chave e na planta).
Desenho (linha simples, espessura pelo diâmetro, como na planta e no isométrico geral):
  tubos, válvulas, pontos de uso; tubo perpendicular ao plano = círculo (com "P/ LESTE"... quando sai da faixa);
  linha-DN e EL nos trechos; EL nas pontas de subidas/descidas; régua de elevação à esquerda e de coordenadas embaixo;
  título "CORTE A-A", escala e sentido; planta-chave com todos os cortes; notas e legenda.
Folhas: as vistas são arrumadas em prateleiras (maior escala que couber: 1:100, 1:200 ou 1:250).

Uso: python cortes_elevacoes.py <base> --pcf <arq.pcf>... [--spec PAG-AU150] [--planta PRJ0001-700-TUB-PL-001]
Saída: <base>.F1.lsp, <base>.F2.lsp... (espaço do modelo, mm de papel A1) e <base>.cortes.json (cortes p/ a planta).
"""
import argparse
import json
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from planta_anotacoes import ler_pcf, pol, Saida, caixa_texto, larg_texto, seg_cruza_caixa, lisp_str  # noqa: E402
from iso_geral import trechos_3d, cruza, seg_sobre, LARG_DN, tem_camlock, ponta_livre_valvula, legenda_dns  # noqa: E402
from pag_projeto import faixa  # noqa: E402

LETRAS = 'ABCDEFGHJKLMNPRSTUVWXYZ'          # sem I, O, Q
AREA = (25.0, 118.0, 815.0, 517.0)           # região das vistas na folha A1 (acima do carimbo)
ESCALAS = (100, 200, 250)
# direções de procura do texto de chamada: diagonais primeiro, depois o resto a cada 15°
ANGULOS = (45, 135, -45, -135, 90, -90, 20, 160, -20, -160) + tuple(g for g in range(-165, 181, 15) if g not in (45, 135, -45, -135, 90, -90))
SENTIDO = {'E': 'OLHANDO PARA LESTE', 'N': 'OLHANDO PARA O NORTE'}


# ----------------------------------------------------------------------------------------------- geometria
def pecas(linhas):
    """Segmentos de desenho (tubo e conexões), pontos de uso e válvulas."""
    segs, pus, valvs = [], [], []
    camlock = tem_camlock(linhas)
    for n, comps in linhas.items():
        for c in comps:
            if c['cont'] or not c['ep'] or c['tipo'] in ('END-POSITION-NULL', 'END-CONNECTION-PIPELINE', 'END-POSITION-OPEN', 'WELD'):
                continue
            dn = max([e[3] for e in c['ep']] + [0.0])
            centro = [e for e in c['ep'] if e[4] == 'CENTRE-POINT']
            pontas = [e for e in c['ep'] if e[4] in ('END-POINT', 'BRANCH1-POINT')]
            if centro:
                for e in pontas:
                    segs.append((tuple(e[:3]), tuple(centro[0][:3]), e[3] or dn, n))
            elif len(pontas) >= 2:
                segs.append((tuple(pontas[0][:3]), tuple(pontas[1][:3]), dn, n))
            if c['item'].startswith('PAG-CAMLOCK') and pontas:
                pus.append((tuple(pontas[-1][:3]), n))
            elif not camlock and (pl := ponta_livre_valvula(c, comps)) is not None:
                pus.append((tuple(pl[:3]), n))       # rede roscada: válvula na ponta livre (06/11/2026)
            if c['tipo'] == 'VALVE' and len(pontas) >= 2:
                valvs.append((tuple(pontas[0][:3]), tuple(pontas[1][:3]), n))
    return segs, pus, valvs


class Corredor:
    def __init__(self, ori, runs):
        self.ori = ori                       # 'E': trechos N-S (chave = X, extensão em Y); 'N': trechos L-O (chave = Y)
        self.runs = runs
        self.k0 = min(r[1] for r in runs)
        self.k1 = max(r[1] for r in runs)
        self.r0 = min(r[2] for r in runs)
        self.r1 = max(r[3] for r in runs)
        self.comp = sum(r[3] - r[2] for r in runs)

    def cobre(self, f, folga_k=500.0, folga_r=1500.0):
        tipo, p1, p2 = f[0], f[1], f[2]
        if tipo == 'V':
            k, r = (p1[0], p1[1]) if self.ori == 'E' else (p1[1], p1[0])
            return self.k0 - folga_k <= k <= self.k1 + folga_k and self.r0 - folga_r <= r <= self.r1 + folga_r
        # inclinado: no plano do corredor e com sobreposição de extensão
        if self.ori == 'E' and abs(p1[0] - p2[0]) < 2:
            k, a, b = p1[0], min(p1[1], p2[1]), max(p1[1], p2[1])
        elif self.ori == 'N' and abs(p1[1] - p2[1]) < 2:
            k, a, b = p1[1], min(p1[0], p2[0]), max(p1[0], p2[0])
        else:
            return False
        return self.k0 - folga_k <= k <= self.k1 + folga_k and a <= self.r1 + folga_r and b >= self.r0 - folga_r


def corredores(linhas):
    runs, feats = [], []
    for n, comps in linhas.items():
        for p1, p2, L, dn in trechos_3d(comps):
            dx, dy, dz = (p2[k] - p1[k] for k in range(3))
            hz = math.hypot(dx, dy)
            if hz < 2:
                if abs(dz) >= 300:
                    feats.append(('V', p1, p2, n, dn))
                continue
            if abs(dz) > 2:
                feats.append(('I', p1, p2, n, dn))
            if abs(dx) < 2 and abs(dy) >= 1500:
                runs.append(('E', p1[0], min(p1[1], p2[1]), max(p1[1], p2[1]), n, dn))
            elif abs(dy) < 2 and abs(dx) >= 1500:
                runs.append(('N', p1[1], min(p1[0], p2[0]), max(p1[0], p2[0]), n, dn))
    # agrupamento (união) de trechos paralelos próximos
    pai = list(range(len(runs)))

    def raiz(i):
        while pai[i] != i:
            pai[i] = pai[pai[i]]
            i = pai[i]
        return i
    for i in range(len(runs)):
        for j in range(i + 1, len(runs)):
            a, b = runs[i], runs[j]
            if a[0] == b[0] and abs(a[1] - b[1]) <= 1500 and max(a[2], b[2]) - min(a[3], b[3]) <= 6000:
                pai[raiz(i)] = raiz(j)
    grupos = {}
    for i, r in enumerate(runs):
        grupos.setdefault(raiz(i), []).append(r)
    cands = [Corredor(rs[0][0], rs) for rs in grupos.values()]
    # escolha gulosa: cobrir todos os verticais/inclinados
    falta = set(range(len(feats)))
    escolhidos = []
    while falta:
        melhor, mcob = None, set()
        for c in cands:
            if c in escolhidos:
                continue
            cob = {i for i in falta if c.cobre(feats[i])}
            if len(cob) > len(mcob) or (cob and len(cob) == len(mcob) and c.comp > melhor.comp):
                melhor, mcob = c, cob
        if not melhor:
            break
        escolhidos.append(melhor)
        falta -= mcob
    # o que sobrou (vertical isolado): corredor local olhando para leste
    for i in sorted(falta):
        f = feats[i]
        p = f[1]
        escolhidos.append(Corredor('E', [('E', p[0], p[1] - 2500, p[1] + 2500, f[3], f[4])]))
    return escolhidos, feats


# ----------------------------------------------------------------------------------------------- vista
class Vista:
    def __init__(self, cor):
        self.ori = cor.ori
        self.cor = cor
        self.d0, self.d1 = cor.k0 - 500, cor.k1 + 500
        r0, r1 = cor.r0 - 1500, cor.r1 + 1500
        self.h0, self.h1 = (-r1, -r0) if self.ori == 'E' else (r0, r1)
        self.letra = '?'
        self.esc = 100
        self.folha = 0

    def u(self, p):
        return -p[1] if self.ori == 'E' else p[0]

    def d(self, p):
        return p[0] if self.ori == 'E' else p[1]

    def recorta(self, p, q):
        """Recorte do segmento 3D na caixa (faixa de profundidade x extensão); devolve (p', q') ou None."""
        t0, t1 = 0.0, 1.0
        for f, lo, hi in ((self.d, self.d0, self.d1), (self.u, self.h0, self.h1)):
            a, b = f(p), f(q)
            if abs(b - a) < 1e-9:
                if a < lo or a > hi:
                    return None
                continue
            ta, tb = (lo - a) / (b - a), (hi - a) / (b - a)
            if ta > tb:
                ta, tb = tb, ta
            t0, t1 = max(t0, ta), min(t1, tb)
            if t0 > t1:
                return None
        pt = lambda t: tuple(p[k] + (q[k] - p[k]) * t for k in range(3))
        return pt(t0), pt(t1)

    def conteudo(self, segs, pus, valvs):
        self.segs = []
        for p, q, dn, n in segs:
            r = self.recorta(p, q)
            if r:
                self.segs.append((r[0], r[1], dn, n, (p, q)))
        dentro = lambda p: self.d0 <= self.d(p) <= self.d1 and self.h0 <= self.u(p) <= self.h1
        self.pus = [(p, n) for p, n in pus if dentro(p)]
        self.valvs = [(p, q, n) for p, q, n in valvs if dentro(p) and dentro(q)]
        zs = [s[0][2] for s in self.segs] + [s[1][2] for s in self.segs]
        self.z0 = math.floor((min(zs) - 700) / 1000) * 1000
        self.z1 = math.ceil((max(zs) + 700) / 1000) * 1000

    def tamanho(self, esc):
        W = (self.h1 - self.h0) / esc
        H = (self.z1 - self.z0) / esc
        # régua de EL (28) + folga; régua de coordenadas + título (30) + topo (10); mínimo para os rótulos caberem
        return max(W + 34, 125.0), max(H + 40, 75.0)


# ----------------------------------------------------------------------------------------------- anotação
class Folha:
    def __init__(self, num):
        self.S = Saida('Model')
        self.segs, self.cx, self.lideres = [], [], []
        self.proib = []     # blocos das outras vistas da folha: os textos desta vista não entram neles
        self.num = num

    def livre(self, *bxs):
        for b in bxs:
            if any(a[0] < b[2] and b[0] < a[2] and a[1] < b[3] and b[1] < a[3] for a in self.cx + self.proib):
                return False
            if any(seg_cruza_caixa(p, q, b) for p, q in self.segs):
                return False
        return True

    def cham_ok(self, cham, estrito):
        p0 = cham[0]
        for i in range(len(cham) - 1):
            for b in self.cx:
                if i == 0 and b[0] <= p0[0] <= b[2] and b[1] <= p0[1] <= b[3]:
                    continue
                if seg_cruza_caixa(cham[i], cham[i + 1], b):
                    return False
        for s in self.segs:
            for i in range(len(cham) - 1):
                t = cruza(cham[i], cham[i + 1], s[0], s[1])
                if t is None or (i == 0 and t < 0.02):
                    continue
                if estrito or s in self.lideres:
                    return False
        return True

    def rotulo_no_tubo(self, a1, a2, textos1, t2, limites, h1=2.5, h2=2.2):
        Lp = math.dist(a1, a2)
        ang = math.degrees(math.atan2(a2[1] - a1[1], a2[0] - a1[0]))
        if ang > 90.001 or ang <= -90:
            ang += 180 if ang <= -90 else -180
        nx, ny = -math.sin(math.radians(ang)), math.cos(math.radians(ang))
        for t1 in textos1:
            w = max(larg_texto(t1, h1), larg_texto(t2, h2) if t2 else 0)
            if w + 2 > Lp:
                continue
            for frac in (0.5, 0.35, 0.65, 0.25, 0.75, 0.15, 0.85):
                if Lp * frac < w / 2 + 1 or Lp * (1 - frac) < w / 2 + 1:
                    continue
                px, py = a1[0] + (a2[0] - a1[0]) * frac, a1[1] + (a2[1] - a1[1]) * frac
                for lado in (1, -1):
                    q1 = (px + lado * nx * 1.2, py + lado * ny * 1.2, 'BC' if lado > 0 else 'TC')
                    bxs = [caixa_texto(q1[0], q1[1], t1, h1, ang, q1[2], 0.3)]
                    if t2:
                        q2 = (px - lado * nx * 1.2, py - lado * ny * 1.2, 'TC' if lado > 0 else 'BC')
                        bxs.append(caixa_texto(q2[0], q2[1], t2, h2, ang, q2[2], 0.3))
                    if not all(dentro_caixa(b, limites) for b in bxs):
                        continue
                    segs = self.segs
                    self.segs = [s for s in segs if not seg_sobre(s, a1, a2)]
                    livre = self.livre(*bxs)
                    self.segs = segs
                    if livre:
                        self.S.texto(q1[0], q1[1], t1, h1, ang, q1[2])
                        if t2:
                            self.S.texto(q2[0], q2[1], t2, h2, ang, q2[2])
                        self.cx.extend(bxs)
                        return True
        return False

    def chamada(self, pts_ancora, txt, limites, h=2.2):
        w = larg_texto(txt, h) + 1
        for estrito in (True, False):
            for px, py in pts_ancora:
                for r in (5, 8, 12, 17, 23, 30, 38, 47, 58):
                    for ang in ANGULOS:
                        dx, dy = r * math.cos(math.radians(ang)), r * math.sin(math.radians(ang))
                        tx, ty = px + dx, py + dy
                        dirx = 1 if dx >= 0 else -1
                        x0 = tx if dirx > 0 else tx - w
                        bx = (x0 - 0.3, ty - 0.3, x0 + w + 0.3, ty + h + 0.6)
                        cham = [(px, py), (tx, ty), (tx + dirx * w, ty)]
                        if not dentro_caixa(bx, limites):
                            continue
                        if self.livre(bx) and self.cham_ok(cham, estrito):
                            self.S.linha(cham, 'PAG-ANOT')
                            if dirx > 0:
                                self.S.texto(x0 + 0.5, ty + 0.5, txt, h, 0, 'BL')
                            else:
                                self.S.texto(x0 + w - 0.5, ty + 0.5, txt, h, 0, 'BR')
                            self.cx.append(bx)
                            for i in range(2):
                                self.segs.append((cham[i], cham[i + 1]))
                                self.lideres.append((cham[i], cham[i + 1]))
                            return True
        return False

    def texto_livre(self, x, y, t, h, opcoes, limites, ang=0.0):
        for dx, dy, al in opcoes:
            b = caixa_texto(x + dx, y + dy, t, h, ang, al, 0.25)
            if dentro_caixa(b, limites) and self.livre(b):
                self.S.texto(x + dx, y + dy, t, h, ang, al)
                self.cx.append(b)
                return True
        return False


def dentro_caixa(b, lim):
    return lim[0] <= b[0] and b[2] <= lim[2] and lim[1] <= b[1] and b[3] <= lim[3]


def valvula(S, p, q):
    mx, my = (p[0] + q[0]) / 2, (p[1] + q[1]) / 2
    dx, dy = q[0] - p[0], q[1] - p[1]
    L = math.hypot(dx, dy) or 1.0
    ux, uy, nx, ny = dx / L, dy / L, -dy / L, dx / L
    h = 1.2
    S.linha([(mx - ux * h + nx * h * 0.8, my - uy * h + ny * h * 0.8), (mx + ux * h - nx * h * 0.8, my + uy * h - ny * h * 0.8),
             (mx + ux * h + nx * h * 0.8, my + uy * h + ny * h * 0.8), (mx - ux * h - nx * h * 0.8, my - uy * h - ny * h * 0.8)],
            'PAG-TUBO', True, 0.0)
    return (mx - 1.6, my - 1.6, mx + 1.6, my + 1.6)


def coord_eixo(v, ori):
    """Texto da coordenada da régua horizontal: 'E' -> eixo é -Y (N/S); 'N' -> eixo é X (L/O)."""
    if ori == 'E':
        y = -v
        return f'N {abs(y):.0f}' if y >= 0 else f'S {abs(y):.0f}'
    return f'L {abs(v):.0f}' if v >= 0 else f'O {abs(v):.0f}'


def desenha_vista(F, v, bx, by, spec, outros=()):
    S = F.S
    esc = v.esc
    W, H = (v.h1 - v.h0) / esc, (v.z1 - v.z0) / esc
    BW, BH = v.tamanho(esc)
    ox, oy = bx + 28 + (BW - (W + 34)) / 2, by + 30 + (BH - (H + 40)) / 2
    # textos: dentro da região das vistas, fora dos blocos das outras vistas e do título desta
    lim = (AREA[0] - 3, AREA[1] - 3, AREA[2] + 3, AREA[3] + 1)
    F.proib = list(outros)

    def P(p):
        return (ox + (v.u(p) - v.h0) / esc, oy + (p[2] - v.z0) / esc)

    # ---- tubos (com interrupção do tubo de trás nos cruzamentos aparentes)
    tubos, perp = [], []
    for p, q, dn, n, orig in v.segs:
        a, b = P(p), P(q)
        larg = LARG_DN.get(dn, 0.3)
        if math.dist(a, b) < 0.4:
            # tubo perpendicular ao plano do corte
            L3 = math.dist(p, q)
            if L3 > 300:
                perp.append((a, p, q, dn, n, orig))
            continue
        tubos.append((a, b, p, q, larg))
    cortes = [[] for _ in tubos]
    perto = lambda w: -v.d(w)
    for i in range(len(tubos)):
        p1, q1, P1, Q1, _ = tubos[i]
        for j in range(i + 1, len(tubos)):
            p2, q2, P2, Q2, _ = tubos[j]
            d1 = (q1[0] - p1[0], q1[1] - p1[1])
            d2 = (q2[0] - p2[0], q2[1] - p2[1])
            den = d1[0] * d2[1] - d1[1] * d2[0]
            L1, L2 = math.hypot(*d1), math.hypot(*d2)
            if L1 < 1e-6 or L2 < 1e-6 or abs(den) < 1e-9 * L1 * L2 + 1e-12:
                continue
            wx, wy = p2[0] - p1[0], p2[1] - p1[1]
            t = (wx * d2[1] - wy * d2[0]) / den
            uu = (wx * d1[1] - wy * d1[0]) / den
            if not (1.5 / L1 < t < 1 - 1.5 / L1 and 1.5 / L2 < uu < 1 - 1.5 / L2):
                continue
            a3 = [P1[k] + t * (Q1[k] - P1[k]) for k in range(3)]
            b3 = [P2[k] + uu * (Q2[k] - P2[k]) for k in range(3)]
            if abs(perto(a3) - perto(b3)) < 1.0:
                continue
            if perto(a3) < perto(b3):
                cortes[i].append((t, 1.0 / L1))
            else:
                cortes[j].append((uu, 1.0 / L2))
    for (p, q, _, _, larg), cs in zip(tubos, cortes):
        ini = 0.0
        for t, g in sorted(cs) + [(1.0 + 1e9, 0.0)]:
            fim = min(t - g, 1.0)
            if fim > ini:
                S.linha([(p[0] + (q[0] - p[0]) * ini, p[1] + (q[1] - p[1]) * ini),
                         (p[0] + (q[0] - p[0]) * fim, p[1] + (q[1] - p[1]) * fim)], 'PAG-TUBO', larg=larg)
            ini = max(ini, t + g)
        F.segs.append((p, q))
    # tubo perpendicular: círculo (um por ponto)
    vistos = []
    for a, p, q, dn, n, orig in perp:
        if any(math.dist(a, b) < 0.5 for b in vistos):
            continue
        vistos.append(a)
        S.circulo(a[0], a[1], 0.9, 'PAG-TUBO')
        F.cx.append((a[0] - 1.1, a[1] - 1.1, a[0] + 1.1, a[1] + 1.1))
    # válvulas e pontos de uso
    for p, q, n in v.valvs:
        a, b = P(p), P(q)
        if math.dist(a, b) >= 0.8:
            F.cx.append(valvula(S, a, b))
    for p, n in v.pus:
        a = P(p)
        S.circulo(a[0], a[1], 0.9, 'PAG-PU')
        F.cx.append((a[0] - 1.2, a[1] - 1.2, a[0] + 1.2, a[1] + 1.2))

    # ---- réguas
    S.linha([(ox - 2, oy), (ox - 2, oy + H)], 'PAG-ANOT', larg=0.18)
    passo_z = 1000 if esc <= 100 else 2000
    z = v.z0
    while z <= v.z1 + 1:
        y = oy + (z - v.z0) / esc
        S.linha([(ox - 3.5, y), (ox - 2, y)], 'PAG-ANOT')
        if (z - v.z0) % passo_z == 0:
            t = 'EL ±0' if abs(z) < 0.5 else f'EL {z:+.0f}'
            S.texto(ox - 4.5, y, t, 2.0, 0, 'MR')
        z += 1000
    S.linha([(ox, oy - 2), (ox + W, oy - 2)], 'PAG-ANOT', larg=0.18)
    passo_h = 2000 if esc <= 100 else 5000
    h = math.ceil(v.h0 / passo_h) * passo_h
    ultimo = -1e9
    while h <= v.h1:
        x = ox + (h - v.h0) / esc
        S.linha([(x, oy - 3.5), (x, oy - 2)], 'PAG-ANOT')
        t = coord_eixo(h, v.ori)
        if x - ultimo > larg_texto(t, 2.0) + 3:
            S.texto(x, oy - 4.5, t, 2.0, 0, 'TC')
            ultimo = x
        h += passo_h
    # sentido nas pontas da régua
    if v.ori == 'E':
        S.texto(ox, oy - 9.5, '<- NORTE', 2.2, 0, 'TL')
        S.texto(ox + W, oy - 9.5, 'SUL ->', 2.2, 0, 'TR')
    else:
        S.texto(ox, oy - 9.5, '<- OESTE', 2.2, 0, 'TL')
        S.texto(ox + W, oy - 9.5, 'LESTE ->', 2.2, 0, 'TR')
    # título
    cx = ox + W / 2
    S.texto(cx, by + 8.0, f'CORTE {v.letra}-{v.letra}', 5.0, 0, 'BC')
    S.linha([(cx - larg_texto(f'CORTE {v.letra}-{v.letra}', 5.0) / 2, by + 6.8), (cx + larg_texto(f'CORTE {v.letra}-{v.letra}', 5.0) / 2, by + 6.8)], 'PAG-ANOT', larg=0.4)
    faixa = f'L {v.d0:.0f} A L {v.d1:.0f}' if v.ori == 'E' else f'N {v.d0:.0f} A N {v.d1:.0f}'
    if v.ori == 'E':
        faixa = ('O' if v.d0 < 0 else 'L') + f' {abs(v.d0):.0f} A ' + ('O' if v.d1 < 0 else 'L') + f' {abs(v.d1):.0f}'
    else:
        faixa = ('S' if v.d0 < 0 else 'N') + f' {abs(v.d0):.0f} A ' + ('S' if v.d1 < 0 else 'N') + f' {abs(v.d1):.0f}'
    S.texto(cx, by + 5.6, f'ESC. 1:{esc} - {SENTIDO[v.ori]} - FAIXA {faixa}', 2.5, 0, 'TC')
    F.cx.append((ox - 30, by, ox + W + 4, by + 16))
    F.cx.append((ox - 30, oy - 14, ox - 1.5, oy + H + 1))       # régua de EL
    F.cx.append((ox - 2, oy - 14, ox + W + 4, oy - 1.5))        # régua de coordenadas

    # ---- rótulos dos trechos (linha-DN e EL)
    por_linha = {}
    for p, q, dn, n, orig in v.segs:
        por_linha.setdefault(n, []).append((p, q, dn))
    runs = []
    for n, ss in por_linha.items():
        comps = [{'tipo': 'PIPE', 'cont': False, 'ep': [(p[0], p[1], p[2], dn, 'END-POINT'), (q[0], q[1], q[2], dn, 'END-POINT')]} for p, q, dn in ss]
        for p1, p2, L, dn in trechos_3d(comps, folga=450.0):
            runs.append((n, p1, p2, L, dn))
    runs.sort(key=lambda r: -r[3])
    horiz_pts = []
    sem = []
    for n, p1, p2, L, dn in runs:
        a1, a2 = P(p1), P(p2)
        Lp = math.dist(a1, a2)
        if Lp < 0.4:
            # perpendicular: diz para onde vai (se sai da faixa) ou só identifica
            sai = [w for w in (p1, p2)]
            continue
        horiz = abs(p1[2] - p2[2]) < 2
        vert = math.hypot(p1[0] - p2[0], p1[1] - p2[1]) < 2
        if horiz:
            horiz_pts.append((a1, a2))
        if L < 500 or (vert and dn < 2 and L < 2500):
            continue
        zs = sorted((p1[2], p2[2]))
        if horiz:
            t2 = f'EL {p1[2]:+.0f}'
        elif vert:
            t2 = ''
        else:
            t2 = f'EL {zs[0]:+.0f} A {zs[1]:+.0f}'
        t1s = [f'{n}-{pol(dn)}-{spec}', f'{n}-{pol(dn)}'] if not vert else [f'{n}-{pol(dn)}']
        if F.rotulo_no_tubo(a1, a2, t1s, t2, lim):
            continue
        txt = f'{n}-{pol(dn)}' + (f'  {t2}' if t2 else '')
        ancs = [(a1[0] + (a2[0] - a1[0]) * f, a1[1] + (a2[1] - a1[1]) * f) for f in (0.5, 0.3, 0.7)]
        if not F.chamada(ancs, txt, lim):
            sem.append(f'{v.letra}: {txt}')

    # ---- tubo perpendicular que sai da faixa: para onde vai
    for a, p, q, dn, n, orig in perp:
        far = max(orig, key=lambda w: abs(v.d(w) - v.d(p)))
        dd = v.d(far) - v.d(p)
        if abs(dd) < 50:
            continue
        sai = (v.d(far) > v.d1 + 1) or (v.d(far) < v.d0 - 1)
        if not sai:
            continue
        if v.ori == 'E':
            rumo = 'LESTE' if dd > 0 else 'OESTE'
        else:
            rumo = 'NORTE' if dd > 0 else 'SUL'
        txt = f'{n}-{pol(dn)} P/ {rumo}  EL {p[2]:+.0f}'
        if not F.chamada([a], txt, lim, 2.0) and not F.chamada([a], txt, lim, 1.6):
            sem.append(f'{v.letra}: {txt}')

    # ---- EL nas pontas de subidas/descidas que não encontram trecho horizontal desenhado
    def toca_horizontal(a):
        for h1, h2 in horiz_pts:
            if seg_cruza_caixa(h1, h2, (a[0] - 0.6, a[1] - 0.6, a[0] + 0.6, a[1] + 0.6)):
                return True
        return False
    for n, p1, p2, L, dn in runs:
        if math.hypot(p1[0] - p2[0], p1[1] - p2[1]) >= 2 or L < 600:
            continue
        for w in (p1, p2):
            a = P(w)
            if toca_horizontal(a):
                continue
            t = f'EL {w[2]:+.0f}'
            ops = ((1.8, 0, 'ML'), (-1.8, 0, 'MR'), (1.5, 1.3, 'BL'), (-1.5, 1.3, 'BR'), (1.5, -1.3, 'TL'), (-1.5, -1.3, 'TR'),
                   (0, 2.0, 'BC'), (0, -2.0, 'TC'))
            if not F.texto_livre(a[0], a[1], t, 2.0, ops, lim):
                F.chamada([a], t, lim, 2.0)
    return sem


# ----------------------------------------------------------------------------------------------- planta-chave
def planta_chave(F, todos_segs, vistas, folha, caixa):
    S = F.S
    x0, y0, x1, y1 = caixa
    S.texto(x0, y1, 'PLANTA-CHAVE (SEM ESCALA) - CORTES DESTA FOLHA', 2.5, 0, 'TL')
    xs = [w[0] for s in todos_segs for w in s[:2]]
    ys = [w[1] for s in todos_segs for w in s[:2]]
    # planta girada como a PL-001: norte à esquerda (papel x = -Y, papel y = X)
    mnu, mxu = -max(ys), -min(ys)
    mnv, mxv = min(xs), max(xs)
    ix0, iy0, ix1, iy1 = x0 + 10, y0 + 8, x1 - 4, y1 - 9
    k = max((mxu - mnu) / (ix1 - ix0), (mxv - mnv) / (iy1 - iy0))
    cxp = (ix0 + ix1) / 2 - (mnu + mxu) / 2 / k
    cyp = (iy0 + iy1) / 2 - (mnv + mxv) / 2 / k

    def kp(x, y):
        return (cxp + (-y) / k, cyp + x / k)
    for p, q, dn, n in todos_segs:
        a, b = kp(p[0], p[1]), kp(q[0], q[1])
        if math.dist(a, b) > 0.05:
            S.linha([a, b], 'PAG-TUBO', larg=0.12 if dn < 3 else 0.25)
    # norte
    nx, ny = x0 + 4, y1 - 12
    S.linha([(nx + 6, ny), (nx + 1.5, ny)], 'PAG-ANOT', larg=0.25)
    S.l.append(f"(entmake (list '(0 . \"LWPOLYLINE\") '(100 . \"AcDbEntity\") '(8 . \"PAG-ANOT\") (cons 410 \"Model\") '(100 . \"AcDbPolyline\") '(90 . 2) '(70 . 0) '(10 {nx + 1.5:.3f} {ny:.3f}) '(40 . 1.6) '(41 . 0.0) '(10 {nx - 1.5:.3f} {ny:.3f})))")
    S.texto(nx - 2.5, ny, 'N', 2.2, 0, 'MR')
    for v in vistas:
        if v.folha != folha:
            continue
        if v.ori == 'E':
            A, B = kp(v.d0, -v.h0), kp(v.d0, -v.h1)
            olhar = kp(v.d0 + 1, 0)[0] - kp(v.d0, 0)[0], kp(v.d0 + 1, 0)[1] - kp(v.d0, 0)[1]
        else:
            A, B = kp(v.h0, v.d0), kp(v.h1, v.d0)
            olhar = kp(0, v.d0 + 1)[0] - kp(0, v.d0)[0], kp(0, v.d0 + 1)[1] - kp(0, v.d0)[1]
        L = math.hypot(*olhar) or 1
        ox_, oy_ = olhar[0] / L, olhar[1] / L
        marca_corte(S, A, B, (ox_, oy_), v.letra, 0.3, 2.5, tracejado=True)


def tracejado_ponto(S, A, B, camada='PAG-ANOT'):
    """Linha traço-ponto (traços de 4 mm) entre A e B."""
    dx, dy = B[0] - A[0], B[1] - A[1]
    L = math.hypot(dx, dy)
    if L < 1e-6:
        return
    ux, uy = dx / L, dy / L
    t = 0.0
    while t < L:
        t1 = min(t + 4.0, L)
        S.linha([(A[0] + ux * t, A[1] + uy * t), (A[0] + ux * t1, A[1] + uy * t1)], camada)
        t2 = t1 + 1.0
        if t2 + 0.3 < L:
            S.linha([(A[0] + ux * t2, A[1] + uy * t2), (A[0] + ux * (t2 + 0.3), A[1] + uy * (t2 + 0.3))], camada)
        t = t2 + 1.3


def marca_ponta(S, P0, u_out, olhar, letra, larg, h, ref=None, so_caixa=False):
    """Uma ponta da indicação de corte: traço grosso de 3 mm (continuação da linha de corte, para fora), seta no
    sentido de observação e a letra depois da ponta da seta (com a folha embaixo). Devolve o retângulo ocupado."""
    e = (P0[0] + u_out[0] * 3, P0[1] + u_out[1] * 3)
    a2 = (e[0] + olhar[0] * 2.0, e[1] + olhar[1] * 2.0)
    a3 = (e[0] + olhar[0] * 4.0, e[1] + olhar[1] * 4.0)
    lc = (a3[0] + olhar[0] * h * 0.8, a3[1] + olhar[1] * h * 0.8)
    wl = larg_texto(letra, h) / 2 + 0.4
    pts = [P0, e, a3, (lc[0] - wl, lc[1] - h / 2 - 0.3), (lc[0] + wl, lc[1] + h / 2 + 0.3)]
    if ref:   # folha à direita da letra, embaixo (não cruza a seta em nenhum sentido)
        wr = larg_texto(ref, h * 0.45) + 0.3
        pts += [(lc[0] + wl + 0.3, lc[1] - h / 2 - 0.3), (lc[0] + wl + 0.6 + wr, lc[1] - h / 2 + h * 0.5)]
    xs, ys = [p[0] for p in pts], [p[1] for p in pts]
    caixa = (min(xs) - 0.4, min(ys) - 0.4, max(xs) + 0.4, max(ys) + 0.4)
    if so_caixa:
        return caixa
    S.linha([P0, e], 'PAG-ANOT', larg=max(larg, 0.5))
    S.linha([e, a2], 'PAG-ANOT', larg=0.2)
    S.l.append(f"(entmake (list '(0 . \"LWPOLYLINE\") '(100 . \"AcDbEntity\") '(8 . \"PAG-ANOT\") (cons 410 {lisp_str(S.lay)}) '(100 . \"AcDbPolyline\") '(90 . 2) '(70 . 0) '(10 {a2[0]:.3f} {a2[1]:.3f}) '(40 . 1.4) '(41 . 0.0) '(10 {a3[0]:.3f} {a3[1]:.3f})))")
    S.texto(lc[0], lc[1], letra, h, 0, 'MC')
    if ref:
        S.texto(lc[0] + wl + 0.5, lc[1] - h / 2, ref, h * 0.45, 0, 'BL')
    return caixa


def marca_corte(S, A, B, olhar, letra, larg, h, tracejado=False, ref=None):
    """Indicação de corte: linha traço-ponto entre A e B (opcional) e as duas pontas (marca_ponta)."""
    dx, dy = B[0] - A[0], B[1] - A[1]
    L = math.hypot(dx, dy) or 1.0
    ux, uy = dx / L, dy / L
    if tracejado:
        tracejado_ponto(S, A, B)
    marca_ponta(S, A, (-ux, -uy), olhar, letra, larg, h, ref)
    marca_ponta(S, B, (ux, uy), olhar, letra, larg, h, ref)


# ----------------------------------------------------------------------------------------------- folhas
def arruma(vistas):
    """Prateleiras: maior escala que couber; vistas mais altas primeiro. Devolve [[(v, bx, by)], ...] por folha."""
    AW, AH = AREA[2] - AREA[0], AREA[3] - AREA[1]
    for v in vistas:
        for esc in ESCALAS:
            w, h = v.tamanho(esc)
            if w <= AW and h <= AH:
                v.esc = esc
                break
        else:
            v.esc = ESCALAS[-1]
    pend = sorted(vistas, key=lambda v: (-v.tamanho(v.esc)[1], -v.tamanho(v.esc)[0]))
    folhas = []
    while pend:
        folha, y_top, resto = [], AREA[3], []
        prateleiras = []   # [y_base, altura, x_livre]
        for v in pend:
            w, h = v.tamanho(v.esc)
            ok = False
            for pr in prateleiras:
                if h <= pr[1] + 0.1 and pr[2] + w <= AREA[2]:
                    folha.append((v, pr[2], pr[0] + pr[1] - h))
                    pr[2] += w + 6
                    ok = True
                    break
            if not ok and y_top - h >= AREA[1]:
                prateleiras.append([y_top - h, h, AREA[0] + w + 6])
                folha.append((v, AREA[0], y_top - h))
                y_top -= h + 6
                ok = True
            if not ok:
                resto.append(v)
        folhas.append(folha)
        pend = resto
    # centraliza cada prateleira na largura
    for folha in folhas:
        linhas_y = {}
        for i, (v, bx, by) in enumerate(folha):
            topo = by + v.tamanho(v.esc)[1]
            linhas_y.setdefault(round(topo, 1), []).append(i)
        for idx in linhas_y.values():
            dir_ = max(folha[i][1] + v_w(folha[i][0]) for i in idx)
            folga = (AREA[2] - dir_) / 2
            for i in idx:
                v, bx, by = folha[i]
                folha[i] = (v, bx + folga, by)
    return folhas


def v_w(v):
    return v.tamanho(v.esc)[0]


def notas_legenda(F, spec, planta, numero, nfolha, total, isos='', linhas=None):
    S = F.S
    camlock = tem_camlock(linhas) if linhas else True
    lx, ly = AREA[0] + 2, 569
    S.texto(lx, ly, 'LEGENDA', 2.5, 0, 'TL')
    yy = ly - 5
    for dn in ((3.0, 2.0, 1.0) if camlock else legenda_dns(linhas)):
        S.linha([(lx, yy - 1.0), (lx + 10, yy - 1.0)], 'PAG-TUBO', larg=LARG_DN.get(dn, 0.3))
        S.texto(lx + 13, yy, f'TUBO {pol(dn)}', 1.8, 0, 'TL')
        yy -= 3.4
    S.circulo(lx + 1.1, yy - 1.0, 0.9, 'PAG-PU')
    S.texto(lx + 4, yy, 'PONTO DE USO - ENGATE RÁPIDO 1"' if camlock else 'PONTO DE USO - VÁLVULA ESFERA NA PONTA LIVRE', 1.8, 0, 'TL')
    lx2 = lx + (70 if camlock else 88)      # texto do ponto de uso da rede roscada é mais longo
    yy = ly - 5
    S.circulo(lx2 + 1.1, yy - 1.0, 0.9, 'PAG-TUBO')
    S.texto(lx2 + 4, yy, 'TUBO PERPENDICULAR AO CORTE', 1.8, 0, 'TL')
    yy -= 3.4
    S.linha([(lx2, yy - 0.2), (lx2 + 2.4, yy - 1.8), (lx2 + 2.4, yy - 0.2), (lx2, yy - 1.8)], 'PAG-TUBO', True, 0.0)
    S.texto(lx2 + 4, yy, 'VÁLVULA ESFERA 1"' if camlock else 'VÁLVULA ESFERA', 1.8, 0, 'TL')
    yy -= 3.4
    S.texto(lx2, yy, 'EL +4300 = ELEVAÇÃO DA LINHA DE CENTRO (mm)', 1.8, 0, 'TL')
    nx_, ny_ = 330, ly
    notas = ['NOTAS',
             '1. DIMENSÕES EM mm. ELEVAÇÕES (EL) NA LINHA DE CENTRO DOS TUBOS. L/O = LESTE/OESTE (X); N/S = NORTE/SUL (Y).',
             f'2. CORTES INDICADOS NA PLANTA {planta} E NA PLANTA-CHAVE DESTA FOLHA. CADA CORTE MOSTRA SÓ A TUBULAÇÃO',
             '    DENTRO DA FAIXA INDICADA NO TÍTULO (PROFUNDIDADE A PARTIR DA LINHA DE CORTE, NO SENTIDO DAS SETAS).',
             '3. TUBULAÇÃO EM LINHA SIMPLES (ESPESSURA CONFORME O DIÂMETRO). ESTRUTURAS E EQUIPAMENTOS NÃO REPRESENTADOS.',
             (f'4. COMPRIMENTOS, MATERIAIS E SOLDAS: VER ISOMÉTRICOS {isos}, DESENHOS DE SPOOL E LISTAS. ESPEC. {spec}.' if camlock else
              f'4. COMPRIMENTOS E MATERIAIS: VER ISOMÉTRICOS {isos} E LISTAS. ESPEC. {spec}.')]
    for i, t in enumerate(notas):
        S.texto(nx_, ny_ - i * 3.6, t, 2.5 if i == 0 else 1.9, 0, 'TL')
    F.cx.append((AREA[0], 520, 815, 572))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('base')
    ap.add_argument('--pcf', nargs='+', required=True)
    ap.add_argument('--spec', default='PAG-AU150')
    ap.add_argument('--planta', default='PRJ0001-700-TUB-PL-001')
    ap.add_argument('--numero', default='PRJ0001-700-TUB-CE-001')
    a = ap.parse_args()

    linhas = {}
    for f in a.pcf:
        n, comps = ler_pcf(f)
        linhas[n] = comps
    segs, pus, valvs = pecas(linhas)
    cors, feats = corredores(linhas)
    vistas = [Vista(c) for c in cors]
    for v in vistas:
        v.conteudo(segs, pus, valvs)
    # ordem: N-S de oeste para leste, depois L-O de norte para sul
    vistas.sort(key=lambda v: (0, v.cor.k0) if v.ori == 'E' else (1, -v.cor.k0))
    folhas = arruma(vistas)
    # letras na ordem de leitura: folha 1, de cima para baixo, da esquerda para a direita
    i = 0
    for nf, fl in enumerate(folhas, 1):
        fl.sort(key=lambda r: (-round(r[2] + r[0].tamanho(r[0].esc)[1], 0), r[1]))
        for v, _, _ in fl:
            v.folha = nf
            v.letra = LETRAS[i]
            i += 1
    total = len(folhas)
    sem_total = []
    for nf, fl in enumerate(folhas, 1):
        F = Folha(nf)
        S = F.S
        S.l.append('(if (not (tblsearch "STYLE" "PAGANOT")) (entmake (list \'(0 . "STYLE") \'(100 . "AcDbSymbolTableRecord") \'(100 . "AcDbTextStyleTableRecord") \'(2 . "PAGANOT") \'(70 . 0) \'(40 . 0.0) \'(41 . 0.9) \'(50 . 0.0) \'(71 . 0) \'(42 . 2.5) \'(3 . "arial.ttf") \'(4 . ""))))')
        for nome in ('PAG-TUBO', 'PAG-ANOT', 'PAG-PU'):
            S.l.append(f'(if (not (tblsearch "LAYER" "{nome}")) (entmake (list \'(0 . "LAYER") \'(100 . "AcDbSymbolTableRecord") \'(100 . "AcDbLayerTableRecord") \'(2 . "{nome}") \'(70 . 0) \'(62 . 7) \'(6 . "Continuous"))))')
        notas_legenda(F, a.spec, a.planta, a.numero, nf, total, faixa(linhas), linhas)
        F.cx.append((25, 24, 214, 113))        # planta-chave
        blocos = [(bx, by, bx + v.tamanho(v.esc)[0], by + v.tamanho(v.esc)[1]) for v, bx, by in fl]
        for i, (v, bx, by) in enumerate(fl):
            sem_total += desenha_vista(F, v, bx, by, a.spec, [b for j, b in enumerate(blocos) if j != i])
        F.proib = []
        planta_chave(F, segs, vistas, nf, (27, 26, 212, 111))
        saida = f'{a.base}.F{nf}.lsp'
        open(saida, 'w', encoding='utf-8').write('\n'.join(S.l) + '\n')
        print(f'{saida}: ' + ', '.join(f'{v.letra} 1:{v.esc}' for v, _, _ in fl))
    # cortes para a planta
    js = []
    for v in vistas:
        if v.ori == 'E':
            A, B, olhar = (v.d0, -v.h0), (v.d0, -v.h1), (1, 0)
        else:
            A, B, olhar = (v.h0, v.d0), (v.h1, v.d0), (0, 1)
        js.append({'letra': v.letra, 'ori': v.ori, 'A': A, 'B': B, 'olhar': olhar, 'folha': v.folha, 'escala': v.esc,
                   'faixa': [v.d0, v.d1], 'extensao': [v.h0, v.h1]})
    json.dump({'numero': a.numero, 'folhas': total, 'cortes': js}, open(f'{a.base}.cortes.json', 'w', encoding='utf-8'), indent=1)
    print(f'FOLHAS {total}; cortes {len(vistas)}; verticais/inclinados cobertos: {len(feats)}')
    for s in sem_total:
        print('   SEM RÓTULO:', s)


if __name__ == '__main__':
    main()
