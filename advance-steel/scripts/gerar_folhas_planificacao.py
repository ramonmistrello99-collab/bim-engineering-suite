"""Folhas de planificação das chapas de caldeiraria (BIM Engineering Suite) - 21/10/2026.

Monta, para cada MARCA de chapa (peças iguais agrupadas pela numeração do AS), um bloco com:
  - planificação real do Advance Steel (NC DSTV-DXF: OuterContours/InnerContours + BendLines tracejadas);
  - escala normalizada, cotas totais (e cadeia de dobras no perfil dobrado), raios dos anéis planos;
  - tabela de coordenadas das linhas de dobra/calandragem (origem no canto inferior esquerdo da planificação);
  - título com marca, quantidade, descrição (dos parâmetros do Revit) e nota de processo.
Blocos encaixados em pranchas A1 (cópias do protótipo BIM Engineering Suite); saída = specs do desenhador do R.M.V1
(Desenhista.DesenharOps / DesenharTabelas / GravarNotas) + spec de publicação do PDF.

Uso: python -I gerar_folhas_planificacao.py <detalhe.json> <pasta NC> <plano.json> <pasta saída (Details)> <protótipo A1.dwg> [obra.json]
"""
import json
import math
import os
import re
import shutil
import sys

import ezdxf
from ezdxf import path as ezpath

ESCALAS = [5, 10, 15, 20, 25, 30, 40, 50, 75, 100]
AREA = (30.0, 90.0, 826.0, 570.0)          # área útil de desenho da A1 (acima do carimbo), mm de papel; topo 570: o título da marca encostava na moldura (580, 30/10/2026)
VIEW_MAX = (390.0, 250.0)                   # maior vista de planificação (mm de papel) antes de reduzir a escala
TXT = 2.5
H_TIT, H_CAB, H_LIN = 7.0, 9.0, 4.5


# carimbo A1 BIM Engineering Suite: campos estreitos da última linha (mm de papel, texto do atributo com 2,5 mm de altura, fator 1).
# O Desenhista do R.M.V1 só comprime o atributo quando há rótulo na mesma linha à direita - aqui os rótulos ficam em cima,
# então o texto longo invadia o campo vizinho (QA 22/10/2026: "PLATAFORMA_V9_COPIA" sobre "1070, 1072, 1071").
ALT_ATRIB = 2.5
# "Nº BIM Engineering Suite": texto começa em x=688,3 e o campo acaba em ~718 (29,7 mm); "Nº PEÇA": campo de ~64 mm (medido no PNG do QA)
LARG_CAMPO = {"PROJECT_NO": 28.5, "NUM_PECA": 58.0}
# larguras Arial (1/1000 em), as mesmas do LargTexto do PAG_Desenho.cs (Desenhista)
_W = dict(zip(" !\"#$%&'()*+,-./0123456789:;<=>?", [278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278,
                                                       556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556]))
_W.update(zip("ABCDEFGHIJKLMNOPQRSTUVWXYZ", [667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778, 667, 778, 722, 667,
                                             611, 722, 667, 944, 667, 667, 611]))
_W.update(zip("abcdefghijklmnopqrstuvwxyz", [556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556, 556, 556, 333, 500,
                                             278, 556, 500, 722, 500, 500, 500]))


def larg_texto(s, alt=ALT_ATRIB):
    """Largura (mm) do texto em Arial com altura alt - mesma conta do Desenhista."""
    return sum(_W.get(ch, 600) for ch in s) / 1000.0 * alt / 0.716


def abrevia(txt, larg):
    """Encurta o texto para caber em larg mm: abrevia as palavras mais longas (4 letras), depois corta o fim com '.'."""
    if larg_texto(txt) <= larg: return txt
    partes = re.split(r"([_\-\s./]+)", txt)          # mantém os separadores
    while larg_texto("".join(partes)) > larg:
        cand = [i for i, p in enumerate(partes) if p.isalpha() and len(p) > 4]
        if not cand: break
        i = max(cand, key=lambda k: len(partes[k]))
        partes[i] = partes[i][:4]
    s = "".join(partes)
    while larg_texto(s) > larg and len(s) > 2:
        s = s[:-2] + "."
    return s


def faixas(marcas):
    """'1, 9, 11, 14, 15, 18 a 20' (como o montar_tabelas.py): marcas em ordem, sequências de 3 ou mais numa faixa."""
    chave = lambda m: (0, int(m), "") if m.isdigit() else (1, 0, m)
    ms = sorted({str(m) for m in marcas}, key=chave)
    out, i = [], 0
    while i < len(ms):
        j = i
        while j + 1 < len(ms) and ms[j].isdigit() and ms[j + 1].isdigit() and int(ms[j + 1]) == int(ms[j]) + 1: j += 1
        out.append(f"{ms[i]} a {ms[j]}" if j - i >= 2 else ", ".join(ms[i:j + 1]))
        i = j + 1
    return ", ".join(out)


def campo_marcas(marcas, larg=LARG_CAMPO["NUM_PECA"]):
    s = faixas(marcas)
    return s if larg_texto(s) <= larg else f"{len(set(marcas))} MARCAS - VER TÍTULOS"


# linha de revisão do carimbo (as mesmas células de padrao_PAGold.json / Runtime.REVISAO_CELULAS): rev, T.E., descrição, PROJ., DES., data
REVISAO_Y = 37.4
REVISAO_CELULAS = (("rev", 471, 480.5, "c"), ("te", 480.5, 490, "c"), ("descricao", 490, 577, "e"), ("proj", 577, 590, "c"),
                   ("des", 590, 603, "c"), ("data", 640, 655, "c"))


def revisao_carimbo(obra):
    """Linha de revisão como a das outras pranchas do fluxo (antes a FP saía com a linha em branco). Sem revisão nos dados: sem linha."""
    rev = (obra.get("rev") or "").strip()
    if not rev: return None
    vals = {"rev": rev, "te": obra.get("te", ""), "descricao": "EMISSÃO INICIAL" if rev.lstrip("0") == "" else "REVISÃO " + rev,
            "proj": obra.get("proj", ""), "des": obra.get("des", ""), "data": obra.get("data_curta", "")}
    cel = [{"txt": vals[c].strip(), "xa": xa, "xb": xb, "al": al} for c, xa, xb, al in REVISAO_CELULAS if (vals.get(c) or "").strip()]
    return {"linhas": [{"y": REVISAO_Y, "celulas": cel}]} if cel else None


def f1(v):
    s = f"{v:.1f}".replace(".", ",")
    return s[:-2] if s.endswith(",0") else s


def nc_geometria(arq):
    """Contornos (polilinhas) e linhas de dobra do DXF de NC, em mm reais."""
    msp = ezdxf.readfile(arq).modelspace()
    contornos, dobras = [], []
    segs = []
    for e in msp:
        lay = e.dxf.layer
        if lay in ("OuterContours", "InnerContours"):
            try:
                pts = [(v.x, v.y) for v in ezpath.make_path(e).flattening(0.4)]
            except Exception:
                continue
            segs.append((lay, pts))
        elif lay == "BendLines" and e.dxftype() == "LINE":
            dobras.append(((e.dxf.start.x, e.dxf.start.y), (e.dxf.end.x, e.dxf.end.y)))
    # encadeia os trechos em polilinhas por camada
    for lay in ("OuterContours", "InnerContours"):
        pend = [p for l, p in segs if l == lay]
        while pend:
            cad = list(pend.pop(0))
            mudou = True
            while mudou and pend:
                mudou = False
                for i, p in enumerate(pend):
                    if math.dist(cad[-1], p[0]) < 0.05: cad += p[1:]
                    elif math.dist(cad[-1], p[-1]) < 0.05: cad += p[::-1][1:]
                    elif math.dist(cad[0], p[-1]) < 0.05: cad = p[:-1] + cad
                    elif math.dist(cad[0], p[0]) < 0.05: cad = p[::-1][:-1] + cad
                    else: continue
                    pend.pop(i); mudou = True; break
            contornos.append((lay, cad))
    return contornos, dobras


def medio(d, e, rf):
    """Diâmetro na linha média - mesma regra de PAGold.Comum.LinhaMedia.Medio (Plugins/Comum, compilada no AS e no Revit;
    test-regras-duplicadas.ps1 confere que segue igual)."""
    return d + e if rf == "interno" else d - e if rf == "externo" else d


def ext_int(proc, esp):
    """31/10/2026 (usuário, "a calandragem não deveria mostrar a linha externa?": SIM): ao lado do Ø médio de calandragem, os Ø EXT e Ø INT da peça pronta
    (médio +/- espessura). Só quando o texto é 'CALANDRAR Ø MÉDIO <número>'; texto de erro do plano ('? - FALTA "ref"') fica como está."""
    m = re.fullmatch(r"CALANDRAR Ø MÉDIO (\d+(?:,\d+)?)", proc or "")
    if not m: return ""
    med = float(m.group(1).replace(",", "."))
    return f" (Ø EXT {f1(med + esp)} / Ø INT {f1(med - esp)})"


SEM_REF = ("anel_plano", "disco")      # formas em que "ref" não se aplica (o contorno de/di é o real)
# 28/10/2026 (decisão do usuário): as únicas referências aceitas no plano, exatamente assim (minúsculas, sem acento) - a mesma lista
# do PAGold.Comum.LinhaMedia.RefConhecida (AS e Revit); o test-regras-duplicadas.ps1 confere que segue igual
REFS = ("medio", "externo", "interno")


def faltas_do_plano(c):
    """28/10/2026 (decisão do usuário): "ref" e "raio" obrigatórios no plano Revit -> AS, como no AS (PlanoChapa.Falta): "ref" em
    toda forma menos anel plano/disco e "raio" na curva de gomos. Nada de valor escondido: main() reprova a marca (erro bloqueante
    em _planificacao_erros.json) e descricao() escreve o que falta. Devolve a lista de faltas (vazia = ok).
    28/10/2026 (decisão do usuário): "ref" fora de REFS ("Externo", "médio", erro de digitação) também reprova a marca, com o valor
    lido (antes valia "medio" sem aviso), como no AS."""
    t = c.get("tipo")
    if t in (None, "?") or t in SEM_REF:
        return []
    r = []
    rf = c.get("ref")
    if not (isinstance(rf, str) and rf.strip()):
        r.append('falta "ref" no plano (medio, externo ou interno)')
    elif rf not in REFS:
        r.append(f'"ref" "{rf}" desconhecido no plano (só medio, externo ou interno)')
    raio = c.get("raio")
    if t == "curva_gomos" and not (isinstance(raio, (int, float)) and not isinstance(raio, bool) and math.isfinite(raio) and raio > 0):
        r.append('falta "raio" no plano (raio da curva de gomos)')
    return r


def descricao(c, sufixo):
    t = c.get("tipo"); g = lambda k, p=0: c.get(k, p)
    e = g("e", 6.35)                                  # padrão do plugin C# (e=6,35)
    # 28/10/2026: "ref" e "raio" sem valor escondido (antes "medio" e 0): sem a chave o texto diz que falta e main() reprova a marca;
    # "ref" fora de REFS (28/10/2026) também não vira "medio": o texto diz que é desconhecido e main() reprova a marca
    rf, raio = c.get("ref"), c.get("raio")

    def dm(d):
        if not (isinstance(rf, str) and rf.strip()):
            return '? - FALTA "ref" NO PLANO'
        if rf not in REFS:
            return f'? - "ref" "{rf}" DESCONHECIDO NO PLANO'
        return f1(medio(d, e, rf))
    if t == "cone": return f"TRONCO DE CONE EXC. Ø{f1(g('d1'))}/Ø{f1(g('d2'))} x {f1(g('h'))}", "CALANDRAR PELAS LINHAS DE REFERÊNCIA (LINHA MÉDIA)"
    if t == "anel":
        d, ang, alt = g("d", 3000), g("ang", 360), g("alt", 1500)      # padrões de Gerador.Virola (PAG_Chapas.cs)
        nome = "VIROLA" if ang >= 359.9 else f"SEMI-ANEL {f1(ang)}°"
        return f"{nome} Ø{f1(d)} x {f1(alt)}", f"CALANDRAR Ø MÉDIO {dm(d)}"
    if t == "anel_plano":
        if g("di") <= 0: return (f"DISCO Ø{f1(g('de'))}" if g("ang") >= 359.9 else f"SETOR DE DISCO Ø{f1(g('de'))} {f1(g('ang'))}°"), "CORTE CNC"
        nome = "ANEL PLANO" if g("ang") >= 359.9 else f"SEMI-ANEL PLANO {f1(g('ang'))}°"
        return f"{nome} Ø{f1(g('de'))}/Ø{f1(g('di'))}", "CORTE CNC"
    if t == "transicao": return f"TRANSIÇÃO {f1(g('a'))}x{f1(g('b'))} / Ø{f1(g('d'))} x {f1(g('h'))}", "DOBRAR/CALANDRAR PELAS LINHAS DE REFERÊNCIA"
    if t == "tremonha": return f"TREMONHA {f1(g('a'))}x{f1(g('b'))} / {f1(g('a2'))}x{f1(g('b2'))} x {f1(g('h'))}", "DOBRAR NAS LINHAS INDICADAS"
    # padrões de d iguais aos de Loft.Itens (PAG_Chapas.cs): cilindro/gomos 500, boca de lobo 300
    if t == "cilindro_corte": return f"CILINDRO Ø{f1(g('d', 500))} x {f1(g('h'))} CORTE {f1(g('ang1'))}°/{f1(g('ang2'))}°", "CALANDRAR Ø MÉDIO " + dm(g("d", 500))
    if t == "curva_gomos":
        r = f1(raio) if isinstance(raio, (int, float)) and not isinstance(raio, bool) and raio > 0 else '? (FALTA "raio" NO PLANO)'
        return f"GOMO {sufixo}/{g('ngomos')} - CURVA Ø{f1(g('d', 500))} R{r} {f1(g('ang'))}°", "CALANDRAR Ø MÉDIO " + dm(g("d", 500))
    if t == "boca_lobo":
        # padrões de Loft.Itens: d 300, dp 800, ang 90, exc 0
        d, dp, ang, exc = g("d", 300), g("dp", 800), g("ang", 90), g("exc", 0)
        if sufixo == "TUBO":      # peça extra "<id>-TUBO": tubo principal com o furo da derivação (22/10/2026)
            return (f"TUBO PRINCIPAL Ø{f1(dp)} x {f1(g('comp'))} - FURO P/ BOCA DE LOBO Ø{f1(d)}",
                    "CALANDRAR Ø MÉDIO " + dm(dp))
        return (f"BOCA DE LOBO Ø{f1(d)} / Ø{f1(dp)} {f1(ang)}°" + (f" EXC. {f1(exc)}" if abs(exc) > 1e-9 else ""),
                "CALANDRAR Ø MÉDIO " + dm(d))
    if t == "perfil":
        v = [s for s in re.split(r"[,; ]+", c.get("perfil", "")) if s]
        txt = " / ".join(s + ("°" if i % 2 else "") for i, s in enumerate(v))
        return f"PERFIL DOBRADO {txt} x {f1(g('comp'))}", "DOBRAR (RAIO INTERNO = ESPESSURA)"
    if t == "?": return f"CHAPA {c.get('id', '')} (SEM PARÂMETROS NO PLANO)".replace("  ", " "), ""
    return str(t or "?").upper(), ""


