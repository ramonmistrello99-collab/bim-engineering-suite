# -*- coding: utf-8 -*-
"""
Anotações da planta de tubulação (ortho do Plant 3D) a partir dos PCFs das linhas: gera um arquivo LISP
(uma expressão por linha, para o Core Console) que desenha no espaço do papel do layout:
  - identificação da linha nos trechos horizontais longos (ex.: 700-AUG-001-3"-PAG-AU150) e a elevação (EL +4300);
  - pontos de uso (engate rápido camlock) com círculo;
  - início das derivações (nome da linha + coordenadas L/O e N/S, como nos isométricos);
  - norte, título da vista, escala gráfica, legenda e notas.
Conversão modelo → papel da vista em planta (vista de topo, com giro):
  DCS = giro(+twist) · (x, y);  papel = centro_vp + (DCS − centro_vista_DCS) / escala

Uso: python planta_anotacoes.py <saida.lsp> --pcf <arq.pcf>... --vp 420,345 --vista 45784.9,948.765
        --giro 90 --escala 200 --layout "Title Block" --area 21,116,819,573
"""
import argparse
import math
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))   # pag_projeto.py ao lado (python -I)

LETRAS = 'ÁÉÍÓÚÂÊÔÃÕÇ'


def ler_pcf(caminho):
    linha = os.path.basename(caminho)[:-4]
    comps = []
    cur = None
    for raw in open(caminho, encoding='utf-8-sig', errors='replace'):
        s = raw.rstrip('\n')
        if not s.strip():
            continue
        if not s.startswith(' '):
            cur = {'tipo': s.strip(), 'ep': [], 'item': '', 'cont': False}
            comps.append(cur)
            continue
        v = s.split()
        if cur is None:
            continue
        if v[0] in ('END-POINT', 'BRANCH1-POINT', 'CO-ORDS', 'CENTRE-POINT'):
            cur['ep'].append((float(v[1]), float(v[2]), float(v[3]), float(v[4]) if len(v) > 4 and re.match(r'^[\d.]+$', v[4]) else 0.0, v[0]))
        elif v[0] == 'ITEM-CODE':
            cur['item'] = v[1]
        elif v[0] == 'CONTINUATION':
            cur['cont'] = True
    return linha, comps


def pol(dn):
    # fração (galvanizado roscado PRJ0001, 06/11/2026); 1", 2", 3" como antes
    return {0.5: '1/2"', 0.75: '3/4"', 1.0: '1"', 1.25: '1 1/4"', 1.5: '1 1/2"', 2.0: '2"', 2.5: '2 1/2"', 3.0: '3"',
            4.0: '4"'}.get(dn, f'{dn:g}"')


class Papel:
    def __init__(self, vp, vista, giro, escala):
        self.vp, self.vista, self.esc = vp, vista, escala
        self.c, self.s = math.cos(math.radians(giro)), math.sin(math.radians(giro))
        self.giro = giro

    def pt(self, x, y):
        dx, dy = self.c * x - self.s * y, self.s * x + self.c * y
        return (self.vp[0] + (dx - self.vista[0]) / self.esc, self.vp[1] + (dy - self.vista[1]) / self.esc)


def lisp_str(t):
    return '"' + t.replace('\\', '\\\\').replace('"', '\\"') + '"'


LARG = 0.8   # largura por caractere / altura (Arial maiúscula e algarismos, fator 0,9; medido no PDF: ~0,77)


def larg_texto(t, h):
    return len(t) * h * LARG


def caixa_texto(x, y, t, h, ang, alinh, folga=0.5):
    """Retângulo (alinhado aos eixos) que o texto ocupa."""
    w = larg_texto(t, h)
    ux = {'L': (0, w), 'C': (-w / 2, w / 2), 'R': (-w, 0)}[alinh[1]]
    uy = {'B': (0, h), 'M': (-h / 2, h / 2), 'T': (-h, 0)}[alinh[0]]
    c, s = math.cos(math.radians(ang)), math.sin(math.radians(ang))
    pts = [(x + c * a - s * b, y + s * a + c * b) for a in ux for b in uy]
    xs, ys = [p[0] for p in pts], [p[1] for p in pts]
    return (min(xs) - folga, min(ys) - folga, max(xs) + folga, max(ys) + folga)


