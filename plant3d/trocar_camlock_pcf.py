# -*- coding: utf-8 -*-
"""
Troca, em PCFs já gerados, o ponto de uso "válvula + niple duplo + camlock tipo A" por
"válvula + camlock tipo F" (rosca macho direto na válvula, sem niple) - pedido do usuário 06/11/2026.

Por que existe: o modelo do PRJ0001 no Plant foi importado do pcf_topo3 (05/11). O conversor atual
(revit_para_pcf.py) gera as peças em outra ordem (ordem canônica) e põe a emenda de 1000 mm na outra ponta de
alguns tubos; com essa ordem o PCF to Pipe deixou 10 ligações a mais sem fazer e trocou a curva de 11° de 3" por
uma de 90° (ensaiado 06/11/2026). Mexer só no ponto de uso do PCF que já importava bem evita isso.

Mantém a ordem e o texto de todo o resto. O engate novo vai da face da válvula (onde começava o niple) até
CAMLOCK_F mm na mesma direção; ponta 1 na válvula, ponta 2 livre (como o checa_pcf.py espera).

Uso: python -I trocar_camlock_pcf.py <pasta_pcf_entrada> <pasta_pcf_saida>
"""
import math
import os
import re
import sys

CAMLOCK_F = 4.0 * 25.4          # = revit_para_pcf.CAMLOCK (ERT-F + ERT-C, face da válvula -> ponta)
ITEM_NOVO = 'PAG-CAMLOCK-F-C-1'
NIPLE = 'PAG-NIPLE-DUPLO-BSP-1'
CAMLOCK_VELHO = 'PAG-CAMLOCK-A-C-1'


def fmt(p, bore=None, ponta=None):   # igual ao revit_para_pcf.fmt
    s = f'{p[0]:18.6f}{p[1]:18.6f}{p[2]:18.6f}'
    if bore is not None:
        s += f'{bore:10.4f}'
    if ponta:
        s += f'  {ponta}'
    return s


def blocos(texto):
    """Divide o PCF em blocos: cabeçalho de componente (linha sem recuo) + linhas recuadas."""
    out, cur = [], []
    for ln in texto.split('\n'):
        if ln and not ln[0].isspace() and cur:
            out.append(cur)
            cur = []
        cur.append(ln)
    if cur:
        out.append(cur)
    return out


def pontas(b):
    return [tuple(float(v) for v in l.split()[1:4]) for l in b if l.strip().startswith('END-POINT')]


def item(b):
    for l in b:
        if l.strip().startswith('ITEM-CODE'):
            return l.split()[1]
    return None


def trocar(texto, nome, rel):
    nl = '\r\n' if '\r\n' in texto else '\n'
    bs = blocos(texto.replace('\r\n', '\n'))
    niples = [b for b in bs if item(b) == NIPLE]
    unions = {i: b for i, b in enumerate(bs) if item(b) == CAMLOCK_VELHO}
    novos, tirar = {}, set()
    for nb in niples:
        a, b = pontas(nb)
        alvo = [i for i, ub in unions.items() if any(math.dist(p, b) < 0.01 or math.dist(p, a) < 0.01 for p in pontas(ub))]
        if len(alvo) != 1:
            raise SystemExit(f'{nome}: niple em {a} sem camlock ligado ({len(alvo)})')
        i = alvo[0]
        up = pontas(unions[i])
        # ponta do niple que encosta na válvula = a que NÃO toca o camlock
        face = a if min(math.dist(a, p) for p in up) > 0.01 else b
        livre = max(up, key=lambda p: math.dist(p, face))
        u = [(livre[k] - face[k]) for k in range(3)]
        n = math.sqrt(sum(x * x for x in u))
        fim = tuple(face[k] + u[k] / n * CAMLOCK_F for k in range(3))
        ub = unions[i]
        novo, k = [], 0
        for l in ub:
            s = l.strip()
            if s.startswith('END-POINT'):
                p = face if k == 0 else fim
                novo.append(l[:len(l) - len(l.lstrip())] + 'END-POINT    ' + fmt(p, 1, 'SC'))
                k += 1
            elif s.startswith('ITEM-CODE'):
                novo.append(l.replace(CAMLOCK_VELHO, ITEM_NOVO))
            else:
                novo.append(l)
        novos[i] = novo
        tirar.add(id(nb))
        rel.append(f'{nome}: niple {fmt(face)} removido; camlock F ate {fmt(fim)} '
                   f'(ponta livre {math.dist(fim, livre):.1f} mm mais perto da valvula)')
    saida = []
    for i, b in enumerate(bs):
        if id(b) in tirar:
            continue
        saida.append(novos.get(i, b))
    if len(novos) != len(niples):
        raise SystemExit(f'{nome}: {len(niples)} niples x {len(novos)} camlocks trocados')
    return nl.join(nl.join(b) for b in saida), len(niples)


def main(ent, sai):
    os.makedirs(sai, exist_ok=True)
    rel, tot = [], 0
    for f in sorted(os.listdir(ent)):
        if not f.lower().endswith('.pcf'):
            continue
        t = open(os.path.join(ent, f), encoding='utf-8', newline='').read()
        novo, n = trocar(t, f, rel)
        tot += n
        open(os.path.join(sai, f), 'w', encoding='utf-8', newline='').write(novo)
    rel.insert(0, f'{tot} pontos de uso trocados (niple duplo + camlock A -> camlock F) de {ent}')
    open(os.path.join(sai, 'RELATORIO_TROCA_CAMLOCK.txt'), 'w', encoding='utf-8').write('\n'.join(rel) + '\n')
    print(rel[0])


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2])