def escala_para(w, h, lim):
    for s in ESCALAS:
        if w / s <= lim[0] and h / s <= lim[1]: return s
    return ESCALAS[-1]


def bloco(m):
    """Calcula escala, geometria em papel (origem 0,0 no canto inferior esquerdo do bloco) e dimensões do bloco."""
    pts = [p for _, c in m["contornos"] for p in c]
    x0, y0 = min(p[0] for p in pts), min(p[1] for p in pts)
    x1, y1 = max(p[0] for p in pts), max(p[1] for p in pts)
    W, H = x1 - x0, y1 - y0
    dob = m["dobras"]
    comps = [math.dist(a, b) for a, b in dob]
    m["tabela"] = len(dob) >= 2 and (max(comps) - min(comps) > 1.0) and len(dob) <= 70
    # faixa curva (gomo, cilindro cortado, boca de lobo): ordenadas do contorno em estações igualmente espaçadas
    ext = max(m["contornos"], key=lambda lc: len(lc[1]))[1]
    m["ordenadas"] = None
    if not m["tabela"] and len(dob) > 70 and len(ext) > 12:
        n = 24
        xs0, xs1 = min(p[0] for p in ext), max(p[0] for p in ext)
        ords = []
        for k in range(n + 1):
            xk = xs0 + (xs1 - xs0) * k / n
            xk = min(max(xk, xs0 + 0.5), xs1 - 0.5)
            ys = []
            for i in range(len(ext)):
                a, c = ext[i], ext[(i + 1) % len(ext)]
                if (a[0] - xk) * (c[0] - xk) <= 0 and abs(c[0] - a[0]) > 1e-9:
                    ys.append(a[1] + (c[1] - a[1]) * (xk - a[0]) / (c[0] - a[0]))
            if len(ys) >= 2: ords.append((xk, min(ys), max(ys)))
        m["ordenadas"] = ords
    s0 = escala_para(W, H, VIEW_MAX)
    m.update(W=W, H=H, x0=x0, y0=y0)
    nlin = len(dob) if m["tabela"] else len(m["ordenadas"]) if m["ordenadas"] else 0
    tab_w = (72.0 if m["tabela"] else 56.0) if nlin else 0.0
    tab_h = (H_TIT + H_CAB + H_LIN * nlin) if nlin else 0.0
    m["tab_w"], m["tab_h"] = tab_w, tab_h
    larg_tit = 0.62 * 3.5 * max(len(m["titulo"]), len(m.get("sub", "")) * 0.8)
    # furos (contornos internos): medidos nos EIXOS PRÓPRIOS (calipers do contorno). Na chapa só a marca de centro, os eixos e o
    # rótulo Fk num vão livre; X/Y do centro cotados FORA da chapa (embaixo e à direita); detalhe do furo (largura x comprimento nos
    # eixos dele) + tabela de ordenadas na coluna da direita; uma linha de texto por furo embaixo (23/10/2026)
    fl = furos(m) if (m.get("chapa") or {}).get("tipo") != "anel_plano" else []
    m["furos_info"] = fl; nf = len(fl)
    m["erros_furo"] = trava_furos(m, m.get("sufixo", "")) if fl else []     # trava: furo de tubo menor que o Ø pedido
    for f in fl:
        if f["circular"]: f["det"] = None; continue
        sd = next((e for e in DET_ESC if f["comp"] / e <= COL_DET_W - 18 and f["larg"] / e <= 45), DET_ESC[-1])
        f["det"] = {"sd": sd, "dw": f["comp"] / sd + 18, "dh": f["larg"] / sd + 20, "th": H_TIT + H_CAB + H_LIN * len(f["ordenadas"])}
    agrupar_furos_iguais(fl)
    dets = [f["det"] for f in fl if f["det"]]
    m["col_w"] = max([tab_w] + [max(d["dw"], 46.0) for d in dets]) if (tab_w or dets) else 0.0
    nfil = fileiras_cotas_furos(nf)
    m["extra_baixo"] = (7.0 * nfil + 5.0 * nf + 1.0 + (6.0 if (m["tabela"] or m["ordenadas"]) else 0.0)) if nf else 0.0
    m["extra_dir"] = (7.0 * nfil + 4.0) if nf else 0.0
    largura_txt = max([0.0] + [larg_texto(texto_furo(k, f, m), 2.0) for k, f in enumerate(fl, 1)])
    alturas = ([tab_h + 6] if tab_h else []) + [d["dh"] + d["th"] + 10 for d in dets]
    m["col_pos"], m["col_n"], m["col_h"] = fluxo_colunas(alturas, LIM_COL)
    for s in [e for e in ESCALAS if e >= s0] or [ESCALAS[-1]]:
        vw, vh = W / s, H / s
        m.update(esc=s, vw=vw, vh=vh)
        passo_x = m["col_w"] + COL_GAP
        col_total = (m["col_n"] * passo_x - COL_GAP + 10) if m["col_w"] else 0.0
        m["bw"] = max(vw + (28 if m["tipo"] == "perfil" else 16) + m["extra_dir"], larg_tit, largura_txt + 18) + col_total
        m["bh"] = 16 + max(m["extra_baixo"] + vh + (24 if m["ordenadas"] else 16) + (8 if nf else 0), (m["col_h"] + 6) if m["col_h"] else 0.0)
        if m["bw"] <= LIM_BLOCO[0] and m["bh"] <= LIM_BLOCO[1]: break
    return m


def encaixa(blocos):
    """Prateleiras: blocos em linhas da esquerda para a direita, de cima para baixo; abre prancha nova quando não cabe."""
    folhas, atual, x, ytop, alt = [], [], AREA[0], AREA[3], 0.0
    for b in sorted(blocos, key=lambda b: -b["bh"]):
        if x + b["bw"] > AREA[2] and atual:
            x, ytop, alt = AREA[0], ytop - alt - 8, 0.0
        if ytop - b["bh"] < AREA[1]:
            if atual: folhas.append(atual)
            atual, x, ytop, alt = [], AREA[0], AREA[3], 0.0
        b["ox"], b["oy"] = x, ytop - b["bh"]
        atual.append(b); x += b["bw"] + 12; alt = max(alt, b["bh"])
    if atual: folhas.append(atual)
    return folhas


LIM_BLOCO = (AREA[2] - AREA[0], AREA[3] - AREA[1])     # maior bloco que cabe numa prancha (796 x 490)
LIM_COL = LIM_BLOCO[1] - 16 - 6                       # altura máxima de uma coluna de tabelas/detalhes
COL_GAP = 6.0


def fluxo_colunas(alturas, cap):
    """Distribui entradas (altura de cada uma, de cima para baixo) em colunas lado a lado: abre coluna nova quando passa de cap.
    Devolve ([(coluna, y_desde_o_topo)], nº de colunas, altura da coluna mais alta)."""
    pos, col, y, alt = [], 0, 0.0, 0.0
    for h in alturas:
        if y > 0 and y + h > cap: col, y = col + 1, 0.0
        pos.append((col, y)); y += h; alt = max(alt, y)
    return pos, (col + 1 if alturas else 0), alt


DET_ESC = [1, 2, 2.5, 5, 10, 15, 20, 25, 50]
COL_DET_W = 70.0          # largura máxima do detalhe do furo na coluna da direita (mm de papel)


def casco(pts):
    """Casco convexo (cadeia monótona), anti-horário."""
    p = sorted(set((round(x, 6), round(y, 6)) for x, y in pts))
    if len(p) < 3: return p
    def cr(o, a, b): return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])
    lo, hi = [], []
    for q in p:
        while len(lo) >= 2 and cr(lo[-2], lo[-1], q) <= 0: lo.pop()
        lo.append(q)
    for q in reversed(p):
        while len(hi) >= 2 and cr(hi[-2], hi[-1], q) <= 0: hi.pop()
        hi.append(q)
    return lo[:-1] + hi[:-1]


def eixos_furo(pts):
    """Eixos próprios do furo. Direção: eixos principais de inércia da área do furo (exatos para contornos simétricos, sem
    a inclinação espúria que os calipers dão em polígonos discretizados); se o furo é quase isótropo (círculo, quadrado),
    calipers (direção de menor largura). Largura/comprimento = extensão dos vértices nesses eixos; centro = meio dessa caixa;
    diam = maior distância entre vértices (Ø de furo circular). Ângulo do eixo maior em graus no sistema da planificação."""
    n = len(pts); A = cx = cy = sxx = syy = sxy = 0.0
    for i in range(n):
        (x1, y1), (x2, y2) = pts[i], pts[(i + 1) % n]
        cr = x1 * y2 - x2 * y1
        A += cr; cx += (x1 + x2) * cr; cy += (y1 + y2) * cr
        sxx += (x1 * x1 + x1 * x2 + x2 * x2) * cr; syy += (y1 * y1 + y1 * y2 + y2 * y2) * cr
        sxy += (x1 * y2 + 2 * x1 * y1 + 2 * x2 * y2 + x2 * y1) * cr
    u = None
    if abs(A) > 1e-9:
        A /= 2; cx /= 6 * A; cy /= 6 * A
        sg = 1.0 if A > 0 else -1.0                                       # contorno horário -> integrais com sinal trocado
        ixx = sg * (sxx / 12 - A * cx * cx); iyy = sg * (syy / 12 - A * cy * cy); ixy = sg * (sxy / 24 - A * cx * cy)
        if math.hypot(ixx - iyy, 2 * ixy) > 0.02 * (ixx + iyy):
            t = 0.5 * math.atan2(2 * ixy, ixx - iyy); u = (math.cos(t), math.sin(t))
    if u is None:
        h = casco(pts); best = None
        for i in range(len(h)):
            a, c = h[i], h[(i + 1) % len(h)]
            L = math.dist(a, c)
            if L < 1e-9: continue
            e = ((c[0] - a[0]) / L, (c[1] - a[1]) / L)
            w = max(-q[0] * e[1] + q[1] * e[0] for q in h) - min(-q[0] * e[1] + q[1] * e[0] for q in h)
            if best is None or w < best[0] - 1e-9: best = (w, e)
        u = best[1] if best else (1.0, 0.0)
    v = (-u[1], u[0])
    pe = [q[0] * u[0] + q[1] * u[1] for q in pts]; pn = [q[0] * v[0] + q[1] * v[1] for q in pts]
    comp, w = max(pe) - min(pe), max(pn) - min(pn)
    me, mn = (max(pe) + min(pe)) / 2, (max(pn) + min(pn)) / 2
    c = (u[0] * me + v[0] * mn, u[1] * me + v[1] * mn)
    if comp < w: comp, w, u, v = w, comp, v, (-u[0], -u[1])
    ang = math.degrees(math.atan2(u[1], u[0])) % 180.0
    if ang > 90.0 + 1e-9: u, v = (-u[0], -u[1]), (-v[0], -v[1])     # eixo maior apontando para +X
    h = casco(pts)
    diam = max((math.dist(h[i], h[j]) for i in range(len(h)) for j in range(i + 1, len(h))), default=comp)
    return {"c": c, "u": u, "v": v, "larg": w, "comp": comp, "diam": diam, "ang": math.degrees(math.atan2(u[1], u[0]))}


