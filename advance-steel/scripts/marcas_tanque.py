# -*- coding: utf-8 -*-
"""
Marcas do arranjo geral do TANQUE com linha de chamada (30/10/2026).

Pedido do usuário: as marcas nativas do AS (1..19) ficavam soltas, sobrepostas e sem chamada até a peça, e nem batiam com o QUADRO DE MARCAS
(1000..1015). Aqui cada marca do quadro ganha um balão FORA da vista, com linha de chamada terminando num ponto que está DENTRO da projeção real
da peça (malha do RMV1T_GEOMETRIA; viga curva = arco; sem malha = caixa).

Uso: marcas_tanque.py <pasta do arranjo> <itens.json>
  pasta do arranjo : arranjo_vistas.json, geometria_modelo.json, bbox_modelo.json (gravados pelo arranjo)
  itens.json       : {"itens": {"<handle COM>": "<marca do quadro>"}}  (handle COM = handle do AS + 1; é o que as caixas e a geometria usam)
                     opcional "so_marcas": [...] (arranjo da plataforma, conjuntos_df.py): só essas marcas ganham balão
Saída: <pasta>/marcas_ops.json  [{arquivo, ops}]  para o desenhista (DesenharOps, camada PAG-MARCAS); resumo no stdout.
Vistas tratadas: planta, sul, oeste (a isométrica não leva marca).
"""
import json
import math
import os
import sys

ALT_TXT = 2.5            # altura do número (mm de papel)
H_BAL = 5.6              # altura do balão
FOLGA_BAL = 1.6          # vão mínimo entre balões vizinhos
DIST_VISTA = 9.0         # do conteúdo da vista até a borda do balão mais perto
CHANFRO = 1.6
TIPOS = ('planta', 'sul', 'oeste')
# faixas de y (papel) onde a coluna da direita não pode pôr balão: nível "EL." da elevação lateral (linha tracejada + texto)
FOLGA_NIVEL = 4.5
ANG_MIN, ANG_MAX = -35.0, 150.0       # planta: arco dos balões (as cotas ficam à esquerda e embaixo da planta)
ANG_ABRE = 215.0                       # se não couberem no arco, abre até aqui (esquerda, acima das cotas de baixo)

_W = dict(zip("0123456789", [556] * 10))


def larg_txt(txt, alt=ALT_TXT):
    return sum(_W.get(ch, 600) for ch in txt) / 1000.0 * alt / 0.716


def ler(pasta, nome, padrao=None):
    p = os.path.join(pasta, nome)
    if not os.path.exists(p):
        return padrao
    with open(p, encoding='utf-8-sig') as f:
        return json.load(f)


def mapeador(v):
    """Modelo -> papel: o mesmo do anotar_arranjo.py (centro da geometria desenhada = centro da caixa projetada do modelo)."""
    s = float(v['escala'])
    ex, ey, mod, geo = v['ex'], v['ey'], v['mod'], v.get('geo') or v['caixa']
    gc = ((geo[0] + geo[2]) / 2, (geo[1] + geo[3]) / 2)
    mc = ((mod[0] + mod[2]) / 2, (mod[1] + mod[3]) / 2)

    def f(p):
        u = sum(p[i] * ex[i] for i in range(3))
        w = sum(p[i] * ey[i] for i in range(3))
        return (round(gc[0] + (u - mc[0]) / s, 4), round(gc[1] + (w - mc[1]) / s, 4))
    return f


def pontos_da_peca(o, f, caixa):
    """Pontos (papel) que estão DENTRO da projeção da peça: centros das faces da malha; arco da viga curva; sem malha, a caixa."""
    pts = []
    v, fa = o.get('corpo_v'), o.get('corpo_f')
    if v and fa:
        for face in fa:
            q = [f(v[i]) for i in face if 0 <= i < len(v)]
            if len(q) >= 3:
                pts.append((sum(a[0] for a in q) / len(q), sum(a[1] for a in q) / len(q)))
    elif o.get('cls') == 'BentBeam' and o.get('arco_c'):
        c, r = o['arco_c'], float(o['arco_r'])
        for k in range(0, 360, 5):
            a = math.radians(k)
            pts.append(f((c[0] + r * math.cos(a), c[1] + r * math.sin(a), c[2])))
    elif o.get('contorno'):
        q = [f(p) for p in o['contorno']]
        pts.extend(q)
        pts.append((sum(a[0] for a in q) / len(q), sum(a[1] for a in q) / len(q)))
    if not pts and caixa and o.get('ini') and o.get('fim') and not o.get('eixo_pts'):
        # 12/11/2026 (plataforma 1010, balões alinhados): perfil RETO sem malha só tinha o centro da caixa - a chamada de uma viga saía
        # sempre do meio do vão, mesmo com o balão na coluna ao lado da ponta dela. Pontos ao longo do perfil, pelo centro da caixa
        # (o centro de um prisma reto), de ponta a ponta: a chamada sai da ponta voltada para o balão
        try:
            c = [(caixa['min'][i] + caixa['max'][i]) / 2 for i in range(3)]
            d = [float(o['fim'][i]) - float(o['ini'][i]) for i in range(3)]
            pts = [f([c[i] + (t - 0.5) * d[i] for i in range(3)]) for t in (0.08, 0.3, 0.5, 0.7, 0.92)]
        except (TypeError, ValueError, IndexError, KeyError):
            pts = []
    if not pts and caixa:
        q = [f((caixa['min'][0] if k & 1 else caixa['max'][0], caixa['min'][1] if k & 2 else caixa['max'][1], caixa['min'][2] if k & 4 else caixa['max'][2])) for k in range(8)]
        pts.append(((min(a[0] for a in q) + max(a[0] for a in q)) / 2, (min(a[1] for a in q) + max(a[1] for a in q)) / 2))
    return pts


