# -*- coding: utf-8 -*-
"""
Lista de documentos (A4 deitado, PDF vetorial) e jogo de DESENHOS em PDF de uma emissão.
Lê um manifesto (UTF-8, TAB): número <TAB> descrição <TAB> PDF [<TAB> grupo]   (um documento por linha, na ordem)
  grupo = DOC (documento: listas, notas, escopo) ou DES (desenho: planta, cortes, isométricos, spools); padrão DES.
Formato e nº de folhas de cada documento saem do próprio PDF. A lista mostra os dois grupos, com cabeçalho; passa
para outra folha quando não cabe.
O jogo (--jogo) junta SÓ OS DESENHOS, na ordem da lista; --jogo-documentos junta SÓ OS DOCUMENTOS (lista de
documentos primeiro); cada documento também fica no seu PDF (pedidos do usuário 05/11/2026).

Uso: python lista_documentos.py <manifesto.tsv> --numero PRJ0001-700-TUB-LD-001 --saida <pasta> --jogo <nome.pdf>
        --logo <png> --projeto ... --titulo ... --data dd/mm/aaaa --rev A --finalidade "APROVAÇÃO" [--obs "..."]...
"""
import argparse
import os

import matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt
import matplotlib.image as mpimg
from matplotlib.backends.backend_pdf import PdfPages
import pypdfium2 as pdfium

FORMATOS = {(420, 297): 'A3', (594, 420): 'A2', (841, 594): 'A1', (1189, 841): 'A0', (297, 210): 'A4'}
GRUPOS = (('DOC', 'DOCUMENTOS'), ('DES', 'DESENHOS'))
PASSO = 5.4


def formato(pdf):
    d = pdfium.PdfDocument(pdf)
    w, h = d[0].get_size()
    w, h = round(max(w, h) * 25.4 / 72), round(min(w, h) * 25.4 / 72)
    for (a, b), n in FORMATOS.items():
        if abs(a - w) <= 3 and abs(b - h) <= 3:
            return n, len(d)
    return f'{w}x{h}', len(d)


