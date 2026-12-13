# -*- coding: utf-8 -*-
"""
Planta de tubulação SEM a ortho do Plant (06/11/2026, PRJ0001): gera, a partir dos PCFs das linhas, um DWG que faz o
papel da ortho para o pos_planta.ps1 — tubos em planta no espaço do modelo (coordenadas do projeto, mm) e o layout
"Title Block" com UMA viewport vista de topo, girada (norte à esquerda), na escala certa. O pos_planta.ps1 / emissao.ps1
põem o carimbo e as anotações (planta_anotacoes.py) exatamente como na ortho do Plant, porque a viewport segue a mesma
conversão:  papel = vp + (giro·(x, y) − vista) / escala   (twist da viewport = giro; centro da vista = vista).

Desenho (linha simples, como o isométrico geral):
  tubos horizontais/inclinados = polilinha com espessura pelo DN (0,7 mm de papel para >= 1 1/2", 0,45 mm abaixo);
  conexões = ligadas pelo centro (cotovelo/tê) ou de ponta a ponta; tubo vertical = círculo; válvula = gravata.
Por que: o editor de ortho do Plant (PLANTORTHOCREATE) é um editor 3D com cubo de vista, difícil de automatizar sem
mouse; a planta só precisa da projeção em planta, que sai dos PCFs.

Uso: python -I planta_sem_ortho.py <saida.scr> <saida.dwg> --pcf <arq.pcf>... [--giro 90] [--escala 0]
     (escala 0 = a maior escala padrão que cabe na área útil 798 x 457 mm do A1)
Saída: o .scr para o Core Console (abrir acadiso.dwt) e, no stdout, uma linha JSON com vista/giro/escala.
"""
import argparse
import json
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from planta_anotacoes import ler_pcf  # noqa: E402

