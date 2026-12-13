"""Junta os PDFs das folhas dos isométricos: um PDF por linha e um com o jogo completo.

Uso: python juntar_pdf.py <pasta das folhas> <pasta de saída> <nome do jogo> [--png <pasta>]
As folhas se chamam <linha>-<n>.pdf (várias folhas) ou <linha>.pdf (uma folha); a ordem é a da linha e do n.
--png: grava também uma imagem de cada folha (para conferência).
"""
import argparse
import glob
import os
import re

import pypdfium2 as pdfium


LINHAS = []  # nomes das linhas (nomes dos DWG de iso); o número da linha também termina em dígitos


def chave(p):
    base = os.path.basename(p)[:-4]
    for ln in sorted(LINHAS, key=len, reverse=True):
        if base == ln:
            return (ln, 1)
        if base.startswith(ln + '-') and base[len(ln) + 1:].isdigit():
            return (ln, int(base[len(ln) + 1:]))
        # desenhos de spool: <linha>-SP01, -SP02...
        if base.startswith(ln + '-SP') and base[len(ln) + 3:].isdigit():
            return (ln, int(base[len(ln) + 3:]))
    m = re.match(r'(.+?)(?:-(?:SP)?(\d+))?$', base)
    return (m.group(1), int(m.group(2) or 1))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('folhas')
    ap.add_argument('saida')
    ap.add_argument('nome')
    ap.add_argument('--png')
    ap.add_argument('--dwg', help='pasta com os DWG de iso: os nomes deles dizem quais são as linhas')
    a = ap.parse_args()
    if a.dwg:
        LINHAS.extend(os.path.splitext(f)[0] for f in os.listdir(a.dwg) if f.lower().endswith('.dwg'))
    arqs = sorted(glob.glob(os.path.join(a.folhas, '*.pdf')), key=chave)
    linhas = {}
    for f in arqs:
        linhas.setdefault(chave(f)[0], []).append(f)
    if a.png:
        os.makedirs(a.png, exist_ok=True)
    tudo = pdfium.PdfDocument.new()
    for ln, lst in linhas.items():
        doc = pdfium.PdfDocument.new()
        for f in lst:
            s = pdfium.PdfDocument(f)
            doc.import_pages(s)
            tudo.import_pages(s)
            if a.png:
                s[0].render(scale=2.5).to_pil().save(os.path.join(a.png, os.path.basename(f)[:-4] + '.png'))
        doc.save(os.path.join(a.saida, ln + '.pdf'))
        print(f'{ln}: {len(lst)} folha(s)')
    destino = os.path.join(a.saida, a.nome + '.pdf')
    tudo.save(destino)
    print(f'jogo completo: {len(tudo)} folhas -> {destino}')


if __name__ == '__main__':
    main()