def ordenadas_furo(pts, c, u, v, n=16):
    """n pontos do contorno em coordenadas do furo (x no eixo maior, y no menor, origem no centro), por raios a cada 360/n graus."""
    loc = [((p[0] - c[0]) * u[0] + (p[1] - c[1]) * u[1], (p[0] - c[0]) * v[0] + (p[1] - c[1]) * v[1]) for p in pts]
    r = []
    for k in range(n):
        t = 2 * math.pi * k / n; dx, dy = math.cos(t), math.sin(t); best = 0.0
        for i in range(len(loc)):
            a, b2 = loc[i], loc[(i + 1) % len(loc)]
            ex, ey = b2[0] - a[0], b2[1] - a[1]
            den = dx * ey - dy * ex
            if abs(den) < 1e-12: continue
            tt = (a[0] * ey - a[1] * ex) / den; ss = (a[0] * dy - a[1] * dx) / den
            if tt > 0 and -1e-9 <= ss <= 1 + 1e-9: best = max(best, tt)
        r.append((best * dx, best * dy))
    return r


def ref_dobra(c, dobras):
    """Linha de dobra/calandragem mais próxima do centro (numeração L da tabela; ponto 1 = extremo de menor Y): distância ao longo
    da linha a partir do ponto 1 e distância perpendicular (+ = à esquerda indo do ponto 1 ao 2). None se não há linhas."""
    best = None
    for k, (a, q) in enumerate(dobras, 1):
        p, t = (a, q) if a[1] <= q[1] else (q, a)
        L = math.dist(p, t)
        if L < 1e-9: continue
        e = ((t[0] - p[0]) / L, (t[1] - p[1]) / L)
        sv = (c[0] - p[0]) * e[0] + (c[1] - p[1]) * e[1]
        sc = min(max(sv, 0.0), L)
        dist = math.dist(c, (p[0] + e[0] * sc, p[1] + e[1] * sc))
        if best is None or dist < best["dist"]:
            best = {"k": k, "s": sv, "d": e[0] * (c[1] - p[1]) - e[1] * (c[0] - p[0]), "dist": dist}
    return best


def furos(b):
    """Furos (InnerContours do NC) em mm reais, relativos à origem da planificação: eixos próprios, caixa, ordenadas, referência
    à linha de dobra mais próxima."""
    r = []
    dob = [((a[0] - b["x0"], a[1] - b["y0"]), (q[0] - b["x0"], q[1] - b["y0"])) for a, q in b["dobras"]]
    for lay, c in b["contornos"]:
        if lay != "InnerContours" or len(c) < 3: continue
        pts = [(p[0] - b["x0"], p[1] - b["y0"]) for p in c]
        if math.dist(pts[0], pts[-1]) < 1e-6: pts = pts[:-1]
        f = eixos_furo(pts)
        xs, ys = [p[0] for p in pts], [p[1] for p in pts]
        f.update(pts=pts, x0=min(xs), x1=max(xs), y0=min(ys), y1=max(ys), circular=f["comp"] - f["larg"] <= max(0.5, 0.01 * f["comp"]))
        f["ordenadas"] = None if f["circular"] else ordenadas_furo(pts, f["c"], f["u"], f["v"], 16)
        f["ref"] = ref_dobra(f["c"], dob)
        r.append(f)
    return r


# ---------------------------------------------------------------------------------------------------------------------------
# TRAVA DOS FUROS DE TUBO (23/10/2026): o tubo tem que passar sem reabrir o furo. Cada furo pedido no plano ("furos"[]: eixo
# p0-p1 e Ø d; ramal da boca de lobo no tubo principal: Ø d da chapa) é casado com o contorno interno do NC cujo centro fica
# mais perto do centro PROJETADO (eixo do tubo x face 3D da peça, desdobrada e alinhada ao NC). Largura nos eixos do furo
# menor que d - TOL_FURO: furo marcado (nuvem vermelha + texto) e erro bloqueante em _planificacao_erros.json.
# ---------------------------------------------------------------------------------------------------------------------------
TOL_FURO = 0.5


def _v(a, b): return (a[0] - b[0], a[1] - b[1], a[2] - b[2])
def _dot3(a, b): return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]
def _crz(a, b): return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])
def _un(a):
    L = math.sqrt(_dot3(a, a)); return (a[0] / L, a[1] / L, a[2] / L) if L > 1e-12 else None


def _base_face(f):
    """Referencial do plano da face 3D: origem, u, v, normal (Newell)."""
    n = [0.0, 0.0, 0.0]
    for i in range(len(f)):
        a, b2 = f[i], f[(i + 1) % len(f)]
        n[0] += (a[1] - b2[1]) * (a[2] + b2[2]); n[1] += (a[2] - b2[2]) * (a[0] + b2[0]); n[2] += (a[0] - b2[0]) * (a[1] + b2[1])
    n = _un(n)
    u = next((x for x in (_un(_v(f[i], f[0])) for i in range(1, len(f))) if x), None)
    if not n or not u: return None
    return f[0], u, _crz(n, u), n


def _loc(bf, p):
    q = _v(p, bf[0]); return (_dot3(q, bf[1]), _dot3(q, bf[2]))


def _rigido(a, b, A, B, lado_pai=None, pts=()):
    """Transformação 2D rígida (com espelho se preciso) que leva a->A e b->B; com lado_pai, os pts ficam do outro lado de AB."""
    ang = math.atan2(B[1] - A[1], B[0] - A[0])
    def faz(esp):
        ang0 = math.atan2((-(b[1] - a[1])) if esp else (b[1] - a[1]), b[0] - a[0]); t = ang - ang0
        ct, st = math.cos(t), math.sin(t)
        def T(p):
            x, y = p[0] - a[0], (-(p[1] - a[1])) if esp else (p[1] - a[1])
            return (A[0] + ct * x - st * y, A[1] + st * x + ct * y)
        return T
    T = faz(False)
    if lado_pai is not None and pts:
        def lado(p): return (B[0] - A[0]) * (p[1] - A[1]) - (B[1] - A[1]) * (p[0] - A[0])
        cx = (sum(T(p)[0] for p in pts) / len(pts), sum(T(p)[1] for p in pts) / len(pts))
        if lado(cx) * lado_pai > 0: T = faz(True)
    return T


def _gira(p, o, k, ang):
    """Rotação 3D de p em torno do eixo (ponto o, direção unitária k) - Rodrigues."""
    v = _v(p, o); c, s_ = math.cos(ang), math.sin(ang); kv = _crz(k, v); kd = _dot3(k, v)
    return (o[0] + v[0] * c + kv[0] * s_ + k[0] * kd * (1 - c), o[1] + v[1] * c + kv[1] * s_ + k[1] * kd * (1 - c),
            o[2] + v[2] * c + kv[2] * s_ + k[2] * kd * (1 - c))


def desdobra(faces, tol=None):
    """Desdobra as faces 3D (polígonos planos da peça formada) no plano da 1ª face, girando cada face em torno da aresta comum
    com a vizinha já desdobrada (o vão que o AS deixa entre os contornos das dobras = zona de dobra fica preservado).
    Devolve [(base_face, M)] com M: ponto 3D da face -> 2D do desdobramento; None para face não alcançada."""
    bases = [_base_face(f) for f in faces]
    n = len(faces); res = [None] * n
    if n == 0 or bases[0] is None: return res
    if tol is None: tol = 2.0
    # as faces do AS (contorno base de cada dobra) não fecham exatamente: no cone os vértices vizinhos ficam a 4-12 mm; aresta
    # comum = os dois extremos a menos de tol, limitado a 40% da menor aresta (faces que só tocam num vértice ficam de fora)
    lmin = min((math.dist(f[i], f[(i + 1) % len(f)]) for f in faces for i in range(len(f)) if math.dist(f[i], f[(i + 1) % len(f)]) > 1e-6), default=1.0)
    tol = min(max(tol, 15.0), 0.4 * lmin) if lmin > 2.5 * tol else tol
    b0 = bases[0]
    giro = [None] * n          # giro[j]: ponto 3D da face j -> ponto 3D no plano da face 0
    giro[0] = lambda p: p
    res[0] = (b0, lambda p: _loc(b0, p))
    # 1º encadeia na ordem das dobras do AS (i -> i+1): numa peça fechada (cone, virola) a 1ª e a última dobra também se tocam
    # na emenda, e ligar por ali cortaria o desdobramento em outro lugar que não o do NC; depois, qualquer vizinha que sobrar
    for vizinhas in (lambda i: [i - 1, i + 1], lambda i: range(n)):
        fila = [i for i in range(n) if giro[i] is not None]
        while fila:
            i = fila.pop(0)
            for j in vizinhas(i):
                if j < 0 or j >= n or giro[j] is not None or bases[j] is None: continue
                par = None
                for a in range(len(faces[i])):
                    A1, A2 = faces[i][a], faces[i][(a + 1) % len(faces[i])]
                    for b2 in range(len(faces[j])):
                        B1, B2 = faces[j][b2], faces[j][(b2 + 1) % len(faces[j])]
                        for X1, X2 in ((B2, B1), (B1, B2)):
                            e = max(math.dist(A1, X1), math.dist(A2, X2))
                            if e < tol and (par is None or e < par[2]): par = (A1, A2, e)
                if not par: continue
                A1, A2, _ = par
                k = _un(_v(A2, A1)); ni, nj = bases[i][3], bases[j][3]
                phi = math.atan2(_dot3(k, _crz(nj, ni)), _dot3(nj, ni))
                ci = tuple(sum(q[t] for q in faces[i]) / len(faces[i]) for t in range(3))
                cj = tuple(sum(q[t] for q in faces[j]) / len(faces[j]) for t in range(3))
                def lado(p):       # lado da aresta no plano da face i (componente ao longo de ni x k)
                    w = _crz(ni, k); return _dot3(_v(p, A1), w)
                ang = phi if lado(_gira(cj, A1, k, phi)) * lado(ci) < 0 else phi + math.pi
                gi = giro[i]
                giro[j] = (lambda gi, A1, k, ang: (lambda p: gi(_gira(p, A1, k, ang))))(gi, A1, k, ang)
                res[j] = (bases[j], (lambda g_: (lambda p: _loc(b0, g_(p))))(giro[j]))
                fila.append(j)
    return res


def _dentro(p, pol, tol=0.0):
    ins = False
    for i in range(len(pol)):
        a, b2 = pol[i], pol[(i + 1) % len(pol)]
        if (a[1] > p[1]) != (b2[1] > p[1]) and p[0] < a[0] + (p[1] - a[1]) * (b2[0] - a[0]) / (b2[1] - a[1]): ins = not ins
    if ins or tol <= 0: return ins
    return _dist_poli(p, pol) <= tol


def _dist_seg(p, a, b2):
    dx, dy = b2[0] - a[0], b2[1] - a[1]; L2 = dx * dx + dy * dy
    t = 0.0 if L2 < 1e-12 else max(0.0, min(1.0, ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / L2))
    return math.hypot(p[0] - a[0] - t * dx, p[1] - a[1] - t * dy)


def _dist_poli(p, pol):
    return min(_dist_seg(p, pol[i], pol[(i + 1) % len(pol)]) for i in range(len(pol)))


def centros_projetados(faces, pedidos, esp=0.0):
    """Centro de cada furo pedido no desdobramento das faces: eixo do tubo (segmento p0-p1) x plano de cada face, ponto dentro
    da face. Um tubo pode furar mais de uma parede (um centro por parede). [(i_pedido, (x, y), X 3D, faceta)] no 2D do desdobramento."""
    dz = desdobra(faces, max(2.0, esp)); r = []
    for i, fu in enumerate(pedidos):
        if not fu.get("p0") or not fu.get("p1"): continue
        p0, p1 = tuple(fu["p0"]), tuple(fu["p1"]); ax = _v(p1, p0)
        achados = []
        for k, f in enumerate(faces):
            if dz[k] is None: continue
            bf, M = dz[k]; den = _dot3(ax, bf[3])
            if abs(den) < 1e-9: continue
            t = _dot3(_v(bf[0], p0), bf[3]) / den
            L = math.sqrt(_dot3(ax, ax)); tol = (esp + 1.0) / L if L > 0 else 0
            if t < -tol or t > 1 + tol: continue
            X = (p0[0] + ax[0] * t, p0[1] + ax[1] * t, p0[2] + ax[2] * t)
            lp = _loc(bf, X); pol = [_loc(bf, q) for q in f]
            if _dentro(lp, pol, 0.5): achados.append((M(X), X, k))
        for c, X, k in achados:
            if all(math.dist(c, q[1]) > fu.get("d", 0) / 2 for q in r if q[0] == i): r.append((i, c, X, k))
    return r, dz


def _ponto_seg(p, a, b2):
    dx, dy = b2[0] - a[0], b2[1] - a[1]; L2 = dx * dx + dy * dy
    t = 0.0 if L2 < 1e-12 else max(0.0, min(1.0, ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / L2))
    return (a[0] + t * dx, a[1] + t * dy)


def _mais_perto(p, pol):
    best = None
    for i in range(len(pol)):
        q = _ponto_seg(p, pol[i], pol[(i + 1) % len(pol)]); d = math.dist(p, q)
        if best is None or d < best[0]: best = (d, q)
    return best