def atribui(alvos, slots, minimo):
    """Posição de cada alvo entre as `slots` (ordenadas): menor soma dos quadrados dos deslocamentos, sem trocar a ordem e com `minimo` entre
    vizinhos (programação dinâmica, O(n*m)). Devolve as posições na ordem de entrada; None se não couber."""
    n, m = len(alvos), len(slots)
    if n == 0:
        return []
    ordem = sorted(range(n), key=lambda i: alvos[i])
    inf = float('inf')
    custo = [[inf] * m for _ in range(n)]
    veio = [[-1] * m for _ in range(n)]
    for j in range(m):
        custo[0][j] = (alvos[ordem[0]] - slots[j]) ** 2
    for i in range(1, n):
        melhor, arg, k = inf, -1, 0
        for j in range(m):
            while k < m and slots[k] <= slots[j] - minimo + 1e-9:     # vizinhos anteriores que cabem antes do slot j
                if custo[i - 1][k] < melhor:
                    melhor, arg = custo[i - 1][k], k
                k += 1
            if arg >= 0:
                custo[i][j] = melhor + (alvos[ordem[i]] - slots[j]) ** 2
                veio[i][j] = arg
    j = min(range(m), key=lambda j: custo[n - 1][j])
    if custo[n - 1][j] == inf:
        return None
    pos = [0.0] * n
    for i in range(n - 1, -1, -1):
        pos[ordem[i]] = slots[j]
        j = veio[i][j]
    return pos


def faixa(lo, hi, passo=0.5):
    n = int(round((hi - lo) / passo))
    return [lo + k * passo for k in range(n + 1)]


def balao(cx, cy, txt):
    """Octógono alongado (o balão das marcas do AS) com o número no centro: ([poli, texto], meia-largura)."""
    w = max(7.0, larg_txt(txt) + 3.4)
    h2, w2, c = H_BAL / 2, w / 2, CHANFRO
    pts = [[cx - w2 + c, cy + h2], [cx + w2 - c, cy + h2], [cx + w2, cy + h2 - c], [cx + w2, cy - h2 + c],
           [cx + w2 - c, cy - h2], [cx - w2 + c, cy - h2], [cx - w2, cy - h2 + c], [cx - w2, cy + h2 - c]]
    return [{'op': 'poli', 'pts': [[round(a, 2), round(b, 2)] for a, b in pts]},
            {'op': 'texto', 'x': round(cx, 2), 'y': round(cy, 2), 'txt': txt, 'alt': ALT_TXT, 'anexo': 5}], w2


def ponta_no_balao(bx, by, w2, ax, ay):
    """Ponto da borda do balão (retângulo w2 x H/2) voltado para o ponto (ax, ay): onde a linha de chamada encosta."""
    dx, dy = ax - bx, ay - by
    if abs(dx) < 1e-9 and abs(dy) < 1e-9:
        return bx, by
    t = min(w2 / abs(dx) if abs(dx) > 1e-9 else float('inf'), (H_BAL / 2) / abs(dy) if abs(dy) > 1e-9 else float('inf'))
    return bx + dx * t, by + dy * t


