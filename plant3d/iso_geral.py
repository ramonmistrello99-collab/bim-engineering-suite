# -*- coding: utf-8 -*-
"""
Isométrico geral do sistema (todas as linhas numa folha, esquemático, sem escala) a partir dos PCFs:
gera o LISP (uma expressão por linha, para o Core Console) que desenha no espaço do modelo, em mm de papel A1:
  - tubos e conexões em linha simples (espessura por diâmetro), válvulas, pontos de uso;
  - nome da linha e elevação nos trechos longos, início das derivações e do sistema, norte isométrico;
  - título, legenda e notas.
Projeção isométrica com o norte para cima à esquerda (observador a sudoeste, acima):
  papel = (L·cos30 − N·cos30, L·sen30 + N·sen30 + EL) · escala

Uso: python iso_geral.py <saida.lsp> --pcf <arq.pcf>... [--area 30,145,810,515] [--spec PAG-AU150]
"""
import argparse
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from planta_anotacoes import ler_pcf, pol, Saida, caixa_texto, larg_texto, seg_cruza_caixa, coord_txt  # noqa: E402
from pag_projeto import cfg, faixa, principal  # noqa: E402

C30, S30 = math.cos(math.radians(30)), math.sin(math.radians(30))
LARG_DN = {1.0: 0.30, 2.0: 0.45, 3.0: 0.65,
           # DN da rede roscada (PRJ0001, 06/11/2026): antes 3/4" e 1 1/2" caíam no padrão 0,3 (mesma espessura)
           0.5: 0.20, 0.75: 0.22, 1.25: 0.35, 1.5: 0.40, 2.5: 0.55, 4.0: 0.80}


def tem_camlock(linhas):
    return any(c['item'].startswith('PAG-CAMLOCK') for comps in linhas.values() for c in comps)


def ponta_livre_valvula(c, comps):
    """rede sem camlock (roscada, PRJ0001): ponto de uso = válvula com uma ponta no END-POSITION-NULL; devolve essa ponta"""
    if c['tipo'] != 'VALVE':
        return None
    k3 = lambda e: (round(e[0]), round(e[1]), round(e[2]))
    livres = {k3(e) for x in comps if x['tipo'] == 'END-POSITION-NULL' for e in x['ep']}
    return next((e for e in c['ep'] if e[4] in ('END-POINT', 'BRANCH1-POINT') and k3(e) in livres), None)


def legenda_dns(linhas):
    """DN dos tubos do modelo (maior primeiro) - legenda de espessuras"""
    return sorted({e[3] for comps in linhas.values() for c in comps if c['tipo'] == 'PIPE' and not c['cont'] for e in c['ep'] if e[3] > 0},
                  reverse=True)


def cruza(p1, p2, q1, q2):
    """Parâmetro t (0..1 em p1-p2) do cruzamento com q1-q2, ou None."""
    d = (p2[0] - p1[0]) * (q2[1] - q1[1]) - (p2[1] - p1[1]) * (q2[0] - q1[0])
    if abs(d) < 1e-12:
        return None
    t = ((q1[0] - p1[0]) * (q2[1] - q1[1]) - (q1[1] - p1[1]) * (q2[0] - q1[0])) / d
    u = ((q1[0] - p1[0]) * (p2[1] - p1[1]) - (q1[1] - p1[1]) * (p2[0] - p1[0])) / d
    return t if (0 <= t <= 1 and 0 <= u <= 1) else None


def seg_sobre(s, a1, a2, tol=0.05):
    """Segmento de papel s está sobre a reta a1-a2 (pedaço do mesmo trecho de tubo)."""
    dx, dy = a2[0] - a1[0], a2[1] - a1[1]
    L = math.hypot(dx, dy)
    if L < 1e-9:
        return False
    for p in s:
        if abs((p[0] - a1[0]) * dy - (p[1] - a1[1]) * dx) / L > tol:
            return False
        t = ((p[0] - a1[0]) * dx + (p[1] - a1[1]) * dy) / (L * L)
        if t < -0.01 or t > 1.01:
            return False
    return True