def _kabsch(src, dst):
    """Rotação+translação 2D de mínimos quadrados src->dst: (c, s, tx, ty)."""
    n = len(src); sx = sum(p[0] for p in src) / n; sy = sum(p[1] for p in src) / n
    dx = sum(p[0] for p in dst) / n; dy = sum(p[1] for p in dst) / n
    a = sum((p[0] - sx) * (q[0] - dx) + (p[1] - sy) * (q[1] - dy) for p, q in zip(src, dst))
    b2 = sum((p[0] - sx) * (q[1] - dy) - (p[1] - sy) * (q[0] - dx) for p, q in zip(src, dst))
    t = math.atan2(b2, a); c, s_ = math.cos(t), math.sin(t)
    return c, s_, dx - (c * sx - s_ * sy), dy - (s_ * sx + c * sy)


def _momentos(pols):
    """Centroide e ângulo dos eixos principais da ÁREA de um conjunto de polígonos (não depende de como os vértices se distribuem)."""
    A = cx = cy = sxx = syy = sxy = 0.0
    for p in pols:
        a_ = 0.0; n = len(p); qx = qy = qxx = qyy = qxy = 0.0
        for i in range(n):
            (x1, y1), (x2, y2) = p[i], p[(i + 1) % n]; cr = x1 * y2 - x2 * y1
            a_ += cr; qx += (x1 + x2) * cr; qy += (y1 + y2) * cr
            qxx += (x1 * x1 + x1 * x2 + x2 * x2) * cr; qyy += (y1 * y1 + y1 * y2 + y2 * y2) * cr; qxy += (x1 * y2 + 2 * x1 * y1 + 2 * x2 * y2 + x2 * y1) * cr
        sg = 1.0 if a_ >= 0 else -1.0
        A += sg * a_ / 2; cx += sg * qx / 6; cy += sg * qy / 6; sxx += sg * qxx / 12; syy += sg * qyy / 12; sxy += sg * qxy / 24
    if abs(A) < 1e-9: return None
    cx /= A; cy /= A
    ixx, iyy, ixy = sxx - A * cx * cx, syy - A * cy * cy, sxy - A * cx * cy
    return (cx, cy), 0.5 * math.atan2(2 * ixy, ixx - iyy)


def _alinha(pts_dz, contorno_nc, iter_icp=12, pols_dz=None):
    """Transformação rígida (com espelho) do desdobramento para o NC: 8 candidatas pelos eixos principais (4 rotações x espelho),
    as 3 melhores refinadas por ICP (ponto -> contorno externo do NC). Nota = distância média dos vértices ao contorno.
    Devolve [(nota, T)] da melhor para a pior."""
    def pca(p):
        cx, cy = sum(q[0] for q in p) / len(p), sum(q[1] for q in p) / len(p)
        sxx = sum((q[0] - cx) ** 2 for q in p); syy = sum((q[1] - cy) ** 2 for q in p); sxy = sum((q[0] - cx) * (q[1] - cy) for q in p)
        return (cx, cy), 0.5 * math.atan2(2 * sxy, sxx - syy)
    amostra = pts_dz if len(pts_dz) <= 120 else [pts_dz[int(i * len(pts_dz) / 120)] for i in range(120)]
    if contorno_nc and math.dist(contorno_nc[0], contorno_nc[-1]) < 1e-6: contorno_nc = contorno_nc[:-1]
    ma, mb = (_momentos(pols_dz) if pols_dz else None), _momentos([contorno_nc])
    (ca, ta), (cb, tb) = ma or pca(pts_dz), mb or pca(contorno_nc)
    def comp(T0, c, s_, tx, ty): return lambda p: (lambda q: (c * q[0] - s_ * q[1] + tx, s_ * q[0] + c * q[1] + ty))(T0(p))
    def nota(T, pts): return sum(_mais_perto(T(p), contorno_nc)[0] for p in pts) / len(pts)
    cands = []
    for esp in (False, True):
        for k in range(4):
            def T(p, esp=esp, k=k):
                x, y = p[0] - ca[0], p[1] - ca[1]
                c0, s0 = math.cos(-ta), math.sin(-ta); x, y = c0 * x - s0 * y, s0 * x + c0 * y
                if esp: y = -y
                t = tb + k * math.pi / 2; c1, s1 = math.cos(t), math.sin(t)
                return (cb[0] + c1 * x - s1 * y, cb[1] + s1 * x + c1 * y)
            cands.append((nota(T, amostra[::4] or amostra), T))
    cands.sort(key=lambda x: x[0])
    res = []
    for _, T in cands[:4]:
        for _i in range(iter_icp):
            src = [T(p) for p in amostra]; dst = [_mais_perto(q, contorno_nc)[1] for q in src]
            c, s_, tx, ty = _kabsch(src, dst)
            if abs(s_) < 1e-7 and abs(tx) < 1e-3 and abs(ty) < 1e-3: break
            T = comp(T, c, s_, tx, ty)
        res.append((nota(T, amostra), T))
    return sorted(res, key=lambda x: x[0]) + cands[4:]


def pedidos_da_chapa(c, sufixo):
    """Furos de tubo pedidos para a peça: "furos"[] do plano (eixo p0-p1, Ø d) + ramal da boca de lobo no tubo principal (sem
    eixo no plano: casado pelo tamanho)."""
    r = [{"p0": f.get("p0"), "p1": f.get("p1"), "d": float(f["d"]), "comp": float(f.get("comp") or 0.0), "u": f.get("u"), "orig": f"furos[{i}]"}
         for i, f in enumerate(c.get("furos") or []) if f.get("d")]
    if c.get("tipo") == "boca_lobo" and sufixo == "TUBO":
        p0, p1 = eixo_ramal(c)
        r.insert(0, {"p0": p0, "p1": p1, "d": float(c.get("d", 300)), "orig": "ramal"})
    return r


def eixo_ramal(c):
    """Eixo do ramal da boca de lobo (PAG_Chapas.cs, furo do tubo principal): a0 = o + Y*exc, a1 = a0 + dir*h, dir no plano XZ dos
    eixos da peça a "ang" graus de X. (None, None) se faltar dado."""
    try:
        def vet(k, pad): v = c.get(k, pad); return (float(v[0]), float(v[1]), float(v[2]))
        if "ex" in c and "ez" in c:
            x, z = vet("ex", (1, 0, 0)), _un(vet("ez", (0, 0, 1)))
            x = _un(_v(x, tuple(z[i] * _dot3(x, z) for i in range(3)))); y = _crz(z, x)
        elif "n" in c:
            z = _un(vet("n", (0, 0, 1)))
            x = _un(_crz((0, 0, 1), z)) if abs(z[2]) < 0.99 else _un((1 - z[0] * z[0], -z[0] * z[1], -z[0] * z[2])); y = _crz(z, x)
        else:
            x, y, z = (1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0)
        o = vet("o", (0, 0, 0)); be = math.radians(float(c.get("ang", 90))); exc = float(c.get("exc", 0)); h = float(c.get("h", 900))
        dr = tuple(x[i] * math.cos(be) + z[i] * math.sin(be) for i in range(3))
        a0 = tuple(o[i] + y[i] * exc for i in range(3))
        return list(a0), [a0[i] + dr[i] * h for i in range(3)]
    except Exception:
        return None, None


def casa_furos(b, pedidos):
    """Casa cada furo pedido com um contorno interno do NC (b["furos_info"]): pelo centro projetado mais próximo quando há faces 3D
    alinháveis ao NC (um centro por parede furada); os que sobram (sem eixo, sem faces ou alinhamento ruim) pelo Ø mais próximo
    da largura medida. Grava em cada furo casado f["pedido"] = {"d", "orig", "via", "i", "X"}; b["_alinhamento"] = (T, dz).
    Devolve a lista de pedidos sem contorno no NC."""
    fl = b.get("furos_info") or []
    livres = set(range(len(fl))); sobra = []
    proj = [i for i, p in enumerate(pedidos) if p.get("p0") and p.get("p1")]
    faces = [[tuple(q) for q in f] for f in (b.get("faces") or []) if len(f) >= 3]
    ext = next((c for lay, c in b["contornos"] if lay == "OuterContours"), None)
    casados = set()
    if proj and faces and ext and fl:
        cent, dz = centros_projetados(faces, [pedidos[i] if i in proj else {} for i in range(len(pedidos))], b.get("esp", 0.0))
        pts = [dz[k][1](q) for k, f in enumerate(faces) if dz[k] for q in f]
        if cent and pts:
            ox, oy = b["x0"], b["y0"]
            pols = [[dz[k][1](q) for q in f] for k, f in enumerate(faces) if dz[k]]
            cands = _alinha(pts, [(p[0], p[1]) for p in ext], pols_dz=pols)
            tol_al = 3.0 + 0.005 * max(b.get("W", 0), b.get("H", 0))    # faces do AS (contorno base) x linha média do NC (E2E: 0-18 mm)
            boas = [c for c in cands if c[0] <= max(tol_al, cands[0][0] + 1.0)] if cands[0][0] <= tol_al else []
            melhor = None
            for nota, T in boas:     # peça simétrica: entre as candidatas equivalentes, a que põe os centros mais perto dos furos
                ds = [min((math.dist((T(c[1])[0] - ox, T(c[1])[1] - oy), fl[j]["c"]) for j in range(len(fl))), default=1e9) for c in cent]
                s = sum(ds) / len(ds)
                if melhor is None or s < melhor[0]: melhor = (s, T)
            if melhor:
                T = melhor[1]; b["_alinhamento"] = (T, dz)
                pares = sorted(((math.dist((T(c[1])[0] - ox, T(c[1])[1] - oy), fl[j]["c"]), ci, j) for ci, c in enumerate(cent) for j in range(len(fl))))
                usados = set()
                for dist, ci, j in pares:
                    i = cent[ci][0]
                    if ci in usados or j not in livres or dist > max(pedidos[i]["d"], 50.0): continue
                    fl[j]["pedido"] = {"d": pedidos[i]["d"], "orig": pedidos[i]["orig"], "via": "centro", "dist": round(dist, 1), "i": i, "X": cent[ci][2], "k": cent[ci][3]}
                    livres.discard(j); usados.add(ci); casados.add(i)
    resto = [i for i in range(len(pedidos)) if i not in casados]
    for i in sorted(resto, key=lambda i: -pedidos[i]["d"]):     # pelo tamanho: Ø pedido x largura medida mais próxima
        if not livres: sobra.append(pedidos[i]); continue
        j = min(livres, key=lambda j: abs(fl[j]["larg"] - pedidos[i]["d"]))
        fl[j]["pedido"] = {"d": pedidos[i]["d"], "orig": pedidos[i]["orig"], "via": "tamanho", "i": i}; livres.discard(j)
    return sobra


def trava_furos(b, sufixo=""):
    """Confere cada furo casado: largura nos eixos do furo >= d - TOL_FURO. Devolve os erros bloqueantes da marca."""
    erros = []
    pedidos = pedidos_da_chapa(b.get("chapa") or {}, sufixo)
    if not pedidos or not b.get("furos_info"): return erros
    casa_furos(b, pedidos)
    for k, f in enumerate(b["furos_info"], 1):
        p = f.get("pedido")
        if not p: continue
        larg = f["diam"] if f["circular"] else f["larg"]
        if larg < p["d"] - TOL_FURO:
            f["menor"] = True
            erros.append({"marca": b["marca"], "nc": b.get("nc", ""), "furo": k, "larg_mm": round(larg, 1), "d_mm": round(p["d"], 1),
                          "casamento": p["via"], "pedido": p["orig"],
                          "msg": f"Furo {k} da marca {b['marca']} menor que o tubo ({f1(larg)} mm < {f1(p['d'])} mm) - não emitir"})
    return erros


def nuvem(cx, cy, r, n=None):
    """Nuvem de revisão (círculo de arcos para fora) em volta de (cx, cy), raio r - polilinha de pontos."""
    n = n or max(8, int(2 * math.pi * r / 3.0))
    pts = []
    for i in range(n):
        a0, a1 = 2 * math.pi * i / n, 2 * math.pi * (i + 1) / n
        for t in (0.0, 0.25, 0.5, 0.75):
            a = a0 + (a1 - a0) * t; rr = r + 0.9 * math.sin(math.pi * t)
            pts.append([round(cx + rr * math.cos(a), 3), round(cy + rr * math.sin(a), 3)])
    return pts


# ---------------------------------------------------------------------------------------------------------------------------
# CONTORNO EXATO DO FURO DE TUBO NO NC (23/10/2026). O AS só corta a feature nas faces planas das dobras: na zona de dobra
# entre facetas sobra material (lasca) e o furo encolhe (medido no AS: cone 112,6 x 253,4 + lasca 12,3 x 48,9 para tubo
# Ø116,3; tubo principal da boca de lobo com o furo partido). O gerador calcula o contorno exato = cilindro do furo (eixo
# p0->p1, raio d/2) x superfície média da chapa, leva cada ponto para a planificação pela faceta em que ele cai (cada faceta
# ancorada nas linhas de dobra do próprio NC, que ficam no meio da zona de dobra) e grava uma cópia corrigida do NC; o
# original do AS fica ao lado como <n>.nc.as.dxf para auditoria.
# ---------------------------------------------------------------------------------------------------------------------------
N_FURO_EXATO = 96
REG_NC = "_planificacao_nc_corrigidos.json"


