# -*- coding: utf-8 -*-
"""
Otimiza a posição das UNIÕES de uma tubulação roscada para a fabricação/montagem (pedido do usuário 05/11/2026):
  em cada trecho reto entre duas conexões fixas (tê, cotovelo, válvula, bucha) com uniões no meio:
    - o máximo possível de barras INTEIRAS de 6000 mm;
    - as outras peças com medida REDONDA (múltiplo de 10 mm);
    - a medida quebrada fica numa peça só por trecho;
    - não muda a quantidade de uniões nem as conexões fixas; escolhe o arranjo que menos desloca as uniões.
Trabalha nos PCF gerados pelo revit_para_pcf_roscado.py (comprimentos REAIS, porta a porta) e devolve o vetor de
deslocamento de cada união, para aplicar no Revit (as uniões andam no próprio eixo; os tubos esticam/encurtam).

Uso: python -I otimizar_unioes_roscado.py <rede_revit.json> <pasta_pcf> [saida.json]
"""
import itertools
import json
import math
import os
import re
import sys

BARRA = 6000.0
PASSO = 10.0      # medida redonda
MIN_PECA = 100.0  # peça mínima (rosca nas duas pontas + chave); se já era menor, diminui no máximo 5 mm (nunca < 50)


def sub(a, b): return tuple(x - y for x, y in zip(a, b))
def add(a, b): return tuple(x + y for x, y in zip(a, b))
def mul(a, s): return tuple(x * s for x in a)
def dot(a, b): return sum(x * y for x, y in zip(a, b))
def dist(a, b): return math.sqrt(dot(sub(a, b), sub(a, b)))
def unit(a):
    n = math.sqrt(dot(a, a))
    return mul(a, 1 / n)


def ler_pcf(pasta):
    comps = []
    for f in sorted(os.listdir(pasta)):
        if not f.endswith('.pcf'):
            continue
        cur = None
        for ln in open(os.path.join(pasta, f), encoding='utf-8'):
            if ln and not ln.startswith(' '):
                cur = {'tipo': ln.strip(), 'pts': [], 'item': None, 'linha': f[:-4]}
                comps.append(cur)
            elif cur is not None:
                s = ln.split()
                if s[0] in ('END-POINT', 'BRANCH1-POINT'):
                    cur['pts'].append(tuple(map(float, s[1:4])))
                elif s[0] == 'ITEM-CODE':
                    cur['item'] = s[1]
    return [c for c in comps if c['pts']]


def chave(p):
    return tuple(round(v, 1) for v in p)