def trechos_3d(comps, folga=400.0):
    """Trechos retos de tubo (qualquer direção): tubos colineares do mesmo DN com emendas até `folga` mm
    (soldas, olets) viram um trecho. Devolve (p1, p2, comprimento, dn)."""
    grupos = {}
    for c in comps:
        if c['tipo'] != 'PIPE' or c['cont'] or len(c['ep']) < 2:
            continue
        a, b = c['ep'][0], c['ep'][1]
        d = [b[k] - a[k] for k in range(3)]
        L = math.sqrt(sum(v * v for v in d))
        if L < 1:
            continue
        d = [v / L for v in d]
        for v in d:
            if abs(v) > 1e-6:
                if v < 0:
                    d = [-w for w in d]
                break
        ta, tb = (sum(p[k] * d[k] for k in range(3)) for p in (a, b))
        off = [a[k] - ta * d[k] for k in range(3)]
        chave = (a[3], tuple(round(v, 3) for v in d), tuple(round(v / 50) for v in off))
        grupos.setdefault(chave, []).append((min(ta, tb), max(ta, tb), off, d))
    out = []
    for (dn, _, _), iv in grupos.items():
        iv.sort(key=lambda r: r[0])
        off, d = iv[0][2], iv[0][3]
        cur = [iv[0][0], iv[0][1]]
        for t0, t1, _, _ in iv[1:] + [(1e18, 1e18, None, None)]:
            if t0 - cur[1] <= folga:
                cur[1] = max(cur[1], t1)
                continue
            p1 = tuple(off[k] + cur[0] * d[k] for k in range(3))
            p2 = tuple(off[k] + cur[1] * d[k] for k in range(3))
            out.append((p1, p2, cur[1] - cur[0], dn))
            cur = [t0, t1]
    return out


def iso(x, y, z):
    return (x * C30 - y * C30, x * S30 + y * S30 + z)


