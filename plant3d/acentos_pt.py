# -*- coding: utf-8 -*-
"""
Acentos nas descrições de material BIM Engineering Suite (a fonte do iso, romans.shx / Arial, aceita acento).
Troca só palavras inteiras em maiúsculas, da tabela ACENTOS; descrições em inglês da spec base
não têm essas palavras e ficam como estão.

Usos:
  python acentos_pt.py spec <arquivo.pspc>      acentua as descrições das peças da spec (backup .bak_acentos)
  python acentos_pt.py fonte <gerar_spec_pag.py> acentua os textos das descrições no gerador da spec
  python acentos_pt.py mapa <Piping.dcf> <saida.txt>
        lê as descrições das peças do modelo (somente leitura) e grava o arquivo de trocas
        "DESC<TAB>coluna<TAB>texto atual<TAB>texto acentuado" para o comando PAGDADOS do Plant 3D
"""
import os
import re
import shutil
import sqlite3
import sys

ACENTOS = {
    'ACO': 'AÇO', 'VALVULA': 'VÁLVULA', 'VALV': 'VÁLV', 'RAPIDO': 'RÁPIDO', 'ALUMINIO': 'ALUMÍNIO',
    'ESPIGAO': 'ESPIGÃO', 'REDUCAO': 'REDUÇÃO', 'CONCENTRICA': 'CONCÊNTRICA', 'EXCENTRICA': 'EXCÊNTRICA',
    'FEMEA': 'FÊMEA', 'TE': 'TÊ', 'CONEXAO': 'CONEXÃO', 'UNIAO': 'UNIÃO', 'TAMPAO': 'TAMPÃO',
    'GALVANIZACAO': 'GALVANIZAÇÃO', 'CONICA': 'CÔNICA', 'HIDRAULICO': 'HIDRÁULICO',
}
_RE = re.compile(r'(?<![A-Z0-9ÀÁÂÃÉÊÍÓÔÕÚÇ-])(' + '|'.join(sorted(ACENTOS, key=len, reverse=True)) + r')(?![A-Z0-9ÀÁÂÃÉÊÍÓÔÕÚÇ-])')
COLUNAS = ('PartFamilyLongDesc', 'PartSizeLongDesc', 'ShortDescription')


def acentuar(s):
    return _RE.sub(lambda m: ACENTOS[m.group(1)], s) if isinstance(s, str) else s


def spec(pspc):
    shutil.copy2(pspc, pspc + '.bak_acentos')
    c = sqlite3.connect(pspc)
    n = 0
    for col in COLUNAS:
        for pid, v in c.execute(f'select rowid, "{col}" from EngineeringItems where "{col}" is not null').fetchall():
            nv = acentuar(v)
            if nv != v:
                c.execute(f'update EngineeringItems set "{col}" = ? where rowid = ?', (nv, pid))
                n += 1
    d = c.execute('select rowid, Description from RepositoryDescriptor').fetchall()
    for rid, v in d:
        nv = (v or '').replace('Agua de utilidades/limpeza', 'Água de serviço').replace('Aco carbono', 'Aço carbono')
        if nv != v:
            c.execute('update RepositoryDescriptor set Description = ? where rowid = ?', (nv, rid))
            n += 1
    c.commit()
    c.close()
    print(f'{os.path.basename(pspc)}: {n} textos acentuados (backup {os.path.basename(pspc)}.bak_acentos)')


def fonte(py):
    t = open(py, encoding='utf-8').read()
    # só dentro dos textos entre aspas simples; o código do material 'ALUMINIO' (MaterialCode) fica
    def lit(m):
        s = m.group(0)
        return s if s == "'ALUMINIO'" else acentuar(s)
    n = re.sub(r"'[^'\n]*'", lit, t)
    if n != t:
        shutil.copy2(py, py + '.bak_acentos')
        open(py, 'w', encoding='utf-8', newline='').write(n)
    print(f'{os.path.basename(py)}: {"acentuado" if n != t else "sem mudança"}')


def mapa(dcf, saida):
    c = sqlite3.connect('file:' + dcf + '?mode=ro', uri=True)
    linhas = []
    for col in COLUNAS:
        for (v,) in c.execute(f'select distinct "{col}" from EngineeringItems where "{col}" is not null'):
            nv = acentuar(v)
            if nv != v:
                linhas.append(f'DESC\t{col}\t{v}\t{nv}')
    c.close()
    open(saida, 'w', encoding='utf-8').write('\n'.join(linhas) + '\n')
    print(f'{saida}: {len(linhas)} trocas')


if __name__ == '__main__':
    acao = sys.argv[1] if len(sys.argv) > 1 else ''
    if acao == 'spec':
        spec(sys.argv[2])
    elif acao == 'fonte':
        fonte(sys.argv[2])
    elif acao == 'mapa':
        mapa(sys.argv[2], sys.argv[3])
    else:
        sys.exit(__doc__)