def montar(a, docs):
    # linhas da tabela: cabeçalho de grupo + documentos do grupo
    linhas = []
    tot = {}
    for g, nome in GRUPOS:
        ds = [d for d in docs if d[5] == g]
        if not ds:
            continue
        linhas.append(('G', nome))
        linhas.extend(('D', d) for d in ds)
        tot[g] = sum(d[3] for d in ds)
        linhas.append(('T', f'SUBTOTAL {nome}', tot[g]))
    linhas.append(('T', 'TOTAL DE FOLHAS', sum(tot.values())))

    W, H = 297, 210
    lw = 0.6
    cols = [(10, 'Nº DO DOCUMENTO'), (58, 'DESCRIÇÃO'), (178, 'FORMATO'), (197, 'FOLHAS'), (214, 'REV.'), (228, 'DATA'), (251, 'FINALIDADE')]
    obs_alt = (9 + 4.8 + 4.2 * len(a.obs)) if a.obs else 0

    def pagina():
        fig = plt.figure(figsize=(W / 25.4, H / 25.4))
        ax = fig.add_axes([0, 0, 1, 1])
        ax.set_xlim(0, W); ax.set_ylim(0, H); ax.axis('off')
        ax.add_patch(plt.Rectangle((10, 10), W - 20, H - 20, fill=False, lw=1.0))
        if a.logo and os.path.exists(a.logo):
            img = mpimg.imread(a.logo)
            hh = 11.0
            ww = hh * img.shape[1] / img.shape[0]
            ax.imshow(img, extent=(W - 12 - ww, W - 12, H - 23.5, H - 23.5 + hh), zorder=2)
        ax.text(14, H - 17, 'LISTA DE DOCUMENTOS', fontsize=13, fontweight='bold', va='center')
        ax.text(14, H - 23, f'Nº {a.numero}   -   REV. {a.rev}   -   {a.data}', fontsize=8, va='center')
        ax.plot([10, W - 10], [H - 27, H - 27], 'k-', lw=lw)
        ax.text(14, H - 31.5, 'PROJETO:', fontsize=6.5, va='center')
        ax.text(31, H - 31.5, a.projeto, fontsize=8, va='center')
        ax.text(14, H - 36.5, 'TÍTULO:', fontsize=6.5, va='center')
        ax.text(31, H - 36.5, a.titulo, fontsize=8, va='center')
        ax.plot([10, W - 10], [H - 40, H - 40], 'k-', lw=lw)
        for x, t in cols:
            ax.text(x + 2, H - 44.5, t, fontsize=7, fontweight='bold', va='center')
        ax.plot([10, W - 10], [H - 49, H - 49], 'k-', lw=lw)
        return fig, ax

    paginas = []
    fig, ax = pagina()
    y = H - 52.5
    y_ini = H - 40
    for i, ln in enumerate(linhas):
        resto = len(linhas) - i
        # quebra de folha: deixa lugar para o rodapé (e para as observações, se for a última parte)
        if y - PASSO < 22 + (obs_alt if resto <= 1 else 0):
            for x, _ in cols[1:]:
                ax.plot([x, x], [y + PASSO / 2, y_ini], 'k-', lw=lw)
            ax.plot([10, W - 10], [y + PASSO / 2, y + PASSO / 2], 'k-', lw=lw)
            paginas.append((fig, ax))
            fig, ax = pagina()
            y = H - 52.5
        if ln[0] == 'G':
            ax.text(12, y, ln[1], fontsize=7.4, fontweight='bold', va='center')
        elif ln[0] == 'T':
            ax.text(60, y, ln[1], fontsize=7.0, fontweight='bold', va='center')
            ax.text(205.5, y, str(ln[2]), fontsize=7.2, fontweight='bold', va='center', ha='center')
        else:
            num, desc, fmt, n, _, _ = ln[1]
            ax.text(12, y, num, fontsize=7.0, va='center')
            ax.text(60, y, desc, fontsize=6.9, va='center')
            ax.text(187, y, fmt, fontsize=7.0, va='center', ha='center')
            ax.text(205.5, y, str(n), fontsize=7.0, va='center', ha='center')
            ax.text(221, y, a.rev, fontsize=7.0, va='center', ha='center')
            ax.text(239.5, y, a.data, fontsize=6.8, va='center', ha='center')
            ax.text(253, y, a.finalidade, fontsize=6.8, va='center')
        ax.plot([10, W - 10], [y - PASSO / 2, y - PASSO / 2], color='0.6' if ln[0] == 'D' else '0.3', lw=0.3 if ln[0] == 'D' else 0.5)
        y -= PASSO
    for x, _ in cols[1:]:
        ax.plot([x, x], [y + PASSO / 2, y_ini], 'k-', lw=lw)
    ax.plot([10, W - 10], [y + PASSO / 2, y + PASSO / 2], 'k-', lw=lw)
    y -= 5
    if a.obs:
        ax.text(12, y, 'OBSERVAÇÕES', fontsize=7.5, fontweight='bold', va='center')
        y -= 4.8
        i = 0
        for t in a.obs:
            # linha que começa com espaços continua a observação anterior (sem número)
            if t.startswith(' '):
                ax.text(12, y, '    ' + t.strip(), fontsize=6.8, va='center')
            else:
                i += 1
                ax.text(12, y, f'{i}. {t}', fontsize=6.8, va='center')
            y -= 4.2
    paginas.append((fig, ax))

    return paginas, tot


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('manifesto')
    ap.add_argument('--numero', required=True)
    ap.add_argument('--saida', required=True)
    ap.add_argument('--jogo', required=True)
    ap.add_argument('--jogo-documentos', default='', help='PDF único com todos os DOCUMENTOS (lista de documentos primeiro)')
    ap.add_argument('--fora-do-jogo', action='append', default=[], help='nº de documento que NÃO entra no PDF único dos documentos (ex.: escopo, enviado separado)')
    ap.add_argument('--logo')
    ap.add_argument('--projeto', default='')
    ap.add_argument('--titulo', default='')
    ap.add_argument('--data', default='')
    ap.add_argument('--rev', default='A')
    ap.add_argument('--finalidade', default='APROVAÇÃO')
    ap.add_argument('--obs', action='append', default=[])
    a = ap.parse_args()

    docs = []
    for l in open(a.manifesto, encoding='utf-8-sig'):
        if l.strip():
            p = l.rstrip('\n').split('\t')
            num, desc, pdf = p[:3]
            grupo = p[3] if len(p) > 3 and p[3] else 'DES'
            fmt, n = formato(pdf)
            docs.append((num, desc, fmt, n, pdf, grupo))
    # a própria lista é o primeiro documento (nº de folhas acertado numa 2ª passada, se passar de uma)
    docs.insert(0, (a.numero, 'LISTA DE DOCUMENTOS', 'A4', 1, None, 'DOC'))
    paginas, tot = montar(a, docs)
    if len(paginas) != 1:
        for fig, _ in paginas:
            plt.close(fig)
        docs[0] = (a.numero, 'LISTA DE DOCUMENTOS', 'A4', len(paginas), None, 'DOC')
        paginas, tot = montar(a, docs)
    W = 297
    saida_ld = os.path.join(a.saida, f'{a.numero}_REV{a.rev}.pdf')
    n = len(paginas)
    with PdfPages(saida_ld) as pdf:
        for i, (fig, ax) in enumerate(paginas, 1):
            ax.text(W / 2, 14, 'BIM Engineering Suite', fontsize=7, ha='center', va='center', color='0.3')
            ax.text(14, 14, f'{a.numero}   REV. {a.rev}', fontsize=7, va='center')
            ax.text(W - 14, 14, f'FOLHA {i} DE {n}', fontsize=7, ha='right', va='center')
            pdf.savefig(fig)
            plt.close(fig)

    jogo = pdfium.PdfDocument.new()
    des = [d for d in docs if d[5] == 'DES']
    for d in des:
        jogo.import_pages(pdfium.PdfDocument(d[4]))
    jogo.save(a.jogo)
    if a.jogo_documentos:
        jd = pdfium.PdfDocument.new()
        jd.import_pages(pdfium.PdfDocument(saida_ld))
        # lista de documentos primeiro; folhas deitadas (listas) antes das em pé (notas gerais A4): pedido do usuário 05/11/2026
        def em_pe(pdf):
            w, h = pdfium.PdfDocument(pdf)[0].get_size()
            return h > w
        incluir = [d for d in docs[1:] if d[5] == 'DOC' and d[0] not in a.fora_do_jogo]
        for d in sorted(incluir, key=lambda d: em_pe(d[4])):
            jd.import_pages(pdfium.PdfDocument(d[4]))
        jd.save(a.jogo_documentos)
        print(f'{a.jogo_documentos}: {len(jd)} páginas (documentos)')
    print(f'{saida_ld} ({n} folha(s))\n{a.jogo}: {len(jogo)} páginas; {len(des)} desenhos; '
          f'{len(docs) - len(des)} documentos em PDF separado; {sum(tot.values())} folhas no total')


if __name__ == '__main__':
    main()
