# -*- coding: utf-8 -*-
"""
Compacta o projeto Plant 3D final (para guardar na pasta do projeto no OneDrive - o projeto em si NÃO pode ficar
no OneDrive: o banco .dcf corrompe com a sincronização).
Fica fora: _backup, Entrega, *.bak, *.bak_*, TESTE_PCF.*, travas .dwl. Dentro vai um "COMO ABRIR.txt".

Uso: python -I zipar_projeto_plant.py <pasta do projeto Plant> <saida.zip> --titulo "PRJ0001 - TUBULAÇÃO ÁGUA DE SERVIÇO" --rev 0
"""
import argparse
import datetime
import fnmatch
import os
import sqlite3
import zipfile

EXCL_DIRS = {'_backup', 'Entrega'}
EXCL_PAT = ['*.bak', '*.bak_*', 'TESTE_PCF.*', '*.dwl', '*.dwl2', '*.plck', '*-journal', '*-wal', '*-shm']


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('projeto')
    ap.add_argument('saida')
    ap.add_argument('--titulo', default='')
    ap.add_argument('--rev', default='0')
    a = ap.parse_args()
    raiz = os.path.basename(os.path.normpath(a.projeto))
    hoje = datetime.date.today().strftime('%d/%m/%Y')
    leia = (f"{a.titulo} - MODELO PLANT 3D 2027 (VERSÃO FINAL DA EMISSÃO REV {a.rev}, {hoje})\r\n\r\n"
            f"Projeto AutoCAD Plant 3D 2027 '{raiz}': modelo 3D (Plant 3D Models), spec (Spec Sheets), estilos de isométrico\r\n"
            "(Isometric) e ortho da planta (Orthos).\r\n\r\n"
            "COMO ABRIR: descompactar FORA do OneDrive e num caminho curto (ex.: C:\\Users\\<usuário>\\Plant3D\\):\r\n"
            "  - o banco do projeto (.dcf) corrompe com a sincronização do OneDrive;\r\n"
            "  - caminho com mais de 260 caracteres o Plant não abre.\r\n"
            "No Plant 3D: Project Manager > Open > Project.xml.\r\n"
            "Desenhos e documentos emitidos (PDF/DWG/CSV): pasta 03 da pasta do projeto.\r\n"
            "Ferramentas de emissão: Projetos\\Plugins\\Ferramentas\\Plant3D_PAG (LEIA-ME.md).\r\n")
    tmp = a.saida + '.tmp'
    n = tot = 0
    with zipfile.ZipFile(tmp, 'w', zipfile.ZIP_DEFLATED, compresslevel=6) as z:
        z.writestr(f'{raiz}/COMO ABRIR.txt', leia.encode('utf-8-sig'))
        for pasta, dirs, files in os.walk(a.projeto):
            if os.path.normpath(pasta) == os.path.normpath(a.projeto):
                dirs[:] = [d for d in dirs if d not in EXCL_DIRS]
            for f in files:
                if any(fnmatch.fnmatch(f, p) for p in EXCL_PAT):
                    continue
                fp = os.path.join(pasta, f)
                arc = os.path.join(raiz, os.path.relpath(fp, a.projeto)).replace(os.sep, '/')
                if f.lower().endswith('.dcf'):
                    # banco SQLite do projeto: cópia consistente pela API de backup (vale com o Plant aberto, no meio de uma gravação)
                    tmpdb = os.path.join(os.path.dirname(a.saida), f'_pag_zip_{f}')
                    try:
                        src = sqlite3.connect(f'file:{fp}?mode=ro', uri=True)
                        dst = sqlite3.connect(tmpdb)
                        src.backup(dst)
                        dst.close()
                        src.close()
                        z.write(tmpdb, arc)
                    finally:
                        if os.path.exists(tmpdb):
                            os.remove(tmpdb)
                else:
                    z.write(fp, arc)
                n += 1
                tot += os.path.getsize(fp)
    with zipfile.ZipFile(tmp) as z:
        ruim = z.testzip()
        if ruim:
            raise SystemExit(f'zip com erro em {ruim}')
        nomes = z.namelist()
    for chave in ('Project.xml', 'Piping.dcf'):
        if not any(x.endswith('/' + chave) for x in nomes):
            raise SystemExit(f'zip sem {chave}: pasta do projeto errada?')
    os.replace(tmp, a.saida)
    print(f'{n} arquivos, {tot / 2**20:.1f} MB -> {os.path.getsize(a.saida) / 2**20:.1f} MB: {a.saida}')


if __name__ == '__main__':
    main()