def marcas_da_vista(v, geometria, caixas, itens, nivel_y=()):
    """Operações das marcas de UMA vista (planta/sul/oeste). Devolve (ops, resumo). Planta: balões em arco ao redor do tanque (chamadas radiais,
    só nos ângulos sem cota); elevações: coluna à direita e fileira em cima. A chamada acaba num ponto DENTRO da projeção da peça."""
    f = mapeador(v)
    ct = list(v.get('conteudo') or v.get('geo') or v['caixa'])
    por_item = {}
    for o in geometria:
        marca = itens.get(o['h'])
        if marca is None:
            continue
        pts = pontos_da_peca(o, f, caixas.get(o['h']))
        if pts:
            por_item.setdefault(marca, []).append(pts)
    todos = [p for ins in por_item.values() for pts in ins for p in pts]
    larg = {m: balao(0, 0, m)[1] * 2 for m in por_item}
    ops, resumo = [], {}

    def emite(marca, p, bx, by):
        op_b, w2 = balao(bx, by, marca)
        ex, ey = ponta_no_balao(bx, by, w2, p[0], p[1])
        ops.append({'op': 'linha', 'p1': [round(p[0], 2), round(p[1], 2)], 'p2': [round(ex, 2), round(ey, 2)]})
        ops.append({'op': 'circulo', 'c': [round(p[0], 2), round(p[1], 2)], 'r': 0.55})
        ops.extend(op_b)
        resumo[marca] = {'balao': [round(bx, 2), round(by, 2)], 'ponta': [round(p[0], 2), round(p[1], 2)], 'meia_larg': round(w2, 2)}

    if v['tipo'] == 'planta' and todos:
        cx0 = (min(a[0] for a in todos) + max(a[0] for a in todos)) / 2
        cy0 = (min(a[1] for a in todos) + max(a[1] for a in todos)) / 2
        raio = max(math.hypot(a[0] - cx0, a[1] - cy0) for a in todos)
        wmax = max(larg.values())
        rb = raio + DIST_VISTA + wmax / 2
        minimo = math.degrees((wmax + FOLGA_BAL) / rb) + 0.5      # corda mínima entre balões vizinhos, em graus
        marcas, alvos, pontas, estendidas = [], [], [], []
        for marca, ins in sorted(por_item.items()):
            todos_i = [a for pts in ins for a in pts]
            # peça estendida (anel, virola, cone): pontos externos em mais de 100 graus do contorno; não tem ângulo "natural"
            graus = sorted(math.degrees(math.atan2(a[1] - cy0, a[0] - cx0)) % 360 for a in todos_i if math.hypot(a[0] - cx0, a[1] - cy0) >= 0.55 * raio)
            vao = max((b - a for a, b in zip(graus, graus[1:] + [graus[0] + 360])), default=360) if graus else 360
            if len(graus) >= 3 and 360 - vao > 100:
                estendidas.append(marca)
                marcas.append(marca); alvos.append(None); pontas.append(None)
                continue
            # ponta = ponto da peça mais externo (de qualquer instância), na direção radial
            p = max(todos_i, key=lambda a: math.hypot(a[0] - cx0, a[1] - cy0))
            ang = math.degrees(math.atan2(p[1] - cy0, p[0] - cx0))
            ang = ang if ang > -90 else ang + 360
            ang = min(max(ang, ANG_MIN), ANG_MAX)               # ângulo fora do arco permitido (cotas): encosta na ponta do arco
            marcas.append(marca); alvos.append(ang); pontas.append(p)
        for k, marca in enumerate(estendidas):                   # peças estendidas: alvos espalhados no arco; a chamada vai ao ponto delas mais perto do balão
            alvos[marcas.index(marca)] = ANG_MIN + (k + 0.5) * (ANG_MAX - ANG_MIN) / len(estendidas)
        angs = atribui(alvos, faixa(ANG_MIN, ANG_MAX, 0.5), minimo) or atribui(alvos, faixa(ANG_MIN, ANG_ABRE, 0.5), minimo)
        if angs is None:
            raise RuntimeError('marcas da planta não cabem ao redor do tanque')
        for marca, p, a in zip(marcas, pontas, angs):
            bx, by = cx0 + rb * math.cos(math.radians(a)), cy0 + rb * math.sin(math.radians(a))
            if p is None:
                p = min((q for pts in por_item[marca] for q in pts if math.hypot(q[0] - cx0, q[1] - cy0) >= 0.55 * raio), key=lambda q: math.hypot(q[0] - bx, q[1] - by))
            emite(marca, p, bx, by)
        return ops, resumo
    # elevações: lado mais perto (cima / dir) e ponto mais externo da peça nesse lado
    lados = []
    for marca, ins in por_item.items():
        melhor = None
        for lado in ('cima', 'dir'):
            for pts in ins:
                cen = (sum(b[0] for b in pts) / len(pts), sum(b[1] for b in pts) / len(pts))
                if lado == 'dir':
                    p = max(pts, key=lambda a: (round(a[0], 1), -abs(a[1] - cen[1])))
                    d = ct[2] - p[0]
                else:
                    p = max(pts, key=lambda a: (round(a[1], 1), -abs(a[0] - cen[0])))
                    d = ct[3] - p[1]
                if melhor is None or d < melhor[0] - 1e-9:
                    melhor = (d, lado, p)
        lados.append((marca,) + melhor[1:])
    colunas = [(m, p) for m, lado, p in lados if lado == 'dir']
    fileira = [(m, p) for m, lado, p in lados if lado == 'cima']
    if colunas:
        livres = [y for y in faixa(ct[1] - 2, ct[3] + 14, 0.5) if all(abs(y - ny) >= FOLGA_NIVEL + H_BAL / 2 for ny in nivel_y)]
        ys = atribui([p[1] for _, p in colunas], livres, H_BAL + FOLGA_BAL)
        if ys is None:
            raise RuntimeError('marcas da coluna não cabem ao lado da vista ' + v['tipo'])
        xb = ct[2] + DIST_VISTA + max(larg[m] for m, _ in colunas) / 2
        for (m, p), y in zip(colunas, ys):
            emite(m, p, xb, y)
    if fileira:
        passo = max(larg[m] for m, _ in fileira) + FOLGA_BAL
        xs = atribui([p[0] for _, p in fileira], faixa(ct[0] - 4, ct[2] + 40, 0.5), passo)
        if xs is None:
            raise RuntimeError('marcas da fileira não cabem acima da vista ' + v['tipo'])
        yb = ct[3] + DIST_VISTA + H_BAL / 2
        for (m, p), x in zip(fileira, xs):
            emite(m, p, x, yb)
    return ops, resumo


# ------------------------------------------------------------------------------------------------------------------------------------
# 31/10/2026 (plataforma, usuário: "igual tanque mesmo", "não precisa ficar tudo em uma fileira só", "deixe elas otimizadas a
# localização delas"): modo OTIMIZADO. Cada marca ganha UM balão por vista com chamada até um ponto DENTRO da projeção da peça (como
# no tanque), mas o balão vai para o lugar livre mais perto da peça, em qualquer direção, em vez de uma coluna/fileira fora da vista.
# Livre = sem aço desenhado (faces projetadas da malha), sem anotação do fluxo (cotas, eixos, níveis, títulos, máscaras), sem cota do
# AS, fora das outras vistas e da coluna das tabelas, sem outro balão; a chamada não atravessa outro balão. Custo = comprimento da
# chamada (+ cruzamentos com outras chamadas). Marcas com menos lugares livres escolhem primeiro. Sem lugar: coluna/fileira do tanque.
DISTS = (6.0, 8.5, 11.5, 15.0, 19.0, 24.0, 30.0)
ANGS = tuple(range(0, 360, 20))
FOLGA_OBST = 0.8
AREA_FOLHA = (27.0, 76.0, 600.0, 581.0)      # área útil A1 sem a coluna das tabelas (x >= 610) e acima do carimbo


def _seg_cruza_caixa(a, b, r):
    """Segmento a-b passa por dentro da caixa r = (x0, y0, x1, y1)? (Liang-Barsky)"""
    t0, t1, dx, dy = 0.0, 1.0, b[0] - a[0], b[1] - a[1]
    for p, q in ((-dx, a[0] - r[0]), (dx, r[2] - a[0]), (-dy, a[1] - r[1]), (dy, r[3] - a[1])):
        if abs(p) < 1e-12:
            if q < 0:
                return False
        else:
            t = q / p
            if p < 0:
                t0 = max(t0, t)
            else:
                t1 = min(t1, t)
            if t0 > t1:
                return False
    return True


def _dentro_poli(pt, poli):
    x, y, d = pt[0], pt[1], False
    for i in range(len(poli)):
        (x1, y1), (x2, y2) = poli[i], poli[i - 1]
        if (y1 > y) != (y2 > y) and x < (x2 - x1) * (y - y1) / ((y2 - y1) or 1e-12) + x1:
            d = not d
    return d