def seg_cruza_caixa(p, q, b):
    """Segmento p-q cruza o retângulo b (Liang-Barsky)."""
    t0, t1 = 0.0, 1.0
    dx, dy = q[0] - p[0], q[1] - p[1]
    for pp, qq in ((-dx, p[0] - b[0]), (dx, b[2] - p[0]), (-dy, p[1] - b[1]), (dy, b[3] - p[1])):
        if pp == 0:
            if qq < 0:
                return False
        else:
            r = qq / pp
            if pp < 0:
                t0 = max(t0, r)
            else:
                t1 = min(t1, r)
            if t0 > t1:
                return False
    return True


class Ocupado:
    def __init__(self):
        self.cx = []      # tubos, pontos de uso, textos (retângulos)
        self.textos = []  # só textos: as chamadas (linhas de chamada) não podem cruzá-los

    def livre(self, *bxs):
        return not any(a[0] < b[2] and b[0] < a[2] and a[1] < b[3] and b[1] < a[3] for a in bxs for b in self.cx)

    def add(self, *bxs, texto=True):
        self.cx.extend(bxs)
        if texto:
            self.textos.extend(bxs)

    def chamada_livre(self, pts):
        return not any(seg_cruza_caixa(pts[i], pts[i + 1], b) for i in range(len(pts) - 1) for b in self.textos)

    def add_chamada(self, pts):
        # a linha de chamada vira obstáculo em pedaços de ~2 mm
        for i in range(len(pts) - 1):
            (x1, y1), (x2, y2) = pts[i], pts[i + 1]
            n = max(1, int(math.hypot(x2 - x1, y2 - y1) / 2))
            for k in range(n):
                xa, ya = x1 + (x2 - x1) * k / n, y1 + (y2 - y1) * k / n
                xb, yb = x1 + (x2 - x1) * (k + 1) / n, y1 + (y2 - y1) * (k + 1) / n
                self.cx.append((min(xa, xb) - 0.3, min(ya, yb) - 0.3, max(xa, xb) + 0.3, max(ya, yb) + 0.3))


class Saida:
    def __init__(self, layout):
        self.l, self.lay = [], layout

    def texto(self, x, y, t, h=2.0, ang=0.0, alinh='MC', camada='PAG-ANOT'):
        h72, v73 = {'L': 0, 'C': 1, 'R': 2}[alinh[1]], {'B': 1, 'M': 2, 'T': 3}[alinh[0]]
        a = math.radians(ang)
        self.l.append(f'(entmake (list \'(0 . "TEXT") \'(8 . "{camada}") (cons 410 {lisp_str(self.lay)}) \'(7 . "PAGANOT") '
                      f'\'(40 . {h:.3f}) (cons 1 {lisp_str(t)}) \'(10 {x:.3f} {y:.3f} 0.0) \'(11 {x:.3f} {y:.3f} 0.0) '
                      f'\'(50 . {a:.6f}) \'(72 . {h72}) \'(73 . {v73})))')

    def linha(self, pts, camada='PAG-ANOT', fechada=False, larg=0.0):
        vs = ' '.join(f"'(10 {x:.3f} {y:.3f})" for x, y in pts)
        self.l.append(f'(entmake (list \'(0 . "LWPOLYLINE") \'(100 . "AcDbEntity") \'(8 . "{camada}") (cons 410 {lisp_str(self.lay)}) '
                      f'\'(100 . "AcDbPolyline") \'(90 . {len(pts)}) \'(70 . {1 if fechada else 0}) \'(43 . {larg:.3f}) {vs}))')

    def circulo(self, x, y, r, camada='PAG-ANOT'):
        self.l.append(f'(entmake (list \'(0 . "CIRCLE") \'(8 . "{camada}") (cons 410 {lisp_str(self.lay)}) \'(10 {x:.3f} {y:.3f} 0.0) \'(40 . {r:.3f})))')