def main(rede, pasta, saida=None):
    comps = ler_pcf(pasta)
    tubos = [c for c in comps if c['tipo'] == 'PIPE']
    unioes = [c for c in comps if c['tipo'] == 'UNION']
    fixos = {}
    for c in comps:
        if c['tipo'] not in ('PIPE', 'UNION'):
            for p in c['pts']:
                fixos[chave(p)] = c['tipo']
    # união do Revit pelo centro
    E = [e for e in json.load(open(rede, encoding='utf-8')) if 'id' in e]
    rv = [(e['id'], mul(add(tuple(e['con'][0]['p']), tuple(e['con'][1]['p'])), 0.5)) for e in E
          if e.get('part') == 'Union']
    for u in unioes:
        c = mul(add(u['pts'][0], u['pts'][1]), 0.5)
        rid, rc = min(rv, key=lambda x: dist(x[1], c))
        if dist(rc, c) > 2.0:
            raise SystemExit(f'união do PCF em {c} sem união do Revit perto ({dist(rc, c):.1f} mm)')
        u['id'] = rid
    por_ponto = {}
    for i, t in enumerate(tubos):
        for p in t['pts']:
            por_ponto.setdefault(chave(p), []).append(('T', i))
    for j, u in enumerate(unioes):
        for p in u['pts']:
            por_ponto.setdefault(chave(p), []).append(('U', j))
    # trechos: começam num tubo cuja ponta encosta numa conexão fixa ou ponta livre, seguem tubo-união-tubo
    usados, trechos = set(), []
    for i, t in enumerate(tubos):
        if i in usados:
            continue
        # anda até a ponta "fixa" do trecho
        cadeia_u = lambda pt: [x for x in por_ponto.get(chave(pt), []) if x[0] == 'U']
        ini, ponta = i, t['pts'][0]
        if cadeia_u(t['pts'][0]) and not cadeia_u(t['pts'][1]):
            ponta = t['pts'][1]
        elif cadeia_u(t['pts'][0]) and cadeia_u(t['pts'][1]):
            continue      # tubo do meio: o trecho começa por uma ponta
        seq, atual, p_ini = [], ini, ponta
        while True:
            tt = tubos[atual]
            usados.add(atual)
            outra = tt['pts'][1] if dist(tt['pts'][0], p_ini) < 0.2 else tt['pts'][0]
            seq.append(('T', atual, p_ini, outra))
            us = cadeia_u(outra)
            if not us:
                break
            u = unioes[us[0][1]]
            uo = u['pts'][1] if dist(u['pts'][0], outra) < 0.2 else u['pts'][0]
            seq.append(('U', us[0][1], outra, uo))
            nxt = [x for x in por_ponto.get(chave(uo), []) if x[0] == 'T' and x[1] != atual]
            if not nxt:
                break
            atual, p_ini = nxt[0][1], uo
        if any(s[0] == 'U' for s in seq):
            trechos.append(seq)

    desloc, rel, n_ant, n_dep = {}, [], [0, 0, 0], [0, 0, 0]

    def classe(L):
        if abs(L - BARRA) < 0.6:
            return 0
        return 1 if abs(L - round(L / PASSO) * PASSO) < 0.6 else 2

    for seq in trechos:
        pecas = [dist(s[2], s[3]) for s in seq if s[0] == 'T']
        larg_u = [dist(s[2], s[3]) for s in seq if s[0] == 'U']
        P = sum(pecas)
        m = len(pecas)
        for L in pecas:
            n_ant[classe(L)] += 1
        f_max = min(m - 1, int((P + 0.5) // BARRA))
        melhor = None
        for f in range(f_max, -1, -1):
            for tipos in set(itertools.permutations(['B'] * f + ['R'] * (m - f - 1) + ['Q'])):
                novas = []
                for k, tp in enumerate(tipos):
                    if tp == 'B':
                        novas.append(BARRA)
                    elif tp == 'R':
                        novas.append(max(PASSO, round(pecas[k] / PASSO) * PASSO))
                    else:
                        novas.append(None)
                q = P - sum(x for x in novas if x is not None)
                novas = [q if x is None else x for x in novas]
                if any(x > BARRA + 0.05 for x in novas):
                    continue
                if any(x < max(50.0, min(MIN_PECA, pecas[k] - 5.0)) for k, x in enumerate(novas)):
                    continue
                # deslocamento de cada união = diferença acumulada
                acum, mov = 0.0, []
                for k in range(m - 1):
                    acum += novas[k] - pecas[k]
                    mov.append(acum)
                custo = sum(abs(x) for x in mov)
                if melhor is None or custo < melhor[0] - 1e-6:
                    melhor = (custo, novas, mov)
            if melhor is not None:
                break     # com o maior número de barras inteiras possível
        if melhor is None:
            rel.append(f'trecho {seq[0][2]} sem arranjo válido: mantido')
            continue
        _, novas, mov = melhor
        eixo = unit(sub(seq[-1][3], seq[0][2]))
        uids = [unioes[s[1]]['id'] for s in seq if s[0] == 'U']
        for uid, d in zip(uids, mov):
            if abs(d) > 0.05:
                desloc[uid] = [round(v, 2) for v in mul(eixo, d)]
        for L in novas:
            n_dep[classe(L)] += 1
        if any(abs(d) > 0.05 for d in mov):
            rel.append(f'{tubos[seq[0][1]]["linha"]}: {" + ".join(f"{x:.1f}" for x in pecas)}  ->  '
                       f'{" + ".join(f"{x:.1f}" for x in novas)}   (uniões andam {", ".join(f"{d:+.0f}" for d in mov)} mm)')
    rel.insert(0, f'Trechos com união: {len(trechos)} | uniões a mover: {len(desloc)}')
    rel.insert(1, f'ANTES  barras inteiras {n_ant[0]}, medida redonda {n_ant[1]}, quebrada {n_ant[2]} (só peças dos trechos com união)')
    rel.insert(2, f'DEPOIS barras inteiras {n_dep[0]}, medida redonda {n_dep[1]}, quebrada {n_dep[2]}')
    print('\n'.join(rel))
    if saida:
        json.dump({str(k): v for k, v in desloc.items()}, open(saida, 'w', encoding='utf-8'), indent=1)


if __name__ == '__main__':
    main(*sys.argv[1:])