def _poli_cruza_caixa(poli, r):
    if any(r[0] <= p[0] <= r[2] and r[1] <= p[1] <= r[3] for p in poli):
        return True
    if len(poli) >= 3 and _dentro_poli(((r[0] + r[2]) / 2, (r[1] + r[3]) / 2), poli):
        return True
    return any(_seg_cruza_caixa(poli[i - 1], poli[i], r) for i in range(len(poli)))


def _segs_cruzam(a, b, c, d):
    def o(p, q, r):
        return (q[0] - p[0]) * (r[1] - p[1]) - (q[1] - p[1]) * (r[0] - p[0])
    return o(a, b, c) * o(a, b, d) < 0 and o(c, d, a) * o(c, d, b) < 0


class _Grade:
    """Índice espacial simples (células de 10 mm) dos obstáculos: polígonos, segmentos e caixas no papel."""
    def __init__(self):
        self.cel, self.itens = {}, []

    def _chaves(self, r):
        for i in range(int(math.floor(r[0] / 10)), int(math.floor(r[2] / 10)) + 1):
            for j in range(int(math.floor(r[1] / 10)), int(math.floor(r[3] / 10)) + 1):
                yield (i, j)

    def poe(self, tipo, geo):
        pts = geo if tipo in ('poli', 'seg') else [(geo[0], geo[1]), (geo[2], geo[3])]
        r = (min(p[0] for p in pts), min(p[1] for p in pts), max(p[0] for p in pts), max(p[1] for p in pts))
        k = len(self.itens)
        self.itens.append((tipo, geo, r))
        for c in self._chaves(r):
            self.cel.setdefault(c, []).append(k)

    def bate(self, r):
        vistos = set()
        for c in self._chaves(r):
            for k in self.cel.get(c, ()):
                if k in vistos:
                    continue
                vistos.add(k)
                tipo, geo, bb = self.itens[k]
                if bb[0] > r[2] or bb[2] < r[0] or bb[1] > r[3] or bb[3] < r[1]:
                    continue
                if tipo == 'caixa' or (tipo == 'seg' and _seg_cruza_caixa(geo[0], geo[1], r)) or (tipo == 'poli' and _poli_cruza_caixa(geo, r)):
                    return True
        return False


def _obstaculos_das_anotacoes(ops):
    """Caixas/segmentos das anotações do fluxo (arranjo_ops.json da folha): cotas, eixos, níveis, títulos, máscaras, balões de corrimão."""
    obs = []
    for o in ops:
        t = o.get('op')
        try:
            if t in ('linha',) and 'p1' in o:
                obs.append(('seg', [tuple(o['p1']), tuple(o['p2'])]))
            elif t == 'cota':
                p1, p2, pl = o['p1'], o['p2'], o['pl']
                if abs(p1[1] - p2[1]) < 1e-6 and o.get('rot', 0) == 0:           # horizontal: linha da cota + números acima dela
                    obs.append(('caixa', (min(p1[0], p2[0]) - 1, pl[1] - 1.5, max(p1[0], p2[0]) + 1, pl[1] + 4.5)))
                    obs.append(('seg', [(p1[0], p1[1]), (p1[0], pl[1])])); obs.append(('seg', [(p2[0], p2[1]), (p2[0], pl[1])]))
                else:                                                             # vertical
                    obs.append(('caixa', (pl[0] - 4.5, min(p1[1], p2[1]) - 1, pl[0] + 1.5, max(p1[1], p2[1]) + 1)))
                    obs.append(('seg', [(p1[0], p1[1]), (pl[0], p1[1])])); obs.append(('seg', [(p2[0], p2[1]), (pl[0], p2[1])]))
            elif t == 'circulo':
                c, r = o['c'], float(o['r'])
                obs.append(('caixa', (c[0] - r, c[1] - r, c[0] + r, c[1] + r)))
            elif t == 'tag':
                c = o['c']
                obs.append(('caixa', (c[0] - 4, c[1] - 3, c[0] + 4, c[1] + 3)))
            elif t in ('texto', 'titulo'):
                alt = float(o.get('alt', 5.0 if t == 'titulo' else 2.5))
                w = larg_txt(str(o.get('txt', '')), alt) + 2
                obs.append(('caixa', (o['x'] - w / 2, o['y'] - alt - (6 if t == 'titulo' else 0), o['x'] + w / 2, o['y'] + alt)))
            elif t == 'nivel':
                obs.append(('caixa', (o['x'] - 4, o['y'] - 4, o['x'] + 32, o['y'] + 9)))
            elif t == 'rotulo':                           # chamada com texto (rótulo dos chumbadores): o texto fica do lado oposto aos itens
                px, py = o['ponta']; alt = float(o.get('alt', 2.0)); w = larg_txt(str(o.get('l1', '')), alt) + 2
                esq = sum(i[0] for i in o['itens']) / len(o['itens']) > px
                obs.append(('caixa', (px - w, py - 1, px + 0.6, py + alt + 2) if esq else (px - 0.6, py - 1, px + w, py + alt + 2)))
                obs.extend(('seg', [tuple(i), (px, py)]) for i in o['itens'])
            elif t == 'mascara':
                obs.append(('caixa', (o['x0'], o['y0'], o['x1'], o['y1'])))
            elif t == 'poli' and o.get('pts'):
                pts = [tuple(p) for p in o['pts']]
                obs.extend(('seg', [pts[i - 1], pts[i]]) for i in range(1, len(pts)))
        except (KeyError, TypeError, ValueError, IndexError):
            continue
    return obs


