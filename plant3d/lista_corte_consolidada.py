# -*- coding: utf-8 -*-
"""
Lista de corte CONSOLIDADA para a oficina (<prefixo>-LC-001), pedido do usuário 06/11/2026 (PRJ0001): os isométricos
mantêm o número individual de cada pedaço (posição na montagem); para o corte, os pedaços iguais de TODO o sistema são
agrupados por DN, comprimento e extremidades, com a quantidade por linha, e sai o plano de aproveitamento das barras.

Fonte: as LISTAS DE CORTE dos isométricos emitidos (tabelas dos DWG, despejadas pelo emissao.ps1 no passo 6 com
ARQ|<linha>, PAGTAB_INI|<x>, PAGCEL|<texto>, PAGTAB_FIM) - os mesmos números que a oficina vê nos isométricos.
Folha de cada pedaço = posição da lista de materiais da folha no espaço do modelo (1ª folha à esquerda).

Uso: python -I lista_corte_consolidada.py <celulas.txt> <pasta_saida> --prefixo PRJ0001-700-TUB --rev 0 --data ...
       [--logo ...] [--projeto ...] [--titulo ...] [--barra 6000] [--serra 3]
Saída: <prefixo>-LC-001_REV<rev>.pdf e .csv; na tela, totais por DN (para conferir com a LM).
"""
import argparse
import collections
import math
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from listas_tubulacao import Doc, tabela, gravar_csv  # noqa: E402
from pag_projeto import curto  # noqa: E402

TIT_CORTE = ('LISTA DE CORTE', 'CUT PIECE LIST')
TIT_BOM = ('LISTA DE MATERIAIS', 'BILL OF MATERIALS', 'MATERIAL LIST')


def dn_val(t):
    m = re.match(r'^(?:(\d+(?:\.\d+)?)|(?:(\d+)\s+)?(\d+)/(\d+))"', t.strip())
    if not m:
        return None
    return float(m.group(1)) if m.group(1) else (float(m.group(2) or 0) + float(m.group(3)) / float(m.group(4)))


def pol(d):
    return {0.5: '1/2"', 0.75: '3/4"', 1.0: '1"', 1.25: '1 1/4"', 1.5: '1 1/2"', 2.0: '2"', 2.5: '2 1/2"', 3.0: '3"',
            4.0: '4"'}.get(d, f'{d:g}"')


def ler_celulas(arq):
    """{linha: [(x, titulo, [celulas])]}"""
    tabs = collections.defaultdict(list)
    linha, tab = None, None
    for l in open(arq, encoding='utf-8'):
        l = l.rstrip('\n')
        if l.startswith('ARQ|'):
            linha = l[4:]
        elif l.startswith('PAGTAB_INI'):
            tab = [float(l.split('|')[1]) if '|' in l else 0.0, None, []]
        elif l == 'PAGTAB_FIM' and tab is not None:
            if tab[2]:
                tab[1] = tab[2][0].strip().upper()
                tabs[linha].append(tuple(tab))
            tab = None
        elif l.startswith('PAGCEL|') and tab is not None:
            tab[2].append(l[7:])
    return tabs


def pedacos(tabs):
    """[(linha, folha, item, dn, comprimento_mm, ext1, ext2)] das listas de corte"""
    saida = []
    for linha, ts in tabs.items():
        xb = sorted({round(x, 1) for x, t, _ in ts if t in TIT_BOM})
        for x, t, cel in ts:
            if t not in TIT_CORTE:
                continue
            # folha = lista de materiais no mesmo x (ou a última à esquerda)
            cand = [i for i, v in enumerate(xb, 1) if v <= x + 1.0]
            folha = cand[-1] if cand else 1
            i = 0
            while i < len(cel) - 4:
                it, comp = cel[i].strip(), cel[i + 1].strip().upper()
                m = re.match(r'^(\d+(?:\.\d+)?)\s*MM$', comp)
                d = dn_val(cel[i + 2]) if m else None
                if re.match(r'^\d+$', it) and m and d:
                    saida.append((linha, folha, int(it), d, float(m.group(1)), cel[i + 3].strip().upper(), cel[i + 4].strip().upper()))
                    i += 5
                else:
                    i += 1
    return saida