class Obst:
    """Obstáculos no papel: segmentos de tubo e retângulos de texto/símbolo."""
    def __init__(self):
        self.segs, self.cx = [], []

    def livre(self, *bxs):
        for b in bxs:
            if any(a[0] < b[2] and b[0] < a[2] and a[1] < b[3] and b[1] < a[3] for a in self.cx):
                return False
            if any(seg_cruza_caixa(p, q, b) for p, q in self.segs):
                return False
        return True

    def chamada_livre(self, pts):
        return not any(seg_cruza_caixa(pts[i], pts[i + 1], b) for i in range(len(pts) - 1) for b in self.cx)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('saida')
    ap.add_argument('--pcf', nargs='+', required=True)
    ap.add_argument('--area', default='30,145,810,515')
    ap.add_argument('--spec', default='PAG-AU150')
    ap.add_argument('--min-trecho', type=float, default=6000.0)
    a = ap.parse_args()
    ax0, ay0, ax1, ay1 = (float(v) for v in a.area.split(','))

    linhas = {}
    for f in a.pcf:
        n, comps = ler_pcf(f)
        linhas[n] = comps
    # extensão para a escala
    todos = [e[:3] for comps in linhas.values() for c in comps if not c['cont'] and c['tipo'] not in ('END-POSITION-NULL', 'END-CONNECTION-PIPELINE', 'END-POSITION-OPEN')
             for e in c['ep']]
    P = [iso(*p) for p in todos]
    mnx, mxx = min(p[0] for p in P), max(p[0] for p in P)
    mny, mxy = min(p[1] for p in P), max(p[1] for p in P)
    esc = max((mxx - mnx) / (ax1 - ax0), (mxy - mny) / (ay1 - ay0))
    ox = (ax0 + ax1) / 2 - (mnx + mxx) / 2 / esc
    oy = (ay0 + ay1) / 2 - (mny + mxy) / 2 / esc

    def papel(x, y, z):
        u, v = iso(x, y, z)
        return (ox + u / esc, oy + v / esc)

    S = Saida('Model')
    S.l.append('(if (not (tblsearch "STYLE" "PAGANOT")) (entmake (list \'(0 . "STYLE") \'(100 . "AcDbSymbolTableRecord") \'(100 . "AcDbTextStyleTableRecord") \'(2 . "PAGANOT") \'(70 . 0) \'(40 . 0.0) \'(41 . 0.9) \'(50 . 0.0) \'(71 . 0) \'(42 . 2.5) \'(3 . "arial.ttf") \'(4 . ""))))')
    for nome in ('PAG-TUBO', 'PAG-ANOT', 'PAG-PU'):
        S.l.append(f'(if (not (tblsearch "LAYER" "{nome}")) (entmake (list \'(0 . "LAYER") \'(100 . "AcDbSymbolTableRecord") \'(100 . "AcDbLayerTableRecord") \'(2 . "{nome}") \'(70 . 0) \'(62 . 7) \'(6 . "Continuous"))))')
    ob = Obst()

    # ---- tubos e conexões
    n_pu = 0
    pus, valvs, tubos, pus_el = [], [], [], []
    camlock = tem_camlock(linhas)
    for n, comps in linhas.items():
        for c in comps:
            if c['cont'] or not c['ep'] or c['tipo'] in ('END-POSITION-NULL', 'END-CONNECTION-PIPELINE', 'END-POSITION-OPEN', 'WELD'):
                continue
            dn = max([e[3] for e in c['ep']] + [0.0])
            w = LARG_DN.get(dn, 0.3)
            centro = [e for e in c['ep'] if e[4] == 'CENTRE-POINT']
            pontas = [e for e in c['ep'] if e[4] in ('END-POINT', 'BRANCH1-POINT')]
            if centro:
                cp = papel(*centro[0][:3])
                for e in pontas:
                    q = papel(*e[:3])
                    tubos.append((q, cp, e[:3], centro[0][:3], LARG_DN.get(e[3], w)))
                    ob.segs.append((q, cp))
            elif len(pontas) >= 2:
                p, q = papel(*pontas[0][:3]), papel(*pontas[1][:3])
                tubos.append((p, q, pontas[0][:3], pontas[1][:3], w))
                ob.segs.append((p, q))
            if c['item'].startswith('PAG-CAMLOCK') and pontas:
                pus.append(papel(*pontas[-1][:3]))
                pus_el.append((papel(*pontas[-1][:3]), pontas[-1][2]))
            elif not camlock and (pl := ponta_livre_valvula(c, comps)) is not None:
                pus.append(papel(*pl[:3]))
                pus_el.append((papel(*pl[:3]), pl[2]))
            if c['tipo'] == 'VALVE' and len(pontas) >= 2:
                valvs.append((papel(*pontas[0][:3]), papel(*pontas[1][:3])))
    # cruzamentos aparentes: o tubo de trás é interrompido (folga de 1,2 mm de cada lado), como no desenho a mão
    def perto(v):   # proximidade do observador (sudoeste, acima): maior = na frente
        return -v[0] - v[1] + v[2]
    cortes = [[] for _ in tubos]
    n_cruz = 0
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
            u = (wx * d1[1] - wy * d1[0]) / den
            if not (1.5 / L1 < t < 1 - 1.5 / L1 and 1.5 / L2 < u < 1 - 1.5 / L2):
                continue   # sem cruzamento ou junto de uma ponta (ligação real)
            a3 = [P1[k] + t * (Q1[k] - P1[k]) for k in range(3)]
            b3 = [P2[k] + u * (Q2[k] - P2[k]) for k in range(3)]
            if abs(perto(a3) - perto(b3)) < 1.0:
                continue
            if perto(a3) < perto(b3):
                cortes[i].append((t, 1.2 / L1))
            else:
                cortes[j].append((u, 1.2 / L2))
            n_cruz += 1
    for (p, q, _, _, larg), cs in zip(tubos, cortes):
        ini = 0.0
        for t, g in sorted(cs) + [(1.0 + 1e9, 0.0)]:
            fim = min(t - g, 1.0)
            if fim > ini:
                S.linha([(p[0] + (q[0] - p[0]) * ini, p[1] + (q[1] - p[1]) * ini),
                         (p[0] + (q[0] - p[0]) * fim, p[1] + (q[1] - p[1]) * fim)], 'PAG-TUBO', larg=larg)
            ini = max(ini, t + g)
    for x, y in pus:
        S.circulo(x, y, 0.9, 'PAG-PU')
        ob.cx.append((x - 1.2, y - 1.2, x + 1.2, y + 1.2))
        n_pu += 1
    for p, q in valvs:   # válvula: gravata-borboleta de 2,4 mm no eixo do tubo
        mx, my = (p[0] + q[0]) / 2, (p[1] + q[1]) / 2
        dx, dy = q[0] - p[0], q[1] - p[1]
        L = math.hypot(dx, dy) or 1.0
        ux, uy, nx, ny = dx / L, dy / L, -dy / L, dx / L
        h = 1.2
        S.linha([(mx - ux * h + nx * h * 0.8, my - uy * h + ny * h * 0.8), (mx + ux * h - nx * h * 0.8, my + uy * h - ny * h * 0.8),
                 (mx + ux * h + nx * h * 0.8, my + uy * h + ny * h * 0.8), (mx - ux * h - nx * h * 0.8, my - uy * h - ny * h * 0.8)],
                'PAG-TUBO', True, 0.0)
        ob.cx.append((mx - 1.6, my - 1.6, mx + 1.6, my + 1.6))

    # ---- início do sistema e das derivações
    lideres = []   # linhas de chamada já desenhadas: outra chamada não pode cruzá-las
    def chamada(px, py, tA, tB):
        wtx = max(larg_texto(tA, 1.8), larg_texto(tB, 1.6)) + 1
        for dx, dy in ((8, 9), (-8 - wtx, 9), (8, -12), (-8 - wtx, -12), (14, 16), (-14 - wtx, 16), (14, -19), (-14 - wtx, -19),
                       (22, 26), (-22 - wtx, 26), (22, -29), (-22 - wtx, -29)):
            tx, ty = px + dx, py + dy
            bA = caixa_texto(tx, ty, tA, 1.8, 0, 'BL', 0.4)
            bB = caixa_texto(tx, ty - 0.8, tB, 1.6, 0, 'TL', 0.4)
            xe = tx - 1 if dx > 0 else tx + wtx
            xf = tx + wtx if dx > 0 else tx - 1
            cham = [(px, py), (xe, ty - 0.4), (xf, ty - 0.4)]
            if ob.livre(bA, bB) and ob.chamada_livre(cham) and ax0 - 10 < tx and tx + wtx < ax1 + 10 and ay0 - 15 < ty < ay1 + 40:
                S.linha(cham, 'PAG-ANOT')
                S.texto(tx, ty, tA, 1.8, 0, 'BL')
                S.texto(tx, ty - 0.8, tB, 1.6, 0, 'TL')
                ob.cx.extend([bA, bB])
                for i in range(2):
                    ob.segs.append((cham[i], cham[i + 1]))
                    lideres.append((cham[i], cham[i + 1]))
                return True
        return False

    # ponta livre do tubo de maior DN da linha principal = início do sistema (ex.: bocal da bomba); as outras pontas livres são os pontos de uso
    dnmax = max((e[3] for comps in linhas.values() for c in comps if c['tipo'] == 'PIPE' for e in c['ep']), default=0)
    pontas3 = {tuple(round(v, 1) for v in e[:3]) for comps in linhas.values() for c in comps
               if c['tipo'] == 'PIPE' and not c['cont'] for e in c['ep'] if e[3] >= dnmax}
    for c in linhas.get(principal(linhas), []):
        if c['tipo'] == 'END-POSITION-NULL' and c['ep'] and tuple(round(v, 1) for v in c['ep'][0][:3]) in pontas3:
            x, y, z = c['ep'][0][:3]
            px, py = papel(x, y, z)
            chamada(px, py, 'INÍCIO DO SISTEMA - ' + cfg()['origemSistema'], f'{coord_txt(x, y)}  EL {z:+.0f}')
            break
    for n in sorted(linhas):
        if n == principal(linhas):
            continue
        for c in linhas[n]:
            if c['tipo'] == 'END-CONNECTION-PIPELINE' and c['ep']:
                x, y, z = c['ep'][0][:3]
                px, py = papel(x, y, z)
                chamada(px, py, f'INÍCIO {n}', f'{coord_txt(x, y)}  EL {z:+.0f}')
                break

    # ---- trechos: TODOS identificados (linha-DN e EL). No próprio tubo quando cabe; senão chamada (linha de chamada
    #      até um espaço livre perto). Descida de 1" para ponto de uso: só a EL do engate, junto do círculo.
    def rotulo_no_tubo(a1, a2, textos1, t2):
        Lp = math.dist(a1, a2)
        ang = math.degrees(math.atan2(a2[1] - a1[1], a2[0] - a1[0]))
        if ang > 90.001 or ang <= -90:
            ang += 180 if ang <= -90 else -180
        nx, ny = -math.sin(math.radians(ang)), math.cos(math.radians(ang))
        for t1 in textos1:
            w = max(larg_texto(t1, 1.8), larg_texto(t2, 1.6) if t2 else 0)
            if w + 2 > Lp:
                continue
            for frac in (0.5, 0.35, 0.65, 0.25, 0.75):
                if Lp * frac < w / 2 + 1 or Lp * (1 - frac) < w / 2 + 1:
                    continue
                px, py = a1[0] + (a2[0] - a1[0]) * frac, a1[1] + (a2[1] - a1[1]) * frac
                for lado in (1, -1):
                    q1 = (px + lado * nx * 1.2, py + lado * ny * 1.2, 'BC' if lado > 0 else 'TC')
                    bxs = [caixa_texto(q1[0], q1[1], t1, 1.8, ang, q1[2], 0.3)]
                    if t2:
                        q2 = (px - lado * nx * 1.2, py - lado * ny * 1.2, 'TC' if lado > 0 else 'BC')
                        bxs.append(caixa_texto(q2[0], q2[1], t2, 1.6, ang, q2[2], 0.3))
                    # o próprio tubo não conta como obstáculo (o texto está afastado 1,2 mm dele)
                    segs = ob.segs
                    ob.segs = [s for s in segs if not seg_sobre(s, a1, a2)]
                    livre = ob.livre(*bxs)
                    ob.segs = segs
                    if livre:
                        S.texto(q1[0], q1[1], t1, 1.8, ang, q1[2])
                        if t2:
                            S.texto(q2[0], q2[1], t2, 1.6, ang, q2[2])
                        ob.cx.extend(bxs)
                        return True
        return False

    def cham_ok(cham, estrito):
        """Linha de chamada: não cruza textos (fora o símbolo de onde sai), outras chamadas nem, no modo estrito, tubos."""
        p0 = cham[0]
        for i in range(len(cham) - 1):
            for b in ob.cx:
                if i == 0 and b[0] <= p0[0] <= b[2] and b[1] <= p0[1] <= b[3]:
                    continue
                if seg_cruza_caixa(cham[i], cham[i + 1], b):
                    return False
        for s in ob.segs + ([] if estrito else []):
            for i in range(len(cham) - 1):
                t = cruza(cham[i], cham[i + 1], s[0], s[1])
                if t is None or (i == 0 and t < 0.02):
                    continue
                if estrito or s in lideres:
                    return False
        return True

    def chamada_trecho(a1, a2, txt, h=1.6):
        w = larg_texto(txt, h) + 1
        for estrito in (True, False):
            for frac in (0.5, 0.3, 0.7, 0.15, 0.85):
                px, py = a1[0] + (a2[0] - a1[0]) * frac, a1[1] + (a2[1] - a1[1]) * frac
                if desenha_chamada(px, py, txt, h, w, estrito):
                    return True
        return False

    def desenha_chamada(px, py, txt, h, w, estrito):
            for r in (5, 8, 12, 17, 23, 30, 38):
                for ang in (45, 135, -45, -135, 90, -90, 20, 160, -20, -160):
                    dx, dy = r * math.cos(math.radians(ang)), r * math.sin(math.radians(ang))
                    tx, ty = px + dx, py + dy
                    dirx = 1 if dx >= 0 else -1
                    x0 = tx if dirx > 0 else tx - w
                    bx = (x0 - 0.3, ty - 0.3, x0 + w + 0.3, ty + h + 0.6)
                    cham = [(px, py), (tx, ty), (tx + dirx * w, ty)]
                    if not (ax0 - 10 < bx[0] and bx[2] < ax1 + 10 and ay0 - 15 < bx[1] and bx[3] < ay1 + 40):
                        continue
                    if ob.livre(bx) and cham_ok(cham, estrito):
                        S.linha(cham, 'PAG-ANOT')
                        if dirx > 0:
                            S.texto(x0 + 0.5, ty + 0.5, txt, h, 0, 'BL')
                        else:
                            S.texto(x0 + w - 0.5, ty + 0.5, txt, h, 0, 'BR')
                        ob.cx.append(bx)
                        for i in range(2):
                            ob.segs.append((cham[i], cham[i + 1]))
                            lideres.append((cham[i], cham[i + 1]))
                        return True
            return False

    resumo, runs = [], []
    for n in sorted(linhas):
        comps = linhas[n]
        dns = sorted({e[3] for c in comps if c['tipo'] == 'PIPE' and not c['cont'] for e in c['ep'] if e[3] > 0})
        resumo.append((n, dns))
        runs.extend((n,) + r for r in trechos_3d(comps))
    runs.sort(key=lambda r: -r[3])
    n_tubo = n_cham = 0
    sem_rotulo = []
    for n, p1, p2, L, dn in runs:
        horiz = abs(p1[2] - p2[2]) < 2
        vert = math.hypot(p1[0] - p2[0], p1[1] - p2[1]) < 2
        if L < 600 or (vert and dn < 2 and L < 3000):
            continue
        zs = sorted((p1[2], p2[2]))
        t2 = f'EL {p1[2]:+.0f}' if horiz else f'EL {zs[0]:+.0f} A {zs[1]:+.0f}'
        a1, a2 = papel(*p1), papel(*p2)
        if rotulo_no_tubo(a1, a2, [f'{n}-{pol(dn)}-{a.spec}', f'{n}-{pol(dn)}'], t2):
            n_tubo += 1
        elif chamada_trecho(a1, a2, f'{n}-{pol(dn)}  {t2}'):
            n_cham += 1
        else:
            sem_rotulo.append(f'{n}-{pol(dn)} {t2} L={L:.0f}')
    # EL de cada ponto de uso (engate), junto do círculo
    n_pu_el = 0
    for (x, y), z in pus_el:
        t = f'EL {z:+.0f}'
        for dx, dy, al in ((1.6, 0, 'ML'), (-1.6, 0, 'MR'), (0, 1.6, 'BC'), (0, -1.6, 'TC'), (1.4, 1.4, 'BL'), (-1.4, 1.4, 'BR'), (1.4, -1.4, 'TL'), (-1.4, -1.4, 'TR')):
            b = caixa_texto(x + dx, y + dy, t, 1.4, 0, al, 0.25)
            if ob.livre(b):
                S.texto(x + dx, y + dy, t, 1.4, 0, al)
                ob.cx.append(b)
                n_pu_el += 1
                break
        else:
            if chamada_trecho((x, y), (x, y), t, 1.4):
                n_pu_el += 1

    # ---- norte isométrico (N para cima à esquerda), título, legenda, notas
    def seta(x0, y0, dx, dy, L, rot, h):
        """Eixo com ponta cheia (polilinha de largura variável) e rótulo na ponta."""
        x1, y1 = x0 + dx * L, y0 + dy * L
        xa, ya = x0 + dx * (L - 4), y0 + dy * (L - 4)
        S.linha([(x0, y0), (xa, ya)], 'PAG-ANOT', larg=0.35)
        S.l.append(f"(entmake (list '(0 . \"LWPOLYLINE\") '(100 . \"AcDbEntity\") '(8 . \"PAG-ANOT\") (cons 410 \"Model\") '(100 . \"AcDbPolyline\") '(90 . 2) '(70 . 0) '(10 {xa:.3f} {ya:.3f}) '(40 . 2.0) '(41 . 0.0) '(10 {x1:.3f} {y1:.3f})))")
        S.texto(x0 + dx * (L + 4), y0 + dy * (L + 4), rot, h, 0, 'MC')

    nx0, ny0 = 55, ay1 + 28
    seta(nx0, ny0, -C30, S30, 20, 'N', 4.5)
    seta(nx0, ny0, C30, S30, 13, 'L', 3.0)
    seta(nx0, ny0, 0, 1, 13, 'EL', 2.5)
    S.texto(nx0, ny0 - 4, 'ORIENTAÇÃO', 2.0, 0, 'TC')

    S.texto((ax0 + ax1) / 2, ay0 - 12, 'ISOMÉTRICO GERAL DO SISTEMA', 5.0, 0, 'BC')
    S.texto((ax0 + ax1) / 2, ay0 - 15, 'ESQUEMÁTICO - SEM ESCALA', 3.0, 0, 'TC')

    lx, ly = 790 - 235, 567
    S.texto(lx, ly, 'LISTA DE LINHAS', 2.5, 0, 'TL')
    yy = ly - 5
    for n, dns in resumo:
        S.texto(lx, yy, n, 2.0, 0, 'TL')
        S.texto(lx + 32, yy, ' / '.join(pol(d) for d in dns), 2.0, 0, 'TL')
        yy -= 3.6
    for dn in ((3.0, 2.0, 1.0) if camlock else legenda_dns(linhas)):
        S.linha([(lx, yy - 1.0), (lx + 10, yy - 1.0)], 'PAG-TUBO', larg=LARG_DN.get(dn, 0.3))
        S.texto(lx + 13, yy, f'TUBO {pol(dn)}', 2.0, 0, 'TL')
        yy -= 3.6
    S.circulo(lx + 1.1, yy - 1.0, 0.9, 'PAG-PU')
    S.texto(lx + 4, yy, (f'PONTO DE USO - ENGATE RÁPIDO 1" ({n_pu})' if camlock else
                         f'PONTO DE USO - VÁLVULA ESFERA NA PONTA LIVRE ({n_pu})'), 2.0, 0, 'TL')
    yy -= 3.6
    S.linha([(lx, yy - 0.2), (lx + 2.4, yy - 1.8), (lx + 2.4, yy - 0.2), (lx, yy - 1.8)], 'PAG-TUBO', True, 0.0)
    S.texto(lx + 4, yy, 'VÁLVULA ESFERA 1"' if camlock else 'VÁLVULA ESFERA', 2.0, 0, 'TL')
    nx_, ny_ = lx + 85, ly
    notas = ['NOTAS',
             '1. DESENHO ESQUEMÁTICO PARA LEITURA DE CONJUNTO, SEM ESCALA.',
             '2. COMPRIMENTOS, COTAS, MATERIAIS E SOLDAS: VER ISOMÉTRICOS',
             f'    {faixa(linhas)} E LISTAS {cfg()["prefixoDocumentos"] or "DO PROJETO"}.',
             '3. ELEVAÇÕES (EL) EM mm, NA LINHA DE CENTRO DOS TUBOS.',
             '4. L/O = LESTE/OESTE (X); N/S = NORTE/SUL (Y).',
             f'5. ESPECIFICAÇÃO {a.spec}; SERVIÇO: {cfg()["servico"]}.']
    for i, t in enumerate(notas):
        S.texto(nx_, ny_ - i * 3.6, t, 2.5 if i == 0 else 2.0, 0, 'TL')

    open(a.saida, 'w', encoding='utf-8').write('\n'.join(S.l) + '\n')
    print(f'{a.saida}: {len(S.l)} expressões; escala aprox. 1:{esc:.0f}; {n_pu} pontos de uso ({n_pu_el} com EL); {len(valvs)} válvulas; {n_cruz} cruzamentos interrompidos; trechos: {n_tubo} no tubo, {n_cham} com chamada, {len(sem_rotulo)} sem rótulo')
    for s in sem_rotulo:
        print('   SEM RÓTULO:', s)


if __name__ == '__main__':
    main()