AREA = (21.0, 116.0, 819.0, 573.0)     # área útil do papel A1 (fora do carimbo), a mesma do planta_anotacoes
ESCALAS = (50, 75, 100, 125, 150, 200, 250, 300, 400, 500, 750, 1000)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('scr')
    ap.add_argument('dwg')
    ap.add_argument('--pcf', nargs='+', required=True)
    ap.add_argument('--giro', type=float, default=90.0)
    ap.add_argument('--escala', type=float, default=0.0)
    a = ap.parse_args()
    c, s = math.cos(math.radians(a.giro)), math.sin(math.radians(a.giro))

    def dcs(x, y):
        return (c * x - s * y, s * x + c * y)

    comps = []
    for f in a.pcf:
        _, cs = ler_pcf(f)
        comps += [k for k in cs if k['ep']]
    # 06/11/2026: o desenho vai no espaço do modelo JÁ GIRADO (coordenadas da vista = giro·(x, y)) e a viewport fica
    # sem twist: o entmod do twist/centro/altura da viewport NÃO pegava no Core Console (a viewport ficava no zoom
    # extents, sem giro, e as anotações do planta_anotacoes.py saíam desalinhadas da tubulação).
    for k in comps:
        k['ep'] = [(*dcs(e[0], e[1]), e[2], e[3], e[4]) for e in k['ep']]
    pts = [e for k in comps for e in k['ep'] if e[4] != 'CENTRE-POINT']
    if not pts:
        sys.exit('nenhum ponto nos PCFs')
    ds = [(p[0], p[1]) for p in pts]
    u0, u1 = min(d[0] for d in ds), max(d[0] for d in ds)
    v0, v1 = min(d[1] for d in ds), max(d[1] for d in ds)
    w_util, h_util = AREA[2] - AREA[0] - 30, AREA[3] - AREA[1] - 30     # 15 mm de folga para as anotações
    esc = a.escala or next((e for e in ESCALAS if (u1 - u0) / e <= w_util and (v1 - v0) / e <= h_util), ESCALAS[-1])
    vista = ((u0 + u1) / 2, (v0 + v1) / 2)
    vp = ((AREA[0] + AREA[2]) / 2, (AREA[1] + AREA[3]) / 2)

    L = []
    L.append('(setvar "CMDECHO" 0)')
    L.append('(setvar "FILEDIA" 0)')
    L.append('(setvar "LAYOUTCREATEVIEWPORT" 0)')
    for nome, cor in (('PAG-TUBO', 7), ('PAG-VALV', 7), ('For Plant internal use', 8)):
        L.append(f'(if (not (tblsearch "LAYER" "{nome}")) (entmake (list \'(0 . "LAYER") \'(100 . "AcDbSymbolTableRecord") '
                 f'\'(100 . "AcDbLayerTableRecord") \'(2 . "{nome}") \'(70 . 0) \'(62 . {cor}) \'(6 . "Continuous"))))')

    def larg(dn):
        return (0.7 if dn >= 1.5 else 0.45) * esc

    def pline(p, q, dn, camada='PAG-TUBO'):
        w = larg(dn)
        L.append(f"(entmake (list '(0 . \"LWPOLYLINE\") '(100 . \"AcDbEntity\") '(8 . \"{camada}\") '(100 . \"AcDbPolyline\") "
                 f"'(90 . 2) '(70 . 0) '(43 . {w:.2f}) '(10 {p[0]:.2f} {p[1]:.2f}) '(10 {q[0]:.2f} {q[1]:.2f})))")

    def circulo(p, r, camada='PAG-TUBO'):
        L.append(f"(entmake (list '(0 . \"CIRCLE\") '(8 . \"{camada}\") '(10 {p[0]:.2f} {p[1]:.2f} 0.0) '(40 . {r:.2f})))")

    def seg(p, q, dn):
        dxy = math.hypot(q[0] - p[0], q[1] - p[1])
        if dxy > 1.0:
            pline(p, q, dn)

    n_tubo = n_vert = n_valv = 0
    for k in comps:
        t, ep = k['tipo'], k['ep']
        dn = max(e[3] for e in ep) if ep else 1.0
        if t == 'PIPE' and len(ep) >= 2:
            p, q = ep[0], ep[1]
            dxy, dz = math.hypot(q[0] - p[0], q[1] - p[1]), abs(q[2] - p[2])
            if dxy > 1.0:
                seg(p, q, dn)
                n_tubo += 1
            if dz > dxy and dz > 50:
                circulo(p, larg(dn) * 1.6)
                n_vert += 1
        elif t in ('ELBOW', 'TEE') and any(e[4] == 'CENTRE-POINT' for e in ep):
            cp = next(e for e in ep if e[4] == 'CENTRE-POINT')
            for e in ep:
                if e[4] != 'CENTRE-POINT':
                    seg(e, cp, dn)
        elif t == 'VALVE' and len(ep) >= 2:
            p, q = ep[0], ep[1]
            dxy = math.hypot(q[0] - p[0], q[1] - p[1])
            m = ((p[0] + q[0]) / 2, (p[1] + q[1]) / 2)
            h = 1.6 * esc     # meia altura da gravata: 1,6 mm de papel
            if dxy > 1.0:
                ux, uy = (q[0] - p[0]) / dxy, (q[1] - p[1]) / dxy
                a_ = max(dxy / 2, 1.4 * esc)
                A, B = (m[0] - ux * a_, m[1] - uy * a_), (m[0] + ux * a_, m[1] + uy * a_)
                for X in (A, B):
                    # gravata: triângulo com a base na ponta X e o vértice no meio da válvula
                    tri = [(X[0] - uy * h, X[1] + ux * h), m, (X[0] + uy * h, X[1] - ux * h)]
                    L.append("(entmake (list '(0 . \"LWPOLYLINE\") '(100 . \"AcDbEntity\") '(8 . \"PAG-VALV\") '(100 . \"AcDbPolyline\") "
                             f"'(90 . {len(tri)}) '(70 . 1) " + ' '.join(f"'(10 {x:.2f} {y:.2f})" for x, y in tri) + '))')
            else:
                circulo(m, h)
                L.append(f"(entmake (list '(0 . \"LINE\") '(8 . \"PAG-VALV\") '(10 {m[0]-h*0.7:.2f} {m[1]-h*0.7:.2f} 0.0) '(11 {m[0]+h*0.7:.2f} {m[1]+h*0.7:.2f} 0.0)))")
                L.append(f"(entmake (list '(0 . \"LINE\") '(8 . \"PAG-VALV\") '(10 {m[0]-h*0.7:.2f} {m[1]+h*0.7:.2f} 0.0) '(11 {m[0]+h*0.7:.2f} {m[1]-h*0.7:.2f} 0.0)))")
            n_valv += 1
        elif len(ep) >= 2:
            seg(ep[0], ep[1], dn)

    # layout "Title Block" com a viewport de topo girada
    L.append('(command "_.LAYOUT" "_N" "Title Block")')
    L.append('(setvar "CTAB" "Title Block")')
    L.append('(setq pagss (ssget "X" (list (cons 0 "VIEWPORT") (cons 410 "Title Block") (cons -4 "/=") (cons 69 1))))')
    L.append('(if pagss (command "_.ERASE" pagss ""))')
    L.append(f'(command "_.MVIEW" "{AREA[0]},{AREA[1]}" "{AREA[2]},{AREA[3]}")')
    # centro e escala pela viewport ativa (ZOOM Centro 1/escala XP): o desenho já está girado, sem twist
    L.append('(command "_.MSPACE")')
    L.append(f'(command "_.ZOOM" "_C" "{vista[0]:.3f},{vista[1]:.3f}" "1/{esc:g}xp")')
    L.append('(command "_.PSPACE")')
    L.append('(setq pagvp (entget (entlast)))')
    L.append('(princ (strcat "\\nPAGPLANTA viewport centro " (rtos (cadr (assoc 12 pagvp)) 2 1) "," (rtos (caddr (assoc 12 pagvp)) 2 1)'
             ' " altura " (rtos (cdr (assoc 45 pagvp)) 2 1) " twist " (rtos (cdr (assoc 51 pagvp)) 2 4)))')
    L.append(f'(command "_.SAVEAS" "2018" "{a.dwg.replace(chr(92), "/")}")')
    L.append('_.QUIT _Y')
    open(a.scr, 'w', encoding='cp1252', errors='replace').write('\r\n'.join(L) + '\r\n')
    print(json.dumps({'vista': f'{vista[0]:.1f},{vista[1]:.1f}', 'giro': a.giro, 'escala': esc,
                      'vp': f'{vp[0]:.0f},{vp[1]:.0f}', 'tubos': n_tubo, 'verticais': n_vert, 'valvulas': n_valv}))


if __name__ == '__main__':
    main()