# 12/11/2026 (plataforma 1010, DM-01, usuário: "está muito mal organizado as marcas dos itens, queria algo melhor"): modo ALINHADO
# (--alinhar, junto do --otimizar). Os balões ficam em FILEIRAS e COLUNAS em volta da vista: cada marca vai para o lado da vista de
# que a peça está mais perto (em cima, à direita, à esquerda; na planta também embaixo), todos os balões de um lado na MESMA linha,
# na ordem das peças (as chamadas de um lado não se cruzam), cada um na frente da sua peça quando cabe (chamada reta e curta), a
# chamada saindo da ponta da peça voltada para esse lado. A linha fica no primeiro afastamento da vista (7 a 29 mm) em que todos os
# balões do lado cabem sem pisar em cota, texto, eixo, nível nem outro balão. Peça do meio do desenho (a mais de PROF_ALINHAR do
# contorno) e lado sem lugar: o balão continua no lugar livre mais perto da peça (modo otimizado).
AFAST_ALINHAR = (7.0, 9.0, 11.0, 14.0, 18.0, 23.0, 29.0)
PROF_ALINHAR = 30.0      # mm de papel: peça mais funda que isto no desenho não vai para a fileira (a chamada riscaria o desenho)
DESVIO_ALINHAR = 45.0    # o balão anda no máximo isto ao longo da fileira para caber