def _aresta_comum(fi, fj, tol):
    """Aresta de fi que corresponde a uma aresta de fj: (A1, A2, X1, X2, erro, mesmo_sentido) ou None."""
    par = None
    for a in range(len(fi)):
        A1, A2 = fi[a], fi[(a + 1) % len(fi)]
        for b2 in range(len(fj)):
            B1, B2 = fj[b2], fj[(b2 + 1) % len(fj)]
            for X1, X2, mesmo in ((B2, B1, False), (B1, B2, True)):
                e = max(math.dist(A1, X1), math.dist(A2, X2))
                if e < tol and (par is None or e < par[4]): par = (A1, A2, X1, X2, e, mesmo)
    return par


def _tol_arestas(faces, tol):
    lmin = min((math.dist(f[i], f[(i + 1) % len(f)]) for f in faces for i in range(len(f)) if math.dist(f[i], f[(i + 1) % len(f)]) > 1e-6), default=1.0)
    return min(max(tol, 15.0), 0.4 * lmin) if lmin > 2.5 * tol else tol


def _kabsch_esp(src, dst, esp):
    """Rígida 2D (rotação + translação; esp = espelha y antes) de mínimos quadrados src->dst. Devolve T(p)."""
    s2 = [(p[0], -p[1]) if esp else p for p in src]
    if len(s2) == 1:
        c, s_, tx, ty = 1.0, 0.0, dst[0][0] - s2[0][0], dst[0][1] - s2[0][1]
    else:
        c, s_, tx, ty = _kabsch(s2, dst)
    def T(p):
        x, y = (p[0], -p[1]) if esp else p
        return (c * x - s_ * y + tx, s_ * x + c * y + ty)
    return T


def mapas_facetas(faces, esp, dev, dobras_nc, G):
    """Mapa de cada faceta para o NC, ancorado nas linhas de dobra do NC. G(k, p3d) = mapa aproximado (desdobramento alinhado).
    Devolve [(base, deslocamento da face média, F, polígono local)|None] com F(p3d) -> NC; e as normais orientadas."""
    n = len(faces); bases = [_base_face(f) for f in faces]
    tol = _tol_arestas(faces, max(2.0, esp))
    # normais orientadas igual (arestas comuns percorridas em sentidos opostos) e lado da face média (para o lado do "dev")
    sinal = [1.0] * n; dobras = [None] * max(0, n - 1)
    for k in range(n - 1):
        if bases[k] is None or bases[k + 1] is None: continue
        par = _aresta_comum(faces[k], faces[k + 1], tol)
        if not par: continue
        dobras[k] = par
        sinal[k + 1] = sinal[k] * (-1.0 if par[5] else 1.0)
    lado = 0.0
    if dev and len(dev) >= 3 and bases[0]:
        dz0 = _dot3(_v(tuple(dev[0]), faces[0][0]), bases[0][3])
        lado = (1.0 if dz0 > 0 else -1.0) if abs(dz0) > 1e-3 else 0.0
    offs = [tuple(lado * esp / 2 * sinal[k] * x for x in bases[k][3]) if bases[k] else (0.0, 0.0, 0.0) for k in range(n)]
    # linha de dobra do NC de cada dobra k|k+1: a mais próxima da linha média do vão (pelo mapa aproximado). Âncora 3D = canto
    # vivo da superfície MÉDIA (interseção dos planos médios das duas facetas; a linha de dobra do NC fica no meio do arco, a
    # menos de R(θ/2 - tg θ/2) disso); dobra quase plana: linha média do vão deslocada para a face média
    ancora = [None] * max(0, n - 1)
    usadas = set()
    for k, par in enumerate(dobras):
        if not par: continue
        A1, A2, X1, X2 = par[:4]
        M1 = tuple((A1[t] + X1[t]) / 2 for t in range(3)); M2 = tuple((A2[t] + X2[t]) / 2 for t in range(3))
        n1, n2 = bases[k][3], bases[k + 1][3]; dv = _crz(n1, n2)
        o1, o2 = offs[k], offs[k + 1]
        if math.sqrt(_dot3(dv, dv)) > math.sin(math.radians(2.0)):
            P1 = tuple(faces[k][0][t] + o1[t] for t in range(3)); P2 = tuple(faces[k + 1][0][t] + o2[t] for t in range(3))
            def no_canto(M):       # ponto mais perto de M sobre a interseção dos dois planos médios (2 passos de projeção alternada)
                q = M
                for _ in range(60):
                    q = tuple(q[t] - n1[t] * _dot3(_v(q, P1), n1) for t in range(3))
                    q = tuple(q[t] - n2[t] * _dot3(_v(q, P2), n2) for t in range(3))
                return q
            M1, M2 = no_canto(M1), no_canto(M2)
        else:
            M1 = tuple(M1[t] + (o1[t] + o2[t]) / 2 for t in range(3)); M2 = tuple(M2[t] + (o1[t] + o2[t]) / 2 for t in range(3))
        g1, g2 = G(k, M1), G(k, M2)
        if g1 is None or g2 is None: continue
        best = None
        for j, (q1, q2) in enumerate(dobras_nc):
            for Q1, Q2 in ((q1, q2), (q2, q1)):
                e = math.dist(g1, Q1) + math.dist(g2, Q2)
                if best is None or e < best[0]: best = (e, j, Q1, Q2)
        L = math.dist(M1, M2)
        if best and best[0] < 2 * (15.0 + 0.05 * L) and best[1] not in usadas:
            usadas.add(best[1]); ancora[k] = (M1, M2, best[2], best[3])
    return {"faces": faces, "bases": bases, "offs": offs, "sinal": sinal, "ancora": ancora, "G": G, "esp": esp,
            "pols": [[_loc(bases[k], q) for q in faces[k]] if bases[k] else None for k in range(n)]}


def _desenvolve_medio(m, k0):
    """Desenvolvimento ISOMÉTRICO da superfície média a partir da faceta k0: cada faceta vizinha gira em torno do canto vivo médio
    (âncora 3D da dobra) até o plano da anterior. Devolve [R_k] com R_k(p3d) -> ponto 3D no plano médio de k0 (None = sem ligação)."""
    n = len(m["faces"]); R = [None] * n; R[k0] = lambda p: p
    nrm = [tuple(m["sinal"][k] * x for x in m["bases"][k][3]) if m["bases"][k] else None for k in range(n)]
    for passo in (1, -1):
        k = k0
        while 0 <= k + passo < n:
            kk = k + passo; f_ = min(k, kk)            # dobra f_ = f_|f_+1
            a_ = m["ancora"][f_]
            if a_ is None or nrm[kk] is None or R[k] is None: break
            M1, M2 = a_[0], a_[1]; ax = _un(_v(M2, M1))
            phi = math.atan2(_dot3(ax, _crz(nrm[kk], nrm[k])), _dot3(nrm[kk], nrm[k]))
            Rk = R[k]
            R[kk] = (lambda Rk, M1, ax, phi: (lambda p: Rk(_gira(p, M1, ax, phi))))(Rk, M1, ax, phi)
            k = kk
    return R


def contorno_exato(fu, X, k0, m, n=N_FURO_EXATO):
    """Furo de corte reto que deixa o tubo passar por toda a espessura: envoltória (casco convexo) dos contornos do tubo nas
    duas faces da chapa (tubo oblíquo: o furo de uma face fica deslocado e·tg(α) da outra), levados ao NC como o contorno médio."""
    cs = [contorno_superficie(fu, X, k0, m, n, f_) for f_ in (0.0, 2.0)]
    if any(c is None for c in cs): return None
    h = casco(cs[0] + cs[1])
    return h if len(h) >= 8 else None


def contorno_superficie(fu, X, k0, m, n=N_FURO_EXATO, fator=1.0):
    """Contorno (NC) do furo do tubo fu (p0, p1, d) numa superfície da chapa (fator x deslocamento da face média: 0 = face das
    faces do AS, 1 = média, 2 = a outra face) na parede cujo centro 3D é X (faceta k0). Cada ponto do círculo do tubo
    vai pela geratriz (paralela ao eixo) até o plano dessa superfície na faceta em que cai (menor distância ao polígono da faceta); as
    facetas são desenvolvidas sem distorção em torno de k0 (cantos vivos da superfície média) e esse desenvolvimento local é
    posto no NC pelo melhor ajuste rígido às linhas de dobra do NC perto do furo (espelho = sentido do mapa aproximado)."""
    faces, bases, offs, pols, G = m["faces"], m["bases"], m["offs"], m["pols"], m["G"]
    p0, p1 = tuple(fu["p0"]), tuple(fu["p1"]); u = _un(_v(p1, p0)); r = fu["d"] / 2
    a = _un(_crz((0.0, 0.0, 1.0) if abs(u[2]) < 0.9 else (1.0, 0.0, 0.0), u)); b2 = _crz(u, a)
    # oblongo (PAG_FurosSerie, mesma regra do FuroTubo.NaFace do C#): 2 semicírculos de Ø d com centros a ±h na direção "u" do plano
    h = 0.0
    if fu.get("comp", 0.0) > fu["d"] + 1e-6 and fu.get("u") and len(fu["u"]) == 3:
        w = tuple(float(x) for x in fu["u"]); w = _v(w, tuple(u[j] * _dot3(w, u) for j in range(3)))
        if math.sqrt(_dot3(w, w)) > 1e-9: a = _un(w); b2 = _crz(u, a); h = (fu["comp"] - fu["d"]) / 2
    ext = max(fu["d"], fu.get("comp") or 0.0)
    R = _desenvolve_medio(m, k0); b0 = bases[k0]
    L = lambda k, p: _loc(b0, R[k](p))
    # ajuste local -> NC pelas âncoras próximas (pelo menos as 2 mais perto); sem âncora: mapa aproximado da faceta k0
    near = []
    for f_, a_ in enumerate(m["ancora"]):
        if a_ is None or R[f_] is None: continue
        M1, M2, Q1, Q2 = a_
        near.append((_dist_seg3(X, M1, M2), f_, M1, M2, Q1, Q2))
    near.sort(key=lambda x: x[0])
    sel = [x for x in near if x[0] <= ext + 20] or near[:2]
    if len(sel) < 2 and near: sel = near[:2]
    if sel:
        src = [L(x[1], x[2]) for x in sel] + [L(x[1], x[3]) for x in sel]; dst = [x[4] for x in sel] + [x[5] for x in sel]
        P3 = lambda x, y: tuple(b0[0][t] + b0[1][t] * x + b0[2][t] * y for t in range(3))
        g0, gx, gy = G(k0, P3(0, 0)), G(k0, P3(100, 0)), G(k0, P3(0, 100))
        det = (gx[0] - g0[0]) * (gy[1] - g0[1]) - (gx[1] - g0[1]) * (gy[0] - g0[0])
        T = _kabsch_esp(src, dst, det < 0)
        mapa = lambda k, p: T(L(k, p))
    else:
        mapa = lambda k, p: G(k0, R[k](p))
    pts = []
    meia = n // 2
    for i in range(n):
        if h > 0:     # meia volta em +h (de -90° a +90°) e meia volta em -h (de +90° a 270°), extremos incluídos
            um = i < meia; t = (-math.pi / 2 if um else math.pi / 2) + math.pi * (i % meia) / (meia - 1)
            cc = tuple(p0[j] + a[j] * (h if um else -h) for j in range(3))
        else:
            t = 2 * math.pi * i / n; cc = p0
        c = tuple(cc[j] + (a[j] * math.cos(t) + b2[j] * math.sin(t)) * r for j in range(3))
        best = None
        for k in range(len(faces)):
            if bases[k] is None or R[k] is None: continue
            bk, off, pol = bases[k], offs[k], pols[k]
            P = (faces[k][0][0] + off[0] * fator, faces[k][0][1] + off[1] * fator, faces[k][0][2] + off[2] * fator)
            den = _dot3(u, bk[3])
            if abs(den) < 0.05: continue
            s_ = _dot3(_v(P, c), bk[3]) / den
            q = (c[0] + u[0] * s_, c[1] + u[1] * s_, c[2] + u[2] * s_)
            if math.dist(q, X) > 1.5 * ext + 50 + 4 * m.get("esp", 0): continue          # outra parede
            lp = _loc(bk, q)
            d_ = 0.0 if _dentro(lp, pol) else _dist_poli(lp, pol)
            if best is None or d_ < best[0]: best = (d_, k, q)
        if best is None or best[0] > 0.6 * fu["d"]: return None
        # leva para o plano médio da faceta (mesmas coordenadas no plano) antes do desenvolvimento médio
        k, q = best[1], best[2]; off = offs[k]
        q = (q[0] + off[0] * (1 - fator), q[1] + off[1] * (1 - fator), q[2] + off[2] * (1 - fator))
        pts.append(mapa(k, q))
    return pts


def _dist_seg3(p, a, b2):
    d = _v(b2, a); L2 = _dot3(d, d)
    t = 0.0 if L2 < 1e-12 else max(0.0, min(1.0, _dot3(_v(p, a), d) / L2))
    return math.dist(p, (a[0] + d[0] * t, a[1] + d[1] * t, a[2] + d[2] * t))


def _sha(arq):
    import hashlib
    with open(arq, "rb") as f: return hashlib.sha256(f.read()).hexdigest()


def nc_fonte(arq, registro):
    """NC original do AS para ler: <n>.nc.as.dxf quando <n>.nc.dxf é a correção gravada por este gerador (hash no registro);
    senão o próprio <n>.nc.dxf (o AS gerou de novo)."""
    orig = arq[:-4] + ".as.dxf"
    reg = registro.get(os.path.basename(arq)) or {}
    if os.path.exists(orig) and os.path.exists(arq) and reg.get("sha256") == _sha(arq): return orig
    return arq


