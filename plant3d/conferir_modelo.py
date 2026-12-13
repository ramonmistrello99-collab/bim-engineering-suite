# -*- coding: utf-8 -*-
"""
Confere o que o PCF to Pipe criou no projeto Plant 3D, lendo o banco do projeto (somente leitura):
quantidade por peça (ItemCode), juntas por tipo, metros de tubo por bitola, e PEÇAS COM LIGAÇÃO FALTANDO
(cada peça deve ter tantas ligações quanto pontas: tubo 2, curva 2, tê 3, olet 2, camlock 1...).

Uso: python conferir_modelo.py <pasta_do_projeto>
"""
import collections
import sqlite3
import sys

ESPERADO = {'PAG-TUBO': 2, 'PAG-CURVA': 2, 'PAG-RED': 2, 'PAG-TE': 3, 'PAG-SOCKOLET': 2, 'PAG-WELDOLET': 2,
            'PAG-VESF': 2, 'PAG-NIPLE': 2, 'PAG-CAMLOCK': 1, 'PAG-LUVA': 2, 'PAG-UNIAO': 2}


def main(proj):
    c = sqlite3.connect(f"file:{proj}\\Piping.dcf?mode=ro", uri=True).cursor()
    item = {r[0]: (r[1] or r[2]) for r in c.execute("select PnPID, ItemCode, PartSizeLongDesc from EngineeringItems")}
    lg = {r[0]: r[1] for r in c.execute("select PnPID, Tag from P3dLineGroup")}
    linha = {r[1]: lg.get(r[0]) for r in c.execute("select LineGroup, Part from P3dLineGroupPartRelationship")}
    lig = collections.Counter()
    for a, b in c.execute("select Part1, Part2 from P3dPartConnection"):
        lig[a] += 1
        lig[b] += 1
    pecas = collections.Counter(v for k, v in item.items() if v and v.startswith('PAG'))
    print('PECAS POR CODIGO')
    for k, v in sorted(pecas.items()):
        print(f'{v:5d}  {k}')
    jt = collections.Counter(r[0] for r in c.execute("select JointType from P3dConnector"))
    print('JUNTAS:', dict(jt), 'total', sum(jt.values()))
    tot = collections.defaultdict(float)
    for code, L in c.execute("select e.ItemCode, p.Length from Pipe p join EngineeringItems e on e.PnPID=p.PnPID"):
        tot[code] += (L or 0)
    print('TUBO:', {k: f'{v / 1000:.1f} m' for k, v in sorted(tot.items(), key=str)})
    falta = collections.Counter()
    for pid, code in item.items():
        if not code or not code.startswith('PAG') or pid not in linha:
            continue
        e = next((v for k, v in ESPERADO.items() if code.startswith(k)), None)
        if e and lig[pid] < e:
            falta[(linha.get(pid), code, f'{lig[pid]}/{e}')] += 1
    print('PECAS COM LIGACAO FALTANDO:', sum(falta.values()))
    for k, v in sorted(falta.items(), key=str):
        print(f'{v:4d}  {k}')
    print('LINHAS:', sorted(set(lg.values()), key=str))


if __name__ == '__main__':
    main(sys.argv[1])