def marcas_otimizadas(v, geometria, caixas, itens, anotacoes=(), outras_vistas=(), nivel_y=(), alinhar=False):
    """Operações das marcas de UMA vista no modo otimizado (planta, sul, oeste). Devolve (ops, resumo)."""
    f = mapeador(v)
    grade = _Grade()
    por_item = {}
    for o in geometria:
        v_, fa = o.get('corpo_v'), o.get('corpo_f')
        if v_ and fa:
            for face in fa:
                q = [f(v_[i]) for i in face if 0 <= i < len(v_)]
                if len(q) >= 2:
                    grade.poe('poli' if len(q) >= 3 else 'seg', q)
        elif o.get('cls') == 'BentBeam' and o.get('arco_c'):
            c, r = o['arco_c'], float(o['arco_r'])
            q = [f((c[0] + r * math.cos(math.radians(k)), c[1] + r * math.sin(math.radians(k)), c[2])) for k in range(0, 361, 10)]
            for i in range(1, len(q)):
                grade.poe('seg', [q[i - 1], q[i]])
        elif o['h'] in caixas:
            cx = caixas[o['h']]
            q = [f((cx['min'][0] if k & 1 else cx['max'][0], cx['min'][1] if k & 2 else cx['max'][1], cx['min'][2] if k & 4 else cx['max'][2])) for k in range(8)]
            grade.poe('caixa', (min(a[0] for a in q), min(a[1] for a in q), max(a[0] for a in q), max(a[1] for a in q)))
        marca = itens.get(o['h'])
        if marca is not None:
            pts = pontos_da_peca(o, f, caixas.get(o['h']))
            if pts:
                por_item.setdefault(marca, []).append(pts)
    for tipo, geo in anotacoes:
        grade.poe(tipo, geo)
    for r in v.get('cotas_as') or []:
        if r and len(r) == 4:
            grade.poe('caixa', tuple(r))
    for r in outras_vistas:
        grade.poe('caixa', tuple(r))
    for ny in nivel_y:                                   # linha tracejada e texto dos níveis EL. da lateral
        grade.poe('caixa', (v['caixa'][0], ny - 2.5, v['caixa'][2] + 40, ny + 9))
    geo = v.get('geo') or v['caixa']
    larg = {m: balao(0, 0, m)[1] * 2 for m in por_item}
    colocados, chamadas, ops, resumo = [], [], [], {}
    # 12/11/2026 (DM-01 da plataforma 1010): com a corrente de cotas entre níveis ao lado da elevação, o balão 17 foi para ALÉM das
    # cotas e a chamada dele riscava as duas linhas de cota. Chamada que atravessa cota, texto, bolha de eixo ou nível custa caro
    # (25 mm por anotação riscada): só acontece se não houver outro lugar
    caixas_anot = [tuple(g) for t_, g in anotacoes if t_ == 'caixa'] + [tuple(r) for r in (v.get('cotas_as') or []) if r and len(r) == 4]

    def caixa_balao(c, w, folga=0.0):
        return (c[0] - w / 2 - folga, c[1] - H_BAL / 2 - folga, c[0] + w / 2 + folga, c[1] + H_BAL / 2 + folga)

    def candidatos(marca, dists=DISTS, angs=ANGS):
        w = larg[marca]
        todos = [p for pts in por_item[marca] for p in pts]
        passo = max(1, len(todos) // 14)
        ancoras = todos[::passo][:14]
        out = []
        for p in ancoras:
            for d in dists:
                for a in angs:
                    c = (p[0] + (d + w / 2) * math.cos(math.radians(a)), p[1] + (d + H_BAL / 2) * math.sin(math.radians(a)))
                    rb = caixa_balao(c, w, FOLGA_OBST)
                    if rb[0] < AREA_FOLHA[0] or rb[2] > AREA_FOLHA[2] or rb[1] < AREA_FOLHA[1] or rb[3] > AREA_FOLHA[3]:
                        continue
                    if grade.bate(rb):
                        continue
                    ponta = ponta_no_balao(c[0], c[1], w / 2, p[0], p[1])
                    out.append((math.hypot(ponta[0] - p[0], ponta[1] - p[1]), c, p, ponta))
        out.sort(key=lambda t: t[0])
        return out

    cands = {m: candidatos(m) for m in por_item}
    sem_lugar = []

    def coloca(marca, lista):
        w, escolha = larg[marca], None
        for comp, c, p, ponta in lista:
            rb = caixa_balao(c, w, FOLGA_BAL / 2)
            if any(not (rb[2] < q[0] or rb[0] > q[2] or rb[3] < q[1] or rb[1] > q[3]) for q in colocados):
                continue
            if any(_seg_cruza_caixa(p, ponta, q) for q in colocados):
                continue
            if any(_seg_cruza_caixa(a, b, rb) for a, b in chamadas):
                continue
            custo = comp + 6.0 * sum(1 for a, b in chamadas if _segs_cruzam(p, ponta, a, b)) + 25.0 * sum(1 for q in caixas_anot if _seg_cruza_caixa(p, ponta, q))
            if escolha is None or custo < escolha[0]:
                escolha = (custo, c, p, ponta)
            if custo <= comp + 1e-9 and escolha[0] == custo:
                break                                      # lista em ordem de comprimento: sem cruzamento, o primeiro livre é o melhor
        if escolha is None:
            return False
        _, c, p, ponta = escolha
        fixa(marca, c, p, ponta)
        return True

    def fixa(marca, c, p, ponta):
        w = larg[marca]
        colocados.append(caixa_balao(c, w, FOLGA_BAL / 2))
        chamadas.append((p, ponta))
        op_b, w2 = balao(c[0], c[1], marca)
        ops.append({'op': 'linha', 'p1': [round(p[0], 2), round(p[1], 2)], 'p2': [round(ponta[0], 2), round(ponta[1], 2)]})
        ops.append({'op': 'circulo', 'c': [round(p[0], 2), round(p[1], 2)], 'r': 0.55})
        ops.extend(op_b)
        resumo[marca] = {'balao': [round(c[0], 2), round(c[1], 2)], 'ponta': [round(p[0], 2), round(p[1], 2)], 'meia_larg': round(w2, 2)}

    def alinha():
        """Fileiras e colunas em volta da vista (ver AFAST_ALINHAR). Devolve as marcas que ficaram alinhadas."""
        lados = ('cima', 'dir', 'esq', 'baixo') if v['tipo'] == 'planta' else ('cima', 'dir', 'esq')
        wmax = max(larg.values())

        def ancora(marca, lado):                           # ponto da peça mais para fora nesse lado (da instância mais perto dele)
            todas = []
            for pts in por_item[marca]:
                cen = (sum(a[0] for a in pts) / len(pts), sum(a[1] for a in pts) / len(pts))
                # entre os pontos da peça que chegam mais perto do lado (1,5 mm), o do MEIO dela: a viga que corre ao longo do lado
                # é apontada no meio do vão, a que chega de topo é apontada na ponta
                if lado == 'dir':
                    e = max(a[0] for a in pts); p = min((a for a in pts if a[0] >= e - 1.5), key=lambda a: abs(a[1] - cen[1])); d = geo[2] - p[0]
                elif lado == 'esq':
                    e = min(a[0] for a in pts); p = min((a for a in pts if a[0] <= e + 1.5), key=lambda a: abs(a[1] - cen[1])); d = p[0] - geo[0]
                elif lado == 'cima':
                    e = max(a[1] for a in pts); p = min((a for a in pts if a[1] >= e - 1.5), key=lambda a: abs(a[0] - cen[0])); d = geo[3] - p[1]
                else:
                    e = min(a[1] for a in pts); p = min((a for a in pts if a[1] <= e + 1.5), key=lambda a: abs(a[0] - cen[0])); d = p[1] - geo[1]
                tam = max(max(a[0] for a in pts) - min(a[0] for a in pts), max(a[1] for a in pts) - min(a[1] for a in pts))
                todas.append((d, p, tam))
            if not todas:
                return None
            # a marca é do CONJUNTO (perfil + chapinhas): só contam as peças GRANDES dele nesta vista (pelo menos metade da maior) -
            # a chapa de ligação da ponta passa 1 mm do perfil, e por ela a viga de baixo ia para a coluna do lado, apontada no
            # canto da vista. Entre as grandes que chegam perto desse lado (até 4 mm da que chega mais perto) vale a maior
            tmax = max(t[2] for t in todas)
            todas = [t for t in todas if t[2] >= 0.5 * tmax]
            dmin = min(t[0] for t in todas)
            d, p, _ = max((t for t in todas if t[0] <= dmin + 4.0), key=lambda t: (round(t[2], 1), -t[0]))
            return (d, p)

        def _tam(pts):
            return max(max(a[0] for a in pts) - min(a[0] for a in pts), max(a[1] for a in pts) - min(a[1] for a in pts))

        def grandes(marca):                                # pontos das peças grandes do conjunto nesta vista (como em ancora)
            tmax = max(_tam(pts) for pts in por_item[marca])
            return [a for pts in por_item[marca] if _tam(pts) >= 0.5 * tmax for a in pts]

        retangulos = {m: [(min(a[0] for a in pts) - 2.5, min(a[1] for a in pts) - 2.5, max(a[0] for a in pts) + 2.5, max(a[1] for a in pts) + 2.5)
                          for pts in por_item[m]] for m in por_item}

        def em_outra(marca, q):                            # o ponto cai em cima (2,5 mm) de peça de OUTRA marca?
            return any(r[0] <= q[0] <= r[2] and r[1] <= q[1] <= r[3] for m2, rs in retangulos.items() if m2 != marca for r in rs)

        anc = {m: {l: ancora(m, l) for l in lados} for m in por_item}
        lado_de, conta = {}, {l: 0 for l in lados}
        # quem só tem um lado perto escolhe primeiro; peça que encosta em mais de um lado (viga de ponta a ponta) vai para o mais vazio
        def perto(m):
            dmin = min(anc[m][l][0] for l in lados)
            return [l for l in lados if anc[m][l][0] <= dmin + 1.5]
        for m in sorted(por_item, key=lambda m: (len(perto(m)), chave_num(m))):
            if min(anc[m][l][0] for l in lados) > PROF_ALINHAR:
                continue
            lado_de[m] = min(perto(m), key=lambda l: (conta[l], lados.index(l)))
            conta[lado_de[m]] += 1
        feitas = []
        fila = [(lado, [m for m in lado_de if lado_de[m] == lado]) for lado in lados]
        while fila:
            lado, ms = fila.pop(0)
            if not ms:
                continue
            vertical = lado in ('dir', 'esq')              # coluna: os balões variam em y
            k = 1 if vertical else 0
            alvos = [anc[m][lado][1][k] for m in ms]
            passo = (H_BAL if vertical else wmax) + FOLGA_BAL
            lo, hi = (geo[1] - 12, geo[3] + 12) if vertical else (geo[0] - 12, geo[2] + 12)
            melhor = None
            for afast in AFAST_ALINHAR:
                fixo = {'dir': geo[2] + afast + wmax / 2, 'esq': geo[0] - afast - wmax / 2,
                        'cima': geo[3] + afast + H_BAL / 2, 'baixo': geo[1] - afast - H_BAL / 2}[lado]
                centro = (lambda t: (fixo, t)) if vertical else (lambda t: (t, fixo))
                livres = []
                for t in faixa(lo, hi, 0.5):
                    rb = caixa_balao(centro(t), wmax, FOLGA_OBST)
                    if rb[0] < AREA_FOLHA[0] or rb[2] > AREA_FOLHA[2] or rb[1] < AREA_FOLHA[1] or rb[3] > AREA_FOLHA[3] or grade.bate(rb):
                        continue
                    rf = caixa_balao(centro(t), wmax, FOLGA_BAL / 2)
                    if any(not (rf[2] < q[0] or rf[0] > q[2] or rf[3] < q[1] or rf[1] > q[3]) for q in colocados):
                        continue
                    if any(_seg_cruza_caixa(a, b, rf) for a, b in chamadas):
                        continue
                    livres.append(t)
                pos = atribui(alvos, livres, passo) if len(livres) >= len(ms) else None
                if pos is None:
                    continue
                desvio = max(abs(a - t) for a, t in zip(alvos, pos))
                if desvio > DESVIO_ALINHAR:
                    continue
                # duas marcas apontando o MESMO ponto (frontal da plataforma 1010: o montante da escada passa na frente do pilar e os
                # balões 16 e 8 acabavam no mesmo lugar): uma delas aponta um ponto da peça dela que não esteja em cima de outra
                # peça marcada (o mais perto do balão) - a 2ª, ou a 1ª se a 2ª não tiver ponto assim (o pilar fica inteiro atrás do
                # montante). Nenhuma com ponto livre (guarda-corpo em cima da viga, na planta): ficam as duas no mesmo ponto
                cs = [centro(t) for t in pos]
                ps = [anc[m][lado][1] for m in ms]
                fixos = [q for q, _ in chamadas]
                for i in range(len(ms)):
                    for j in list(range(i)) + [None]:
                        outro = ps[j] if j is not None else next((q for q in fixos if math.hypot(ps[i][0] - q[0], ps[i][1] - q[1]) < 2.5), None)
                        if outro is None or math.hypot(ps[i][0] - outro[0], ps[i][1] - outro[1]) >= 2.5:
                            continue
                        for k in ([i, j] if j is not None else [i]):
                            usados = fixos + [q for n_, q in enumerate(ps) if n_ != k]
                            livres_p = [q for q in grandes(ms[k]) if not em_outra(ms[k], q) and all(math.hypot(q[0] - u[0], q[1] - u[1]) >= 2.5 for u in usados)]
                            if livres_p:
                                ps[k] = min(livres_p, key=lambda q: math.hypot(q[0] - cs[k][0], q[1] - cs[k][1]))
                                break
                for i in range(len(ms)):                   # ponto trocado: se as duas chamadas passaram a se cruzar, os balões trocam de lugar
                    for j in range(i):
                        if _segs_cruzam(ps[i], cs[i], ps[j], cs[j]):
                            cs[i], cs[j] = cs[j], cs[i]
                pontas = [(m, c, p, ponta_no_balao(c[0], c[1], larg[m] / 2, p[0], p[1])) for m, c, p in zip(ms, cs, ps)]
                # a chamada não passa por dentro de balão já posto nem risca cota/texto (custa como no modo otimizado)
                if any(_seg_cruza_caixa(p, pt, q) for _, _, p, pt in pontas for q in colocados):
                    continue
                riscam = [m for m, _, p, pt in pontas if any(_seg_cruza_caixa(p, pt, q) for q in caixas_anot)]
                nota = sum((a - t) ** 2 for a, t in zip(alvos, pos)) / len(ms) + 3.0 * afast + 300.0 * len(riscam)
                if melhor is None or nota < melhor[0] - 1e-9:
                    melhor = (nota, pontas, riscam)
                if not riscam and desvio <= 12:
                    break                                  # perto da vista e sem riscar nada: é esta
            if melhor and melhor[2]:
                # a chamada de algum balão riscaria uma cota (a fileira só coube ALÉM das cotas): essas marcas saem da fileira (ficam
                # no lugar livre mais perto da peça) e a fileira é refeita com as outras
                fila.insert(0, (lado, [m for m in ms if m not in melhor[2]]))
                continue
            if melhor:
                for m, c, p, pt in melhor[1]:
                    fixa(m, c, p, pt)
                    feitas.append(m)
        return feitas

    alinhadas = set(alinha()) if alinhar and por_item else set()
    for marca in sorted(por_item, key=lambda m: (len(cands[m]), chave_num(m))):
        if marca in alinhadas:
            continue
        if not coloca(marca, cands[marca]):
            sem_lugar.append(marca)
    # sem lugar perto: procura mais longe (até 75 mm, ângulos de 10°), ainda livre de aço, anotações e outros balões
    for marca in list(sem_lugar):
        if coloca(marca, candidatos(marca, (38.0, 48.0, 60.0, 75.0), tuple(range(0, 360, 10)))):
            sem_lugar.remove(marca)
    if sem_lugar:                                          # ainda sem lugar: coluna/fileira do tanque, só com essas marcas
        resto = {m: [pts for pts in por_item[m]] for m in sem_lugar}
        geo_sub = [o for o in geometria if itens.get(o['h']) in resto]
        ops2, res2 = marcas_da_vista(v, geo_sub, caixas, {h: m for h, m in itens.items() if m in resto}, nivel_y)
        ops.extend(ops2)
        resumo.update(res2)
    return ops, resumo


def chave_num(m):
    return (0, int(m)) if str(m).isdigit() else (1, str(m))


def _eixos(pasta):
    """Eixos do modelo (Grid1D da etapa dados): [(X, None)] para x = const e [(None, Y)] para y = const, como no anotar_arranjo.py."""
    pb = ler(pasta, 'props_bases_parsed.json', {}) or {}
    bbs = {b['h']: b for b in (ler(pasta, 'bbox_bases.json', []) or [])}
    out = []
    for h, p in pb.items():
        if p.get('tipo') == 'Grid1D' and h in bbs:
            b = bbs[h]
            if b['max'][0] - b['min'][0] < 1:
                out.append((b['min'][0], None))
            elif b['max'][1] - b['min'][1] < 1:
                out.append((None, b['min'][1]))
    return out


def principal(pasta, arq_itens, otimizar=False, apagar_nativas=False, alinhar=False):
    vistas = ler(pasta, 'arranjo_vistas.json', []) or []
    if isinstance(vistas, dict):
        vistas = [vistas]
    geometria = ler(pasta, 'geometria_modelo.json', []) or []
    caixas = {o['h']: o for o in (ler(pasta, 'bbox_modelo.json', []) or [])}
    with open(arq_itens, encoding='utf-8-sig') as fp:
        j_itens = json.load(fp)
    itens = j_itens.get('itens', {})
    # 06/11/2026 (plataforma, usuário: "na folha DM-01 ... somente DF"): "so_marcas" (conjuntos_df.py) = só essas marcas ganham balão;
    # as outras peças continuam obstáculo (geometria) e a lista de marcas nativas a apagar continua com TODAS
    todos_itens = itens
    if isinstance(j_itens.get('so_marcas'), list):
        so = {str(m) for m in j_itens['so_marcas']}
        itens = {h: m for h, m in itens.items() if str(m) in so}
    anot = {}
    if otimizar:
        for it in ler(pasta, 'arranjo_ops.json', []) or []:
            anot.setdefault(os.path.normcase(it.get('arquivo', '')), []).extend(_obstaculos_das_anotacoes(it.get('ops') or []))
    saida, linhas = {}, []
    aco = ('AstPlateRepr', 'AstBeamRepr', 'AstBeamBentRepr', 'AstBeamPolyRepr', 'AstFoldedPlateRepr')
    for v in vistas:
        if v.get('tipo') not in TIPOS:
            continue
        niveis = []
        if v['tipo'] == 'oeste' and caixas:       # os níveis EL. (base e topo) da lateral, no mesmo mapeamento do anotar_arranjo.py
            f = mapeador(v)
            base = [o['min'][2] for o in caixas.values() if o['tipo'] in aco]
            niveis = [f((0, 0, min(base)))[1] if base else 0.0, f((0, 0, max(o['max'][2] for o in caixas.values())))[1]]
        if otimizar:
            outras = [w['caixa'] for w in vistas if w is not v and w.get('arquivo') == v.get('arquivo') and w.get('caixa')]
            obst = list(anot.get(os.path.normcase(v.get('arquivo', '')), []))
            if v['tipo'] == 'planta' and v.get('grade_as'):
                # eixos que o AS desenhou na planta (o anotar não repete, então não estão nas anotações): linha de ponta a ponta da
                # caixa da vista e a bolha em cada ponta - balão em cima da linha de eixo ou da bolha (12/11/2026)
                f = mapeador(v); cxv = v['caixa']
                for X, Y in _eixos(pasta):
                    if X is not None:
                        x = f((X, 0, 0))[0]
                        obst += [('seg', [(x, cxv[1]), (x, cxv[3])]), ('caixa', (x - 4.5, cxv[1], x + 4.5, cxv[1] + 9)), ('caixa', (x - 4.5, cxv[3] - 9, x + 4.5, cxv[3]))]
                    else:
                        y = f((0, Y, 0))[1]
                        obst += [('seg', [(cxv[0], y), (cxv[2], y)]), ('caixa', (cxv[0], y - 4.5, cxv[0] + 9, y + 4.5)), ('caixa', (cxv[2] - 9, y - 4.5, cxv[2], y + 4.5))]
            ops, resumo = marcas_otimizadas(v, geometria, caixas, itens, obst, outras, niveis, alinhar)
        else:
            ops, resumo = marcas_da_vista(v, geometria, caixas, itens, niveis)
        saida.setdefault(v['arquivo'], []).extend(ops)
        linhas.append(f"{v['tipo']}: {len(resumo)} marca(s)")
    if apagar_nativas:
        # marcas do estilo do AS (balão com o número, sem chamada) saem: o desenhista apaga só AstDetailTextRepr cujo texto é uma destas marcas
        marcas = sorted(set(todos_itens.values()), key=chave_num)
        for a in saida:
            saida[a].insert(0, {'op': 'apagar_marcas_as', 'marcas': marcas})
    with open(os.path.join(pasta, 'marcas_ops.json'), 'w', encoding='utf-8') as fp:
        json.dump([{'arquivo': a, 'ops': o} for a, o in saida.items()], fp, ensure_ascii=False, indent=1)
    print('marcas_tanque' + (' (otimizado, alinhado)' if otimizar and alinhar else ' (otimizado)' if otimizar else '') + ': ' + '; '.join(linhas))


if __name__ == '__main__':
    opcoes = [a for a in sys.argv[1:] if a.startswith('--')]
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if len(args) != 2 or any(o not in ('--otimizar', '--apagar-nativas', '--alinhar') for o in opcoes):
        sys.exit('uso: marcas_tanque.py <pasta do arranjo> <itens.json> [--otimizar [--alinhar]] [--apagar-nativas]')
    principal(args[0], args[1], '--otimizar' in opcoes, '--apagar-nativas' in opcoes, '--alinhar' in opcoes)