def _ponto_pol(p, pol, tol):
    return _dentro(p, pol) or _dist_poli(p, pol) <= tol


def _cadeias(ents, pontos):
    """Agrupa entidades em cadeias pelos extremos (contornos do AS feitos de LINEs)."""
    pend = [(e, pontos(e)) for e in ents]; pend = [x for x in pend if x[1]]; r = []
    while pend:
        e, ps = pend.pop(0); grupo, cad = [e], list(ps); mudou = True
        while mudou and pend:
            mudou = False
            for i, (e2, p2) in enumerate(pend):
                if min(math.dist(cad[-1], p2[0]), math.dist(cad[-1], p2[-1]), math.dist(cad[0], p2[0]), math.dist(cad[0], p2[-1])) < 0.05:
                    cad += p2; grupo.append(e2); pend.pop(i); mudou = True; break
        r.append((grupo, cad))
    return r


def grava_nc_exato(arq, fonte, exatos, registro):
    """Grava <n>.nc.dxf = fonte do AS sem os contornos internos do AS que pertencem a cada furo exato (furo partido, lascas:
    cadeia com a maior parte dos pontos dentro do furo exato) + uma LWPOLYLINE fechada por furo (layer InnerContours).
    Original do AS em <n>.nc.as.dxf. Devolve (avisos, nº de furos aplicados)."""
    doc = ezdxf.readfile(fonte); msp = doc.modelspace(); avisos = []; validos = []
    def pontos(e):
        try: return [(v.x, v.y) for v in ezpath.make_path(e).flattening(0.4)]
        except Exception: return []
    cadeias = _cadeias([e for e in msp if e.dxf.layer == "InnerContours"], pontos)
    for pol, rot in exatos:
        tol = 3.0
        def frac(ps): return sum(1 for p in ps if _ponto_pol(p, pol, tol)) / len(ps)
        dentro = [g_ for g_ in cadeias if frac(g_[1]) >= 0.5]
        # outra cadeia do AS entrando no furo exato (ex.: outro furo encostado): não mexe neste furo
        cruza = [g_ for g_ in cadeias if g_ not in dentro and any(_dentro(p, pol) and _dist_poli(p, pol) > tol for p in g_[1])]
        if not dentro or cruza:
            avisos.append(f"AVISO {os.path.basename(arq)} {rot}: contorno exato não aplicado (" + ("contorno do AS cruzando o furo" if cruza else "sem furo do AS no lugar") + ")")
            continue
        for grupo, _ in dentro:
            for e in grupo: msp.delete_entity(e)
            cadeias.remove((grupo, _))
        validos.append((pol, rot))
    if not validos: return avisos, 0
    for pol, rot in validos:
        msp.add_lwpolyline([(round(x, 4), round(y, 4)) for x, y in pol], close=True, dxfattribs={"layer": "InnerContours"})
    orig = arq[:-4] + ".as.dxf"
    if os.path.abspath(fonte) == os.path.abspath(arq): shutil.copy2(arq, orig)
    tmp = arq + ".tmp"; doc.saveas(tmp); os.replace(tmp, arq)
    registro[os.path.basename(arq)] = {"sha256": _sha(arq), "original": os.path.basename(orig), "furos": [rot for _, rot in validos]}
    return avisos, len(validos)


def furos_exatos(b, dev=None):
    """Contornos exatos dos furos de tubo casados pelo centro projetado: [(polígono NC, rótulo)] em coordenadas do NC."""
    pedidos = pedidos_da_chapa(b.get("chapa") or {}, b.get("sufixo", ""))
    if not any(p.get("p0") and p.get("p1") for p in pedidos) or not b.get("faces"): return []
    pts = [p for _, c in b["contornos"] for p in c]
    if not pts: return []
    x0, y0 = min(p[0] for p in pts), min(p[1] for p in pts)
    tmp = dict(b, x0=x0, y0=y0, W=max(p[0] for p in pts) - x0, H=max(p[1] for p in pts) - y0)
    tmp["furos_info"] = furos(tmp)
    if not tmp["furos_info"]: return []
    casa_furos(tmp, pedidos)
    al = tmp.get("_alinhamento")
    if not al: return []
    T, dz = al
    faces = [[tuple(q) for q in f] for f in b["faces"] if len(f) >= 3]
    G = lambda k, p: T(dz[k][1](p)) if dz[k] else None
    mapas = mapas_facetas(faces, b.get("esp", 0.0), dev, b["dobras"], G)
    r = []
    for j, f in enumerate(tmp["furos_info"], 1):
        p = f.get("pedido") or {}
        if p.get("via") != "centro" or not p.get("X"): continue
        fu = pedidos[p["i"]]
        pol = contorno_exato(fu, p["X"], p["k"], mapas)
        tam = f"{f1(fu['d'])} x {f1(fu['comp'])}" if fu.get("comp", 0.0) > fu["d"] + 1e-6 else f"Ø{f1(fu['d'])}"
        if pol and len(pol) >= 8: r.append((pol, f"furo {j} ({fu['orig']}, {tam})"))
    return r


def corrige_nc(b, arq, registro, dev=None):
    """Aplica os contornos exatos no NC da marca e recarrega a geometria do bloco do NC corrigido. Devolve mensagens."""
    fonte = nc_fonte(arq, registro)
    if fonte != arq:
        b["contornos"], b["dobras"] = nc_geometria(fonte)
    ex = furos_exatos(b, dev)
    if not ex:
        if fonte != arq:     # correção antiga e o plano não pede mais furo exato: volta o NC do AS
            shutil.copy2(fonte, arq)
        elif os.path.exists(arq[:-4] + ".as.dxf"):      # NC novo do AS sem furo exato: tira a cópia de auditoria velha
            os.remove(arq[:-4] + ".as.dxf")
        registro.pop(os.path.basename(arq), None)
        return []
    avisos, n = grava_nc_exato(arq, fonte, ex, registro)
    if n:
        b["contornos"], b["dobras"] = nc_geometria(arq)
        b["nc_exato"] = n
    elif fonte != arq:
        shutil.copy2(fonte, arq); registro.pop(os.path.basename(arq), None)
    return avisos + ([f"NC {os.path.basename(arq)}: {n} furo(s) de tubo com contorno exato (original do AS em {os.path.basename(arq)[:-4]}.as.dxf)"] if n else [])


TOL_FURO_IGUAL = 0.15    # mm: furos oblongos cujo comprimento, largura e ordenadas diferem menos que isso desenham UM detalhe e UMA tabela


def furos_iguais(f, g):
    """Mesmo furo para o desenho: caixa e as 16 ordenadas (nos eixos próprios) iguais dentro de TOL_FURO_IGUAL."""
    if abs(f["comp"] - g["comp"]) > TOL_FURO_IGUAL or abs(f["larg"] - g["larg"]) > TOL_FURO_IGUAL: return False
    if len(f["ordenadas"]) != len(g["ordenadas"]): return False
    return all(abs(a[0] - c[0]) <= TOL_FURO_IGUAL and abs(a[1] - c[1]) <= TOL_FURO_IGUAL for a, c in zip(f["ordenadas"], g["ordenadas"]))


def agrupar_furos_iguais(fl):
    """30/10/2026 (FP-01: 16 oblongos 20 x 100 idênticos = 16 detalhes + 16 tabelas iguais): o 1º de cada grupo de furos não circulares iguais
    guarda f["grupo"] = [números dos furos do grupo] e é o único com detalhe e tabela (f["det"]); os demais ficam sem f["det"].
    Cada furo mantém a sua linha de texto (posição X/Y do centro)."""
    reps = []
    for k, f in enumerate(fl, 1):
        if not f.get("det"): continue
        r = next((r for r in reps if furos_iguais(f, fl[r[0] - 1])), None)
        if r is None: reps.append([k]); f["grupo"] = reps[-1]
        else: r.append(k); f["det"] = None


def rotulo_furos(ks):
    """[2, 3, 5..18] -> '2, 3, 5 A 18' (sequência de 3+ vira 'a A b')."""
    partes, i = [], 0
    while i < len(ks):
        j = i
        while j + 1 < len(ks) and ks[j + 1] == ks[j] + 1: j += 1
        partes += [f"{ks[i]} A {ks[j]}"] if j - i >= 2 else [str(v) for v in ks[i:j + 1]]
        i = j + 1
    return ", ".join(partes)


def texto_furo(k, f, b):
    """Linha do furo: tamanho nos eixos do furo (Ø do tubo do plano quando houver) e posição do centro para traçagem."""
    d = b.get("furo_d")
    if f["circular"]:
        t = f"FURO {k}: Ø{f1(f.get('diam') or f['comp'])}" + (f" (TUBO Ø{f1(d)})" if d else "")
    else:
        t = f"FURO {k}: " + (f"TUBO Ø{f1(d)} - " if d else "") + f"{f1(f['larg'])} x {f1(f['comp'])} (EIXOS DO FURO, VER DETALHE)"
    r = f.get("ref")
    if r:
        t += f" | CENTRO: L{r['k']} + {f1(r['s'])} DO PONTO 1, {f1(abs(r['d']))} À {'ESQUERDA' if r['d'] > 0 else 'DIREITA'}"
    t += f" | X={f1(f['c'][0])} Y={f1(f['c'][1])}"
    if f.get("menor"):
        t += f" | FURO MENOR QUE O PEDIDO: {f1(f['diam'] if f['circular'] else f['larg'])} < {f1(f['pedido']['d'])} - NÃO EMITIR"
    return t


def _cruza_caixa(seg, cx):
    """Segmento cruza/entra na caixa (Liang-Barsky)."""
    (x1, y1), (x2, y2) = seg; x0b, y0b, x1b, y1b = cx
    t0, t1, dx, dy = 0.0, 1.0, x2 - x1, y2 - y1
    for p, q in ((-dx, x1 - x0b), (dx, x1b - x1), (-dy, y1 - y0b), (dy, y1b - y1)):
        if abs(p) < 1e-12:
            if q < 0: return False
        else:
            t = q / p
            if p < 0: t0 = max(t0, t)
            else: t1 = min(t1, t)
            if t0 > t1: return False
    return True


def _segmentos(ops):
    for o in ops:
        if o["op"] == "linha": yield (o["p1"], o["p2"])
        elif o["op"] == "poli":
            p = o["pts"]
            for i in range(len(p) - 1): yield (p[i], p[i + 1])
            if not o.get("aberta"): yield (p[-1], p[0])


def coluna_furos(b):
    """Posições (papel) do detalhe e da tabela de ordenadas de cada furo não circular, nas colunas da direita (várias colunas lado
    a lado quando passa da altura do bloco); a 1ª entrada é a tabela de linhas de dobra/ordenadas, quando existe."""
    col0 = round(b["ox"] + b["vw"] + b.get("extra_dir", 0) + 26, 2)
    topo = b["oy"] + b["bh"] - 14
    pos, iniciais = [], (1 if b["tab_h"] else 0)
    for (k, f), (c, yo) in zip([(k, f) for k, f in enumerate(b.get("furos_info", []), 1) if f.get("det")], b["col_pos"][iniciais:]):
        d = f["det"]; colx = round(col0 + c * (b["col_w"] + COL_GAP), 2); y = topo - yo
        dcx = colx + 4 + f["comp"] / d["sd"] / 2; dcy = y - 7 - f["larg"] / d["sd"] / 2
        pos.append({"k": k, "f": f, "colx": colx, "ytit": y - 3.0, "dcx": dcx, "dcy": dcy, "ytab": round(y - d["dh"], 2)})
    return pos


CADEIA_MIN_FUROS = 3     # 30/10/2026 (FP-01, 18 furos): com 3+ furos, X/Y dos centros em cota CONTÍNUA (1 fileira embaixo, 1 à direita)
TOL_CADEIA = 0.5         # mm reais: centros mais perto que isso viram o mesmo ponto da cadeia (16 furos em Y=1649,7..1649,9)


def fileiras_cotas_furos(nf):
    """Fileiras de cota reservadas embaixo e à direita: uma por furo (escada antiga, até 2 furos) ou 2 (cadeia + segmentos curtos)."""
    return nf if nf < CADEIA_MIN_FUROS else 2


def nos_cadeia(vals, fim, tol=TOL_CADEIA):
    """Pontos da cadeia (mm reais, origem na borda): 0, centros distintos (grupo dentro de tol -> média), fim (borda oposta)."""
    g = []
    for v in sorted(vals):
        if g and v - g[-1][-1] <= tol: g[-1].append(v)
        else: g.append([v])
    meio = [sum(x) / len(x) for x in g]
    return [0.0] + [v for v in meio if tol < v < fim - tol] + [fim]


def cabe_na_cota(val_real, s):
    """O número (2,5 mm, Arial) cabe entre os traços do segmento (folga Dimgap 0,8 de cada lado + 0,5)."""
    return abs(val_real) / s >= larg_texto(f1(round(abs(val_real), 1)), 2.5) + 2.1