def barras(pecas, barra, serra):
    """aproveitamento (FFD): cada barra = [pedaços]; pedaço = barra inteira não é cortado"""
    bs = []
    for p in sorted(pecas, reverse=True):
        if p >= barra - 0.5:
            bs.append([p])
            continue
        for b in bs:
            usado = sum(b) + serra * len(b)
            if b[0] < barra - 0.5 and usado + p <= barra + 0.01:
                b.append(p)
                break
        else:
            bs.append([p])
    return bs


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('celulas')
    ap.add_argument('saida')
    ap.add_argument('--prefixo', required=True)
    ap.add_argument('--rev', default='0')
    ap.add_argument('--revdesc', default='')
    ap.add_argument('--data', default='')
    ap.add_argument('--logo', default='')
    ap.add_argument('--projeto', default='')
    ap.add_argument('--titulo', default='')
    ap.add_argument('--barra', type=float, default=6000.0)
    ap.add_argument('--serra', type=float, default=3.0, help='perda por corte (mm)')
    a = ap.parse_args()
    os.makedirs(a.saida, exist_ok=True)

    ps = pedacos(ler_celulas(a.celulas))
    if not ps:
        sys.exit('nenhum pedaço nas listas de corte dos isométricos')
    nomes = sorted({p[0] for p in ps})
    grupos = collections.OrderedDict()
    for linha, folha, item, d, L, e1, e2 in sorted(ps, key=lambda p: (-p[3], -p[4], p[5], p[6], p[0], p[1], p[2])):
        g = grupos.setdefault((d, L, e1, e2), {'q': collections.Counter(), 'marcas': []})
        g['q'][linha] += 1
        g['marcas'].append(f'{linha}-{folha}/<{item}>')

    rev = f'REV{a.rev}'
    num = f'{a.prefixo}-LC-001'
    ext = lambda e1, e2: {'ROSCADO': 'R', 'CHANFRADO': 'C', 'CORTE RETO': 'L'}.get(e1, e1[:3]) + '/' + {'ROSCADO': 'R', 'CHANFRADO': 'C', 'CORTE RETO': 'L'}.get(e2, e2[:3])
    linhas_tab, csv_l = [], []
    tot_dn = collections.Counter()
    pc_dn = collections.Counter()
    for i, ((d, L, e1, e2), g) in enumerate(grupos.items(), 1):
        q = sum(g['q'].values())
        tot_dn[d] += q * L
        pc_dn[d] += q
        linhas_tab.append([str(i), pol(d), f'{L:.0f}', ext(e1, e2)] + [str(g['q'].get(n, '')) for n in nomes]
                          + [str(q), f'{q * L / 1000:.2f}'])
        csv_l.append([str(i), pol(d), f'{L:.0f}', e1, e2] + [str(g['q'].get(n, '')) for n in nomes]
                     + [str(q), f'{q * L / 1000:.3f}'.replace('.', ','), '; '.join(g['marcas'])])
    for d in sorted(tot_dn, reverse=True):
        linhas_tab.append(['TOTAL', pol(d), '', ''] + [''] * len(nomes) + [str(pc_dn[d]), f'{tot_dn[d] / 1000:.2f}'])

    # plano de aproveitamento por DN: barras iguais agrupadas
    plano, resumo = [], []
    for d in sorted(tot_dn, reverse=True):
        pecas = [L for (dd, L, e1, e2), g in grupos.items() if dd == d for _ in range(sum(g['q'].values()))]
        bs = barras(pecas, a.barra, a.serra)
        sobra_tot = 0.0
        padroes = collections.Counter(tuple(b) for b in bs)
        for pad, n in sorted(padroes.items(), key=lambda kv: (-len(kv[0]) if kv[0][0] < a.barra - 0.5 else -99, -kv[1], kv[0])):
            inteira = pad[0] >= a.barra - 0.5
            sobra = 0.0 if inteira else max(0.0, a.barra - sum(pad) - a.serra * len(pad))
            sobra_tot += sobra * n
            cont = collections.Counter(pad)
            txt = 'BARRA INTEIRA (SEM CORTE)' if inteira else ' + '.join(f'{c} x {L:.0f}' if c > 1 else f'{L:.0f}' for L, c in sorted(cont.items(), reverse=True))
            plano.append([pol(d), str(n), txt, f'{sobra:.0f}' if not inteira else '-'])
        resumo.append((d, len(bs), tot_dn[d], sobra_tot))
        plano.append(['TOTAL', f'{len(bs)}', f'{pol(d)}: {len(bs)} BARRAS DE {a.barra / 1000:g} m PARA {pc_dn[d]} PEDAÇOS ({tot_dn[d] / 1000:.2f} m)',
                      f'{sobra_tot:.0f}'])

    class A:
        pass
    aa = A()
    aa.logo, aa.rev, aa.data, aa.projeto, aa.titulo = a.logo, a.rev, a.data, a.projeto, a.titulo
    d_ = Doc(aa, num, 'LISTA DE CORTE CONSOLIDADA - OFICINA')
    cols = [('ITEM', 9, 'c'), ('DN', 14, 'c'), ('COMPR.\n(mm)', 14, 'r'), ('EXTREM.', 12, 'c')] + \
           [(curto(n), 11, 'r') for n in nomes] + [('QTD.\nTOTAL', 13, 'r'), ('TOTAL\n(m)', 14, 'r')]
    tabela(d_, cols, linhas_tab, titulo_tab='1. PEDAÇOS IGUAIS AGRUPADOS (QUANTIDADE POR LINHA)', notas=[
        'NOTAS',
        '1. FONTE: LISTAS DE CORTE DOS ISOMÉTRICOS DESTA EMISSÃO. NOS ISOMÉTRICOS CADA PEDAÇO TEM NÚMERO PRÓPRIO <n> (POSIÇÃO NA MONTAGEM): APÓS O CORTE,',
        '    IDENTIFICAR CADA PEDAÇO COM A MARCA LINHA-FOLHA/<n> (TODAS AS MARCAS DE CADA ITEM NA COLUNA "MARCAS" DO CSV ' + f'{num}_{rev}.csv).',
        '2. COMPRIMENTO DE CORTE JÁ INCLUI O TRECHO ROSQUEADO DENTRO DAS CONEXÕES (MEDIDO ATÉ O FUNDO DA ROSCA). EXTREM.: R = ROSCADO (BSP).',
        f'3. PLANO DE APROVEITAMENTO NA FOLHA SEGUINTE: BARRA DE {a.barra:.0f} mm, PERDA DE {a.serra:g} mm POR CORTE; PEDAÇO DE {a.barra:.0f} mm = BARRA INTEIRA.'])
    tabela(d_, [('DN', 14, 'c'), ('QTD.\nBARRAS', 14, 'r'), ('PEDAÇOS POR BARRA (mm)', 150, 'l'), ('SOBRA POR\nBARRA (mm)', 22, 'r')], plano,
           titulo_tab='2. PLANO DE APROVEITAMENTO DAS BARRAS (CORTAR TUDO DE UMA VEZ POR DN E SEPARAR POR LINHA/FOLHA)', notas=[
               'NOTAS',
               '1. QUANTIDADE LÍQUIDA (SEM SOBRA DE COMPRA). SOBRAS APROVEITÁVEIS NOS AJUSTES DE CAMPO; CONFIRMAR BARRAS NO RECEBIMENTO (6 m COM ROSCA E LUVA).',
               '2. CORTAR AS PEÇAS DE UMA BARRA EM SEQUÊNCIA E MARCAR CADA PEDAÇO NA HORA DO CORTE (LINHA-FOLHA/<n>).'])
    pdf = os.path.join(a.saida, f'{num}_{rev}.pdf')
    d_.salvar(pdf)
    gravar_csv(os.path.join(a.saida, f'{num}_{rev}.csv'),
               ['ITEM', 'DN', 'COMPRIMENTO (mm)', 'EXTREM. 1', 'EXTREM. 2'] + nomes + ['QTD. TOTAL', 'TOTAL (m)', 'MARCAS (LINHA-FOLHA/<n>)'], csv_l)
    print(f'{num}: {len(ps)} pedaços, {len(grupos)} itens; ' + '; '.join(
        f'{pol(d)} {pc_dn[d]} pç {t / 1000:.1f} m -> {nb} barras (sobra {s / 1000:.1f} m)' for d, nb, t, s in resumo))


if __name__ == '__main__':
    main()