def trechos(comps):
    """Tubos horizontais agrupados em trechos retos (mesma direção, mesmo eixo, emendas até 400 mm)."""
    segs = []
    for c in comps:
        if c['tipo'] != 'PIPE' or len(c['ep']) < 2 or c['cont']:
            continue
        (x1, y1, z1, dn, _), (x2, y2, z2, _, _) = c['ep'][0], c['ep'][1]
        if abs(z1 - z2) > 2:
            # tubo inclinado: trecho próprio se a projeção em planta for longa; elevação "de ... a ..."
            if abs(y1 - y2) < 2 or abs(x1 - x2) < 2:
                eixo = 'X' if abs(y1 - y2) < 2 else 'Y'
                (za, zb) = (z1, z2) if (x1, y1) <= (x2, y2) else (z2, z1)
                fixo = round(y1) if eixo == 'X' else round(x1)
                a_, b_ = (min(x1, x2), max(x1, x2)) if eixo == 'X' else (min(y1, y2), max(y1, y2))
                segs.append((eixo, fixo, (round(za), round(zb)), a_, b_, dn))
            continue
        if abs(y1 - y2) < 2:
            segs.append(('X', round(y1), round(z1), min(x1, x2), max(x1, x2), dn))
        elif abs(x1 - x2) < 2:
            segs.append(('Y', round(x1), round(z1), min(y1, y2), max(y1, y2), dn))
    grupos = {}
    for eixo, fixo, z, a, b, dn in segs:
        grupos.setdefault((eixo, fixo, z, dn), []).append([a, b])
    out = []
    for (eixo, fixo, z, dn), iv in grupos.items():
        iv.sort()
        cur = iv[0][:]
        for a, b in iv[1:]:
            if a - cur[1] <= 400:
                cur[1] = max(cur[1], b)
            else:
                out.append((eixo, fixo, z, dn, cur[0], cur[1]))
                cur = [a, b]
        out.append((eixo, fixo, z, dn, cur[0], cur[1]))
    return out