def cotas_cadeia(nos, s, borda, pos1, pos2, vertical):
    """Cota contínua: um op 'cota' por segmento, todos na mesma linha (pos1); segmento cujo número não cabe vai para pos2
    (mesma cadeia, uma fileira abaixo/à direita). Nenhum segmento é omitido: o que não cabe na fileira vai
    para a seguinte (a cadeia fecha na cota total). borda = coordenada de papel da borda de onde saem as linhas de chamada; nos em papel."""
    ops = []
    for i in range(len(nos) - 1):
        a, c = nos[i], nos[i + 1]
        if abs(c - a) < 1e-6: continue
        ok = cabe_na_cota((c - a) * s, s)
        lin = pos1 if ok else pos2
        txt = f1(round(abs(c - a) * s, 1))      # 1 casa: o PAG-COTA arredonda para inteiro e a soma da cadeia se afastaria da posição real (até ~1,3 mm)
        if vertical: ops.append({"op": "cota", "p1": [borda, a], "p2": [borda, c], "pl": [lin, a], "rot": 90, "fator": s, "texto": txt})
        else: ops.append({"op": "cota", "p1": [a, borda], "p2": [c, borda], "pl": [a, lin], "rot": 0, "fator": s, "texto": txt})
    return ops


def ops_furos(b, P, s, xa, ya, dy, existentes=()):
    """Furos: na chapa só marca de centro + eixos do furo (linhas) e o rótulo Fk num vão sem linhas; X/Y do centro cotados FORA da
    chapa (embaixo e à direita, pontos nas bordas); detalhe nos eixos do furo na coluna da direita; uma linha de texto por furo."""
    ops, xb = [], xa + b["vw"]
    base = ya - dy - (6.0 if (b["tabela"] or b["ordenadas"]) else 0.0)      # abaixo da cota total (e do texto ORIGEM)
    lst = b.get("furos_info", [])
    cadeia = len(lst) >= CADEIA_MIN_FUROS
    if cadeia:      # X e Y dos centros em cota contínua: os valores absolutos continuam no texto FURO k (X=... Y=...)
        nx = [xa + v / s for v in nos_cadeia([f["c"][0] for f in lst], b["W"])]
        ny = [ya + v / s for v in nos_cadeia([f["c"][1] for f in lst], b["H"])]
        ops += cotas_cadeia([round(v, 3) for v in nx], s, ya, base - 7.0, base - 14.0, False)
        ops += cotas_cadeia([round(v, 3) for v in ny], s, xb, xb + 7.0, xb + 14.0, True)
    rot = []
    for k, f in enumerate(lst):
        Q = lambda x, y: P((x + b["x0"], y + b["y0"]))
        c = Q(*f["c"]); u, v = f["u"], f["v"]
        hu, hv = f["comp"] / 2 / s + 3.0, f["larg"] / 2 / s + 3.0
        ops.append({"op": "linha", "p1": [round(c[0] - u[0] * hu, 3), round(c[1] - u[1] * hu, 3)], "p2": [round(c[0] + u[0] * hu, 3), round(c[1] + u[1] * hu, 3)]})   # eixo maior
        ops.append({"op": "linha", "p1": [round(c[0] - v[0] * hv, 3), round(c[1] - v[1] * hv, 3)], "p2": [round(c[0] + v[0] * hv, 3), round(c[1] + v[1] * hv, 3)]})   # eixo menor
        if not cadeia:      # até 2 furos: X/Y de cada centro desde a origem (escada; FP-02 e testes antigos iguais)
            yk = base - 7.0 * (k + 1)
            ops.append({"op": "cota", "p1": [xa, ya], "p2": [c[0], ya], "pl": [xa, yk], "rot": 0, "fator": s})          # X do centro
            xk = xb + 7.0 * (k + 1)
            ops.append({"op": "cota", "p1": [xb, ya], "p2": [xb, c[1]], "pl": [xk, ya], "rot": 90, "fator": s})         # Y do centro
        rot.append((k, c, max(hu, hv)))
        if f.get("menor"):        # furo menor que o tubo: nuvem vermelha em volta (antes do rótulo, que desvia dela)
            rn = max(f["comp"], f["larg"]) / 2 / s + 1.5
            ops.append({"op": "poli", "pts": nuvem(c[0], c[1], rn), "aberta": False, "cor": 1, "larg": 0.35})
            rot[-1] = (k, c, max(hu, hv, rn + 1.0))
    # rótulo Fk perto do furo, num ponto em que a caixa do texto não cruza linha nenhuma (dobras, contornos, eixos)
    segs = list(_segmentos(list(existentes) + ops))
    vx0, vy0 = xa, ya
    for k, c, r0 in rot:
        txt = f"F{k + 1}"; w, h = larg_texto(txt, 2.0) + 0.8, 2.8; pos = None
        for i in range(8):
            for ang in (90, 45, 135, 0, 180, -45, -135, -90):
                x = c[0] + math.cos(math.radians(ang)) * (r0 + 1.5 + 2.5 * i); y = c[1] + math.sin(math.radians(ang)) * (r0 + 1.5 + 2.5 * i)
                cx = (x - w / 2, y - h / 2, x + w / 2, y + h / 2)
                if not any(_cruza_caixa(sg, cx) for sg in segs): pos = (x, y); break
            if pos: break
        if pos is None:
            # sem vão entre as linhas (ex.: virola com calandragem a cada ~4 mm no papel): rótulo logo acima da borda de cima, na
            # vertical do centro (a cota X do centro, embaixo, fica na mesma vertical)
            yb = ya + b["vh"]
            for i in range(6):
                x, y = c[0] + (i % 2 * 2 - 1) * (i // 2) * (w + 0.5), yb + 2.6
                cx = (x - w / 2, y - h / 2, x + w / 2, y + h / 2)
                if not any(_cruza_caixa(sg, cx) for sg in segs): pos = (x, y); break
        pos = pos or (c[0], ya + b["vh"] + 2.6)
        ops.append({"op": "texto", "x": round(pos[0], 3), "y": round(pos[1] - 1.0, 3), "txt": txt, "alt": 2.0, "anexo": 5})
    # detalhe de cada furo não circular, nos eixos do furo (eixo maior na horizontal), na coluna da direita
    for p in coluna_furos(b):
        f, sd = p["f"], p["f"]["det"]["sd"]
        g = f.get("grupo") or [p["k"]]
        nome = f"FURO {p['k']}" if len(g) == 1 else f"FUROS {rotulo_furos(g)} ({len(g)}x)"
        ops.append({"op": "texto", "x": p["colx"], "y": p["ytit"], "txt": f"DETALHE {nome} - ESC. 1:{f1(sd)}", "alt": 2.0, "anexo": 7})
        loc = [((q[0] - f["c"][0]) * f["u"][0] + (q[1] - f["c"][1]) * f["u"][1], (q[0] - f["c"][0]) * f["v"][0] + (q[1] - f["c"][1]) * f["v"][1]) for q in f["pts"]]
        ops.append({"op": "poli", "pts": [[round(p["dcx"] + x / sd, 3), round(p["dcy"] + y / sd, 3)] for x, y in loc], "aberta": False})
        a2, b2 = f["comp"] / 2 / sd, f["larg"] / 2 / sd
        ops.append({"op": "linha", "p1": [p["dcx"] - a2 - 2, p["dcy"]], "p2": [p["dcx"] + a2 + 2, p["dcy"]]})
        ops.append({"op": "linha", "p1": [p["dcx"], p["dcy"] - b2 - 2], "p2": [p["dcx"], p["dcy"] + b2 + 2]})
        ops.append({"op": "cota", "p1": [p["dcx"] - a2, p["dcy"]], "p2": [p["dcx"] + a2, p["dcy"]], "pl": [p["dcx"] - a2, p["dcy"] - b2 - 6], "rot": 0, "fator": sd})     # comprimento
        ops.append({"op": "cota", "p1": [p["dcx"], p["dcy"] - b2], "p2": [p["dcx"], p["dcy"] + b2], "pl": [p["dcx"] + a2 + 6, p["dcy"] - b2], "rot": 90, "fator": sd})  # largura
    # uma linha por furo (FURO 1..n), embaixo de tudo, alinhada à esquerda da vista
    for i, f in enumerate(lst):
        ops.append({"op": "texto", "x": xa, "y": base - 7.0 * fileiras_cotas_furos(len(lst)) - 5.0 * (i + 1), "txt": texto_furo(i + 1, f, b), "alt": 2.0, "anexo": 7})
    return ops


def ops_bloco(b):
    s, ops = b["esc"], []
    vx, vy = b["ox"] + 14, b["oy"] + 14 + b.get("extra_baixo", 0)    # canto inferior esquerdo da vista (14 mm para as cotas + furos)
    P = lambda p: [round(vx + (p[0] - b["x0"]) / s, 3), round(vy + (p[1] - b["y0"]) / s, 3)]
    for lay, c in b["contornos"]:
        ops.append({"op": "poli", "pts": [P(p) for p in c], "aberta": math.dist(c[0], c[-1]) > 0.1})
    # linhas de dobra/calandragem (tracejadas) e o número de cada uma (espaçados no papel)
    ult = None
    for k, (a, c) in enumerate(b["dobras"], 1):
        ops.append({"op": "linha", "p1": P(a), "p2": P(c), "tipo": "TRACEJADA"})
        if b["tabela"]:
            topo = c if c[1] >= a[1] else a
            q = P(topo)
            if ult is None or math.dist(q, ult) >= 6.0:
                ops.append({"op": "texto", "x": q[0], "y": q[1] + 1.2, "txt": "L" + str(k), "alt": 2.0, "anexo": 8})
                ult = q
    # cotas totais (fator = escala -> valor real)
    xa, xb, ya, yb = vx, vx + b["vw"], vy, vy + b["vh"]
    dy = 12 if b["ordenadas"] else 8                 # abaixo dos números das estações
    ops.append({"op": "cota", "p1": [xa, ya], "p2": [xb, ya], "pl": [xa, ya - dy], "rot": 0, "fator": s})
    ops.append({"op": "cota", "p1": [xa, ya], "p2": [xa, yb], "pl": [xa - 8, ya], "rot": 90, "fator": s})
    # perfil dobrado: cadeia das dobras na largura (linhas paralelas)
    if b["tipo"] == "perfil" and b["dobras"]:
        horiz = all(abs(c[1] - a[1]) < abs(c[0] - a[0]) for a, c in b["dobras"])
        if horiz:      # dobras ao longo de X: cadeia vertical à direita (posições em Y)
            ys = sorted({round((a[1] + c[1]) / 2, 2) for a, c in b["dobras"]})
            cad = [b["y0"]] + ys + [b["y0"] + b["H"]]
            for i in range(len(cad) - 1):
                ops.append({"op": "cota", "p1": [xb, P((b["x0"], cad[i]))[1]], "p2": [xb, P((b["x0"], cad[i + 1]))[1]], "pl": [xb + 7, ya], "rot": 90, "fator": s})
        else:
            xs = sorted({round((a[0] + c[0]) / 2, 2) for a, c in b["dobras"]})
            cad = [b["x0"]] + xs + [b["x0"] + b["W"]]
            for i in range(len(cad) - 1):
                ops.append({"op": "cota", "p1": [P((cad[i], b["y0"]))[0], yb], "p2": [P((cad[i + 1], b["y0"]))[0], yb], "pl": [xa, yb + 6], "rot": 0, "fator": s})
    if b["tabela"] or b["ordenadas"]:
        ops.append({"op": "texto", "x": xa, "y": ya - dy - 5.5, "txt": "ORIGEM (0,0) = CANTO INFERIOR ESQUERDO", "alt": 2.0, "anexo": 7})
    if b["ordenadas"]:
        # estações: traço curto embaixo da vista + número (a cada 2 estações para não encostar)
        for k, (xk, y0k, y1k) in enumerate(b["ordenadas"]):
            q = P((xk, b["y0"]))
            ops.append({"op": "linha", "p1": [q[0], ya - 1.5], "p2": [q[0], ya + 1.5]})
            if k % 2 == 0: ops.append({"op": "texto", "x": q[0], "y": ya - 2.5, "txt": "E" + str(k), "alt": 2.0, "anexo": 2})
    if b["chapa"].get("tipo") != "anel_plano": ops += ops_furos(b, P, s, xa, ya, dy, ops)     # anel plano: o furo já sai pelos raios
    # raios dos anéis/discos planos
    c = b["chapa"]
    if c.get("tipo") == "anel_plano":
        r = f"R={f1(c.get('de', 0) / 2)}" + (f" / R={f1(c.get('di', 0) / 2)}" if c.get("di", 0) > 0 else "")
        ops.append({"op": "texto", "x": xa + b["vw"] / 2, "y": ya + b["vh"] / 2, "txt": r, "alt": TXT, "anexo": 5})
    # título (sublinhado) + sub com escala, chapa e desenvolvido
    ops.append({"op": "titulo", "x": round(b["ox"] + b["bw"] / 2, 2), "y": b["oy"] + b["bh"] - 1, "txt": b["titulo"], "sub": b["sub"]})   # anexo 8 = centro embaixo
    return ops


def tabela_bloco(b):
    if b["ordenadas"]:
        return {"x0": round(b["ox"] + b["vw"] + b.get("extra_dir", 0) + 26, 2), "ytopo": round(b["oy"] + b["bh"] - 14, 2), "titulo": f"ORDENADAS - MARCA {b['marca']}",
                "colunas": [{"nome": "EST.", "larg": 10}, {"nome": "X", "larg": 15.5}, {"nome": "Y INF.", "larg": 15.5}, {"nome": "Y SUP.", "larg": 15.5}],
                "linhas": [{"cel": ["E" + str(k), f1(xk - b["x0"]), f1(y0k - b["y0"]), f1(y1k - b["y0"])]} for k, (xk, y0k, y1k) in enumerate(b["ordenadas"])]}
    linhas = []
    for k, (a, c) in enumerate(b["dobras"], 1):
        (p, q) = (a, c) if a[1] <= c[1] else (c, a)
        linhas.append({"cel": ["L" + str(k), f1(p[0] - b["x0"]), f1(p[1] - b["y0"]), f1(q[0] - b["x0"]), f1(q[1] - b["y0"])]})
    return {"x0": round(b["ox"] + b["vw"] + b.get("extra_dir", 0) + 26, 2), "ytopo": round(b["oy"] + b["bh"] - 14, 2), "titulo": f"LINHAS DE DOBRA - MARCA {b['marca']}",
            "colunas": [{"nome": "LINHA", "larg": 10}, {"nome": "X1", "larg": 15.5}, {"nome": "Y1", "larg": 15.5}, {"nome": "X2", "larg": 15.5}, {"nome": "Y2", "larg": 15.5}],
            "linhas": linhas}


def tabelas_bloco(b):
    """Tabelas do bloco: linhas de dobra / ordenadas da faixa e, para cada furo não circular, as ordenadas do furo nos eixos dele."""
    r = [tabela_bloco(b)] if (b["tabela"] or b["ordenadas"]) else []
    for p in coluna_furos(b):
        g = p["f"].get("grupo") or [p["k"]]; varios = len(g) > 1
        r.append({"x0": p["colx"], "ytopo": p["ytab"], "titulo": f"{len(g)} FUROS - ORDENADAS" if varios else f"FURO {p['k']} - ORDENADAS",
                  "colunas": [{"nome": "PT", "larg": 12 if varios else 10}, {"nome": "X (MAIOR)", "larg": 22 if varios else 18}, {"nome": "Y (MENOR)", "larg": 22 if varios else 18}],
                  "linhas": [{"cel": [f"P{i + 1}", f1(x), f1(y)]} for i, (x, y) in enumerate(p["f"]["ordenadas"])]})
    return r


def area_poligono(pts):
    """Área (mm², sem sinal) pela fórmula do laço; aceita o último ponto repetido."""
    return abs(sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(pts, pts[1:] + pts[:1]))) / 2.0


def densidade(mat):
    """kg/m³: inox (A240/AISI/INOX) 7930; demais aços 7850."""
    m = (mat or "").upper().replace(" ", "")
    return 7930.0 if m.startswith(("A240", "AISI", "INOX", "ASTMA240")) else 7850.0


def massa_planificacao(b):
    """Massa da peça pela planificação do NC: (contorno externo - furos internos) x espessura x densidade."""
    ext = sum(area_poligono(c) for lay, c in b["contornos"] if lay == "OuterContours")
    furos = sum(area_poligono(c) for lay, c in b["contornos"] if lay == "InnerContours")
    area = max(ext - furos, 0.0) / 1e6
    rho = densidade(b.get("mat"))
    return {"marca": b["marca"], "nc": b["nc"], "area_m2": round(area, 6), "esp_mm": b["esp"], "mat": b.get("mat", ""),
            "densidade_kg_m3": rho, "massa_kg": round(area * b["esp"] / 1000.0 * rho, 3), "origem": "planificacao"}


def diametro_tubo(c, sufixo):
    """Ø do tubo que passa no furo, pelo plano: ramal da boca de lobo no tubo principal ("<id>-TUBO") ou "furos"[].d quando
    todos os furos da chapa têm o mesmo Ø; None quando não dá para saber qual furo é qual."""
    if c.get("tipo") == "boca_lobo" and sufixo == "TUBO": return None if c.get("furos") else c.get("d", 300)
    ds = {round(float(f.get("d", 0)), 3) for f in c.get("furos", []) or [] if f.get("d")}
    return ds.pop() if len(ds) == 1 else None


def carrega_planos(arqs):
    """Um ou mais planos separados por ';' (o 1º manda no 'projeto'; ids repetidos: vale o último)."""
    plano, chapas = {}, {}
    for a in [s for s in arqs.split(";") if s.strip()]:
        if not os.path.exists(a): print(f"AVISO: plano não encontrado {a}"); continue
        p = json.load(open(a, encoding="utf-8-sig"))
        if not plano: plano = p
        for c in p.get("chapas", []):
            if c.get("id"): chapas[c["id"]] = c
    return plano, chapas


def chapa_do_item(chapas, id_):
    """Chapa do plano para o id do detalhe: '<id>#<sufixo>' (gomos/peças de Loft) e '<id>-TUBO' (tubo principal da boca de lobo,
    peça extra criada pelo plugin quando o plano tem "comp" > 0). Devolve (chapa, sufixo); tipo '?' quando não acha."""
    base, _, suf = id_.partition("#")
    if base in chapas: return chapas[base], suf
    if base.upper().endswith("-TUBO") and base[:-5] in chapas: return chapas[base[:-5]], "TUBO"
    return {"tipo": "?", "id": base}, suf


def main():
    det, pasta_nc, plano_arq, saida, proto = sys.argv[1:6]
    obra = json.load(open(sys.argv[6], encoding="utf-8-sig")) if len(sys.argv) > 6 else {}
    itens = json.load(open(det, encoding="utf-8-sig"))
    plano, chapas = carrega_planos(plano_arq)
    marcas = {}
    for it in itens:
        if not it.get("marca"): continue
        marcas.setdefault(it["marca"], []).append(it)
    blocos = []
    os.makedirs(saida, exist_ok=True)
    arq_reg = os.path.join(saida, REG_NC)
    try: registro = json.load(open(arq_reg, encoding="utf-8"))
    except Exception: registro = {}
    corrigidos = set()
    for marca, grupo in marcas.items():
        it = grupo[0]
        c, suf = chapa_do_item(chapas, it["id"])
        if c.get("tipo") == "?": print(f"AVISO marca {marca}: id '{it['id']}' não está no plano ({plano_arq}) - título sem descrição")
        arq = os.path.join(pasta_nc, f"{it['conj']}.nc.dxf")
        if not os.path.exists(arq):
            print(f"AVISO marca {marca}: sem NC {arq}"); continue
        cont, dob = nc_geometria(arq)
        if not cont: print(f"AVISO marca {marca}: NC sem contorno"); continue
        desc, proc = descricao(c, suf)
        itens_txt = ", ".join(sorted({g["nota"] for g in grupo if g.get("nota")}))
        b = {"marca": marca, "qtd": len(grupo), "contornos": cont, "dobras": dob, "tipo": c.get("tipo"), "chapa": c,
             "titulo": f"MARCA {marca} ({len(grupo)}x) - {desc}", "nc": os.path.basename(arq), "proc": proc, "itens": itens_txt,
             "esp": it["esp"], "mat": it.get("mat", ""), "furo_d": diametro_tubo(c, suf),
             "sufixo": suf, "faces": it.get("faces") or []}
        # 28/10/2026: "ref"/"raio" faltando no plano e "ref" desconhecido reprovam a marca (erro bloqueante, como a trava dos furos de tubo)
        b["erros_plano"] = [{"marca": marca, "chapa": c.get("id", ""), "msg": f"Marca {marca} (chapa {c.get('id', '?')}): {f} - não emitir"}
                            for f in faltas_do_plano(c)]
        if c.get("tipo") != "anel_plano" and arq not in corrigidos:       # contorno exato dos furos de tubo no NC (1x por arquivo)
            corrigidos.add(arq)
            try:
                for msg in corrige_nc(b, arq, registro, it.get("dev")): print(msg)
            except Exception as ex:
                print(f"AVISO marca {marca}: contorno exato do furo não aplicado ({ex})")
        elif arq in corrigidos:
            b["contornos"], b["dobras"] = nc_geometria(arq)
        bloco(b)
        b["sub"] = f"ESC. 1:{b['esc']} - CH " + f"{b['esp']:.2f}".rstrip("0").rstrip(".").replace(".", ",") + f" {b['mat']} - DESENV. {f1(b['W'])} x {f1(b['H'])} - {proc}" + ext_int(proc, b["esp"])
        b["bw"] = max(b["bw"], 0.62 * 3.5 * 0.75 * len(b["sub"]) + 4)
        blocos.append(b)
    json.dump(registro, open(arq_reg, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    folhas = encaixa(blocos)
    specs_ops, specs_tab, notas, pranchas = [], [], [], []
    projeto = obra.get("projeto", plano.get("projeto", ""))
    for i, folha in enumerate(folhas, 1):
        codigo = f"FP-{i:02d}"
        arq = os.path.join(saida, f"Planificacao {codigo}.dwg")
        shutil.copyfile(proto, arq)
        ops, tabs = [], []
        for b in folha:
            ops += ops_bloco(b)
            tabs.extend(tabelas_bloco(b))
        escalas = sorted({b["esc"] for b in folha})
        specs_ops.append({"arquivo": arq, "ops": ops})
        specs_tab.append({"arquivo": arq, "tabelas": tabs, "x0": 0, "ytopo": 0, "atributos": {
            "TITULO": "PLANIFICAÇÃO DE CHAPAS - CALDEIRARIA", "DRAWING_NO": codigo, "PROJECT": projeto or "CHAPAS DE CALDEIRARIA",
            "PROJECT_NO": abrevia(obra.get("codigo", "TESTE"), LARG_CAMPO["PROJECT_NO"]), "DETAILER": obra.get("des", "R.M.V1"), "DESIGNER": obra.get("proj", "BIM Engineering Suite"),
            "CLIENT": obra.get("cliente", "BIM Engineering Suite"), "MATERIAL": "ASTM A36", "BUILDING_LOCATION": obra.get("local", "-"),
            "COATING": obra.get("pintura", "CONFORME ESPECIFICAÇÃO"), "MODEL_DWG": obra.get("modelo", ""), "PLOT_DATE": obra.get("data", ""), "DATE_DRAW": obra.get("data", ""),
            "SCALE": " / ".join(f"1:{e}" for e in escalas), "NUM_PECA": campo_marcas([b["marca"] for b in folha]),
            # REVISION_INDEX: revisão dos dados de emissão do R.M.V1 (Runtime.Issue, via obra.json "rev")
            "REVISION_INDEX": obra.get("rev") or "Rev0"},      # sem BUILDING: a linha "CALDEIRARIA" ficava sobre o 2º trecho do nome do projeto (já está no TITULO)
            "revisao": revisao_carimbo(obra)})
        specs_tab[-1] = {k: v for k, v in specs_tab[-1].items() if v is not None}      # revisão ausente: o campo sai (contrato table_spec)
        notas.append({"arquivo": arq, "notas": "\\P".join([
            "1. COTAS EM MILÍMETROS. PLANIFICAÇÃO PELA LINHA MÉDIA DA CHAPA (ADVANCE STEEL).",
            "2. LINHAS TRACEJADAS = DOBRA / REFERÊNCIA DE CALANDRAGEM; NÚMEROS = LINHAS DA TABELA.",
            "3. TABELAS: COORDENADAS DAS LINHAS (ORIGEM NO CANTO INFERIOR ESQUERDO DA PLANIFICAÇÃO).",
            "4. CORTE: ARQUIVOS NC (DSTV-DXF) " + ", ".join(sorted({b['nc'] for b in folha})) + ".",
            "5. TOLERÂNCIAS DE CALDEIRARIA CONFORME NORMA DO CLIENTE; REMOVER REBARBAS."])})
        pranchas.append(arq)
    base = os.path.join(saida, "_planificacao")
    json.dump(specs_ops, open(base + "_ops.json", "w", encoding="utf-8"), ensure_ascii=False)
    json.dump(specs_tab, open(base + "_tabelas.json", "w", encoding="utf-8"), ensure_ascii=False)
    json.dump({"itens": notas}, open(base + "_notas.json", "w", encoding="utf-8"), ensure_ascii=False)
    json.dump({"pranchas": pranchas, "pdf": os.path.join(saida, "Planificacao_chapas.pdf"), "titulo": "PLANIFICAÇÃO DE CHAPAS"},
              open(base + "_pdf.json", "w", encoding="utf-8"), ensure_ascii=False)
    # massa pela planificação (para as chapas sem massa nativa no AS, ex.: chapa torcida): área líquida do NC x espessura x densidade
    json.dump([massa_planificacao(b) for b in blocos], open(base + "_massas.json", "w", encoding="utf-8"), ensure_ascii=False)
    # trava dos furos de tubo e (28/10/2026) chaves obrigatórias do plano: erros bloqueantes (Detalhamento/QA e Verificar do
    # R.M.V1); sempre gravado (lista vazia = aprovado)
    erros = [e for b in blocos for e in b.get("erros_plano", []) + b.get("erros_furo", [])]
    json.dump({"erros": erros, "tol_mm": TOL_FURO}, open(base + "_erros.json", "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    for e in erros: print("REPROVADO: " + e["msg"])
    for i, folha in enumerate(folhas, 1):
        print(f"FP-{i:02d}: " + "; ".join(f"marca {b['marca']} {b['qtd']}x 1:{b['esc']}" + (" +tab" if b["tabela"] else " +ord" if b["ordenadas"] else "") for b in folha))
    print(base)


if __name__ == "__main__":
    main()