def coord_txt(x, y):
    ex = f'L {abs(x):.0f}' if x >= 0 else f'O {abs(x):.0f}'
    ny = f'N {abs(y):.0f}' if y >= 0 else f'S {abs(y):.0f}'
    return f'{ex}  {ny}'


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('saida')
    ap.add_argument('--pcf', nargs='+', required=True)
    ap.add_argument('--vp', default='420,345')
    ap.add_argument('--vista', required=True)
    ap.add_argument('--giro', type=float, default=0.0)
    ap.add_argument('--escala', type=float, default=200.0)
    ap.add_argument('--layout', default='Title Block')
    ap.add_argument('--area', default='21,116,819,573', help='área útil do papel x0,y0,x1,y1 (fora do carimbo)')
    ap.add_argument('--spec', default='PAG-AU150')
    ap.add_argument('--min-trecho', type=float, default=5000.0)
    ap.add_argument('--cortes', default='', help='<base>.cortes.json do cortes_elevacoes.py: marcas de corte na planta')
    a = ap.parse_args()
    vp = tuple(float(v) for v in a.vp.split(','))
    vista = tuple(float(v) for v in a.vista.split(','))
    x0, y0, x1, y1 = (float(v) for v in a.area.split(','))
    P = Papel(vp, vista, a.giro, a.escala)
    S = Saida(a.layout)
    S.l.append('(if (not (tblsearch "STYLE" "PAGANOT")) (entmake (list \'(0 . "STYLE") \'(100 . "AcDbSymbolTableRecord") \'(100 . "AcDbTextStyleTableRecord") \'(2 . "PAGANOT") \'(70 . 0) \'(40 . 0.0) \'(41 . 0.9) \'(50 . 0.0) \'(71 . 0) \'(42 . 2.5) \'(3 . "arial.ttf") \'(4 . ""))))')
    for nome, cor in (('PAG-ANOT', 7), ('PAG-PU', 7)):
        S.l.append(f'(if (not (tblsearch "LAYER" "{nome}")) (entmake (list \'(0 . "LAYER") \'(100 . "AcDbSymbolTableRecord") \'(100 . "AcDbLayerTableRecord") \'(2 . "{nome}") \'(70 . 0) \'(62 . {cor}) \'(6 . "Continuous"))))')

    linhas = {}
    for f in a.pcf:
        n, comps = ler_pcf(f)
        linhas[n] = comps
    resumo = []
    n_pu = 0
    oc = Ocupado()
    # ponto de uso: engate camlock (água, PRJ0001); sem camlock no modelo (rede roscada de ar, PRJ0001 06/11/2026) =
    # válvula com uma extremidade na ponta livre (END-POSITION-NULL do PCF)
    tem_camlock = any(c['item'].startswith('PAG-CAMLOCK') for comps in linhas.values() for c in comps)

    def k3(e):
        return (round(e[0]), round(e[1]), round(e[2]))

    def pontos_uso(comps):
        if tem_camlock:
            return [c for c in comps if c['item'].startswith('PAG-CAMLOCK') and c['ep']]
        livres = {k3(e) for c in comps if c['tipo'] == 'END-POSITION-NULL' for e in c['ep']}
        return [c for c in comps if c['tipo'] == 'VALVE' and not c['cont'] and c['ep'] and any(k3(e) in livres for e in c['ep'])]
    # o que já está no papel: tubos (todas as linhas) e pontos de uso; os textos desviam disso e uns dos outros
    for n, comps in linhas.items():
        for c in comps:
            if c['tipo'] == 'PIPE' and len(c['ep']) >= 2 and not c['cont']:
                (ax_, ay_), (bx_, by_) = P.pt(*c['ep'][0][:2]), P.pt(*c['ep'][1][:2])
                oc.add((min(ax_, bx_) - 0.4, min(ay_, by_) - 0.4, max(ax_, bx_) + 0.4, max(ay_, by_) + 0.4), texto=False)
        for c in pontos_uso(comps):
            px, py = P.pt(sum(e[0] for e in c['ep']) / len(c['ep']), sum(e[1] for e in c['ep']) / len(c['ep']))
            oc.add((px - 1.4, py - 1.4, px + 1.4, py + 1.4), texto=False)
    # 1) chamadas: início do sistema (bocal da bomba) e início das derivações (ligação com outra linha)
    def chamada(px, py, tA, tB):
        wtx = max(larg_texto(tA, 1.8), larg_texto(tB, 1.6)) + 1
        for dx, dy in ((8, 9), (-8 - wtx, 9), (8, -12), (-8 - wtx, -12), (14, 16), (-14 - wtx, 16), (14, -19),
                       (-14 - wtx, -19), (20, 24), (-20 - wtx, 24), (20, -27), (-20 - wtx, -27)):
            tx, ty = px + dx, py + dy
            bA = caixa_texto(tx, ty, tA, 1.8, 0, 'BL', 0.4)
            bB = caixa_texto(tx, ty - 0.8, tB, 1.6, 0, 'TL', 0.4)
            xe = tx - 1 if dx > 0 else tx + wtx
            xf = tx + wtx if dx > 0 else tx - 1
            cham = [(px, py), (xe, ty - 0.4), (xf, ty - 0.4)]
            if oc.livre(bA, bB) and oc.chamada_livre(cham) and x0 < tx and tx + wtx < x1:
                S.linha(cham, 'PAG-ANOT')
                S.texto(tx, ty, tA, 1.8, 0, 'BL')
                S.texto(tx, ty - 0.8, tB, 1.6, 0, 'TL')
                oc.add(bA, bB)
                oc.add_chamada(cham)
                return True
        return False

    # ponta livre do tubo de maior DN da linha principal = início do sistema (ex.: bocal da bomba)
    from pag_projeto import cfg, faixa, principal
    dnmax = max((e[3] for comps in linhas.values() for c in comps if c['tipo'] == 'PIPE' for e in c['ep']), default=0)
    pontas3 = {tuple(round(v, 1) for v in e[:3]) for comps in linhas.values() for c in comps
               if c['tipo'] == 'PIPE' and not c['cont'] for e in c['ep'] if e[3] >= dnmax}
    inicio = next((c for c in linhas.get(principal(linhas), []) if c['tipo'] == 'END-POSITION-NULL' and c['ep']
                   and tuple(round(v, 1) for v in c['ep'][0][:3]) in pontas3), None)
    if inicio is None and not tem_camlock:
        # rede roscada: a alimentação é uma ponta livre numa UNIÃO (não num tubo) do maior DN da linha principal
        pontas_q = {tuple(round(v, 1) for v in e[:3]) for c in linhas.get(principal(linhas), [])
                    if c['tipo'] not in ('PIPE', 'VALVE', 'WELD', 'END-POSITION-NULL') and not c['cont'] for e in c['ep'] if e[3] >= dnmax}
        inicio = next((c for c in linhas.get(principal(linhas), []) if c['tipo'] == 'END-POSITION-NULL' and c['ep']
                       and tuple(round(v, 1) for v in c['ep'][0][:3]) in pontas_q), None)
    if inicio is not None:
        ex, ey, ez = inicio['ep'][0][:3]
        px, py = P.pt(ex, ey)
        chamada(px, py, 'INÍCIO DO SISTEMA - ' + cfg()['origemSistema'], f'{coord_txt(ex, ey)}  EL {ez:+.0f}')
    for n in sorted(linhas):
        if n == principal(linhas):
            continue
        for c in linhas[n]:
            if c['tipo'] == 'END-CONNECTION-PIPELINE' and c['ep']:
                ex, ey = c['ep'][0][0], c['ep'][0][1]
                px, py = P.pt(ex, ey)
                chamada(px, py, f'INÍCIO {n}', coord_txt(ex, ey))
                break
    # 2) trechos (mais longos primeiro): nome da linha de um lado do tubo, elevação do outro; o texto tem de caber
    #    no trecho (senão a forma curta, sem a spec; senão fica sem rótulo: a linha tem rótulo em outros trechos)
    for n in sorted(linhas):
        comps = linhas[n]
        dns = sorted({ep[3] for c in comps if c['tipo'] == 'PIPE' and not c['cont'] for ep in c['ep'] if ep[3] > 0})
        resumo.append((n, dns))
        for eixo, fixo, z, dn, ini, fim in sorted(trechos(comps), key=lambda r: r[4] - r[5]):
            L = fim - ini
            if L < a.min_trecho:
                continue
            nlab = 1 + int(L // 45000)
            Lp = L / nlab / a.escala   # comprimento de cada parte no papel (mm)
            t2 = f'EL {z[0]:+.0f} A {z[1]:+.0f}' if isinstance(z, tuple) else f'EL {z:+.0f}'
            opcoes = [t for t in (f'{n}-{pol(dn)}-{a.spec}', f'{n}-{pol(dn)}') if max(larg_texto(t, 1.8), larg_texto(t2, 1.6)) + 2 <= Lp]
            if not opcoes:
                continue
            for k in range(nlab):
                feito = False
                for t1 in opcoes:
                    w = max(larg_texto(t1, 1.8), larg_texto(t2, 1.6))
                    for frac in (0.5, 0.35, 0.65, 0.2, 0.8, 0.1, 0.9):
                        # o texto inteiro dentro do trecho
                        if (Lp * frac < w / 2 + 1) or (Lp * (1 - frac) < w / 2 + 1):
                            continue
                        m = ini + L * (k + frac) / nlab
                        wx, wy = (m, fixo) if eixo == 'X' else (fixo, m)
                        px, py = P.pt(wx, wy)
                        qx, qy = P.pt(wx + (1 if eixo == 'X' else 0), wy + (1 if eixo == 'Y' else 0))
                        ang = math.degrees(math.atan2(qy - py, qx - px))
                        if ang > 90.001 or ang <= -90:
                            ang += 180 if ang <= -90 else -180
                        nx, ny = -math.sin(math.radians(ang)), math.cos(math.radians(ang))
                        if not (x0 + 15 < px < x1 - 15 and y0 + 6 < py < y1 - 6):
                            continue
                        for lado in (1, -1):
                            p1 = (px + lado * nx * 1.2, py + lado * ny * 1.2, 'BC' if lado > 0 else 'TC')
                            p2 = (px - lado * nx * 1.2, py - lado * ny * 1.2, 'TC' if lado > 0 else 'BC')
                            b1 = caixa_texto(p1[0], p1[1], t1, 1.8, ang, p1[2], 0.3)
                            b2 = caixa_texto(p2[0], p2[1], t2, 1.6, ang, p2[2], 0.3)
                            if oc.livre(b1, b2):
                                S.texto(p1[0], p1[1], t1, 1.8, ang, p1[2])
                                S.texto(p2[0], p2[1], t2, 1.6, ang, p2[2])
                                oc.add(b1, b2)
                                feito = True
                                break
                        if feito:
                            break
                    if feito:
                        break
        # pontos de uso (engate camlock; na rede roscada, válvula na ponta livre)
        for c in pontos_uso(comps):
            ex = sum(e[0] for e in c['ep']) / len(c['ep'])
            ey = sum(e[1] for e in c['ep']) / len(c['ep'])
            px, py = P.pt(ex, ey)
            S.circulo(px, py, 1.1, 'PAG-PU')
            n_pu += 1
    # norte (o norte do modelo, +Y, girado como a vista)
    nx0, ny0 = x0 + 22, y1 - 22
    dxn, dyn = P.pt(0, 1)[0] - P.pt(0, 0)[0], P.pt(0, 1)[1] - P.pt(0, 0)[1]
    k = 12 / math.hypot(dxn, dyn)
    ux, uy = dxn * k, dyn * k
    S.circulo(nx0, ny0, 13, 'PAG-ANOT')
    S.linha([(nx0 - ux, ny0 - uy), (nx0 + ux, ny0 + uy)], 'PAG-ANOT')
    S.linha([(nx0 + ux, ny0 + uy), (nx0 + ux * 0.45 - uy * 0.25, ny0 + uy * 0.45 + ux * 0.25), (nx0 + ux * 0.45 + uy * 0.25, ny0 + uy * 0.45 - ux * 0.25)], 'PAG-ANOT', True, 0.6)
    S.texto(nx0 + ux * 1.45, ny0 + uy * 1.45, 'N', 4.0, 0, 'MC')

    # título da vista e escala gráfica, abaixo da viewport
    S.texto((x0 + x1) / 2, y0 + 18, 'PLANTA GERAL DE TUBULAÇÃO', 5.0, 0, 'BC')
    S.texto((x0 + x1) / 2, y0 + 15, f'ESC. 1:{a.escala:.0f}', 3.0, 0, 'TC')
    bx, by, passo = (x0 + x1) / 2 - 50, y0 + 6, 10000 / a.escala
    for i in range(4):
        S.linha([(bx + i * passo, by), (bx + (i + 1) * passo, by), (bx + (i + 1) * passo, by + 1.5), (bx + i * passo, by + 1.5)], 'PAG-ANOT', True, 0.0 if i % 2 else 1.5)
    for i in range(5):
        S.texto(bx + i * passo, by - 1.0, f'{i * 10}', 1.8, 0, 'TC')
    S.texto(bx + 4 * passo + 3, by + 0.75, 'm', 1.8, 0, 'ML')

    # cortes (cortes_elevacoes.py): traço grosso nas pontas da linha de corte, seta no sentido de observação, letra e folha
    doc_cortes = ''
    if a.cortes and os.path.exists(a.cortes):
        import json
        import sys
        sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
        from cortes_elevacoes import marca_ponta, tracejado_ponto
        dados = json.load(open(a.cortes, encoding='utf-8'))
        doc_cortes = dados.get('numero', '')
        o0 = P.pt(0.0, 0.0)
        for c in dados['cortes']:
            A, B = P.pt(*c['A']), P.pt(*c['B'])
            o1 = P.pt(*c['olhar'])
            ol = (o1[0] - o0[0], o1[1] - o0[1])
            L = math.hypot(*ol) or 1.0
            ol = (ol[0] / L, ol[1] / L)
            dx, dy = B[0] - A[0], B[1] - A[1]
            Lc = math.hypot(dx, dy) or 1.0
            for P0, u in ((A, (-dx / Lc, -dy / Lc)), (B, (dx / Lc, dy / Lc))):
                # afasta a marca da ponta até achar lugar livre de textos e tubos (com traço-ponto até a ponta)
                for ext in (0, 3, 6, 10, 14, 19, 25, 32):
                    Q = (P0[0] + u[0] * ext, P0[1] + u[1] * ext)
                    cx_ = marca_ponta(S, Q, u, ol, c['letra'], 0.5, 3.0, f"FL. {c['folha']}", so_caixa=True)
                    if x0 < cx_[0] and cx_[2] < x1 and y0 < cx_[1] and cx_[3] < y1 and oc.livre(cx_):
                        break
                else:
                    Q = P0
                if ext and Q is not P0:
                    tracejado_ponto(S, P0, Q)
                cx_ = marca_ponta(S, Q, u, ol, c['letra'], 0.5, 3.0, f"FL. {c['folha']}")
                oc.add(cx_)

    # legenda e notas (faixa de cima, à direita)
    lx, ly = x1 - 235, y1 - 6
    S.texto(lx, ly, 'LISTA DE LINHAS', 2.5, 0, 'TL')
    yy = ly - 5
    for n, dns in resumo:
        S.texto(lx, yy, n, 2.0, 0, 'TL')
        S.texto(lx + 32, yy, ' / '.join(pol(d) for d in dns), 2.0, 0, 'TL')
        yy -= 3.6
    S.circulo(lx + 1.1, yy - 1.0, 1.1, 'PAG-PU')
    S.texto(lx + 4, yy, (f'PONTO DE USO - ENGATE RÁPIDO 1" ({n_pu})' if tem_camlock else
                         f'PONTO DE USO - VÁLVULA ESFERA NA PONTA LIVRE ({n_pu})'), 2.0, 0, 'TL')
    nx_, ny_ = lx + 85, ly
    notas = ['NOTAS', '1. COORDENADAS E ELEVAÇÕES EM mm, NA LINHA DE CENTRO DOS TUBOS.',
             '2. L/O = LESTE/OESTE (X); N/S = NORTE/SUL (Y).',
             f'3. ESPECIFICAÇÃO DE TUBULAÇÃO {a.spec}; SERVIÇO: {cfg()["servico"]}.',
             '4. DETALHES DE FABRICAÇÃO E MONTAGEM: VER ISOMÉTRICOS',
             f'    {faixa(linhas)}.',
             '5. ELEVAÇÃO INDICADA NO TRECHO HORIZONTAL; MUDANÇAS DE NÍVEL',
             '    CONFORME ISOMÉTRICOS E CORTES.']
    if doc_cortes:
        notas += [f'6. CORTES (A-A, B-B...): VER {doc_cortes} (FL. = FOLHA).']
    for i, t in enumerate(notas):
        S.texto(nx_, ny_ - i * 3.6, t, 2.5 if i == 0 else 2.0, 0, 'TL')

    open(a.saida, 'w', encoding='utf-8').write('\n'.join(S.l) + '\n')
    print(f'{a.saida}: {len(S.l)} expressões; {n_pu} pontos de uso; linhas: {", ".join(n for n, _ in resumo)}')


if __name__ == '__main__':
    main()
